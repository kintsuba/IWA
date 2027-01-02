using CommunityToolkit.WinUI;
using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed record InventoryCard(int Index, string Kind, string Name, string Description,
    uint Quantity, uint? Remaining, bool Movable, byte[]? Image, int? SkillLevel, string? Rarity, bool HasRarity,
    uint? MaxUses, bool Recycle, string? Scenario = null, string? Author = null, ScenarioImageLayers.Layer[]? ImageLayers = null, System.Text.Json.Nodes.JsonObject? Numeric = null, CardDisposal? Disposal = null, string[]? Keycodes = null)
{
    internal CardUses Uses => new(Kind, Remaining, MaxUses, Recycle);
    // The engine can move an item stack; individual skill/beast cards move one at a time.
    internal uint BatchQuantity => Kind == "item" ? Math.Max(1u, Quantity) : 1u;
}
internal sealed record InventoryView(string Revision, bool HasCheckpoint, InventoryCard[] Backpack, InventoryCard[][] Pockets,
    InventoryCard[]? Storage = null, int? Money = null, int? SharedMoney = null, bool SupportsSkillMoves = false);

internal sealed partial class InventoryScreen : Grid
{
    private const double Gap = 8;
    private const int MemberColumns = 6;
    private const int MaxBatchRows = 128;
    private const int MaxMemberBatchQuantity = 1024;
    private const int HoldSelectMilliseconds = 500;
    private const double DragThreshold = 6;
    private static readonly string[] Kinds = ["skill", "item", "beast"];
    private static readonly string[] KindNames = ["技能", "アイテム", "召喚獣"];
    private static readonly string[] Rarities = ["normal", "rare", "premium"];
    private static readonly string[] RarityNames = ["通常", "レア", "プレミア"];

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    private readonly Func<Task<(InnView Inn, InventoryView Inventory)>> _read;
    private readonly Func<DraggedCard, int, Task<InventoryView>>? _move;
    private readonly bool _adventureInventory;
    private readonly int? _fieldMember;
    internal int? FieldMember => _fieldMember;
    private readonly Func<InventoryCard, bool>? _canFieldUse;
    private readonly Action<InventoryCard>? _fieldUse;
    private readonly Func<DraggedCard, Task<InventoryView>>? _moveStorage;
    private readonly Func<DraggedCard, string, bool, Task<InventoryView>>? _dispose;
    private readonly Func<DraggedCard[], int, Task<InventoryView>>? _moveMany;
    private readonly Func<DraggedCard[], Task<InventoryView>>? _moveStorageMany;
    private readonly Dictionary<DraggedCard, Button> _batch = [];
    private readonly Grid _batchBar = new() { ColumnSpacing = 6, Visibility = Visibility.Collapsed };
    private readonly TextBlock _batchCount = Text("", 16, Ink, role: FontRole.Status);
    private readonly Button _batchMove, _batchClear;
    private readonly Func<string, int, Task<InnView>>? _setMoney;
    private readonly Func<string, int, int, Task<InnView>>? _setUtilityFunds;
    private InnView _inn;
    private readonly TextBlock _status = Text("", 15, Muted, role: FontRole.Status);
    private readonly Button _back;
    private readonly Pane _bag;
    private readonly Pane _pocket;
    private readonly Pane _storage;
    private readonly Grid _funds = new();
    private readonly TextBlock _storageCount = Text("", 17, Muted);
    private readonly Button _storageView;
    private readonly Button _pocketRight;
    private readonly Button _storageRight;
    private readonly Action _arrange;
    private bool _showStorage;
    private readonly Grid _members = new() { ColumnSpacing = 5 };
    private readonly List<MemberSelector> _memberSelectors = [];
    private readonly Grid _kinds = new() { ColumnSpacing = 5 };
    private readonly Grid _narrowOwner = new() { ColumnSpacing = 6 };
    private readonly Button _bagView;
    private readonly Func<FrameworkElement, int, bool>? _inspectMember;
    private readonly Button _pocketView;
    private bool _showPocket;
    private double _cardSize = CardDisplaySize.Width;
    private readonly TextBlock _bagCount = Text("", 17, Muted);
    private InventoryView? _inventory;
    private int _member;
    private int _kind;
    private bool _busy;
    private Flyout? _detail;
    private CardFace? _detailFace;
    private CancellationTokenSource? _pendingClick;
    private Button? _pendingButton;
    private CardPress? _press;
    private readonly List<DropTarget> _dropTargets = [];

    private void Feedback(string message, InfoBarSeverity severity, Exception? error = null) =>
        NotificationHost.Report(this, message, severity, error: error);

    private void Availability(string value)
    {
        _status.Text = value;
        _status.Visibility = value.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public InventoryScreen(string path, InnView inn, Func<Task> leave, bool startStorage = false, string? editId = null, Action<string>? updateTitle = null, int? startMember = null)
        : this(inn, leave, () => EngineClient.GetInnInventoryAsync(path, editId),
            (source, slot) => EngineClient.MoveCardAsync(path, source.Revision, source.Card, source.Owner, slot, editId),
            "宿へ戻る", startStorage, source => EngineClient.MoveStorageCardAsync(path, source.Revision, source.Card, source.FromStorage, editId),
            (revision, money) => EngineClient.SetPartyMoneyAsync(path, revision, money, editId), updateTitle: updateTitle, startMember: startMember,
            moveMany: (sources, slot) => EngineClient.MoveCardsAsync(path, sources[0].Revision,
                sources.Select(source => source.Card).ToArray(), sources[0].Owner, slot, editId),
            moveStorageMany: sources => EngineClient.MoveStorageCardsAsync(path, sources[0].Revision,
                sources.Select(source => source.Card).ToArray(), sources[0].FromStorage, editId),
            dispose: (source, action, allowPremiumDiscard) => EngineClient.DisposeCardAsync(path, source.Revision, source.Card, source.Owner, source.FromStorage, action, editId, allowPremiumDiscard),
            setUtilityFunds: (revision, shared, money) => EngineClient.SetUtilityFundsAsync(path, revision, shared, money, editId)) { }

    internal InventoryScreen(InnView inn, Func<Task> leave, InventoryView inventory,
        Func<FrameworkElement, int, bool>? inspectMember = null,
        Func<Task<InventoryView>>? read = null,
        Func<InventoryCard, int?, int, Task<InventoryView>>? move = null, int? fieldMember = null,
        Func<InventoryCard, bool>? canFieldUse = null, Action<InventoryCard>? fieldUse = null)
        : this(inn, leave,
            async () => (inn, read is null ? inventory : await read()),
            move is null ? null : (source, slot) => move(source.Card, source.Owner, slot),
            fieldMember.HasValue ? "テーブルへ戻る" : "キャンプへ戻る", inspectMember: inspectMember, adventureInventory: true,
            startMember: fieldMember, fieldMember: fieldMember, canFieldUse: canFieldUse, fieldUse: fieldUse) { }

    private InventoryScreen(InnView inn, Func<Task> leave, Func<Task<(InnView Inn, InventoryView Inventory)>> read,
        Func<DraggedCard, int, Task<InventoryView>>? move, string backLabel, bool startStorage = false,
        Func<DraggedCard, Task<InventoryView>>? moveStorage = null, Func<string, int, Task<InnView>>? setMoney = null,
        Func<FrameworkElement, int, bool>? inspectMember = null, Action<string>? updateTitle = null, int? startMember = null,
        Func<DraggedCard[], int, Task<InventoryView>>? moveMany = null,
        Func<DraggedCard[], Task<InventoryView>>? moveStorageMany = null,
        Func<DraggedCard, string, bool, Task<InventoryView>>? dispose = null,
        Func<string, int, int, Task<InnView>>? setUtilityFunds = null, bool adventureInventory = false, int? fieldMember = null,
        Func<InventoryCard, bool>? canFieldUse = null, Action<InventoryCard>? fieldUse = null)
    {
        _fieldMember = fieldMember;
        _canFieldUse = canFieldUse;
        _fieldUse = fieldUse;
        _adventureInventory = adventureInventory;
        _read = read;
        _inspectMember = inspectMember;
        _move = move;
        _moveStorage = moveStorage;
        _dispose = dispose;
        _moveMany = moveMany;
        _moveStorageMany = moveStorageMany;
        _setMoney = setMoney;
        _setUtilityFunds = setUtilityFunds;
        _showStorage = startStorage;
        _showPocket = startStorage || startMember.HasValue;
        _inn = inn;
        _bag = new Pane("荷物袋", shared: true, _cardSize, () => RedrawFiltered(_bag!, null));
        _pocket = new Pane("所有カード", shared: false, _cardSize, () => RedrawFiltered(_pocket!, _member));
        _storage = new Pane("カード置場", shared: true, _cardSize, () => RedrawFiltered(_storage!, null));
        _batchMove = Button("移動先を選ぶ", ButtonRole.Primary);
        AutomationProperties.SetAutomationId(_batchMove, "InventoryBatchMove");
        _batchMove.Click += async (_, _) => await ChooseBatchDestinationAsync();
        _batchClear = Button("選択解除", ButtonRole.Standard, () => ClearBatchSelection());
        AutomationProperties.SetAutomationId(_batchClear, "InventoryBatchClear");
        _batchBar.ColumnDefinitions.Add(new());
        _batchBar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _batchBar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _batchCount.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(_batchCount, "InventoryBatchCount");
        AutomationProperties.SetLiveSetting(_batchCount, AutomationLiveSetting.Polite);
        _batchBar.Children.Add(_batchCount);
        SetColumn(_batchMove, 1); _batchBar.Children.Add(_batchMove);
        SetColumn(_batchClear, 2); _batchBar.Children.Add(_batchClear);
        AutomationProperties.SetName(_batchBar, "カードの複数選択");
        _back = CompactIconButton(Symbol.Back, backLabel);
        PadNavigation.Bind(_back, async () =>
        {
            if (_busy) return;
            _back.IsEnabled = false;
            _busy = true;
            try { await leave(); }
            catch (Exception error) { Feedback(ErrorMessages.Describe(error), InfoBarSeverity.Error, error); }
            finally { _busy = false; if (IsLoaded) _back.IsEnabled = true; }
        });

        var bagTitle = new Grid { ColumnSpacing = 8 };
        bagTitle.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        bagTitle.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        bagTitle.Children.Add(Text("共有の荷物袋", SectionTitleSize, Ink, role: FontRole.Heading));
        bagTitle.Children.Add(_bagCount);
        SetColumn(_bagCount, 1);
        _bag.Header.Children.Add(bagTitle);
        var pocketTitle = Text("仲間の所有カード", SectionTitleSize, Ink, role: FontRole.Heading);
        _pocket.Header.Children.Add(pocketTitle);
        for (int column = 0; column < MemberColumns; column++) _members.ColumnDefinitions.Add(new());
        _pocket.Header.Children.Add(_members);
        _pocket.Header.Children.Add(_kinds);
        _members.AddHandler(PointerWheelChangedEvent, new PointerEventHandler((_, args) => WheelMember(args)), true);
        _pocket.Cards.AddHandler(PointerWheelChangedEvent, new PointerEventHandler((_, args) =>
        {
            if (args.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Shift)) WheelMember(args);
        }), true);

        var storageTitle = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { Text("宿のカード置場", SectionTitleSize, Ink, role: FontRole.Heading), _storageCount } };
        _storage.Header.Children.Add(storageTitle);
        var rightTabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var rightPane = new Grid();
        rightPane.Children.Add(_pocket.Root);
        rightPane.Children.Add(_storage.Root);
        var panes = new Grid { ColumnSpacing = 20 };
        panes.Children.Add(_bag.Root);
        panes.Children.Add(rightPane);
        var divider = new Border { Width = 1, Background = Edge, Opacity = .65, HorizontalAlignment = HorizontalAlignment.Center };
        SetColumnSpan(divider, 2);
        panes.Children.Add(divider);
        var body = new Grid { RowSpacing = 8, Padding = new Thickness(16, 6, 16, 8) };
        body.RowDefinitions.Add(new() { Height = GridLength.Auto }); // heading
        body.RowDefinitions.Add(new() { Height = GridLength.Auto }); // narrow tabs
        body.RowDefinitions.Add(new() { Height = GridLength.Auto }); // funds
        body.RowDefinitions.Add(new()); // cards
        body.RowDefinitions.Add(new() { Height = GridLength.Auto }); // batch selection
        body.RowDefinitions.Add(new() { Height = GridLength.Auto }); // feedback
        var title = Heading(fieldMember is int owner ? $"{inn.Members[owner]}の所有カード" : startStorage ? "カード置場" : "荷物袋", PageTitleSize);
        var size = CardDisplaySize.Selector();
        var heading = NavigationHeader(_back, title, size);
        size.SelectionChanged += (_, _) =>
        {
            CardDisplaySize.Index=size.SelectedIndex;
            _cardSize=CardDisplaySize.Width;
            _bag.SetCardSize(_cardSize);
            _pocket.SetCardSize(_cardSize);
            _storage.SetCardSize(_cardSize);
            DrawCards(_bag, null);
            DrawCards(_pocket, _member);
            DrawCards(_storage, null);
        };
        body.Children.Add(heading);
        _bagView = Button("荷物袋", ButtonRole.Standard, () => SelectPane(showPocket: false), "共有の荷物袋");
        _pocketView = Button("所有カード", ButtonRole.Standard, () => SelectPane(showPocket: true, storage: false), "仲間の所有カード");
        _storageView = Button("カード置場", ButtonRole.Standard, () => SelectPane(showPocket: true, storage: true), "宿のカード置場");
        _pocketRight = Button("所有カード", ButtonRole.Standard, () => SelectPane(showPocket: true, storage: false), "仲間の所有カード");
        _storageRight = Button("カード置場", ButtonRole.Standard, () => SelectPane(showPocket: true, storage: true), "宿のカード置場");
        rightTabs.Children.Add(_pocketRight);
        rightTabs.Children.Add(_storageRight);
        foreach (var button in new[] { _bagView, _pocketView, _storageView })
        {
            SetColumn(button, _narrowOwner.Children.Count);
            _narrowOwner.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            _narrowOwner.Children.Add(button);
        }
        SetRow(_narrowOwner, 1);
        body.Children.Add(_narrowOwner);
        var ownerBar = new Grid { ColumnSpacing = 20, Visibility = fieldMember.HasValue ? Visibility.Collapsed : Visibility.Visible };
        ownerBar.ColumnDefinitions.Add(new());
        ownerBar.ColumnDefinitions.Add(new());
        ownerBar.Children.Add(_funds);
        SetColumn(rightTabs, 1);
        ownerBar.Children.Add(rightTabs);
        SetRow(ownerBar, 2);
        body.Children.Add(ownerBar);
        SetRow(panes, 3);
        body.Children.Add(panes);
        _status.TextWrapping = TextWrapping.Wrap;
        _status.Margin = new Thickness(0, 6, 0, 0);
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        Availability("");
        SetRow(_batchBar, 4);
        body.Children.Add(_batchBar);
        SetRow(_status, 5);
        body.Children.Add(_status);

        void SelectPane(bool showPocket, bool? storage = null)
        {
            if (_busy) return;
            CancelClick();
            DismissDetail();
            if (_showPocket != showPocket || (storage is bool next && _showStorage != next))
                ClearBatchSelection();
            _showPocket = showPocket;
            if (storage is bool selected) _showStorage = selected;
            ArrangePanes(body.ActualWidth);
        }

        void ArrangePanes(double width)
        {
            if (_fieldMember.HasValue)
            {
                if (panes.ColumnDefinitions.Count != 1)
                {
                    panes.ColumnDefinitions.Clear(); panes.ColumnDefinitions.Add(new());
                    SetColumn(rightPane, 0);
                }
                _bag.Root.Visibility = divider.Visibility = _narrowOwner.Visibility = _members.Visibility = pocketTitle.Visibility = _storage.Root.Visibility = Visibility.Collapsed;
                rightPane.Visibility = _pocket.Root.Visibility = Visibility.Visible;
                return;
            }
            bool hasParty = _inn.Members.Length > 0;
            bool hasStorage = _moveStorage is not null && _inventory?.Storage is not null;
            bool noPartyStorage = hasStorage && !hasParty;
            double paneMinimum = Math.Max(360, ResponsiveLayout.TextWidth(FontRole.Input, 16)*22);
            bool sideBySide = !noPartyStorage && ResponsiveLayout.CanSplit(this, Math.Max(0,width-32), paneMinimum, paneMinimum, panes.ColumnSpacing);
            // All selected cards share one source. Keep that source visible when
            // the two-column layout collapses, without changing the right tab's
            // preference when the selection came from the bag.
            if (!sideBySide && _batch.Count > 0)
            {
                var source = _batch.Keys.First();
                _showPocket = source.FromStorage || source.Owner.HasValue;
                if (_showPocket) _showStorage = source.FromStorage;
            }
            string heading = sideBySide ? (startStorage ? "カード置場" : "荷物袋")
                : noPartyStorage || (_showPocket && _showStorage && hasStorage) ? "カード置場"
                : _showPocket ? "所有カード" : "荷物袋";
            if (title.Text != heading)
            {
                title.Text = heading;
                updateTitle?.Invoke(heading);
            }
            if (panes.ColumnDefinitions.Count != (sideBySide ? 2 : 1))
            {
                panes.ColumnDefinitions.Clear();
                panes.ColumnDefinitions.Add(new());
                if (sideBySide) panes.ColumnDefinitions.Add(new());
                SetColumn(rightPane, sideBySide ? 1 : 0);
            }
            divider.Visibility = sideBySide ? Visibility.Visible : Visibility.Collapsed;
            _narrowOwner.Visibility = sideBySide || noPartyStorage ? Visibility.Collapsed : Visibility.Visible;
            _storageView!.Visibility = hasStorage ? Visibility.Visible : Visibility.Collapsed;
            bool showRightTabs = sideBySide && hasStorage && hasParty;
            rightTabs.Visibility = showRightTabs ? Visibility.Visible : Visibility.Collapsed;
            SetColumnSpan(_funds, showRightTabs ? 1 : 2);
            bagTitle.Visibility = pocketTitle.Visibility = sideBySide ? Visibility.Visible : Visibility.Collapsed;
            _bag.Root.Visibility = !noPartyStorage && (sideBySide || !_showPocket) ? Visibility.Visible : Visibility.Collapsed;
            rightPane.Visibility = noPartyStorage || sideBySide || _showPocket ? Visibility.Visible : Visibility.Collapsed;
            _pocket.Root.Visibility = noPartyStorage || (_showStorage && hasStorage) ? Visibility.Collapsed : Visibility.Visible;
            _storage.Root.Visibility = (_showStorage || noPartyStorage) && hasStorage ? Visibility.Visible : Visibility.Collapsed;
            // A pane which can no longer be displayed must not leave
            // actionable selections or a delayed long press behind.
            if (_batch.Keys.Any(source => !IsBatchSourceVisible(source))) ClearBatchSelection();
            if (_press is { } press && !IsBatchSourceVisible(press.Source)) FinishPress();
            UpdatePaneButtons();
        }
        _arrange = () => ArrangePanes(body.ActualWidth);
        body.SizeChanged += (_, args) => ArrangePanes(args.NewSize.Width);
        ArrangePanes(0);
        Children.Add(IndexPage(body));
        Loaded += async (_, _) =>
        {
            NumericDisplay.OperationModeChanged -= OnUtilitySearchModeChanged;
            NumericDisplay.OperationModeChanged += OnUtilitySearchModeChanged;
            NumericDisplay.Changed -= OnEffectiveInventoryDisplayChanged;
            NumericDisplay.Changed += OnEffectiveInventoryDisplayChanged;
            ++_inventoryDisplayEpoch;
            _back.IsEnabled = false;
            await ReloadAsync(preferredMember: startMember);
            _back.IsEnabled = true;
        };
        AddHandler(PointerMovedEvent, new PointerEventHandler((_, args) => TrackDrag(args)), true);
        AddHandler(PointerReleasedEvent, new PointerEventHandler(async (_, args) => await EndDragAsync(args)), true);
        PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Windows.System.VirtualKey.Escape || _busy || args.KeyStatus.WasKeyDown) return;
            if (_batch.Count > 0) { ClearBatchSelection(); args.Handled = true; return; }
            if (!_adventureInventory) return;
            if (_detail is not null) { DismissDetail(); args.Handled = true; return; }
            if (DetailInspector.IsOpen(this) || XamlRoot is not { } root ||
                VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Any(popup => popup.IsOpen)) return;
            args.Handled = true;
            PadNavigation.Activate(_back);
        };
        Loaded += (_, _) => NumericDisplay.OperationModeChanged += DrawFunds;
        Unloaded += (_, _) => NumericDisplay.OperationModeChanged -= DrawFunds;
        Unloaded += (_, _) =>
        {
            NumericDisplay.OperationModeChanged -= OnUtilitySearchModeChanged;
            NumericDisplay.Changed -= OnEffectiveInventoryDisplayChanged;
            _inventoryDisplayRefreshNeeded = false;
            ++_inventoryDisplayEpoch;
            CancelClick(); DismissDetail(); FinishPress(); ClearBatchSelection();
        };
    }

    private void UpdatePaneButtons()
    {
        Mark(_bagView, !_showPocket);
        Mark(_pocketView, _showPocket && !_showStorage);
        Mark(_storageView, _showPocket && _showStorage);
        Mark(_pocketRight, !_showStorage);
        Mark(_storageRight, _showStorage);

        static void Mark(Button button, bool active)
        {
            MarkIndexTab(button, active);
            AutomationProperties.SetItemStatus(button, active ? "表示中" : "");
        }
    }

    private async Task ReloadAsync(string? notice = null, bool resetMember = true, int? preferredMember = null)
    {
        try
        {
            Availability(_fieldMember.HasValue ? "所有カードを読み込んでいます…" : "荷物袋を読み込んでいます…");
            var (inn, inventory) = await _read();
            if (inventory.Pockets.Length != inn.Members.Length)
                throw new LocalizedException(L.Get("Error.InventoryChanged"));
            _inn = inn;
            _member = Math.Clamp(resetMember ? preferredMember ?? 0 : _member, 0, Math.Max(0, inn.Members.Length - 1));
            if (resetMember)
                _kind = inventory.Pockets.ElementAtOrDefault(_member) is { Length: > 0 } pocket
                    ? Math.Max(0, Array.IndexOf(Kinds, pocket[0].Kind)) : 0;
            Apply(inventory);
            var availability = _fieldMember.HasValue ? null : _move is null ? "冒険中のカード移動には未対応です。"
                : _adventureInventory ? "キャンプでは技能カードのみ移動できます。"
                : inventory.HasCheckpoint ? "冒険を中断している間はカードや資金を移せません。"
                : inventory.Storage is not null && inn.Members.Length == 0 ? "パーティがいないため、カード置場からの移動はできません。"
                : null;
            Availability(availability ?? "");
            if (notice is not null) Feedback(notice, InfoBarSeverity.Warning);
        }
        catch (InnConflictException error) { Availability(""); Feedback(ErrorMessages.Describe(error), InfoBarSeverity.Error, error); }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceWarning("Inventory load failed: {0}", error.Message);
            Availability("");
            Feedback(L.Get("Error.InventoryLoad"), InfoBarSeverity.Error, error);
        }
    }

    private void Apply(InventoryView inventory)
    {
        if (inventory.Pockets.Length != _inn.Members.Length)
            throw new LocalizedException(L.Get("Error.InventoryChanged"));
        ClearBatchSelection();
        _inventory = inventory; UpdateInformantAvailability();
        if (inventory.Storage is null)
        {
            _showStorage = false;
            if (_inn.Members.Length == 0) _showPocket = false;
        }
        bool canShowMetadata = inventory.Backpack.Concat(inventory.Pockets.SelectMany(cards => cards))
            .Concat(inventory.Storage ?? []).Any(card => card.HasRarity);
        _bag.SetMetadataAvailable(canShowMetadata);
        _pocket.SetMetadataAvailable(canShowMetadata);
        _storage.SetMetadataAvailable(canShowMetadata);
        ApplyUtilitySearchMode();
        _storageCount.Text = $"{(inventory.Storage ?? []).Sum(card => (long)card.Quantity)}枚";
        _bagCount.Text = $"{inventory.Backpack.Sum(card => (long)card.Quantity)}枚";
        _bagView.Content = $"荷物袋 {_bagCount.Text}";
        AutomationProperties.SetHelpText(_bagView, _bagCount.Text);
        DrawSelectors();
        DrawCards(_bag, null);
        DrawCards(_pocket, _member);
        DrawCards(_storage, null);
        DrawFunds();
        _arrange();
    }

    private void DrawFunds()
    {
        _funds.Children.Clear();
        _funds.Visibility = _setMoney is not null && _inn.MaxMoney is not null ? Visibility.Visible : Visibility.Collapsed;
        if (_funds.Visibility == Visibility.Collapsed) return;
        var balances = new CommunityToolkit.WinUI.Controls.WrapPanel
        {
            Orientation = Orientation.Horizontal, HorizontalSpacing = 12, VerticalSpacing = 4
        };
        balances.Children.Add(Text($"共有資金 {StatusBar.FormatMoney(_inn.SharedMoney)}", 15, Ink));
        if (_inn.Members.Length > 0)
            balances.Children.Add(Text($"所持金 {StatusBar.FormatMoney(_inn.PartyMoney)}", 15, Ink));
        if (PartyFundsDialog.IsAvailable(_inn))
        {
            bool party = _inn.Members.Length > 0;
            var button = Button(party ? "振り分け" : "変更", ButtonRole.Standard,
                accessibleName: party ? "資金の振り分け" : "資金の変更");
            button.IsEnabled = !_busy;
            PadNavigation.Bind(button, async () => await EditFundsAsync());
            balances.Children.Add(button);
        }
        _funds.Children.Add(balances);
    }

    private async Task EditFundsAsync()
    {
        if (_busy || _setMoney is null || XamlRoot is not { } root || _inventory is null) return;
        _busy = true; UpdateInformantAvailability();
        _back.IsEnabled = false;
        try
        {
            string revision = _inventory.Revision;
            var change = await PartyFundsDialog.ShowAsync(root, _inn);
            if (change is null || !change.IsCurrent || !IsLoaded) return;
            if (_inventory?.Revision != revision) throw new InnConflictException("資金の情報が更新されました。");
            if (change.SharedMoney is int shared)
            {
                if (_setUtilityFunds is null) return;
                _inn = await _setUtilityFunds(revision, shared, change.Money);
            }
            else _inn = await _setMoney(revision, change.Money);
            await ReloadAsync(change.IsDirect ? "資金を変更しました。" : "資金を振り分けました。", resetMember: false);
        }
        catch (InnConflictException)
        {
            await ReloadAsync("他の操作で宿が更新されたため、資金を読み直しました。金額を選び直してください。", resetMember: false);
        }
        catch (Exception error) { Feedback(L.Format("Error.MoveFunds", ErrorMessages.Describe(error)), InfoBarSeverity.Error, error); }
        finally { _busy = false; UpdateInformantAvailability(); _back.IsEnabled = true; DrawFunds(); }
    }

    private sealed record MemberSelector(string Name, string? Portrait, Button Button, TextBlock Caption);

    private void DrawSelectors()
    {
        CancelClick();
        _members.Visibility = _kinds.Visibility = _inn.Members.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        bool rosterChanged = _memberSelectors.Count != _inn.Members.Length ||
            _memberSelectors.Where((selector, slot) => selector.Name != _inn.Members[slot] ||
                selector.Portrait != _inn.MemberPortraits.ElementAtOrDefault(slot)).Any();
        if (rosterChanged)
        {
            _members.Children.Clear();
            _memberSelectors.Clear();
            for (int slot = 0; slot < _inn.Members.Length; slot++)
            {
                int target = slot;
                string name = _inn.Members[slot];
                string? portraitPath = _inn.MemberPortraits.ElementAtOrDefault(slot);
                var portrait = RegistrationScreen.PortraitPicture(portraitPath);
                portrait.Width = portrait.Height = 26;
                portrait.HorizontalAlignment = HorizontalAlignment.Center;
                portrait.IsHitTestVisible = false;
                var caption = Text(name, 13, Ink, role: FontRole.CardCaption);
                caption.TextAlignment = TextAlignment.Center;
                caption.MaxLines = 1;
                caption.TextWrapping = TextWrapping.NoWrap;
                caption.TextTrimming = TextTrimming.CharacterEllipsis;
                var face = new StackPanel { Spacing = 2, Children = { portrait, caption } };
                var button = Button(name, () => SelectMember(target), accessibleName: name);
                button.Padding = new Thickness(2);
                button.Content = face;
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                AutomationProperties.SetAutomationId(button, $"InventoryPocketMember{slot}");
                SetColumn(button, slot);
                _members.Children.Add(button);
                _memberSelectors.Add(new(name, portraitPath, button, caption));
                DetailInspector.Bind(button, () => !_busy && (_inspectMember is { } open ? open(button, target)
                    : InspectorData.ShowInn(button, _inn, target, existing: _inventory)));
            }
        }

        _dropTargets.Clear();
        for (int slot = 0; slot < _memberSelectors.Count; slot++)
        {
            int target = slot;
            StyleMemberSelection(slot);
            _dropTargets.Add(new(_memberSelectors[slot].Button, () => target));
        }
        _dropTargets.Add(new(_pocketView, () => _member));
        _dropTargets.Add(new(_bagView, null));
        _dropTargets.Add(new(_pocket.Root, () => _member));
        _dropTargets.Add(new(_bag.Root, null));
        DrawKindTabs();
    }

    private void StyleMemberSelection(int slot)
    {
        var selector = _memberSelectors[slot];
        bool selected = slot == _member;
        ApplyRaisedButtonPalette(selector.Button, primary: false, selected: selected);
        selector.Caption.Foreground = Ink;
        selector.Caption.FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        AutomationProperties.SetItemStatus(selector.Button, selected ? "選択中" : "");
    }

    private void DrawKindTabs()
    {
        _kinds.Children.Clear();
        _kinds.ColumnDefinitions.Clear();
        for (int i = 0; i < Kinds.Length; i++)
        {
            int kind = i;
            _kinds.ColumnDefinitions.Add(new());
            int count = _inventory?.Pockets.ElementAtOrDefault(_member)?.Count(card => card.Kind == Kinds[kind]) ?? 0;
            var button = Button($"{KindNames[i]} {count}", ButtonRole.Standard, () =>
            {
                CancelClick();
                DismissDetail();
                if (_kind != kind) ClearBatchSelection();
                _kind = kind;
                DrawKindTabs();
                _pocket.ResetScroll();
                DrawCards(_pocket, _member);
            }, accessibleName: KindNames[i]);
            button.FontSize = UiFonts.Size(FontRole.Button, 14);
            button.Padding = new Thickness(1, 3, 1, 2);
            button.MinHeight = 36;
            button.BorderThickness = new Thickness(0, 0, 0, 3);
            ApplySelectionPalette(button, _kind == i, tab: true);
            AutomationProperties.SetItemStatus(button, _kind == i ? "選択中" : "");
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            SetColumn(button, i);
            _kinds.Children.Add(button);
        }
    }

    private void SelectMember(int slot)
    {
        if (_fieldMember.HasValue || slot == _member || _busy) return;
        CancelClick();
        DismissDetail();
        ClearBatchSelection();
        int previous = _member;
        _member = slot;
        StyleMemberSelection(previous);
        StyleMemberSelection(slot);
        DrawKindTabs();
        _pocket.ResetScroll();
        DrawCards(_pocket, slot);
    }

    private void WheelMember(PointerRoutedEventArgs args)
    {
        int delta = args.GetCurrentPoint(this).Properties.MouseWheelDelta;
        int count = _inn.Members.Length;
        if (_inventory is null || count < 2 || delta == 0 || _press is not null) return;
        args.Handled = true;
        SelectMember((_member + (delta < 0 ? 1 : count - 1)) % count);
    }

    private void RedrawFiltered(Pane pane, int? owner)
    {
        // A changed filter must not leave unseen cards selected for a move.
        ClearBatchSelection();
        DrawCards(pane, owner);
    }

    private void DrawCards(Pane pane, int? owner)
    {
        CancelClick();
        DismissDetail();
        pane.Cards.Children.Clear();
        pane.BatchCards.Clear();
        if (_inventory is null) return;
        bool fromStorage = pane == _storage;
        var sourceCards = fromStorage ? _inventory.Storage ?? []
            : owner is int slot
                ? (_inventory.Pockets.ElementAtOrDefault(slot) ?? []).Where(card => card.Kind == Kinds[_kind]).ToArray()
                : _inventory.Backpack;
        pane.SetEmptySource(sourceCards.Length == 0);
        IEnumerable<InventoryCard> cards = sourceCards;
        string query = pane.Search.Text.Trim();
        if (query.Length > 0)
            cards = cards.Where(card => MatchesInventoryQuery(card, query, pane.SearchKeycodes && NumericDisplay.UtilityEnabled));
        if (pane.Kind?.SelectedIndex > 0)
            cards = cards.Where(card => card.Kind == Kinds[pane.Kind.SelectedIndex - 1]);
        if (pane.Rarity.SelectedIndex is > 0 and <= 3)
            cards = cards.Where(card => card.Rarity == Rarities[pane.Rarity.SelectedIndex - 1]);
        else if (pane.Rarity.SelectedIndex > 3)
            cards = cards.Where(card => RarityRank(card) < 0);
        cards = pane.Sort.SelectedItem switch
        {
            "名前順" => cards.OrderBy(card => card.Name, StringComparer.CurrentCulture),
            "種類順" => cards.OrderBy(card => Array.IndexOf(Kinds, card.Kind)),
            "技能レベル順" => cards.OrderBy(card => !card.SkillLevel.HasValue).ThenBy(card => card.SkillLevel),
            "レア度順" => cards.OrderByDescending(RarityRank),
            _ => cards
        };
        string revision = _inventory.Revision;
        var visibleCards = cards.ToArray();
        var visibleAnchors = new FrameworkElement?[visibleCards.Length];
        for (int i = 0; i < visibleCards.Length; i++)
            pane.Cards.Children.Add(CreateCard(pane, visibleCards[i], owner, revision, _cardSize, fromStorage, visibleCards, visibleAnchors, i));
        pane.Empty.Text = sourceCards.Length == 0 ? "カードがありません。"
            : pane.Cards.Children.Count == 0 ? "一致するカードがありません。" : "";
        pane.ArrangeCards();
    }

    private static int RarityRank(InventoryCard card) => Array.IndexOf(Rarities, card.Rarity);

    internal static bool IsDepleted(InventoryCard card, int? owner) =>
        card.Remaining == 0 && (card.Kind is "item" or "beast" || (card.Kind == "skill" && owner is not null));

    private Grid CreateCard(Pane pane, InventoryCard card, int? owner, string revision, double size, bool fromStorage,
        InventoryCard[] visibleCards, FrameworkElement?[] visibleAnchors, int selected)
    {
        bool depleted = IsDepleted(card, owner);
        var face = CreateInventoryFace(card, depleted);
        var button = face.CreateButton();
        AutomationProperties.SetItemStatus(button, depleted ? "使用不可" : card.Uses.Description);
        string location = fromStorage ? "storage" : owner is null ? "bag" : $"member-{owner}";
        AutomationProperties.SetAutomationId(button, $"inventory-{location}-{card.Kind}-{card.Index}");
        var source = new DraggedCard(card, owner, revision, fromStorage);
        pane.BatchCards.Add((source, button));
        if (_batch.ContainsKey(source)) _batch[source] = button;
        UpdateBatchCard(button, source);
        var menu = CreateCardMenu(button, source);
        visibleAnchors[selected] = button;
        DetailInspector.Bind(button, () => !_busy && _batch.Count == 0 && _inventory?.Revision == revision &&
            DetailInspector.ShowCards(button, visibleCards.Select((item, i) => InspectorData.Card(item, owner,
                i == selected ? () => menu.ShowAt(button) : null)).ToArray(), selected, i => visibleAnchors[i]));
        bool pointerClick = false;
        button.AddHandler(PointerPressedEvent, new PointerEventHandler((_, args) =>
        {
            var point = args.GetCurrentPoint(button);
            if (!point.Properties.IsLeftButtonPressed &&
                !(args.Pointer.PointerDeviceType == PointerDeviceType.Touch && point.IsInContact)) return;
            if (_busy) { args.Handled = true; return; }
            pointerClick = true;
            FinishPress();
            button.CapturePointer(args.Pointer);
            _press = new(source, button, args.Pointer.PointerId, args.GetCurrentPoint(this).Position,
                () => button.DispatcherQueue.TryEnqueue(() => pointerClick = false))
            {
                SelectOnRelease = _batch.Count > 0 ||
                    (!_adventureInventory && args.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Control))
            };
            if (!_press.SelectOnRelease && CanChooseForBatch(source)) _ = WaitForHoldAsync(_press);
        }), true);
        void ActivateCard()
        {
            if (_busy || _inventory?.Revision != source.Revision) return;
            if (_batch.Count > 0) ToggleBatchSelection(button, source);
            else ShowDetail(button, source);
        }
        button.Click += (_, _) => { if (!pointerClick) ActivateCard(); };
        PadNavigation.Register(button, () =>
        {
            if (_press is not null) return;
            CancelClick();
            ActivateCard();
        });
        button.PointerCaptureLost += (_, args) =>
        {
            if (_press is not { } press || press.PointerId != args.Pointer.PointerId) return;
            button.DispatcherQueue.TryEnqueue(() =>
            {
                if (ReferenceEquals(_press, press)) FinishPress();
            });
        };
        return face.Frame(button, size);
    }

    private MenuFlyout CreateCardMenu(Button button, DraggedCard source)
    {
        var menu = new MenuFlyout();
        var detail = new MenuFlyoutItem { FontFamily = UiFonts.For(FontRole.MenuItem), Text = "カードの詳細" };
        detail.Click += (_, _) => ShowDetail(button, source);
        var copy = new MenuFlyoutItem { FontFamily = UiFonts.For(FontRole.MenuItem), Text = "カード名をコピー" };
        copy.Click += (_, _) =>
        {
            try
            {
                var data = new DataPackage();
                data.SetText(source.Card.Name);
                Clipboard.SetContent(data);
                Feedback($"「{source.Card.Name}」をコピーしました。", InfoBarSeverity.Success);
            }
            catch (Exception error)
            {
                System.Diagnostics.Trace.TraceWarning("Could not copy card name: {0}", error);
                Feedback("カード名をコピーできませんでした。", InfoBarSeverity.Error);
            }
        };
        menu.Items.Add(detail);
        menu.Items.Add(copy);
        var select = new MenuFlyoutItem { FontFamily = UiFonts.For(FontRole.MenuItem), Text = "複数選択" };
        select.Click += (_, _) => ToggleBatchSelection(button, source);
        if (_moveMany is not null || _moveStorageMany is not null) menu.Items.Add(select);

        MenuFlyoutItemBase? move = null;
        if (OffersMemberMove(source) && source.Owner is not null)
        {
            var putBack = new MenuFlyoutItem { FontFamily = UiFonts.For(FontRole.MenuItem), Text = "荷物袋に戻す" };
            putBack.Click += async (_, _) => await MoveAsync(source, null);
            move = putBack;
        }
        else if (OffersMemberMove(source) && _inn.Members.Length > 0 && !source.FromStorage)
        {
            var destinations = new MenuFlyoutSubItem { Text = "仲間に渡す" };
            foreach (var (name, slot) in _inn.Members.Select((name, slot) => (name, slot)))
            {
                var item = new MenuFlyoutItem { FontFamily = UiFonts.For(FontRole.MenuItem), Text = $"{slot + 1}. {name}" };
                item.Click += async (_, _) => await MoveAsync(source, slot);
                destinations.Items.Add(item);
            }
            move = destinations;
        }
        MenuFlyoutItem? storageMove = null;
        if (OffersStorageMove(source))
        {
            storageMove = new MenuFlyoutItem { FontFamily = UiFonts.For(FontRole.MenuItem), Text = StorageMoveLabel(source) };
            storageMove.Click += async (_, _) => await MoveStorageAsync(source);
        }
        if (move is not null || storageMove is not null) menu.Items.Add(new MenuFlyoutSeparator());
        if (move is not null) menu.Items.Add(move);
        if (storageMove is not null) menu.Items.Add(storageMove);
        AddDisposalMenu(menu, source, button, separator: true);
        menu.Opening += (_, _) =>
        {
            CancelClick();
            DismissDetail();
            select.IsEnabled = CanChooseForBatch(source);
            if (move is not null) move.IsEnabled = _batch.Count == 0 && CanMove(source);
            if (storageMove is not null) storageMove.IsEnabled = _batch.Count == 0 && CanMoveStorage(source);
        };
        return menu;
    }

    internal static CardFace CreateInventoryFace(InventoryCard card, bool depleted)
    {
        var face = new CardFace(card.Name, CreateCardArt(card), status: depleted ? "使用不可" : "",
            uses: card.Uses, count: card.Quantity > 1 ? $"×{card.Quantity}" : "");
        face.SetState(unavailable: depleted);
        return face;
    }

    private static FrameworkElement CreateCardArt(InventoryCard card)
    {
        var art = new Grid();
        var symbol = Icon(card.Kind switch { "skill" => Symbol.Tag, "beast" => Symbol.Favorite, _ => Symbol.ShowBcc });

        art.Children.Add(symbol);
        if (card.Image is { Length: > 0 } || card.ImageLayers is { Length: > 0 })
        {
            var picture = new Image { Stretch = Stretch.Uniform };
            art.Children.Add(picture);
            bool loadStarted = false;
            picture.Loaded += async (_, _) =>
            {
                if (loadStarted) return;
                loadStarted = true;
                try
                {
                    if (await ScenarioImageLayers.ComposeAsync(card.ImageLayers, portrait: false) is { } composite)
                    {
                        art.Margin = new Thickness(-2);
                        var plane = ScenarioArtViewport.Menu(composite)!;
                        art.Children.Remove(picture);
                        art.Children.Add(plane);
                    }
                    else if (card.Image is { Length: > 0 } bytes)
                    {
                        using var stream = new MemoryStream(bytes, writable: false);
                        picture.Source = await ScenarioImages.ReadCardArtAsync(stream, 132, cardMask: true);
                    }
                    else return;
                    symbol.Visibility = Visibility.Collapsed;
                }
                catch (Exception error) { System.Diagnostics.Trace.TraceWarning("Card artwork: {0}", error.Message); }
            };
        }
        return art;
    }

    private void ShowDetail(Button button, DraggedCard source)
    {
        if (_busy || _batch.Count > 0 || _inventory?.Revision != source.Revision) return;
        DismissDetail();
        var card = source.Card;
        int? target = source.Owner is null ? _member : null;
        var name = Text(card.Name, 22, Ink, role: FontRole.Heading);
        name.TextWrapping = TextWrapping.Wrap;
        var labels = new List<string> { KindNames[Array.IndexOf(Kinds, card.Kind)] };
        if (card.Kind == "skill" && card.HasRarity)
            labels.Add(card.SkillLevel is int level ? $"Lv. {level}" : "レベル不明");
        if (card.HasRarity) labels.Add(RarityRank(card) is int rank && rank >= 0 ? RarityNames[rank] : "レア度不明");
        if (card.Uses.Description.Length > 0) labels.Add(card.Uses.Description);
        if (IsDepleted(card, source.Owner)) labels.Add("使用不可");
        // Keep each metadata label whole at 150%: Japanese otherwise wraps
        // a single trailing glyph (e.g. 満タン) onto a second line.
        var caption = new CommunityToolkit.WinUI.Controls.WrapPanel { HorizontalSpacing = 12, VerticalSpacing = 4 };
        foreach (var label in labels) caption.Children.Add(Text(label, 15, Muted));
        var description = Text(card.Description.Trim(), 16, Ink);
        description.TextWrapping = TextWrapping.Wrap;
        var descriptionStack = new StackPanel { Spacing = 5, Children = { description } };
        if (NumericDisplay.ShowNumbers && card.Numeric is { } numeric)
            descriptionStack.Children.Add(NumericInspector.Card(numeric));
        var textScroll = new ScrollViewer { MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var move = DetailAction(source.Owner is not null ? "荷物袋に戻す"
            : _inn.Members.ElementAtOrDefault(_member) is { } member ? $"{member}に渡す" : "仲間に渡す");
        move.IsEnabled = CanMove(source);
        EmphasizeAction(move,true);
        PadNavigation.Bind(move, async () => await MoveAsync(source, target));
        bool offersDisposal = OffersDisposal(source);
        if (!offersDisposal) textScroll.Content = descriptionStack;
        // Keep long labels readable at the enlarged button font.
        double detailWidth = Math.Min(Math.Max(250, UiFonts.Size(FontRole.Button, 18) * 11 + 30),
            Math.Max(125, ActualWidth - 55));
        var stack = new StackPanel { Width = detailWidth, Spacing = 7,
            Children = { name, caption, offersDisposal ? (FrameworkElement)descriptionStack : textScroll } };
        // The moves are peer actions, not a default/secondary decision. Keep
        // the geometry independent of the destination and of disposal support.
        static Button DetailAction(string label, bool opensMenu = false)
        {
            var action = Button(label, ButtonRole.Standard);
            action.MinHeight = ButtonHeight(ButtonRole.Primary); // 40 epx hit target
            action.HorizontalAlignment = HorizontalAlignment.Stretch;
            action.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            AutomationProperties.SetName(action, label);
            var text = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                FontFamily = action.FontFamily, FontSize = action.FontSize,
                FontWeight = action.FontWeight, CharacterSpacing = action.CharacterSpacing };
            if (opensMenu)
            {
                // The existing MenuFlyout is anchored to the card after its
                // detail flyout closes; retain that gamepad-safe route and the
                // WinUI drop-down chevron affordance without nesting flyouts.
                text.Margin = new Thickness(20, 0, 20, 0);
                var icon = new FontIcon { FontFamily = new FontFamily("Segoe MDL2 Assets"), Glyph = "\uE70D",
                    FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 4),
                    IsHitTestVisible = false };
                action.Content = new Grid { Children = { text, icon } };
            }
            else action.Content = text;
            return action;
        }
        if (_fieldUse is not null && source.Owner == _fieldMember && card.Kind is "item" or "skill")
        {
            var use = DetailAction("使う");
            use.IsEnabled = _canFieldUse?.Invoke(card) == true;
            EmphasizeAction(use,true);
            PadNavigation.Bind(use, () =>
            {
                if (!use.IsEnabled || _detail is not { } closing || _busy || _inventory?.Revision != source.Revision) return;
                closing.Closed += (_, _) => DispatcherQueue.TryEnqueue(() =>
                {
                    if (IsLoaded && !_busy && _inventory?.Revision == source.Revision) _fieldUse(card);
                });
                DismissDetail();
            });
            stack.Children.Add(use);
        }
        if (OffersStorageMove(source))
        {
            var storageMove = DetailAction(StorageMoveLabel(source));
            storageMove.IsEnabled = CanMoveStorage(source);
            EmphasizeAction(storageMove,true);
            PadNavigation.Bind(storageMove, async () => await MoveStorageAsync(source));
            stack.Children.Add(storageMove);
            if (!storageMove.IsEnabled)
            {
                string reason = MoveUnavailableReason(source);
                var unavailable = Text(reason, 14, Muted);
                unavailable.TextWrapping = TextWrapping.Wrap;
                stack.Children.Add(unavailable);
            }
        }
        if (OffersMemberMove(source) && !source.FromStorage && !(source.Owner is null && _showStorage))
        {
            stack.Children.Add(move);
            if (!move.IsEnabled) stack.Children.Add(Text(MoveUnavailableReason(source), 14, Muted));
        }
        var point = button.CoordinatesFrom(this);
        double popupWidth = detailWidth + 30;
        bool narrow = _narrowOwner.Visibility == Visibility.Visible;
        bool rightCard = source.FromStorage || source.Owner is not null;
        double leftEdge = !narrow && rightCard && _inn.Members.Length > 0 ? ActualWidth / 2 : 0;
        double rightEdge = !narrow && !rightCard ? ActualWidth / 2 : ActualWidth;
        double availableRight = rightEdge - point.X - button.ActualWidth;
        double availableLeft = point.X - leftEdge;
        var placement = availableRight >= popupWidth ? FlyoutPlacementMode.RightEdgeAlignedTop
            : availableLeft >= popupWidth ? FlyoutPlacementMode.LeftEdgeAlignedTop
            : point.Y > ActualHeight / 2 ? FlyoutPlacementMode.Top : FlyoutPlacementMode.Bottom;

        FrameworkElement body = stack;
        if (offersDisposal)
        {
            // The popup may be anchored above or below a card with much less
            // space than the full window. Keep the action visible and scroll
            // the card details and ordinary move controls within that space.
            var disposal = DetailAction("売却・破棄", opensMenu: true);
            AutomationProperties.SetAutomationId(disposal, "InventoryDisposalMenu");
            PadNavigation.Bind(disposal, () =>
            {
                if (_detail is not { } closingDetail) return;
                long modeVersion = NumericDisplay.ModeVersion;
                // The parent flyout must finish closing before the next
                // native popup opens, otherwise its light-dismiss can close
                // the menu too (particularly in narrow windows).
                closingDetail.Closed += (_, _) => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (!button.IsLoaded || !IsLoaded || _detail is not null || _busy || _batch.Count > 0 ||
                        _inventory?.Revision != source.Revision || modeVersion != NumericDisplay.ModeVersion) return;
                    var operations = new MenuFlyout();
                    var padMenu = new PadFlyoutMenu(operations, button, () => {});
                    _disposalPadMenu = padMenu;
                    AddDisposalMenu(operations, source, button, separator: false, padMenu);
                    operations.Closed += (_,_) => { if (_disposalPadMenu==padMenu) _disposalPadMenu=null; };
                    padMenu.Show();
                });
                DismissDetail();
            });
            double verticalSpace = placement switch
            {
                FlyoutPlacementMode.Top => point.Y,
                FlyoutPlacementMode.Bottom => ActualHeight - point.Y - button.ActualHeight,
                _ => ActualHeight - 40
            };
            var layout = new Grid { Width = detailWidth, RowSpacing = 7,
                MaxHeight = Math.Max(100, verticalSpace - 36) };
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            stack.Width = double.NaN;
            var scroll = new ScrollViewer { Content = stack,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            layout.Children.Add(scroll);
            Grid.SetRow(disposal, 1);
            layout.Children.Add(disposal);
            body = layout;
        }
        var flyout = new Flyout { Content = body, Placement = placement, OverlayInputPassThroughElement = this };
        var style = new Style(typeof(FlyoutPresenter));
        style.Setters.Add(new Setter(Control.BackgroundProperty, PopupPaper));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, Edge));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(13)));
        flyout.FlyoutPresenterStyle = style;
        flyout.Closed += (_, _) =>
        {
            if (_detail != flyout) return;
            _detailFace?.SetSelected(false);
            _detailFace = null;
            _detail = null;
        };
        _detail = flyout;
        _detailFace = button.Content as CardFace;
        _detailFace?.SetSelected(true);
        flyout.ShowAt(button);
    }

    private bool IsBatchSourceVisible(DraggedCard source)
    {
        var pane = source.FromStorage ? _storage : source.Owner.HasValue ? _pocket : _bag;
        if (source.Owner is int owner && owner != _member) return false;
        // The right column itself collapses in the narrow bag layout. Its
        // child roots can still have Visibility.Visible, so inspect ancestors.
        for (DependencyObject? element = pane.Root; element is not null && element != this;
             element = VisualTreeHelper.GetParent(element))
            if (element is UIElement { Visibility: Visibility.Collapsed }) return false;
        return true;
    }

    private bool CanChooseForBatch(DraggedCard source) => IsBatchSourceVisible(source) &&
        ((_moveMany is not null && CanMove(source)) ||
        (_moveStorageMany is not null && CanMoveStorage(source)));

    private async Task WaitForHoldAsync(CardPress press)
    {
        await Task.Delay(HoldSelectMilliseconds);
        if (!ReferenceEquals(_press, press) || press.Moved || press.Dragging ||
            _batch.Count != 0 || !CanChooseForBatch(press.Source)) return;
        press.Held = true;
        CancelClick();
        ToggleBatchSelection(press.Button, press.Source);
    }

    private static bool SameSource(DraggedCard a, DraggedCard b) =>
        a.Owner == b.Owner && a.FromStorage == b.FromStorage && a.Revision == b.Revision;

    private static long Quantity(DraggedCard source) => source.Owner is not null ? 1 : source.Card.BatchQuantity;
    private long BatchQuantity => _batch.Keys.Sum(Quantity);

    private void UpdateBatchCard(Button button, DraggedCard source)
    {
        bool? selected = _batch.Count > 0 && SameSource(_batch.Keys.First(), source) &&
            (_batch.ContainsKey(source) || CanChooseForBatch(source)) ? _batch.ContainsKey(source) : null;
        if (button.Content is CardFace face) face.SetBatchSelection(selected);
        string status = IsDepleted(source.Card, source.Owner) ? "使用不可" : source.Card.Uses.Description;
        AutomationProperties.SetItemStatus(button, selected switch
        {
            true => $"選択中 {Quantity(source)}枚",
            false => $"未選択 {Quantity(source)}枚",
            _ => status
        });
    }

    private void RefreshBatchMarks()
    {
        foreach (var pane in new[] { _bag, _pocket, _storage })
            foreach (var (source, button) in pane.BatchCards)
                UpdateBatchCard(button, source);
    }

    private void ToggleBatchSelection(Button button, DraggedCard source)
    {
        if (_busy) return;
        CancelClick();
        DismissDetail();
        if (_batch.Remove(source, out var previous))
        {
            if (_batch.Count == 0) RefreshBatchMarks();
            else UpdateBatchCard(previous, source);
            UpdateBatchBar();
            return;
        }
        if (!CanChooseForBatch(source))
        {
            Feedback(MoveUnavailableReason(source), InfoBarSeverity.Warning);
            return;
        }
        if (_batch.Count > 0 && !SameSource(_batch.Keys.First(), source))
        {
            Feedback("同じ移動元のカードを選択してください。移動元を変える場合は選択を解除してください。", InfoBarSeverity.Warning);
            return;
        }
        if (_batch.Count >= MaxBatchRows)
        {
            Feedback("一度に選択できるカードは128件までです。", InfoBarSeverity.Warning);
            return;
        }
        bool entering = _batch.Count == 0;
        _batch.Add(source, button);
        if (entering) RefreshBatchMarks();
        else UpdateBatchCard(button, source);
        UpdateBatchBar();
    }

    private void ClearBatchSelection()
    {
        if (_batch.Count == 0) return;
        _batch.Clear();
        RefreshBatchMarks();
        UpdateBatchBar();
    }

    private void UpdateInformantAvailability()
    {
        bool enabled=!_busy&&_inventory is not null&&_batch.Count==0;
        TryQueueInventoryDisplayRefresh();
    }

    private void UpdateBatchBar()
    {
        UpdateInformantAvailability();
        _batchBar.Visibility = _batch.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (_batch.Count == 0) return;
        _batchCount.Text = $"{BatchQuantity}枚選択中";
        AutomationProperties.SetHelpText(_batchCount, $"{_batch.Count}件。アイテムの山はすべて選択します。");
        var first = _batch.Keys.First();
        _batchMove.Content = first.FromStorage || first.Owner is not null ? "荷物袋へ移す" : "移動先を選ぶ";
        _batchMove.IsEnabled = _batchClear.IsEnabled = !_busy;
    }

    private async Task ChooseBatchDestinationAsync()
    {
        if (_busy || _batch.Count == 0) return;
        if (_batch.Keys.Any(source => !IsBatchSourceVisible(source)))
        {
            ClearBatchSelection();
            return;
        }
        var first = _batch.Keys.First();
        if (first.FromStorage || first.Owner is not null)
        {
            await MoveBatchAsync(first.Owner, storage: first.FromStorage);
            return;
        }
        var menu = new MenuFlyout();
        if (_moveStorageMany is not null && _inventory?.Storage is not null)
        {
            var storage = new MenuFlyoutItem { FontFamily = UiFonts.For(FontRole.MenuItem), Text = "カード置場へ預ける" };
            storage.Click += async (_, _) => await MoveBatchAsync(null, storage: true);
            menu.Items.Add(storage);
        }
        if (_moveMany is not null)
        {
            foreach (var (name, slot) in _inn.Members.Select((name, slot) => (name, slot)))
            {
                var item = new MenuFlyoutItem { FontFamily = UiFonts.For(FontRole.MenuItem), Text = $"{slot + 1}. {name}に渡す" };
                int target = slot;
                item.Click += async (_, _) => await MoveBatchAsync(target, storage: false);
                menu.Items.Add(item);
            }
        }
        if (menu.Items.Count > 0) menu.ShowAt(_batchMove);
    }

    private async Task MoveBatchAsync(int? target, bool storage)
    {
        if (_busy || _batch.Count == 0) return;
        // Re-check at the mutation entry point, including a destination menu
        // opened just before a layout change.
        if (_batch.Keys.Any(source => !IsBatchSourceVisible(source)))
        {
            ClearBatchSelection();
            return;
        }
        var sources = _batch.Keys.ToArray();
        var first = sources[0];
        if (sources.Any(source => !SameSource(first, source) ||
                (storage ? !CanMoveStorage(source) : !CanMove(source)))) return;
        if (!storage && (target is not int slot || slot < 0 || slot >= _inn.Members.Length || _moveMany is null)) return;
        if (storage && _moveStorageMany is null) return;
        long count = sources.Sum(Quantity);
        if (!storage && count > MaxMemberBatchQuantity)
        {
            Feedback("一度に移せるカードは1024枚までです。選択を減らしてください。", InfoBarSeverity.Warning);
            return;
        }
        string destination = storage ? first.FromStorage ? "荷物袋" : "カード置場"
            : first.Owner is not null ? "荷物袋" : _inn.Members[target!.Value];
        CancelClick();
        DismissDetail();
        _busy = true; UpdateInformantAvailability();
        _back.IsEnabled = false;
        UpdateBatchBar();
        try
        {
            // No per-card loop and no partial writes: one revision-checked engine request.
            var inventory = storage ? await _moveStorageMany!(sources) : await _moveMany!(sources, target!.Value);
            Apply(inventory);
            Feedback($"{count}枚のカードを{destination}へ移しました。", InfoBarSeverity.Success);
        }
        catch (InnConflictException)
        {
            ClearBatchSelection();
            await ReloadAsync("他の操作で宿が更新されたため、一覧を読み直しました。移すカードを選び直してください。", resetMember: false);
        }
        catch (Exception error)
        {
            // Engine validates the entire batch. Retain the selection so the player can adjust it.
            string reason = error is EngineFailure failure &&
                new[] { "技能カードの所持欄がいっぱいです。", "アイテムカードの所持欄がいっぱいです。",
                    "召喚獣カードの所持欄がいっぱいです。" }.FirstOrDefault(message =>
                        failure.Message.EndsWith(message, StringComparison.Ordinal)) is { } full
                ? full : ErrorMessages.Describe(error);
            Feedback(L.Format("Error.MoveCard", reason), InfoBarSeverity.Error);
        }
        finally
        {
            _busy = false; UpdateInformantAvailability();
            _back.IsEnabled = true;
            if (_batch.Count > 0) RefreshBatchMarks();
            UpdateBatchBar();
        }
    }

    private Point TrackDrag(PointerRoutedEventArgs args)
    {
        var position = args.GetCurrentPoint(this).Position;
        if (_press is not { } press || press.PointerId != args.Pointer.PointerId) return position;
        if (Math.Max(Math.Abs(position.X - press.Start.X), Math.Abs(position.Y - press.Start.Y)) >= DragThreshold)
            press.Moved = true;
        if (press.Held || press.SelectOnRelease || _batch.Count > 0 || press.Source.FromStorage || !CanMove(press.Source)) return position;
        if (!press.Dragging && press.Moved)
        {
            press.Dragging = true;
            press.Button.Opacity = 0.55;
            CancelClick();
            DismissDetail();
        }
        if (press.Dragging)
        {
            var target = CanMove(press.Source) ? DropTargetAt(press.Source, position) : null;
            if (press.Target != target)
            {
                if (press.Target is { } previous) previous.Element.Opacity = 1;
                press.Target = target;
                if (target is not null) target.Element.Opacity = 0.83;
            }
        }
        return position;
    }

    private async Task EndDragAsync(PointerRoutedEventArgs args)
    {
        if (_press is not { } press || press.PointerId != args.Pointer.PointerId) return;
        var position = TrackDrag(args);
        var target = press.Dragging && CanMove(press.Source) ? DropTargetAt(press.Source, position) : null;
        FinishPress();
        if (press.Held)
        {
            args.Handled = true;
            return;
        }
        // Even if the UI dispatcher was busy at the timer deadline, a stationary
        // long press must not fall through to the ordinary single-card action.
        if (!press.Moved && !press.SelectOnRelease && _batch.Count == 0 &&
            System.Diagnostics.Stopwatch.GetElapsedTime(press.PressedAt).TotalMilliseconds >= HoldSelectMilliseconds &&
            CanChooseForBatch(press.Source))
        {
            args.Handled = true;
            ToggleBatchSelection(press.Button, press.Source);
            return;
        }
        if (press.SelectOnRelease || _batch.Count > 0)
        {
            args.Handled = true;
            var hit = args.GetCurrentPoint(press.Button).Position;
            if (!press.Moved && new Rect(0, 0, press.Button.ActualWidth, press.Button.ActualHeight).Contains(hit))
                ToggleBatchSelection(press.Button, press.Source);
            return;
        }
        if (press.Dragging)
        {
            args.Handled = true;
            if (target is not null) await MoveAsync(press.Source, target.Member?.Invoke());
            return;
        }
        var local = args.GetCurrentPoint(press.Button).Position;
        if (new Rect(0, 0, press.Button.ActualWidth, press.Button.ActualHeight).Contains(local))
            await ClickCardAsync(press);
    }

    private async Task ClickCardAsync(CardPress press)
    {
        bool doubleClick = _pendingButton == press.Button && _pendingClick is { IsCancellationRequested: false };
        CancelClick();
        if (doubleClick)
        {
            if (press.Source.FromStorage || (press.Source.Owner is null && _showStorage))
                ShowDetail(press.Button, press.Source);
            else
                await MoveAsync(press.Source, press.Source.Owner is null ? _member : null);
            return;
        }
        using var click = new CancellationTokenSource();
        _pendingClick = click;
        _pendingButton = press.Button;
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(GetDoubleClickTime()), click.Token);
            if (press.Button.XamlRoot is not null && _press is not { Dragging: true }) ShowDetail(press.Button, press.Source);
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (_pendingClick == click) { _pendingButton = null; _pendingClick = null; }
        }
    }

    private string MoveUnavailableReason(DraggedCard source) =>
        _busy ? "処理中です。" : _inn.Members.Length == 0 ? "パーティがいないためカードを移せません。"
        : _inventory?.HasCheckpoint == true ? "冒険を中断している間はカードを移せません。"
        : _inventory?.Revision != source.Revision ? "カードの情報が更新されました。開き直してください。"
        : "このカードは移せません。";

    private bool OffersMemberMove(DraggedCard source) => _move is not null && (!_adventureInventory || source.Card.Kind == "skill");

    private bool CanMove(DraggedCard source) => OffersMemberMove(source) && !_busy && !source.FromStorage &&
        _inn.Members.Length > 0 && source.Card.Movable && _inventory is { HasCheckpoint: false } inventory
        && inventory.Revision == source.Revision;

    private bool OffersStorageMove(DraggedCard source) =>
        _moveStorage is not null && source.Owner is null && _inventory?.Storage is not null;

    private bool CanMoveStorage(DraggedCard source) => OffersStorageMove(source) && !_busy &&
        _inn.Members.Length > 0 && source.Card.Movable && _inventory is { HasCheckpoint: false } inventory
        && inventory.Revision == source.Revision;

    private static string StorageMoveLabel(DraggedCard source) => source.FromStorage
        ? (source.Card.Quantity > 1 ? "荷物袋へ1枚引き出す" : "荷物袋へ引き出す")
        : (source.Card.Quantity > 1 ? "カード置場に1枚預ける" : "カード置場に預ける");

    private async Task MoveStorageAsync(DraggedCard source)
    {
        CancelClick();
        DismissDetail();
        if (_batch.Count > 0 || _moveStorage is null || !CanMoveStorage(source)) return;
        _busy = true; UpdateInformantAvailability();
        _back.IsEnabled = false;
        try
        {
            Apply(await _moveStorage(source));
            Feedback(source.FromStorage ? $"「{source.Card.Name}」を荷物袋へ引き出しました。"
                : $"「{source.Card.Name}」をカード置場に預けました。", InfoBarSeverity.Success);
        }
        catch (InnConflictException)
        {
            await ReloadAsync("他の操作で宿が更新されたため、一覧を読み直しました。移すカードを選び直してください。", resetMember: false);
        }
        catch (Exception error)
        {
            Feedback(L.Format("Error.MoveCard", ErrorMessages.Describe(error)), InfoBarSeverity.Error, error);
        }
        finally { _busy = false; UpdateInformantAvailability(); _back.IsEnabled = true; }
    }

    private DropTarget? DropTargetAt(DraggedCard source, Point position)
    {
        foreach (var target in _dropTargets)
        {
            if ((source.Owner is null) != (target.Member is not null) || target.Element.Visibility != Visibility.Visible)
                continue;
            if ((target.Element == _bagView || target.Element == _pocketView) && _narrowOwner.Visibility == Visibility.Collapsed)
                continue;
            if (target.Member is not null && target.Element != _pocketView && _pocket.Root.Visibility == Visibility.Collapsed)
                continue;
            var bounds = target.Element.TransformToVisual(this).TransformBounds(new Rect(0, 0,
                target.Element.ActualWidth, target.Element.ActualHeight));
            if (bounds.Contains(position)) return target;
        }
        return null;
    }

    private void FinishPress()
    {
        if (_press is not { } press) return;
        press.Button.Opacity = 1;
        if (press.Target is { } target) target.Element.Opacity = 1;
        _press = null;
        press.ReleaseClick();
    }

    private async Task<bool> MoveAsync(DraggedCard source, int? target)
    {
        CancelClick();
        DismissDetail();
        if (_busy || _batch.Count > 0 || _inventory?.Revision != source.Revision) return false;
        if (_move is null || !OffersMemberMove(source) || source.FromStorage) return false;
        if (!source.Card.Movable || _inventory.HasCheckpoint)
        {
            Feedback("このカードは移せません。", InfoBarSeverity.Warning);
            return false;
        }
        int? slot = source.Owner ?? target;
        if (slot is null || slot < 0 || slot >= _inn.Members.Length) return false;
        _busy = true; UpdateInformantAvailability();
        _back.IsEnabled = false;
        try
        {
            Apply(await _move(source, slot.Value));
            Feedback(target is int destination ? $"{source.Card.Name}を{_inn.Members[destination]}に渡しました。"
                : $"{source.Card.Name}を荷物袋に戻しました。", InfoBarSeverity.Success);
            return true;
        }
        catch (InnConflictException)
        {
            _inventory = null; UpdateInformantAvailability();
            _dropTargets.Clear();
            _members.Children.Clear();
            _memberSelectors.Clear();
            _kinds.Children.Clear();
            _bagView.Content = "荷物袋";
            AutomationProperties.SetHelpText(_bagView, "");
            _bagCount.Text = _bag.Empty.Text = _pocket.Empty.Text = _storage.Empty.Text = "";
            DrawCards(_bag, null);
            DrawCards(_pocket, _member);
            DrawCards(_storage, null);
            await ReloadAsync("他の操作で宿が更新されたため、荷物袋を読み直しました。移動先を選び直してください。");
            return false;
        }
        catch (Exception error)
        {
            if (_adventureInventory)
            {
                // A transport or follow-up read may fail after the move has
                // committed. Invalidate the position snapshot, never resend.
                _inventory = null;
                DrawCards(_bag, null); DrawCards(_pocket, _member);
                await ReloadAsync(resetMember: false);
            }
            Feedback(L.Format("Error.MoveCard", ErrorMessages.Describe(error)), InfoBarSeverity.Error, error);
            return false;
        }
        finally { _busy = false; UpdateInformantAvailability(); _back.IsEnabled = true; }
    }

    private void CancelClick() => _pendingClick?.Cancel();

    private void DismissDetail()
    {
        _detailFace?.SetSelected(false);
        _detailFace = null;
        _detail?.Hide();
        _detail = null;
    }

    private sealed record DraggedCard(InventoryCard Card, int? Owner, string Revision, bool FromStorage);
    private sealed record DropTarget(FrameworkElement Element, Func<int>? Member);

    private sealed record CardPress(DraggedCard Source, Button Button, uint PointerId, Point Start, Action ReleaseClick)
    {
        public long PressedAt { get; } = System.Diagnostics.Stopwatch.GetTimestamp();
        public bool Dragging { get; set; }
        public bool Moved { get; set; }
        public bool Held { get; set; }
        public bool SelectOnRelease { get; init; }
        public DropTarget? Target { get; set; }
    }

    private sealed class Pane
    {
        internal Grid Root { get; } = new() { RowSpacing = 7, Background = Clear };
        internal StackPanel Header { get; } = new() { Spacing = 7 };
        internal Grid Cards { get; } = new() { ColumnSpacing = Gap, RowSpacing = Gap, HorizontalAlignment = HorizontalAlignment.Left };
        internal List<(DraggedCard Source, Button Button)> BatchCards { get; } = [];
        internal TextBlock Empty { get; } = Text("", 16, Muted);
        internal TextBox Search { get; }
        internal bool SearchKeycodes { get; private set; }
        private string _nameQuery = "";

        internal void SetKeycodeSearch(bool enabled)
        {
            if (SearchKeycodes == enabled) return;
            if (enabled) _nameQuery = Search.Text;
            SearchKeycodes = enabled;
            Search.PlaceholderText = enabled ? "名前・キーコード" : "カード名で検索";
            AutomationProperties.SetHelpText(Search, enabled ? "カード名とキーコードで検索できます。" : "カード名で検索できます。");
            // Keep the ordinary name filter when utility mode ends. A query
            // entered solely to inspect keycodes must not hide the ordinary list.
            if (!enabled) Search.Text = _nameQuery;
        }
        internal ComboBox Sort { get; }
        internal ComboBox? Kind { get; }
        internal ComboBox Rarity { get; }
        private double _cardSize;
        private readonly string[] _sortOptions;
        private readonly ScrollViewer _scroll;
        internal ScrollViewer Scroll => _scroll;
        private readonly StackPanel _toolbar = new() { Spacing = 5, Visibility = Visibility.Collapsed };
        private readonly Grid _details = new() { ColumnSpacing = 5, Visibility = Visibility.Collapsed };
        private readonly Button _toggleDetails;
        private readonly Border _appliedMark = new()
        {
            Width = 6, Height = 6, Background = AccentText, CornerRadius = new CornerRadius(3),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed, IsHitTestVisible = false
        };
        private readonly Button _clearFilters;

        internal Pane(string name, bool shared, double cardSize, Action redraw)
        {
            _cardSize = cardSize;
            Root.RowDefinitions.Add(new() { Height = GridLength.Auto });
            Root.RowDefinitions.Add(new() { Height = GridLength.Auto });
            Root.RowDefinitions.Add(new());
            Root.Children.Add(Header);
            Search = new CenteredEntry { PlaceholderText = "カード名で検索", FontFamily = UiFonts.For(FontRole.Body),
                FontSize = UiFonts.Size(FontRole.Body, 15), MinWidth = 0, Padding = new Thickness(10, 6, 10, 2),
                EditorOpticalOffset = -1.5 };
            ApplyEntryPalette(Search);
            FormSizing.Entry(Search,"長いカード名やカードの一部で検索");
            AutomationProperties.SetName(Search, $"{name}を検索");
            _sortOptions = shared ? ["入手順", "名前順", "種類順"] : ["入手順", "名前順"];
            Sort = Selector($"{name}の並べ替え", _sortOptions);
            Rarity = Selector($"{name}のレア度", ["すべてのレア度", .. RarityNames, "レア度不明"]);
            Rarity.Visibility = Visibility.Collapsed;
            if (shared) Kind = Selector($"{name}の種類", ["すべての種類", .. KindNames]);
            var basic = new Grid { ColumnSpacing = 8 };
            basic.ColumnDefinitions.Add(new() { MaxWidth=Search.MaxWidth });
            double sortWidth=FormSizing.Selector(Sort,_sortOptions);
            basic.ColumnDefinitions.Add(new() { Width = new GridLength(sortWidth) });
            basic.SizeChanged+=(_,args)=>basic.ColumnDefinitions[1].Width=new GridLength(Math.Min(sortWidth,Math.Max(80,args.NewSize.Width*.38)));
            basic.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            basic.Children.Add(Search);
            AddOption(basic, Sort, 1);
            _toggleDetails = CompactIconButton(Symbol.Filter, $"{name}の絞り込み", () =>
            {
                _details.Visibility = _details.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                UpdateFilterControls();
            });
            Search.Height = Sort.Height = _toggleDetails.Height = IconSize;
            _toggleDetails.Content = new Grid
            {
                Width = 18, Height = 18,
                Children = { ActionGlyph(Symbol.Filter), _appliedMark }
            };
            SetColumn(_toggleDetails, 2);
            basic.Children.Add(_toggleDetails);
            _toolbar.Children.Add(basic);
            _details.ColumnDefinitions.Add(new() { Width = shared ? new GridLength(1, GridUnitType.Star) : new GridLength(0), MaxWidth=Kind is null?0:FormSizing.Selector(Kind) });
            _details.ColumnDefinitions.Add(new() { MaxWidth=FormSizing.Selector(Rarity) });
            _details.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            if (Kind is not null) AddOption(_details, Kind, 0);
            AddOption(_details, Rarity, 1);
            _clearFilters = Button("解除", ButtonRole.Subtle, () =>
            {
                Search.Text = "";
                if (Kind is not null) Kind.SelectedIndex = 0;
                Rarity.SelectedIndex = 0;
            }, $"{name}の条件を解除");
            SetColumn(_clearFilters, 2);
            _details.Children.Add(_clearFilters);
            _toolbar.Children.Add(_details);
            SetRow(_toolbar, 1);
            Root.Children.Add(_toolbar);
            _scroll = new ScrollViewer { Content = Cards, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Disabled, Padding = new Thickness(0, 2, 12, 4) };
            SetRow(_scroll, 2);
            Root.Children.Add(_scroll);
            Empty.HorizontalAlignment = HorizontalAlignment.Center;
            SetRow(Empty, 2);
            Root.Children.Add(Empty);
            _scroll.SizeChanged += (_, _) => ArrangeCards();
            Search.TextChanged += (_, _) => Refresh();

            void Refresh()
            {
                ResetScroll();
                redraw();
            }

            void AddOption(Grid row, ComboBox option, int column)
            {
                option.HorizontalAlignment = HorizontalAlignment.Stretch;
                SetColumn(option, column);
                row.Children.Add(option);
                option.SelectionChanged += (_, _) => Refresh();
            }
        }

        private bool HasDetailsFilters => Kind?.SelectedIndex > 0 || Rarity.SelectedIndex > 0;
        private bool HasFilters => Search.Text.Trim().Length > 0 || HasDetailsFilters;

        private void UpdateFilterControls()
        {
            bool expanded = _details.Visibility == Visibility.Visible;
            bool applied = HasDetailsFilters;
            _toggleDetails.Background = applied ? Selection : CaptionPaper;
            _toggleDetails.Foreground = applied ? AccentText : Ink;
            _toggleDetails.BorderBrush = expanded ? AccentText : Edge;
            _toggleDetails.BorderThickness = new Thickness(expanded ? 2 : 1);
            _appliedMark.Visibility = applied ? Visibility.Visible : Visibility.Collapsed;
            string state = expanded ? "展開" : "折り畳み";
            AutomationProperties.SetItemStatus(_toggleDetails, applied ? $"{state}、詳細条件あり" : state);
            _clearFilters.IsEnabled = HasFilters;
        }

        internal void SetEmptySource(bool empty)
        {
            _toolbar.Visibility = !empty || HasFilters ? Visibility.Visible : Visibility.Collapsed;
            _toggleDetails.Visibility = Kind is not null || Rarity.Visibility == Visibility.Visible || HasFilters
                ? Visibility.Visible : Visibility.Collapsed;
            if (_toggleDetails.Visibility == Visibility.Collapsed) _details.Visibility = Visibility.Collapsed;
            UpdateFilterControls();
        }

        internal void SetMetadataAvailable(bool available)
        {
            var visibility = available ? Visibility.Visible : Visibility.Collapsed;
            if (Rarity.Visibility == visibility) return;
            Rarity.Visibility = visibility;
            int selectedSort = Sort.SelectedIndex;
            Sort.ItemsSource = available ? (string[])[.. _sortOptions, "技能レベル順", "レア度順"] : _sortOptions;
            Sort.SelectedIndex = !available && selectedSort >= _sortOptions.Length ? 0 : Math.Max(0, selectedSort);
            if (!available) Rarity.SelectedIndex = 0;
        }

        internal static ComboBox Selector(string name, string[] options)
        {
            return PaperSelector(name, options, controlHeight: IconSize, fontSize: 14);
        }

        internal void ArrangeCards()
        {
            double available = _scroll.ActualWidth - _scroll.Padding.Right;
            int columns = Math.Max(1, (int)((available + Gap) / (_cardSize + Gap)));
            double rowWidth = columns * (_cardSize + Gap) - Gap;
            // Center the full row, keeping the right edge clear of the scrollbar.
            double inset = Math.Clamp((_scroll.ActualWidth - rowWidth) / 2, 0, Math.Max(0, available - rowWidth));
            Cards.Margin = new Thickness(inset, 0, 0, 0);
            Cards.ColumnDefinitions.Clear();
            Cards.RowDefinitions.Clear();
            for (int column = 0; column < columns; column++)
                Cards.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            for (int i = 0; i < Cards.Children.Count; i++)
            {
                if (i % columns == 0) Cards.RowDefinitions.Add(new() { Height = GridLength.Auto });
                SetColumn((FrameworkElement)Cards.Children[i], i % columns);
                SetRow((FrameworkElement)Cards.Children[i], i / columns);
            }
        }

        internal void SetCardSize(double size)
        {
            _cardSize = size;
            ResetScroll();
        }

        internal void ResetScroll() => _scroll.ChangeView(null, 0, null, disableAnimation: true);
    }
}

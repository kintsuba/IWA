using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.UI.System;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using WinUIEx;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class MainWindow : WindowEx
{
    private const int MaxPartySize = 6;
    private const double MinimumLayoutHeight = 640;

    private readonly ListView _innList = new() { MaxHeight = 240 };
    private readonly ListView _partyList = new() { MaxHeight = 296 };
    private readonly CenteredEntry _innName = new();
    private readonly Button _create = Button("作成", primary: true);
    private readonly Button _up = PartyMoveButton("上に移動");
    private readonly Button _down = PartyMoveButton("下に移動", down: true);
    private readonly ProgressBar _progress = new() { Height = 3, IsIndeterminate = true };
    private readonly TextBlock _creationResult = Text("", 17, Muted, role: FontRole.Status);
    private readonly InfoBar _notice = new() { IsClosable = true, FontFamily = UiFonts.For(FontRole.Status),
        FontSize = UiFonts.Size(FontRole.Status, 17) };
    private readonly TextBlock _innEmpty = Text("宿はまだありません。", 18, Muted, role: FontRole.Status);
    private readonly TextBlock _partyHint = Text("", 18, Muted, role: FontRole.Status);
    private readonly TextBlock _partyHeading = Heading("パーティ", 29);
    private List<InnEntry> _inns = [];
    private bool _busy;
    private bool _openingFormation;
    private InnEditing? _innEditing;
    private string? EditIdFor(string path) => _innEditing is { } active && active.Path == path ? active.Id : null;
    private readonly KeyboardAccelerator _fullScreen = new() { Key = Windows.System.VirtualKey.F11 };
    private readonly CardScreenLayout _layout = new();
    private readonly HeightFitViewport _viewport;
    private readonly Border _screenHost = new();
    private readonly Border _statusHost = new();
    private readonly GameAudio _audio;
    private readonly DiscordActivity _discord = new();
    private ClientSettings _settings = ClientSettings.Load();
    private bool _settingsOpen;
    private Windows.Graphics.RectInt32? _windowedBounds;
    private bool _wasMaximized;

    private void ShowScreen(FrameworkElement screen, InnView? inn = null, bool showStatusBar = true, Border? bottomBar = null)
    {
        _layout.CardNames.Clear();
        _viewport.SetMinimumHeight(screen is PartyFormationScreen ? PartyFormationScreen.MinimumLayoutHeight : MinimumLayoutHeight);
        _screenHost.Child = screen;
        _statusHost.Child = showStatusBar
            ? bottomBar ?? StatusBar.Create(null, inn is null ? null : StatusBar.InnBalances(inn),
                StatusBar.SettingsButton(ShowSettingsAsync))
            : null;
    }

    private async Task ShowSettingsAsync()
    {
        if (_settingsOpen || _busy || _layout.XamlRoot is not { } root) return;
        _settingsOpen = true;
        bool previousAutoSave = _settings.InnAutoSave;
        try
        {
            _settings = await SettingsDialog.ShowAsync(_layout, _settings, _audio, _discord.IsAvailable,
                SelectedInn?.View.SupportsInnEditSessions == true);
            if (!previousAutoSave && _settings.InnAutoSave && _innEditing is not null)
                await InnEditing.NotifyAsync(root, "宿のオートセーブをオンにしました",
                    "今の作業は保存しません。次に保存するか、宿を閉じた後から有効になります。");
            if (previousAutoSave && !_settings.InnAutoSave && SelectedInn is { } current)
            {
                if (_screenHost.Child is AdventureScreen || current.View.HasCheckpoint)
                    await InnEditing.NotifyAsync(root, "宿のオートセーブをオフにしました",
                        "現在の冒険は元の保存方式で続きます。オフになるのは帰宿後です。");
                else if (_screenHost.Child is HeightFitViewport)
                {
                    // Do not allow the open inn to continue using committed storage while OFF is being prepared.
                    _busy = true;
                    _screenHost.Visibility = Visibility.Collapsed;
                    try { await PrepareInnEditingAsync(current); }
                    catch (Exception error)
                    {
                        _settings = _settings with { InnAutoSave = previousAutoSave };
                        try { _settings.Save(); }
                        catch (Exception saveError) when (saveError is IOException or UnauthorizedAccessException)
                        {
                            System.Diagnostics.Trace.TraceWarning("Could not restore previous autosave preference: {0}", saveError);
                        }
                        await InnEditing.NotifyAsync(root, "宿のオートセーブを変更できませんでした", error.Message);
                    }
                    finally { _screenHost.Visibility = Visibility.Visible; _busy = false; UpdateControls(); }
                }
            }
            if (_screenHost.Child is TitleScreen title) title.SetMidiNotice(_audio.SoundFont.FallbackNotice);
            _discord.SetEnabled(_settings.ShareDiscordActivity);
        }
        finally { _settingsOpen = false; }
    }

    private void ToggleFullScreen()
    {
        if (AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
        {
            AppWindow.SetPresenter(AppWindowPresenterKind.Default);
            if (_wasMaximized && AppWindow.Presenter is OverlappedPresenter presenter) presenter.Maximize();
            else if (_windowedBounds is { } bounds) AppWindow.MoveAndResize(bounds);
            return;
        }
        var position = AppWindow.Position;
        var size = AppWindow.Size;
        _windowedBounds = new(position.X, position.Y, size.Width, size.Height);
        _wasMaximized = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };
        AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
    }

    public MainWindow()
    {
        ApplyTheme(_settings.ThemeColor, _settings.DarkMode);
        _audio = new GameAudio(DispatcherQueue, _settings.PlaybackVolumes, _settings.MidiSoundFontPath,
            _settings.MidiOutputId is { Length: > 0 } id
                ? new WindowsMidiDestination(id, _settings.MidiOutputName ?? "以前選んだ出力先")
                : WindowsMidiDestination.Internal);
        MinWidth = 480;
        MinHeight = 320;
        this.CenterOnScreen();
        ConfigureTitleBar();
        _fullScreen.Invoked += (_, args) => { ToggleFullScreen(); args.Handled = true; };
        _layout.RequestedTheme = DisplayTheme;
        _layout.RowDefinitions.Add(new RowDefinition());
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _layout.Children.Add(_screenHost);
        _layout.Children.Add(_statusHost);
        _layout.Children.Add(_layout.CardNames);
        _layout.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => _layout.CardNames.Clear()), true);
        Grid.SetRow(_statusHost, 1);
        _layout.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        _layout.KeyboardAccelerators.Add(_fullScreen);
        var fullCardName = new KeyboardAccelerator { Key = Windows.System.VirtualKey.F2 };
        fullCardName.Invoked += (_, args) => _layout.CardNames.ShowFullName(args);
        _layout.KeyboardAccelerators.Add(fullCardName);
        _viewport = new HeightFitViewport(_layout, minimumHeight: MinimumLayoutHeight);
        Content = _viewport;
        SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop();

        AutomationProperties.SetName(_innList, "宿を選択");
        AutomationProperties.SetName(_innName, "宿の名前");
        AutomationProperties.SetName(_partyList, "パーティの順番");
        AutomationProperties.SetName(_progress, "宿を読み書きしています");
        _innList.SelectionChanged += (_, _) => ShowParty();
        _partyList.SelectionChanged += (_, _) => UpdateControls();
        _innName.TextChanged += (_, _) => { _creationResult.Text = ""; UpdateControls(); };
        _up.Click += async (_, _) => await MoveAndKeepFocusAsync(_up, _down, -1);
        _down.Click += async (_, _) => await MoveAndKeepFocusAsync(_down, _up, 1);

        StyleList(_innList);
        _innList.ItemContainerStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        _innList.ItemTemplate = (DataTemplate)XamlReader.Load("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <TextBlock TextWrapping="Wrap"/>
            </DataTemplate>
            """);
        _innList.ContainerContentChanging += (_, args) =>
        {
            if (args.InRecycleQueue) return;
            var entry = (InnEntry)args.Item;
            var label = (TextBlock)args.ItemContainer.ContentTemplateRoot;
            label.Text = entry.View.Name;
            label.FontFamily = _innList.FontFamily;
            label.FontSize = _innList.FontSize;
            AutomationProperties.SetName(args.ItemContainer, entry.View.Name);
        };
        StyleList(_partyList);
        StyleEntry(_innName, 20);
        var returnToInn = CompactIconButton(Symbol.Back, "宿画面へ戻る");
        var partyHeader = new Grid { ColumnSpacing = 8 };
        partyHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        partyHeader.ColumnDefinitions.Add(new ColumnDefinition());
        partyHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _partyHeading.VerticalAlignment = VerticalAlignment.Center;
        var moveControls = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = 4
        };
        moveControls.Children.Add(_up);
        moveControls.Children.Add(_down);
        Grid.SetColumn(_partyHeading, 1);
        Grid.SetColumn(moveControls, 2);
        partyHeader.Children.Add(returnToInn);
        partyHeader.Children.Add(_partyHeading);
        partyHeader.Children.Add(moveControls);
        var partyBody = Stack(partyHeader, _partyHint, _partyList);
        var partyPage = new StackPanel();
        partyPage.Children.Add(Page(partyBody));
        var status = Stack(_progress, _notice);
        status.Margin = new Thickness(24, 0, 24, 12);
        status.MaxWidth = 1120;
        void UpdateStatusVisibility() => status.Visibility = (_busy && _progress.Visibility == Visibility.Visible) || _notice.IsOpen
            ? Visibility.Visible : Visibility.Collapsed;
        _notice.RegisterPropertyChangedCallback(InfoBar.IsOpenProperty, (_, _) => UpdateStatusVisibility());
        _progress.RegisterPropertyChangedCallback(UIElement.OpacityProperty, (_, _) => UpdateStatusVisibility());
        UpdateStatusVisibility();
        var scroll = new PageViewport(Cover(partyPage, width: 750, height: double.PositiveInfinity),
            _statusHost, scroll: true, notice: status);
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var picker = new Grid();
        var pickBack = CompactIconButton(Symbol.Back, "タイトルに戻る");
        var enter = Button("入る", ButtonRole.Primary);
        enter.MinWidth = 84;
        var sign = ClassicPictures.HasPicture("COMMAND0")
            ? ClassicPictures.Picture("COMMAND0", Microsoft.UI.Composition.CompositionStretch.Uniform) : Icon(Symbol.Home);
        sign.Width = 48;
        sign.Height = 56;
        sign.VerticalAlignment = VerticalAlignment.Top;
        var previewName = Heading("", 22);
        var members = new PartyNameWrapPanel();
        var previewBody = new StackPanel { Spacing = 3 };
        previewBody.Children.Add(Text("選択中の宿", 14, Muted, role: FontRole.Status));
        previewBody.Children.Add(previewName);
        previewBody.Children.Add(members);
        var details = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 6, 0, 4) };
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        details.ColumnDefinitions.Add(new ColumnDefinition());
        details.Children.Add(sign);
        details.Children.Add(previewBody);
        Grid.SetColumn(previewBody, 1);
        var manage = CompactIconButton(Symbol.More, "宿の管理");
        StyleButton(manage, ButtonRole.Standard);
        manage.Padding = new Thickness(0);
        manage.MinHeight = ButtonHeight(ButtonRole.Primary);
        var duplicate = new MenuFlyoutItem { Text = "複製", FontFamily = UiFonts.For(FontRole.MenuItem),
            FontSize = UiFonts.Size(FontRole.MenuItem, 17) };
        var delete = new MenuFlyoutItem { Text = "削除…", FontFamily = UiFonts.For(FontRole.MenuItem),
            FontSize = UiFonts.Size(FontRole.MenuItem, 17) };
        var menu = new MenuFlyout();
        menu.Items.Add(duplicate);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(delete);
        manage.Flyout = menu;
        duplicate.Click += async (_, _) =>
        {
            if (SelectedInn is not { } source) return;
            await RunAsync(async () =>
            {
                string name = source.View.Name + " のコピー";
                for (int i = 2; _inns.Any(entry => entry.View.Name == name); i++)
                    name = $"{source.View.Name} のコピー ({i})";
                string path = Path.Combine(EngineClient.InnDirectory, $"{Guid.NewGuid():N}.json");
                var copy = await UpdateInnAsync(source.Path,
                    _ => EngineClient.DuplicateAsync(source.Path, path, name, source.View.Revision));
                SetInns(_inns.Append(new InnEntry(path, copy)), path);
            });
        };
        delete.Click += async (_, _) =>
        {
            if (_busy || SelectedInn is not { } target) return;
            string title = $"「{target.View.Name}」を削除しますか？";
            const string warning = "パーティと冒険の記録も削除されます。この操作は取り消せません。";
            var family = UiFonts.For(FontRole.Dialog);
            var buttonStyle = new Style(typeof(Button))
            {
                Setters =
                {
                    new Setter(Control.FontFamilyProperty, UiFonts.For(FontRole.Button)),
                    new Setter(Control.FontSizeProperty, UiFonts.Size(FontRole.Button, 17)),
                    new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center),
                    new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center),
                    new Setter(Control.PaddingProperty, new Thickness(10, 8, 10, 4))
                }
            };
            var dialog = new ContentDialog
            {
                XamlRoot = picker.XamlRoot,
                RequestedTheme = DisplayTheme,
                // WinUI's default dialog template sets its own typography for string title and content.
                Title = new TextBlock { Text = title, FontFamily = family, FontSize = UiFonts.Size(FontRole.Dialog, 22),
                    FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap },
                Content = new TextBlock { Text = warning, FontFamily = family, FontSize = UiFonts.Size(FontRole.Dialog, 17),
                    TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = "削除する", CloseButtonText = "キャンセル",
                PrimaryButtonStyle = buttonStyle, CloseButtonStyle = buttonStyle,
                DefaultButton = ContentDialogButton.Close
            };
            AutomationProperties.SetName(dialog, title);
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            await RunAsync(async () =>
            {
                await UpdateInnAsync(target.Path, _ => EngineClient.DeleteAsync(target.Path, target.View.Revision));
                SetInns(_inns.Where(entry => entry.Path != target.Path), null);
            });
        };
        var header = new Grid { ColumnSpacing = 10 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition());
        var pickerHeading = Heading("宿の選択", 26);
        pickerHeading.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(pickBack);
        header.Children.Add(pickerHeading);
        Grid.SetColumn(pickerHeading, 1);

        var createRow = new Grid { ColumnSpacing = 8 };
        createRow.ColumnDefinitions.Add(new ColumnDefinition());
        createRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        createRow.Children.Add(_innName);
        createRow.Children.Add(_create);

        Grid.SetColumn(_create, 1);

        _create.VerticalAlignment = VerticalAlignment.Center;
        _creationResult.VerticalAlignment = VerticalAlignment.Center;

        AutomationProperties.SetLiveSetting(_creationResult, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        var newInn = Button("新規", ButtonRole.Standard, accessibleName: "宿を新規作成");
        newInn.MinHeight = ButtonHeight(ButtonRole.Primary);
        newInn.HorizontalAlignment = HorizontalAlignment.Left;
        var selectedActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        selectedActions.Children.Add(manage);
        selectedActions.Children.Add(enter);
        var actions = new Grid { ColumnSpacing = 8 };
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition());
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var importInn = Button("取込", ButtonRole.Standard, accessibleName: "宿をインポート");
        importInn.MinHeight = newInn.MinHeight;
        actions.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { newInn, importInn } });
        actions.Children.Add(_creationResult);
        actions.Children.Add(selectedActions);
        Grid.SetColumn(_creationResult, 1);
        Grid.SetColumn(selectedActions, 2);
        var choices = Stack(_innEmpty, _innList, details, actions);
        choices.Spacing = 8;
        var pickerLoading = new LoadingIndicator { Margin = new Thickness(0, 16, 0, 16) };
        var selection = Stack(header, pickerLoading, choices);
        var createBack = Button("戻る", accessibleName: "宿の選択に戻る");
        var createTitle = Heading("宿の作成");
        createTitle.VerticalAlignment = VerticalAlignment.Center;
        var createHeading = Stack(createBack, createTitle);
        createHeading.Orientation = Orientation.Horizontal;
        var labeledCreateRow = Stack(Text("宿の名前", 17, role: FontRole.FieldLabel), createRow);
        labeledCreateRow.Spacing = 4;
        var creation = Stack(createHeading, labeledCreateRow);
        var pageContent = new Border { Child = selection };
        var paper = Cover(Page(pageContent), width: 620, height: double.PositiveInfinity);
        var pickerScroll = ScrollPage(paper);
        picker.Children.Add(new PageViewport(paper, _statusHost, pickerScroll, status));
        void Preview()
        {
            var inn = SelectedInn?.View;
            details.Visibility = inn is null ? Visibility.Collapsed : Visibility.Visible;
            selectedActions.Visibility = details.Visibility;
            previewName.Text = inn?.Name ?? "";
            members.Children.Clear();
            if (inn is null) return;

            string manageName = $"「{inn.Name}」の管理";
            AutomationProperties.SetName(manage, manageName);
            ToolTipService.SetToolTip(manage, manageName);
            AutomationProperties.SetHelpText(enter, $"「{inn.Name}」に入る");
            if (inn.Members.Length == 0)
                members.Children.Add(Text("パーティは空です", 17, Muted, role: FontRole.Status));
            else
                foreach (string name in inn.Members)
                    members.Children.Add(Text(name, 17, Muted, role: FontRole.Status));
        }
        _innList.SelectionChanged += (_, _) => Preview();
        root.Children.Add(scroll);
        root.Children.Add(picker);
        root.Children.Add(status);
        Grid.SetRow(status, 1);
        Title = "CardWirth REIWA";
        bool innCamp = false;
        bool closing = false;
        bool openingInn = false;
        bool closingApproved = false;
        Action WithCardSound(Action action) => () =>
        {
            _audio.PlaySystemEffect("Click");
            action();
        };
        void OpenParty(int slot)
        {
            Title = "CardWirth REIWA · パーティ";
            picker.Visibility = Visibility.Collapsed;
            scroll.Visibility = Visibility.Visible;
            ShowScreen(root, SelectedInn?.View);
            if (slot >= 0) _partyList.SelectedIndex = slot;
        }
        void OpenFormation(long? selectedId = null, int selectedSlot = -1, string? confirmation = null)
        {
            if (SelectedInn is not { } inn) return;
            Title = "CardWirth REIWA · パーティ編成";

            async Task UpdateFormation(Func<Task<InnView>> update, int slotAfter,
                Func<InnView, long?> selectAdventurer, string? message, int? slotOnConflict = null)
            {
                InnView view;
                try
                {
                    view = await UpdateInnAsync(inn.Path, _ => update());
                }
                catch (InnConflictException error)
                {
                    OpenFormation(selectedId, slotOnConflict ?? selectedSlot, error.Message);
                    return;
                }
                int slot = Math.Min(slotAfter, view.Members.Length - 1);
                ReplaceInn(inn, view, slot);
                OpenFormation(selectAdventurer(view), slot, message);
            }

            async Task<bool> ReorderFormation(int slot, int target)
            {
                int[] order = MoveOrder(inn.View.Members.Length, slot, target);
                InnView view;
                try
                {
                    view = await UpdateInnAsync(inn.Path,
                        _ => EngineClient.ReorderAsync(inn.Path, order, inn.View.Revision, EditIdFor(inn.Path)));
                }
                catch (InnConflictException error)
                {
                    OpenFormation(selectedId, slot, error.Message);
                    return false;
                }
                ReplaceInn(inn, view, target);
                inn = new InnEntry(inn.Path, view);
                return true;
            }

            ShowScreen(new PartyFormationScreen(inn.View, selectedId, selectedSlot, confirmation,
                OpenInn, OpenRegistration,
                adventurer => UpdateFormation(
                    () => EngineClient.EnlistAsync(inn.Path, adventurer.Id, inn.View.Revision, EditIdFor(inn.Path)),
                    inn.View.Members.Length, _ => null, $"「{adventurer.Name}」をパーティに編入しました。"),
                ReorderFormation,
                slot => UpdateFormation(
                    () => EngineClient.DismissAsync(inn.Path, slot, inn.View.Revision, EditIdFor(inn.Path)),
                    slot, view => view.Adventurers.FirstOrDefault(adventurer =>
                        !inn.View.Adventurers.Any(previous => previous.Id == adventurer.Id))?.Id,
                    $"「{inn.View.Members[slot]}」が待機中の冒険者に戻りました。", slot),
                () => UpdateFormation(
                    () => EngineClient.DissolveAsync(inn.Path, inn.View.Revision, EditIdFor(inn.Path)),
                    -1, _ => null, "パーティを解散しました。"),
                index => UpdateFormation(
                    () => EngineClient.SwitchPartyAsync(inn.Path, index, inn.View.Revision, EditIdFor(inn.Path)),
                    -1, _ => null, index is null ? "パーティを待機させました。別のパーティを編成できます。" : "パーティを切り替えました。")),
                inn.View);
        }
        void OpenRegistration(long? selectedId, int selectedSlot)
        {
            if (SelectedInn is not { } inn) return;
            Title = "CardWirth REIWA · 冒険者の登録";
            ShowScreen(new RegistrationScreen(() => OpenFormation(selectedId, selectedSlot), async draft =>
            {
                InnView view = await UpdateInnAsync(inn.Path,
                    current => EngineClient.RegisterAsync(current.Path, draft, current.View.Revision, EditIdFor(current.Path)));
                ReplaceInn(inn, view, -1);
                OpenFormation(view.Adventurers.LastOrDefault()?.Id, selectedSlot);
            }, _statusHost), inn.View);
        }
        async void OpenFormationFromInn()
        {
            if (_openingFormation || SelectedInn is not { } inn) return;
            var previousScreen = _screenHost.Child;
            _openingFormation = true;
            string? errorMessage = null;
            try
            {
                InnView view = await EngineClient.GetAsync(inn.Path, EditIdFor(inn.Path));
                if (_screenHost.Child == previousScreen) ReplaceInn(inn, view, -1);
            }
            catch (Exception error)
            {
                errorMessage = $"宿を読み直せませんでした。{error.Message}";
            }
            finally
            {
                _openingFormation = false;
            }
            if (_screenHost.Child == previousScreen) OpenFormation(confirmation: errorMessage);
        }
        void OpenScenarioBoard()
        {
            if (SelectedInn is not { } inn) return;
            Title = "CardWirth REIWA · 貼り紙";
            string? startProblem = inn.View.HasCheckpoint ? "この宿には中断中の冒険があります。"
                : inn.View.Members.Length == 0 ? "「パーティ編成」で冒険者を編入してください。" : null;
            ShowScreen(new ScenarioBoard(OpenInn, (work, cancellation) => OpenAdventureAsync(inn, work, cancellation),
                startProblem, _statusHost), inn.View);
        }

        void OpenGuild()
        {
            if (SelectedInn is not { } inn) return;
            Title = "CardWirth REIWA · 冒険者のギルド";
            ShowScreen(new AdventureGuildScreen(OpenInn, _statusHost), inn.View);
        }

        async Task OpenAdventureAsync(InnEntry inn, ScenarioView? work, CancellationToken cancellation)
        {
            var previous = _screenHost.Child;
            var engine = await EngineConnection.StartAsync(cancellation);
            try
            {
                if (_screenHost.Child != previous)
                {
                    await engine.DisposeAsync();
                    return;
                }
                var request = new JsonObject
                {
                    ["command"] = work is null ? "resume" : "start", ["inn_path"] = inn.Path,
                    ["visual_playback"] = true,
                    ["yield_waits"] = true, ["capture_stage"] = true, ["effect_booster_playback"] = true,
                    ["effect_booster_blend_capture"] = true
                };
                EngineClient.WithEdit(request, EditIdFor(inn.Path));
                if (work is not null)
                {
                    request["path"] = work.Path;
                }
                var arrival = await engine.RequestAsync(request, cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (_screenHost.Child != previous)
                {
                    await engine.DisposeAsync();
                    return;
                }
                if (work is null)
                {
                    string scenarioPath = arrival["scenario_path"]?.GetValue<string>()
                        ?? throw new InvalidOperationException("中断したシナリオの場所を取得できませんでした。");
                    string format = arrival["scenario_format"]?.GetValue<string>() switch
                    {
                        "Classic" => "Classic",
                        "WSN" => "WSN",
                        "NEXT" => "NEXT",
                        _ => Path.GetExtension(scenarioPath).ToLowerInvariant() is ".xml" or ".wsn" ? "WSN" : "NEXT"
                    };
                    work = new ScenarioView(scenarioPath, arrival["title"]?.GetValue<string>(),
                        null, null, format, null, null, false, false);
                }
                _audio.StopEffects();
                var adventure = new AdventureScreen(work, inn.View, engine, arrival, _audio, ToggleFullScreen,
                    ShowSettingsAsync, () => _settings,
                    disconnected => ReloadAndOpenInnAsync(inn, disconnected), this,
                    resumed: request["command"]?.GetValue<string>() == "resume");
                Title = "CardWirth REIWA · " + work.Name;
                ShowScreen(adventure, showStatusBar: false);
                if (request["command"]?.GetValue<string>() == "start")
                {
                    try { ScenarioLibrary.RecordPlay(work); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                    {
                        System.Diagnostics.Trace.TraceWarning("Could not save scenario history: {0}", error.Message);
                    }
                }
            }
            catch
            {
                await engine.DisposeAsync();
                throw;
            }
        }

        bool resuming = false;
        async void ResumeAdventure()
        {
            if (_busy || resuming || SelectedInn is not { } inn) return;
            var screen = _screenHost.Child;
            resuming = true;
            bool discard = false;
            try { await OpenAdventureAsync(inn, null, CancellationToken.None); }
            catch (Exception error)
            {
                if (_screenHost.Child == screen && screen.XamlRoot is { } root)
                {
                    var recovery = new PartyFundsDialog.LedgerConfirmationDialog
                    {
                        XamlRoot = root, RequestedTheme = DisplayTheme, Background = FooterPaper, BorderBrush = Edge,
                        Title = Text("冒険を再開できませんでした", 22, AccentText, role: FontRole.Heading),
                        Content = Text($"中断データは残っています。\n\n理由：{ResumeFailureReason(error.Message)}", 16, Ink, role: FontRole.Dialog),
                        SecondaryButtonText = "中断データを破棄…", CloseButtonText = "戻る",
                        DefaultButton = ContentDialogButton.Close
                    };
                    recovery.Resources["ContentDialogTopOverlay"] = PopupPaper;
                    recovery.Resources["ContentDialogSeparatorBorderBrush"] = Edge;
                    discard = await recovery.ShowAsync() == ContentDialogResult.Secondary;
                }
            }
            finally { resuming = false; }
            if (discard && _screenHost.Child == screen) DiscardSuspendedAdventure();
        }

        async void DiscardSuspendedAdventure()
        {
            if (_busy || resuming || SelectedInn is not { View.HasCheckpoint: true } inn ||
                _layout.XamlRoot is not { } root) return;
            string? editId = EditIdFor(inn.Path);
            _busy = true;
            try
            {
                var confirmation = new PartyFundsDialog.LedgerConfirmationDialog
                {
                    XamlRoot = root, RequestedTheme = DisplayTheme, Background = FooterPaper, BorderBrush = Edge,
                    Title = Text("中断した冒険を破棄しますか？", 22, AccentText, role: FontRole.Heading),
                    Content = Text("この冒険は再開できなくなり、出発前の状態に戻ります。宿の手動セーブは変更しません。",
                        16, Ink, role: FontRole.Dialog),
                    PrimaryButtonText = "破棄する", CloseButtonText = "キャンセル", DefaultButton = ContentDialogButton.Close
                };
                confirmation.Resources["ContentDialogTopOverlay"] = PopupPaper;
                confirmation.Resources["ContentDialogSeparatorBorderBrush"] = Edge;
                if (await confirmation.ShowAsync() != ContentDialogResult.Primary) return;
                var latest = await EngineClient.GetAsync(inn.Path, editId);
                if (!latest.HasCheckpoint || latest.Revision != inn.View.Revision)
                {
                    ReplaceInn(inn, latest, -1);
                    OpenInn();
                    throw new InnConflictException("別の操作で宿の記録が変更されました。確認し直してください。");
                }
                await EngineClient.DiscardAdventureAsync(inn.Path, editId, latest.Revision);
                await ReloadAndOpenInnAsync(inn);
            }
            catch (Exception error)
            {
                await InnEditing.NotifyAsync(root, "中断した冒険を破棄できませんでした", error.Message);
            }
            finally { _busy = false; UpdateControls(); }
        }

        void OpenInventory(bool storage = false)
        {
            if (SelectedInn is not { } inn) return;
            Title = "CardWirth REIWA · " + (storage ? "カード置場" : "荷物袋");
            ShowScreen(new InventoryScreen(inn.Path, inn.View, () => ReloadAndOpenInnAsync(inn), storage, EditIdFor(inn.Path)), showStatusBar: false);
        }

        async Task EditInnFundsAsync()
        {
            if (SelectedInn is not { } inn || _layout.XamlRoot is not { } root) return;
            int? amount = await PartyFundsDialog.ShowAsync(root, inn.View);
            if (amount is not int money) return;
            try
            {
                var view = await UpdateInnAsync(inn.Path, _ => EngineClient.SetPartyMoneyAsync(inn.Path, inn.View.Revision, money, EditIdFor(inn.Path)));
                ReplaceInn(inn, view, -1);
                OpenInn();
            }
            catch (InnConflictException error)
            {
                OpenInn();
                ShowNotice("資金を振り分けられませんでした", error.Message, InfoBarSeverity.Warning);
            }
            catch (Exception error)
            {
                ShowNotice("資金を振り分けられませんでした", error.Message, InfoBarSeverity.Warning);
            }
        }

        async Task ReloadAndOpenInnAsync(InnEntry inn, bool reportCheckpoint = false)
        {
            var root = _layout.XamlRoot;
            string? notice = null;
            try
            {
                var view = await EngineClient.GetAsync(inn.Path, EditIdFor(inn.Path));
                ReplaceInn(inn, view, -1);
                if (reportCheckpoint)
                    notice = view.HasCheckpoint ? "中断データがあります。「冒険の再開」を選んでください。"
                        : "この宿に再開できる中断データはありません。";
            }
            catch (Exception error) { notice = $"宿の記録を読み直せませんでした。{error.Message}"; }
            OpenInn();
            if (notice is not null && root is not null)
                await new ContentDialog { XamlRoot = root, Title = "宿の記録", Content = notice,
                    CloseButtonText = "閉じる" }.ShowAsync();
        }

        async void ShowInnSnapshots()
        {
            if (_busy || SelectedInn is not { View: { SupportsInnSnapshots: true, HasCheckpoint: false } } source ||
                _screenHost.XamlRoot is not { } root) return;
            var originScreen = _screenHost.Child;
            _busy = true;
            try
            {
                var current = await EngineClient.GetAsync(source.Path);
                if (closing || _screenHost.Child != originScreen) return;
                ReplaceInn(source, current, -1);
                if (current.HasCheckpoint || !current.SupportsInnSnapshots)
                {
                    OpenInn();
                    return;
                }

                bool multiSlot = current.SupportsInnSnapshotSlots;
                Task<InnSnapshot[]> ListAsync() => multiSlot ? EngineClient.ListSnapshotsAsync(source.Path) : LegacySlotAsync();
                async Task<InnSnapshot[]> LegacySlotAsync() => [await EngineClient.SnapshotStatusAsync(source.Path)];
                var snapshots = await ListAsync();
                if (closing || _screenHost.Child != originScreen) return;

                async Task ExecuteAsync(InnSnapshotScreen screen, InnSnapshot slot, bool load)
                {
                    if (_busy || closing || _screenHost.Child != screen) return;
                    _busy = true;
                    try
                    {
                        if (load)
                        {
                            if (!await screen.ConfirmLoadAsync(root, slot)) return;
                            if (!await FinishEditingForExitAsync(ownedBusy: true)) return;
                            if (closing || _screenHost.Child != screen) return;
                            var names = await ReadInnNamesAsync();
                            if (closing || _screenHost.Child != screen) return;
                            string name = $"{current.Name}（復元）";
                            for (int i = 2; names.Contains(name); i++) name = $"{current.Name}（復元 {i}）";
                            string path = Path.Combine(EngineClient.InnDirectory, $"{Guid.NewGuid():N}.json");
                            var restored = slot.IsAutomatic
                                ? await EngineClient.DuplicateAsync(source.Path, path, name, slot.Revision!)
                                : await EngineClient.RestoreSnapshotAsync(source.Path, path, name, slot, multiSlot);
                            if (closing || _screenHost.Child != screen) return;
                            SetInns(_inns.Append(new InnEntry(path, restored)), path);
                            await RememberInnAsync(path);
                            if (closing || _screenHost.Child != screen) return;
                            innCamp = false;
                            OpenInn();
                            return;
                        }

                        if (slot.Exists && !await InnSnapshotScreen.ConfirmOverwriteAsync(root, slot)) return;
                        if (closing || _screenHost.Child != screen) return;
                        bool justCommitted = false;
                        if (_innEditing is { } edit && edit.Path == source.Path)
                        {
                            var work = await edit.StatusAsync();
                            var preflight = (await ListAsync()).FirstOrDefault(item => item.Slot == slot.Slot && item.Exists);
                            if (preflight?.Revision != slot.Revision || (preflight is not null) != slot.Exists)
                                throw new InnConflictException("セーブ枠が更新されたため保存しませんでした。");
                            var commit = await edit.CommitAsync(work.Inn!.Revision);
                            if (!commit.Committed || commit.Inn is not { } committed)
                                throw new InvalidOperationException("宿の進行を保存できませんでした。");
                            justCommitted = true;
                            current = committed;
                            ReplaceInn(source, committed, -1);
                            if (commit.Closed)
                            {
                                edit.Forget();
                                edit.Dispose();
                                _innEditing = null;
                            }
                            else
                                throw new InvalidOperationException("宿の進行は保存済みですが、作業を閉じられなかったため、枠には記録していません。");
                        }
                        else if (!multiSlot && await EngineClient.SnapshotStatusAsync(source.Path) != slot)
                            throw new InnConflictException("別の操作で手動保存点が更新されました。内容を確認してからやり直してください。");

                        InnSnapshot saved;
                        try { saved = await EngineClient.SaveSnapshotAsync(source.Path, current.Revision, slot, multiSlot); }
                        catch (Exception error) when (justCommitted)
                        {
                            string feedback = $"宿の進行は保存済みです。選んだ枠への記録は確認できませんでした。{error.Message}";
                            try
                            {
                                snapshots = await ListAsync();
                                if (!closing && _screenHost.Child == screen)
                                    screen.Update(snapshots, slot.Slot, feedback, true, AutosaveOf(source.Path, current));
                            }
                            catch (Exception)
                            {
                                if (!closing && _screenHost.Child == screen) screen.Feedback(feedback, true);
                            }
                            return;
                        }

                        if (!closing && _screenHost.Child == screen)
                        {
                            snapshots = [.. snapshots.Where(previous => previous.Slot != saved.Slot), saved];
                            screen.Update(snapshots, slot.Slot, $"{InnSnapshotScreen.SlotNumber(slot.Slot)} にセーブしました。", false, AutosaveOf(source.Path, current));
                        }
                    }
                    catch (Exception error)
                    {
                        if (closing || _screenHost.Child != screen) return;
                        string feedback = InnSnapshotScreen.ErrorText(error);
                        try
                        {
                            var latest = await EngineClient.GetAsync(source.Path);
                            if (closing || _screenHost.Child != screen) return;
                            current = latest;
                            ReplaceInn(source, EditIdFor(source.Path) is { } editId ? await EngineClient.GetAsync(source.Path, editId) : latest, -1);
                            if (latest.HasCheckpoint || !latest.SupportsInnSnapshots) { OpenInn(); return; }
                            snapshots = await ListAsync();
                            if (!closing && _screenHost.Child == screen)
                                screen.Update(snapshots, slot.Slot, feedback, true, AutosaveOf(source.Path, latest));
                        }
                        catch (Exception)
                        {
                            if (!closing && _screenHost.Child == screen) screen.Feedback(feedback, true);
                        }
                    }
                    finally { _busy = false; UpdateControls(); }
                }

                Title = $"CardWirth REIWA · {current.Name}のセーブ・ロード";
                ShowScreen(new InnSnapshotScreen(current.Name, snapshots, AutosaveOf(source.Path, current), multiSlot, OpenInn, ExecuteAsync, _settings.InnAutoSave && _innEditing is null), SelectedInn?.View);
            }
            catch (Exception error)
            {
                if (!closing && _screenHost.Child == originScreen)
                    await InnSnapshotScreen.ShowErrorAsync(root, error);
            }
            finally
            {
                _busy = false;
                UpdateControls();
            }
        }

        async void LeaveInn()
        {
            if (_busy || openingInn || _settingsOpen) return;
            if (await FinishEditingForExitAsync()) OpenPicker();
        }

        async void OpenAlbum()
        {
            if (_busy || SelectedInn is not { View.SupportsInnAlbum: true } inn) return;
            var from = _screenHost.Child;
            _busy = true;
            try
            {
                var entries = await EngineClient.GetAlbumAsync(inn.Path, EditIdFor(inn.Path));
                if (closing || _screenHost.Child != from) return;
                Title = "CardWirth REIWA · アルバム";
                ShowScreen(new InnAlbumScreen(entries, OpenInn), inn.View);
            }
            catch (Exception error)
            {
                if (!closing && _screenHost.Child == from && _layout.XamlRoot is { } root)
                    await InnEditing.NotifyAsync(root, "アルバムを開けませんでした", error.Message);
            }
            finally { _busy = false; UpdateControls(); }
        }

        async void OpenInn()
        {
            if (openingInn || closing) return;
            openingInn = true;
            _screenHost.IsHitTestVisible = false;
            try
            {
                if (SelectedInn is { } opening) await PrepareInnEditingAsync(opening);
            }
            catch (Exception error)
            {
                OpenTitle();
                if (_layout.XamlRoot is { } root) await InnEditing.NotifyAsync(root, "宿の作業を開けませんでした", error.Message);
                return;
            }
            finally { openingInn = false; _screenHost.IsHitTestVisible = true; }
            if (closing) return;
            _audio.PlaySystemMusic("DefInn");
            Title = "CardWirth REIWA · " + (SelectedInn?.View.Name ?? "冒険者の宿");
            var screen = new InnScreen(SelectedInn?.View, innCamp, showCamp => innCamp = showCamp,
                WithCardSound(OpenFormationFromInn), slot => { _audio.PlaySystemEffect("Click"); OpenParty(slot); },
                WithCardSound(OpenScenarioBoard), WithCardSound(OpenGuild), WithCardSound(() => OpenInventory()), WithCardSound(() => OpenInventory(storage: true)),
                WithCardSound(ResumeAdventure), WithCardSound(LeaveInn),
                WithCardSound(ShowInnSnapshots), ShowSettingsAsync, EditInnFundsAsync,
                SelectedInn?.View.HasCheckpoint == true ? DiscardSuspendedAdventure : null, WithCardSound(OpenAlbum));
            ShowScreen(new HeightFitViewport(screen, compactWidth: screen.CompactWidth), bottomBar: screen.BottomBar);
        }
        void OpenTitle()
        {
            _audio.PlaySystemMusic("DefOpen");
            Title = "CardWirth REIWA";
            ShowScreen(new TitleScreen(WithCardSound(OpenPicker), Close, _statusHost, _audio.SoundFont.FallbackNotice));
        }

        async void ApplyStartupSettings()
        {
            if (_settings.StartFullScreen && AppWindow.Presenter.Kind != AppWindowPresenterKind.FullScreen)
                ToggleFullScreen();
            if (!_settings.OpenLastInn || _screenHost.Child is not TitleScreen title) return;
            title.LastInnLoading.SetMessage("前回の宿を読み込んでいます…");
            try
            {
                var path = await Task.Run(ReadLastInnPath);
                if (path is null || closing || _screenHost.Child != title) return;
                var view = await EngineClient.GetAsync(path);
                if (closing || _screenHost.Child != title || _settingsOpen || !_settings.OpenLastInn) return;
                SetInns(new[] { new InnEntry(path, view) }, path);
                OpenInn();
            }
            catch (Exception error)
            {
                System.Diagnostics.Trace.TraceWarning("Could not reopen the last inn: {0}", error);
            }
            finally { title.LastInnLoading.SetMessage(null); }
        }
        async Task WithPickerLoadingAsync(string message, Func<Task> work)
        {
            if (_busy) return;
            pickerScroll.IsEnabled = false;
            choices.Visibility = Visibility.Collapsed;
            _progress.Visibility = Visibility.Collapsed;
            pickerLoading.SetMessage(message);
            try { await RunAsync(work); }
            finally
            {
                pickerLoading.SetMessage(null);
                _progress.Visibility = Visibility.Visible;
                Preview();
                choices.Visibility = Visibility.Visible;
                pickerScroll.IsEnabled = true;
            }
            if (!closing && _screenHost.Child == root && picker.Visibility == Visibility.Visible) ShowSelection();
        }
        async void OpenPicker()
        {
            if (_busy) return;
            _audio.PlaySystemMusic("DefOpen");
            Title = "CardWirth REIWA · 宿の選択";
            pageContent.Child = selection;
            scroll.Visibility = Visibility.Collapsed;
            picker.Visibility = Visibility.Visible;
            ShowScreen(root);
            await WithPickerLoadingAsync("宿を読み込んでいます…", LoadInnsAsync);
        }
        void ShowSelection()
        {
            Title = "CardWirth REIWA · 宿の選択";
            pageContent.Child = selection;
            if (SelectedInn is null) newInn.Focus(FocusState.Programmatic);
            else enter.Focus(FocusState.Programmatic);
        }
        importInn.Click += async (_, _) => await RunAsync(async () =>
        {
            if (await ImportInnAsync(picker.XamlRoot))
            {
                Preview();
                ShowSelection();
            }
        });
        newInn.Click += (_, _) =>
        {
            if (_busy) return;
            _innName.Text = "";
            _creationResult.Text = "";
            Title = "CardWirth REIWA · 宿の作成";
            pageContent.Child = creation;
            _innName.Focus(FocusState.Programmatic);
        };
        createBack.Click += (_, _) => { if (!_busy) ShowSelection(); };
        _create.Click += async (_, _) =>
        {
            await RunAsync(async () =>
            {
                await CreateInnAsync();
                ShowSelection();
            });
        };
        pickBack.Click += (_, _) => { if (!_busy) OpenTitle(); };
        var escape = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, args) => { args.Handled = true; if (_busy) return; if (pageContent.Child == creation) ShowSelection(); else OpenTitle(); };
        picker.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        picker.KeyboardAccelerators.Add(escape);
        enter.Click += async (_, _) =>
        {
            if (_busy || SelectedInn is not { } inn) return;
            _audio.PlaySystemEffect("Click");
            innCamp = false;
            await WithPickerLoadingAsync($"「{inn.View.Name}」を開いています…", async () =>
            {
                await RememberInnAsync(inn.Path);
                if (!closing) OpenInn();
            });
        };
        returnToInn.Click += (_, _) => { if (!_busy) OpenInn(); };

        AppWindow.Closing += async (_, args) =>
        {
            if (closingApproved || _innEditing is null) return;
            args.Cancel = true;
            if (_busy || openingInn || _settingsOpen) return;
            if (_screenHost.Child is AdventureScreen)
            {
                if (_layout.XamlRoot is { } root)
                    await new ContentDialog { XamlRoot = root, Title = "冒険中の宿は閉じられません",
                        Content = "帰宿するか、冒険を中断してから閉じてください。", CloseButtonText = "戻る" }.ShowAsync();
                return;
            }
            if (await FinishEditingForExitAsync())
            {
                closingApproved = true;
                Close();
            }
        };
        Closed += async (_, _) =>
        {
            closing = true;
            _innEditing?.Dispose();
            _discord.Dispose();
            _audio.Dispose();
            if (_screenHost.Child is AdventureScreen adventure) await adventure.CloseAsync();
        };
        OpenTitle();
        ShowParty();
        _discord.SetEnabled(_settings.ShareDiscordActivity);
        DispatcherQueue.TryEnqueue(ApplyStartupSettings);
    }

    private void ConfigureTitleBar()
    {
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;

        var titleBar = AppWindow.TitleBar;
        var themeSettings = ThemeSettings.CreateForWindowId(AppWindow.Id);
        void UpdateColors()
        {
            if (themeSettings.HighContrast)
            {
                titleBar.ResetToDefault();
                return;
            }

            titleBar.BackgroundColor = titleBar.ButtonBackgroundColor = Binding.Color;
            titleBar.ForegroundColor = titleBar.ButtonForegroundColor = Ivory.Color;
            titleBar.InactiveBackgroundColor = titleBar.ButtonInactiveBackgroundColor = ColorFromRgb(0x42363A);
            titleBar.InactiveForegroundColor = titleBar.ButtonInactiveForegroundColor = ColorFromRgb(0xD5C8B5);
            titleBar.ButtonHoverBackgroundColor = Seal.Color;
            titleBar.ButtonPressedBackgroundColor = Seal.Color;
            titleBar.ButtonHoverForegroundColor = titleBar.ButtonPressedForegroundColor = Ivory.Color;
        }

        long colorCallback = Binding.RegisterPropertyChangedCallback(
            Microsoft.UI.Xaml.Media.SolidColorBrush.ColorProperty, (_, _) => UpdateColors());
        bool closed = false;
        void ContrastChanged(ThemeSettings sender, object args) => DispatcherQueue.TryEnqueue(() =>
        {
            if (!closed) UpdateColors();
        });
        themeSettings.Changed += ContrastChanged;
        Closed += (_, _) =>
        {
            closed = true;
            Binding.UnregisterPropertyChangedCallback(Microsoft.UI.Xaml.Media.SolidColorBrush.ColorProperty, colorCallback);
            themeSettings.Changed -= ContrastChanged;
        };
        UpdateColors();
    }

    private static string LastInnFile => Path.Combine(EngineClient.InnDirectory, "last-inn.txt");

    private static async Task RememberInnAsync(string path)
    {
        try { await Task.Run(() => File.WriteAllText(LastInnFile, Path.GetFileName(path))); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static string? ReadLastInnPath()
    {
        if (!File.Exists(LastInnFile)) return null;
        try
        {
            string name = Path.GetFileName(File.ReadAllText(LastInnFile));
            return name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(EngineClient.InnDirectory, name) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    private InnEntry? SelectedInn => _innList.SelectedItem as InnEntry;

    private async Task LoadInnsAsync()
    {
        string? previousPath = SelectedInn?.Path;
        int previousSlot = _partyList.SelectedIndex;
        var (lastPath, loaded, failures) = await Task.Run(async () =>
        {
            string? preferred = previousPath ?? ReadLastInnPath();
            string directory = EngineClient.InnDirectory;
            Directory.CreateDirectory(directory);
            var entries = new List<InnEntry>();
            var failed = new List<string>();
            foreach (string path in Directory.EnumerateFiles(directory, "*.json"))
            {
                try { entries.Add(new InnEntry(path, await EngineClient.GetAsync(path))); }
                catch (Exception error) { failed.Add($"{Path.GetFileName(path)} · {error.Message}"); }
            }
            return (preferred, entries, failed);
        });

        if (loaded.Count > 0 || failures.Count == 0)
        {
            SetInns(loaded, lastPath);
            if (SelectedInn?.Path == lastPath && lastPath is not null)
            {
                _partyList.SelectedIndex = Math.Min(previousSlot, _partyList.Items.Count - 1);
            }
        }

        if (failures.Count > 0)
        {
            ShowNotice("宿を読み込めませんでした", failures[0], InfoBarSeverity.Warning);
        }
    }

    private static string ResumeFailureReason(string detail)
    {
        const string missingWsn = "missing WSN resource ";
        if (detail.StartsWith(missingWsn, StringComparison.Ordinal))
            return $"シナリオのファイルが見つかりません（{detail[missingWsn.Length..]}）。";
        if (detail.Contains("unsupported WSN checkpoint version", StringComparison.Ordinal) ||
            detail.Contains("unsupported NEXT checkpoint version", StringComparison.Ordinal))
            return "この中断データの保存形式には対応していません。";
        return detail;
    }

    private async Task PrepareInnEditingAsync(InnEntry inn)
    {
        if (_innEditing is { } active)
        {
            if (active.Path == inn.Path) return;
            throw new InvalidOperationException("先に開いている宿の作業を閉じてください。");
        }
        if (!inn.View.SupportsInnEditSessions) return;
        var (editing, working) = await InnEditing.OpenAsync(inn.Path, inn.View, _settings.InnAutoSave);
        _innEditing = editing;
        if (editing is not null) ReplaceInn(inn, working, -1);
    }

    private async Task<bool> FinishEditingForExitAsync(bool ownedBusy = false)
    {
        if (_innEditing is not { } active) return true;
        if ((_busy && !ownedBusy) || _layout.XamlRoot is not { } root) return false;
        _busy = true;
        try
        {
            var status = await active.StatusAsync();
            var working = status.Inn!;
            if (working.HasCheckpoint)
            {
                // The explicit suspension remains reopenable with this marker, even after process exit.
                active.Dispose();
                _innEditing = null;
                return true;
            }
            var choice = status.Dirty ? await InnEditing.AskToCloseAsync(root) : ContentDialogResult.Secondary;
            if (choice == ContentDialogResult.None) return false;
            var result = choice == ContentDialogResult.Primary ? await active.CommitAsync(working.Revision)
                : await active.DiscardAsync(working.Revision);
            if (!result.Closed)
                throw new InvalidOperationException(result.Committed ? "宿の進行は保存されましたが、作業を閉じられませんでした。"
                    : "宿の作業を閉じられませんでした。");
            active.Forget();
            active.Dispose();
            _innEditing = null;
            if (SelectedInn is { } inn && inn.Path == active.Path)
                ReplaceInn(inn, result.Inn ?? await EngineClient.GetAsync(inn.Path), -1);
            return true;
        }
        catch (Exception error)
        {
            await InnSnapshotScreen.ShowErrorAsync(root, error);
            return false;
        }
        finally { _busy = ownedBusy; UpdateControls(); }
    }

    private static InnSnapshot AutosaveOf(string path, InnView current)
    {
        long? savedAt = null;
        try
        {
            var file = new FileInfo(path);
            if (file.Exists) savedAt = new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeSeconds();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The engine's successful read and revision still allow loading this record.
        }
        return new(true, savedAt, current.Revision, InnSnapshot.AutomaticSlot, MemberNames: current.Members);
    }

    private async Task<HashSet<string>> ReadInnNamesAsync()
    {
        var known = new HashSet<string>(_inns.Select(entry => entry.View.Name), StringComparer.OrdinalIgnoreCase);
        foreach (string path in Directory.EnumerateFiles(EngineClient.InnDirectory, "*.json"))
        {
            try { known.Add((await EngineClient.GetAsync(path)).Name); }
            catch (InvalidOperationException) { /* An unreadable record has no confirmed name to compare. */ }
        }
        return known;
    }

    private async Task CreateInnAsync()
    {
        string directory = EngineClient.InnDirectory;
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, $"{Guid.NewGuid():N}.json");
        InnView view = await EngineClient.CreateAsync(path, _innName.Text.Trim());
        SetInns(_inns.Append(new InnEntry(path, view)), path);
        _innName.Text = string.Empty;
        _creationResult.Text = "作成完了";
    }

    private async Task<InnView> UpdateInnAsync(string path, Func<InnEntry, Task<InnView>> update)
    {
        if (SelectedInn is not { } current || current.Path != path)
            throw new InvalidOperationException("宿を開き直してください。");
        try
        {
            return await update(current);
        }
        catch (InnConflictException error)
        {
            InnView refreshed;
            try
            {
                refreshed = await EngineClient.GetAsync(path, EditIdFor(path));
            }
            catch (Exception readError)
            {
                throw new InvalidOperationException($"宿を読み直せませんでした。{readError.Message}", readError);
            }
            ReplaceInn(current, refreshed, -1);
            throw new InnConflictException("他の操作で宿が更新されたため、最新の記録を読み直しました。", error);
        }
    }

    private static Button PartyMoveButton(string label, bool down = false)
    {
        var button = CompactIconButton(Symbol.Up, label);
        if (down && button.Content is FrameworkElement icon)
        {
            icon.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
            icon.RenderTransform = new Microsoft.UI.Xaml.Media.RotateTransform { Angle = 180 };
        }
        return button;
    }

    private async Task MoveAndKeepFocusAsync(Button direction, Button otherDirection, int offset)
    {
        bool hadFocus = direction.FocusState != FocusState.Unfocused;
        int selectedBefore = _partyList.SelectedIndex;
        await RunAsync(() => MoveMemberAsync(offset));
        int selectedAfter = _partyList.SelectedIndex;
        if (selectedAfter < 0 || selectedAfter == selectedBefore) return;
        _partyList.ScrollIntoView(_partyList.Items[selectedAfter]);
        // The requested direction is disabled on reaching the end of the list.
        if (hadFocus)
            (direction.IsEnabled ? direction : otherDirection).Focus(FocusState.Programmatic);
    }

    private async Task MoveMemberAsync(int offset)
    {
        if (SelectedInn is not { } inn)
        {
            return;
        }

        int current = _partyList.SelectedIndex;
        int target = current + offset;
        if (current < 0 || target < 0 || target >= inn.View.Members.Length)
        {
            return;
        }

        int[] order = MoveOrder(inn.View.Members.Length, current, target);
        InnView view = await UpdateInnAsync(inn.Path,
            current => EngineClient.ReorderAsync(current.Path, order, current.View.Revision, EditIdFor(current.Path)));
        ReplaceInn(inn, view, target);
        ShowNotice("パーティの順番を保存しました", string.Empty, InfoBarSeverity.Success);
    }

    private static int[] MoveOrder(int count, int current, int target)
    {
        var order = Enumerable.Range(0, count).ToList();
        order.RemoveAt(current);
        order.Insert(target, current);
        return order.ToArray();
    }

    private void ReplaceInn(InnEntry inn, InnView view, int selectedSlot)
    {
        SetInns(_inns.Select(entry => entry.Path == inn.Path ? new InnEntry(inn.Path, view) : entry), inn.Path);
        _partyList.SelectedIndex = selectedSlot;
    }

    private void SetInns(IEnumerable<InnEntry> entries, string? selectedPath)
    {
        _inns = entries.OrderBy(entry => entry.View.Name, StringComparer.CurrentCulture)
            .ThenBy(entry => entry.Path, StringComparer.Ordinal)
            .ToList();

        _innList.ItemsSource = _inns;
        _innList.SelectedItem = _inns.Find(entry => entry.Path == selectedPath) ?? _inns.FirstOrDefault();
        _innEmpty.Visibility = _inns.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _innList.Visibility = _inns.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        ShowParty();
    }

    private void ShowParty()
    {
        InnView? view = SelectedInn?.View;
        _partyHeading.Text = view is null ? "パーティ" : $"パーティ（{view.Members.Length}/{MaxPartySize}人）";
        _partyHint.Text = view switch
        {
            null => "宿を選択するとパーティを表示します。",
            { HasCheckpoint: true } => "中断中の冒険があります。冒険の再開または終了後にパーティを変更できます。",
            _ => ""
        };
        _partyHint.Visibility = string.IsNullOrEmpty(_partyHint.Text) ? Visibility.Collapsed : Visibility.Visible;

        _partyList.ItemsSource = view?.Members.Select((name, index) => $"{index + 1}  {name}").ToArray();
        UpdateControls();
    }

    private void UpdateControls()
    {
        InnView? view = SelectedInn?.View;
        int count = view?.Members.Length ?? 0;
        int slot = _partyList.SelectedIndex;
        bool canEdit = !_busy && view is { HasCheckpoint: false };
        _progress.Opacity = _busy ? 1 : 0;
        _progress.IsIndeterminate = _busy;
        _innList.IsEnabled = !_busy;
        _partyList.IsEnabled = !_busy;
        _innName.IsEnabled = !_busy;
        _create.IsEnabled = !_busy && !string.IsNullOrWhiteSpace(_innName.Text);
        _up.IsEnabled = canEdit && slot > 0;
        _down.IsEnabled = canEdit && slot >= 0 && slot < count - 1;
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (_busy)
        {
            return;
        }

        _creationResult.Text = "";
        _busy = true;
        _notice.IsOpen = false;
        UpdateControls();
        try
        {
            await action();
        }
        catch (Exception error)
        {
            ShowNotice("操作を完了できませんでした", error.Message, InfoBarSeverity.Error);
        }
        finally
        {
            _busy = false;
            UpdateControls();
        }
    }

    private void ShowNotice(string title, string message, InfoBarSeverity severity)
    {
        _notice.Title = title;
        _notice.Message = message;
        _notice.Severity = severity;
        _notice.IsOpen = true;
    }

    private static StackPanel Stack(params UIElement[] children)
    {
        var stack = new StackPanel { Spacing = 10 };
        foreach (UIElement child in children)
        {
            stack.Children.Add(child);
        }
        return stack;
    }

    private sealed record InnEntry(string Path, InnView View)
    {
        public override string ToString() => View.Name;
    }
}

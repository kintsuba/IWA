using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class InnScreen : Grid
{
    private const double CardGap = 14;
    private const double ResumeInset = 20;
    private const double ArtWidth = 248;
    private const double ArtGap = 24;
    private const double PageInset = CoverMargin + CoverContentInset + PageContentInset;
    private readonly MenuCards _commands, _campCommands;
    private readonly PartyRow? _members;
    private InnView? _currentInn;
    internal PadFlyoutMenu? PadOperationMenu { get; private set; }
    internal void RefreshInspectorRecord(InnView inn) => _currentInn = inn;

    public InnScreen(InnView? inn, bool camping, Action<bool> changeMode,
        Action openFormation, Action<int> openMemberCards, Action openBoard, Action openInformant, Action openGuild, Action openInventory, Action openStorage,
        Action resume, Action leave, Action save, Func<Task> showSettings, Func<Task> editFunds, Action? discardCheckpoint = null, Action? openAlbum = null, Func<Task<(InnView Inn, InventoryView Inventory)>>? loadInventory = null, Action? openSkinSystem = null, Func<string, int, string, Task<InnView?>>? saveMemberDescription = null, Action? toggleUtility = null, Action? toggleDebug = null, CouponEditorAccess? couponEditor = null,
        Func<string, int, int, Task>? saveLevel = null, Action? openDebugCheckpoints = null)
    {
        bool party = inn?.Members.Length > 0;
        camping &= party;
        var heading = Heading(inn?.Name ?? "冒険者の宿");
        var page = new StackPanel { Spacing = 18 };
        page.Children.Add(heading);
        if (inn?.Skin is { } skin)
        {
            var notice = Text($"{skin.Definition?.Name ?? skin.Id}（Pyスキン・試験的機能）", 14, Muted, role: FontRole.Status);
            notice.TextWrapping = TextWrapping.Wrap;
            page.Children.Add(notice);
        }

        bool canResume = inn?.HasCheckpoint == true;
        var commands = _commands = new MenuCards();
        var campCommands = _campCommands = new MenuCards();
        commands.Add("パーティ編成", "COMMAND2", openFormation,
            "冒険者を登録し、パーティに加えたり、待機に戻したりします。並べ替えや解散もできます。");
        if (inn is not null)
        {
            if (openSkinSystem is not null)
                commands.Add("スキンの宿画面", "COMMAND0", openSkinSystem,
                    "試験的機能：選択中のPyスキン独自の宿画面やイベントを開きます。一部は未対応です。従来の宿画面にも戻れます。");
            commands.Add("アルバム", "COMMAND3", inn.SupportsInnAlbum ? openAlbum : null,
                "冒険の途中で亡くなった冒険者の記録を読みます。");
            if (!canResume)
                commands.Add("冒険の再開", "COMMAND4", null,
                    "中断した冒険を再開します。今は中断中の冒険がありません。");
            commands.Add("冒険者のギルド", "GUILD", openGuild,
                "インターネットで公開されているシナリオを探し、作品の紹介や配布先を確認します。");
            commands.Add("貼紙を見る", "COMMAND6", openBoard,
                "パソコンにあるシナリオを選んで冒険に出発します。新しいシナリオの追加もできます。");
            commands.Add("カード置場", "COMMAND5", inn.SupportsSharedStorage ? openStorage : null,
                "宿に保管しているカードを確認します。荷物袋から預けたり、荷物袋に取り出したりできます。");
            if (party)
            {
                const string backpack = "パーティで共有するカードを確認します。仲間に渡したり、仲間の所有カードを荷物袋に戻したりできます。";
                commands.Add("荷物袋", "COMMAND7", openInventory, backpack);
                campCommands.Add("荷物袋", "COMMAND7", openInventory, backpack);
                campCommands.Add("パーティ編成", "COMMAND2", openFormation,
                    "パーティの仲間を確認し、並び順を変更します。");
            }
            else commands.ReserveSlot();
            commands.Add("情報屋", "INFORMANT", openInformant,
                "済印のある作品や、冒険を終えて宿に戻った作品のカード、称号、台詞を調べます。別の結末に触れる情報も含まれます。");
            if (inn.SupportsInnSnapshots && !inn.HasCheckpoint)
                commands.Add("セーブ", "COMMAND11", save,
                    "今の宿の状態を保存枠に記録します。以前の記録を別の宿として復元することもできます。");
        }
        commands.Add("宿を出る", "COMMAND1", leave, "今の宿を出て、宿の選択画面に戻ります。");

        int menuCount = commands.Children.Count;
        if (canResume)
            commands.Add("冒険の再開", "COMMAND4", resume, "中断したところから冒険を続けます。");

        var room = new Grid { RowSpacing = 18 };
        room.ColumnDefinitions.Add(new ColumnDefinition());
        room.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        room.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        room.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        bool hasIllustration = ClassicPictures.HasPicture("AdventurersInn");
        if (hasIllustration)
        {
            var art = new Border
            {
                Child = ClassicPictures.Picture("AdventurersInn", CompositionStretch.Uniform),
                Background = Brush(WarmControlDark), BorderBrush = Edge, BorderThickness = new Thickness(2),
                Padding = new Thickness(4), MaxWidth = ArtWidth, Height = 164
            };
            var picture = WithShadow(art, blur: 10, depth: 4);
            picture.MaxWidth = ArtWidth;
            picture.VerticalAlignment = VerticalAlignment.Center;
            room.Children.Add(picture);
        }
        room.Children.Add(commands);
        room.Children.Add(campCommands);
        page.Children.Add(room);
        if (discardCheckpoint is not null && inn?.HasCheckpoint == true)
        {
            var discard = Button("中断した冒険を破棄…", ButtonRole.Subtle, discardCheckpoint);
            var checkpoint = new Grid();
            checkpoint.ColumnDefinitions.Add(new ColumnDefinition());
            checkpoint.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var hint = Text("「冒険の再開」で中断した冒険を続けられます。", 16, AccentText);
            hint.VerticalAlignment = VerticalAlignment.Center;
            checkpoint.Children.Add(hint);
            SetColumn(discard, 1);
            checkpoint.Children.Add(discard);
            page.Children.Add(checkpoint);
        }

        if (inn is not null)
        {
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _currentInn = inn;
            Func<int, InspectorPerson, Task>? editDescription = null;
            Func<string, int, InspectorPerson, Task>? editCoupons = null;
            Func<string, int, InspectorPerson, Task>? adjustLevel = null;
            if (!inn.HasCheckpoint && saveLevel is not null)
            {
                adjustLevel = async (revision, slot, person) =>
                {
                    if (XamlRoot is not { } root) return;
                    if (await AdventurerEditDialog.ShowLevelAsync(root, person, false) is int level)
                        await saveLevel(revision, slot, level);
                };
            }
            if (!inn.HasCheckpoint && inn.SupportsSetDescription && saveMemberDescription is not null)
            {
                editDescription = async (slot, person) =>
                {
                    if (XamlRoot is not { } root || slot < 0 || slot >= _currentInn!.Members.Length) return;
                    string revision = _currentInn!.Revision;
                    string? value = await AdventurerEditDialog.ShowDescriptionAsync(root, person.Name, person.Description);
                    if (value is null || value == person.Description.ReplaceLineEndings("\n")) return;
                    if (await saveMemberDescription(revision, slot, value) is not { } updated) return;
                    _currentInn = updated;
                    // A description-only edit leaves the inn cards and the currently open drawer in place.
                    InspectorData.ShowInn(this, _currentInn!, slot, loadInventory, editDescription: editDescription, refresh: true, editCoupons: editCoupons, adjustLevel: adjustLevel);
                };
            }
            if (couponEditor is not null && couponEditor.Available(_currentInn!))
            {
                editCoupons = async (revision, slot, person) =>
                {
                    if (XamlRoot is not { } root || slot < 0 || slot >= _currentInn!.Members.Length || !couponEditor.Available(_currentInn!)) return;
                    if (_currentInn!.Revision != revision) throw new InnConflictException("編集対象の冒険者が更新されています。");
                    var updated = await couponEditor.EditAsync(root, person.Name, revision, null, slot);
                    if (updated is null) return;
                    _currentInn = updated;
                    InspectorData.ShowInn(this, _currentInn!, slot, loadInventory,
                        editDescription: editDescription, refresh: true, editCoupons: editCoupons, adjustLevel: adjustLevel);
                };
            }
            var members = _members = new PartyRow(inn, openMemberCards, inspectMember: (anchor, slot) =>
                InspectorData.ShowInn(anchor, _currentInn!, slot, loadInventory, editDescription: editDescription, editCoupons: editCoupons, adjustLevel: adjustLevel),
                reserveEmptySpace: true, showLevels: true);
            SetRow(members, 1);
            Children.Add(members);
        }

        int preferredColumns = Math.Max(2, (menuCount + 1) / 2);
        double commandsWidth = preferredColumns * CardFace.DefaultWidth + (preferredColumns - 1) * CardGap;
        double resumeWidth = canResume ? CardFace.DefaultWidth + CardGap + ResumeInset : 0;
        commandsWidth += resumeWidth;
        double roomWidth = commandsWidth + (hasIllustration ? ArtWidth + ArtGap : 0);
        double coverWidth = PartyCoverWidth;
        double compactWidth = Math.Min(roomWidth + 2 * PageInset, coverWidth + 2 * CoverMargin);
        void ArrangeRoom(double viewportWidth)
        {
            double width = Math.Max(0, Math.Min(viewportWidth, coverWidth + 2 * CoverMargin) - 2 * PageInset);
            double besideWidth = campCommands.Visibility == Visibility.Visible
                ? ArtWidth + ArtGap + 2 * CardFace.DefaultWidth + CardGap : roomWidth;
            bool beside = hasIllustration && width >= besideWidth;
            // A zero-width column still contributes ColumnSpacing.
            room.ColumnSpacing = beside ? ArtGap : 0;
            room.ColumnDefinitions[0].Width = beside ? new GridLength(ArtWidth) : new GridLength(1, GridUnitType.Star);
            room.ColumnDefinitions[1].Width = beside ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            double availableWidth = beside ? width - ArtWidth - room.ColumnSpacing : width;
            foreach (var cards in new[] { commands, campCommands })
            {
                SetColumn(cards, beside ? 1 : 0);
                SetRow(cards, hasIllustration && !beside ? 1 : 0);
            }
            double cardLimit = ResponsiveLayout.InnCardLimit(this);
            ArrangeCards(commands, availableWidth - resumeWidth, preferredColumns, canResume, cardLimit);
            ArrangeCards(campCommands, availableWidth, 2, maxCardWidth: cardLimit);
        }

        void ShowMode(bool showCamp)
        {
            commands.Visibility = showCamp ? Visibility.Collapsed : Visibility.Visible;
            campCommands.Visibility = showCamp ? Visibility.Visible : Visibility.Collapsed;
        }
        ShowMode(camping);
        IsCamping = camping;
        if (inn is not null)
        {
            BottomBar = StatusBar.ForInn(inn, camping, showCamp =>
            {
                IsCamping = showCamp;
                ShowMode(showCamp);
                changeMode(showCamp);
            }, showSettings, editFunds, toggleUtility, toggleDebug, menu => PadOperationMenu = menu, openDebugCheckpoints);
        }
        var cover = Cover(Page(page), width: coverWidth, height: double.PositiveInfinity);
        cover.VerticalAlignment = VerticalAlignment.Center;
        var upper = new RoomLayout(ArrangeRoom) { Children = { cover } };
        Children.Insert(0, new HeightFitViewport(upper, compactWidth: compactWidth));
    }

    internal Border? BottomBar { get; }
    internal bool IsCamping { get; private set; }
    internal Control? FirstMenuButton => PadNavigation.Candidates(IsCamping ? _campCommands : _commands).FirstOrDefault();

    internal bool HandlePadDirection(PadAction action, Control? focused)
    {
        if (focused is null) return false;
        var menu = IsCamping ? _campCommands : _commands;
        if (action is PadAction.Left or PadAction.Right)
            return menu.WrapHorizontal(focused, action == PadAction.Right ? 1 : -1);
        // Moving down from the last menu row must not jump diagonally past the
        // party to the status bar, even when there is only one adventurer.
        if (action != PadAction.Down || !menu.IsBottomRow(focused) || _members is null ||
            PadNavigation.Bounds(focused, this) is not { } origin) return false;
        var closest = _members.MemberButtons.Where(PadNavigation.Available)
            .Select(button => (Button: button, Bounds: PadNavigation.Bounds(button, this)))
            .Where(candidate => candidate.Bounds is not null)
            .OrderBy(candidate => Math.Abs(candidate.Bounds!.Value.CenterX - origin.CenterX))
            .FirstOrDefault().Button;
        return closest is not null && PadNavigation.Focus(closest);
    }

    internal void ToggleCamp(bool? value = null)
    {
        if (BottomBar is null) return;
        var target = value ?? !IsCamping;
        var candidates = PadNavigation.Candidates(BottomBar);
        var button = candidates.FirstOrDefault(c =>
            Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(c) == (target ? "InnCamp" : "InnTable"));
        if (button is not null) PadNavigation.Activate(button);
    }

    private sealed class RoomLayout(Action<double> arrangeCards) : Grid
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            arrangeCards(availableSize.Width);
            return base.MeasureOverride(availableSize);
        }
    }

    private sealed class MenuCards : Grid
    {
        private readonly List<InspectorCard> _details = [];
        private readonly List<FrameworkElement> _anchors = [];
        private readonly List<(Control Button, FrameworkElement Frame)> _padCards = [];

        internal MenuCards()
        {
            ColumnSpacing = RowSpacing = CardGap;
            HorizontalAlignment = HorizontalAlignment.Center;
        }

        internal bool WrapHorizontal(Control focused, int delta)
        {
            var current = _padCards.FirstOrDefault(card => card.Button == focused).Frame;
            if (current is null) return false;
            int row = GetRow(current);
            var rowCards = _padCards.Where(card => PadNavigation.Available(card.Button) &&
                    GetRow(card.Frame) <= row && row < GetRow(card.Frame) + GetRowSpan(card.Frame))
                .OrderBy(card => GetColumn(card.Frame)).Select(card => card.Button).ToArray();
            int index = Array.IndexOf(rowCards, focused);
            if (index < 0) return false;
            if (rowCards.Length > 1) PadNavigation.Focus(rowCards[(index + delta + rowCards.Length) % rowCards.Length]);
            return true; // A row of one card must not jump to the controls below.
        }

        internal bool IsBottomRow(Control focused)
        {
            var current = _padCards.FirstOrDefault(card => card.Button == focused).Frame;
            return current is not null && GetRow(current) + GetRowSpan(current) >= RowDefinitions.Count;
        }

        // An empty backpack slot preserves the table geometry, without an invisible button.
        internal void ReserveSlot() => Children.Add(new Border
        {
            Width = CardFace.DefaultWidth, Height = CardFace.HeightFor(CardFace.DefaultWidth),
            IsHitTestVisible = false
        });

        internal void Add(string name, string picture, Action? action, string description, FrameworkElement? art = null)
        {
            var frame = CardFace.Command(name, picture, action, out var button, art);
            Children.Add(frame);
            _padCards.Add((button, frame));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(button, description);
            // A disabled button cannot receive input, but its frame can still show the explanation.
            FrameworkElement anchor = button.IsEnabled ? button : frame;
            if (!button.IsEnabled)
            {
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(frame, description);
            }
            int index = _details.Count;
            _details.Add(new InspectorCard(name, "メニューカード", description));
            _anchors.Add(anchor);
            DetailInspector.Bind(anchor, () => DetailInspector.ShowCards(anchor, _details, index, i => _anchors[i]));
        }
    }

    private static void ArrangeCards(Grid cards, double width, int maxColumns, bool separateResume = false, double maxCardWidth = CardFace.DefaultWidth)
    {
        int columns = Math.Clamp((int)((width + CardGap) / (CardFace.DefaultWidth + CardGap)), 1, maxColumns);
        int totalColumns = columns + (separateResume ? 1 : 0);
        double cardWidth = Math.Clamp(Math.Floor((width - (columns - 1) * CardGap) / columns), CardFace.DefaultWidth, maxCardWidth);
        int mainCount = cards.Children.Count - (separateResume ? 1 : 0);
        for (int i = 0; i < mainCount; i++)
            if (cards.Children[i] is FrameworkElement card && card.Width != cardWidth)
                CardFace.Resize(card, cardWidth);
        if (cards.ColumnDefinitions.Count == totalColumns) return;
        cards.ColumnDefinitions.Clear();
        cards.RowDefinitions.Clear();
        for (int column = 0; column < totalColumns; column++)
            cards.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        int count = cards.Children.Count - (separateResume ? 1 : 0);
        for (int i = 0; i < count; i++)
        {
            if (i % columns == 0) cards.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var card = (FrameworkElement)cards.Children[i];
            Grid.SetColumn(card, i % columns);
            Grid.SetRow(card, i / columns);
        }
        if (separateResume)
        {
            var resume = (FrameworkElement)cards.Children[count];
            Grid.SetColumn(resume, columns);
            Grid.SetRowSpan(resume, cards.RowDefinitions.Count);
            resume.VerticalAlignment = VerticalAlignment.Center;
            resume.Margin = new Thickness(ResumeInset, 0, 0, 0);
        }
    }
}

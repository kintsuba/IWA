using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class PartyFormationScreen : Grid
{
    internal const double MinimumLayoutHeight = 480;
    private readonly ListView _roster = new();
    private readonly ContentControl _detail = new()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Top
    };
    private readonly TextBlock _message = Text("", NoteSize, Muted, role: FontRole.Status);
    private readonly Button _back = CompactIconButton(Symbol.Back, "戻る");
    private readonly Button _new;
    private ScrollViewer? _traits;
    private double _minimumTraitHeight;
    private bool _busy;

    public PartyFormationScreen(InnView inn, long? selectedId, int selectedSlot,
        Action back, Action<long?, int> create, Func<AdventurerView, Task> enlist,
        Func<int, int, Task<bool>> move, Func<int, Task> dismiss, Func<Task> dissolve, Func<int?, Task> switchParty,
        Func<Task<(InnView Inn, InventoryView Inventory)>>? loadInventory = null,
        Func<long, Task<InspectorCard[]>>? inspectAdventurer = null,
        Func<AdventurerView, Task>? grow = null)
    {
        StyleList(_roster);
        _roster.IsTabStop = true;
        PadNavigation.Register(_roster, () => { if (SelectedEnlistButton() is { } enlistAction) PadNavigation.Focus(enlistAction); }, "formation-roster");

        bool hasEntries = inn.SupportsRoster && inn.Adventurers.Length > 0;
        _new = Button("新規", ButtonRole.Primary, accessibleName: "新規登録");
        var index = new Grid { RowSpacing = 6 };
        index.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var scroll = new ScrollViewer
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        AutomationProperties.SetAutomationId(scroll, "FormationPage");

        var spread = new Grid();
        spread.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.24, GridUnitType.Star) });
        spread.ColumnDefinitions.Add(new ColumnDefinition());
        spread.RowDefinitions.Add(new RowDefinition());
        spread.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0) });
        var rosterPage = Page(hasEntries ? index : scroll, compact: true);
        var detailPage = Page(_detail, right: true);
        rosterPage.QuietFrame(); detailPage.QuietFrame();
        Grid.SetColumn(detailPage, 1);
        if (hasEntries)
        {
            spread.Children.Add(rosterPage);
            spread.Children.Add(detailPage);
            scroll.Content = spread;
        }
        else
        {
            scroll.Content = index;
        }

        var party = new StackPanel { Spacing = 6 };
        var heading = Heading("", PageTitleSize);
        heading.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = "パーティ編成" });
        heading.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
        {
            Text = $"  {inn.Members.Length}\u00a0/\u00a06\u2060人", FontSize = UiFonts.Size(FontRole.Heading, SectionTitleSize),
            Foreground = Muted, FontWeight = Microsoft.UI.Text.FontWeights.Normal
        });

        var up = MemberAction(Symbol.Back, "前へ");
        var down = MemberAction(Symbol.Forward, "後ろへ");
        var remove = MemberAction(Symbol.Cancel, "待機に戻す");
        if (!UseContrastTheme) remove.Resources["ButtonForegroundPointerOver"] = Brush(0xE13B38);
        var enlistButtons = new List<Button>();
        var growButton = Button("年代変更", ButtonRole.Subtle);
        growButton.Visibility = Visibility.Collapsed;
        AutomationProperties.SetAutomationId(growButton, "GrowAdventurer");
        var partyHeader = NavigationHeader(_back, heading, spacing: 10);
        var partyActions = Button("パーティを解散", ButtonRole.Subtle);
        AutomationProperties.SetAutomationId(partyActions, "DissolveParty");
        bool hasParty = inn.Members.Length > 0;
        bool canSwitch = inn.WaitingParties is { } && (hasParty || inn.WaitingParties.Length > 0);
        if (canSwitch)
            partyActions.Content = !hasParty ? "パーティ切替" :
                inn.WaitingParties!.Length == 0 ? "待機・解散" : "待機・切替・解散";
        party.Children.Add(!inn.HasCheckpoint && (canSwitch || inn.SupportsDissolveParty && hasParty)
            ? Header(partyHeader, partyActions) : partyHeader);
        bool canEdit = !inn.HasCheckpoint;
        bool canEnlist = canEdit && inn.SupportsRoster && inn.Members.Length < 6;
        bool canDismiss = canEdit && inn.SupportsDismissAdventurer;
        int slot = Math.Clamp(selectedSlot, -1, inn.Members.Length - 1);
        var row = new PartyRow(inn, memberSlot =>
        {
            slot = memberSlot;
            UpdateControls();
        }, (up, down, remove), (anchor, selected) => !_busy && InspectorData.ShowInn(anchor, inn, selected, loadInventory));
        row.SelectSlot(slot);
        void UpdateControls()
        {
            up.IsEnabled = !_busy && canEdit && slot > 0;
            down.IsEnabled = !_busy && canEdit && slot >= 0 && slot < inn.Members.Length - 1;
            remove.IsEnabled = !_busy && canDismiss && slot >= 0;
            partyActions.IsEnabled = !_busy && canEdit && (canSwitch || inn.SupportsDissolveParty && hasParty);
            _back.IsEnabled = !_busy;
            _new.IsEnabled = !_busy && canEdit && inn.SupportsRoster;
            var age = Selected?.Age;
            growButton.Visibility = grow is not null && age is not null ? Visibility.Visible : Visibility.Collapsed;
            growButton.Content = age?.Retiring == true ? "永眠…" : "年代変更…";
            growButton.IsEnabled = !_busy && canEdit && age is not null && grow is not null;
            foreach (var enlistButton in enlistButtons)
                enlistButton.IsEnabled = !_busy && canEnlist;
        }
        Task Enlist(AdventurerView adventurer) =>
            ChangeAsync("Error.Enlist", () => enlist(adventurer), UpdateControls);
        async Task Move(int from, int to)
        {
            if (_busy) return;
            var focused = up.FocusState == FocusState.Keyboard ? up :
                down.FocusState == FocusState.Keyboard ? down : null;
            await ChangeAsync("Error.Reorder", async () =>
            {
                if (!await move(from, to)) return;
                row.MoveMember(from, to);
                slot = to;
                row.SelectSlot(slot);
            }, UpdateControls, rosterChanges: false);
            if (focused is not null && slot >= 0)
            {
                var target = focused.IsEnabled ? focused : row.MemberButtons.Single(button => row.SlotOf(button) == slot);
                target.Focus(FocusState.Keyboard);
            }
        }
        Task Dismiss(int memberSlot) =>
            ChangeAsync("Error.Dismiss", () => dismiss(memberSlot), UpdateControls);

        async Task ConfirmDissolve()
        {
            if (!partyActions.IsEnabled || XamlRoot is not { } root) return;
            var dialog = new CenteredActionDialog
            {
                XamlRoot = root,
                RequestedTheme = DisplayTheme, Background = FooterPaper, BorderBrush = Edge,
                Title = Text("パーティを解散しますか？", 22, AccentText, role: FontRole.Heading),
                Content = Text(DissolveDescription(inn), 17, Ink, role: FontRole.Dialog),
                PrimaryButtonText = "解散する",
                CloseButtonText = "キャンセル",
                DefaultButton = ContentDialogButton.Close
            };
            AutomationProperties.SetName(dialog, "パーティを解散しますか？");
            await ChangeAsync("Error.Disband", async () =>
            {
                if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                    await dissolve();
            }, UpdateControls);
        }

        growButton.Click += async (_, _) =>
        {
            if (!growButton.IsEnabled || Selected is not { Age: { } age } adventurer || grow is null || XamlRoot is not { } root) return;
            var dialog = new CenteredActionDialog
            {
                XamlRoot = root, RequestedTheme = DisplayTheme, Background = FooterPaper, BorderBrush = Edge,
                Title = Text(age.Retiring ? "永眠させますか？" : "年代を変更しますか？", 22, AccentText, role: FontRole.Heading),
                Content = Text(age.Retiring
                    ? $"「{adventurer.Name}」は待機中の冒険者から除かれます。所持カードはカード置場へ移され、アルバムに記録されます（消滅予約を除く）。"
                    : $"「{adventurer.Name}」を {age.CurrentAge} から {age.NextAge} に変更します。能力値も調整されます。", 17, Ink, role: FontRole.Dialog),
                PrimaryButtonText = age.Retiring ? "永眠する" : "変更する",
                CloseButtonText = "キャンセル", DefaultButton = ContentDialogButton.Close
            };
            await ChangeAsync("Error.Grow", async () =>
            {
                if (await dialog.ShowAsync() == ContentDialogResult.Primary) await grow(adventurer);
            }, UpdateControls);
        };

        if (canSwitch)
        {
            AutomationProperties.SetAutomationId(partyActions, "PartyActions");
            var menu = new MenuFlyout();
            void AddAction(string label, string id, Func<Task> action)
            {
                var item = new MenuFlyoutItem { FontFamily = UiFonts.For(FontRole.MenuItem), Text = label };
                AutomationProperties.SetAutomationId(item, id);
                item.Click += async (_, _) => await action();
                menu.Items.Add(item);
            }
            if (hasParty)
                AddAction("現在のパーティを待機させる", "ParkParty", () =>
                    ChangeAsync("Error.Standby", () => switchParty(null), UpdateControls));
            foreach (var (waiting, partyIndex) in inn.WaitingParties!.Select((p, i) => (p, i)))
            {
                var name = waiting.Name ?? $"{waiting.Members[0]}一行";
                var label = $"{partyIndex + 1}. {name}に切替（{waiting.Members.Length}人・{waiting.Money:N0} SP）";
                AddAction(label, $"SwitchParty{partyIndex}", () =>
                    ChangeAsync("Error.SwitchParty", () => switchParty(partyIndex), UpdateControls));
                AutomationProperties.SetHelpText(menu.Items.Last(), string.Join("、", waiting.Members));
            }
            if (hasParty && inn.SupportsDissolveParty)
            {
                menu.Items.Add(new MenuFlyoutSeparator());
                AddAction("パーティを解散…", "DissolveParty", ConfirmDissolve);
            }
            partyActions.Flyout = menu;
        }
        else PadNavigation.Bind(partyActions, async () => await ConfirmDissolve());

        if (inn.Members.Length > 0)
        {
            party.Children.Add(row);
            PadNavigation.Bind(up, async () => await Move(slot, slot - 1));
            PadNavigation.Bind(down, async () => await Move(slot, slot + 1));
            PadNavigation.Bind(remove, async () => await Dismiss(slot));
        }
        party.Children.Add(_message);
        var partyPage = Page(party, compact: true);
        partyPage.QuietFrame();
        var book = new Grid();
        book.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        book.RowDefinitions.Add(new RowDefinition());
        book.Children.Add(partyPage);
        FrameworkElement waitingArea = hasEntries ? scroll : rosterPage;
        book.Children.Add(waitingArea);
        Grid.SetRow(waitingArea, 1);
        book.SizeChanged += (_, args) => row.FitFormationHeight(args.NewSize.Height);
        var cover = Cover(book, width: PartyCoverWidth, height: double.PositiveInfinity);
        cover.Margin = new Thickness(4);
        Children.Add(cover);
        var dragOverlay = new Canvas { IsHitTestVisible = false };
        Children.Add(dragOverlay);
        var gestures = new PartyFormationGestures(this, dragOverlay, scroll, partyPage, hasEntries ? rosterPage : index, row,
            canEnlist ? Enlist : null, canEdit && inn.Members.Length > 1 ? Move : null, canDismiss ? Dismiss : null);
        _roster.MaxHeight = 225;
        bool stacked = false;
        void LimitTraits()
        {
            // ScrollViewer measures its content without a height limit; fill its viewport
            // even when both pages have little content, but still allow scrolling when needed.
            if (hasEntries && spread.MinHeight != scroll.ActualHeight)
                spread.MinHeight = scroll.ActualHeight;
            if (scroll.ActualHeight > 0)
                _roster.MaxHeight = Math.Max(225, Math.Floor(scroll.ActualHeight - (stacked ? 180 : 135)));
            if (_traits is null || _detail.Content is not FrameworkElement { ActualHeight: > 0 } profileCard ||
                scroll.ActualHeight <= 0) return;
            double fixedHeight = detailPage.VerticalInsets + profileCard.ActualHeight - _traits.ActualHeight;
            if (stacked) fixedHeight += rosterPage.ActualHeight;
            double minimum = stacked ? 3 * _minimumTraitHeight : _minimumTraitHeight;
            _traits.MaxHeight = Math.Max(minimum, Math.Floor(scroll.ActualHeight - fixedHeight));
        }
        void ArrangeDetails(double width)
        {
            stacked = hasEntries && !ResponsiveLayout.CanSplit(this, width,
                Math.Max(350, ResponsiveLayout.TextWidth(FontRole.Body, 16) * 20),
                Math.Max(320, ResponsiveLayout.TextWidth(FontRole.Body, 16) * 18));
            detailPage.SetGutter(stacked);
            spread.ColumnDefinitions[1].Width = stacked || !hasEntries ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            spread.RowDefinitions[0].Height = stacked ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
            spread.RowDefinitions[1].Height = stacked ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            Grid.SetColumn(detailPage, stacked ? 0 : 1);
            Grid.SetRow(detailPage, stacked ? 1 : 0);
            LimitTraits();
        }
        spread.SizeChanged += (_, e) => ArrangeDetails(e.NewSize.Width);
        scroll.SizeChanged += (_, _) => LimitTraits();
        partyPage.SizeChanged += (_, _) => LimitTraits();
        rosterPage.SizeChanged += (_, _) => LimitTraits();
        _detail.SizeChanged += (_, _) => LimitTraits();

        PadNavigation.Bind(_back, back);
        PadNavigation.Bind(_new, () => create(Selected?.Id, slot));

        string? status = !inn.SupportsRoster ? "冒険者を登録するには CardWirthRE の更新が必要です。" :
            inn.HasCheckpoint ? "中断中の冒険があります。帰宿後にパーティを編成できます。" :
            !inn.SupportsDismissAdventurer && inn.Members.Length > 0 ? "仲間を外すには CardWirthRE の更新が必要です。" : null;
        _message.Text = status ?? "";
        AutomationProperties.SetLiveSetting(_message, AutomationLiveSetting.Polite);
        _message.Visibility = _message.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (!hasEntries)
        {
            var empty = Text("待機中の冒険者はいません。", BodySize, Muted, role: FontRole.Status);
            index.Children.Add(inn.SupportsRoster ? Header(empty, _new) : empty);
        }
        else
        {
            index.Children.Add(Header(Heading("待機中", SectionTitleSize), new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { growButton, _new } }));
            AutomationProperties.SetName(_roster, "待機中の冒険者");
            var result = new Grid();
            result.Children.Add(_roster);
            var noMatches = Text("一致する冒険者がいません。", BodySize, Muted, role: FontRole.Status);
            AutomationProperties.SetLiveSetting(noMatches, AutomationLiveSetting.Polite);
            result.Children.Add(noMatches);
            index.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            index.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            index.Children.Add(result);
            Grid.SetRow(result, 2);

            var search = new CenteredEntry { PlaceholderText = "冒険者名で検索", MinWidth = 0 };
            StyleEntry(search, BodySize, FieldHeight);
            FormSizing.Entry(search,"長い冒険者名で検索する");
            AutomationProperties.SetName(search, "冒険者名で検索");
            var levelOptions = inn.Adventurers.Select(adventurer => adventurer.Level).Distinct().Order().ToArray();
            var levelFilter = Menu("レベルで絞り込み", ["すべてのレベル", .. levelOptions.Select(level => $"レベル {level}")]);
            var sort = Menu("宿帳の並べ替え", ["登録順", "名前順", "レベルが低い順", "レベルが高い順"]);
            var filters = new Grid { ColumnSpacing = 7, VerticalAlignment = VerticalAlignment.Center };
            double levelWidth=FormSizing.Selector(levelFilter), sortWidth=FormSizing.Selector(sort);
            filters.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth=levelWidth });
            filters.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth=sortWidth });
            filters.Children.Add(levelFilter);
            filters.Children.Add(sort);
            Grid.SetColumn(sort, 1);
            var searchHost=new Grid { Children={search},ColumnDefinitions={new ColumnDefinition { MaxWidth=search.MaxWidth }} };
            var toolbar = new Grid { ColumnSpacing = 7, Children = { searchHost, filters } };
            toolbar.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth=search.MaxWidth });
            toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1,GridUnitType.Star), MaxWidth=levelWidth+sortWidth+7 });
            toolbar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            toolbar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            void ArrangeToolbar(double width)
            {
                var probe = new TextBlock { Text = search.PlaceholderText, FontFamily = search.FontFamily, FontSize = search.FontSize };
                probe.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
                bool stacked = width < probe.DesiredSize.Width+30+levelWidth+sortWidth+14;
                toolbar.RowSpacing = stacked ? 7 : 0;
                Grid.SetColumnSpan(searchHost, stacked ? 2 : 1);
                Grid.SetColumnSpan(filters, stacked ? 2 : 1);
                Grid.SetColumn(filters, stacked ? 0 : 1);
                Grid.SetRow(filters, stacked ? 1 : 0);
            }
            ArrangeToolbar(0);
            toolbar.SizeChanged += (_, e) => ArrangeToolbar(e.NewSize.Width);
            index.Children.Add(toolbar);
            Grid.SetRow(toolbar, 1);

            var entries = inn.Adventurers.ToDictionary(adventurer => adventurer.Id, adventurer =>
            {
                var thumbnail = RegistrationScreen.PortraitPicture(adventurer.Portrait);
                thumbnail.Width = 40;
                thumbnail.Height = 46;
                var name = Text(adventurer.Name, SectionTitleSize, display: true, role: FontRole.RosterName);
                name.TextWrapping = TextWrapping.NoWrap;
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                var row = Columns(thumbnail, name);
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var level = Text($"Lv. {adventurer.Level}", NoteSize, Muted, role: FontRole.ListDetail);
                level.TextWrapping = TextWrapping.NoWrap;
                level.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(level);
                Grid.SetColumn(level, 2);
                var enlistButton = Button("編入", ButtonRole.Standard, accessibleName: $"{adventurer.Name}を編入");
                enlistButton.VerticalAlignment = VerticalAlignment.Center;
                AutomationProperties.SetAutomationId(enlistButton, $"roster-enlist-{adventurer.Id}");
                PadNavigation.Bind(enlistButton, async () => await Enlist(adventurer));
                enlistButtons.Add(enlistButton);
                row.Children.Add(enlistButton);
                Grid.SetColumn(enlistButton, 3);
                var item = new ListViewItem
                {
                    Tag = adventurer,
                    Content = row,
                    MinHeight = 54,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                };
                AutomationProperties.SetName(item, adventurer.Name);
                AutomationProperties.SetAutomationId(item, $"roster-adventurer-{adventurer.Id}");
                DetailInspector.Bind(item, () => !_busy && DetailInspector.ShowPeople(item,
                    inn.Adventurers.Select(a =>
                    {
                        var person = a.Inspector ?? InspectorData.ReadPerson(null, a.Name, a.Portrait);
                        return inspectAdventurer is null ? person : person with { LoadCards = () => inspectAdventurer(a.Id) };
                    }).ToArray(),
                    Array.FindIndex(inn.Adventurers, a => a.Id == adventurer.Id)));
                gestures.AttachWaiting(item, adventurer);
                return item;
            });

            void RefreshRoster(long? preferred)
            {
                string query = search.Text.Trim();
                IEnumerable<AdventurerView> matches = inn.Adventurers;
                if (query.Length > 0)
                    matches = matches.Where(adventurer => adventurer.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase));
                if (levelFilter.SelectedIndex > 0)
                {
                    int wanted = levelOptions[levelFilter.SelectedIndex - 1];
                    matches = matches.Where(adventurer => adventurer.Level == wanted);
                }
                matches = sort.SelectedIndex switch
                {
                    1 => matches.OrderBy(adventurer => adventurer.Name, StringComparer.CurrentCulture),
                    2 => matches.OrderBy(adventurer => adventurer.Level),
                    3 => matches.OrderByDescending(adventurer => adventurer.Level),
                    _ => matches
                };
                _roster.Items.Clear();
                foreach (var adventurer in matches)
                    _roster.Items.Add(entries[adventurer.Id]);
                noMatches.Visibility = _roster.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                var selection = preferred is long id && entries.TryGetValue(id, out var item) && _roster.Items.Contains(item)
                    ? item : _roster.Items.FirstOrDefault();
                _roster.SelectedItem = selection;
                if (selection is not null) _roster.ScrollIntoView(selection);
            }

            _roster.SelectionChanged += (_, _) =>
            {
                UpdateControls();
                ShowDetail();
                if (_traits is { } traits)
                    traits.Loaded += (_, _) => LimitTraits();
            };
            search.TextChanged += (_, _) => RefreshRoster(Selected?.Id);
            levelFilter.SelectionChanged += (_, _) => RefreshRoster(Selected?.Id);
            sort.SelectionChanged += (_, _) => RefreshRoster(Selected?.Id);
            RefreshRoster(selectedId);
            if (selectedId is not null)
                _roster.Loaded += (_, _) => _roster.Focus(FocusState.Programmatic);
        }
        UpdateControls();

        var escape = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, args) =>
        {
            args.Handled = true;
            if (!_busy) back();
        };
        KeyboardAcceleratorPlacementMode = Microsoft.UI.Xaml.Input.KeyboardAcceleratorPlacementMode.Hidden;
        KeyboardAccelerators.Add(escape);
    }

    private AdventurerView? Selected => (_roster.SelectedItem as ListViewItem)?.Tag as AdventurerView;

    private static Button MemberAction(Symbol symbol, string name)
    {
        var button = SquareIconButton(name, ButtonRole.Standard);
        button.Height = IconSize;
        button.Content = ActionGlyph(symbol);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        if (!UseContrastTheme) button.Background = FooterPaper;
        button.FocusVisualMargin = new Thickness(-2);
        return button;
    }

    private static ComboBox Menu(string name, string[] options)
    {
        var menu = new ComboBox { ItemsSource = options, SelectedIndex = 0, MinWidth = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch };
        StylePaperComboBox(menu, standardSize: true);
        AutomationProperties.SetName(menu, name);
        return menu;
    }

    private void ShowDetail()
    {
        _traits = null;
        if (Selected is not { } adventurer)
        {
            _detail.Content = null;
            return;
        }

        var name = Text(adventurer.Name, SectionTitleSize, display: true, role: FontRole.ProfileName);
        var portrait = RegistrationScreen.PortraitPicture(adventurer.Portrait);
        portrait.Width = 64;
        portrait.Height = 70;
        if (adventurer.Profile is not { } profile)
        {
            var level = Text($"レベル {adventurer.Level}", NoteSize, Muted, role: FontRole.ProfileDetail);
            _detail.Content = ProfileCard(name, portrait, string.IsNullOrEmpty(adventurer.Description) ? level :
                Stack(6, level, new ScrollViewer { MaxHeight = 160, Content =
                    Text(adventurer.Description, BodySize, role: FontRole.ProfileDetail) }), compact: true);
            return;
        }
        var traits = Text(profile.Traits.Length == 0 ? "なし" : string.Join("、", profile.Traits), BodySize,
            role: FontRole.ProfileDetail);
        _minimumTraitHeight = Math.Ceiling(traits.FontSize * 1.6);
        traits.LineHeight = _minimumTraitHeight;
        traits.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        _traits = new ScrollViewer
        {
            Content = traits, MaxHeight = _minimumTraitHeight,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        ScrollViewer.SetIsVerticalScrollChainingEnabled(_traits, false);
        AutomationProperties.SetName(_traits, "特性の本文");
        AutomationProperties.SetAutomationId(_traits, "FormationTraits");
        // Shape the complete Japanese summary as one text run, without a separate aptitude style.
        var summary = new TextBlock
        {
            Text = $"レベル {adventurer.Level}　{profile.Sex}　{profile.Age}　{profile.Aptitude}{(profile.Race is { } race ? $"　{race}" : "")}",
            Language = "ja-JP",
            FontFamily = UiFonts.For(FontRole.ProfileDetail),
            FontSize = UiFonts.Size(FontRole.ProfileDetail, NoteSize),
            FontWeight = Microsoft.UI.Text.FontWeights.Normal,
            Foreground = Muted,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center
        };
        var framedPortrait = PortraitFrame(portrait);
        framedPortrait.Padding = new Thickness(3);
        _detail.Content = ProfileCard(name, framedPortrait, Stack(2, summary, Stack(0, FieldLabel("特性"), _traits)),
            compact: true);
    }

    private async Task ChangeAsync(string errorKey, Func<Task> change, Action updateControls, bool rosterChanges = true)
    {
        if (_busy) return;

        _busy = true;
        if (rosterChanges) _roster.IsEnabled = false;
        updateControls();
        try
        {
            await change();
        }
        catch (Exception error)
        {
            NotificationHost.Report(this, L.Format(errorKey, ErrorMessages.Describe(error)), InfoBarSeverity.Error, error: error);
        }
        finally
        {
            _busy = false;
            if (rosterChanges) _roster.IsEnabled = true;
            updateControls();
        }
    }

    private static string DissolveDescription(InnView inn)
    {
        string description = "全員が待機中の冒険者に戻ります。パーティの所持金は宿の金庫に戻ります。";
        if (inn.WaitingParties is not null) description += "荷物袋のカードは宿のカード置場に移ります。";
        long overflow = inn.MaxMoney is { } limit ? (long)inn.SharedMoney + inn.PartyMoney - limit : 0;
        return overflow > 0
            ? $"{description}\n\n金庫の上限を超える {overflow:N0} SP は失われます。"
            : description;
    }

    private static Grid Columns(FrameworkElement first, FrameworkElement body)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(first);
        grid.Children.Add(body);
        Grid.SetColumn(body, 1);
        return grid;
    }

    private static Grid Header(FrameworkElement label, FrameworkElement actions)
    {
        var header = Columns(label, actions);
        header.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
        header.ColumnDefinitions[1].Width = GridLength.Auto;
        return header;
    }
}

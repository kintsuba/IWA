using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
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
    private readonly Button _detailBack = CompactIconButton(Symbol.Back, "待機中に戻る");
    private readonly Button _detailEnlist = Button("編入", ButtonRole.Primary);
    private ScrollViewer? _waitingScroll;
    private readonly ScrollViewer _detailScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollMode = ScrollMode.Disabled, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private Action? _openProfile, _closeProfile;
    private bool _compact, _reading, _refreshing;
    private double? _returnOffset;
    private CenteredEntry? _search;
    private ComboBox? _levelFilter, _sort;
    private int[] _levelOptions = [];
    internal sealed record RosterState(string Query, int? Level, int Sort, long? SelectedId, int Index, double Offset, bool Reading, double DetailOffset, long? InspectorId = null, int? InspectorSlot = null);
    internal RosterState CaptureState() => new(_search?.Text ?? "", _levelFilter?.SelectedIndex > 0 ? _levelOptions[_levelFilter.SelectedIndex - 1] : null,
        _sort?.SelectedIndex ?? 0, Selected?.Id, Math.Max(0, _roster.SelectedIndex), _roster.FindDescendant<ScrollViewer>()?.VerticalOffset ?? 0, _compact && _reading, _detailScroll.VerticalOffset, _restoreInspector?.Id, _restoreInspector?.Slot);
    private bool _busy;
    private readonly Func<AdventurerView, Task>? _editDescription;
    private readonly Func<AdventurerView, Task>? _adjustLevel;
    private readonly Func<AdventurerView, Task>? _editCoupons;
    private readonly Func<long, Task<InspectorPerson?>>? _loadDisplayPerson;
    private Button? _growButton;
    private (long? Id, int Slot)? _restoreInspector;

    public PartyFormationScreen(InnView inn, long? selectedId, int selectedSlot,
        Action back, Action<long?, int> create, Func<AdventurerView, Task> enlist,
        Func<int, int, Task<bool>> move, Func<int, Task> dismiss, Func<Task> dissolve, Func<int?, Task> switchParty,
        Func<Task<(InnView Inn, InventoryView Inventory)>>? loadInventory = null,
        Func<long, Task<InspectorCard[]>>? inspectAdventurer = null,
        Func<AdventurerView, Task>? grow = null, RosterState? restore = null,
        Func<long?, int, string, Task>? saveDescription = null, Func<InnView>? currentInn = null,
        Func<bool, Task>? setLevelupSuspended = null, CouponEditorAccess? couponEditor = null,
        Func<string, long?, int, int, Task>? saveLevel = null)
    {
        StyleList(_roster, emphasizedSelection:true);
        _roster.IsTabStop = true;
        _roster.IsItemClickEnabled = true;
        AutomationProperties.SetAutomationId(_detailBack, "FormationDetailBack");
        AutomationProperties.SetAutomationId(_detailEnlist, "FormationDetailEnlist");
        AutomationProperties.SetAutomationId(_detailScroll, "FormationProfileScroll");
        AutomationProperties.SetName(_detailScroll, "冒険者のプロフィール");
        _detailScroll.IsTabStop=true;
        _detailScroll.Content = _detail;
        PadNavigation.Register(_roster, () => { if (SelectedEnlistButton() is { } enlistAction) PadNavigation.Focus(enlistAction); }, "formation-roster");

        bool hasEntries = inn.SupportsRoster && inn.Adventurers.Length > 0;
        _new = Button("新規登録", ButtonRole.Primary);
        var index = new Grid { RowSpacing = 6 };
        index.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var scroll = _waitingScroll = new ScrollViewer
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        AutomationProperties.SetAutomationId(scroll, "FormationPage");

        var spread = new Grid();
        spread.ColumnDefinitions.Add(new ColumnDefinition());
        spread.ColumnDefinitions.Add(new ColumnDefinition());
        var rosterPage = Page(hasEntries ? index : scroll, compact: true);
        var detailLayout = new Grid { RowSpacing = 6 };
        var detailHeader = NavigationHeader(_detailBack, Heading("冒険者の詳細", SectionTitleSize));
        detailLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        detailLayout.RowDefinitions.Add(new RowDefinition());
        detailLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        detailLayout.Children.Add(detailHeader);
        detailLayout.Children.Add(_detailScroll); Grid.SetRow(_detailScroll, 1);
        var detailActions = new StackPanel { Orientation=Orientation.Horizontal, Spacing=8, HorizontalAlignment=HorizontalAlignment.Right, Children={_detailEnlist} };
        detailLayout.Children.Add(detailActions); Grid.SetRow(detailActions,2);
        detailHeader.Visibility=detailActions.Visibility=Visibility.Collapsed;
        var detailPage = Page(detailLayout, right: true);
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
        AutomationProperties.SetAutomationId(up, "FormationMemberPrevious");
        AutomationProperties.SetAutomationId(down, "FormationMemberNext");
        var remove = MemberAction(Symbol.Cancel, "外す");
        AutomationProperties.SetAutomationId(remove, "FormationMemberRemove");
        if (!UseContrastTheme) remove.Resources["ButtonForegroundPointerOver"] = Brush(0xE13B38);
        var enlistButtons = new List<Button>();
        var growButton = _growButton = Button("年代変更", ButtonRole.Subtle);
        growButton.Visibility = Visibility.Collapsed;
        AutomationProperties.SetAutomationId(growButton, "GrowAdventurer");
        var partyHeader = NavigationHeader(_back, heading, spacing: 10);
        bool hasParty = inn.Members.Length > 0;
        bool canSwitch = inn.WaitingParties is { } && (hasParty || inn.WaitingParties.Length > 0);
        var partyActions = Button(hasParty && inn.WaitingParties?.Length == 0 ? "別のパーティを編成" : "パーティ切替", ButtonRole.Standard);
        AutomationProperties.SetAutomationId(partyActions, "PartyActions");
        var settingsButton = Button("パーティ設定", ButtonRole.Standard);
        AutomationProperties.SetAutomationId(settingsButton, "PartySettings");
        var dissolveButton = Button("解散", ButtonRole.Danger, accessibleName: "パーティを解散");
        OutlineDanger(dissolveButton);
        AutomationProperties.SetAutomationId(dissolveButton, "DissolveParty");
        var headerActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        if (!inn.HasCheckpoint && hasParty && inn.SupportsLevelupSuspend && setLevelupSuspended is not null)
        {
            headerActions.Children.Add(settingsButton);
        }
        if (!inn.HasCheckpoint && canSwitch) headerActions.Children.Add(partyActions);
        if (!inn.HasCheckpoint && hasParty && inn.SupportsDissolveParty) headerActions.Children.Add(dissolveButton);
        var fullHeader = Header(partyHeader, headerActions);
        fullHeader.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        fullHeader.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        fullHeader.SizeChanged += (_, e) =>
        {
            bool stacked = headerActions.Children.Count == 0 || e.NewSize.Width < partyHeader.DesiredSize.Width + headerActions.DesiredSize.Width + 12 ||
                e.NewSize.Width < 560;
            Grid.SetColumnSpan(partyHeader, stacked ? 2 : 1);
            Grid.SetColumn(headerActions, stacked ? 0 : 1);
            Grid.SetColumnSpan(headerActions, stacked ? 2 : 1);
            Grid.SetRow(headerActions, stacked ? 1 : 0);
        };
        party.Children.Add(fullHeader);
        bool canEdit = !inn.HasCheckpoint;
        bool canDescribe = canEdit && inn.SupportsSetDescription && saveDescription is not null;
        bool canEnlist = canEdit && inn.SupportsRoster && inn.Members.Length < 6;
        bool canDismiss = canEdit && inn.SupportsDismissAdventurer;
        int slot = Math.Clamp(selectedSlot, -1, inn.Members.Length - 1);
        if (canDescribe)
            _editDescription = adventurer => EditDescription(adventurer.Name, adventurer.Id, slot,
                adventurer.Inspector is { DescriptionKnown: true } known ? known.Description : adventurer.Description ?? "");

        Task EditDescription(string name, long? id, int memberSlot, string initial, bool inspector = false) =>
            ChangeAsync("Error.Description", async () =>
            {
                if (XamlRoot is not { } root || saveDescription is null) return;
                string? value = await AdventurerEditDialog.ShowDescriptionAsync(root, name, initial);
                if (value is null) return;
                if (value != initial.ReplaceLineEndings("\n"))
                {
                    if (inspector) _restoreInspector = (id, memberSlot);
                    try { await saveDescription(id, id is null ? memberSlot : slot, value); }
                    finally { _restoreInspector = null; }
                }
            }, UpdateControls);

        async Task AdjustLevel(string revision, long? id, int memberSlot, InspectorPerson person, bool inspector = true)
        {
            if (_busy || saveLevel is null || XamlRoot is not { } root) return;
            _busy = true;
            UpdateControls();
            try
            {
                if (await AdventurerEditDialog.ShowLevelAsync(root, person, id.HasValue) is not int level) return;
                if (inspector) _restoreInspector = (id, memberSlot);
                await saveLevel(revision, id, memberSlot, level);
            }
            finally { _restoreInspector = null; _busy = false; UpdateControls(); }
        }

        if (canEdit && saveLevel is not null)
            _adjustLevel = async a =>
            {
                if (a.Inspector is not { } person) return;
                try { await AdjustLevel(inn.Revision, a.Id, slot, person, inspector: false); }
                catch (Exception error)
                {
                    NotificationHost.Report(this, "レベルを調節できませんでした。 " + ErrorMessages.Describe(error),
                        InfoBarSeverity.Error, error: error);
                }
            };

        bool canEditCoupons = canEdit && couponEditor is not null && couponEditor.Available(inn);
        async Task EditCoupons(string revision, string name, long? id, int memberSlot, bool inspector = true)
        {
            if (_busy || !NumericDisplay.UtilityEnabled || couponEditor is null || XamlRoot is not { } root) return;
            _busy = true;
            UpdateControls();
            if (inspector) _restoreInspector = (id, memberSlot);
            try
            {
                var latest = currentInn?.Invoke() ?? inn;
                if (latest.Revision != revision) throw new InnConflictException("編集対象の冒険者が更新されています。");
                if (couponEditor.Available(latest))
                    await couponEditor.EditAsync(root, name, revision, id, memberSlot);
            }
            catch (Exception error)
            {
                NotificationHost.Report(this, "称号を変更できませんでした。 " + ErrorMessages.Describe(error),
                    InfoBarSeverity.Error, error: error);
            }
            finally { _restoreInspector = null; _busy = false; UpdateControls(); }
        }

        if (canEditCoupons) _editCoupons = adventurer => EditCoupons(inn.Revision, adventurer.Name, adventurer.Id, slot, inspector: false);
        if (loadInventory is not null)
        {
            // Standard-mode records omit optional numbers and hidden titles.
            // Share a read-only snapshot among the selected profile and inspector
            // tabs for the same display/mode version, without replacing roster state.
            Task<InnView>? pending = null;
            long loadedDisplay = -1, loadedMode = -1;
            string? loadedRevision = null;
            async Task<InnView> ReadInn() => (await loadInventory()).Inn;
            _loadDisplayPerson = async id =>
            {
                if (!NumericDisplay.ShowNumbers) return null;
                long display = NumericDisplay.DisplayVersion, mode = NumericDisplay.ModeVersion;
                string revision = currentInn?.Invoke().Revision ?? inn.Revision;
                if (pending is null || pending.IsFaulted || pending.IsCanceled || loadedDisplay != display || loadedMode != mode || loadedRevision != revision)
                {
                    loadedDisplay = display;
                    loadedMode = mode;
                    loadedRevision = revision;
                    pending = ReadInn();
                }
                var latest = await pending;
                return IsLoaded && NumericDisplay.ShowNumbers && display == NumericDisplay.DisplayVersion &&
                    mode == NumericDisplay.ModeVersion && latest.Revision == revision &&
                    (currentInn?.Invoke().Revision ?? inn.Revision) == revision
                    ? latest.Adventurers.FirstOrDefault(a => a.Id == id)?.Inspector : null;
            };
        }
        bool InspectMember(FrameworkElement anchor, int selected) =>
            !_busy && InspectorData.ShowInn(anchor, inn, selected, loadInventory,
                editDescription: canDescribe ? (i, p) => EditDescription(p.Name, null, i, p.Description, inspector: true) : null,
                adjustLevel: canEdit && saveLevel is not null ? (revision, i, p) => AdjustLevel(revision, null, i, p) : null,
                editCoupons: canEditCoupons ? (revision, i, p) => EditCoupons(revision, p.Name, null, i) : null);
        var row = new PartyRow(inn, memberSlot =>
        {
            slot = memberSlot;
            UpdateControls();
        }, (up, down, remove), InspectMember);
        row.SelectSlot(slot);
        bool reopenInspector = restore?.InspectorSlot is not null || restore?.InspectorId is not null;
        if (restore?.InspectorSlot is int reopen && restore.InspectorId is null)
            Loaded += (_, _) => DispatcherQueue.TryEnqueue(() =>
            {
                if (row.MemberButtons.FirstOrDefault(b => row.SlotOf(b) == reopen) is { } anchor)
                {
                    anchor.Focus(FocusState.Programmatic);
                    InspectMember(anchor, reopen);
                }
            });
        void UpdateActionEmphasis()
        {
            EmphasizeAction(_new,!hasEntries);
            bool singleProfile = _compact && _reading && Selected is not null;
            foreach (var action in enlistButtons)
                EmphasizeAction(action,!singleProfile && Selected?.Id == (long?)action.Tag);
            EmphasizeAction(_detailEnlist,singleProfile);
        }
        void UpdateControls()
        {
            up.IsEnabled = !_busy && canEdit && slot > 0;
            down.IsEnabled = !_busy && canEdit && slot >= 0 && slot < inn.Members.Length - 1;
            remove.IsEnabled = !_busy && canDismiss && slot >= 0;
            remove.Visibility = slot >= 0 && (inn.Members.Length > 1 || !inn.SupportsDissolveParty) ? Visibility.Visible : Visibility.Collapsed;
            settingsButton.IsEnabled = !_busy && canEdit && hasParty;
            dissolveButton.IsEnabled = !_busy && canEdit && hasParty && inn.SupportsDissolveParty;
            partyActions.IsEnabled = !_busy && canEdit && (canSwitch || inn.SupportsDissolveParty && hasParty);
            _back.IsEnabled = !_busy;
            _new.IsEnabled = !_busy && canEdit && inn.SupportsRoster;
            var age = Selected?.Age;
            growButton.Visibility = grow is not null && age is not null ? Visibility.Visible : Visibility.Collapsed;
            growButton.Content = age?.Retiring == true ? "永眠…" : "年代変更…";
            growButton.IsEnabled = !_busy && canEdit && age is not null && grow is not null;
            foreach (var enlistButton in enlistButtons)
                enlistButton.IsEnabled = !_busy && canEnlist;
            _detailEnlist.IsEnabled = !_busy && canEnlist && Selected is not null;
            AutomationProperties.SetName(_detailEnlist, Selected is { } candidate ? $"{candidate.Name}を編入" : "編入");
            UpdateActionEmphasis();
        }
        if (setLevelupSuspended is not null)
        {
            PadNavigation.Bind(settingsButton, async () =>
            {
                if (_busy || XamlRoot is not { } root) return;
                bool initial = (currentInn?.Invoke() ?? inn).LevelupSuspended;
                var stopped = new PointerCheckBox { FontFamily = UiFonts.For(FontRole.Body), FontSize = UiFonts.Size(FontRole.Body, BodySize), Content = "レベルアップを停止する", IsChecked = initial, VerticalContentAlignment = VerticalAlignment.Center };
                AutomationProperties.SetAutomationId(stopped, "PartyLevelupSuspended");
                var dialog = new CenteredActionDialog
                {
                    XamlRoot = root, Title = "パーティ設定", Content = Stack(10, stopped,
                        Text("経験点・レベル原点・EPは通常どおり増えます。帰宿時に成長しても、実際のレベルは維持します。", BodySize)),
                    PrimaryButtonText = "保存", CloseButtonText = "キャンセル", DefaultButton = ContentDialogButton.Close
                };
                await ChangeAsync("Error.InnReload", async () =>
                {
                    if (await dialog.ShowAsync() == ContentDialogResult.Primary && (stopped.IsChecked == true) != initial)
                        await setLevelupSuspended(stopped.IsChecked == true);
                }, UpdateControls);
            });
        }
        Task Enlist(AdventurerView adventurer) =>
            ChangeAsync("Error.Enlist", () => enlist(adventurer), UpdateControls);
        PadNavigation.Bind(_detailEnlist, async () => { if(Selected is { } candidate && canEnlist) await Enlist(candidate); });
        async Task Move(int from, int to)
        {
            if (_busy) return;
            var focused = up.FocusState == FocusState.Keyboard ? up :
                down.FocusState == FocusState.Keyboard ? down : null;
            await ChangeAsync("Error.Reorder", async () =>
            {
                if (!await move(from, to)) return;
                inn = currentInn?.Invoke() ?? inn;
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
        Task Dismiss(int memberSlot)
        {
            if (_busy || !canDismiss || memberSlot < 0 || memberSlot >= inn.Members.Length) return Task.CompletedTask;
            return inn.Members.Length == 1
                ? ConfirmDissolve(memberSlot)
                : ChangeAsync("Error.Dismiss", () => dismiss(memberSlot), UpdateControls);
        }

        async Task ConfirmDissolve(int? lastSlot = null)
        {
            if (_busy || !canEdit || inn.Members.Length == 0 || XamlRoot is not { } root) return;
            string title = lastSlot is int i ? $"{inn.Members[i]}を外してパーティを解散しますか？" : "パーティを解散しますか？";
            var dialog = new CenteredActionDialog
            {
                XamlRoot = root, Title = Text(title, 22, AccentText, role: FontRole.Heading),
                Content = Text(DissolveDescription(inn), 17, Ink, role: FontRole.Dialog),
                PrimaryButtonText = "解散する", CloseButtonText = "キャンセル", DefaultButton = ContentDialogButton.Close
            };
            AutomationProperties.SetName(dialog, title);
            await ChangeAsync("Error.Disband", async () =>
            {
                if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
                if (inn.SupportsDissolveParty) await dissolve();
                else if (lastSlot is int member) await dismiss(member);
            }, UpdateControls);
        }

        PadNavigation.Bind(growButton, async () =>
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
        });

        PadNavigation.Bind(dissolveButton, async () => await ConfirmDissolve());
        PadNavigation.Bind(partyActions, async () =>
        {
            if (_busy || XamlRoot is not { } root) return;
            int? chosen = null;
            bool confirmed = false;
            var options = Stack(9);
            var dialog = new CenteredActionDialog
            {
                XamlRoot = root, Title = Text("パーティ切替", 22, AccentText, role: FontRole.Heading),
                CloseButtonText = "閉じる", DefaultButton = ContentDialogButton.Close
            };
            void Choose(int? index) { chosen = index; confirmed = true; dialog.Hide(); }
            if (hasParty)
            {
                options.Children.Add(Text("現在のパーティはメンバー・隊列・名前・所持金・荷物袋を保ったまま宿に残ります。あとでパーティ切替から呼び出せます。", BodySize));
                var createParty = Button("新しいパーティを編成", ButtonRole.Primary);
                AutomationProperties.SetAutomationId(createParty, "ParkParty");
                PadNavigation.Bind(createParty, () => Choose(null));
                options.Children.Add(createParty);
            }
            if (inn.WaitingParties is { Length: > 0 } parties)
            {
                options.Children.Add(Heading("宿にいるパーティ", SectionTitleSize));
                foreach (var (waiting, partyIndex) in parties.Select((p, i) => (p, i)))
                {
                    var name = string.IsNullOrWhiteSpace(waiting.Name) ? $"{waiting.Members.FirstOrDefault() ?? "冒険者"}一行" : waiting.Name;
                    var label = Stack(3, Text($"{partyIndex + 1}. {name}　{waiting.Members.Length}人　{waiting.Money:N0} SP", BodySize),
                        Text(string.Join("、", waiting.Members.Select(n => n ?? "名無し")), NoteSize, Muted));
                    var choose = Button("切替", ButtonRole.Standard, accessibleName: $"{name}に切替");
                    AutomationProperties.SetAutomationId(choose, $"SwitchParty{partyIndex}");
                    PadNavigation.Bind(choose, () => Choose(partyIndex));
                    options.Children.Add(Header(label, choose));
                }
            }
            dialog.Content = new ScrollViewer { Content = options, MaxHeight = Math.Max(150, root.Size.Height * .55),
                HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            dialog.PadShortcut = action =>
            {
                if (action == PadAction.Back) return false;
                if (FocusManager.GetFocusedElement(root) is DependencyObject focus && PadNavigation.Within(focus, options)
                    || action is PadAction.Up or PadAction.Down)
                {
                    var candidates = PadNavigation.Candidates(dialog);
                    PadNavigation.Route(action, root, dialog, candidates);
                    return true;
                }
                return false;
            };
            await ChangeAsync("Error.SwitchParty", async () =>
            {
                await dialog.ShowAsync();
                if (confirmed) await switchParty(chosen);
            }, UpdateControls);
        });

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
        var cover = Cover(book, width: 2040, height: double.PositiveInfinity);
        cover.Margin = new Thickness(4);
        Children.Add(cover);
        var dragOverlay = new Canvas { IsHitTestVisible = false };
        Children.Add(dragOverlay);
        var gestures = new PartyFormationGestures(this, dragOverlay, scroll, partyPage, hasEntries ? rosterPage : index, row,
            canEnlist ? Enlist : null, canEdit && inn.Members.Length > 1 ? Move : null, canDismiss ? Dismiss : null,
            item => { if (!_busy && _compact) { _roster.SelectedItem = item; _openProfile?.Invoke(); } });
        // Constrain the lower region so the native ListView scrolls independently
        // of the profile. Only a very short viewport needs the outer scroll.
        FrameworkElement? rosterHeader = null, toolbarBox = null;
        double RosterMinimum() => Math.Max(145, rosterPage.VerticalInsets +
            (rosterHeader?.ActualHeight ?? 36) + (toolbarBox?.ActualHeight ?? 44) +
            Math.Max(68, UiFonts.Size(FontRole.RosterName, 24) * 2.4) + 14);
        void SizeLowerArea()
        {
            if (!hasEntries || scroll.ActualHeight <= 0) return;
            spread.Height = Math.Max(scroll.ActualHeight, _compact && _reading ? 220 : RosterMinimum());
        }
        void FitParty()
        {
            if (book.ActualHeight <= 0) return;
            double reserve = hasEntries ? RosterMinimum() : 120;
            row.FitFormationHeight(book.ActualHeight, reserve + fullHeader.ActualHeight + 52);
        }
        double RosterPaneMinimumWidth() => Math.Max(360, ResponsiveLayout.TextWidth(FontRole.Body, 16) * 22);
        double DetailPaneMinimumWidth() => Math.Max(350, ResponsiveLayout.TextWidth(FontRole.Body, 16) * 20);
        void ApplyPanes()
        {
            bool singleProfile = _compact && _reading && Selected is not null;
            rosterPage.Visibility = singleProfile ? Visibility.Collapsed : Visibility.Visible;
            detailPage.Visibility = !_compact || singleProfile ? Visibility.Visible : Visibility.Collapsed;
            detailHeader.Visibility=detailActions.Visibility=singleProfile ? Visibility.Visible : Visibility.Collapsed;
            partyPage.Visibility = singleProfile ? Visibility.Collapsed : Visibility.Visible;
            UpdateActionEmphasis();
            if (!hasEntries) return;
            double availableWidth = ResponsiveLayout.Width(this, spread.ActualWidth);
            double minimumLeft = RosterPaneMinimumWidth();
            // The split decision and actual allocation must promise the same
            // minimum widths. Preserve the 47% preference when both panes fit.
            double maximumLeft = Math.Max(minimumLeft,
                Math.Min(Math.Max(minimumLeft, 1000), availableWidth - DetailPaneMinimumWidth()));
            spread.ColumnDefinitions[0].Width = _compact ? new GridLength(1, GridUnitType.Star)
                : new GridLength(Math.Clamp(availableWidth * .47, minimumLeft, maximumLeft));
            spread.ColumnDefinitions[1].Width = _compact ? new GridLength(0) : new GridLength(1,GridUnitType.Star);
            Grid.SetColumn(detailPage,_compact?0:1);
            detailPage.SetGutter(_compact);
            SizeLowerArea(); FitParty();
        }
        void ArrangeDetails(double width)
        {
            bool wasCompact=_compact;
            var previousFocus=XamlRoot is { } activeRoot?FocusManager.GetFocusedElement(activeRoot) as DependencyObject:null;
            bool single = hasEntries && !ResponsiveLayout.CanSplit(this, width,
                RosterPaneMinimumWidth(), DetailPaneMinimumWidth());
            if(single && !_compact && XamlRoot is { } root)
            {
                var focus=FocusManager.GetFocusedElement(root) as DependencyObject;
                _reading=Selected is not null && PadNavigation.Within(focus,detailPage);
            }
            _compact=single;
            ApplyPanes();
            if(wasCompact&&!single&&_reading&&
                (PadNavigation.Within(previousFocus,_detailBack)||PadNavigation.Within(previousFocus,_detailEnlist)))
                DispatcherQueue.TryEnqueue(()=>_detailScroll.Focus(FocusState.Programmatic));
        }
        void OpenProfile(bool focus = true)
        {
            if (!_compact || _busy || Selected is null || _reading) return;
            _returnOffset=_roster.FindDescendant<ScrollViewer>()?.VerticalOffset;
            _reading=true; ApplyPanes();
            if (focus) DispatcherQueue.TryEnqueue(() =>
            {
                if (!DetailInspector.IsOpen(this)) PadNavigation.Focus(_detailBack);
            });
        }
        void CloseProfile()
        {
            if (!_reading) return;
            _reading=false; ApplyPanes();
            DispatcherQueue.TryEnqueue(()=>
            {
                if (_roster.SelectedItem is ListViewItem item)
                {
                    _roster.ScrollIntoView(item); item.Focus(FocusState.Keyboard);
                    if(_returnOffset is double offset)_roster.FindDescendant<ScrollViewer>()?.ChangeView(null,offset,null,true);
                }
                else if(_search is not null)_search.Focus(FocusState.Programmatic);
            });
        }
        _openProfile=()=>OpenProfile();_closeProfile=CloseProfile;
        PadNavigation.Bind(_detailBack,CloseProfile);
        spread.SizeChanged += (_, e) => ArrangeDetails(e.NewSize.Width);
        scroll.SizeChanged += (_, _) => SizeLowerArea();
        book.SizeChanged += (_, _) => {ApplyPanes(); FitParty();};
        fullHeader.SizeChanged += (_,_)=>FitParty();

        PadNavigation.Bind(_back, back);
        PadNavigation.Bind(_new, () => create(Selected?.Id, slot));

        string? status = !inn.SupportsRoster ? "冒険者を登録するには CardWirthRE の更新が必要です。" :
            inn.HasCheckpoint ? "中断中の冒険があります。帰宿後にパーティを編成できます。" :
            !inn.SupportsDismissAdventurer && inn.Members.Length > 0 ? "仲間を外すには CardWirthRE の更新が必要です。" :
            inn.Members.Length == 6 ? "6人編成です。編入するには先に1人外してください。" : null;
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
            var waitingHeading=Heading("待機中",SectionTitleSize);
            rosterHeader=Header(waitingHeading,_new);
            index.Children.Add(rosterHeader);
            rosterHeader.SizeChanged+=(_,_)=>{FitParty();SizeLowerArea();};
            AutomationProperties.SetName(_roster, "待機中の冒険者");
            var result = new Grid();
            result.Children.Add(_roster);
            var noMatches = Text("一致する冒険者がいません。検索条件を見直してください。", BodySize, ActiveSelection, role: FontRole.Status);
            noMatches.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
            AutomationProperties.SetLiveSetting(noMatches, AutomationLiveSetting.Polite);
            result.Children.Add(noMatches);
            index.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            index.RowDefinitions.Add(new RowDefinition());
            index.Children.Add(result);
            Grid.SetRow(result, 2);

            var search = _search = new CenteredEntry { PlaceholderText = "冒険者名で検索", MinWidth = 0, Text=restore?.Query??"" };
            StyleEntry(search, BodySize, FieldHeight);
            FormSizing.Entry(search,"長い冒険者名で検索する");
            AutomationProperties.SetName(search, "冒険者名で検索");
            var levelOptions = _levelOptions = inn.Adventurers.Select(adventurer => adventurer.Level).Distinct().Order().ToArray();
            var levelFilter = _levelFilter = Menu("レベルで絞り込み", ["すべてのレベル", .. levelOptions.Select(level => $"レベル {level}")]);
            var sort = _sort = Menu("宿帳の並べ替え", ["登録順", "名前順", "レベルが低い順", "レベルが高い順"]);
            if(restore is not null){levelFilter.SelectedIndex=restore.Level is int level?Math.Max(0,Array.IndexOf(levelOptions,level)+1):0;sort.SelectedIndex=Math.Clamp(restore.Sort,0,3);}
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
                // Keep the full selector labels visible; cap the flexible search column first.
                toolbar.ColumnDefinitions[0].MaxWidth = stacked ? search.MaxWidth
                    : Math.Clamp(width - levelWidth - sortWidth - 14, 0, search.MaxWidth);
                Grid.SetColumnSpan(searchHost, stacked ? 2 : 1);
                Grid.SetColumnSpan(filters, stacked ? 2 : 1);
                Grid.SetColumn(filters, stacked ? 0 : 1);
                Grid.SetRow(filters, stacked ? 1 : 0);
            }
            ArrangeToolbar(0);
            toolbar.SizeChanged += (_, e) => ArrangeToolbar(e.NewSize.Width);
            toolbarBox=toolbar;
            toolbar.SizeChanged+=(_,_)=>{FitParty();SizeLowerArea();};
            index.Children.Add(toolbar);
            Grid.SetRow(toolbar, 1);

            var entries = inn.Adventurers.ToDictionary(adventurer => adventurer.Id, adventurer =>
            {
                var thumbnail = RegistrationScreen.PortraitPicture(adventurer.Portrait);
                thumbnail.Width = 52;
                thumbnail.Height = 60;
                var name = Text(adventurer.Name, SectionTitleSize, display: true, role: FontRole.RosterName);
                name.TextWrapping = TextWrapping.NoWrap;
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                var profile = adventurer.Profile;
                int ordinal=Array.FindIndex(inn.Adventurers,a=>a.Id==adventurer.Id)+1;
                bool duplicate=inn.Adventurers.Count(a=>a.Name==adventurer.Name)>1;
                string identity=profile is null?"":$"{profile.Age}・{profile.Aptitude}";
                if(duplicate)identity=string.Join("　",new[]{identity,$"登録順 {ordinal}"}.Where(v=>v.Length>0));
                var summary = Text(identity, NoteSize, Muted, role:FontRole.ListDetail);
                summary.TextWrapping=TextWrapping.NoWrap; summary.TextTrimming=TextTrimming.CharacterEllipsis;
                summary.Visibility=string.IsNullOrEmpty(summary.Text)?Visibility.Collapsed:Visibility.Visible;
                var row = Columns(thumbnail, Stack(2,name,summary));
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
                enlistButton.Tag=adventurer.Id;
                enlistButtons.Add(enlistButton);
                row.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
                var chevron=Icon(Symbol.Forward);chevron.Width=24;chevron.IsHitTestVisible=false;chevron.Visibility=Visibility.Collapsed;
                AutomationProperties.SetAccessibilityView(chevron,AccessibilityView.Raw);
                row.Children.Add(enlistButton);Grid.SetColumn(enlistButton,3);
                row.Children.Add(chevron);Grid.SetColumn(chevron,4);
                row.SizeChanged+=(_,args)=>{chevron.Visibility=_compact?Visibility.Visible:Visibility.Collapsed;
                    summary.Visibility=args.NewSize.Width>=400&&!string.IsNullOrEmpty(summary.Text)?Visibility.Visible:Visibility.Collapsed;};
                var item = new ListViewItem
                {
                    Tag = adventurer,
                    Content = row,
                    MinHeight = 68,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                };
                AccentRow(row,item);
                string accessibleName=duplicate?$"{adventurer.Name}　レベル {adventurer.Level}　登録順 {ordinal}":adventurer.Name;
                AutomationProperties.SetName(item,accessibleName);
                AutomationProperties.SetHelpText(item,$"レベル {adventurer.Level}");
                AutomationProperties.SetItemStatus(item,$"レベル {adventurer.Level}");
                if(duplicate)AutomationProperties.SetName(enlistButton,$"{accessibleName}を編入");
                AutomationProperties.SetAutomationId(item, $"roster-adventurer-{adventurer.Id}");
                bool InspectWaiting() => !_busy && DetailInspector.ShowPeople(this,
                    inn.Adventurers.Select(a =>
                    {
                        string openedRevision = inn.Revision;
                        var person = a.Inspector ?? InspectorData.ReadPerson(null, a.Name, a.Portrait);
                        person = person with { EditDescription = canDescribe && (a.Inspector?.DescriptionKnown == true || a.Description is not null)
                            ? () => EditDescription(a.Name, a.Id, slot, a.Inspector is { DescriptionKnown: true } known ? known.Description : a.Description ?? "", inspector: true) : null,
                            AdjustLevel = canEdit && saveLevel is not null ? () => AdjustLevel(openedRevision, a.Id, slot, person) : null,
                            EditCoupons = canEditCoupons ? () => EditCoupons(openedRevision, a.Name, a.Id, slot) : null,
                            LoadNumeric = a.Inspector?.Numeric is null && _loadDisplayPerson is { } loadNumeric
                                ? async () => (await loadNumeric(a.Id))?.Numeric : null,
                            LoadDebugHistory = _loadDisplayPerson is { } loadHistory
                                ? async () => (await loadHistory(a.Id))?.DebugHistory : null };
                        return inspectAdventurer is null ? person : person with { LoadCards = () => inspectAdventurer(a.Id) };
                    }).ToArray(),
                    Array.FindIndex(inn.Adventurers, a => a.Id == adventurer.Id));
                DetailInspector.Bind(item, InspectWaiting);
                if (restore?.InspectorId == adventurer.Id)
                    Loaded += (_, _) => DispatcherQueue.TryEnqueue(() =>
                    {
                        if (_compact && _reading) _detailBack.Focus(FocusState.Programmatic);
                        else if (!item.Focus(FocusState.Programmatic))
                        {
                            if (_roster.SelectedItem is ListViewItem selected) selected.Focus(FocusState.Programmatic);
                            else _search?.Focus(FocusState.Programmatic);
                        }
                        InspectWaiting();
                    });
                gestures.AttachWaiting(item, adventurer);
                return item;
            });

            void RefreshRoster(long? preferred,int? fallbackIndex=null,double? restoreOffset=null)
            {
                int oldIndex=Math.Max(0,fallbackIndex??_roster.SelectedIndex);
                var previous=Selected;
                double offset=restoreOffset??_roster.FindDescendant<ScrollViewer>()?.VerticalOffset??0;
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
                var visible=matches.ToArray();
                _refreshing=true;
                _roster.Items.Clear();
                foreach (var adventurer in visible)_roster.Items.Add(entries[adventurer.Id]);
                noMatches.Visibility = _roster.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                waitingHeading.Text=visible.Length==inn.Adventurers.Length?$"待機中  {visible.Length}人":$"待機中  {visible.Length}/{inn.Adventurers.Length}人";
                var selection = preferred is long id && entries.TryGetValue(id, out var item) && _roster.Items.Contains(item)
                    ? item : _roster.Items.Count>0?_roster.Items[Math.Min(oldIndex,_roster.Items.Count-1)]:null;
                _roster.SelectedItem=selection;_refreshing=false;
                if(previous?.Id!=Selected?.Id || _detail.Content is null)ShowDetail();
                UpdateControls();
                if(selection is not null)DispatcherQueue.TryEnqueue(()=>
                {
                    if(_roster.SelectedItem!=selection)return;
                    if(offset>0&&_roster.FindDescendant<ScrollViewer>() is { } viewer)viewer.ChangeView(null,offset,null,true);
                    else _roster.ScrollIntoView(selection);
                });
                else if(_reading){_reading=false;ApplyPanes();}
            }

            _roster.SelectionChanged += (_, _) =>
            {
                if(_refreshing)return;
                UpdateControls();
                ShowDetail();
            };
            search.TextChanged += (_, _) => RefreshRoster(Selected?.Id);
            levelFilter.SelectionChanged += (_, _) => RefreshRoster(Selected?.Id);
            sort.SelectionChanged += (_, _) => RefreshRoster(Selected?.Id);
            _roster.ItemClick+=(_,args)=>
            {
                if(_busy || gestures.IsDragging || args.ClickedItem is not ListViewItem item)return;
                _roster.SelectedItem=item;OpenProfile();
            };
            _roster.KeyDown+=(_,args)=>
            {
                if(args.Key!=Windows.System.VirtualKey.Enter || !_compact || _busy || XamlRoot is not { } root)return;
                if(FocusManager.GetFocusedElement(root) is Button)return;
                args.Handled=true;OpenProfile();
            };
            RefreshRoster(selectedId??restore?.SelectedId,restore?.Index,restore?.Offset);
            if (selectedId is not null || restore is not null)
                _roster.Loaded += (_, _) => DispatcherQueue.TryEnqueue(()=>
                {
                    if (_roster.SelectedItem is ListViewItem item)
                    {
                        _roster.ScrollIntoView(item);
                        if (!reopenInspector) item.Focus(FocusState.Programmatic);
                        if (restore?.Offset is double offset && offset > 0)
                            _roster.FindDescendant<ScrollViewer>()?.ChangeView(null, offset, null, true);
                    }
                    else if (!reopenInspector) _search?.Focus(FocusState.Programmatic);
                    if (restore is not null && Selected is { } current && current.Id == restore.SelectedId)
                    {
                        if (restore.Reading) OpenProfile(focus: !reopenInspector);
                        if (restore.DetailOffset > 0)
                            DispatcherQueue.TryEnqueue(() =>
                            {
                                // The narrow profile was collapsed until OpenProfile, so measure its scroll extent first.
                                _detailScroll.UpdateLayout();
                                _detailScroll.ChangeView(null, restore.DetailOffset, null, true);
                            });
                    }
                });
        }
        UpdateControls();
        bool displayRefreshQueued = false;
        bool previouslyDebug = NumericDisplay.Debug, previouslyNumbers = NumericDisplay.ShowNumbers;
        void RefreshNumeric()
        {
            // One operation-mode change can raise both events. Rebuild once after
            // the settings dialog's completion rather than reparenting the same
            // profile controls twice in a single focus/UI Automation transition.
            if ((previouslyDebug && !NumericDisplay.Debug) || (previouslyNumbers && !NumericDisplay.ShowNumbers))
                _detail.Visibility = Visibility.Collapsed;
            previouslyDebug = NumericDisplay.Debug;
            previouslyNumbers = NumericDisplay.ShowNumbers;
            if (displayRefreshQueued) return;
            displayRefreshQueued = true;
            void ApplyDisplay()
            {
                displayRefreshQueued = false;
                if (IsLoaded && Selected is not null) ShowDetail();
                _detail.Visibility = Visibility.Visible;
            }
            if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ApplyDisplay)) ApplyDisplay();
        }
        Loaded+=(_,_)=>{NumericDisplay.Changed+=RefreshNumeric; NumericDisplay.OperationModeChanged+=RefreshNumeric;};
        Unloaded+=(_,_)=>{NumericDisplay.Changed-=RefreshNumeric; NumericDisplay.OperationModeChanged-=RefreshNumeric;};

        var escape = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, args) =>
        {
            args.Handled = true;
            if (!_busy) { if(_compact&&_reading)CloseProfile();else back(); }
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
        if (_growButton?.Parent is Panel previousPanel) previousPanel.Children.Remove(_growButton);
        if(Selected is not { } adventurer){_detail.Content=null;return;}
        var name=Heading(adventurer.Name,PageTitleSize);name.TextWrapping=TextWrapping.Wrap;
        var portrait=RegistrationScreen.PortraitPicture(adventurer.Portrait);portrait.Width=112;portrait.Height=126;
        var framed=PortraitFrame(portrait);framed.Padding=new Thickness(3);framed.VerticalAlignment=VerticalAlignment.Top;
        var profile=adventurer.Profile;var person=adventurer.Inspector;
        var level=Text($"Lv. {adventurer.Level}",SectionTitleSize,AccentText,role:FontRole.ProfileDetail);
        var summary=Text(profile is null?person?.Traits??"":$"{profile.Sex}・{profile.Age}・{profile.Aptitude}{(profile.Race is { } race?$"・{race}":"")}",BodySize,Muted,role:FontRole.ProfileDetail);
        summary.TextWrapping=TextWrapping.Wrap;
        var identity=Columns(framed,Stack(5,name,level,summary));
        var body=Stack(14,identity);body.MaxWidth=760;
        if (person?.LevelLimit > 1 && _adjustLevel is { } adjust)
        {
            var button = Button("レベルを調節する", ButtonRole.Standard);
            AutomationProperties.SetAutomationId(button, "FormationAdjustLevel");
            PadNavigation.Bind(button, async () => await adjust(adventurer));
            body.Children.Add(button);
        }
        string? traitText=profile is not null?(profile.Traits.Length==0?null:string.Join("、",profile.Traits)):person?.Notes;
        if(!string.IsNullOrWhiteSpace(traitText))
        {
            var traits=Text(traitText,BodySize,role:FontRole.ProfileDetail);
            traits.LineHeight=Math.Ceiling(traits.FontSize*1.6);traits.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
            AutomationProperties.SetAutomationId(traits,"FormationTraits");
            body.Children.Add(Stack(4,FieldLabel("特性"),traits));
        }
        string? description=person is { DescriptionKnown: true } known ? known.Description : adventurer.Description;
        bool generated = FormationDescription.IsGenerated(description, profile?.Aptitude ?? person?.Aptitude, profile?.Traits ?? person?.TraitNames);
        bool editable = _editDescription is not null && (person?.DescriptionKnown == true || adventurer.Description is not null);
        if (person?.DescriptionKnown == true || adventurer.Description is not null || !string.IsNullOrWhiteSpace(description))
        {
            var section = Stack(4);
            var label = FieldLabel("解説");
            if (editable && _editDescription is { } editDescription)
            {
                var edit = Button("編集", ButtonRole.Subtle, accessibleName: "解説を編集");
                AutomationProperties.SetAutomationId(edit, "EditDescription");
                PadNavigation.Bind(edit, async () => await editDescription(adventurer));
                section.Children.Add(Header(label, edit));
            }
            else section.Children.Add(label);
            if (generated)
                section.Children.Add(Text("個別の解説はありません。", BodySize, Muted, role: FontRole.ProfileDetail));
            else if (!string.IsNullOrWhiteSpace(description))
                section.Children.Add(Text(description, BodySize, role: FontRole.ProfileDetail));
            else
                section.Children.Add(Text("解説はありません。", BodySize, Muted, role: FontRole.ProfileDetail));
            body.Children.Add(section);
        }
        Expander Fold(string label,FrameworkElement content)
        {
            var expander=new Expander{Header=Text(label,BodySize),Content=content,IsExpanded=false,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch};
            AutomationProperties.SetName(expander,label);PadNavigation.Register(expander,()=>expander.IsExpanded=!expander.IsExpanded);
            if(!UseContrastTheme){expander.Background=Clear;expander.BorderBrush=Edge;expander.Resources["ExpanderHeaderBackground"]=Clear;expander.Resources["ExpanderHeaderBorderBrush"]=Edge;}
            body.Children.Add(expander);
            AutomationProperties.SetAutomationId(expander, "FormationNumericDetails");
            return expander;
        }
        Expander? loadingNumeric = null;
        if (NumericDisplay.ShowNumbers)
        {
            if (person?.Numeric is { } numeric) Fold("能力値", NumericInspector.Person(numeric));
            else if (_loadDisplayPerson is not null)
                loadingNumeric = Fold("能力値", Text("能力値を読み込んでいます…", BodySize, Muted, role: FontRole.ProfileDetail));
        }
        if (_growButton is not null) body.Children.Add(_growButton);
        bool canEditTitles = NumericDisplay.UtilityEnabled && _editCoupons is not null;
        var titles = (NumericDisplay.Debug ? person?.DebugHistory : null) ?? person?.History ?? [];
        Action<string[]>? refreshTitles = null;
        if (titles.Length > 0 || canEditTitles || NumericDisplay.Debug)
        {
            var titleList = Stack(5);
            void RenderTitles(string[] rows)
            {
                titleList.Children.Clear();
                foreach (var title in rows) titleList.Children.Add(Text(title, BodySize, role: FontRole.ProfileDetail));
                if (rows.Length == 0) titleList.Children.Add(Text("称号はありません。", BodySize, Muted, role: FontRole.ProfileDetail));
            }
            RenderTitles(titles);
            var heading = FieldLabel("称号");
            if (canEditTitles && _editCoupons is { } editCoupons)
            {
                var edit = Button("編集", ButtonRole.Subtle, accessibleName: "称号を編集");
                AutomationProperties.SetAutomationId(edit, "FormationCouponEdit");
                PadNavigation.Bind(edit, async () => await editCoupons(adventurer));
                body.Children.Add(Stack(4, Header(heading, edit), titleList));
            }
            else body.Children.Add(Stack(4, heading, titleList));
            if (NumericDisplay.Debug && person?.DebugHistory is null && _loadDisplayPerson is not null)
                refreshTitles = RenderTitles;
        }
        var content = new Grid { ColumnDefinitions = { new ColumnDefinition { MaxWidth = 760 } }, Children = { body } };
        _detail.Content = content;
        _detailScroll.ChangeView(null,0,null,true);
        if ((loadingNumeric is not null || refreshTitles is not null) && _loadDisplayPerson is { } load)
        {
            long display = NumericDisplay.DisplayVersion, mode = NumericDisplay.ModeVersion;
            bool IsCurrent() => IsLoaded && ReferenceEquals(_detail.Content, content) &&
                Selected?.Id == adventurer.Id && NumericDisplay.ShowNumbers &&
                display == NumericDisplay.DisplayVersion && mode == NumericDisplay.ModeVersion;
            DispatcherQueue.TryEnqueue(async () =>
            {
                if (!IsCurrent()) return;
                InspectorPerson? fresh = null;
                try { fresh = await load(adventurer.Id); }
                catch (Exception error) { System.Diagnostics.Trace.TraceWarning("Formation details: {0}", error.Message); }
                if (!IsCurrent()) return;
                if (loadingNumeric is not null)
                    loadingNumeric.Content = fresh?.Numeric is { } value ? NumericInspector.Person(value)
                        : Text("利用できる数値情報がありません。", BodySize, Muted, role: FontRole.ProfileDetail);
                if (NumericDisplay.Debug && fresh?.DebugHistory is { } rows)
                    refreshTitles?.Invoke(rows);
            });
        }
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
        string description = "全員が待機中の冒険者に戻り、パーティ名は解除されます。パーティの所持金は宿の金庫に戻り、荷物袋のカードは宿のカード置場に移ります。";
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

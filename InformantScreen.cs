using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Input;
using static IWA.LedgerTheme;

namespace IWA;

// The first experimental slice of the independent informant. The old
// scenario-wide search remains available until the migration is complete.
internal sealed class InformantScreen : Grid
{
    internal static bool Enabled =>
#if REIWA_DISTRIBUTION
        false;
#else
        Environment.GetEnvironmentVariable("IWA_EXPERIMENTAL_INFORMANT") == "1";
#endif

    internal sealed record WorkResult(ScenarioView Work, Dictionary<string,string> Fields,
        Dictionary<string,string> Relations, ScenarioBookmark Bookmark)
    {
        internal string Name => Work.Name;
    }

    internal sealed record Card(ScenarioView Work, string Id, string Kind, string Name,
        string Description, int Level, string[] Keycodes, JsonNode? Effect, uint? MaxUses, JsonArray? Members, string[]? Coupons = null, bool Owned = false, int? CastId = null)
    {
        internal string Identity => Work.Identity + "\0" + Id;
        internal string KindName => Kind switch { "skill" => "技能", "item" => "アイテム", "person" => "人物", _ => "召喚獣" };
        internal int? Aptitude(int member) => Members is { } values && member >= 0 && member < values.Count
            ? values[member]?["aptitude"]?.GetValue<int>() : null;
        internal uint? Limit(int member) => Kind == "skill" ? Members is { } values && member >= 0 && member < values.Count
            ? values[member]?["max_uses"]?.GetValue<uint>() : null : MaxUses;
        internal string Caption => Kind is "skill" or "person" ? $"Lv. {Level}" : KindName;
    }

    internal sealed class State
    {
        internal Card[]? Cards;
        internal ScenarioView[] Works = [];
        internal WorkResult[]? Scenarios;
        internal int Target = 1;
        internal string[] Queries = ["","",""];
        internal string?[] Selections = new string?[3];
        internal int[] Sorts = new int[3];
        internal int Relation;
        internal string PersonCoupon = "";
        internal string PersonWork = "";
        internal bool PersonJoin;
        internal int ScenarioIncomplete;
        internal uint? ScenarioMin, ScenarioMax;
        internal int ScenarioFormat, ScenarioPlayed;
        internal bool ScenarioFavorite;
        internal int Incomplete;
        internal string Query = "";
        internal int Kind, Sort, User;
        internal Filters Conditions = new();
        internal string? Selected;
    }

    internal sealed record Filters(int? Min = null, int? Max = null, int Physical = -1,
        int Mental = 0, string Keycode = "", string Work = "", string Motion = "", int Target = -1, bool All = false, bool ExcludeOwned = false)
    {
        internal bool Matches(Card card)
        {
            if ((Min.HasValue || Max.HasValue) && card.Kind == "skill" &&
                (card.Level < Min || card.Level > Max)) return false;
            var e = card.Effect;
            return (!ExcludeOwned || !card.Owned) && (Physical < 0 || e?["physical"]?.GetValue<int>() == Physical) &&
                (Mental == 0 || e?["mental"]?.GetValue<int>() == Mental) &&
                (Keycode.Length == 0 || card.Keycodes.Contains(Keycode, StringComparer.Ordinal) || card.Name == Keycode) &&
                (Work.Length == 0 || card.Work.Name.Contains(Work, StringComparison.CurrentCultureIgnoreCase)) &&
                (Target < 0 || e?["target"]?.GetValue<int>() == Target) &&
                (!All || e?["all"]?.GetValue<bool>() == true) &&
                (Motion.Length == 0 || e?["motions"] is JsonArray motions &&
                    motions.Any(m => m?["kind"]?.GetValue<string>() == Motion));
        }
        internal int Count => (Min.HasValue || Max.HasValue ? 1 : 0) + (Physical >= 0 ? 1 : 0) +
            (Mental != 0 ? 1 : 0) + (Keycode.Length > 0 ? 1 : 0) + (Work.Length > 0 ? 1 : 0) +
            (Target >= 0 ? 1 : 0) + (All ? 1 : 0) + (Motion.Length > 0 ? 1 : 0) + (ExcludeOwned ? 1 : 0);
    }

    private static readonly (string Label, string Key, bool Exact)[] ScenarioFields =
    [
        ("すべて", "", false), ("作品名", "title", false), ("作者", "author", false),
        ("タグ", "tags", false), ("貼紙の解説", "description", false), ("収録カード名", "cards", false),
        ("キーコードに反応", "react_keycode", true), ("カードのキーコード", "card_keycode", true),
        ("開始に必要な称号", "required_coupon", true), ("称号取得の記述", "acquired_coupon", true),
        ("称号判定", "judged_coupon", true), ("人物の所持称号", "possessed_coupon", true),
        ("称号の記述", "coupon", true), ("キーコードの記述", "keycode", true), ("会話・選択肢", "dialogue", false)
    ];
    private readonly State _state;
    private readonly StackPanel _targets = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    private readonly ComboBox _relation = PaperSelector("検索対象", ScenarioFields.Select(f=>f.Label).ToArray());
    private readonly Grid _cardControls = new() { ColumnSpacing = 8 };
    private readonly ListView _works = new() { SelectionMode = ListViewSelectionMode.Single, IsItemClickEnabled = true };
    private bool _switchingTarget, _scanningScenarios, _loadingCards;
    private readonly CenteredEntry _search = new() { PlaceholderText = "カード名・解説を検索" };
    private readonly ComboBox _kind = PaperSelector("カードの種類", ["すべて", "技能", "アイテム", "召喚獣"]);
    private readonly ComboBox _sort = PaperSelector("カードの並び順", ["名前順", "技能レベル順", "収録作品順", "適性順"]);
    private readonly ComboBox _user;
    private readonly Button _filter = Button("絞り込み", ButtonRole.Standard);
    private readonly BoardPadPrompt _filterPrompt;
    private readonly BoardPadPrompt _backPrompt;
    private readonly TextBlock _appliedConditions = Text("", 15, Muted, role: FontRole.Status);
    private bool _editingFilters;
    private readonly TextBlock _status = Text("", 15, Muted, role: FontRole.Status);
    private readonly GridView _cards = new() { SelectionMode = ListViewSelectionMode.Single, IsItemClickEnabled = true };
    private readonly Grid _panes = new() { ColumnSpacing = 12 };
    private readonly Grid _listPanel = new();
    private readonly Grid _detailHost = new();
    private readonly Grid _detailActions = new() { ColumnSpacing = 6 };
    private readonly ScrollViewer _detail = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly CancellationTokenSource _life = new();
    private readonly SemaphoreSlim _artGate = new(2, 2);
    private readonly Dictionary<string, ImageSource?> _art = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _timer;
    private readonly Action _back;
    private readonly Dictionary<Card, WeakReference<CardFace>> _realized = new();
    private readonly Action<ScenarioView, State> _openWork;
    private bool _compact, _reading, _composing;
    private XamlRoot? _root;
    private string _applied = "";
    private readonly string _innPath;
    private readonly string? _editId;

    internal InformantScreen(Action back, Action<ScenarioView, State> openWork, FrameworkElement statusBar,
        string innPath, string? editId, InnView inn, State? state)
    {
        _back = back; _openWork = openWork; _innPath = innPath; _editId = editId; _state = state ?? new();
        _user = PaperSelector("使用者", new[] { "指定なし" }.Concat(inn.Members).ToArray());
        var header = new Grid { ColumnSpacing = 10 };
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); header.ColumnDefinitions.Add(new()); header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var backButton=IconButton(Symbol.Back,"戻る",Back); _backPrompt=new(backButton,PadAction.Back);
        Put(header,backButton,0,0);
        Put(header, Heading("情報屋（試験的）", 28), 0, 1);
        Put(header, CompactIconButton(Symbol.Refresh, "情報を再確認", async () =>
        {
            if (_loadingCards || _scanningScenarios) return;
            string? selected=_state.Selected; string? selectedWork=_state.Selections[0];
            _state.Cards = null; _state.Scenarios = null; _art.Clear();
            _cards.ItemsSource = null; _works.ItemsSource = null; _detail.Content=null;
            _state.Selected=selected; _state.Selections[0]=selectedWork;
            await LoadAsync();
        }), 0, 2);
        string[] names = ["シナリオ", "カード", "人物"];
        for (int i=0;i<names.Length;i++)
        {
            int next = i;
            var button=Button(names[i],ButtonRole.Standard,()=>{ if(next != _state.Target) SwitchTarget(next); });
            button.FontSize=UiFonts.Size(FontRole.Tab,17);button.BorderThickness=new Thickness(0,0,0,3);
            _targets.Children.Add(button);
        }
        var tabs = _targets;
        var headline = (FrameworkElement)header.Children[1]; headline.VerticalAlignment = VerticalAlignment.Center;
        var searchRow = new Grid { ColumnSpacing = 6 };
        searchRow.ColumnDefinitions.Add(new()); searchRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        StyleEntry(_search, 19); AutomationProperties.SetName(_search, "カード名・解説を検索");
        Put(searchRow, _search, 0); Put(searchRow, _filter, 0, 1);
        AutomationProperties.SetName(_filter,"絞り込み");
        _filterPrompt=new(_filter,PadAction.ToggleCamp);
        PadNavigation.Bind(_filter, () =>
        {
            if (_state.Target == 0) EditScenarioFilters();
            else if (_state.Target == 2) EditPersonFilters();
            else EditFilters(_state.Conditions);
        });
        var cardControls = _cardControls;
        cardControls.ColumnDefinitions.Add(new()); cardControls.ColumnDefinitions.Add(new());
        var kindLabel = Text("種類", 14, Muted, role: FontRole.Status);
        var userLabel = Text("使用者", 14, Muted, role: FontRole.Status);
        _kind.HorizontalAlignment = _user.HorizontalAlignment = HorizontalAlignment.Stretch;
        Put(cardControls, Stack(2, kindLabel, _kind), 0); Put(cardControls, Stack(2, userLabel, _user), 0, 1);
        var sortRow = new Grid { ColumnSpacing = 8 };
        sortRow.ColumnDefinitions.Add(new()); sortRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Put(sortRow, _status, 0); Put(sortRow, _sort, 0, 1);
        _kind.SelectedIndex = _state.Kind; _sort.SelectedIndex = _state.Sort; _user.SelectedIndex = Math.Min(_state.User, _user.Items.Count - 1);
        _search.Text = _applied = _state.Target == 1 ? _state.Query : _state.Queries[_state.Target];
        _relation.SelectedIndex = _state.Relation;
        AutomationProperties.SetName(_cards, "収録カード一覧");
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _cards.ItemTemplate = (DataTemplate)XamlReader.Load("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ContentPresenter/>
            </DataTemplate>
            """);
        _cards.ContainerContentChanging += (_, args) =>
        {
            if (args.InRecycleQueue) return;
            var card = (Card)args.Item;
            var frame = Face(card, 116, result: true);
            var label = Text(card.Work.Name, 13, Ink, role: FontRole.ListDetail);
            label.TextTrimming = TextTrimming.CharacterEllipsis; label.MaxLines = 1; label.Width = 116;
            label.TextAlignment = TextAlignment.Center;
            ((ContentPresenter)args.ItemContainer.ContentTemplateRoot).Content = new StackPanel
            { Spacing = 4, Margin = new Thickness(4), Children = { frame, label } };
            AutomationProperties.SetName(args.ItemContainer, card.Name + " " + card.Work.Name + " " + card.Caption);
        };
        _cards.SelectionChanged += (_, _) =>
        {
            if (_state.Target == 0) return;
            if (_cards.SelectedItem is Card selected) { _state.Selected = selected.Identity; if (_state.Target != 0) _state.Selections[_state.Target] = selected.Identity; }
            else _state.Selected = null;
            foreach (var pair in _realized.ToArray())
            {
                if (pair.Value.TryGetTarget(out var face)) face.SetState(selected: ReferenceEquals(pair.Key, _cards.SelectedItem));
                else _realized.Remove(pair.Key);
            }
            ShowDetail();
        };
        PadNavigation.Register(_cards,()=>{if(_cards.SelectedItem is Card){_reading=true;ArrangePanes();}});
        PadNavigation.Register(_works,()=>{if(_works.SelectedItem is WorkResult){_reading=true;ArrangePanes();}});
        foreach(var selector in new[]{_kind,_sort,_user,_relation}) PadNavigation.Register(selector,()=>selector.IsDropDownOpen=true);
        _cards.ItemClick += (_, args) =>
        {
            _cards.SelectedItem = args.ClickedItem;
            if (_compact) { _reading = true; ArrangePanes(); }
        };
        _cards.KeyDown += (_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.Enter && _compact && _cards.SelectedItem is Card)
            { _reading = true; ArrangePanes(); args.Handled = true; }
        };
        StyleList(_works);
        _works.ItemTemplate = (DataTemplate)XamlReader.Load("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ContentPresenter HorizontalContentAlignment="Stretch"/>
            </DataTemplate>
            """);
        _works.ContainerContentChanging += (_, args) =>
        {
            if (args.InRecycleQueue) return;
            var result = (WorkResult)args.Item;
            ((ContentPresenter)args.ItemContainer.ContentTemplateRoot).Content = Stack(2,
                Text(result.Name, 20, Ink), Text(result.Work.Author + "　" + result.Work.Level, 15, Muted, role: FontRole.ListDetail), Text(MatchReason(result), 14, Muted, role: FontRole.ListDetail));
            AutomationProperties.SetName(args.ItemContainer, result.Name);
        };
        _works.SelectionChanged += (_, _) => { if (_state.Target == 0) { _state.Selections[0] = (_works.SelectedItem as WorkResult)?.Work.Identity; ShowScenarioDetail(); } };
        _works.ItemClick += (_, args) => { _works.SelectedItem = args.ClickedItem; if (_compact) { _reading = true; ArrangePanes(); } };
        AutomationProperties.SetName(_works, "シナリオ検索結果");
        _listPanel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _listPanel.RowDefinitions.Add(new());
        Put(_listPanel, sortRow, 0); Put(_listPanel, _cards, 1); Put(_listPanel, _works, 1);
        _panes.ColumnDefinitions.Add(new()); _panes.ColumnDefinitions.Add(new());
        _detailHost.RowDefinitions.Add(new()); _detailHost.RowDefinitions.Add(new() { Height = GridLength.Auto });
        Put(_detailHost,_detail,0); Put(_detailHost,_detailActions,1);
        Put(_panes, _listPanel, 0); Put(_panes, _detailHost, 0, 1);
        _panes.SizeChanged += (_, _) => ArrangePanes();
        var content = new Grid { Padding = new Thickness(16), RowSpacing = 8 };
        content.RowDefinitions.Add(new() { Height = GridLength.Auto });
        content.RowDefinitions.Add(new() { Height = GridLength.Auto });
        content.RowDefinitions.Add(new());
        Put(content, Stack(6, header, tabs), 0); Put(content, Stack(6, searchRow, cardControls, _relation, _appliedConditions), 1); Put(content, _panes, 2);
        Children.Add(new PageViewport(new Border { Background = PlainSurface, BorderBrush = Edge,
            BorderThickness = new Thickness(1), Margin = new Thickness(12), MaxWidth = 1440, Child = content }, statusBar));
        _timer = DispatcherQueue.CreateTimer(); _timer.Interval = TimeSpan.FromMilliseconds(120);
        _timer.IsRepeating = false; _timer.Tick += (_, _) => { if (!_composing) { _applied = _search.Text.Trim(); Refresh(); } };
        _search.TextChanged += (_, _) => { if (!_composing) { _timer.Stop(); _timer.Start(); } };
        _search.TextCompositionStarted += (_, _) => { _composing = true; _timer.Stop(); };
        _search.TextCompositionEnded += (_, _) => { _composing = false; _timer.Stop(); _timer.Start(); };
        _kind.SelectionChanged += (_, _) =>
        {
            if (_kind.SelectedIndex is 2 or 3) _state.Conditions = _state.Conditions with { Min = null, Max = null };
            Refresh();
        };
        _user.SelectionChanged += (_, _) => { if (_user.SelectedIndex == 0 && _sort.SelectedIndex == 3) _sort.SelectedIndex = 0; Refresh(); };
        _sort.SelectionChanged += (_, _) => Refresh();
        _relation.SelectionChanged += (_, _) => { if (!_switchingTarget) { _state.Relation = _relation.SelectedIndex; Refresh(); } };
        UpdateTargetControls();
        if (_state.Target != 1)
        {
            _switchingTarget=true;
            _sort.ItemsSource = _state.Target == 0 ? new[]{"作品名順","対象レベル順","最近遊んだ順"} : new[]{"名前順","レベル順","登場作品順"};
            _sort.SelectedIndex=Math.Clamp(_state.Sorts[_state.Target],0,2);
            _switchingTarget=false;
        }
        var escape = new KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, e) => { e.Handled = true; Back(); }; KeyboardAccelerators.Add(escape);
        Loaded += async (_, _) =>
        {
            _root = XamlRoot;
            if (_root is not null) _root.Changed += RootChanged;
            ArrangePanes();
            if (_state.Cards is null) await LoadAsync(); else if (_state.Target == 0 && _state.Scenarios is null) await LoadScenariosAsync(); else Refresh();
        };
        Unloaded += (_, _) => { if (_root is not null) _root.Changed -= RootChanged; _timer.Stop(); _life.Cancel(); };
    }

    private static void Put(Grid grid, FrameworkElement child, int row, int column = 0)
    { Grid.SetRow(child, row); Grid.SetColumn(child, column); grid.Children.Add(child); }

    internal void SetPadProfile(PadButtonProfile? profile)
    { _filterPrompt.SetProfile(profile); _backPrompt.SetProfile(profile); }

    internal void HandlePad(PadAction action)
    {
        if (action == PadAction.Back) { Back(); return; }
        if (action == PadAction.Search) { _search.Focus(FocusState.Programmatic); return; }
        if (action == PadAction.ToggleCamp) { PadNavigation.Activate(_filter); return; }
        if (action is PadAction.Previous or PadAction.Next) { SwitchTarget((_state.Target + (action == PadAction.Next ? 1 : 2)) % 3); return; }
        if (action is PadAction.StickScrollUp or PadAction.StickScrollDown)
        { PadNavigation.Scroll(_detail,action==PadAction.StickScrollUp?-1:1);return; }
        if (action == PadAction.Inspect && _cards.SelectedItem is Card)
        { _reading = true; ArrangePanes(); _detail.Focus(FocusState.Programmatic); return; }
        if (XamlRoot is not { } root) return;
        if (action is PadAction.Left or PadAction.Right or PadAction.Up or PadAction.Down &&
            PadNavigation.Within(FocusManager.GetFocusedElement(root) as DependencyObject,_cards) && _cards.Items.Count > 0)
        {
            int columns = Math.Max(1, (int)(_cards.ActualWidth / 132));
            int delta = action switch { PadAction.Left => -1, PadAction.Right => 1, PadAction.Up => -columns, _ => columns };
            _cards.SelectedIndex = Math.Clamp(_cards.SelectedIndex + delta, 0, _cards.Items.Count - 1);
            _cards.ScrollIntoView(_cards.SelectedItem);
            if (_cards.ContainerFromIndex(_cards.SelectedIndex) is Control item) item.Focus(FocusState.Programmatic);
            return;
        }
        if (action == PadAction.Accept && PadNavigation.Within(FocusManager.GetFocusedElement(root) as DependencyObject,_cards))
        { _reading = true; ArrangePanes(); return; }
        PadNavigation.Route(action, root, this, PadNavigation.Candidates(this), preferred:_state.Target==0?_works:_cards);
    }

    internal void Back()
    {
        if (_editingFilters) { _editingFilters = false; _reading = false; if (_state.Target == 0) ShowScenarioDetail(); else ShowDetail(); ArrangePanes(); return; }
        if (_compact && _reading) { _reading = false; ArrangePanes(); _cards.Focus(FocusState.Programmatic); }
        else _back();
    }

    private void RootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => ArrangePanes();

    private void ArrangePanes()
    {
        _compact = Math.Min(_panes.ActualWidth, XamlRoot?.Size.Width ?? double.PositiveInfinity) < 800;
        _panes.ColumnDefinitions[1].Width = _compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        Grid.SetColumn(_detailHost, _compact ? 0 : 1);
        _listPanel.Visibility = _compact && (_reading || _editingFilters) ? Visibility.Collapsed : Visibility.Visible;
        _detailHost.Visibility = !_compact || _reading || _editingFilters ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task<ScenarioView[]> ReadCatalogAsync(EngineConnection engine, string root, CancellationToken token)
    {
        bool incremental = engine.Supports("scenario_scan_begin");
        var args = EngineClient.WithEdit(new() { ["command"] = incremental ? "scenario_scan_begin" : "list",
            ["directory"] = root, ["inn_path"] = _innPath }, _editId);
        var reply = await engine.RequestAsync(args, token, TimeSpan.FromMinutes(3));
        var pending=EngineClient.ReadScenarioRows(reply["scenarios"]).DistinctBy(w=>w.Identity).ToDictionary(w=>w.Identity);
        if (!incremental) return pending.Values.ToArray();
        ulong id=reply["scan_id"]!.GetValue<ulong>();
        try
        {
            while (reply["complete"]?.GetValue<bool>() != true)
            {
                await Task.Delay(100,token);
                reply=await engine.RequestAsync(new(){["command"]="scenario_scan_poll",["scan_id"]=id},token);
                foreach(var row in EngineClient.ReadScenarioRows(reply["upsert"])) pending[row.Identity]=row;
                foreach(var row in reply["remove"]!.AsArray())
                {
                    if(row is not null)pending.Remove(ScenarioView.IdentityFor(row["path"]!.GetValue<string>(),row["archive_member"]?.GetValue<string>()));
                }
                _status.Text=$"作品を確認しています… {reply["processed"]?.GetValue<int>() ?? 0}件";
            }
            return pending.Values.ToArray();
        }
        finally
        {
            if(!token.IsCancellationRequested)
                try { await engine.RequestAsync(new(){["command"]="scenario_scan_cancel",["scan_id"]=id},CancellationToken.None); }
                catch (EngineFailure) {}
        }
    }

    private async Task LoadAsync()
    {
        var token = _life.Token;
        _loadingCards = true;
        _status.Text = "情報を集めています…";
        try
        {
            await using var engine = await EngineConnection.StartAsync(token);
            if (!engine.Supports("scenario_card_definitions"))
            { _status.Text = "対応するエンジンが必要です。従来の作品内検索をご利用ください。"; return; }
            var root = DataFolders.Current.Scenarios;
            var works = await ReadCatalogAsync(engine, root, token);
            var visible = works.Where(w => !w.Unreadable && w.RequirementsMet == true).DistinctBy(w => w.Identity).ToArray();
            works = visible;
            _state.Works = works;
            var cards = new List<Card>();
            int incomplete = 0;
            for (int i = 0; i < works.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var work = works[i];
                _status.Text = $"情報を集めています… {i + 1} / {works.Length}（{cards.Count}件）";
                try
                {
                    var data = await engine.RequestAsync(EngineClient.WithEdit(EngineClient.WithScenario(new() { ["command"] = "scenario_card_definitions", ["inn_path"] = _innPath }, work), _editId), token);
                    if (data["partial"]?.GetValue<bool>() == true) incomplete++;
                    foreach (var row in data["cards"]!.AsArray().Concat(data["people"]?.AsArray() ?? new JsonArray()))
                    {
                        if (row is null) continue;
                        if (cards.Count >= 250_000) { incomplete += works.Length - i; break; }
                        cards.Add(new(work, row["id"]!.GetValue<string>(), row["kind"]!.GetValue<string>(),
                            row["name"]!.GetValue<string>(), row["description"]!.GetValue<string>(), row["level"]!.GetValue<int>(),
                            row["keycodes"]?.Deserialize<string[]>() ?? [], row["effect"]?.DeepClone(), row["max_uses"]?.GetValue<uint>(), row["members"]?.DeepClone() as JsonArray, row["coupons"]?.Deserialize<string[]>(), row["owned"]?.GetValue<bool>() == true, row["cast_id"]?.GetValue<int>()));
                    }
                }
                catch (EngineFailure) { incomplete++; }
                if (cards.Count >= 250_000) break;
            }
            token.ThrowIfCancellationRequested();
            _state.Cards = cards.ToArray(); _state.Incomplete = incomplete;
            if (_state.Target != 1) { Refresh(); await LoadScenariosAsync(); } else Refresh();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { if (!token.IsCancellationRequested) _status.Text = "情報屋の調査を中断しました。" + ErrorMessages.Describe(error); }
        finally { _loadingCards = false; }
    }

    private void Refresh()
    {
        if (_switchingTarget) return;
        if (_state.Target == 0) { RefreshScenarios(); return; }
        if (_state.Cards is not { } cards) return;
        string? selected = _state.Selected;
        _state.Queries[_state.Target] = _applied; _state.Sorts[_state.Target] = _sort.SelectedIndex;
        if (_state.Target == 1) _state.Query = _applied;
        _state.Kind = _kind.SelectedIndex; _state.User = _user.SelectedIndex; if (_state.Target == 1) _state.Sort = _sort.SelectedIndex;
        if (_state.Target == 1 && _state.User == 0 && _sort.SelectedIndex == 3) { _sort.SelectedIndex = 0; return; }
        int conditionCount = _state.Target == 2 ? (_state.PersonCoupon.Length > 0 ? 1 : 0) + (_state.PersonWork.Length > 0 ? 1 : 0) + (_state.PersonJoin ? 1 : 0) : _state.Conditions.Count;
        _filterPrompt.ReplaceContent(conditionCount == 0 ? "絞り込み" : $"絞り込み {conditionCount}");
        _appliedConditions.Text = conditionCount == 0 ? "" : $"{conditionCount}件の条件を適用中";
        _appliedConditions.Visibility = conditionCount == 0 ? Visibility.Collapsed : Visibility.Visible;
        var words = _applied.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string? kind = _state.Kind switch { 1 => "skill", 2 => "item", 3 => "beast", _ => null };
        var matching = cards.Where(c => (_state.Target == 2 ?
            c.Kind == "person" && (_state.PersonCoupon.Length == 0 || c.Coupons?.Contains(_state.PersonCoupon, StringComparer.Ordinal) == true) &&
                (_state.PersonWork.Length == 0 || c.Work.Name.Contains(_state.PersonWork, StringComparison.CurrentCultureIgnoreCase)) && (!_state.PersonJoin || HasJoin(c))
            : c.Kind != "person" && (kind is null || c.Kind == kind) && _state.Conditions.Matches(c)) &&
            words.All(w => c.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase) ||
                c.Description.Contains(w, StringComparison.CurrentCultureIgnoreCase)));
        var sorted = _sort.SelectedIndex switch {
            1 => matching.OrderBy(c => c.Kind is "skill" or "person" ? c.Level : int.MaxValue).ThenBy(c => c.Name),
            2 => matching.OrderBy(c => c.Work.Name).ThenBy(c => c.Name),
            3 => matching.OrderByDescending(c => c.Aptitude(_state.User - 1) ?? int.MinValue).ThenBy(c => c.Name),
            _ => matching.OrderBy(c => c.Name).ThenBy(c => c.Work.Name)
        };
        var rows = sorted.ToArray();
        _cards.ItemsSource = rows; _cards.SelectedItem = rows.FirstOrDefault(c => c.Identity == selected) ?? rows.FirstOrDefault();
        if (_cards.SelectedItem is Card current) _cards.ScrollIntoView(current);
        if (_reading && _cards.SelectedItem is null) { _reading = false; ArrangePanes(); }
        _status.Text = $"{rows.Length}{(_state.Target == 2 ? "人" : "枚")}" + (_state.Target == 2 && _state.PersonJoin && _state.Scenarios is null ? "（加入の記述を調査中）" : "") + (_state.Incomplete == 0 ? "" : $"（{_state.Incomplete}作品に未解析部分あり）");
        ShowDetail();
    }

    private FrameworkElement Face(Card card, double width, bool result = false)
    {
        var picture = new Image { Stretch = Stretch.Uniform };
        CancellationTokenSource? request = null;
        picture.Loaded += async (_, _) =>
        {
            request?.Cancel();
            var current=CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
            request=current;
            try
            {
                var art=await ArtworkAsync(card,current.Token);
                if(!current.IsCancellationRequested) picture.Source=art;
            }
            catch (OperationCanceledException) when(current.IsCancellationRequested) {}
            catch (Exception error) when (error is not OutOfMemoryException)
            { System.Diagnostics.Trace.TraceWarning("Card illustration: {0}", error.Message); }
            finally { if(ReferenceEquals(request,current)) request=null;current.Dispose(); }
        };
        picture.Unloaded += (_,_) => request?.Cancel();
        var face = new CardFace(card.Name, picture, portrait: card.Kind == "person", status: card.Caption);
        if (result)
        {
            _realized[card] = new(face);
            face.SetState(selected: ReferenceEquals(card, _cards.SelectedItem));
        }
        return face.Frame(width: width);
    }

    private async Task<ImageSource?> ArtworkAsync(Card card, CancellationToken token)
    {
        if (_art.TryGetValue(card.Identity, out var cached)) return cached;
        await _artGate.WaitAsync(token);
        try
        {
            if (_art.TryGetValue(card.Identity, out cached)) return cached;
            await using var engine = await EngineConnection.StartAsync(token);
            var data = await engine.RequestAsync(EngineClient.WithScenario(new() { ["command"] = "scenario_card_definitions", ["definition_id"] = card.Id }, card.Work), token);
            var bytes = (data[card.Kind == "person" ? "people" : "cards"]!.AsArray()[0])?["image"]?.AsArray().Select(n => n!.GetValue<byte>()).ToArray();
            ImageSource? art = bytes is { Length: > 0 } ? await ScenarioImages.ReadCardArtAsync(new MemoryStream(bytes), 150, cardMask: true) : null;
            if (_art.Count >= 128) _art.Remove(_art.Keys.First());
            _art[card.Identity] = art;
            return art;
        }
        finally { _artGate.Release(); }
    }

    private string Comparison(Card card)
    {
        var labels = new[] { "器用度", "敏捷度", "知力", "筋力", "生命力", "精神力" };
        int physical = card.Effect?["physical"]?.GetValue<int>() ?? -1;
        string abilities = physical >= 0 && physical < labels.Length ? "身体的特徴：" + labels[physical] : "身体的特徴：不明";
        int mental = card.Effect?["mental"]?.GetValue<int>() ?? 0;
        var mentalLabels = new[] { "", "好戦性", "社交性", "勇猛性", "慎重性", "狡猾性" };
        var negativeLabels = new[] { "", "平和性", "内向性", "臆病性", "大胆性", "正直性" };
        if (mental != 0 && mental > -mentalLabels.Length && mental < mentalLabels.Length)
            abilities += "　精神的特徴：" + (mental < 0 ? negativeLabels[-mental] : mentalLabels[mental]);
        if (_state.User > 0) abilities += $"\n適性：{card.Aptitude(_state.User - 1)?.ToString() ?? "算出不能"}";
        if (card.Limit(_state.User - 1) is uint limit) abilities += $"　最大使用回数：{limit}";
        return abilities;
    }

    private void SetFilterActions(StackPanel stack)
    {
        _detailActions.Children.Clear(); _detailActions.ColumnDefinitions.Clear();
        var buttons=stack.Children.OfType<Button>().TakeLast(3).ToArray();
        foreach (var button in buttons) stack.Children.Remove(button);
        for (int i=0;i<buttons.Length;i++)
        {
            _detailActions.ColumnDefinitions.Add(new()); buttons[i].HorizontalAlignment=HorizontalAlignment.Stretch; buttons[i].MinWidth=0;
            Put(_detailActions,buttons[i],0,i);
        }
        _detail.ChangeView(null,0,null,true);
    }

    private void EditFilters(Filters draft)
    {
        _editingFilters = true;
        var min = new CenteredEntry { Text = draft.Min?.ToString() ?? "", PlaceholderText = "下限" };
        var max = new CenteredEntry { Text = draft.Max?.ToString() ?? "", PlaceholderText = "上限" };
        var keycode = new CenteredEntry { Text = draft.Keycode, PlaceholderText = "完全一致" };
        var work = new CenteredEntry { Text = draft.Work, PlaceholderText = "収録作品名" };
        foreach (var entry in new[] { min, max, keycode, work }) StyleEntry(entry, 18);
        AutomationProperties.SetName(min, "技能レベルの下限"); AutomationProperties.SetName(max, "技能レベルの上限");
        AutomationProperties.SetName(keycode, "キーコード"); AutomationProperties.SetName(work, "収録作品");
        var physical = PaperSelector("身体的特徴", ["指定なし", "器用度", "敏捷度", "知力", "筋力", "生命力", "精神力"]);
        physical.SelectedIndex = draft.Physical + 1;
        string[] mentalChoices = ["指定なし", "好戦性", "社交性", "勇猛性", "慎重性", "狡猾性", "平和性", "内向性", "臆病性", "大胆性", "正直性"];
        var mental = PaperSelector("精神的特徴", mentalChoices); mental.SelectedIndex = draft.Mental >= 0 ? draft.Mental : 5 - draft.Mental;
        var effects = new[] { ("指定なし", ""), ("回復", "heal"), ("ダメージ", "damage"), ("吸収", "absorb"), ("技能回復", "restore_skills"), ("召喚", "summon"), ("能力変化", "enhance"), ("毒", "poison"), ("麻痺", "paralysis") };
        var effect = PaperSelector("効果", effects.Select(x => x.Item1).ToArray());
        effect.SelectedIndex = Math.Max(0, Array.FindIndex(effects, e => e.Item2 == draft.Motion));
        var target = PaperSelector("対象", ["指定なし", "対象なし", "使用者", "味方", "敵", "双方"]); target.SelectedIndex = draft.Target + 1;
        var all = new CheckBox { Content = "全体対象のみ", IsChecked = draft.All };
        var owned=new CheckBox { Content="所有済みと確認できたカードを除く", IsChecked=draft.ExcludeOwned };
        var error = Text("", 15, Muted, role: FontRole.Status);
        var apply = Button("適用", ButtonRole.Primary, () =>
        {
            int? Read(string text) => int.TryParse(text, out int value) && value >= 0 ? value : null;
            var lo = Read(min.Text); var hi = Read(max.Text);
            if ((!string.IsNullOrWhiteSpace(min.Text) && lo is null) || (!string.IsNullOrWhiteSpace(max.Text) && hi is null) ||
                lo.HasValue && hi.HasValue && lo > hi) { error.Text = "レベルの範囲を確認してください。"; return; }
            int m = mental.SelectedIndex <= 5 ? mental.SelectedIndex : 5 - mental.SelectedIndex;
            _state.Conditions = new(lo, hi, physical.SelectedIndex - 1, m, keycode.Text.Trim(), work.Text.Trim(),
                effects[Math.Max(0, effect.SelectedIndex)].Item2, target.SelectedIndex - 1, all.IsChecked == true, owned.IsChecked == true);
            _editingFilters = false; _reading = false; ArrangePanes(); Refresh();
        });
        var stack = Stack(8, Heading("絞り込み", 24), Text("技能レベル", 17), min, max, Text("身体的特徴", 17), physical,
            Text("精神的特徴", 17), mental, Text("効果", 17), effect, Text("対象", 17), target, all,
            Text("キーコード", 17), keycode, Text("収録作品", 17), work, owned, error, apply,
            Button("すべて解除", ButtonRole.Standard, () => EditFilters(new())),
            Button("キャンセル", ButtonRole.Standard, Back));
        stack.Padding = new Thickness(12);
        SetFilterActions(stack); _detail.Content = stack; ArrangePanes();
    }

    private void UpdateTargetControls()
    {
        for(int i=0;i<_targets.Children.Count;i++)
            if(_targets.Children[i] is Button button)
            {
                ApplySelectionPalette(button,i==_state.Target,tab:true);
                AutomationProperties.SetItemStatus(button,i==_state.Target?"選択中":"");
            }
        _cardControls.Visibility = _state.Target == 1 ? Visibility.Visible : Visibility.Collapsed;
        _relation.Visibility = _state.Target == 0 ? Visibility.Visible : Visibility.Collapsed;
        _works.Visibility = _state.Target == 0 ? Visibility.Visible : Visibility.Collapsed;
        _cards.Visibility = _state.Target == 0 ? Visibility.Collapsed : Visibility.Visible;
        string hint = _state.Target switch { 0 => "作品名・作者・タグ・作品内を検索", 2 => "人物名・解説を検索", _ => "カード名・解説を検索" };
        _search.PlaceholderText = hint; AutomationProperties.SetName(_search, hint);
    }

    private void SwitchTarget(int next)
    {
        _switchingTarget = true;
        _timer.Stop(); _composing = false;
        _state.Queries[_state.Target] = _search.Text;
        if (_state.Target == 1) _state.Query = _search.Text;
        if (_state.Target != 0) _state.Selections[_state.Target] = _state.Selected;
        _state.Sorts[_state.Target] = _sort.SelectedIndex;
        _state.Target = next; _reading = _editingFilters = false;
        _state.Selected = _state.Selections[next]; _search.Text = _applied = _state.Queries[next]; _timer.Stop();
        string[] choices = next switch
        {
            0 => ["作品名順", "対象レベル順", "最近遊んだ順"],
            2 => ["名前順", "レベル順", "登場作品順"],
            _ => ["名前順", "技能レベル順", "収録作品順", "適性順"]
        };
        _sort.ItemsSource = choices;
        _sort.SelectedIndex = Math.Clamp(_state.Sorts[next], 0, choices.Length-1);
        UpdateTargetControls(); ArrangePanes();
        _switchingTarget = false;
        if (next != 1 && _state.Cards is not null && _state.Scenarios is null) _ = LoadScenariosAsync();
        Refresh();
    }

    private async Task LoadScenariosAsync()
    {
        if (_scanningScenarios || _state.Scenarios is not null) return;
        _scanningScenarios = true;
        var token = _life.Token;
        try
        {
            await using var engine = await EngineConnection.StartAsync(token);
            ScenarioLibrary library;
            try { library = ScenarioLibrary.Load(); } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { library = new(); }
            var rows = new List<WorkResult>();
            int incomplete = 0;
            for (int i = 0; i < _state.Works.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var work = _state.Works[i];
                if (_state.Target == 0) _status.Text = $"作品を調べています… {i+1} / {_state.Works.Length}";
                Dictionary<string,string> fields = [], relations = [];
                try
                {
                    var result = await engine.RequestAsync(EngineClient.WithScenario(new() { ["command"] = "scenario_search_terms" }, work), token);
                    fields = result["fields"]?.Deserialize<Dictionary<string,string>>() ?? [];
                    relations = result["relations"]?.Deserialize<Dictionary<string,string>>() ?? [];
                    if (result["partial"]?.GetValue<bool>() == true) incomplete++;
                }
                catch (EngineFailure) { incomplete++; }
                rows.Add(new(work, fields, relations, library.Get(work)));
            }
            token.ThrowIfCancellationRequested();
            _state.Scenarios = rows.ToArray(); _state.ScenarioIncomplete = incomplete;
            if (_state.Target == 0) RefreshScenarios(); else if (_state.Target == 2) Refresh();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { if (!token.IsCancellationRequested && _state.Target == 0) _status.Text = "作品の調査を中断しました。" + ErrorMessages.Describe(error); }
        finally { _scanningScenarios = false; }
    }

    private string MatchReason(WorkResult result)
    {
        if (_applied.Length==0) return "";
        if (_state.Relation>0) return "一致：" + ScenarioFields[Math.Clamp(_state.Relation,0,ScenarioFields.Length-1)].Label;
        var words=_applied.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        bool Has(string? text)=>words.Any(w=>text?.Contains(w,StringComparison.CurrentCultureIgnoreCase)==true);
        var reasons=new List<string>();
        if(Has(result.Work.Name)) reasons.Add("作品名");
        if(Has(result.Work.Author)) reasons.Add("作者");
        if(Has(result.Work.Description)) reasons.Add("貼紙の解説");
        if(result.Bookmark.Tags?.Any(Has)==true) reasons.Add("タグ");
        if(new[]{"skill","item","beast"}.Any(k=>Has(result.Fields.GetValueOrDefault(k)))) reasons.Add("収録カード名");
        if(Has(result.Fields.GetValueOrDefault("coupon"))) reasons.Add("称号");
        if(Has(result.Fields.GetValueOrDefault("keycode"))) reasons.Add("キーコード");
        if(Has(result.Fields.GetValueOrDefault("dialogue"))) reasons.Add("会話・選択肢");
        return "一致：" + string.Join("、",reasons);
    }

    private bool ScenarioMatches(WorkResult result, string word)
    {
        var field = ScenarioFields[Math.Clamp(_state.Relation,0,ScenarioFields.Length-1)];
        bool Part(string? value) => value?.Contains(word, StringComparison.CurrentCultureIgnoreCase) == true;
        bool Match(string? value) => field.Exact ? value?.Split('\n').Any(s=>s.Trim() == word) == true : Part(value);
        var w = result.Work;
        return field.Key switch
        {
            "title" => Part(w.Name), "author" => Part(w.Author), "tags" => result.Bookmark.Tags?.Any(Part) == true,
            "description" => Part(w.Description),
            "cards" => new[] {"skill","item","beast"}.Any(k=>result.Fields.TryGetValue(k,out var v) && Part(v)),
            "" => Part(w.Name) || Part(w.Author) || Part(w.Description) || result.Bookmark.Tags?.Any(Part) == true || result.Fields.Values.Any(Part),
            _ => result.Relations.TryGetValue(field.Key, out var relation) ? Match(relation) :
                result.Fields.TryGetValue(field.Key, out var text) && Match(text)
        };
    }

    private void RefreshScenarios()
    {
        if (_state.Scenarios is not { } works)
        {
            if (!_loadingCards && !_scanningScenarios && _state.Cards is not null) _ = LoadScenariosAsync();
            return;
        }
        _state.Queries[0] = _applied; _state.Sorts[0] = _sort.SelectedIndex; _state.Relation = Math.Max(0,_relation.SelectedIndex);
        var words = ScenarioFields[Math.Clamp(_state.Relation,0,ScenarioFields.Length-1)].Exact
            ? (_applied.Length==0 ? [] : new[]{_applied}) : _applied.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        var format = _state.ScenarioFormat switch { 1=>"Classic", 2=>"NEXT", 3=>"WSN", _=>null };
        var query = works.Where(r =>
            (format is null || r.Work.Format == format) && (!_state.ScenarioFavorite || r.Bookmark.Favorite) &&
            (_state.ScenarioPlayed == 0 || (_state.ScenarioPlayed == 1) == r.Bookmark.LastPlayed.HasValue) &&
            (!_state.ScenarioMin.HasValue || r.Work.LevelMax is uint max && max >= _state.ScenarioMin) &&
            (!_state.ScenarioMax.HasValue || r.Work.LevelMin is uint min && min <= _state.ScenarioMax) &&
            words.All(word=>ScenarioMatches(r,word)));
        var rows = (_sort.SelectedIndex switch {
            1=>query.OrderBy(r=>r.Work.LevelMin ?? uint.MaxValue).ThenBy(r=>r.Name),
            2=>query.OrderByDescending(r=>r.Bookmark.LastPlayed).ThenBy(r=>r.Name),
            _=>query.OrderBy(r=>r.Name)
        }).ToArray();
        string? saved = _state.Selections[0];
        _works.ItemsSource = rows; _works.SelectedItem = rows.FirstOrDefault(r=>r.Work.Identity == saved) ?? rows.FirstOrDefault();
        if (_works.SelectedItem is WorkResult current) _works.ScrollIntoView(current);
        _status.Text = $"{rows.Length}作品" + (_state.ScenarioIncomplete == 0 ? "" : $"（{_state.ScenarioIncomplete}作品に未解析部分あり）");
        int count = (_state.ScenarioMin.HasValue || _state.ScenarioMax.HasValue ? 1 : 0) + (_state.ScenarioFormat != 0 ? 1 : 0) + (_state.ScenarioPlayed != 0 ? 1 : 0) + (_state.ScenarioFavorite ? 1 : 0);
        _filterPrompt.ReplaceContent(count == 0 ? "絞り込み" : $"絞り込み {count}");
        _appliedConditions.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible; _appliedConditions.Text = $"{count}件の条件を適用中";
        ShowScenarioDetail();
    }

    private void ShowScenarioDetail()
    {
        if (_editingFilters || _state.Target != 0) return;
        _detailActions.Children.Clear();
        if (_works.SelectedItem is not WorkResult result) { _detail.Content = null; return; }
        var work = result.Work;
        var source = Button(work.Name + " の貼紙を開く", ButtonRole.Standard, () => _openWork(work, _state));
        var stack = Stack(8, Heading(work.Name, 27), Text(work.Author + "　" + work.Format + "　" + work.Level, 17, Muted),
            Text(work.Description ?? "", 19), Text(MatchReason(result),16), source);
        stack.Padding = new Thickness(12);
        if (_state.Relation >= 5)
        {
            string key = ScenarioFields[_state.Relation].Key;
            var reveal = Button("一致した記述を表示", ButtonRole.Standard);
            reveal.Click += (_, _) =>
            {
                string text = result.Relations.GetValueOrDefault(key) ?? result.Fields.GetValueOrDefault(key) ??
                    (key == "cards" ? string.Join("\n", new[]{"skill","item","beast"}.Select(t=>result.Fields.GetValueOrDefault(t))) : "");
                reveal.Visibility = Visibility.Collapsed;
                stack.Children.Insert(stack.Children.IndexOf(source), Text(text, 17));
            };
            stack.Children.Insert(stack.Children.IndexOf(source), reveal);
        }
        _detail.Content = stack;
    }

    private void EditScenarioFilters(bool clear = false)
    {
        _editingFilters = true;
        var min = new CenteredEntry { Text = clear ? "" : _state.ScenarioMin?.ToString() ?? "" };
        var max = new CenteredEntry { Text = clear ? "" : _state.ScenarioMax?.ToString() ?? "" };
        StyleEntry(min,18); StyleEntry(max,18);
        AutomationProperties.SetName(min,"対象レベルの下限"); AutomationProperties.SetName(max,"対象レベルの上限");
        var format = PaperSelector("形式", ["指定なし","Classic","NEXT","WSN"]); format.SelectedIndex = clear ? 0 : _state.ScenarioFormat;
        var played = PaperSelector("プレイ状況", ["指定なし","履歴あり","履歴なし"]); played.SelectedIndex = clear ? 0 : _state.ScenarioPlayed;
        var favorite = new CheckBox { Content = "お気に入りのみ", IsChecked = !clear && _state.ScenarioFavorite };
        var error = Text("",15,Muted);
        var stack = Stack(8, Heading("絞り込み",24), Text("対象レベル：下限",17), min, Text("上限",17), max, Text("形式",17), format, Text("プレイ状況",17), played,
            favorite, error, Button("適用",ButtonRole.Primary,()=>
            {
                uint? Read(string s) => uint.TryParse(s,out uint v) ? v : null;
                uint? lo=Read(min.Text), hi=Read(max.Text);
                if ((!string.IsNullOrWhiteSpace(min.Text) && lo is null) || (!string.IsNullOrWhiteSpace(max.Text) && hi is null) || lo.HasValue && hi.HasValue && lo>hi)
                { error.Text="レベルの範囲を確認してください。"; return; }
                _state.ScenarioMin=lo; _state.ScenarioMax=hi; _state.ScenarioFormat=format.SelectedIndex;
                _state.ScenarioPlayed=played.SelectedIndex; _state.ScenarioFavorite=favorite.IsChecked==true;
                _editingFilters=false; _reading=false; ArrangePanes(); Refresh();
            }), Button("すべて解除",ButtonRole.Standard,()=>EditScenarioFilters(true)), Button("キャンセル",ButtonRole.Standard,Back));
        stack.Padding=new Thickness(12); SetFilterActions(stack); _detail.Content=stack; ArrangePanes();
    }

    private bool HasJoin(Card card) => card.CastId is int id && _state.Scenarios is { } works &&
        works.FirstOrDefault(w=>w.Work.Identity == card.Work.Identity)?.Relations.GetValueOrDefault("join_cast_id")?.Split('\n').Contains(id.ToString()) == true;

    private void EditPersonFilters(bool clear = false)
    {
        _editingFilters=true;
        var coupon=new CenteredEntry { Text=clear ? "" : _state.PersonCoupon };
        var work=new CenteredEntry { Text=clear ? "" : _state.PersonWork };
        StyleEntry(coupon,18); StyleEntry(work,18);
        AutomationProperties.SetName(coupon,"所持称号"); AutomationProperties.SetName(work,"登場作品");
        var joining = new CheckBox { Content="加入の記述あり", IsChecked=!clear && _state.PersonJoin };
        var stack=Stack(8,Heading("絞り込み",24),Text("所持称号（完全一致）",17),coupon,Text("登場作品",17),work,joining,
            Button("適用",ButtonRole.Primary,()=>{_state.PersonCoupon=coupon.Text.Trim();_state.PersonWork=work.Text.Trim();_state.PersonJoin=joining.IsChecked==true;_editingFilters=false;_reading=false;ArrangePanes();Refresh();}),
            Button("すべて解除",ButtonRole.Standard,()=>EditPersonFilters(true)), Button("キャンセル",ButtonRole.Standard,Back));
        stack.Padding=new Thickness(12);SetFilterActions(stack);_detail.Content=stack;ArrangePanes();
    }


    private static string MotionText(Card card)
    {
        if (card.Effect?["motions"] is not JsonArray motions || motions.Count == 0) return "未設定・未解析";
        string Label(string key) => key switch { "heal"=>"回復", "damage"=>"ダメージ", "absorb"=>"吸収", "restore_skills"=>"技能回復",
            "enhance"=>"能力変化", "poison"=>"毒", "paralysis"=>"麻痺", "mentality"=>"精神状態変化", "summon"=>"召喚", "condition"=>"状態変化",
            "vanish_target"=>"消去", "dismiss_summons"=>"召喚獣消去", "deal_card"=>"カード配布", "discard_hand"=>"手札破棄", "cancel_action"=>"行動取消",
            "lose_skills"=>"技能使用回数減少", _=>"その他" };
        return string.Join("、", motions.Select(m=>Label(m?["kind"]?.GetValue<string>() ?? "")).Distinct());
    }

    private Grid DetailHeader(Card card)
    {
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new());
        Put(row, Face(card, 108), 0); var info = Stack(5, Heading(card.Name, 25), Text(card.KindName + "　" + card.Caption, 18));
        info.VerticalAlignment = VerticalAlignment.Center; Put(row,info,0,1); return row;
    }

    private void ShowDetail()
    {
        if (_editingFilters || _state.Target == 0) return;
        _detailActions.Children.Clear();
        if (_cards.SelectedItem is not Card card) { _detail.Content = null; return; }
        var source = Button(card.Work.Name + " の貼紙を開く", ButtonRole.Standard, () => _openWork(card.Work, _state));
        if (card.Kind == "person")
        {
            var content = Stack(8, DetailHeader(card), source,
                Text("登場作品：" + card.Work.Name + "　" + card.Work.Author, 18), Text(card.Description, 19),
                Text("登場人物の定義です。加入できるとは限りません。", 15, Muted));
            var reveal = Button("所持称号・加入の記述を表示", ButtonRole.Standard);
            reveal.Click += (_, _) => { reveal.Visibility = Visibility.Collapsed; content.Children.Add(Text(string.Join("、", card.Coupons ?? []) + "\n" + (HasJoin(card) ? "加入命令の記述があります（加入可能とは限りません）。" : "加入の可否は未確認です。"), 17)); };
            content.Children.Add(reveal);
            content.Padding = new Thickness(12); _detail.Content = content; return;
        }
        var head = DetailHeader(card);
        var body = Stack(8, head, source,
            Text("収録作品：" + card.Work.Name + "　" + card.Work.Author, 18),
            Text(card.Description, 19), Text(Comparison(card), 18), Text("効果：" + MotionText(card), 16),
            Text("キーコード：" + string.Join("、", card.Keycodes), 16),
            Text(card.Owned ? "所有済み（出典・定義一致）" : "収録されているカードです。入手できるとは限りません。", 15, Muted));
        body.Padding = new Thickness(12);
        _detail.Content = body;
    }
}

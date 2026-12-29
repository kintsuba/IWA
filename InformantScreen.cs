using CommunityToolkit.WinUI;
using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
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
        internal bool CardsComplete, ScenariosComplete;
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
        internal RelatedSearch? Reaction;
        internal DetailReturn? PosterReturn;
    }

    // The related-work route is separate from the ordinary scenario tab state.
    // Keep it in State so a visit to a poster does not lose the return route.
    internal sealed record RelatedSearch(string Query, string? Selection, int Sort, int Relation,
        uint? Min, uint? Max, int Format, int Played, bool Favorite,
        string? CardSelection, double DetailOffset, double? ListOffset, string Code);

    internal sealed record DetailReturn(int Target, string Identity, double Offset, double? ListOffset,
        string? ReactionCode = null, bool Expanded = false);

    internal sealed record Filters(int? Min = null, int? Max = null, int Physical = -1,
        int Mental = 0, string Keycode = "", string Work = "", string Motion = "", int Target = -1, bool All = false, bool ExcludeOwned = false)
    {
        internal bool Matches(Card card)
        {
            if ((Min.HasValue || Max.HasValue) && (card.Kind != "skill" || card.Level < Min || card.Level > Max)) return false;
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
    private readonly SelectorBar _targets = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ComboBox _relation = PaperSelector("検索対象", ScenarioFields.Select(f=>f.Label).ToArray());
    private readonly Grid _cardControls = new() { ColumnSpacing = 8 };
    private readonly ListView _works = new() { SelectionMode = ListViewSelectionMode.Single, IsItemClickEnabled = true, IsTabStop = true };
    private bool _switchingTarget, _scanningScenarios, _loadingCards;
    private readonly CenteredEntry _search = new() { PlaceholderText = "カード名・解説を検索" };
    private readonly ComboBox _kind = PaperSelector("カードの種類", ["すべて", "技能", "アイテム", "召喚獣"]);
    private readonly ComboBox _sort = PaperSelector("カードの並び順", ["名前順", "技能レベル順", "収録作品順", "適性順"], compact:true, controlHeight:IconSize, fontSize:14);
    private readonly ComboBox _user;
    private readonly Button _filter = Button("絞り込み", ButtonRole.Standard);
    private readonly BoardPadPrompt _filterPrompt;
    private readonly BoardPadPrompt _backPrompt;
    private readonly StackPanel _chips = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    private readonly ScrollViewer _appliedConditions = new() { HorizontalScrollMode = ScrollMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly StackPanel _empty = new() { Spacing = 8, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12) };
    private readonly Button _refresh;
    private readonly Button _clearAll;
    private bool? _refreshLabelShown;
    private readonly StackPanel _searchControls;
    private readonly Button _quickLevel = Button("指定なし", ButtonRole.Standard);
    private static readonly (string Label, string Key)[] EffectOptions = [("指定なし", ""), ("回復", "heal"), ("ダメージ", "damage"), ("吸収", "absorb"), ("技能回復", "restore_skills"), ("召喚", "summon"), ("能力変化", "enhance"), ("毒", "poison"), ("麻痺", "paralysis")];
    private readonly ComboBox _quickEffect = PaperSelector("効果（検索）", EffectOptions.Select(e=>e.Label).ToArray());
    private bool _syncQuick;
    private int _refreshGeneration;
    private string? _chipSignature;
    private bool _publishing;
    private int _renderedTarget=-1;
    private string? _renderedQuery;
    private sealed record CardQuery(int Target,int User,int Kind,int Sort,string Text,Filters Filters,string Coupon,string Work,bool Join,double Width);
    private sealed record WorkQuery(int Sort,string Text,int Relation,int Format,int Played,bool Favorite,uint? Min,uint? Max);
    private CardQuery? _renderedCardQuery;
    private WorkQuery? _renderedWorkQuery;
    private object? _detailIdentity;
    private int _detailUser=-1;
    private string? _detailQuery;
    private int _detailRelation=-1;
    private bool _cardsComplete, _worksComplete;
    private int _cardScanCount, _workScanCount;
    private bool _editingFilters;
    private int _displayedFilterCount;
    private readonly TextBlock _status = Text("", 15, Muted, role: FontRole.Status);
    private readonly GridView _cards = new() { SelectionMode = ListViewSelectionMode.Single, IsItemClickEnabled = true, IsTabStop = true };
    private readonly Grid _panes = new();
    private readonly Grid _header = new() { ColumnSpacing = 10, RowSpacing = 4 };
    private readonly Border _detailPane = new() { BorderBrush = Edge, Background = CaptionPaper };
    private readonly Border _detailFooter = new() { BorderBrush = Edge, BorderThickness = new Thickness(0,1,0,0), Background = FooterPaper, Padding = new Thickness(12,8,12,8), Visibility = Visibility.Collapsed };
    private readonly Border _searchBand = new() { BorderBrush = Edge, BorderThickness = new Thickness(0,0,0,1), Padding = new Thickness(12,8,12,8) };
    private readonly ComboBox _cardSize = CardDisplaySize.Selector();
    private DetailReturn? _pendingDetailReturn;
    private double? _returnListOffset;
    private Button? _sourceAction;
    private bool _detailExpanded, _quickControlsHidden;
    private double ResultTileWidth => CurrentCardWidth + Math.Max(0, Math.Ceiling(UiFonts.Size(FontRole.ListDetail,13)*6)-CardDisplaySize.SmallWidth);
    private double CurrentCardWidth => CardDisplaySize.Width;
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
        _pendingDetailReturn=_state.PosterReturn; _state.PosterReturn=null;
        _user = PaperSelector("使用者", new[] { "指定なし" }.Concat(inn.Members).ToArray());
        var header = _header;
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new()); header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.RowDefinitions.Add(new() { Height = GridLength.Auto });header.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var backButton=CompactIconButton(Symbol.Back,"戻る",Back); _backPrompt=new(backButton,PadAction.Back);
        Put(header,backButton,0,0);
        var title=Heading("情報屋",22); AlignNavigationTitle(title); Put(header,title,0,1);
        _refresh = Button("情報を再確認",ButtonRole.Standard,async () =>
        {
            if (_editingFilters || _loadingCards || _scanningScenarios) return;
            string? selected=_state.Selected; string? selectedWork=_state.Selections[0];
            _state.Cards = null; _state.Scenarios = null; _state.Works=[]; _state.Incomplete=_state.ScenarioIncomplete=0; _state.CardsComplete = _state.ScenariosComplete = false; _cardsComplete = _worksComplete = false; _art.Clear();
            _cards.ItemsSource = null; _works.ItemsSource = null; _detail.Content=null; _detailIdentity=null; _detailFooter.Visibility=Visibility.Collapsed; _detailActions.Children.Clear(); _empty.Visibility=Visibility.Collapsed;
            _state.Selected=selected; _state.Selections[0]=selectedWork;
            await LoadAsync();
        });
        AutomationProperties.SetName(_refresh,"情報を再確認"); Put(header, _refresh, 0, 3);
        string[] names = ["シナリオ", "カード", "人物"];
        for (int i=0;i<names.Length;i++)
        {
            var item = new SelectorBarItem { Text = names[i], FontFamily = UiFonts.For(FontRole.Tab), FontSize = UiFonts.Size(FontRole.Tab,17), Foreground = Ink };
            AutomationProperties.SetName(item,names[i]); AutomationProperties.SetAutomationId(item,"InformantTarget"+i);
            _targets.Items.Add(item);
        }
        _targets.SelectedItem = _targets.Items[_state.Target];
        _targets.SelectionChanged += (_,_) => { if (!_switchingTarget && !_editingFilters && _targets.SelectedItem is { } item && _targets.Items.IndexOf(item) is int next && next != _state.Target) SwitchTarget(next); };
        Put(header,_targets,0,2);
        var searchRow = new Grid { ColumnSpacing = 6 };
        searchRow.ColumnDefinitions.Add(new()); searchRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });searchRow.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        StyleEntry(_search, 19); AutomationProperties.SetName(_search, "カード名・解説を検索");
        Put(searchRow, _search, 0); Put(searchRow, _filter, 0, 1);
        _clearAll=Button("全解除",ButtonRole.Standard,ClearConditions,accessibleName:"絞り込みを全解除");_clearAll.Visibility=Visibility.Collapsed;Put(searchRow,_clearAll,0,2);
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
        cardControls.ColumnDefinitions.Add(new()); cardControls.ColumnDefinitions.Add(new());
        var levelBox=Stack(2,Text("技能レベル",14,Muted,role:FontRole.Status),_quickLevel);
        _quickLevel.HorizontalAlignment=HorizontalAlignment.Stretch; _quickLevel.MinHeight=44; AutomationProperties.SetName(_quickLevel,"技能レベルの指定");
        _quickEffect.HorizontalAlignment=HorizontalAlignment.Stretch;
        var effectBox=Stack(2,Text("効果",14,Muted,role:FontRole.Status),_quickEffect);
        Put(cardControls,levelBox,0,2); Put(cardControls,effectBox,0,3);

        PadNavigation.Bind(_quickLevel, OpenQuickLevel);
        _appliedConditions.Content=_chips;
        _cardsComplete=_state.CardsComplete && _state.Cards is not null; _worksComplete=_state.ScenariosComplete && _state.Scenarios is not null;
        if (!_cardsComplete) _state.Cards=null;
        if (!_worksComplete) _state.Scenarios=null;
        var sortRow = new Grid { ColumnSpacing = 8 };
        sortRow.ColumnDefinitions.Add(new()); sortRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); sortRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Put(sortRow, _status, 0); Put(sortRow, _cardSize, 0, 1); Put(sortRow, _sort, 0, 2);
        _cardSize.SelectionChanged+=(_,_)=>{ if(_cardSize.SelectedIndex>=0) { CardDisplaySize.Index=_cardSize.SelectedIndex; Refresh(); } };
        _kind.SelectedIndex = _state.Kind; _sort.SelectedIndex = _state.Sort; _user.SelectedIndex = Math.Min(_state.User, _user.Items.Count - 1);
        _search.Text = _applied = _state.Target == 1 ? _state.Query : _state.Queries[_state.Target];
        _relation.SelectedIndex = _state.Relation;
        // The native entrance/reposition animation is distracting when many indexed rows arrive.
        _cards.ItemContainerTransitions=new TransitionCollection(); _works.ItemContainerTransitions=new TransitionCollection();
        AutomationProperties.SetName(_cards, "収録カード一覧");
        AutomationProperties.SetName(_detail,"情報の詳細"); AutomationProperties.SetAutomationId(_detail,"InformantDetail");
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _status.TextWrapping=TextWrapping.NoWrap;_status.TextTrimming=TextTrimming.CharacterEllipsis;_status.VerticalAlignment=VerticalAlignment.Center;
        _cards.ItemTemplate = (DataTemplate)XamlReader.Load("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ContentPresenter/>
            </DataTemplate>
            """);
        _cards.ContainerContentChanging += (_, args) =>
        {
            if (args.InRecycleQueue) return;
            var card = (Card)args.Item;
            var presenter=(ContentPresenter)args.ItemContainer.ContentTemplateRoot;
            double width=CurrentCardWidth;
            if(presenter.Content is StackPanel { Tag: ValueTuple<Card,int,double> tag }&&ReferenceEquals(tag.Item1,card)&&tag.Item2==_state.User&&tag.Item3==width)return;
            var frame = Face(card, width, result: true);
            var label = Text(card.Work.Name, 13, Ink, role: FontRole.ListDetail);
            double tileWidth=ResultTileWidth;
            label.TextTrimming = TextTrimming.CharacterEllipsis; label.MaxLines = 2; label.Width = tileWidth;
            label.TextAlignment = TextAlignment.Center; label.VerticalAlignment=VerticalAlignment.Top;
            // Reserve two lines even for short work names so every GridView tile has the same height.
            label.LineHeight=Math.Ceiling(label.FontSize*1.45); label.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
            label.Height=label.LineHeight*2;
            frame.HorizontalAlignment=HorizontalAlignment.Center;
            var tile = new StackPanel { Tag=(card,_state.User,width), Width=tileWidth, Spacing=4, Margin=new Thickness(4), Children={frame} };
            string comparison=ListComparison(card,_state.User);
            if (comparison.Length>0) { var info=Text(comparison,14,Ink,role:FontRole.ListDetail); info.Width=tileWidth; info.TextAlignment=TextAlignment.Center; tile.Children.Add(info); }
            tile.Children.Add(label);
            presenter.Content = tile;
            AutomationProperties.SetName(args.ItemContainer, card.Name + " " + card.Work.Name + " " + card.Caption + " " + comparison);
        };
        _cards.SelectionChanged += (_, _) =>
        {
            if (_state.Target == 0 || _publishing) return;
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
        foreach(var selector in new[]{_kind,_sort,_user,_relation,_quickEffect,_cardSize}) PadNavigation.Register(selector,()=>selector.IsDropDownOpen=true);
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
            var presenter=(ContentPresenter)args.ItemContainer.ContentTemplateRoot;
            if(presenter.Content is StackPanel { Tag: ValueTuple<WorkResult,string,int> tag }&&ReferenceEquals(tag.Item1,result)&&tag.Item2==_applied&&tag.Item3==_state.Relation)return;
            var row=Stack(2,Text(result.Name, 20, Ink), Text(result.Work.Author + "　" + result.Work.Level, 15, Muted, role: FontRole.ListDetail), Text(MatchReason(result), 14, Muted, role: FontRole.ListDetail));
            row.Tag=(result,_applied,_state.Relation);presenter.Content=row;
            AutomationProperties.SetName(args.ItemContainer, result.Name);
        };
        _works.SelectionChanged += (_, _) => { if (_state.Target == 0 && !_publishing) { _state.Selections[0] = (_works.SelectedItem as WorkResult)?.Work.Identity; ShowScenarioDetail(); } };
        _works.ItemClick += (_, args) => { _works.SelectedItem = args.ClickedItem; if (_compact) { _reading = true; ArrangePanes(); } };
        _works.KeyDown += (_,args)=>{ if(args.Key==Windows.System.VirtualKey.Enter && _compact && _works.SelectedItem is WorkResult){_reading=true;ArrangePanes();args.Handled=true;} };
        AutomationProperties.SetName(_works, "シナリオ検索結果");
        _listPanel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _listPanel.RowDefinitions.Add(new());
        _listPanel.Padding=new Thickness(12,8,12,8);
        Put(_listPanel, sortRow, 0); Put(_listPanel, _cards, 1); Put(_listPanel, _works, 1); Put(_listPanel,_empty,1); _empty.Visibility=Visibility.Collapsed;
        _panes.ColumnDefinitions.Add(new()); _panes.ColumnDefinitions.Add(new());
        _detailHost.RowDefinitions.Add(new()); _detailHost.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _detailFooter.Child=_detailActions;Put(_detailHost,_detail,0); Put(_detailHost,_detailFooter,1);
        _detailPane.Child=_detailHost; Put(_panes, _listPanel, 0); Put(_panes, _detailPane, 0, 1);
        _panes.SizeChanged += (_, _) => ArrangePanes();
        var content = new Grid();
        content.RowDefinitions.Add(new() { Height = GridLength.Auto });
        content.RowDefinitions.Add(new() { Height = GridLength.Auto });
        content.RowDefinitions.Add(new());
        Put(content,new Border { Background=PlainSurface, BorderBrush=Edge,BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(12,4,12,4),Child=header },0);
        _searchControls=Stack(6, searchRow, cardControls, _relation, _appliedConditions); _searchBand.Child=_searchControls; Put(content,_searchBand,1); Put(content, _panes, 2);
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
        _user.SelectionChanged += (_, _) => { if (_state.Target==1) UpdateSortChoices(_sort.SelectedIndex); Refresh(); };
        _quickEffect.SelectionChanged += (_,_) => { if (!_syncQuick && _quickEffect.SelectedIndex>=0) { _state.Conditions=_state.Conditions with { Motion=EffectOptions[_quickEffect.SelectedIndex].Key }; Refresh(); } };
        _sort.SelectionChanged += (_, _) => Refresh();
        _relation.SelectionChanged += (_, _) => { if (!_switchingTarget) { _state.Relation = _relation.SelectedIndex; Refresh(); } };
        UpdateTargetControls(); UpdateSortChoices(_state.Target==1?_state.Sort:_state.Sorts[_state.Target]);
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
            if (_state.Cards is null) await LoadAsync(); else if (_state.Target != 1 && _state.Scenarios is null) { Refresh(); await LoadScenariosAsync(); } else Refresh();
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
        if (_editingFilters && action is PadAction.Previous or PadAction.Next or PadAction.Search or PadAction.ToggleCamp) return;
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
            int columns = Math.Max(1, (int)(_cards.ActualWidth / (ResultTileWidth+16)));
            int delta = action switch { PadAction.Left => -1, PadAction.Right => 1, PadAction.Up => -columns, _ => columns };
            _cards.SelectedIndex = Math.Clamp(_cards.SelectedIndex + delta, 0, _cards.Items.Count - 1);
            _cards.ScrollIntoView(_cards.SelectedItem);
            if (_cards.ContainerFromIndex(_cards.SelectedIndex) is Control item) item.Focus(FocusState.Programmatic);
            return;
        }
        if (action == PadAction.Accept && (PadNavigation.Within(FocusManager.GetFocusedElement(root) as DependencyObject,_cards) || PadNavigation.Within(FocusManager.GetFocusedElement(root) as DependencyObject,_works)))
        { _reading = true; ArrangePanes(); return; }
        PadNavigation.Route(action, root, this, PadNavigation.Candidates(this), preferred:_state.Target==0?_works:_cards);
    }

    internal void Back()
    {
        if (_editingFilters) { _editingFilters = false; _reading = false; if (_state.Target == 0) ShowScenarioDetail(); else ShowDetail(); ArrangePanes(); _filter.Focus(FocusState.Programmatic); return; }
        if (_compact && _reading)
        {
            _reading = false; ArrangePanes();
            var offset=_returnListOffset; _returnListOffset=null;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>
            {
                if(_life.IsCancellationRequested)return;
                RestoreListFocus();
                if(offset is double value) CurrentList.FindDescendant<ScrollViewer>()?.ChangeView(null,value,null,true);
            });
        }
        else if(_state.Target==0&&_state.Reaction is { } route)
        {
            _state.Selections[1]=route.CardSelection;
            if(route.CardSelection is { } identity)
                _pendingDetailReturn=new(1,identity,route.DetailOffset,route.ListOffset,route.Code);
            SwitchTarget(1);
        }
        else _back();
    }

    private void RootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => ArrangePanes();

    private void ArrangePanes()
    {
        bool wasHidden=_quickControlsHidden;
        _compact = Math.Min(_panes.ActualWidth, XamlRoot?.Size.Width ?? double.PositiveInfinity) < 800;
        // Measure the whole viewport, not the remaining pane: collapsing a row must not cause it to reappear.
        double height=Math.Min(ActualHeight>0?ActualHeight:double.PositiveInfinity,XamlRoot?.Size.Height??double.PositiveInfinity);
        double shortHeight=560+6*Math.Max(0,UiFonts.Size(FontRole.Body,19)-19);
        _quickControlsHidden=_compact||height<shortHeight;
        _cardControls.Visibility=_state.Target==1&&!_quickControlsHidden?Visibility.Visible:Visibility.Collapsed;
        if(wasHidden!=_quickControlsHidden) UpdateChips();
        _panes.ColumnDefinitions[1].Width = _compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        Grid.SetColumn(_detailPane, _compact ? 0 : 1);
        _detailPane.BorderThickness=_compact?new Thickness(0):new Thickness(1,0,0,0);
        Grid.SetRow(_targets,_compact?1:0); Grid.SetColumn(_targets,_compact?0:2); Grid.SetColumnSpan(_targets,_compact?4:1);
        _searchBand.Visibility = _compact && (_editingFilters || _reading) ? Visibility.Collapsed : Visibility.Visible;
        _targets.Visibility = _compact && (_editingFilters || _reading) ? Visibility.Collapsed : Visibility.Visible;
        _cardSize.Visibility=_state.Target==0?Visibility.Collapsed:Visibility.Visible;
        // The same header action style as the scenario board; collapse to the glyph when space is limited.
        bool labelShown=Math.Min(_panes.ActualWidth,XamlRoot?.Size.Width??double.PositiveInfinity)>=1080;
        if(_refreshLabelShown!=labelShown)
        {
            _refreshLabelShown=labelShown;
            _refresh.Width=labelShown?double.NaN:IconSize;_refresh.MinWidth=IconSize;
            _refresh.Padding=labelShown?new Thickness(10,6,10,6):new Thickness(0);
            if(labelShown)SetHeaderActionContent(_refresh,Symbol.Refresh,"情報を再確認");
            else _refresh.Content=ActionGlyph(Symbol.Refresh);
        }
        _targets.IsEnabled = !_editingFilters;
        _refresh.IsEnabled = !_editingFilters && !_loadingCards && !_scanningScenarios;
        _filter.IsEnabled = _clearAll.IsEnabled = !_editingFilters; _searchControls.IsHitTestVisible = !_editingFilters; _listPanel.IsHitTestVisible = !_editingFilters;
        foreach(var control in new Control[]{_search,_kind,_user,_sort,_relation,_quickEffect,_cardSize,_cards,_works}) control.IsEnabled = !_editingFilters;
        _quickLevel.IsEnabled=!_editingFilters && _kind.SelectedIndex is 0 or 1;
        foreach(var chip in _chips.Children.OfType<Button>()) chip.IsEnabled=!_editingFilters;
        foreach(var button in _empty.Children.OfType<Button>()) button.IsEnabled=!_editingFilters;
        _listPanel.Visibility = _compact && (_reading || _editingFilters) ? Visibility.Collapsed : Visibility.Visible;
        _detailPane.Visibility = !_compact || _reading || _editingFilters ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task<ScenarioView[]> ReadCatalogAsync(EngineConnection engine, string root, CancellationToken token, Func<ScenarioView,Task> firstValidated)
    {
        bool incremental = engine.Supports("scenario_scan_begin");
        var args = EngineClient.WithEdit(new() { ["command"] = incremental ? "scenario_scan_begin" : "list",
            ["directory"] = root, ["inn_path"] = _innPath }, _editId);
        var reply = await engine.RequestAsync(args, token, TimeSpan.FromMinutes(3));
        var pending=EngineClient.ReadScenarioRows(reply["scenarios"]).DistinctBy(w=>w.Identity).ToDictionary(w=>w.Identity);
        if (!incremental) return pending.Values.ToArray();
        ulong id=reply["scan_id"]!.GetValue<ulong>();
        bool published=false;
        try
        {
            while (reply["complete"]?.GetValue<bool>() != true)
            {
                await Task.Delay(100,token);
                reply=await engine.RequestAsync(new(){["command"]="scenario_scan_poll",["scan_id"]=id},token);
                var verified=EngineClient.ReadScenarioRows(reply["upsert"]).ToArray();
                foreach(var row in verified) pending[row.Identity]=row;
                foreach(var row in reply["remove"]!.AsArray())
                {
                    if(row is not null)pending.Remove(ScenarioView.IdentityFor(row["path"]!.GetValue<string>(),row["archive_member"]?.GetValue<string>()));
                }
                // Warm rows returned by begin may be stale. Only a verified upsert
                // may yield a preview before the catalogue scan completes.
                if(!published && verified.FirstOrDefault(w=>!w.Unreadable && w.RequirementsMet==true && pending.ContainsKey(w.Identity)) is { } first)
                {
                    published=true; await firstValidated(first);
                }
                if(!published) _status.Text=$"作品を確認しています… {reply["processed"]?.GetValue<int>() ?? 0}件";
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

    private async Task<(Card[] Cards,bool Partial)> ReadCardsAsync(EngineConnection engine,ScenarioView work,CancellationToken token)
    {
        var data = await engine.RequestAsync(EngineClient.WithEdit(EngineClient.WithScenario(new() { ["command"] = "scenario_card_definitions", ["inn_path"] = _innPath }, work), _editId), token);
        return await Task.Run(()=>{
            var cards=new List<Card>();
            bool partial=data["partial"]?.GetValue<bool>()==true;
            foreach (var row in data["cards"]!.AsArray().Concat(data["people"]?.AsArray() ?? new JsonArray()))
            {
                if(row is null)continue;
                cards.Add(new(work,row["id"]!.GetValue<string>(),row["kind"]!.GetValue<string>(),
                    row["name"]!.GetValue<string>(),row["description"]!.GetValue<string>(),row["level"]!.GetValue<int>(),
                    row["keycodes"]?.Deserialize<string[]>()??[],row["effect"]?.DeepClone(),row["max_uses"]?.GetValue<uint>(),row["members"]?.DeepClone() as JsonArray,
                    row["coupons"]?.Deserialize<string[]>(),row["owned"]?.GetValue<bool>()==true,row["cast_id"]?.GetValue<int>()));
                if(cards.Count>=250_000){partial=true;break;}
            }
            return (cards.ToArray(),partial);
        },token);
    }

    private static async Task<(WorkResult Work,bool Partial)> ReadWorkAsync(EngineConnection engine,ScenarioView work,ScenarioLibrary library,CancellationToken token)
    {
        var result=await engine.RequestAsync(EngineClient.WithScenario(new(){["command"]="scenario_search_terms"},work),token);
        return (new(work,result["fields"]?.Deserialize<Dictionary<string,string>>()??[],result["relations"]?.Deserialize<Dictionary<string,string>>()??[],library.Get(work)),result["partial"]?.GetValue<bool>()==true);
    }

    private async Task LoadAsync()
    {
        var token = _life.Token;
        _loadingCards = true; _cardsComplete=false; _state.Works=[]; _state.Incomplete=0; _state.ScenarioIncomplete=0; ArrangePanes();
        _status.Text = "情報を集めています…";
        try
        {
            await using var engine = await EngineConnection.StartAsync(token);
            if (!engine.Supports("scenario_card_definitions"))
            { _status.Text = "対応するエンジンが必要です。従来の作品内検索をご利用ください。"; return; }
            var root = DataFolders.Current.Scenarios;
            ScenarioView? earlyWork=null; Card[] earlyCards=[]; bool earlyPartial=false;
            WorkResult? earlyTerms=null; bool earlyTermsPartial=false;
            var works = await ReadCatalogAsync(engine, root, token,async first=>
            {
                earlyWork=first;
                try
                {
                    (earlyCards,earlyPartial)=await ReadCardsAsync(engine, first, token);
                    _state.Cards=earlyCards;_state.Incomplete=earlyPartial?1:0;_cardScanCount=1;
                    if(_state.Target!=0)Refresh();
                }
                catch(EngineFailure){earlyWork=null;}
                // A scenario search may also be the initial target. Do not wait for
                // the remaining catalogue entries before publishing a proven work.
                try
                {
                    ScenarioLibrary library;try{library=ScenarioLibrary.Load();}catch(Exception e) when(e is IOException or JsonException or UnauthorizedAccessException){library=new();}
                    (earlyTerms,earlyTermsPartial)=await ReadWorkAsync(engine,first,library,token);
                    _state.Scenarios=[earlyTerms];_state.ScenarioIncomplete=earlyTermsPartial?1:0;_workScanCount=1;
                    if(_state.Target==0||_state.Target==2)Refresh();
                }
                catch(EngineFailure){}
            });
            var visible = works.Where(w => !w.Unreadable && w.RequirementsMet == true).DistinctBy(w => w.Identity).ToArray();
            works = visible;
            _state.Works = works;
            bool keepEarly=earlyWork is not null && works.Contains(earlyWork);
            _state.Cards=keepEarly?earlyCards:[];
            _state.Incomplete=keepEarly&&earlyPartial?1:0;
            _state.Scenarios=earlyTerms is not null&&works.Contains(earlyTerms.Work)?[earlyTerms]:null;
            _state.ScenarioIncomplete=_state.Scenarios is not null&&earlyTermsPartial?1:0;
            if (_state.Target!=1) _=LoadScenariosAsync();
            var publish=System.Diagnostics.Stopwatch.StartNew();
            var cards = new List<Card>(_state.Cards);
            int incomplete = _state.Incomplete;
            for (int i = 0; i < works.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var work = works[i];

                if(!keepEarly || work!=earlyWork) try
                {
                    var (definitions, partial)=await ReadCardsAsync(engine,work,token);
                    if(partial) incomplete++;
                    int room=250_000-cards.Count;
                    cards.AddRange(definitions.Take(room));
                    if(definitions.Length>room) incomplete+=works.Length-i;
                }
                catch (EngineFailure) { incomplete++; }
                if (cards.Count >= 250_000) break;
                _cardScanCount=i+1;
                if (i==0 || publish.ElapsedMilliseconds>=800) {
                    _state.Cards=cards.ToArray(); _state.Incomplete=incomplete; if(_state.Target!=0) Refresh();
                    publish.Restart();
                }
            }
            token.ThrowIfCancellationRequested();
            _state.Cards = cards.ToArray(); _state.Incomplete = incomplete; _state.CardsComplete=_cardsComplete=true;
            Refresh();
            if (_state.Target != 1 && !_scanningScenarios && !_worksComplete) await LoadScenariosAsync();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { if (!token.IsCancellationRequested) _status.Text = "情報屋の調査を中断しました。" + ErrorMessages.Describe(error); }
        finally { _loadingCards = false; if(!token.IsCancellationRequested) ArrangePanes(); }
    }

    private async void Refresh()
    {
        if (_switchingTarget) return;
        if (_state.Target == 0) { RefreshScenarios(); return; }
        string? selected = _state.Selected;
        _state.Queries[_state.Target] = _applied; _state.Sorts[_state.Target] = _sort.SelectedIndex;
        if (_state.Target == 1) _state.Query = _applied;
        _state.Kind = _kind.SelectedIndex; _state.User = _user.SelectedIndex; if (_state.Target == 1) _state.Sort = _sort.SelectedIndex;
        int generation=++_refreshGeneration;
        int target=_state.Target, user=_state.User, sort=_sort.SelectedIndex;
        var conditions=_state.Conditions;
        string coupon=_state.PersonCoupon, personWork=_state.PersonWork;
        bool join=_state.PersonJoin;
        var joinWorks=_state.Scenarios;
        var viewKey=new CardQuery(target,user,_state.Kind,sort,_applied,conditions,coupon,personWork,join,CurrentCardWidth);
        UpdateChips();
        int conditionCount = _state.Target == 2 ? (_state.PersonCoupon.Length > 0 ? 1 : 0) + (_state.PersonWork.Length > 0 ? 1 : 0) + (_state.PersonJoin ? 1 : 0) : _state.Conditions.Count+(_kind.SelectedIndex>0?1:0)+(_user.SelectedIndex>0?1:0);
        UpdateFilterPrompt(conditionCount);
        if (_state.Cards is not { } cards) return;
        var words = _applied.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string? kind = _state.Kind switch { 1 => "skill", 2 => "item", 3 => "beast", _ => null };
        var rows = await Task.Run(() => {
        var matching = cards.Where(c => (target == 2 ?
            c.Kind == "person" && (coupon.Length == 0 || c.Coupons?.Contains(coupon, StringComparer.Ordinal) == true) &&
                (personWork.Length == 0 || c.Work.Name.Contains(personWork, StringComparison.CurrentCultureIgnoreCase)) && (!join || HasJoin(c,joinWorks))
            : c.Kind != "person" && (kind is null || c.Kind == kind) && conditions.Matches(c)) &&
            words.All(w => c.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase) ||
                c.Description.Contains(w, StringComparison.CurrentCultureIgnoreCase)));
        var sorted = sort switch {
            1 => matching.OrderBy(c => c.Kind is "skill" or "person" ? c.Level : int.MaxValue).ThenBy(c => c.Name),
            2 => matching.OrderBy(c => c.Work.Name).ThenBy(c => c.Name),
            3 => matching.OrderByDescending(c => c.Aptitude(user - 1) ?? int.MinValue).ThenBy(c => c.Name),
            _ => matching.OrderBy(c => c.Name).ThenBy(c => c.Work.Name)
        };
        return sorted.ToArray(); });
        if (_life.IsCancellationRequested || generation!=_refreshGeneration || _state.Target!=target) return;
        selected=_state.Selected ?? selected;
        // A reset of ItemsSource regenerates all realized card containers and their
        // asynchronous artwork. While indexing, preserve the same collection and
        // append newly discovered matches. The requested order is finalized once.
        bool scanning=!_cardsComplete || target==2 && join && !_worksComplete;
        var displayed=_cards.ItemsSource as ObservableCollection<Card>;
        var beforeSelection=_cards.SelectedItem;
        bool sameQuery=_renderedCardQuery==viewKey && _renderedTarget==target;
        bool sameRows=sameQuery && displayed is not null && displayed.SequenceEqual(rows);
        bool appended=false;
        if(scanning && sameQuery && displayed is not null)
        {
            var incoming=rows.ToDictionary(c=>c.Identity,StringComparer.Ordinal);
            if(displayed.All(c=>incoming.TryGetValue(c.Identity,out var found)&&ReferenceEquals(c,found)))
            {
                var seen=displayed.Select(c=>c.Identity).ToHashSet(StringComparer.Ordinal);
                _publishing=true;
                try
                {
                    foreach(var row in rows)if(seen.Add(row.Identity))displayed.Add(row);
                    if(selected is not null&&incoming.TryGetValue(selected,out var desired)&&!ReferenceEquals(_cards.SelectedItem,desired))
                    { _cards.SelectedItem=desired;_cards.ScrollIntoView(desired); }
                    else if(_cards.SelectedItem is null)_cards.SelectedItem=displayed.FirstOrDefault();
                }
                finally{_publishing=false;}
                appended=true;
            }
        }
        if(!sameRows&&!appended) {
            bool sameSearch=_renderedTarget==target && _renderedQuery==_applied;
            var scroll=_cards.FindDescendant<ScrollViewer>(); double? offset=sameSearch?scroll?.VerticalOffset:null;
            bool focused=XamlRoot is { } root && PadNavigation.Within(FocusManager.GetFocusedElement(root) as DependencyObject,_cards);
            _publishing=true;
            try { _cards.ItemsSource=new ObservableCollection<Card>(rows); _cards.SelectedItem=rows.FirstOrDefault(c=>c.Identity==selected)??rows.FirstOrDefault(); }
            finally { _publishing=false; }
            if(offset is double value && sameSearch && !sameQuery)scroll?.ChangeView(null,value,null,true);
            else if(_cards.SelectedItem is Card current)_cards.ScrollIntoView(current);
            if(focused&&!_editingFilters) RestoreListFocus();
        }
        if(_cards.SelectedItem is Card picked && (_cardsComplete || selected is null || rows.Any(c=>c.Identity==selected))) { _state.Selected=picked.Identity; _state.Selections[target]=picked.Identity; }
        else if(_cardsComplete) { _state.Selected=null; _state.Selections[target]=null; }
        if(!ReferenceEquals(beforeSelection,_cards.SelectedItem) || !sameRows&&!appended)
            foreach(var pair in _realized.ToArray()) { if(pair.Value.TryGetTarget(out var face)) face.SetState(selected:ReferenceEquals(pair.Key,_cards.SelectedItem)); else _realized.Remove(pair.Key); }
        _renderedCardQuery=viewKey; _renderedTarget=target;_renderedQuery=_applied;
        if (_reading && _cards.SelectedItem is null) { _reading = false; ArrangePanes(); }
        ShowEmpty(rows.Length, !_cardsComplete || target==2 && join && !_worksComplete);
        _status.Text = (!_cardsComplete ? (_state.Works.Length==0?"調査中（作品一覧を確認中）：":$"調査中 {_cardScanCount}/{_state.Works.Length}："): "") + $"{rows.Length}{(_state.Target == 2 ? "人" : "枚")}" + (_state.Target == 2 && _state.PersonJoin && _state.Scenarios is null ? "（加入の記述を調査中）" : "") + (_state.Incomplete == 0 ? "" : $"（{_state.Incomplete}作品に未解析部分あり）")+(scanning?"（仮順）":"");
        if(!scanning && _pendingDetailReturn is { } pending && pending.Target==target && !rows.Any(c=>c.Identity==pending.Identity))_pendingDetailReturn=null;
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

    private static string CardTraits(Card card)
    {
        var labels = new[] { "器用度", "敏捷度", "知力", "筋力", "生命力", "精神力" };
        int physical = card.Effect?["physical"]?.GetValue<int>() ?? -1;
        string abilities = physical >= 0 && physical < labels.Length ? "身体的特徴：" + labels[physical] : "身体的特徴：不明";
        int mental = card.Effect?["mental"]?.GetValue<int>() ?? 0;
        var mentalLabels = new[] { "", "好戦性", "社交性", "勇猛性", "慎重性", "狡猾性" };
        var negativeLabels = new[] { "", "平和性", "内向性", "臆病性", "大胆性", "正直性" };
        if (mental != 0 && mental > -mentalLabels.Length && mental < mentalLabels.Length)
            abilities += "　精神的特徴：" + (mental < 0 ? negativeLabels[-mental] : mentalLabels[mental]);
        return abilities;
    }

    private void SetFilterActions(StackPanel stack)
    {
        _detailIdentity=null; // editor replaces the selected result's detail
        _detailFooter.Visibility=Visibility.Visible;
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

    private void EditFilters(Filters draft,bool clear=false)
    {
        _editingFilters = true;
        var kind=PaperSelector("カードの種類（絞り込み）",["すべて","技能","アイテム","召喚獣"]);kind.SelectedIndex=clear?0:Math.Max(0,_kind.SelectedIndex);
        var user=PaperSelector("使用者（絞り込み）",(_user.ItemsSource as IEnumerable<string>??_user.Items.Cast<string>()).ToArray());user.SelectedIndex=clear?0:Math.Max(0,_user.SelectedIndex);
        var min = new CenteredEntry { Text = draft.Min?.ToString() ?? "", PlaceholderText = "下限" };
        var max = new CenteredEntry { Text = draft.Max?.ToString() ?? "", PlaceholderText = "上限" };
        var keycode = new CenteredEntry { Text = draft.Keycode, PlaceholderText = "完全一致" };
        var work = new CenteredEntry { Text = draft.Work, PlaceholderText = "収録作品名" };
        foreach (var entry in new[] { min, max, keycode, work }) StyleEntry(entry, 18);
        AutomationProperties.SetName(min, "技能レベルの下限"); AutomationProperties.SetName(max, "技能レベルの上限");
        void LevelEnabled(){min.IsEnabled=max.IsEnabled=kind.SelectedIndex is 0 or 1;}
        kind.SelectionChanged+=(_,_)=>LevelEnabled();LevelEnabled();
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
            var lo = min.IsEnabled?Read(min.Text):null; var hi = max.IsEnabled?Read(max.Text):null;
            if (min.IsEnabled && ((!string.IsNullOrWhiteSpace(min.Text) && lo is null) || (!string.IsNullOrWhiteSpace(max.Text) && hi is null) ||
                lo.HasValue && hi.HasValue && lo > hi)) { error.Text = "レベルの範囲を確認してください。"; return; }
            int m = mental.SelectedIndex <= 5 ? mental.SelectedIndex : 5 - mental.SelectedIndex;
            _switchingTarget=true;
            try { _kind.SelectedIndex=kind.SelectedIndex;_user.SelectedIndex=user.SelectedIndex;UpdateSortChoices(_sort.SelectedIndex); }
            finally{_switchingTarget=false;}
            _state.Conditions = new(lo, hi, physical.SelectedIndex - 1, m, keycode.Text.Trim(), work.Text.Trim(),
                effects[Math.Max(0, effect.SelectedIndex)].Item2, target.SelectedIndex - 1, all.IsChecked == true, owned.IsChecked == true);
            _editingFilters = false; _reading = false; ArrangePanes(); Refresh();
        });
        var stack = Stack(10, Heading("絞り込み",24),
            FilterGroup("基本条件",Text("技能レベル",17),LevelRange(min,max),FilterPair("種類",kind,"使用者",user)),
            FilterGroup("適性",FilterPair("身体的特徴",physical,"精神的特徴",mental)),
            FilterGroup("効果",FilterPair("効果",effect,"対象",target),all),
            FilterGroup("その他",FilterPair("キーコード",keycode,"収録作品",work),owned),error,apply,
            Button("すべて解除",ButtonRole.Standard,()=>EditFilters(new(),true)),
            Button("キャンセル",ButtonRole.Standard,Back));
        stack.Padding = new Thickness(12);
        SetFilterActions(stack); _detail.Content = stack; ArrangePanes();
    }

    private void UpdateTargetControls()
    {
        if(_targets.SelectedItem != _targets.Items[_state.Target]) _targets.SelectedItem=_targets.Items[_state.Target];
        _cardControls.Visibility = _state.Target == 1 && !_quickControlsHidden ? Visibility.Visible : Visibility.Collapsed;
        _relation.Visibility = _state.Target == 0 ? Visibility.Visible : Visibility.Collapsed;
        _works.Visibility = _state.Target == 0 ? Visibility.Visible : Visibility.Collapsed;
        _cards.Visibility = _state.Target == 0 ? Visibility.Collapsed : Visibility.Visible;
        string hint = _state.Target switch { 0 => "作品名・作者・タグ・作品内を検索", 2 => "人物名・解説を検索", _ => "カード名・解説を検索" };
        _search.PlaceholderText = hint; AutomationProperties.SetName(_search, hint);
    }

    private void SwitchTarget(int next)
    {
        if (_editingFilters || next==_state.Target) return;
        _switchingTarget = true; ++_refreshGeneration;
        _timer.Stop(); _composing = false;
        _state.Queries[_state.Target] = _search.Text;
        if (_state.Target == 1) _state.Query = _search.Text;
        if (_state.Target != 0) _state.Selections[_state.Target] = _state.Selected;
        _state.Sorts[_state.Target] = _sort.SelectedIndex;
        if(_state.Target==0 && _state.Reaction is { } route)
        {
            _state.Queries[0]=route.Query; _state.Selections[0]=route.Selection; _state.Sorts[0]=route.Sort;
            _state.Relation=route.Relation; _relation.SelectedIndex=route.Relation;
            _state.ScenarioMin=route.Min;_state.ScenarioMax=route.Max;_state.ScenarioFormat=route.Format;
            _state.ScenarioPlayed=route.Played;_state.ScenarioFavorite=route.Favorite;_state.Reaction=null;
        }
        if(_pendingDetailReturn is { } pending && pending.Target!=next)_pendingDetailReturn=null;
        _returnListOffset=null;
        _state.Target = next; _reading = _editingFilters = false; _empty.Visibility=Visibility.Collapsed;
        _state.Selected = _state.Selections[next]; _search.Text = _applied = _state.Queries[next]; _timer.Stop();
        _publishing=true; try { if(next==0)_works.ItemsSource=null; else _cards.ItemsSource=null; } finally {_publishing=false;}
        _detail.Content=null; _detailIdentity=null; _detailFooter.Visibility=Visibility.Collapsed; _detailActions.Children.Clear(); _status.Text="検索中…";
        UpdateSortChoices(_state.Sorts[next]);
        UpdateTargetControls(); ArrangePanes();
        _switchingTarget = false;
        if (next != 1 && _state.Works.Length>0 && !_worksComplete) _ = LoadScenariosAsync();
        Refresh();
    }

    private async Task LoadScenariosAsync()
    {
        if (_scanningScenarios || _worksComplete) return;
        _scanningScenarios = true; ArrangePanes();
        var token = _life.Token;
        try
        {
            await using var engine = await EngineConnection.StartAsync(token);
            ScenarioLibrary library;
            try { library = ScenarioLibrary.Load(); } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { library = new(); }
            var rows = new List<WorkResult>(_state.Scenarios??[]); var publish=System.Diagnostics.Stopwatch.StartNew();
            var already=rows.Select(r=>r.Work.Identity).ToHashSet();
            int incomplete = _state.ScenarioIncomplete;
            for (int i = 0; i < _state.Works.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var work = _state.Works[i];

                if(!already.Contains(work.Identity)) try
                {
                    var (result,partial)=await ReadWorkAsync(engine,work,library,token);
                    rows.Add(result);if(partial)incomplete++;
                }
                catch (EngineFailure) { incomplete++;rows.Add(new(work,[],[],library.Get(work))); }
                _workScanCount=i+1;
                if (i==0 || publish.ElapsedMilliseconds>=800) { _state.Scenarios=rows.ToArray(); _state.ScenarioIncomplete=incomplete; if(_state.Target!=1) Refresh(); publish.Restart(); }
            }
            token.ThrowIfCancellationRequested();
            _state.Scenarios = rows.ToArray(); _state.ScenarioIncomplete = incomplete; _state.ScenariosComplete=_worksComplete=true;
            if (_state.Target == 0) RefreshScenarios(); else if (_state.Target == 2) Refresh();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { if (!token.IsCancellationRequested && _state.Target == 0) _status.Text = "作品の調査を中断しました。" + ErrorMessages.Describe(error); }
        finally { _scanningScenarios = false; if(!token.IsCancellationRequested) ArrangePanes(); }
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

    private static bool ScenarioMatches(WorkResult result, string word, int relationIndex)
    {
        var field = ScenarioFields[Math.Clamp(relationIndex,0,ScenarioFields.Length-1)];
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

    private async void RefreshScenarios()
    {
        _state.Queries[0] = _applied; _state.Sorts[0] = _sort.SelectedIndex; _state.Relation = Math.Max(0,_relation.SelectedIndex);
        var words = ScenarioFields[Math.Clamp(_state.Relation,0,ScenarioFields.Length-1)].Exact
            ? (_applied.Length==0 ? [] : new[]{_applied}) : _applied.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        var format = _state.ScenarioFormat switch { 1=>"Classic", 2=>"NEXT", 3=>"WSN", _=>null };
        UpdateChips();
        if (_state.Scenarios is not { } works) { if (!_loadingCards && !_scanningScenarios && _state.Cards is not null) _=LoadScenariosAsync(); return; }
        int generation=++_refreshGeneration, played=_state.ScenarioPlayed, relation=_state.Relation, sort=_sort.SelectedIndex;
        bool favorite=_state.ScenarioFavorite; uint? minLevel=_state.ScenarioMin,maxLevel=_state.ScenarioMax;
        var viewKey=new WorkQuery(sort,_applied,relation,_state.ScenarioFormat,played,favorite,minLevel,maxLevel);
        var rows=await Task.Run(()=>{
        var query = works.Where(r =>
            (format is null || r.Work.Format == format) && (!favorite || r.Bookmark.Favorite) &&
            (played == 0 || (played == 1) == r.Bookmark.LastPlayed.HasValue) &&
            (!minLevel.HasValue || r.Work.LevelMax is uint max && max >= minLevel) &&
            (!maxLevel.HasValue || r.Work.LevelMin is uint min && min <= maxLevel) &&
            words.All(word=>ScenarioMatches(r,word,relation)));
        return (sort switch {
            1=>query.OrderBy(r=>r.Work.LevelMin ?? uint.MaxValue).ThenBy(r=>r.Name),
            2=>query.OrderByDescending(r=>r.Bookmark.LastPlayed).ThenBy(r=>r.Name),
            _=>query.OrderBy(r=>r.Name)
        }).ToArray(); });
        if (_life.IsCancellationRequested || generation!=_refreshGeneration || _state.Target!=0) return;
        string? saved = _state.Selections[0];
        var displayed=_works.ItemsSource as ObservableCollection<WorkResult>;
        bool sameQuery=_renderedWorkQuery==viewKey&&_renderedTarget==0;
        bool sameRows=sameQuery&&displayed is not null&&displayed.SequenceEqual(rows);
        bool appended=false;
        if(!_worksComplete && sameQuery && displayed is not null)
        {
            var incoming=rows.ToDictionary(r=>r.Work.Identity,StringComparer.Ordinal);
            if(displayed.All(r=>incoming.TryGetValue(r.Work.Identity,out var found)&&ReferenceEquals(r,found)))
            {
                var seen=displayed.Select(r=>r.Work.Identity).ToHashSet(StringComparer.Ordinal);
                _publishing=true;
                try
                {
                    foreach(var row in rows)if(seen.Add(row.Work.Identity))displayed.Add(row);
                    if(saved is not null&&incoming.TryGetValue(saved,out var desired)&&!ReferenceEquals(_works.SelectedItem,desired))
                    { _works.SelectedItem=desired;_works.ScrollIntoView(desired); }
                    else if(_works.SelectedItem is null)_works.SelectedItem=displayed.FirstOrDefault();
                }
                finally{_publishing=false;}
                appended=true;
            }
        }
        if(!sameRows&&!appended) {
            var scroll=_works.FindDescendant<ScrollViewer>(); double? offset=_renderedTarget==0&&_renderedQuery==_applied?scroll?.VerticalOffset:null;
            bool focused=XamlRoot is { } root && PadNavigation.Within(FocusManager.GetFocusedElement(root) as DependencyObject,_works);
            _publishing=true;
            try { _works.ItemsSource=new ObservableCollection<WorkResult>(rows); _works.SelectedItem=rows.FirstOrDefault(r=>r.Work.Identity==saved)??rows.FirstOrDefault(); }
            finally {_publishing=false;}
            if(offset is double value&&!sameQuery)scroll?.ChangeView(null,value,null,true);
            else if(_works.SelectedItem is WorkResult current)_works.ScrollIntoView(current);
            if(focused&&!_editingFilters)RestoreListFocus();
        }
        if(_works.SelectedItem is WorkResult picked && (_worksComplete||saved is null||rows.Any(r=>r.Work.Identity==saved)))_state.Selections[0]=picked.Work.Identity; else if(_worksComplete)_state.Selections[0]=null;
        _renderedWorkQuery=viewKey; _renderedTarget=0;_renderedQuery=_applied;
        ShowEmpty(rows.Length,!_worksComplete);
        _status.Text = (!_worksComplete ? (_state.Works.Length==0?"調査中（作品一覧を確認中）：":$"調査中 {_workScanCount}/{_state.Works.Length}：") : "") + $"{rows.Length}作品" + (_state.ScenarioIncomplete == 0 ? "" : $"（{_state.ScenarioIncomplete}作品に未解析部分あり）")+(!_worksComplete?"（仮順）":"");
        int count = (_state.ScenarioMin.HasValue || _state.ScenarioMax.HasValue ? 1 : 0) + (_state.ScenarioFormat != 0 ? 1 : 0) + (_state.ScenarioPlayed != 0 ? 1 : 0) + (_state.ScenarioFavorite ? 1 : 0);
        UpdateFilterPrompt(count);

        if(_worksComplete && _pendingDetailReturn is { } pending && pending.Target==0 && !rows.Any(r=>r.Work.Identity==pending.Identity))_pendingDetailReturn=null;
        ShowScenarioDetail();
    }

    private void ShowScenarioDetail()
    {
        if (_editingFilters || _state.Target != 0) return;
        if (_works.SelectedItem is not WorkResult result) { _detail.Content = null; _detailIdentity=null; _detailFooter.Visibility=Visibility.Collapsed; return; }
        if(ReferenceEquals(_detailIdentity,result)&&_detailQuery==_applied&&_detailRelation==_state.Relation)return;
        _detailIdentity=result; _detailQuery=_applied;_detailRelation=_state.Relation;_detailExpanded=false;
        var work = result.Work;
        SetSourceAction(work,false);
        var stack = Stack(8, Heading(work.Name, 27), Text(work.Author + "　" + work.Format + "　" + work.Level, 17, Muted),
            Text(work.Description ?? "", 19), Text(MatchReason(result),16));
        stack.Padding = new Thickness(12);
        if (_state.Relation >= 5 && _applied.Length>0)
        {
            string key = ScenarioFields[_state.Relation].Key;
            var field=ScenarioFields[_state.Relation]; string query=_applied;
            var reveal = Button("一致した記述を表示", ButtonRole.Standard);
            void Reveal()
            {
                string text = result.Relations.GetValueOrDefault(key) ?? result.Fields.GetValueOrDefault(key) ??
                    (key == "cards" ? string.Join("\n", new[]{"skill","item","beast"}.Select(t=>result.Fields.GetValueOrDefault(t))) : "");
                reveal.Visibility = Visibility.Collapsed; _detailExpanded=true;
                var matched=MatchingExcerpts(text,query,field.Exact);
                stack.Children.Add(Text(matched.Length==0?"一致箇所はありません。":matched,17));
            }
            reveal.Click += (_, _) => Reveal();
            stack.Children.Add(reveal);
            if(ShouldRestoreExpanded(result.Work.Identity))Reveal();
        }
        _detail.Content = stack; _detail.ChangeView(null,0,null,true);
        RestoreDetailReturn(result.Work.Identity);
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
        var stack = Stack(10, Heading("絞り込み",24),FilterGroup("対象レベル",LevelRange(min,max)),
            FilterGroup("作品の条件",FilterPair("形式",format,"プレイ状況",played),favorite),error, Button("適用",ButtonRole.Primary,()=>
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

    private bool HasJoin(Card card) => HasJoin(card,_state.Scenarios);
    private static bool HasJoin(Card card, WorkResult[]? works) => card.CastId is int id && works is not null &&
        works.FirstOrDefault(w=>w.Work.Identity == card.Work.Identity)?.Relations.GetValueOrDefault("join_cast_id")?.Split('\n').Contains(id.ToString()) == true;

    private void EditPersonFilters(bool clear = false)
    {
        _editingFilters=true;
        var coupon=new CenteredEntry { Text=clear ? "" : _state.PersonCoupon };
        var work=new CenteredEntry { Text=clear ? "" : _state.PersonWork };
        StyleEntry(coupon,18); StyleEntry(work,18);
        AutomationProperties.SetName(coupon,"所持称号"); AutomationProperties.SetName(work,"登場作品");
        var joining = new CheckBox { Content="加入の記述あり", IsChecked=!clear && _state.PersonJoin };
        var stack=Stack(10,Heading("絞り込み",24),FilterGroup("人物の条件",Text("所持称号（完全一致）",17),coupon,Text("登場作品",17),work,joining),
            Button("適用",ButtonRole.Primary,()=>{_state.PersonCoupon=coupon.Text.Trim();_state.PersonWork=work.Text.Trim();_state.PersonJoin=joining.IsChecked==true;_editingFilters=false;_reading=false;ArrangePanes();Refresh();}),
            Button("すべて解除",ButtonRole.Standard,()=>EditPersonFilters(true)), Button("キャンセル",ButtonRole.Standard,Back));
        stack.Padding=new Thickness(12);SetFilterActions(stack);_detail.Content=stack;ArrangePanes();
    }


    private static string MotionLabel(string key) => key switch { "heal"=>"回復", "damage"=>"ダメージ", "absorb"=>"吸収", "restore_skills"=>"技能回復",
            "enhance"=>"能力変化", "poison"=>"毒", "paralysis"=>"麻痺", "mentality"=>"精神状態変化", "summon"=>"召喚", "condition"=>"状態変化",
            "vanish_target"=>"消去", "dismiss_summons"=>"召喚獣消去", "deal_card"=>"カード配布", "discard_hand"=>"手札破棄", "cancel_action"=>"行動取消",
            "lose_skills"=>"技能使用回数減少", "bind"=>"束縛","silence"=>"沈黙","face_up"=>"暴露","antimagic"=>"魔法無効化", _=>"その他" };

    private static string MotionText(Card card)
    {
        if (card.Effect?["motions"] is not JsonArray motions || motions.Count == 0) return "未設定・未解析";
        return string.Join("、", motions.Select(m=>MotionLabel(m?["kind"]?.GetValue<string>() ?? "")).Distinct());
    }

    private Grid DetailHeader(Card card)
    {
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new());
        Put(row, Face(card,108),0);
        string type=card.Kind switch {"skill"=>"技能カード","item"=>"アイテムカード","person"=>"キャラクターカード",_=>"召喚獣カード"};
        var info=Stack(4,Heading(card.Name,25),Text(type+(card.Kind is "skill" or "person"?$"　Lv.{card.Level}":""),17,Muted));
        if(card.Kind!="person")
        {
            var comparison=ListComparison(card,_state.User);
            if(comparison.Length>0)info.Children.Add(Text(comparison.Replace("\n","　"),17));
            else if(card.Limit(-1) is uint limit)info.Children.Add(Text($"最大 {limit}回",17));
            info.Children.Add(Text(CardTraits(card).Replace("身体的特徴：","").Replace("精神的特徴：",""),16,Muted));
        }
        info.VerticalAlignment=VerticalAlignment.Center;Put(row,info,0,1);return row;
    }

    private void ShowDetail()
    {
        if (_editingFilters || _state.Target == 0) return;
        if (_cards.SelectedItem is not Card card) { _detail.Content = null; _detailIdentity=null; _detailFooter.Visibility=Visibility.Collapsed; return; }
        if(ReferenceEquals(_detailIdentity,card)&&_detailUser==_state.User)return;
        _detailIdentity=card; _detailUser=_state.User; _detailExpanded=false; SetSourceAction(card.Work,true);
        if (card.Kind == "person")
        {
            var content = Stack(8, DetailHeader(card),Text(card.Description,19),
                Text("登場人物の定義です。加入できるとは限りません。", 15, Muted));
            var reveal = Button("所持称号・加入の記述を表示", ButtonRole.Standard);
            void Reveal()
            {
                reveal.Visibility = Visibility.Collapsed; _detailExpanded=true;
                content.Children.Add(Text(string.Join("、", card.Coupons ?? []) + "\n" + (HasJoin(card) ? "加入命令の記述があります（加入可能とは限りません）。" : "加入の可否は未確認です。"), 17));
            }
            reveal.Click += (_, _) => Reveal();
            content.Children.Add(reveal);
            if(ShouldRestoreExpanded(card.Identity))Reveal();
            content.Padding = new Thickness(12); _detail.Content = content; _detail.ChangeView(null,0,null,true);
            RestoreDetailReturn(card.Identity); return;
        }
        var head = DetailHeader(card);
        var body=Stack(10,head,Text(card.Description,19),FilterGroup("効果・対象",Text(EffectDetails(card),16)));
        Button? reactionButton=null;
        if(card.Keycodes.Length>0)
        {
            var codes=new CommunityToolkit.WinUI.Controls.WrapPanel { HorizontalSpacing=6,VerticalSpacing=6 };
            foreach(var code in card.Keycodes.Distinct(StringComparer.Ordinal))
            {
                var button=Button(code,ButtonRole.Standard,()=>SearchReaction(code),accessibleName:code+"：反応する作品を探す");
                button.HorizontalAlignment=HorizontalAlignment.Left; codes.Children.Add(button);
                if(_pendingDetailReturn?.ReactionCode==code)reactionButton=button;
            }
            body.Children.Add(FilterGroup("キーコード",Text("選択すると反応する作品を検索します。",14,Muted),codes));
        }
        body.Children.Add(Text(card.Owned?"所有済み（出典・定義一致）":"収録されているカードです。入手できるとは限りません。",15,Muted));
        body.Padding=new Thickness(12);_detail.Content=body;_detail.ChangeView(null,0,null,true);
        RestoreDetailReturn(card.Identity,reactionButton);
    }

    private ListViewBase CurrentList => _state.Target==0?_works:_cards;
    private double? ListOffset => CurrentList.FindDescendant<ScrollViewer>()?.VerticalOffset;
    private string? SelectedIdentity => _state.Target==0?(_works.SelectedItem as WorkResult)?.Work.Identity:(_cards.SelectedItem as Card)?.Identity;
    private bool ShouldRestoreExpanded(string identity) =>
        _pendingDetailReturn is { Expanded:true } pending && pending.Target==_state.Target && pending.Identity==identity;

    private void RestoreDetailReturn(string identity, Button? reactionButton=null)
    {
        if(_pendingDetailReturn is not { } pending || pending.Target!=_state.Target || pending.Identity!=identity)return;
        _pendingDetailReturn=null;
        _reading=_compact; ArrangePanes();
        _returnListOffset=_compact?pending.ListOffset:null;
        var focus=reactionButton??_sourceAction;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>
        {
            if(_life.IsCancellationRequested || _editingFilters || _state.Target!=pending.Target || SelectedIdentity!=identity)return;
            _detail.UpdateLayout();
            focus?.Focus(FocusState.Programmatic);
            _detail.ChangeView(null,pending.Offset,null,true);
            if(!_compact&&pending.ListOffset is double offset)
                CurrentList.FindDescendant<ScrollViewer>()?.ChangeView(null,offset,null,true);
        });
    }

    private void RestoreListFocus()
    {
        ListViewBase list=CurrentList;
        if(list.SelectedItem is { } item) { list.ScrollIntoView(item); if(list.ContainerFromItem(item) is Control control && control.Focus(FocusState.Programmatic)) return; }
        list.Focus(FocusState.Programmatic);
    }

    private void UpdateSortChoices(int selected)
    {
        bool was=_switchingTarget; _switchingTarget=true;
        string[] choices=_state.Target switch {
            0=>["作品名順","対象レベル順","最近遊んだ順"],
            2=>["名前順","レベル順","登場作品順"],
            _=>_user.SelectedIndex>0?["名前順","技能レベル順","収録作品順","適性順"]:["名前順","技能レベル順","収録作品順"]
        };
        _sort.ItemsSource=choices; ReserveCompactSelectorWidth(_sort,choices); _sort.SelectedIndex=selected>=0&&selected<choices.Length?selected:0;
        _switchingTarget=was;
    }

    private static string ListComparison(Card card,int user)
    {
        if(user<=0 || card.Kind=="person") return "";
        string aptitude=card.Aptitude(user-1)?.ToString()??"不明";
        return $"適性 {aptitude}"+(card.Limit(user-1) is uint limit?$"\n最大 {limit}回":"");
    }

    private void OpenQuickLevel()
    {
        var low=new CenteredEntry { Text=_state.Conditions.Min?.ToString()??"", PlaceholderText="下限" };
        var high=new CenteredEntry { Text=_state.Conditions.Max?.ToString()??"", PlaceholderText="上限" };
        StyleEntry(low,18); StyleEntry(high,18);
        AutomationProperties.SetName(low,"技能レベルの下限"); AutomationProperties.SetName(high,"技能レベルの上限");
        var error=Text("",15,Muted);
        var flyout=new Flyout();
        var apply=Button("適用",ButtonRole.Primary,()=>{
            int? Parse(string text)=>int.TryParse(text,out int v)&&v>=0?v:null;
            var lo=Parse(low.Text);var hi=Parse(high.Text);
            if((lo is null&&!string.IsNullOrWhiteSpace(low.Text))||(hi is null&&!string.IsNullOrWhiteSpace(high.Text))||lo>hi) {error.Text="レベルの範囲を確認してください。";return;}
            _state.Conditions=_state.Conditions with {Min=lo,Max=hi}; flyout.Hide();Refresh();
        });
        var clear=Button("解除",ButtonRole.Standard,()=>{_state.Conditions=_state.Conditions with {Min=null,Max=null};flyout.Hide();Refresh();});
        var actions=Stack(8,clear,apply);
        actions.Orientation=Orientation.Horizontal;
        actions.HorizontalAlignment=HorizontalAlignment.Right;
        error.TextWrapping=TextWrapping.Wrap;
        var panel=Stack(8,Text("技能レベル",18),LevelRange(low,high),error,actions);
        // Star-sized input columns need a finite measure constraint, as on the scenario board.
        panel.Width=320;
        flyout.Content=panel;
        flyout.ShowAt(_quickLevel);
    }

    private static string Range(object? min,object? max)=>min is null?max is null?"指定なし":$"{max}以下":max is null?$"{min}以上":$"{min}～{max}";

    private void ClearConditions()
    {
        if(_state.Target==0) { _state.ScenarioMin=_state.ScenarioMax=null; _state.ScenarioFormat=_state.ScenarioPlayed=0; _state.ScenarioFavorite=false; }
        else if(_state.Target==2) { _state.PersonCoupon=_state.PersonWork=""; _state.PersonJoin=false; }
        else {
            _switchingTarget=true;
            try{_kind.SelectedIndex=0;_user.SelectedIndex=0;UpdateSortChoices(_sort.SelectedIndex);}
            finally{_switchingTarget=false;}
            _state.Conditions=new();
        }
        Refresh();
    }
    private void UpdateChips()
    {
        string signature = _state.Target switch {
            0=>$"0:{_state.ScenarioMin}:{_state.ScenarioMax}:{_state.ScenarioFormat}:{_state.ScenarioPlayed}:{_state.ScenarioFavorite}",
            2=>$"2:{_state.PersonCoupon}:{_state.PersonWork}:{_state.PersonJoin}",
            _=>$"1:{_quickControlsHidden}:{_kind.SelectedIndex}:{_user.SelectedIndex}:{_state.Conditions}"
        };
        if(_chipSignature==signature)return;
        _chipSignature=signature;
        _chips.Children.Clear();
        void Chip(string label,Action clear)
        {
            var b=Button(label+" ×",ButtonRole.Standard,()=>{clear();Refresh();});
            AutomationProperties.SetName(b,label+" を解除"); _chips.Children.Add(b);
        }
        if(_state.Target==0)
        {
            if(_state.ScenarioMin.HasValue||_state.ScenarioMax.HasValue) Chip("Lv."+Range(_state.ScenarioMin,_state.ScenarioMax),()=>_state.ScenarioMin=_state.ScenarioMax=null);
            if(_state.ScenarioFormat>0) Chip(new[]{"","Classic","NEXT","WSN"}[_state.ScenarioFormat],()=>_state.ScenarioFormat=0);
            if(_state.ScenarioPlayed>0) Chip(_state.ScenarioPlayed==1?"履歴あり":"履歴なし",()=>_state.ScenarioPlayed=0);
            if(_state.ScenarioFavorite) Chip("お気に入り",()=>_state.ScenarioFavorite=false);
        }
        else if(_state.Target==2)
        {
            if(_state.PersonCoupon.Length>0) Chip("称号："+_state.PersonCoupon,()=>_state.PersonCoupon="");
            if(_state.PersonWork.Length>0) Chip("登場作品："+_state.PersonWork,()=>_state.PersonWork="");
            if(_state.PersonJoin) Chip("加入の記述あり",()=>_state.PersonJoin=false);
        }
        else
        {
            var c=_state.Conditions;
            if(_quickControlsHidden && _kind.SelectedIndex>0)Chip("種類："+_kind.SelectedItem,()=>_kind.SelectedIndex=0);
            if(_quickControlsHidden && _user.SelectedIndex>0)Chip("使用者："+_user.SelectedItem,()=>_user.SelectedIndex=0);
            _syncQuick=true; _quickLevel.Content=Range(c.Min,c.Max); _quickLevel.IsEnabled=!_editingFilters && _kind.SelectedIndex is 0 or 1;
            _quickEffect.SelectedIndex=Math.Max(0,Array.FindIndex(EffectOptions,e=>e.Key==c.Motion)); _syncQuick=false;
            if(c.Min.HasValue||c.Max.HasValue) Chip("Lv."+Range(c.Min,c.Max),()=>_state.Conditions=_state.Conditions with {Min=null,Max=null});
            if(c.Motion.Length>0) Chip("効果："+EffectOptions.FirstOrDefault(e=>e.Key==c.Motion).Label,()=>_state.Conditions=_state.Conditions with {Motion=""});
            if(c.Physical>=0) Chip(new[]{"器用度","敏捷度","知力","筋力","生命力","精神力"}[c.Physical],()=>_state.Conditions=_state.Conditions with {Physical=-1});
            if(c.Mental!=0) Chip((c.Mental>0?new[]{"","好戦性","社交性","勇猛性","慎重性","狡猾性"}:new[]{"","平和性","内向性","臆病性","大胆性","正直性"})[Math.Abs(c.Mental)],()=>_state.Conditions=_state.Conditions with {Mental=0});
            if(c.Keycode.Length>0) Chip("キーコード："+c.Keycode,()=>_state.Conditions=_state.Conditions with {Keycode=""});
            if(c.Work.Length>0) Chip("収録作品："+c.Work,()=>_state.Conditions=_state.Conditions with {Work=""});
            if(c.Target>=0) Chip(new[]{"対象なし","使用者","味方","敵","双方"}[c.Target],()=>_state.Conditions=_state.Conditions with {Target=-1});
            if(c.All) Chip("全体対象",()=>_state.Conditions=_state.Conditions with {All=false});
            if(c.ExcludeOwned) Chip("所有済みを除く",()=>_state.Conditions=_state.Conditions with {ExcludeOwned=false});
        }
        _clearAll.Visibility=HasConditions()?Visibility.Visible:Visibility.Collapsed;
        _appliedConditions.Visibility=_chips.Children.Count==0?Visibility.Collapsed:Visibility.Visible;
    }

    private void UpdateFilterPrompt(int count)
    {
        if(_displayedFilterCount==count)return;
        _displayedFilterCount=count;_filterPrompt.ReplaceContent(count==0?"絞り込み":$"絞り込み {count}");
    }

    private void ShowEmpty(int count,bool loading)
    {
        _empty.Children.Clear();
        _empty.Visibility=count==0&&!loading?Visibility.Visible:Visibility.Collapsed;
        if(_empty.Visibility==Visibility.Visible)
        {
            _empty.Children.Add(Text($"条件に一致する{(_state.Target==0?"シナリオ":_state.Target==2?"人物":"カード")}がありません。",18));
            bool hasQuery=!string.IsNullOrWhiteSpace(_applied), hasConditions=HasConditions();
            _empty.Children.Add(Text(hasQuery&&hasConditions?"検索語を短くするか、絞り込み条件を減らしてみてください。":hasQuery?"検索語を短くしてみてください。":hasConditions?"絞り込み条件を減らしてみてください。":"収録されている情報がありません。",16,Muted));
            if(hasConditions)_empty.Children.Add(Button("絞り込みを解除",ButtonRole.Standard,ClearConditions));
            if(hasQuery) _empty.Children.Add(Button("検索語を消す",ButtonRole.Standard,()=>{_search.Text=_applied="";_timer.Stop();Refresh();}));
        }
    }

    internal static string MatchingExcerpts(string text,string query,bool exact)
    {
        if(string.IsNullOrWhiteSpace(query))return "";
        var words=exact?new[]{query}:query.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        if(exact) return string.Join("\n",text.Split('\n').Select(l=>l.Trim()).Where(l=>l==query).Distinct());
        var snippets=new List<string>();
        foreach(var line in text.Split('\n'))
        foreach(string word in words)
        {
            int index=line.IndexOf(word,StringComparison.OrdinalIgnoreCase);
            if(index<0)continue;
            // Do not disclose unrelated dialogue on the same authored line.
            int start=Math.Max(0,index-8), end=Math.Min(line.Length,index+word.Length+8);
            snippets.Add((start>0?"…":"")+line[start..end]+(end<line.Length?"…":""));
        }
        return string.Join("、",snippets.Distinct(StringComparer.CurrentCultureIgnoreCase));
    }

    private void SearchReaction(string code)
    {
        if(_state.Target!=1)return;
        _state.Reaction=new RelatedSearch(_state.Queries[0],_state.Selections[0],_state.Sorts[0],_state.Relation,
            _state.ScenarioMin,_state.ScenarioMax,_state.ScenarioFormat,_state.ScenarioPlayed,_state.ScenarioFavorite,
            _state.Selected,_detail.VerticalOffset,ListOffset,code);
        _state.ScenarioMin=_state.ScenarioMax=null;_state.ScenarioFormat=_state.ScenarioPlayed=0;_state.ScenarioFavorite=false;
        _state.Selections[0]=null;_state.Sorts[0]=0;
        _state.Relation=Array.FindIndex(ScenarioFields,f=>f.Key=="react_keycode");
        _state.Queries[0]=code;
        _switchingTarget=true;_relation.SelectedIndex=_state.Relation;_switchingTarget=false;
        SwitchTarget(0);
    }

    private bool HasConditions()=>_state.Target switch
    {
        0=>_state.ScenarioMin.HasValue||_state.ScenarioMax.HasValue||_state.ScenarioFormat!=0||_state.ScenarioPlayed!=0||_state.ScenarioFavorite,
        2=>_state.PersonCoupon.Length>0||_state.PersonWork.Length>0||_state.PersonJoin,
        _=>_kind.SelectedIndex>0||_user.SelectedIndex>0||_state.Conditions.Count>0
    };

    private void SetSourceAction(ScenarioView work,bool showSource)
    {
        _detailActions.Children.Clear();_detailActions.ColumnDefinitions.Clear();
        var action=Button("貼紙を開く",ButtonRole.Primary,()=>
        {
            if(SelectedIdentity is { } identity)
                _state.PosterReturn=new(_state.Target,identity,_detail.VerticalOffset,ListOffset,Expanded:_detailExpanded);
            _openWork(work,_state);
        },accessibleName:work.Name+" の貼紙を開く");
        _sourceAction=action;
        action.HorizontalAlignment=HorizontalAlignment.Right;
        var source=Text(showSource?work.Name+"　"+work.Author:"",16,Ink);
        source.MaxLines=2;source.TextTrimming=TextTrimming.CharacterEllipsis;
        var row=new Grid{ColumnSpacing=8};row.ColumnDefinitions.Add(new());row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Put(row,source,0);Put(row,action,0,1);source.VerticalAlignment=VerticalAlignment.Center;
        // At large text sizes the source may wrap, but the action stays anchored to the footer.
        Put(_detailActions,row,0);_detailFooter.Visibility=Visibility.Visible;
    }

    private static Border FilterGroup(string name,params UIElement[] children)
    {
        var stack=Stack(7,Heading(name,19));
        foreach(var child in children)stack.Children.Add(child);
        return new Border{BorderBrush=Edge,BorderThickness=new Thickness(0,1,0,0),Padding=new Thickness(0,8,0,0),Child=stack};
    }

    private static Grid LevelRange(CenteredEntry low,CenteredEntry high)
    {
        low.MinWidth=high.MinWidth=0;low.PlaceholderText=high.PlaceholderText="";
        low.HorizontalAlignment=high.HorizontalAlignment=HorizontalAlignment.Stretch;
        var row=new Grid{ColumnSpacing=5};
        for(int i=0;i<5;i++)row.ColumnDefinitions.Add(new(){Width=i%2==0?GridLength.Auto:new GridLength(1,GridUnitType.Star)});
        var lv=Text("Lv.",16);var above=Text("以上",16);var below=Text("以下",16);
        lv.VerticalAlignment=above.VerticalAlignment=below.VerticalAlignment=VerticalAlignment.Center;
        Put(row,lv,0,0);Put(row,low,0,1);Put(row,above,0,2);Put(row,high,0,3);Put(row,below,0,4);return row;
    }

    private static Grid FilterPair(string first,FrameworkElement a,string second,FrameworkElement b)
    {
        a.HorizontalAlignment=b.HorizontalAlignment=HorizontalAlignment.Stretch;
        a.MinWidth=b.MinWidth=0;
        var left=Stack(3,Text(first,16),a);var right=Stack(3,Text(second,16),b);
        var row=new Grid{ColumnSpacing=12,RowSpacing=6};row.ColumnDefinitions.Add(new());row.ColumnDefinitions.Add(new());row.RowDefinitions.Add(new(){Height=GridLength.Auto});row.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Put(row,left,0,0);Put(row,right,0,1);
        row.SizeChanged+=(_,_)=>{
            bool narrow=row.ActualWidth<460;
            Grid.SetColumnSpan(left,narrow?2:1);Grid.SetColumnSpan(right,narrow?2:1);Grid.SetColumn(right,narrow?0:1);Grid.SetRow(right,narrow?1:0);
        };
        return row;
    }

    private static string EffectDetails(Card card)
    {
        string[] targets=["対象なし","使用者","味方","敵","双方"];
        int t=card.Effect?["target"]?.GetValue<int>()??-1;
        var lines=new List<string>{"効果："+MotionText(card)};
        if(t>=0&&t<targets.Length)lines.Add("対象："+targets[t]+(t>=2?(card.Effect?["all"]?.GetValue<bool>()==true?"（全体）":"（単体）"):""));
        if(card.Effect?["motions"] is JsonArray motions)
        foreach(var m in motions)
        {
            string mode=m?["mode"]?.GetValue<string>()??"";
            string kind=m?["kind"]?.GetValue<string>()??"";
            string label=kind=="enhance" ? (m?["enhancement"]?.GetValue<string>() switch {"action"=>"行動力","avoidance"=>"回避力","resistance"=>"抵抗力","defense"=>"防御力",_=>MotionLabel(kind)}) : MotionLabel(kind);
            string? amount=m?["amount"]?.ToString()??m?["value"]?.ToString()??m?["count"]?.ToString();
            string duration=m?["turns"] is { } turns?$"（{turns}ラウンド）":"";
            if(mode=="full")lines.Add(kind=="heal"?"全回復":label+"：最大");
            else if(amount is not null)lines.Add(label+"："+(mode switch {"level_ratio"=>"レベル比 ","normal"=>"基準値 ","fixed_roll"=>"乱数基準値 ","fixed"=>"固定値 ",_=>""})+amount+duration);
            else if(duration.Length>0)lines.Add(label+duration);
        }
        return string.Join("\n",lines);
    }

}

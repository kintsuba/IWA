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

internal sealed partial class InformantScreen : Grid
{
    internal sealed record WorkResult(ScenarioView Work, Dictionary<string,string> Fields,
        Dictionary<string,string> Relations, ScenarioBookmark Bookmark, bool TermsKnown = true)
    {
        internal string Name => Work.Name;
    }

    internal sealed record Card(ScenarioView Work, string Id, string Kind, string Name,
        string Description, int Level, string[] Keycodes, JsonNode? Effect, uint? MaxUses, JsonArray? Members, string[]? Coupons = null, bool? Owned = null, int? CastId = null, bool DetailsKnown = true)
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
        internal CacheScope? Scope;
        internal bool ListFirst;
        internal HashSet<string> PartialDefinitions = new(StringComparer.Ordinal), PartialTerms = new(StringComparer.Ordinal);
        internal Dictionary<string, Card[]> Definitions = new(StringComparer.Ordinal);
        internal Dictionary<string, WorkResult> Terms = new(StringComparer.Ordinal);
        internal Dictionary<string, Card> SelectedDetails = new(StringComparer.Ordinal);
        internal Dictionary<string, CachedWork> CacheRecords = new(StringComparer.OrdinalIgnoreCase);
        internal Card[]? Cards;
        internal bool CardsComplete, ScenariosComplete;
        internal ScenarioView[] Works = [];
        internal WorkResult[]? Scenarios;
        internal int Target = 1;
        internal string[] Queries = ["","",""];
        internal string?[] Selections = new string?[3];
        internal int[] Sorts = new int[3];
        internal ScenarioCriteria Scenario = new();
        internal ScenarioDraft? ScenarioInput;
        internal CardDraft? CardInput;
        internal bool ScenarioShowResults, CardDetailsExpanded, WorkConditionsExpanded;
        internal bool ScenarioInternalExpanded=true;
        internal TabView?[] Views = new TabView?[3];
        internal double[] ConditionOffsets=new double[3];
        internal string PersonCoupon = "";
        internal string PersonWork = "";
        internal bool PersonJoin;
        internal int ScenarioIncomplete;
        internal int Incomplete;
        internal string Query = "";
        internal int Kind, Sort, User;
        internal Filters Conditions = new();
        internal string? Selected;
        internal RelatedSearch? Reaction;
        internal DetailReturn? PosterReturn;
    }

    internal sealed record CacheScope(string Directory, string InnPath, string? EditId, string InnRevision, bool Debug);
    internal sealed record CachedWork(ScenarioView Work, Card[]? Cards, WorkResult? Terms,
        bool DefinitionPartial, bool TermsPartial, WorkResult Metadata);

    // The related-work route is separate from the ordinary scenario tab state.
    // Keep it in State so a visit to a poster does not lose the return route.
    internal sealed record RelatedSearch(ScenarioCriteria Criteria, ScenarioDraft? Draft, string? Selection, int Sort,
        bool ShowResults, TabView? View, bool WorkConditionsExpanded,bool InternalExpanded,double ConditionOffset, string? CardSelection, double DetailOffset, double? ListOffset, string Code);
    internal sealed record TabView(string? Identity, double DetailOffset, double? ListOffset, bool Reading, bool ConditionPage, bool Expanded,string[]? Revealed=null);

    internal sealed record DetailReturn(int Target, string Identity, double Offset, double? ListOffset,
        string? ReactionCode = null, bool Expanded = false,string[]? Revealed=null);

    internal sealed record Filters(int? Min = null, int? Max = null, int Physical = -1,
        int Mental = 0, string Keycode = "", string Work = "", string Motion = "", int Target = -1, bool All = false, bool ExcludeOwned = false)
    {
        internal bool Matches(Card card)
        {
            if ((Min.HasValue || Max.HasValue) && (card.Kind != "skill" || card.Level < Min || card.Level > Max)) return false;
            var e = card.Effect;
            return (!ExcludeOwned || card.Owned != true) && (Physical < 0 || e?["physical"]?.GetValue<int>() == Physical) &&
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

    private readonly State _state;
    private readonly SelectorBar _targets = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ListView _works = new() { SelectionMode = ListViewSelectionMode.Single, IsItemClickEnabled = true, IsTabStop = true };
    private bool _switchingTarget, _scanningScenarios, _loadingCards;
    private readonly CenteredEntry _search = new() { PlaceholderText = "カード名・解説を検索" };
    private readonly ComboBox _kind = PaperSelector("カードの種類", ["すべて", "技能", "アイテム", "召喚獣"]);
    private readonly ComboBox _sort = PaperSelector("カードの並び順", ["名前順", "技能レベル順", "収録作品順", "適性順"], compact:true, controlHeight:IconSize, fontSize:14);
    private readonly ComboBox _user;
    private readonly Button _filter = Button("検索条件", ButtonRole.Standard);
    private readonly BoardPadPrompt _filterPrompt;
    private readonly BoardPadPrompt _backPrompt;
    private readonly StackPanel _chips = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    private readonly ScrollViewer _appliedConditions = new() { HorizontalScrollMode = ScrollMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly StackPanel _empty = new() { Spacing = 8, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12) };
    private readonly Button _refresh;
    private readonly Button _clearAll;
    private bool? _refreshLabelShown;
    private readonly Grid _searchControls=new(){RowSpacing=6};
    private readonly Grid _layoutRoot=new();
    private static readonly (string Label, string Key)[] EffectOptions = [("指定なし", ""), ("回復", "heal"), ("ダメージ", "damage"), ("吸収", "absorb"), ("技能回復", "restore_skills"), ("召喚", "summon"), ("能力変化", "enhance"), ("毒", "poison"), ("麻痺", "paralysis")];
    private readonly ComboBox _quickEffect = PaperSelector("効果（検索）", EffectOptions.Select(e=>e.Label).ToArray());
    private int _refreshGeneration;
    private string? _chipSignature;
    private bool _publishing;
    private int _renderedTarget=-1;
    private string? _renderedQuery;
    private sealed record CardQuery(int Target,int User,int Kind,int Sort,string Text,Filters Filters,string Coupon,string Work,bool Join,double Width);
    private sealed record WorkQuery(int Sort,ScenarioCriteria Criteria);
    private CardQuery? _renderedCardQuery;
    private WorkQuery? _renderedWorkQuery;
    private object? _detailIdentity;
    private int _detailUser=-1;
    private ScenarioCriteria? _detailCriteria;
    private readonly Dictionary<string,ScenarioMatch[]> _workMatches = new(StringComparer.Ordinal);
    private readonly HashSet<string> _revealedMatches=new(StringComparer.Ordinal);
    private string? _detailCardKey;
    private bool _cardsComplete, _worksComplete;
    private bool _cacheScanActive, _cacheHadSnapshot, _legacyScanActive;
    private int _cacheProcessed;
    private int _cardScanCount, _workScanCount;
    private readonly ScanProgress _scanProgress = new("InformantScanProgress") { Margin = new Thickness(0, 3, 0, 3) };
    private double _statusWidth;
    private string _resultCount = "";
    private long _nextProgressUpdate;
    private string? _catalogError, _scenarioErrorMessage;
    private bool _conditionPage;
    private TabView? _pendingTabView;
    private int _displayedFilterCount;
    private readonly TextBlock _status = Text("", 15, Muted, role: FontRole.Status);
    private readonly GridView _cards = new() { SelectionMode = ListViewSelectionMode.Single, IsItemClickEnabled = true, IsTabStop = true };
    private readonly Grid _panes = new();
    private readonly TextBlock _title = Heading("情報屋",PageTitleSize);
    private readonly Grid _header = new() { ColumnSpacing = 10, RowSpacing = 4 };
    private readonly Border _detailPane = new() { BorderBrush = Edge };
    private readonly Border _detailFooter = new() { BorderBrush = Edge, BorderThickness = new Thickness(0,1,0,0), Background = FooterPaper, Padding = new Thickness(12,8,12,8), Visibility = Visibility.Collapsed };
    private readonly Border _searchBand = new() { BorderBrush = Edge, BorderThickness = new Thickness(0,0,0,1), Padding = new Thickness(16,8,16,8) };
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
    private readonly PreparedCatalogueConnection _preparedCatalogue;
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
    private readonly bool _accessDebug = NumericDisplay.Debug;
    private bool _accessSupported;
    private readonly Action? _accessChanged;
    private bool CanRead(ScenarioView work) => ScenarioCachePages.CanRead(work, _accessDebug);
    private void AccessModeChanged() { if (_accessDebug != NumericDisplay.Debug) { _life.Cancel(); _accessChanged?.Invoke(); } }

    internal InformantScreen(Action back, Action<ScenarioView, State> openWork, FrameworkElement statusBar,
        string innPath, string? editId, InnView inn, State? state, Action? accessChanged = null)
    {
        _accessChanged = accessChanged; _back = back; _openWork = openWork; _innPath = innPath; _editId = editId; _state = state ?? new(); _perf.Mark("construct", TargetName, 0, false);
        _preparedCatalogue = new(_life.Token);
        var scope = new CacheScope(DataFolders.Current.Scenarios, innPath, editId, inn.Revision, _accessDebug);
        if (_state.Scope != scope)
        {
            _state.CacheRecords.Clear(); _state.Definitions.Clear(); _state.Terms.Clear(); _state.PartialDefinitions.Clear(); _state.PartialTerms.Clear(); _state.SelectedDetails.Clear(); _state.Cards = null; _state.Scenarios = null; _state.Works = [];
            _state.CardsComplete = _state.ScenariosComplete = false;
            _state.Incomplete = _state.ScenarioIncomplete = 0;
            _state.Reaction = null; _state.PosterReturn = null; _state.Selected = null;
            _state.Selections = new string?[3]; _state.Views = new TabView?[3];
        }
        _state.Scope = scope;
        _pendingDetailReturn=_state.PosterReturn; _state.PosterReturn=null;
        if(_pendingDetailReturn is null&&_state.Views[_state.Target] is { } view)
        { _pendingTabView=view;_reading=view.Reading;_conditionPage=view.ConditionPage; }
        _user = PaperSelector("使用者", new[] { "指定なし" }.Concat(inn.Members).ToArray());
        var header = _header;
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new()); header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.RowDefinitions.Add(new() { Height = GridLength.Auto });header.RowDefinitions.Add(new() { Height = GridLength.Auto });header.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var backButton=CompactIconButton(Symbol.Back,"戻る",Back); _backPrompt=new(backButton,PadAction.Back);
        Put(header,backButton,0,0);
        AlignNavigationTitle(_title); Put(header,_title,0,1);
        _refresh = Button("情報を再確認",ButtonRole.Standard,async () =>
        {
            if (_loadingCards || _scanningScenarios) return;
            await LoadAsync(force: true);
        });
        AutomationProperties.SetName(_refresh,"情報を再確認"); Put(header, _refresh, 0, 3);
        string[] names = ["シナリオ", "カード", "人物"];
        for (int i=0;i<names.Length;i++)
        {
            var item = new SelectorBarItem { Text = names[i], FontFamily = UiFonts.For(FontRole.Tab), FontSize = UiFonts.Size(FontRole.Tab,17), Foreground = Ink };
            AutomationProperties.SetName(item,names[i]); AutomationProperties.SetAutomationId(item,"InformantTarget"+i);
            _targets.Items.Add(item);
        }
        StyleIndexTabs(_targets);
        _targets.SelectedItem = _targets.Items[_state.Target];
        _targets.SelectionChanged += (_,_) => { if (!_switchingTarget && _targets.SelectedItem is { } item && _targets.Items.IndexOf(item) is int next && next != _state.Target) SwitchTarget(next); };
        Put(header,_targets,0,2);
        var accessNote = Text(_accessDebug ? "デバッグ中：全作品の内容を検索できます。" : "作品内の検索は済印のある作品、冒険を終えた作品に限ります。別の結末に触れる情報も含みます。", 14, Muted);
        accessNote.TextWrapping = TextWrapping.Wrap;
        Grid.SetColumnSpan(accessNote,4); Put(header,accessNote,2);
        var searchRow = new Grid { ColumnSpacing = 6 };
        searchRow.ColumnDefinitions.Add(new()); searchRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });searchRow.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        StyleEntry(_search, 19); AutomationProperties.SetName(_search, "カード名・解説を検索");
        searchRow.ColumnDefinitions[0].MaxWidth=FormSizing.Entry(_search,"カード名や解説・作品名など長めの検索語を入力して探す");
        Put(searchRow, _search, 0); Put(searchRow, _filter, 0, 1);
        _clearAll=Button("すべて解除",ButtonRole.Standard,ClearConditions,accessibleName:"すべて解除");_clearAll.Visibility=Visibility.Collapsed;Put(searchRow,_clearAll,0,2);
        AutomationProperties.SetName(_filter,"検索条件");
        _filterPrompt=new(_filter,PadAction.ToggleCamp);
        PadNavigation.Bind(_filter,OpenConditions);
        BuildSearchForms();
        _appliedConditions.Content=_chips;
        _cardsComplete=_state.CardsComplete && _state.Cards is not null; _worksComplete=_state.ScenariosComplete && _state.Scenarios is not null;
        if (_state.CacheRecords.Count == 0)
        {
            if (!_cardsComplete) _state.Cards=null;
            if (!_worksComplete) _state.Scenarios=null;
        }
        var sortRow = new Grid { ColumnSpacing = 8 };
        sortRow.ColumnDefinitions.Add(new()); sortRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); sortRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var statusSlot = new Border { Child = _status };
        statusSlot.SizeChanged += (_, e) =>
        {
            _statusWidth = e.NewSize.Width;
            UpdateScanProgress();
        };
        Put(sortRow, statusSlot, 0); Put(sortRow, _cardSize, 0, 1); Put(sortRow, _sort, 0, 2);
        _cardSize.SelectionChanged+=(_,_)=>{ if(_cardSize.SelectedIndex>=0) { CardDisplaySize.Index=_cardSize.SelectedIndex; Refresh(); } };
        _kind.SelectedIndex = _state.Kind; _sort.SelectedIndex = _state.Sort; _user.SelectedIndex = Math.Min(_state.User, _user.Items.Count - 1);
        _search.Text = _applied = _state.Target == 1 ? _state.Query : _state.Queries[_state.Target];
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
            if(presenter.Content is StackPanel { Tag: ValueTuple<Card,int,double,string> tag }&&ReferenceEquals(tag.Item1,card)&&tag.Item2==_state.User&&tag.Item3==width&&tag.Item4==(_state.Target==1?_state.Conditions.Keycode:""))return;
            var frame = Face(card, width, result: true);
            var label = Text(card.Work.Name, 13, Ink, role: FontRole.ListDetail);
            double tileWidth=ResultTileWidth;
            label.TextTrimming = TextTrimming.CharacterEllipsis; label.MaxLines = 2; label.Width = tileWidth;
            label.TextAlignment = TextAlignment.Center; label.VerticalAlignment=VerticalAlignment.Top;
            // Reserve two lines even for short work names so every GridView tile has the same height.
            label.LineHeight=Math.Ceiling(label.FontSize*1.45); label.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
            label.Height=label.LineHeight*2;
            frame.HorizontalAlignment=HorizontalAlignment.Center;
            string matchKey=_state.Target==1?_state.Conditions.Keycode:"";
            var tile = new StackPanel { Tag=(card,_state.User,width,matchKey), Width=tileWidth, Spacing=4, Margin=new Thickness(4), Children={frame} };
            string comparison=ListComparison(card,_state.User);
            if (comparison.Length>0) { var info=Text(comparison,14,Ink,role:FontRole.ListDetail); info.Width=tileWidth; info.TextAlignment=TextAlignment.Center; tile.Children.Add(info); }
            if(matchKey.Length>0){var match=Text("一致："+(card.Keycodes.Contains(matchKey,StringComparer.Ordinal)?"キーコード":"カード名"),13,Muted,role:FontRole.ListDetail);match.TextAlignment=TextAlignment.Center;match.Width=tileWidth;match.MaxLines=2;match.TextTrimming=TextTrimming.CharacterEllipsis;match.LineHeight=Math.Ceiling(match.FontSize*1.45);match.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;match.Height=match.LineHeight*2;tile.Children.Add(match);}
            tile.Children.Add(label);
            presenter.Content = tile;
            AutomationProperties.SetName(args.ItemContainer, card.Name + " " + card.Work.Name + " " + card.Caption + " " + comparison + (matchKey.Length>0?" 一致："+(card.Keycodes.Contains(matchKey,StringComparer.Ordinal)?"キーコード":"カード名"):""));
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
        PadNavigation.Register(_works,OpenScenarioDetail);
        foreach(var selector in new[]{_sort,_cardSize}) PadNavigation.Register(selector,()=>selector.IsDropDownOpen=true);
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
            if(presenter.Content is StackPanel { Tag: ValueTuple<WorkResult,ScenarioCriteria> tag }&&ReferenceEquals(tag.Item1,result)&&tag.Item2==_state.Scenario)return;
            var row=Stack(2,Text(result.Name,20,Ink),Text(result.Work.Author+"　"+result.Work.Format+"　"+result.Work.Level,15,Muted,role:FontRole.ListDetail));
            string reason=MatchReason(result);if(reason.Length>0)row.Children.Add(Text(reason,14,Muted,role:FontRole.ListDetail));
            row.Tag=(result,_state.Scenario);presenter.Content=row;
            AutomationProperties.SetName(args.ItemContainer, result.Name);
        };
        _works.SelectionChanged += (_, _) => { if (_state.Target == 0 && !_publishing) { _state.Selections[0] = (_works.SelectedItem as WorkResult)?.Work.Identity; _state.ScenarioShowResults=true; if(_reading)ShowScenarioDetail(); } };
        _works.ItemClick += (_, args) => { _works.SelectedItem = args.ClickedItem; OpenScenarioDetail(); };
        _works.KeyDown += (_,args)=>{ if(args.Key==Windows.System.VirtualKey.Enter && _works.SelectedItem is WorkResult){OpenScenarioDetail();args.Handled=true;} };
        AutomationProperties.SetName(_works, "シナリオ検索結果");
        _listPanel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _listPanel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _listPanel.RowDefinitions.Add(new());
        _listPanel.Padding=new Thickness(16,8,16,8);
        Put(_listPanel, sortRow, 0); Put(_listPanel, _scanProgress, 1);
        Put(_listPanel, _cards, 2); Put(_listPanel, _works, 2); Put(_listPanel,_empty,2); _empty.Visibility=Visibility.Collapsed;
        _panes.ColumnDefinitions.Add(new()); _panes.ColumnDefinitions.Add(new());
        _detailHost.RowDefinitions.Add(new()); _detailHost.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _detailFooter.Child=_detailActions;Put(_detailHost,_detail,0); Put(_detailHost,_detailFooter,1);
        _detailPane.Child=_detailHost; Put(_panes, _listPanel, 0); Put(_panes, _detailPane, 0, 1);
        Put(_panes,_scenarioPanel,0);
        _panes.SizeChanged += (_, _) => ArrangePanes();
        var content = _layoutRoot;
        content.RowDefinitions.Add(new() { Height = GridLength.Auto });
        content.RowDefinitions.Add(new() { Height = GridLength.Auto });
        content.RowDefinitions.Add(new());
        Put(content,IndexHeader(header),0);
        _searchControls.RowDefinitions.Add(new(){Height=GridLength.Auto});
        _searchControls.RowDefinitions.Add(new(){Height=GridLength.Auto});
        _searchControls.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Put(_searchControls,searchRow,0);Put(_searchControls,_conditionScroll,1);Put(_searchControls,Stack(3,_appliedConditions,_cardDraftNotice),2);
        _searchBand.Child=_searchControls;Put(content,_searchBand,1);
        Put(content,_scenarioSummaryBar,1);_scenarioSummaryBar.Padding=new Thickness(12,6,12,6);_scenarioSummaryBar.Visibility=Visibility.Collapsed;
        Put(content,_panes,2);content.RowDefinitions.Add(new(){Height=GridLength.Auto});Put(content,_conditionFooter,3);
        Children.Add(new PageViewport(IndexPage(content), statusBar));
        _timer = DispatcherQueue.CreateTimer(); _timer.Interval=TimeSpan.FromMilliseconds(120); _timer.IsRepeating=false;
        _timer.Tick+=(_,_)=>{if(!_composing)ApplyInputs();};
        _sort.SelectionChanged+=(_,_)=>{if(!_switchingTarget)Refresh();};
        WireSearchForms();UpdateTargetControls();UpdateSortChoices(_state.Target==1?_state.Sort:_state.Sorts[_state.Target]);
        var escape = new KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, e) => { e.Handled = true; Back(); }; KeyboardAccelerators.Add(escape);
        Loaded += async (_, _) =>
        {
            NumericDisplay.OperationModeChanged += AccessModeChanged;
            _root = XamlRoot;
            if (_root is not null) _root.Changed += RootChanged;
            ArrangePanes();RestoreConditionOffset();
            await LoadAsync();
        };
        Unloaded += (_, _) => { NumericDisplay.OperationModeChanged -= AccessModeChanged; if (_root is not null) _root.Changed -= RootChanged; _timer.Stop(); _life.Cancel(); _ = _preparedCatalogue.DisposeUnusedAsync(); };
    }

    private static void Put(Grid grid, FrameworkElement child, int row, int column = 0)
    { Grid.SetRow(child, row); Grid.SetColumn(child, column); grid.Children.Add(child); }

    internal void SetPadProfile(PadButtonProfile? profile)
    {
        _filterPrompt.SetProfile(profile);_backPrompt.SetProfile(profile);
        _scenarioConditionGlyph.Show(profile,Ink);_detailConditionGlyph.Show(profile,Ink);_personConditionGlyph.Show(profile,Ink);_scenarioChangePrompt?.SetProfile(profile);
    }

    internal void HandlePad(PadAction action)
    {
        if(action==PadAction.Back){Back();return;}
        if(action==PadAction.Search){if(_state.Target==0)OpenConditions();else{if(_compact&&_reading){_reading=false;ArrangePanes();}QueueFocus(_search);}return;}
        if(action==PadAction.ToggleCamp){OpenConditions();return;}
        if(action is PadAction.Previous or PadAction.Next){SwitchTarget((_state.Target+(action==PadAction.Next?1:2))%3);return;}
        if(action is PadAction.StickScrollUp or PadAction.StickScrollDown){PadNavigation.Scroll(_state.Target==0&&!_reading?_scenarioScroll:_conditionPage?_conditionScroll:_detail,action==PadAction.StickScrollUp?-1:1);return;}
        if(action==PadAction.Inspect&&_state.Target!=0&&_cards.SelectedItem is Card){_reading=true;ArrangePanes();_detail.Focus(FocusState.Programmatic);return;}
        if(XamlRoot is not { } root)return;
        if(action is PadAction.Left or PadAction.Right or PadAction.Up or PadAction.Down &&
            PadNavigation.Within(FocusManager.GetFocusedElement(root) as DependencyObject,_cards)&&_cards.Items.Count>0)
        {
            int columns=Math.Max(1,(int)(_cards.ActualWidth/(ResultTileWidth+16)));
            int delta=action switch{PadAction.Left=>-1,PadAction.Right=>1,PadAction.Up=>-columns,_=>columns};
            _cards.SelectedIndex=Math.Clamp(_cards.SelectedIndex+delta,0,_cards.Items.Count-1);
            _cards.ScrollIntoView(_cards.SelectedItem);
            if(_cards.ContainerFromIndex(_cards.SelectedIndex) is Control item)item.Focus(FocusState.Programmatic);
            return;
        }
        if(action==PadAction.Accept&&PadNavigation.Within(FocusManager.GetFocusedElement(root) as DependencyObject,CurrentList))
        {
            if(_state.Target==0)OpenScenarioDetail();else{_reading=true;ArrangePanes();QueueFocus(_sourceAction);}return;
        }
        PadNavigation.Route(action,root,this,PadNavigation.Candidates(this),preferred:_state.Target==0&&_scenarioPanel.Visibility==Visibility.Visible?_scenarioAll:CurrentList);
    }

    internal void Back()
    {
        var open=new[]{_sort,_cardSize,_kind,_user,_quickEffect,_cardPhysical,_cardMental,_cardTarget,_scenarioKeyRelation,_scenarioCouponRelation,_scenarioFormat,_scenarioPlayed}.FirstOrDefault(c=>c.IsDropDownOpen);
        if(open is not null){open.IsDropDownOpen=false;return;}
        if(_conditionPage){CloseConditions();return;}
        if((_state.Target==0||_compact)&&_reading)
        {
            _reading=false;ArrangePanes();
            var offset=_returnListOffset;_returnListOffset=null;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>
            {
                if(_life.IsCancellationRequested)return;RestoreListFocus();
                if(offset is double value)CurrentList.FindDescendant<ScrollViewer>()?.ChangeView(null,value,null,true);
            });
            return;
        }
        if(_state.Target==0&&_state.Reaction is { } route)
        {
            _state.Selections[1]=route.CardSelection;
            if(route.CardSelection is { } identity)_pendingDetailReturn=new(1,identity,route.DetailOffset,route.ListOffset,route.Code);
            SwitchTarget(1);return;
        }
        if(_state.Target==0&&_scenarioCompact&&_state.ScenarioShowResults)
        { _state.ScenarioShowResults=false;ArrangePanes();RestoreConditionOffset();QueueFocus(_scenarioResults);return; }
        SaveTabView();_back();
    }

    private void RootChanged(XamlRoot sender, XamlRootChangedEventArgs args)=>ArrangePanes();
    private void ArrangePanes()
    {
        if(_layoutRoot.RowDefinitions.Count<4||_searchControls.RowDefinitions.Count<3)return;
        bool wasSceneCompact=_scenarioCompact,wasPage=_conditionsNeedPage;
        var previousFocus=XamlRoot is { } root?FocusManager.GetFocusedElement(root) as Control:null;
        double allocatedWidth=_panes.ActualWidth>0?_panes.ActualWidth:ActualWidth;
        double width=ResponsiveLayout.Width(this,allocatedWidth);
        double height=ResponsiveLayout.Height(this,ActualHeight>0?ActualHeight:double.PositiveInfinity);
        bool scene=_state.Target==0;
        double listMinimum=Math.Max(360,CurrentCardWidth*2+48);
        double detailMinimum=Math.Max(400,ResponsiveLayout.TextWidth(FontRole.Body,16)*23);
        _compact=!ResponsiveLayout.CanSplit(this,allocatedWidth,listMinimum,detailMinimum,16);
        double conditionMinimum=Math.Max(350,ResponsiveLayout.TextWidth(FontRole.Input,16)*22);
        _scenarioCompact=!ResponsiveLayout.CanSplit(this,allocatedWidth,conditionMinimum,detailMinimum,16);
        // Budget one card row (including its two-line caption) and the selected
        // detail header/body/footer in the measured viewport. Header height is
        // independent of the currently visible search form, so resizing is stable.
        double header=Math.Max(52,_header.ActualHeight);
        double fontGrowth=Math.Max(0,UiFonts.Size(FontRole.Body,19)-19);
        double required=header+500+6*fontGrowth+Math.Max(0,CurrentCardWidth-CardDisplaySize.SmallWidth)*1.375;
        _basicNeedPage=_compact||height<required;
        if(_state.Target==1&&_cardDetails.IsExpanded)required+=180+Math.Max(0,UiFonts.Size(FontRole.Input,16)-16)*7;
        _conditionsNeedPage=_compact||height<required;
        bool grew=width>_lastLayoutWidth+1||height>_lastLayoutHeight+1;_lastLayoutWidth=width;_lastLayoutHeight=height;
        bool moveFocus=false;
        if(scene&&_scenarioCompact&&!wasSceneCompact&&previousFocus is not null&&PadNavigation.Within(previousFocus,_scenarioPanel))
        {_state.ScenarioShowResults=false;_reading=false;}
        if(!scene&&_formsReady)
        {
            var currentForm=_state.Target==1?_cardForm:_personForm;
            bool editing=previousFocus is not null&&PadNavigation.Within(previousFocus,currentForm);
            if(_conditionsNeedPage&&!wasPage&&editing){_conditionPage=true;_reading=false;moveFocus=true;}
            if(!_conditionsNeedPage&&_conditionPage&&grew){_conditionPage=false;moveFocus=editing;}
        }
        _quickControlsHidden=_conditionsNeedPage;
        bool sceneConditions=scene&&(!_scenarioCompact||!_state.ScenarioShowResults&&!_reading);
        bool sceneResult=scene&&(!_scenarioCompact||_state.ScenarioShowResults||_reading);
        bool split=scene?!_scenarioCompact:!_compact&&!_conditionPage;
        // Keep the search form and the reading column at useful line lengths;
        // the result grid receives all remaining space, including on ultrawide displays.
        _panes.ColumnDefinitions[0].Width=scene&&split
            ?new GridLength(Math.Clamp(allocatedWidth*.4,conditionMinimum,
                Math.Max(conditionMinimum,Math.Min(640,allocatedWidth-detailMinimum-16)))):new GridLength(1,GridUnitType.Star);
        _panes.ColumnDefinitions[1].Width=!split?new GridLength(0):scene
            ?new GridLength(1,GridUnitType.Star):new GridLength(Math.Clamp(allocatedWidth*.45,detailMinimum,
                Math.Max(detailMinimum,Math.Min(900,allocatedWidth-listMinimum-16))));
        Grid.SetColumn(_listPanel,scene&&split?1:0);Grid.SetColumn(_detailPane,split?1:0);
        _detailPane.BorderThickness=split?new Thickness(1,0,0,0):new Thickness(0);
        _scenarioPanel.Visibility=sceneConditions?Visibility.Visible:Visibility.Collapsed;
        _scenarioFooter.Visibility=scene&&_scenarioCompact?Visibility.Visible:Visibility.Collapsed;
        _scenarioPanel.BorderBrush=Edge;_scenarioPanel.BorderThickness=scene&&split?new Thickness(0,0,1,0):new Thickness(0);
        PlaceConditionForm();if(moveFocus)QueueFocus(previousFocus);
        // On short windows the title bar already names the page. Give the second row to results.
        bool shortHeader = _compact && height < 480 && !_reading && width >= 300;
        _title.Visibility = shortHeader ? Visibility.Collapsed : Visibility.Visible;
        bool wrapTabs = _compact && !shortHeader;
        Grid.SetRow(_targets,wrapTabs?1:0);Grid.SetColumn(_targets,wrapTabs?0:2);Grid.SetColumnSpan(_targets,wrapTabs?4:1);
        _searchBand.Visibility=!scene&&!(_compact&&_reading)?Visibility.Visible:Visibility.Collapsed;
        _scenarioSummaryBar.Visibility=scene&&_scenarioCompact&&sceneResult&&!_reading?Visibility.Visible:Visibility.Collapsed;
        _targets.Visibility=_compact&&_reading||_scenarioCompact&&scene&&_reading?Visibility.Collapsed:Visibility.Visible;
        _filter.Visibility=!scene&&_conditionsNeedPage&&!_conditionPage?Visibility.Visible:Visibility.Collapsed;
        _cardSize.Visibility=scene?Visibility.Collapsed:Visibility.Visible;
        _listPanel.Visibility=(scene?sceneResult&&!_reading:!_conditionPage&&(!_compact||!_reading))?Visibility.Visible:Visibility.Collapsed;
        _detailPane.Visibility=(scene?_reading&&!sceneConditions||_reading&&split:!_conditionPage&&(!_compact||_reading))?Visibility.Visible:Visibility.Collapsed;
        // Keep the normal split while a short viewport uses the separate condition page.
        bool labelShown=width>=1080;
        if(_refreshLabelShown!=labelShown)
        {
            _refreshLabelShown=labelShown;_refresh.Width=labelShown?double.NaN:IconSize;_refresh.MinWidth=IconSize;
            _refresh.Padding=labelShown?new Thickness(10,6,10,6):new Thickness(0);
            if(labelShown)SetHeaderActionContent(_refresh,Symbol.Refresh,"情報を再確認");else _refresh.Content=ActionGlyph(Symbol.Refresh);
        }
        _refresh.IsEnabled=!_loadingCards&&!_scanningScenarios;
        if (_formsReady)
        {
            if (scene) UpdateScenarioSummary();
            else UpdateChips();
        }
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
        if (!CanRead(work) || !engine.HasCapability(ScenarioCachePages.AccessCapability)) return ([],false);
        var data = await engine.RequestAsync(EngineClient.WithEdit(EngineClient.WithScenario(ScenarioCachePages.Scope(new() { ["command"] = "scenario_card_definitions", ["inn_path"] = _innPath },_accessDebug), work), _editId), token);
        return await Task.Run(() => ParseCards(work, data), token);
    }

    private static (Card[] Cards, bool Partial) ParseCards(ScenarioView work, JsonNode data, bool lightweight = false)
    {
            var cards=new List<Card>();
            var ids=new HashSet<string>(StringComparer.Ordinal);
            bool partial=data["partial"]?.GetValue<bool>()==true;
            foreach (var row in data["cards"]!.AsArray().Concat(data["people"]?.AsArray() ?? new JsonArray()))
            {
                if(row is null)continue;
                if(!ids.Add(row["id"]!.GetValue<string>())) continue;
                cards.Add(new(work,row["id"]!.GetValue<string>(),row["kind"]!.GetValue<string>(),
                    row["name"]!.GetValue<string>(),row["description"]?.GetValue<string>() ?? "",row["level"]!.GetValue<int>(),
                    row["keycodes"]?.Deserialize<string[]>()??[],row["effect"]?.DeepClone(),row["max_uses"]?.GetValue<uint>(),row["members"]?.DeepClone() as JsonArray,
                    row["coupons"]?.Deserialize<string[]>(),row["owned"]?.GetValue<bool>(),row["cast_id"]?.GetValue<int>(), !lightweight));
                if(cards.Count>=250_000){partial=true;break;}
            }
            return (cards.ToArray(),partial);
    }

    private async Task<(WorkResult Work,bool Partial)> ReadWorkAsync(EngineConnection engine,ScenarioView work,ScenarioLibrary library,CancellationToken token)
    {
        if (!CanRead(work) || !engine.HasCapability(ScenarioCachePages.AccessCapability)) return (new(work,[],[],library.Get(work),TermsKnown:false),false);
        var result=await engine.RequestAsync(EngineClient.WithEdit(EngineClient.WithScenario(ScenarioCachePages.Scope(new(){["command"]="scenario_search_terms",["inn_path"]=_innPath},_accessDebug),work),_editId),token);
        return (new(work,result["fields"]?.Deserialize<Dictionary<string,string>>()??[],result["relations"]?.Deserialize<Dictionary<string,string>>()??[],library.Get(work)),result["partial"]?.GetValue<bool>()==true);
    }

    private void UpdateScanProgress(bool throttle = false)
    {
        if (_life.IsCancellationRequested) return;
        long now = Environment.TickCount64;
        if (throttle && now < _nextProgressUpdate) return;
        _nextProgressUpdate = now + 150;

        if (_queryLoading) { _scanProgress.Show("検索に必要な情報を取得中…"); _status.Text = "検索中…"; return; }
        if (_cacheScanActive)
        {
            string cacheOperation = _cacheHadSnapshot ? "シナリオの変更を確認中…" : "検索データを作成中…";
            _scanProgress.Show(cacheOperation);
            string cacheCount = _resultCount.Length == 0 ? "" : _resultCount + "　";
            string text = cacheCount + cacheOperation + (_cacheProcessed == 0 ? "" : $" {_cacheProcessed:N0}作品");
            bool FitsCache(string value) => FormSizing.TextWidth(value, _status.FontFamily, _status.FontSize) <= _statusWidth;
            _status.Text = FitsCache(text) ? text : FitsCache(cacheCount + "確認中…") ? cacheCount + "確認中…" : "確認中…";
            return;
        }

        bool needsWorks = _state.Target == 0 || (_state.Target == 2 && _state.PersonJoin);
        bool cards = _state.Target != 0 && !_cardsComplete && _loadingCards;
        bool works = needsWorks && !_worksComplete && _scanningScenarios;
        int total = _state.Works.Length;
        bool listing = total == 0 && _loadingCards && !_cardsComplete;
        var error = _catalogError ?? (needsWorks ? _scenarioErrorMessage : null);
        if (error is not null || !(listing || cards || works))
        {
            _scanProgress.Finish();
            _status.Text = error ?? _resultCount;
            return;
        }

        // Both scans visit the same works in the same order. A person with a
        // join condition is only verified as far as the slower scan has got.
        int processed = cards && works ? Math.Min(_cardScanCount, _workScanCount)
            : works ? _workScanCount : _cardScanCount;
        string operation = listing ? "作品一覧を確認中…" :
            works && _state.Target == 2 ? "加入の記述を調査中…" : "シナリオを調査中…";
        _scanProgress.Show(operation, processed, total);

        string count = _resultCount.Length == 0 ? "" : _resultCount + "　";
        string full = count + operation + (listing ? "" : $" {processed:N0} / {total:N0}作品");
        bool Fits(string text) => FormSizing.TextWidth(text, _status.FontFamily, _status.FontSize) <= _statusWidth;
        string brief = listing ? "確認中…" : "調査中…";
        _status.Text = Fits(full) ? full : Fits(count + brief) ? count + brief : brief;
    }

    private async Task LoadAsync(bool force = false)
    {
        var token = _life.Token;
        _perf.Mark("load_start", TargetName, 0, false);
        if(force){ClearPartialDetails(); _logicalQuery=null;}
        _loadingCards = true; _cardsComplete = _worksComplete = false;
        _state.CardsComplete = _state.ScenariosComplete = false;
        _cacheHadSnapshot = _state.CacheRecords.Count > 0; _cacheProcessed = 0;
        _cacheScanActive = _cacheHadSnapshot; ArrangePanes();
        ++_refreshGeneration;
        _cardScanCount = _workScanCount = 0;
        _catalogError = _scenarioErrorMessage = null;
        _resultCount = "";
        UpdateScanProgress();
        if (_cacheHadSnapshot && !_state.ListFirst) Refresh();
        try
        {
            await using var engine = await _preparedCatalogue.TakeAsync(token);
            var root = _state.Scope!.Directory;
            _accessSupported = engine.HasCapability(ScenarioCachePages.AccessCapability) && engine.Supports("scenario_card_definitions") && engine.Supports("scenario_search_terms");
            if (!_accessSupported) { _state.CacheRecords.Clear(); _state.Definitions.Clear(); _state.Terms.Clear(); _state.SelectedDetails.Clear(); _state.Cards=[]; _state.Scenarios=null; _state.Works=[]; _cards.ItemsSource=null; _works.ItemsSource=null; _detail.Content=null; _art.Clear(); }
            bool listFirst = engine.HasCapability(ScenarioCachePages.ListCapability) || !_accessSupported;
            _perf.Mark("engine_ready", TargetName, 0, false);
            if (_state.ListFirst != listFirst) { _state.CacheRecords.Clear(); _state.Cards = null; _state.Scenarios = null; _state.Works = []; _state.ListFirst = listFirst; }
            if (engine.HasCapability(ScenarioCachePages.Capability))
            {
                await LoadCachePagesAsync(engine, root, force, token, listFirst);
                if (!_accessSupported) _catalogError = "作品内の検索には新しいエンジンが必要です。";
                return;
            }
            if (!_accessSupported)
            {
                var publicWorks = await ReadCatalogAsync(engine,root,token,_=>Task.CompletedTask);
                token.ThrowIfCancellationRequested();
                var library = ScenarioLibrary.Load();
                _state.Works = publicWorks.Where(w=>!w.Unreadable && w.RequirementsMet==true).ToArray();
                _state.Scenarios = _state.Works.Select(w=>new WorkResult(w,[],[],library.Get(w),TermsKnown:false)).ToArray();
                _state.Cards = []; _cardsComplete=_worksComplete=_state.CardsComplete=_state.ScenariosComplete=true;
                _catalogError = "作品内の検索には新しいエンジンが必要です。";
                Refresh(); return;
            }
            _cacheScanActive = false; _legacyScanActive = true;
            _state.CacheRecords.Clear(); _state.Works=[]; _state.Cards=null; _state.Scenarios=null;
            _state.Incomplete=_state.ScenarioIncomplete=0; _art.Clear();
            _cards.ItemsSource=null; _works.ItemsSource=null; _detail.Content=null; _detailIdentity=null;
            _detailFooter.Visibility=Visibility.Collapsed; _detailActions.Children.Clear(); _empty.Visibility=Visibility.Collapsed;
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
            UpdateScanProgress();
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
                if (_state.Target != 0) UpdateScanProgress(throttle: true);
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
        catch (Exception error) { if (!token.IsCancellationRequested) _catalogError = "情報屋の調査を中断しました。" + ErrorMessages.Describe(error); }
        finally { _loadingCards = false; _legacyScanActive = _cacheScanActive = false; if(!token.IsCancellationRequested) { UpdateScanProgress(); ArrangePanes(); } }
    }

    private async void Refresh()
    {
        if (_switchingTarget) return;
        if (_state.Target == 0) { RefreshScenarios(); return; }
        string? selected = _state.Selected;
        _state.Queries[_state.Target] = _applied; _state.Sorts[_state.Target] = _sort.SelectedIndex;
        if (_state.Target == 1) _state.Query = _applied;
        if (_state.Target == 1) _state.Sort = _sort.SelectedIndex;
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
        int queryMissing=0;
        if (_state.ListFirst)
        {
            PrepareQuery(viewKey);
            bool definitions=words.Length>0 || target==1 && (user>0 || conditions.Physical>=0 || conditions.Mental!=0 || conditions.Keycode.Length>0 || conditions.Motion.Length>0 || conditions.Target>=0 || conditions.All || conditions.ExcludeOwned) || target==2 && coupon.Length>0;
            bool terms=target==2 && join;
            var cheap=conditions with { Physical=-1,Mental=0,Keycode="",Motion="",Target=-1,All=false,ExcludeOwned=false };
            var candidates=await Task.Run(()=>cards.Where(c=>target==2 ? c.Kind=="person" && (personWork.Length==0 || c.Work.Name.Contains(personWork,StringComparison.CurrentCultureIgnoreCase)) : c.Kind!="person" && (kind is null || c.Kind==kind) && cheap.Matches(c)).ToArray());
            if(generation!=_refreshGeneration || _life.IsCancellationRequested)return;
            if((definitions||terms) && _renderedCardQuery!=viewKey && candidates.Any(c=>definitions&&!_state.Definitions.ContainsKey(WorkKey(c.Work))||terms&&!_state.Terms.ContainsKey(WorkKey(c.Work)))) HideQueryResults();
            await FetchQueryAsync(candidates.Select(c=>c.Work).ToArray(),definitions,terms,generation);
            if(generation!=_refreshGeneration || _life.IsCancellationRequested)return;
            if(definitions || terms)
            {
                queryMissing=candidates.Select(c=>c.Work).DistinctBy(WorkKey).Count(w=>definitions&&(!_state.Definitions.ContainsKey(WorkKey(w))||_state.PartialDefinitions.Contains(WorkKey(w))) || terms&&(!_state.Terms.ContainsKey(WorkKey(w))||_state.PartialTerms.Contains(WorkKey(w))));
                if(definitions)
                {
                    var details=candidates.Select(c=>c.Work).DistinctBy(WorkKey).SelectMany(w=>_state.Definitions.GetValueOrDefault(WorkKey(w))??[]).ToDictionary(CardKey,StringComparer.Ordinal);
                    cards=candidates.Select(c=>details.GetValueOrDefault(CardKey(c))).OfType<Card>().ToArray();
                }
                else cards=candidates;
                if(terms)joinWorks=_state.Terms.Values.ToArray();
            }
        }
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
            if(offset is double value && sameSearch)scroll?.ChangeView(null,value,null,true);
            else if(_cards.SelectedItem is Card current)_cards.ScrollIntoView(current);
            if(focused) RestoreListFocus();
        }
        if(_cards.SelectedItem is Card picked && (_cardsComplete || selected is null || rows.Any(c=>c.Identity==selected))) { _state.Selected=picked.Identity; _state.Selections[target]=picked.Identity; }
        else if(_cardsComplete) { _state.Selected=null; _state.Selections[target]=null; }
        if(!ReferenceEquals(beforeSelection,_cards.SelectedItem) || !sameRows&&!appended)
            foreach(var pair in _realized.ToArray()) { if(pair.Value.TryGetTarget(out var face)) face.SetState(selected:ReferenceEquals(pair.Key,_cards.SelectedItem)); else _realized.Remove(pair.Key); }
        _renderedCardQuery=viewKey; _renderedTarget=target;_renderedQuery=_applied;
        if (_reading && _cards.SelectedItem is null) { _reading = false; ArrangePanes(); }
        ShowEmpty(rows.Length, !_cardsComplete || target==2 && join && !_worksComplete, queryMissing);UpdateConditionCounts(rows.Length,scanning);
        string partial = _state.Incomplete > 0 ? $"（{_state.Incomplete}作品に未解析部分あり）" : "";
        if (target == 2 && join && _state.ScenarioIncomplete > 0)
            partial += $"（加入の記述に未解析部分あり・{_state.ScenarioIncomplete}作品）";
        _resultCount = $"{rows.Length}{(target == 2 ? "人" : "枚")}{partial}" + (queryMissing>0?$"（{queryMissing}作品の検索情報は未確認）":"");
        if (_state.ListFirst) _perf.Ready(DispatcherQueue,TargetName,rows.Length,!scanning&&queryMissing==0&&_state.Incomplete==0);
        UpdateScanProgress();
        if(!scanning&&_pendingTabView is { Identity: { } savedIdentity }&&!rows.Any(c=>c.Identity==savedIdentity))_pendingTabView=null;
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
                if (_state.ListFirst) await Task.Delay(100,current.Token);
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
            face.UseAccentSelection();
            _realized[card] = new(face);
            face.SetState(selected: ReferenceEquals(card, _cards.SelectedItem));
        }
        return face.Frame(width: width);
    }

    private async Task<ImageSource?> ArtworkAsync(Card card, CancellationToken token)
    {
        string artKey = card.Identity + "\0" + (card.Work.CacheVersion ?? card.Work.ArchiveRevision ?? "");
        if (_art.TryGetValue(artKey, out var cached)) return cached;
        await _artGate.WaitAsync(token);
        try
        {
            if (_art.TryGetValue(artKey, out cached)) return cached;
            if (!CanRead(card.Work)) return null;
            await using var engine = await EngineConnection.StartAsync(token);
            if (!engine.HasCapability(ScenarioCachePages.AccessCapability)) return null;
            var data = await engine.RequestAsync(EngineClient.WithEdit(EngineClient.WithScenario(ScenarioCachePages.Scope(new()
            {
                ["command"] = "scenario_card_definitions", ["definition_id"] = card.Id, ["inn_path"] = _innPath
            }, _accessDebug), card.Work), _editId), token);
            var bytes = (data[card.Kind == "person" ? "people" : "cards"]!.AsArray()[0])?["image"]?.AsArray().Select(n => n!.GetValue<byte>()).ToArray();
            ImageSource? art = bytes is { Length: > 0 } ? await ScenarioImages.ReadCardArtAsync(new MemoryStream(bytes), 150, cardMask: true) : null;
            if (_art.Count >= 128) _art.Remove(_art.Keys.First());
            _art[artKey] = art;
            return art;
        }
        catch (EngineFailure error) when (error.Code == "scenario.source_changed")
        {
            if (!_loadingCards && !_life.IsCancellationRequested) _ = LoadAsync();
            return null;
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

    private void UpdateTargetControls()
    {
        if(_targets.SelectedItem!=_targets.Items[_state.Target])_targets.SelectedItem=_targets.Items[_state.Target];
        _works.Visibility=_state.Target==0?Visibility.Visible:Visibility.Collapsed;
        _cards.Visibility=_state.Target==0?Visibility.Collapsed:Visibility.Visible;
        string hint=_state.Target==2?"人物名・解説を検索":"カード名・解説を検索";
        _search.PlaceholderText=hint;AutomationProperties.SetName(_search,hint);
    }
    private void SwitchTarget(int next)
    {
        if(next==_state.Target)return;
        _timer.Stop(); if(!_composing)ApplyInputs(false);_composing=false;SaveTabView();
        _switchingTarget=true;++_refreshGeneration; CancelQuery(); CancelSelectedDetail();
        if(_state.Target!=0)_state.Selections[_state.Target]=_state.Selected;
        _state.Sorts[_state.Target]=_sort.SelectedIndex;
        if(_state.Target==0&&_state.Reaction is { } route)
        {
            _state.Scenario=route.Criteria;_state.ScenarioInput=route.Draft;_state.Selections[0]=route.Selection;_state.Sorts[0]=route.Sort;
            _state.ScenarioShowResults=route.ShowResults;_state.Views[0]=route.View;_state.WorkConditionsExpanded=route.WorkConditionsExpanded;_state.ScenarioInternalExpanded=route.InternalExpanded;_state.ConditionOffsets[0]=route.ConditionOffset;
            _state.Reaction=null;
        }
        if(_pendingDetailReturn is { } pending&&pending.Target!=next)_pendingDetailReturn=null;
        _pendingTabView=_pendingDetailReturn is null?_state.Views[next]:null;
        _returnListOffset=null;_state.Target=next; _perf.Reset(); _perf.Mark("tab_start", TargetName, 0, false);
        _reading=_pendingTabView?.Reading??false;_conditionPage=_pendingTabView?.ConditionPage??false;
        if(next==0&&_state.Reaction is not null){_reading=false;_conditionPage=false;}
        _state.Selected=_state.Selections[next];_empty.Visibility=Visibility.Collapsed;
        _publishing=true;try{if(next==0)_works.ItemsSource=null;else _cards.ItemsSource=null;}finally{_publishing=false;}
        _detail.Content=null;_detailIdentity=null;_detailFooter.Visibility=Visibility.Collapsed;_detailActions.Children.Clear();_resultCount="";UpdateScanProgress();
        LoadInputs();_scenarioProperties.IsExpanded=_state.WorkConditionsExpanded;_scenarioInternal.IsExpanded=_state.ScenarioInternalExpanded;
        UpdateSortChoices(_state.Sorts[next]);UpdateTargetControls();ArrangePanes();_switchingTarget=false;ApplyInputs(false);RestoreConditionOffset();
        if(!_state.ListFirst&&next!=1&&_state.Works.Length>0&&!_worksComplete)_=LoadScenariosAsync();
        Refresh();
    }

    private async Task LoadScenariosAsync()
    {
        if (_state.ListFirst || _scanningScenarios || _worksComplete || _loadingCards && !_legacyScanActive) return;
        _scanningScenarios = true; _scenarioErrorMessage = null; UpdateScanProgress(); ArrangePanes();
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
                if (_state.Target != 1) UpdateScanProgress(throttle: true);
                if (i==0 || publish.ElapsedMilliseconds>=800) { _state.Scenarios=rows.ToArray(); _state.ScenarioIncomplete=incomplete; if(_state.Target!=1) Refresh(); publish.Restart(); }
            }
            token.ThrowIfCancellationRequested();
            _state.Scenarios = rows.ToArray(); _state.ScenarioIncomplete = incomplete; _state.ScenariosComplete=_worksComplete=true;
            if (_state.Target == 0) RefreshScenarios(); else if (_state.Target == 2) Refresh();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { if (!token.IsCancellationRequested) _scenarioErrorMessage = "作品の調査を中断しました。" + ErrorMessages.Describe(error); }
        finally { _scanningScenarios = false; if(!token.IsCancellationRequested) { UpdateScanProgress(); ArrangePanes(); } }
    }

    private string MatchReason(WorkResult result)=>_workMatches.TryGetValue(result.Work.Identity,out var matches)&&matches.Length>0
        ?"一致："+string.Join(" ／ ",matches.Select(m=>m.Label)):"";

    private async void RefreshScenarios()
    {
        _state.Sorts[0]=_sort.SelectedIndex;UpdateChips();
        if(_state.Scenarios is not { } works){if(!_loadingCards&&!_scanningScenarios&&_state.Cards is not null)_=LoadScenariosAsync();return;}
        int generation=++_refreshGeneration,sort=_sort.SelectedIndex;
        var criteria=_state.Scenario;var viewKey=new WorkQuery(sort,criteria);
        int queryMissing=0;
        if(_state.ListFirst)
        {
            PrepareQuery(viewKey);
            bool terms=criteria.All.Length>0||criteria.Card.Length>0||criteria.Dialogue.Length>0||criteria.Keycode.Length>0||criteria.Coupon.Length>0;
            var cheap=criteria with { All="", Card="", Dialogue="", Keycode="", Coupon="" };
            var candidates=await Task.Run(()=>works.Where(w=>MatchScenario(w,cheap) is not null).ToArray());
            if(generation!=_refreshGeneration||_life.IsCancellationRequested)return;
            if(terms && _renderedWorkQuery!=viewKey && candidates.Any(w=>CanRead(w.Work)&&!_state.Terms.ContainsKey(WorkKey(w.Work)))) HideQueryResults();
            await FetchQueryAsync(candidates.Select(w=>w.Work).ToArray(),false,terms,generation);
            if(generation!=_refreshGeneration||_life.IsCancellationRequested)return;
            if(terms)
            {
                queryMissing=candidates.Count(w=>CanRead(w.Work)&&(!_state.Terms.ContainsKey(WorkKey(w.Work))||_state.PartialTerms.Contains(WorkKey(w.Work))));
                works=candidates.Select(w=>CanRead(w.Work) && _state.Terms.GetValueOrDefault(WorkKey(w.Work)) is { } t?t with { Bookmark=w.Bookmark }:w).ToArray();
            }
        }
        var result=await Task.Run(()=>{
            var query=works.Select(w=>(Work:w,Matches:MatchScenario(w,criteria))).Where(x=>x.Matches is not null);
            var sorted=sort switch{1=>query.OrderBy(x=>x.Work.Work.LevelMin??uint.MaxValue).ThenBy(x=>x.Work.Name),
                2=>query.OrderByDescending(x=>x.Work.Bookmark.LastPlayed).ThenBy(x=>x.Work.Name),_=>query.OrderBy(x=>x.Work.Name)};
            var matched=sorted.ToArray();
            return (Rows:matched.Select(x=>x.Work).ToArray(),Matches:matched.ToDictionary(x=>x.Work.Work.Identity,x=>x.Matches!,StringComparer.Ordinal));
        });
        if(_life.IsCancellationRequested||generation!=_refreshGeneration||_state.Target!=0)return;
        var rows=result.Rows;_workMatches.Clear();foreach(var pair in result.Matches)_workMatches[pair.Key]=pair.Value;
        string? saved=_state.Selections[0];
        if(_reading&&saved is not null&&!rows.Any(r=>r.Work.Identity==saved)&&(_worksComplete||_renderedTarget==0&&_renderedWorkQuery!=viewKey&&_pendingDetailReturn is null)){_reading=false;ArrangePanes();}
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
            var scroll=_works.FindDescendant<ScrollViewer>(); double? offset=_renderedTarget==0&&sameQuery?scroll?.VerticalOffset:null;
            bool focused=XamlRoot is { } root && PadNavigation.Within(FocusManager.GetFocusedElement(root) as DependencyObject,_works);
            _publishing=true;
            try { _works.ItemsSource=new ObservableCollection<WorkResult>(rows); _works.SelectedItem=rows.FirstOrDefault(r=>r.Work.Identity==saved)??rows.FirstOrDefault(); }
            finally {_publishing=false;}
            if(offset is double value)scroll?.ChangeView(null,value,null,true);
            else if(_works.SelectedItem is WorkResult current)_works.ScrollIntoView(current);
            if(focused)RestoreListFocus();
        }
        if(_works.SelectedItem is WorkResult picked && (_worksComplete||saved is null||rows.Any(r=>r.Work.Identity==saved)))_state.Selections[0]=picked.Work.Identity; else if(_worksComplete)_state.Selections[0]=null;
        _renderedWorkQuery=viewKey; _renderedTarget=0;_renderedQuery=null;
        ShowEmpty(rows.Length,!_worksComplete,queryMissing);UpdateConditionCounts(rows.Length,!_worksComplete);
        _resultCount = $"{rows.Length}作品" + (_state.ScenarioIncomplete == 0 ? "" : $"（{_state.ScenarioIncomplete}作品に未解析部分あり）");
        if(queryMissing>0)_resultCount+=$"（{queryMissing}作品の検索情報は未確認）";
        if(_state.ListFirst)_perf.Ready(DispatcherQueue,TargetName,rows.Length,_worksComplete&&queryMissing==0);
        UpdateScanProgress();
        if(_worksComplete&&_pendingTabView is { Identity: { } savedIdentity }&&!rows.Any(r=>r.Work.Identity==savedIdentity))_pendingTabView=null;
        if(_worksComplete&&_pendingDetailReturn is { } pending&&pending.Target==0&&!rows.Any(r=>r.Work.Identity==pending.Identity))_pendingDetailReturn=null;
        ShowScenarioDetail();
    }

    private void ShowScenarioDetail()
    {
        if(_state.Target!=0)return;
        if(_works.SelectedItem is not WorkResult result){_detail.Content=null;_detailIdentity=null;_detailFooter.Visibility=Visibility.Collapsed;return;}
        if(ReferenceEquals(_detailIdentity,result)&&_detailCriteria==_state.Scenario)return;
        _detailIdentity=result;_detailCriteria=_state.Scenario;_detailExpanded=false;_revealedMatches.Clear();
        var work=result.Work;SetSourceAction(work,false);
        var stack=Stack(8,Heading(work.Name,27),Text(work.Author+"　"+work.Format+"　"+work.Level,17,Muted));
        string reason=MatchReason(result);if(reason.Length>0)stack.Children.Add(Text(reason,16));
        stack.Children.Add(Text(work.Description??"",19));
        if (!result.TermsKnown && !_state.ListFirst) stack.Children.Add(Text("作品内の検索情報は未確認です。", 15, Muted));
        stack.Padding=new Thickness(12);
        foreach(var match in _workMatches.GetValueOrDefault(work.Identity)??[])
        {
            if(match.Evidence is not string evidence)continue;
            var reveal=Button(match.Label+" の一致した記述を表示",ButtonRole.Standard);
            void Reveal()
            {
                reveal.Visibility=Visibility.Collapsed;_detailExpanded=true;_revealedMatches.Add(match.Label);
                var snippet=MatchingExcerpts(evidence,match.Query,match.Exact);
                stack.Children.Add(Stack(2, Text(match.Label,15,Muted),
                    Text(snippet.Length==0?"一致箇所はありません。":snippet,17)));
            }
            reveal.Click+=(_,_)=>Reveal();stack.Children.Add(reveal);
            if(_pendingDetailReturn is { } pending&&pending.Identity==work.Identity&&pending.Revealed?.Contains(match.Label)==true||_pendingTabView is { } view&&view.Identity==work.Identity&&view.Revealed?.Contains(match.Label)==true)Reveal();
        }
        _detail.Content=stack;_detail.ChangeView(null,0,null,true);
        RestoreDetailReturn(work.Identity);RestoreTabView(work.Identity);
    }

    private bool HasJoin(Card card) => HasJoin(card,_state.ListFirst ? _state.Terms.Values.ToArray() : _state.Scenarios);
    private static bool HasJoin(Card card, WorkResult[]? works) => card.CastId is int id && works is not null &&
        works.FirstOrDefault(w=>w.Work.Identity == card.Work.Identity && w.Work.CacheVersion == card.Work.CacheVersion)?.Relations.GetValueOrDefault("join_cast_id")?.Split('\n').Contains(id.ToString()) == true;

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
        var title=Heading(card.Name,25);
        var markedTitle=new Grid { ColumnSpacing=8 };
        markedTitle.ColumnDefinitions.Add(new() { Width=GridLength.Auto });markedTitle.ColumnDefinitions.Add(new());
        var stripe=new Border { Width=4, Height=24, Background=ActiveSelection, CornerRadius=new CornerRadius(2),
            VerticalAlignment=VerticalAlignment.Center, Visibility=UseContrastTheme?Visibility.Collapsed:Visibility.Visible };
        AutomationProperties.SetAccessibilityView(stripe,AccessibilityView.Raw);
        Put(markedTitle,stripe,0);Put(markedTitle,title,0,1);
        var info=Stack(4,markedTitle,Text(type+(card.Kind is "skill" or "person"?$"　Lv.{card.Level}":""),17,Muted));
        if(card.Kind!="person" && card.DetailsKnown)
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
        if (_state.Target == 0) return;
        if (_cards.SelectedItem is not Card card) { CancelSelectedDetail(); _detail.Content = null; _detailIdentity=null; _detailFooter.Visibility=Visibility.Collapsed; return; }
        if (_state.ListFirst && !card.DetailsKnown)
        {
            var full=CachedDefinition(card);
            if(full is null)
            {
                if(ReferenceEquals(_detailIdentity,card))return;
                _detailIdentity=card;SetSourceAction(card.Work,true);
                _detail.Content=Stack(8,DetailHeader(card),Text("詳細を取得中…",16,Muted));
                RequestSelectedDetail(card);return;
            }
            card=full;
        }
        CancelSelectedDetail();
        string key=_state.Target==1?_state.Conditions.Keycode:"";
        if(ReferenceEquals(_detailIdentity,card)&&_detailUser==_state.User&&_detailCardKey==key)return;
        _detailIdentity=card; _detailUser=_state.User; _detailCardKey=key;_detailExpanded=false;_revealedMatches.Clear(); SetSourceAction(card.Work,true);
        if (card.Kind == "person")
        {
            var content = Stack(8, DetailHeader(card),Text(card.Description,19),
                Text("登場人物の定義です。加入できるとは限りません。", 15, Muted));
            var reveal = Button("所持称号・加入の記述を表示", ButtonRole.Standard);
            async void Reveal()
            {
                reveal.Visibility = Visibility.Collapsed; _detailExpanded=true;
                if(_state.ListFirst && !_state.Terms.ContainsKey(WorkKey(card.Work)))
                {
                    try
                    {
                        await using var engine=await EngineConnection.StartAsync(_life.Token);
                        var (term,partial)=await ReadWorkAsync(engine,card.Work,new ScenarioLibrary(),_life.Token);
                        _state.Terms[WorkKey(card.Work)]=term;
                        if(partial)_state.PartialTerms.Add(WorkKey(card.Work));else _state.PartialTerms.Remove(WorkKey(card.Work));
                    }
                    catch(Exception error) when(error is not OutOfMemoryException) { }
                    if(_life.IsCancellationRequested || !ReferenceEquals(_detail.Content,content))return;
                }
                content.Children.Add(Text(string.Join("、", card.Coupons ?? []) + "\n" + (HasJoin(card) ? "加入命令の記述があります（加入可能とは限りません）。" : "加入の可否は未確認です。"), 17));
            }
            reveal.Click += (_, _) => Reveal();
            content.Children.Add(reveal);
            if(ShouldRestoreExpanded(card.Identity)||_pendingTabView is { Expanded:true } view&&view.Identity==card.Identity)Reveal();
            content.Padding = new Thickness(12); _detail.Content = content; _detail.ChangeView(null,0,null,true);
            RestoreDetailReturn(card.Identity);RestoreTabView(card.Identity); return;
        }
        var head = DetailHeader(card);
        var body=Stack(10,head);
        if(key.Length>0)body.Children.Add(Text("一致："+(card.Keycodes.Contains(key,StringComparer.Ordinal)?"キーコード":"カード名")+"："+key,15,Muted));
        body.Children.Add(Text(card.Description,19));body.Children.Add(FilterGroup("効果・対象",Text(EffectDetails(card),16)));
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
        body.Children.Add(Text(card.Owned == true ? "所有済み（出典・定義一致）" : card.Owned is null ? "所有状況は未確認です。" : "収録されているカードです。入手できるとは限りません。",15,Muted));
        body.Padding=new Thickness(12);_detail.Content=body;_detail.ChangeView(null,0,null,true);
        RestoreDetailReturn(card.Identity,reactionButton);RestoreTabView(card.Identity);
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
        _reading=_state.Target==0||_compact; if(_state.Target==0)_state.ScenarioShowResults=true;ArrangePanes();
        _returnListOffset=_compact||_state.Target==0?pending.ListOffset:null;
        var focus=reactionButton??_sourceAction;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>
        {
            if(_life.IsCancellationRequested || _state.Target!=pending.Target || SelectedIdentity!=identity)return;
            _detail.UpdateLayout();
            focus?.Focus(FocusState.Programmatic);
            _detail.ChangeView(null,pending.Offset,null,true);
            if(!_compact&&_state.Target!=0&&pending.ListOffset is double offset)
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

    private static string Range(object? min,object? max)=>min is null?max is null?"指定なし":$"{max}以下":max is null?$"{min}以上":$"{min}～{max}";

    private void ClearConditions()=>ClearActiveConditions(true);
    private void ClearActiveConditions(bool clearQuery)
    {
        if(_state.Target==0){_state.Scenario=new(All:clearQuery?"":_state.Scenario.All);_state.ScenarioInput=null;}
        else if(_state.Target==2){if(clearQuery)_state.Queries[2]="";_state.PersonCoupon=_state.PersonWork="";_state.PersonJoin=false;}
        else{if(clearQuery)_state.Query=_state.Queries[1]="";_state.Kind=_state.User=0;_state.Conditions=new();_state.CardInput=null;}
        LoadInputs();_timer.Stop();ApplyInputs();
    }
    private void UpdateScenarioSummary()
    {
        int count = _scenarioChips.Children.Count;
        bool compactSummary = count == 0 || _lastLayoutWidth < 560;
        _scenarioChipScroll.Visibility = compactSummary ? Visibility.Collapsed : Visibility.Visible;
        _scenarioSummary.Visibility = compactSummary ? Visibility.Visible : Visibility.Collapsed;
        _scenarioSummary.Text = count == 0 ? "条件指定なし" : $"条件 {count}件";
    }

    private void UpdateChips()
    {
        string signature=_state.Target switch{0=>$"0:{_state.Scenario}",2=>$"2:{_applied}:{_state.PersonCoupon}:{_state.PersonWork}:{_state.PersonJoin}",
            _=>$"1:{_applied}:{_state.Kind}:{_state.User}:{_state.Conditions}"};
        bool basicHidden = _quickControlsHidden && !_conditionPage;
        bool detailsHidden = basicHidden || !_cardDetails.IsExpanded;
        signature += $":{basicHidden}:{detailsHidden}:{_scenarioInternal.IsExpanded}:{_scenarioProperties.IsExpanded}";
        if(_chipSignature==signature)return;_chipSignature=signature;_chips.Children.Clear();_scenarioChips.Children.Clear();
        bool summarize = _state.Target == 0 || basicHidden;
        void Chip(string label,Action clear)
        {
            if (!summarize) return;
            var b=Button(label+" ×",ButtonRole.Standard,()=>{clear();LoadInputs();_timer.Stop();ApplyInputs();});
            AutomationProperties.SetName(b,label+" を解除");(_state.Target==0?_scenarioChips:_chips).Children.Add(b);
        }
        if(_state.Target==0)
        {
            var c=_state.Scenario;
            void Set(ScenarioCriteria value){_state.Scenario=value;_state.ScenarioInput=null;}
            if(c.All.Length>0)Chip("全体："+c.All,()=>Set(c with{All=""}));
            if(c.Title.Length>0)Chip("作品名："+c.Title,()=>Set(c with{Title=""}));
            if(c.Author.Length>0)Chip("作者："+c.Author,()=>Set(c with{Author=""}));
            if(c.Tags.Length>0)Chip("タグ："+c.Tags,()=>Set(c with{Tags=""}));
            if(c.Description.Length>0)Chip("貼紙："+c.Description,()=>Set(c with{Description=""}));
            if(c.Card.Length>0)Chip("収録カード："+c.Card,()=>Set(c with{Card=""}));
            if(c.Dialogue.Length>0)Chip("会話："+c.Dialogue,()=>Set(c with{Dialogue=""}));
            if(c.Keycode.Length>0)Chip(KeyRelations[c.KeyRelation]+"："+c.Keycode,()=>Set(c with{Keycode=""}));
            if(c.Coupon.Length>0)Chip(CouponRelations[c.CouponRelation]+"："+c.Coupon,()=>Set(c with{Coupon=""}));
            if(c.Min.HasValue||c.Max.HasValue)Chip("Lv."+Range(c.Min,c.Max),()=>Set(c with{Min=null,Max=null}));
            if(c.UnspecifiedLevel)Chip("レベル未設定",()=>Set(c with{UnspecifiedLevel=false}));
            if(c.Format>0)Chip(FormatLabels[c.Format],()=>Set(c with{Format=0}));
            if(c.Played>0)Chip(PlayedLabels[c.Played],()=>Set(c with{Played=0}));
            if(c.Favorite)Chip("お気に入り",()=>Set(c with{Favorite=false}));
            UpdateScenarioSummary();
            var internalValues=string.Join(" ／ ",new[]{c.Keycode.Length>0?KeyRelations[c.KeyRelation]+"："+c.Keycode:"",c.Coupon.Length>0?CouponRelations[c.CouponRelation]+"："+c.Coupon:"",c.Card,c.Dialogue}.Where(v=>v.Length>0));
            if(_scenarioInternal.Header is TextBlock it)it.Text="作品内の検索"+(!_scenarioInternal.IsExpanded && internalValues.Length>0?"　"+internalValues:"");
            if(_scenarioProperties.Header is TextBlock pt)
            {
                var properties=string.Join(" ／ ",new[]{c.Description.Length>0?"貼紙："+c.Description:"",c.Format>0?FormatLabels[c.Format]:"",c.Played>0?PlayedLabels[c.Played]:"",c.Favorite?"お気に入り":"",c.UnspecifiedLevel?"レベル未設定":""}.Where(v=>v.Length>0));
                pt.Text="作品の条件"+(!_scenarioProperties.IsExpanded && properties.Length>0?"　"+properties:"");
            }
        }
        else if(_state.Target==2)
        {
            if(_state.PersonCoupon.Length>0)Chip("称号："+_state.PersonCoupon,()=>_state.PersonCoupon="");
            if(_state.PersonWork.Length>0)Chip("登場作品："+_state.PersonWork,()=>_state.PersonWork="");
            if(_state.PersonJoin)Chip("加入の記述あり",()=>_state.PersonJoin=false);
        }
        else
        {
            var c=_state.Conditions;
            void Set(Filters value){_state.Conditions=value;_state.CardInput=null;}
            if(_state.Kind>0)Chip("種類："+new[]{"すべて","技能","アイテム","召喚獣"}[_state.Kind],()=>{_state.Kind=0;_state.CardInput=null;});
            if(_state.User>0)Chip("使用者："+_user.Items[_state.User],()=>{_state.User=0;_state.CardInput=null;});
            if(c.Min.HasValue||c.Max.HasValue)Chip("Lv."+Range(c.Min,c.Max),()=>Set(c with{Min=null,Max=null}));
            if(c.Motion.Length>0)Chip("効果："+EffectOptions.FirstOrDefault(e=>e.Key==c.Motion).Label,()=>Set(c with{Motion=""}));
            if(c.Keycode.Length>0)Chip("キーコード："+c.Keycode,()=>Set(c with{Keycode=""}));
            summarize = detailsHidden;
            if(c.Physical>=0)Chip(PhysicalLabels[c.Physical+1],()=>Set(c with{Physical=-1}));
            if(c.Mental!=0)Chip(MentalLabels[c.Mental>0?c.Mental:5-c.Mental],()=>Set(c with{Mental=0}));
            if(c.Work.Length>0)Chip("収録作品："+c.Work,()=>Set(c with{Work=""}));
            if(c.Target>=0)Chip(new[]{"対象なし","使用者","味方","敵","双方"}[c.Target],()=>Set(c with{Target=-1}));
            if(c.All)Chip("全体対象",()=>Set(c with{All=false}));
            if(c.ExcludeOwned)Chip("所有済みを除く",()=>Set(c with{ExcludeOwned=false}));
        }
        _clearAll.Visibility=_state.Target!=0&&(HasConditions()||_applied.Length>0)?Visibility.Visible:Visibility.Collapsed;
        _appliedConditions.Visibility=_state.Target!=0&&_chips.Children.Count>0?Visibility.Visible:Visibility.Collapsed;
    }
    private void UpdateFilterPrompt(int count)
    {
        if(_displayedFilterCount==count)return;
        _displayedFilterCount=count;_filterPrompt.ReplaceContent(count==0?"検索条件":$"検索条件 {count}");
    }

    private void ShowEmpty(int count,bool loading,int queryMissing=0)
    {
        _empty.Children.Clear();
        _empty.Visibility=count==0&&!loading?Visibility.Visible:Visibility.Collapsed;
        if(_empty.Visibility==Visibility.Visible)
        {
            if (_state.Target != 0 && !_accessDebug && !_state.Works.Any(CanRead) && _accessSupported)
            { _empty.Children.Add(Text("まだ調べる作品がありません。冒険を終えて宿に戻ると、情報が増えていきます。",18)); return; }
            bool incomplete=queryMissing>0||(_state.Target==0?_state.ScenarioIncomplete>0:_state.Incomplete>0);
            bool joinIncomplete = _state.Target == 2 && _state.PersonJoin && (_state.ScenarioIncomplete > 0 || queryMissing>0);
            _empty.Children.Add(Text(joinIncomplete ? "一致する人物は見つかりませんでした。加入に関する記述を確認できなかった作品があります。" : incomplete?"一致する情報は見つかりませんでした。未解析の作品があります。":$"条件に一致する{(_state.Target==0?"シナリオ":_state.Target==2?"人物":"カード")}がありません。",18));
            bool hasQuery=!string.IsNullOrWhiteSpace(_state.Target==0?_state.Scenario.All:_applied), hasConditions=HasConditions();
            _empty.Children.Add(Text(queryMissing>0?"情報を再確認してから、もう一度検索してください。":hasQuery&&hasConditions?"検索語を短くするか、絞り込み条件を減らしてみてください。":hasQuery?"検索語を短くしてみてください。":hasConditions?"絞り込み条件を減らしてみてください。":"収録されている情報がありません。",16,Muted));
            if(hasConditions)_empty.Children.Add(Button("絞り込みを解除",ButtonRole.Standard,()=>ClearActiveConditions(false)));
            if(hasQuery) _empty.Children.Add(Button("検索語を消す",ButtonRole.Standard,()=>{if(_state.Target==0){_state.Scenario=_state.Scenario with{All=""};_state.ScenarioInput=null;LoadInputs();}else _search.Text="";_timer.Stop();ApplyInputs();}));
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
            int index=line.IndexOf(word,StringComparison.CurrentCultureIgnoreCase);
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
        _state.Reaction=new(_state.Scenario,_state.ScenarioInput,_state.Selections[0],_state.Sorts[0],_state.ScenarioShowResults,_state.Views[0],
            _state.WorkConditionsExpanded,_state.ScenarioInternalExpanded,_state.ConditionOffsets[0],_state.Selected,_detail.VerticalOffset,ListOffset,code);
        _state.Scenario=new(Keycode:code,KeyRelation:0);_state.ScenarioInput=null;_state.Selections[0]=null;_state.Sorts[0]=0;
        _state.ScenarioShowResults=true;_state.Views[0]=null;_state.WorkConditionsExpanded=false;_state.ScenarioInternalExpanded=true;_state.ConditionOffsets[0]=0;
        SwitchTarget(0);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>{if(!_life.IsCancellationRequested&&_state.Target==0)RestoreListFocus();});
    }
    private bool HasConditions()=>_state.Target switch
    {
        0=>_state.Scenario!=new ScenarioCriteria(All:_state.Scenario.All,KeyRelation:_state.Scenario.KeyRelation,CouponRelation:_state.Scenario.CouponRelation),
        2=>_state.PersonCoupon.Length>0||_state.PersonWork.Length>0||_state.PersonJoin,
        _=>_state.Kind>0||_state.User>0||_state.Conditions.Count>0
    };

    private void SetSourceAction(ScenarioView work,bool showSource)
    {
        _detailActions.Children.Clear();_detailActions.ColumnDefinitions.Clear();
        var action=Button("貼紙を開く",ButtonRole.Primary,()=>
        {
            SaveTabView();
            if(SelectedIdentity is { } identity)
                _state.PosterReturn=new(_state.Target,identity,_detail.VerticalOffset,ListOffset,Expanded:_detailExpanded,Revealed:_revealedMatches.ToArray());
            _openWork(work,_state);
        },accessibleName:work.Name+" の貼紙を開く");
        _sourceAction=action;
        action.HorizontalAlignment=HorizontalAlignment.Right;
        FrameworkElement source;
        if(showSource){var text=Text(work.Name+"　"+work.Author,16,Ink);text.MaxLines=2;text.TextTrimming=TextTrimming.CharacterEllipsis;source=text;_scenarioBackToList=null;}
        else{_scenarioBackToList=Button("一覧に戻る",ButtonRole.Standard,Back);source=_scenarioBackToList;source.HorizontalAlignment=HorizontalAlignment.Left;}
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
        foreach(var label in new[]{lv,above,below})
            if(label.FontFamily.Source=="Yu Mincho")label.RenderTransform=new TranslateTransform{Y=Math.Round(label.FontSize*.10,1)};
        row.ColumnDefinitions[1].MaxWidth=low.MaxWidth;row.ColumnDefinitions[3].MaxWidth=high.MaxWidth;
        row.MaxWidth=low.MaxWidth+high.MaxWidth+20+new[]{lv,above,below}.Sum(l=>FormSizing.TextWidth(l.Text,l.FontFamily,l.FontSize));
        Put(row,lv,0,0);Put(row,low,0,1);Put(row,above,0,2);Put(row,high,0,3);Put(row,below,0,4);return row;
    }

    private static Grid FilterPair(string first,FrameworkElement a,string second,FrameworkElement b)
    {
        a.HorizontalAlignment=b.HorizontalAlignment=HorizontalAlignment.Stretch;
        a.MinWidth=b.MinWidth=0;
        return FitPair(Labeled(first,a),Labeled(second,b),b is ComboBox);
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

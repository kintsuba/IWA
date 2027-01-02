using CommunityToolkit.WinUI;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class BattlePanel : Grid
{
    private const double MinimumCardWidth = 64;
    private const double SixHandCardWidth = 72;
    private const double IntentGap = 1;
    private const double IntentTrailingGap = 3;
    private const double CardRowPadding = 3;
    private const double CardMarkerPadding = 18;
    private const double TableWidth = 1320;
    private readonly double _intentStripHeight;
    private readonly InnView _inn;
    private readonly Action<JsonObject> _send;
    private readonly Dictionary<int, ImageSource?> _enemyArt = [];
    private readonly Dictionary<int, CardView> _enemyCards = [];
    private HashSet<(int Id, int? Cast)> _visibleEnemies = [];
    private readonly Dictionary<int, CardView> _memberCards = [];
    private readonly Dictionary<int, CardView> _handCards = [];
    private readonly Dictionary<int, IntentView> _intents = [];
    private readonly StackPanel _enemies = CardRow();
    private readonly StackPanel _allies = CardRow();
    private readonly ScrollViewer _enemyScroll;
    private readonly ScrollViewer _allyScroll;
    private readonly Grid _layout;
    private readonly Canvas _roundLayer;
    private readonly StackPanel _table;
    private readonly StackPanel _hand = CardRow();
    private readonly TextBlock _handLabel = Text("", 16, Ink, role: FontRole.Status);
    private readonly Button _cancel;
    private readonly Button _round;
    private readonly Button _escape;
    private readonly StackPanel _actions;
    private readonly StackPanel _recentBattleLines = new() { Spacing = 1 };
    private readonly Button _recentBattleLog = new() { HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 18, 0),
        Padding = new Thickness(8, 4, 8, 4), Visibility = Visibility.Collapsed,
        Background = new SolidColorBrush(Windows.UI.Color.FromArgb(225, 49, 43, 39)), BorderThickness = new Thickness(0) };
    private readonly Queue<string> _recentResults = new();
    private int? _recentBattleId;
    private int _recentLineCount;
    internal Func<Task>? OpenBattleLog { get; set; }
    private readonly BattleRoundBadge _roundBadge;
    private readonly Border _shelf;
    private readonly Grid _handControls;
    private readonly ContentControl _content;
    private readonly Grid _entryCue = new() { Visibility = Visibility.Collapsed, Opacity = 0, IsHitTestVisible = false };
    private Storyboard? _entryMotion;
    private readonly Grid _board;
    private readonly Button _previousHand;
    private readonly Button _nextHand;
    private readonly ScrollViewer _handScroll;
    private readonly ScrollViewer _tableScroll;
    private readonly BattleTargetLines _targetLines = new();
    private FrameworkElement? _hoveredFighter;
    private FrameworkElement? _focusedFighter;
    private double _allyRouteGap;
    private double _fighterWidth = MinimumCardWidth;
    private double _handWidth = MinimumCardWidth;
    private JsonNode? _view;
    private int? _battleId;
    private int _member;
    private int? _pendingCard;
    private bool _confirmEscape;
    internal bool SelectionLocked { get; set; }

    internal BattlePanel(InnView inn, Action<JsonObject> send, bool roundCollapsed, Action<bool> saveRoundPreference)
    {
        _inn = inn;
        // Reserve an unclipped line at the largest action font, including text scaling.
        var intentSample = IntentLine("渾身の一撃 Ag", Ivory, 16);
        intentSample.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        // Preserve the previous reservation unless the card-caption font needs more room.
        var statusSample = Text("渾身の一撃 Ag", 16, Ivory, role: FontRole.Status);
        statusSample.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        _intentStripHeight = Math.Ceiling(Math.Max(intentSample.DesiredSize.Height, statusSample.DesiredSize.Height)) + 4;
        _send = send;
        Visibility = Visibility.Collapsed;
        AutomationProperties.SetName(this, "戦闘");
        AutomationProperties.SetAutomationId(_handLabel, "BattlePrompt");
        AutomationProperties.SetLiveSetting(_handLabel, AutomationLiveSetting.Polite);
        _roundBadge = new BattleRoundBadge(roundCollapsed, saveRoundPreference);

        _cancel = BattleButton("取消", "BattleCancelTarget", CancelTarget);
        _round = BattleButton("行動開始", "BattleStartRound", StartRound, primary: true);
        _escape = BattleButton("逃げる", "BattleEscape", Escape);
        _handScroll = ScrollCards(_hand, "手札");
        Button HandArrow(string label, int direction)
        {
            var arrow = StepIconButton(direction > 0, label, () =>
                _handScroll.ChangeView(Math.Clamp(_handScroll.HorizontalOffset + direction * (_handWidth + _hand.Spacing),
                    0, _handScroll.ScrollableWidth), null, null, disableAnimation: true));
            arrow.Foreground = Ink;
            return arrow;
        }
        _previousHand = HandArrow("前の手札を表示", -1);
        _nextHand = HandArrow("次の手札を表示", 1);
        _handScroll.ViewChanged += (_, _) => UpdateHandArrows();
        _handScroll.SizeChanged += (_, _) => UpdateHandArrows();
        _hand.SizeChanged += (_, _) => UpdateHandArrows();
        _actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
            Children = { _previousHand, _nextHand, _cancel, _escape, _round }
        };
        _hand.Spacing = 5;
        _handScroll.Margin = new Thickness(0, 5, 0, 5);
        var controls = _handControls = new Grid { ColumnSpacing = 8 };
        controls.ColumnDefinitions.Add(new ColumnDefinition());
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int row = 0; row < 2; row++)
            controls.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _handLabel.VerticalAlignment = VerticalAlignment.Center;
        _handLabel.MaxLines = 2;
        UiFonts.CompactBattleLine(_handLabel);
        controls.RowDefinitions[0].MinHeight = 44;
        _handLabel.TextTrimming = TextTrimming.CharacterEllipsis;
        SetColumn(_actions, 1);
        SetColumnSpan(_handScroll, 2);
        SetRow(_handScroll, 1);
        controls.Children.Add(_handLabel);
        controls.Children.Add(_handScroll);
        controls.Children.Add(_actions);
        _shelf = new Border
        {
            Background = FooterPaper, BorderBrush = FooterRule, BorderThickness = new Thickness(0, 2, 0, 0),
            Padding = new Thickness(10, 7, 10, 7), MaxWidth = TableWidth, Child = controls
        };
        _board = new Grid { RowSpacing = 5, Margin = new Thickness(14, 4, 14, 7) };
        _board.RowDefinitions.Add(new RowDefinition());
        _board.RowDefinitions.Add(new RowDefinition());
        _enemyScroll = ScrollCards(_enemies, "敵");
        _board.Children.Add(_enemyScroll);
        _allyScroll = ScrollCards(_allies, "味方");
        SetRow(_allyScroll, 1);
        _board.Children.Add(_allyScroll);
        SetRowSpan(_authoredArena, 2);
        _authoredArena.Children.Add(_authoredFighters);
        _board.Children.Add(_authoredArena);
        SetRowSpan(_targetLines, 2);
        _board.Children.Add(_targetLines);
        var cue = new CardFace("戦闘開始", Icon(Symbol.Flag)).Frame(width: 86);
        cue.HorizontalAlignment = HorizontalAlignment.Center;
        cue.VerticalAlignment = VerticalAlignment.Center;
        foreach (var label in cue.Children)
            AutomationProperties.SetAccessibilityView(label, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(cue, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(_entryCue, AccessibilityView.Raw);
        _entryCue.Children.Add(cue);
        SetRowSpan(_entryCue, 2);
        _board.Children.Add(_entryCue);
        _board.LayoutUpdated += (_, _) => _targetLines.Refresh();
        _enemyScroll.ViewChanged += (_, _) => _targetLines.Refresh();
        _allyScroll.ViewChanged += (_, _) => _targetLines.Refresh();
        _authoredFighters.LayoutUpdated += (_, _) => NotifyAuthoredLayoutChanged();
        _table = new StackPanel { Children = { _board } };
        _recentBattleLog.Foreground = Ivory;
        _recentBattleLog.Content = _recentBattleLines;
        InitializePadPrompts();
        AutomationProperties.SetAutomationId(_recentBattleLog, "CompactBattleLog");
        AutomationProperties.SetName(_recentBattleLog, "戦闘ログを開く");
        PadNavigation.Bind(_recentBattleLog, async () => { if (OpenBattleLog is not null) await OpenBattleLog(); });
        SizeChanged += (_, _) => RefreshRecentResults();
        LayoutUpdated += (_, _) =>
        {
            if (_recentLineCount != RecentLineCount()) RefreshRecentResults();
            else FitRecentLog();
        };
        _tableScroll = new ScrollViewer
        {
            Content = _table, MaxWidth = TableWidth, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        _shelf.SizeChanged += (_, _) => FitFighterCards();
        _tableScroll.SizeChanged += (_, _) =>
        {
            FitHand();
            FitFighterCards();
        };
        _layout = new Grid();
        _layout.RowDefinitions.Add(new RowDefinition());
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _layout.Children.Add(_tableScroll);
        // Canvas children do not contribute to measure: the round badge
        // always floats above the viewport, even in authored battles.
        _roundLayer = new Canvas { Children = { _roundBadge } };
        Canvas.SetZIndex(_roundLayer, 1);
        _layout.Children.Add(_roundLayer);
        _roundLayer.SizeChanged += (_, args) => _roundBadge.FitToWidth(args.NewSize.Width);
        _layout.SizeChanged += (_, _) => FitFighterCards();
        SetRow(_shelf, 1);
        _layout.Children.Add(_shelf);
        _content = new ContentControl
        {
            Content = _layout, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch, IsTabStop = false
        };
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Children.Add(_content);
        Canvas.SetZIndex(_recentBattleLog, 9);
        Children.Add(_recentBattleLog);
        Unloaded += (_, _) => EndEntryCue();

        KeyDown += (_, args) =>
        {
            if (args.Key != Windows.System.VirtualKey.Escape || _pendingCard is null && !_confirmEscape) return;
            args.Handled = true;
            CancelTarget();
        };
    }

    internal bool TryCancelTarget()
    {
        if (!Ready || SelectionLocked || !_content.IsEnabled || _pendingCard is null && !_confirmEscape) return false;
        CancelTarget();
        return true;
    }

    internal bool TryCancelTargetFromBlank(DependencyObject? source)
    {
        if (!Ready || _pendingCard is null) return false;
        for (; source is not null && source != this; source = VisualTreeHelper.GetParent(source))
        {
            if (source is ButtonBase or ScrollBar ||
                _enemyCards.Values.Concat(_memberCards.Values).Concat(_handCards.Values).Any(card => ReferenceEquals(card.Host, source)))
                return false;
        }
        return TryCancelTarget();
    }

    internal bool IsRoundToggleSource(DependencyObject? source) => _roundBadge.IsToggleSource(source);

    internal bool TryStartRoundFromKeyboard()
    {
        if (!Ready || SelectionLocked || !_content.IsEnabled || _pendingCard is not null || _confirmEscape ||
            _round.Visibility != Visibility.Visible || !_round.IsEnabled) return false;
        StartRound();
        return true;
    }

    private bool Ready => _view?["phase"]?.GetValue<string>() == "battle";
    private JsonNode?[] Enemies => Values(_view?["battle"]?["enemies"]);
    private JsonNode?[] Members => Values(_view?["skill_members"]);
    private JsonNode?[] Hand(int slot) => Values(Element(_view?["battle_hands"], slot));

    internal void InvalidateImageCache() => _enemyArt.Clear();

    internal void SetInputEnabled(bool enabled)
    {
        _content.IsEnabled = enabled;
        _padHints.Opacity = enabled ? 1 : .45;
        if (!enabled)
        {
            DetailInspector.CloseEnemyOwnedCards(this);
            EndEntryCue();
        }
    }

    private void EndEntryCue()
    {
        _entryMotion?.Stop();
        _entryMotion = null;
        _entryCue.Visibility = Visibility.Collapsed;
    }

    internal async Task DisplayAsync(JsonNode result, Func<JsonObject, Task<ImageSource?>> readArt,
        CancellationToken cancellation, bool resumed = false)
    {
        bool wasVisible = Visibility == Visibility.Visible;
        DetailInspector.CloseEnemyOwnedCards(this);
        EndEntryCue();
        _view = result;
        _pendingCard = null;
        _confirmEscape = false;
        _padField = false;
        _padHandIndex = 0;
        _padFocusPending = false;
        bool visible = result["battle"] is JsonObject;
        Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible)
        {
            _targetLines.SetRoutes([]);
            _battleId = null;
            _enemyArt.Clear();
            _visibleEnemies.Clear();
            _recentBattleLog.Visibility = Visibility.Collapsed;
            _recentResults.Clear(); _recentBattleId = null;
            SetAuthoredLayout(false);
            return;
        }

        int? id = result["battle"]?["id"]?.GetValue<int>();
        bool entered = !resumed && (!wasVisible || id != _battleId) && result["finished"]?.GetValue<bool>() != true;
        if (id != _battleId)
        {
            _battleId = id;
            _enemyArt.Clear();
            _visibleEnemies.Clear();
            _member = 0;
            _tableScroll.ChangeView(null, 0, null, disableAnimation: true);
        }
        foreach (var enemy in Enemies.OfType<JsonObject>())
        {
            if (enemy["cast_id"]?.GetValue<int>() is not int cast || _enemyArt.ContainsKey(cast)) continue;
            _enemyArt[cast] = await readArt(enemy);
            cancellation.ThrowIfCancellationRequested();
        }
        _roundBadge.Display(result["battle"]?["name"]?.GetValue<string>(), result["battle_round"]?.GetValue<int>());
        if (_recentBattleId != id) { _recentResults.Clear(); _recentBattleId = id; }
        RefreshRecentResults();
        var updates = ActionLines(result).ToArray();
        if (result["battle_escape"]?.GetValue<string>() == "failure") AddRecentResult(id, "逃走できませんでした。");
        else if (result["visual_events"] is not JsonArray timeline || !timeline.Any(e => e?["kind"]?.GetValue<string>() is "card_use" or "card_result"))
            foreach (var line in updates) AddRecentResult(id, line);
        if (Ready && Hand(_member).Length == 0)
        {
            int next = Enumerable.Range(0, Members.Length).FirstOrDefault(slot => Hand(slot).Length > 0, -1);
            if (next >= 0) _member = next;
        }
        SetTargetingLayout(false);
        _shelf.Visibility = Ready ? Visibility.Visible : Visibility.Collapsed;
        IsHitTestVisible = Ready;
        RebuildFighters(animateNew: !resumed);
        RebuildHand();
        RefreshSelection();
        if (entered && CardMotion.Enabled)
        {
            _entryCue.Visibility = Visibility.Visible;
            var motion = CardMotion.Encounter(_entryCue, (Grid)_entryCue.Children[0]);
            _entryMotion = motion;
            motion.Completed += (_, _) =>
            {
                if (ReferenceEquals(_entryMotion, motion)) EndEntryCue();
            };
            motion.Begin();
        }
    }

    internal bool ApplyOrders(JsonNode result)
    {
        if (!Ready || result["phase"]?.GetValue<string>() != "battle" ||
            result["finished"]?.GetValue<bool>() == true ||
            !JsonNode.DeepEquals(_view?["battle_round"], result["battle_round"]) ||
            !JsonNode.DeepEquals(_view?["battle"], result["battle"]) ||
            !JsonNode.DeepEquals(_view?["skill_members"], result["skill_members"]) ||
            !JsonNode.DeepEquals(_view?["battle_hands"], result["battle_hands"])) return false;

        DetailInspector.CloseEnemyOwnedCards(this);
        _view = result;
        _pendingCard = null;
        _confirmEscape = false;
        RefreshSelection();
        return true;
    }

    internal IEnumerable<string> ActionLines(JsonNode result)
    {
        foreach (var action in Values(result["battle_actions"]))
        {
            if (action?["card"]?["name"]?.GetValue<string>() is not string card) continue;
            var actor = action["actor"];
            int id = actor?["id"]?.GetValue<int>() ?? -1;
            string? name = actor?["name"]?.GetValue<string>() ?? (actor?["side"]?.GetValue<string>() switch
            {
                "party" => MemberName(id, Element(result["skill_members"], id) ?? Element(_view?["skill_members"], id)),
                "enemy" => EnemyName(result, id) ?? EnemyName(_view, id),
                _ => null
            });
            yield return name is null ? card : $"{name}の「{card}」";
        }
    }

    internal void FocusCurrentAction()
    {
        if (!Ready) return;
        if (_pendingCard is not null) FocusTarget();
        else if (_padProfile is not null && !_confirmEscape)
        {
            _padFocusPending = true;
            TryPendingPadFocus();
        }
        else if (_memberCards.GetValueOrDefault(_member)?.Element is Button member) member.Focus(FocusState.Programmatic);
        else _round.Focus(FocusState.Programmatic);
    }

    // A cue may refer to a fighter that first appears later in the same reply.
    // Only the preceding, actually drawn battle can supply a name or anchor.
    internal void AddRecentResult(int? battleId, string line)
    {
        if (battleId is null || _battleId != battleId || Visibility != Visibility.Visible) return;
        if (_recentBattleId != battleId) { _recentResults.Clear(); _recentBattleId = battleId; }
        _recentResults.Enqueue(line);
        while (_recentResults.Count > 3) _recentResults.Dequeue();
        RefreshRecentResults();
    }

    private int RecentLineCount() => Math.Min(ActualWidth, XamlRoot?.Size.Width ?? ActualWidth) < 960 ? 1 : 3;

    private void RefreshRecentResults()
    {
        _recentBattleLines.Children.Clear();
        int count = _recentLineCount = RecentLineCount();

        foreach (var (line, index) in _recentResults.TakeLast(count).Select((line, index) => (line, index)))
        {
            var text = Text(line, 12, index == Math.Min(count, _recentResults.Count) - 1 ? Ivory : Brush(0xC2BEB5), role: FontRole.Status);
            text.FontWeight = index == Math.Min(count, _recentResults.Count) - 1 ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
            text.MaxLines = 1; text.TextTrimming = TextTrimming.CharacterEllipsis; text.TextWrapping = TextWrapping.NoWrap;
            _recentBattleLines.Children.Add(text);
        }
        FitRecentLog();
    }

    private void FitRecentLog()
    {
        // The log has no measure dependency on the table. Fold it away if the
        // upper-right gutter is occupied by a card (including authored layout).
        double width = Math.Clamp(ActualWidth * .27, 105, 300);
        double height = Math.Max(28, _recentBattleLines.Children.Count * UiFonts.Size(FontRole.Status, 16) + 10);
        if (IsLoaded && ActualWidth > 0)
        {
            foreach (var fighter in _enemyCards.Values.Concat(_memberCards.Values))
            {
                var card = fighter.Host;
                if (!card.IsLoaded || card.ActualWidth <= 0 || card.Visibility != Visibility.Visible) continue;
                var bounds = card.TransformToVisual(this).TransformBounds(new Windows.Foundation.Rect(0, 0, card.ActualWidth, card.ActualHeight));
                if (bounds.Top < height && bounds.Bottom > 0) width = Math.Min(width, ActualWidth - 22 - bounds.Right);
            }
        }
        bool show = Visibility == Visibility.Visible && _recentBattleLines.Children.Count > 0 && width >= 100;
        if (show && Math.Abs(_recentBattleLog.MaxWidth - width) > .5) _recentBattleLog.MaxWidth = width;
        var visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (_recentBattleLog.Visibility != visibility) _recentBattleLog.Visibility = visibility;
    }

    internal void ApplyCueStatus(string side, int id, JsonObject status)
    {
        var face = (side switch { "party" => _memberCards.GetValueOrDefault(id), "enemy" => _enemyCards.GetValueOrDefault(id), _ => null })?.Face;
        if (face is null) return;
        var publicStatus = FieldCardStatus.Read(new JsonObject { ["card_status"] = status.DeepClone() }, null);
        bool enemy = side == "enemy";
        bool exposed = enemy && (publicStatus.Segments.HasValue || publicStatus.Hp.HasValue);
        publicStatus.Apply(face, hiddenEnemy: enemy && !exposed && status["injury"] is not null, exposedEnemy: exposed);
    }

    internal bool MatchesCueBattle(int id) => _battleId == id && Visibility == Visibility.Visible;

    internal string? CueFighterName(string side, int id)
    {
        JsonNode? fighter = side switch
        {
            "party" => Members.ElementAtOrDefault(id),
            "enemy" => Enemies.FirstOrDefault(enemy => enemy?["id"]?.GetValue<int>() == id),
            _ => null
        };
        if (fighter is null || fighter["reversed"]?.GetValue<bool>() == true ||
            fighter["vanished"]?.GetValue<bool>() == true) return null;
        return side == "party" ? BattleMemberName(id) : BattleEnemyName(id);
    }

    internal FrameworkElement? CardForEffect(string side, int id) =>
        (side switch
        {
            "party" => _memberCards.GetValueOrDefault(id),
            "enemy" => _enemyCards.GetValueOrDefault(id),
            _ => null
        })?.Element;

    internal void ConcealDebugPresentation()
    {
        if (NumericDisplay.Debug || Visibility != Visibility.Visible) return;
        DetailInspector.CloseEnemyOwnedCards(this);
        foreach (var fighter in Enemies.OfType<JsonObject>())
        {
            int id = fighter["id"]?.GetValue<int>() ?? -1;
            if (!_enemyCards.TryGetValue(id, out var card) || fighter["debug_details"] is null) continue;
            bool reversed = fighter["reversed"]?.GetValue<bool>() == true;
            int? hp = fighter["hp"]?.GetValue<int>(), maximum = fighter["max_hp"]?.GetValue<int>();
            string injury = fighter["injury"]?.GetValue<string>() switch
            {
                "unconscious" => "意識不明", "heavy" => "重傷", "injured" => "負傷", _ => ""
            };
            bool exposed = !reversed && hp.HasValue && maximum is > 0;
            bool hidden = !exposed && !reversed && fighter["injury"] is not null;
            card.Face.ShowHealth(injury, hp, maximum, BattleEffect.Read(fighter),
                allowNumeric: !reversed, hiddenEnemy: hidden, exposedEnemy: exposed);
            if (!exposed && !CanReadOwnedCards(fighter))
                card.Face.HideInspectionAction();
            AutomationProperties.SetHelpText(card.Element, reversed ? "裏向きのカード" : injury);
            // The snapshot may still be on screen during an animation. Do
            // not permit a legacy details flyout to expose its prior summary.
            card.Host.ContextFlyout?.Hide();
            card.Host.ContextFlyout = null;
        }
    }

    internal void RefreshNumericDisplay(JsonNode? snapshot = null)
    {
        if (Visibility != Visibility.Visible || _view is not JsonObject view) return;
        if (snapshot is JsonObject)
        {
            // Hands may be absent while an authored dialogue interrupts the round.
            // Keep action orders and existing phase, and refresh only presentation records.
            foreach (var key in new[] { "battle", "battle_hands" })
                if (snapshot[key] is { } current) view[key] = current.DeepClone();
        }
        DetailInspector.CloseEnemyOwnedCards(this);
        RebuildFighters(animateNew: false);
        RebuildHand();
        RefreshSelection();
    }

    private void RebuildFighters(bool animateNew)
    {
        _hoveredFighter = _focusedFighter = null;
        UpdateRouteHighlight();
        _targetLines.SetRoutes([]);
        // Reserve the ally route area for the whole turn, so assigning an order cannot move the cards.
        int allyTargeters = Ready ? Enumerable.Range(0, Members.Length).Count(slot =>
            Element(_view?["battle_orders"], slot)?["target_member_slot"] is not null ||
            Hand(slot).Any(card => card?["target"]?.GetValue<string>() is "ally" or "either")) : 0;
        _allyRouteGap = BattleTargetLines.AllyRouteHeight(allyTargeters);
        _enemies.Children.Clear();
        _allies.Children.Clear();
        _authoredFighters.Children.Clear();
        foreach (var intent in _intents.Values)
            _authoredArena.Children.Remove(intent.Container);
        bool authored = UsesAuthoredLayout;
        SetAuthoredLayout(authored);
        if (authored) AddAuthoredCells();
        _enemyCards.Clear();
        _memberCards.Clear();
        _intents.Clear();
        var current = new HashSet<(int Id, int? Cast)>();
        var newlyVisible = new List<Grid>();
        foreach (var enemy in Enemies.OfType<JsonObject>())
        {
            int id = enemy["id"]!.GetValue<int>();
            int? cast = enemy["cast_id"]?.GetValue<int>();
            _enemyArt.TryGetValue(cast ?? -1, out var art);
            var enemyArt = enemy["portrait_slot"]?.GetValue<int>() is int portrait ? Portrait(portrait) :
                art is null ? Icon(Symbol.Flag) : ScenarioArtViewport.Cast(art) is { } legacy ? legacy :
                    new Image { Source = art, Stretch = Stretch.UniformToFill };
            var card = Fighter(enemy, BattleEnemyName(id), "敵", enemyArt, $"BattleEnemy{id}", () => ChooseTarget("enemy_id", id), enemy: true);
            card.Update(Ready, false, false);
            if (CanReadOwnedCards(enemy))
            {
                DetailInspector.Bind(card.Host, () => ShowEnemyOwnedCards(card.Host, id));
                card.Face.SetInspectionAction($"BattleEnemyInspect{id}", () => ShowEnemyOwnedCards(card.Host, id));
            }
            else if (enemy["reversed"]?.GetValue<bool>() != true)
            {
                DetailInspector.Bind(card.Host, () => ShowEnemyStats(card.Host, enemy, id));
                if (EnemyStats(enemy) is not null || enemy["hp"] is not null)
                    card.Face.SetInspectionAction($"BattleEnemyInspect{id}", () => ShowEnemyStats(card.Host, enemy, id));
            }
            _enemyCards.Add(id, card);
            if (authored)
            {
                Canvas.SetZIndex(card.Host, AdventureScreen.SceneLayerZ(enemy["layer"]?.GetValue<int>() ?? 100, card: true));
                _authoredFighters.Children.Add(card.Host);
            }
            else _enemies.Children.Add(card.Host);
            var key = (id, cast);
            current.Add(key);
            if (!_visibleEnemies.Contains(key)) newlyVisible.Add(card.Host);
            WatchFighter(card);
        }
        foreach (var (member, slot) in Members.Select((member, slot) => (member, slot)))
        {
            if (member is null || member["vanished"]?.GetValue<bool>() == true) continue;
            var card = Fighter(member, BattleMemberName(slot), "冒険者", Portrait(slot), $"BattleMember{slot}",
                () =>
                {
                    if (_pendingCard is null) OpenHand(slot);
                    else ChooseTarget("target_member_slot", slot);
                });
            card.Update(Ready, false, false);
            DetailInspector.Bind(card.Host, () => !SelectionLocked && InspectMember?.Invoke(card.Host, slot) == true);
            _memberCards.Add(slot, card);
            var unit = new StackPanel { Width = _fighterWidth };
            if (authored)
            {
                Canvas.SetZIndex(card.Host, AdventureScreen.SceneLayerZ(200, card: true));
                _authoredFighters.Children.Add(card.Host);
            }
            else unit.Children.Add(card.Host);
            if (Ready)
            {
                var intent = CreateIntent(slot);
                _intents.Add(slot, intent);
                if (authored) _authoredArena.Children.Add(intent.Container);
                else
                {
                    intent.Container.Margin = new Thickness(0, IntentGap, 0, IntentTrailingGap + _allyRouteGap);
                    unit.Children.Add(intent.Container);
                }
            }
            if (!authored) _allies.Children.Add(unit);
            WatchFighter(card);
        }
        FitFighterCards();
        _visibleEnemies = current;
        if (animateNew) CardMotion.Deal(newlyVisible);
    }

    internal Func<FrameworkElement, int, bool>? InspectMember { get; set; }

    private void RebuildHand()
    {
        _hand.Children.Clear();
        _handCards.Clear();
        if (!Ready) return;
        var hand = Hand(_member);
        var detailCards = hand.OfType<JsonObject>().Select(InspectorData.BattleCard).ToArray();
        var detailAnchors = new List<FrameworkElement>();
        int detailIndex = 0;
        foreach (var (card, handIndex) in hand.Select((card, index) => (card, index)))
        {
            if (card is not JsonObject entry) continue;
            string name = entry["name"]?.GetValue<string>() ?? "";
            string? kind = entry["kind"]?.GetValue<string>();
            string picture = (kind == "action" ? entry["id"]?.GetValue<int>() : null) switch
            {
                -1 => "ACTION7",
                >= 0 and <= 6 and var id => $"ACTION{id}",
                7 => "ACTION9",
                _ => ""
            };
            string? cardTarget = entry["target"]?.GetValue<string>();
            string category = kind switch { "skill" => "技能カード", "item" => "アイテムカード", "summon" or "beast" => "召喚獣カード", _ => "アクションカード" };
            string targetDetail = cardTarget switch
            {
                "enemy" => "対象　敵",
                "ally" => "対象　味方",
                "either" => "対象　敵または味方",
                "none" => "対象の指定なし",
                _ => "選択不可"
            };
            var source = kind == "skill" && entry["slot"]?.GetValue<int>() is int slot
                ? Element(Element(_view?["skill_members"], _member)?["skills"], slot) : entry;
            var uses = new CardUses(kind, source?["remaining_uses"]?.GetValue<uint>(),
                entry["max_uses"]?.GetValue<uint>(), entry["recycle"]?.GetValue<bool>() == true);
            string status = cardTarget is null ? "使用不可" : "";
            string details = $"{category}\n{targetDetail}";
            if (uses.Description.Length > 0) details += "\n" + uses.Description;
            var icon = kind switch { "skill" => Symbol.Favorite, "item" => Symbol.Library,
                "summon" or "beast" => Symbol.ShowBcc, _ => Symbol.Play };
            FrameworkElement art = ClassicPictures.HasPicture(picture)
                ? ClassicPictures.Picture(picture, Microsoft.UI.Composition.CompositionStretch.Uniform) : Icon(icon);
            if (entry["skin_image_base64"] is JsonValue encoded &&
                encoded.TryGetValue<string>(out string? imageText) && imageText is { Length: > 0 and <= 350000 })
            {
                var fallback = art;
                var layer = new Grid();
                layer.Children.Add(fallback);
                var custom = new Image { Stretch = Stretch.Uniform, IsHitTestVisible = false };
                layer.Children.Add(custom);
                bool started = false;
                custom.Loaded += async (_, _) =>
                {
                    if (started) return;
                    started = true;
                    try
                    {
                        using var stream = new MemoryStream(Convert.FromBase64String(imageText), writable: false);
                        custom.Source = await ScenarioImages.ReadCardArtAsync(stream, 132, cardMask: true);
                        if (custom.Source is not null) fallback.Visibility = Visibility.Collapsed;
                    }
                    catch (Exception error) { System.Diagnostics.Trace.TraceWarning("Skin action image: {0}", error.Message); }
                };
                art = layer;
            }
            var view = BattleCard(name, details, art, $"BattleCard{handIndex}",
                cardTarget is not null ? () => SelectCard(handIndex, cardTarget) : null, _handWidth, status: status, uses: uses, legacyDetails: false);
            int selected = detailIndex++;
            detailCards[selected] = detailCards[selected] with { Uses = uses };
            detailAnchors.Add(view.Host);
            DetailInspector.Bind(view.Host, () => !SelectionLocked &&
                DetailInspector.ShowCards(view.Host, detailCards, selected, i => detailAnchors.ElementAtOrDefault(i)));
            _handCards.Add(handIndex, view);
            _hand.Children.Add(view.Host);
        }
        FitHand();
    }

    private void RefreshSelection()
    {
        if (!Ready) return;
        var hand = Hand(_member);
        var pending = _pendingCard is int index ? hand.ElementAtOrDefault(index) : null;
        string? target = pending?["target"]?.GetValue<string>();
        var order = Element(_view?["battle_orders"], _member);
        int? orderedIndex = order?["hand_index"]?.GetValue<int>();
        foreach (var enemy in Enemies.OfType<JsonObject>())
        {
            int id = enemy["id"]!.GetValue<int>();
            bool allowed = target is "enemy" or "either" && enemy["reversed"]?.GetValue<bool>() != true &&
                (pending?["kind"]?.GetValue<string>() != "action" || pending?["skin_action"]?.GetValue<bool>() == true || enemy["targetable"]?.GetValue<bool>() == true);
            var card = _enemyCards[id];
            card.Update(pending is null || allowed, allowed, false);
            bool assigned = pending is null && order?["enemy_id"]?.GetValue<int>() == id;
            card.Face.SetBattleHighlights(false, false, assigned);
            card.Element.IsTabStop = allowed || (pending is null && HasIncomingOrder(id));
        }
        var members = Members;
        foreach (var (slot, card) in _memberCards)
        {
            var member = members[slot]!;
            bool allowed = target is "ally" or "either" && member["reversed"]?.GetValue<bool>() != true;
            card.Update(pending is null || allowed, allowed, slot == _member);
            bool assigned = pending is null && order?["target_member_slot"]?.GetValue<int>() == slot;
            card.Face.SetBattleHighlights(slot == _member, false, assigned);
            UpdateIntent(_intents[slot], slot, member, slot == _member ? pending : null);
        }
        foreach (var (indexInHand, card) in _handCards)
        {
            bool selected = (_pendingCard ?? orderedIndex) == indexInHand;
            card.Update(true, false, selected);
            card.Face.SetBattleHighlights(false, selected, false);
        }

        RefreshTargetLines();
        UpdateRouteHighlight();

        _cancel.Visibility = pending is not null ? Visibility.Visible : Visibility.Collapsed;
        _round.Visibility = pending is null ? Visibility.Visible : Visibility.Collapsed;
        _round.IsEnabled = pending is null && !_confirmEscape;
        _escape.Visibility = _view?["can_escape"]?.GetValue<bool>() == true && pending is null ? Visibility.Visible : Visibility.Collapsed;
        string escapeLabel = _confirmEscape ? "逃走を試みる" : "逃げる";
        if (_padEscapeLabel != escapeLabel)
        {
            _padEscapeLabel = escapeLabel;
            _escapePrompt.ReplaceContent(escapeLabel);
            AutomationProperties.SetName(_escape, escapeLabel);
        }
        _escapePrompt.SetAction(_confirmEscape ? PadAction.Accept : PadAction.Back);
        UpdatePadPrompts();
        if (_confirmEscape) _cancel.Visibility = Visibility.Visible;
        string cancelLabel = _confirmEscape ? "逃走確認を取り消す" : "対象選択を取り消す";
        AutomationProperties.SetName(_cancel, cancelLabel);
        string actor = BattleMemberName(_member);
        if (_confirmEscape)
            SetHandHeader("戦闘からの逃走を試みますか？");
        else if (hand.Length == 0)
            SetHandHeader($"{actor}は行動できません。");
        else
            SetHandHeader($"▼ {actor}の手札", DescribeOrder(_member, members.ElementAtOrDefault(_member), pending), targeting: pending is not null);
        SetTargetingLayout(pending is not null);
    }

    private sealed record OrderReadout(string Action, string? Target = null, bool Directed = false)
    {
        public string Description => Target is null ? Action : $"{Action}{(Directed ? " → " : "　·　")}{Target}";
    }

    private OrderReadout DescribeOrder(int slot, JsonNode? member, JsonNode? pending)
    {
        var order = Element(_view?["battle_orders"], slot);
        var hand = Hand(slot);
        var card = pending ?? (order?["hand_index"]?.GetValue<int>() is int index ? hand.ElementAtOrDefault(index) : null);
        if (card is null)
            return new(member?["active"]?.GetValue<bool>() == false || hand.Length == 0 ? "行動不可" : "未選択");
        string action = card["name"]?.GetValue<string>() ?? "カード";
        string? target = card["target"]?.GetValue<string>();
        if (pending is not null) return new(action, TargetPrompt(target));
        if (order?["enemy_id"]?.GetValue<int>() is int enemy)
            return new(action, CueFighterName("enemy", enemy) ?? "対象不明", true);
        if (order?["target_member_slot"]?.GetValue<int>() is int ally)
            return new(action, ally == slot ? "自分" : CueFighterName("party", ally) ?? "対象不明", true);
        // target=none is the public input contract for self, no-target and
        // whole-group cards. Do not infer a specific target from hidden stats.
        return target == "none" ? new(action, "対象の指定なし") : new(action, "対象未選択");
    }

    private void SetHandHeader(string title, OrderReadout? order = null, bool targeting = false)
    {
        _handLabel.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        _handLabel.Inlines.Clear();
        // The instruction must remain visible even if a long card or actor name
        // fills the two-line header at narrow widths and enlarged text sizes.
        if (targeting && order?.Target is string instruction)
        {
            _handLabel.Inlines.Add(new Run { Text = instruction, FontWeight = Microsoft.UI.Text.FontWeights.Bold });
            _handLabel.Inlines.Add(new Run { Text = "  │  ", Foreground = SelectionOutline });
        }
        _handLabel.Inlines.Add(new Run { Text = title });
        if (order is not null)
        {
            _handLabel.Inlines.Add(new Run { Text = "  │  ", Foreground = SelectionOutline });
            _handLabel.Inlines.Add(new Run { Text = order.Action });
            if (!targeting && order.Target is string target)
            {
                _handLabel.Inlines.Add(new Run { Text = order.Directed ? " → " : "　·　", Foreground = SelectionOutline });
                _handLabel.Inlines.Add(new Run { Text = target, FontWeight = Microsoft.UI.Text.FontWeights.Normal });
            }
        }
        string description = order is null ? title : $"{title}  │  {order.Description}";
        AutomationProperties.SetName(_handLabel, description);
    }

    private void SetTargetingLayout(bool targeting)
    {
        // Keep the selected card recognizable during target selection.
        _handScroll.Opacity = targeting ? 0.78 : 1;
        _handScroll.IsEnabled = !targeting;
        UpdateHandArrows();
    }

    private void UpdateHandArrows()
    {
        _previousHand.IsEnabled = _handScroll.IsEnabled && _handScroll.HorizontalOffset > 0.5;
        _nextHand.IsEnabled = _handScroll.IsEnabled &&
            _handScroll.HorizontalOffset < _handScroll.ScrollableWidth - 0.5;
    }

    private bool HasIncomingOrder(int enemy) =>
        Values(_view?["battle_orders"]).Any(order => order?["enemy_id"]?.GetValue<int>() == enemy);

    private void RefreshTargetLines()
    {
        var routes = new List<BattleTargetLines.Route>();
        foreach (var (slot, actor) in _memberCards.OrderBy(card => card.Key))
        {
            var order = Element(_view?["battle_orders"], slot);
            if (order?["enemy_id"]?.GetValue<int>() is int enemy && _enemyCards.TryGetValue(enemy, out var opponent))
                routes.Add(new(actor.Element, opponent.Element, IsAlly: false,
                    AuthoredBounds: UsesAuthoredLayout ? _authoredFighters : null));
            else if (order?["target_member_slot"]?.GetValue<int>() is int ally && _memberCards.TryGetValue(ally, out var companion))
                routes.Add(new(actor.Element, companion.Element, IsAlly: true,
                    ActorCaption: _intents.GetValueOrDefault(slot)?.Container,
                    TargetCaption: _intents.GetValueOrDefault(ally)?.Container));
        }
        _targetLines.SetRoutes(routes);
    }

    private void WatchFighter(CardView view)
    {
        var card = view.Element;
        void Enter(object sender, PointerRoutedEventArgs args)
        {
            if (_hoveredFighter == card || args.GetCurrentPoint(view.Host).IsInContact) return;
            _hoveredFighter = card;
            UpdateRouteHighlight();
        }
        view.Host.PointerEntered += Enter;
        view.Host.AddHandler(PointerMovedEvent, new PointerEventHandler(Enter), true);
        view.Host.PointerExited += (_, _) =>
        {
            if (_hoveredFighter == card) _hoveredFighter = null;
            UpdateRouteHighlight();
        };
        card.GotFocus += (_, _) =>
        {
            if (((Control)card).FocusState == FocusState.Keyboard) _focusedFighter = card;
            UpdateRouteHighlight();
        };
        card.LostFocus += (_, _) =>
        {
            if (_focusedFighter == card) _focusedFighter = null;
            UpdateRouteHighlight();
        };
    }

    private void UpdateRouteHighlight() => _targetLines.Highlight(_hoveredFighter ?? _focusedFighter ?? _memberCards.GetValueOrDefault(_member)?.Element);

    private sealed record IntentView(Border Container, TextBlock Action);

    private IntentView CreateIntent(int slot)
    {
        var label = IntentLine("", Ink, 14);
        var intent = new Border
        {
            Height = _intentStripHeight, Padding = new Thickness(3, 2, 3, 0),
            Background = BattleIntent, BorderThickness = new Thickness(0, 0, 0, 2),
            BorderBrush = Edge,
            Child = label
        };
        label.VerticalAlignment = VerticalAlignment.Center;
        intent.SizeChanged += (_, args) =>
        {
            double width = args.NewSize.Width;
            label.FontSize = UiFonts.Size(FontRole.CardCaption, Math.Clamp(width / 6, 10, 16));
        };
        AutomationProperties.SetAutomationId(label, $"BattleIntent{slot}");
        return new IntentView(intent, label);
    }

    private void UpdateIntent(IntentView view, int slot, JsonNode member, JsonNode? pending)
    {
        var order = DescribeOrder(slot, member, pending);
        view.Action.Text = order.Action;
        bool active=slot==_member;
        view.Container.Background = active ? (UseContrastTheme ? IntentSelected : ActiveSelectionBand) : BattleIntent;
        view.Container.BorderBrush = active ? (UseContrastTheme ? ModeSelectionOutline : ActiveSelection) : Edge;
        view.Action.Foreground = active ? (UseContrastTheme ? Brush(0x292721) : ActiveSelectionBandInk) : Ink;
        view.Action.FontWeight = slot == _member ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        // The board shows the route; retain its public destination in the accessible action name.
        AutomationProperties.SetName(view.Action, $"{BattleMemberName(slot)}　{order.Description}");
    }

    private static TextBlock IntentLine(string value, SolidColorBrush foreground, double size)
    {
        var label = Text(value, size, foreground, role: FontRole.CardCaption);
        label.TextWrapping = TextWrapping.NoWrap;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.TextAlignment = TextAlignment.Center;
        return label;
    }

    private void FitHand()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        // On short windows give the battlefield first claim on vertical space.
        // Keep the original hand card ratio and readable minimum; scroll rather
        // than shrinking below it. Reserve enough space for the selected lift.
        bool compact = ResponsiveLayout.Height(this, ActualHeight) < ResponsiveLayout.ShortHeight ||
            ResponsiveLayout.Width(this, ActualWidth) < 760;
        _shelf.MaxWidth = ActualWidth >= 1920 ? Math.Min(ActualWidth, 2000) : TableWidth;
        _shelf.Padding = compact ? new Thickness(10, 3, 10, 3) : new Thickness(10, 7, 10, 7);
        _handScroll.Margin = compact ? new Thickness(0, 1, 0, 2) : new Thickness(0, 5, 0, 5);
        _hand.Padding = new Thickness(CardRowPadding, compact ? 8 : CardMarkerPadding, CardRowPadding, CardRowPadding);
        _handControls.RowDefinitions[0].MinHeight = compact ? 36 : 44;
        double available = Math.Min(ActualWidth, _shelf.MaxWidth) - _shelf.Padding.Left - _shelf.Padding.Right;
        double battleReserve = 420 + 75 + _intentStripHeight + IntentGap + IntentTrailingGap + _allyRouteGap + 11;
        double heightLimit = Math.Min(ActualHeight * 0.165,
            Math.Max(100, (ActualHeight - battleReserve) / CardFace.HeightRatio));
        if (compact)
            heightLimit = Math.Min(heightLimit, Math.Clamp(MinimumCardWidth + (ActualHeight - 500) * 0.08, MinimumCardWidth, SixHandCardWidth));
        // Seven cards fit at the original card size when the width permits.
        // Keep the existing readable minimum and scroll extra cards when needed.
        bool fitSeven = Math.Min(WidthForRow(available, _hand, 7), heightLimit) >= SixHandCardWidth;
        bool fitSix = Math.Min(WidthForRow(available, _hand, 6), heightLimit) >= SixHandCardWidth;
        double rowWidth = WidthForRow(available, _hand, Math.Min(_hand.Children.Count, fitSeven ? 7 : fitSix ? 6 : 5));
        _handWidth = CardWidth(Math.Min(rowWidth, heightLimit));
        _previousHand.Visibility = _nextHand.Visibility =
            _padProfile is null && WidthForRow(available, _hand, _hand.Children.Count) < _handWidth ? Visibility.Visible : Visibility.Collapsed;
        foreach (var card in _handCards.Values) CardFace.Resize(card.Host, _handWidth);
        double scale = Math.Clamp(_handWidth / 96, 1, 1.35);
        _handLabel.FontSize = UiFonts.Size(FontRole.Status, 16 * scale);
        UiFonts.CompactBattleLine(_handLabel);
    }

    private void FitFighterCards()
    {
        if (_tableScroll.ActualHeight <= 0) return;
        if (UsesAuthoredLayout)
        {
            FitAuthoredFighters();
            return;
        }
        _board.RowDefinitions[1].Height = new GridLength(1, GridUnitType.Star);
        _board.RowSpacing = Ready ? Math.Clamp(_tableScroll.ActualHeight * 0.065, 28, 44) : 5;
        double height = _tableScroll.ActualHeight -
            _board.Margin.Top - _board.Margin.Bottom;
        double width = _tableScroll.ActualWidth - _board.Margin.Left - _board.Margin.Right;
        double enemyWidth = WidthForRow(width, _enemies, Math.Min(6, _enemies.Children.Count));
        double allyWidth = WidthForRow(width, _allies, _allies.Children.Count);
        double enemyPadding = FighterRowPadding(width, _enemies);
        double allyPadding = FighterRowPadding(width, _allies) + (Ready ? _intentStripHeight + IntentGap + IntentTrailingGap + _allyRouteGap : 0);
        double overhead = enemyPadding + allyPadding + _board.RowSpacing;
        _board.Height = Math.Max(height, 2 * CardFace.HeightFor(MinimumCardWidth, portrait: true) + overhead);
        _board.RowDefinitions[0].Height = new GridLength((_board.Height - overhead) / 2 + enemyPadding);
        double cardHeight = (_board.Height - overhead) / 2;
        _fighterWidth = CardWidth(Math.Min(Math.Min(enemyWidth, allyWidth), cardHeight / CardFace.CharacterHeightRatio));
        foreach (var card in _enemyCards.Values) CardFace.Resize(card.Host, _fighterWidth, portrait: true);
        foreach (var card in _memberCards.Values) CardFace.Resize(card.Host, _fighterWidth, portrait: true);
        foreach (var unit in _allies.Children.OfType<StackPanel>())
            unit.Width = _fighterWidth;
    }

    private static double WidthForRow(double available, StackPanel row, int count) =>
        count == 0 ? double.PositiveInfinity : (available - 2 * CardRowPadding - (count - 1) * row.Spacing) / count;

    private static double FighterRowPadding(double available, StackPanel row) =>
        CardMarkerPadding + CardRowPadding + (WidthForRow(available, row, row.Children.Count) < MinimumCardWidth ||
            row.Children.Count > 6 ? 16 : 0);

    private static double CardWidth(double desired) => desired >= CardFace.DefaultWidth
        ? CardFace.DefaultWidth
        : Math.Max(MinimumCardWidth, Math.Floor(desired));

    private void OpenHand(int slot)
    {
        if (SelectionLocked) return;
        if (_member != slot)
        {
            _padHandIndex = 0;
            _member = slot;
            RebuildHand();
        }
        _confirmEscape = false;
        _padField = false;
        RefreshSelection();
        if (_padDispatch && FocusPadHand()) return;
        if (_handCards.GetValueOrDefault(0)?.Element is Button card) card.Focus(ActionFocus);
        else FocusCurrentAction();
    }

    private void SelectCard(int index, string target)
    {
        if (SelectionLocked) return;
        _confirmEscape = false;
        _padHandIndex = index;
        if (target == "none")
        {
            Choose(index);
            return;
        }
        _pendingCard = index;
        RefreshSelection();
        FocusTarget();
    }

    private void FocusTarget()
    {
        var first = Buttons(_enemyCards).Concat(AllyButtons()).FirstOrDefault(button => button.IsEnabled);
        (first ?? _cancel).Focus(ActionFocus);
    }

    private void CancelTarget()
    {
        if (SelectionLocked) return;
        int? previous = _pendingCard;
        _pendingCard = null;
        _confirmEscape = false;
        RefreshSelection();
        if (_padDispatch && FocusPadHand()) return;
        if (previous is int index && _handCards.GetValueOrDefault(index)?.Element is Button card)
            card.Focus(ActionFocus);
        else _escape.Focus(ActionFocus);
    }

    private void ChooseTarget(string key, int id)
    {
        if (_pendingCard is int index) Choose(index, key, id);
    }

    private void Choose(int index, string? targetKey = null, int target = 0)
    {
        if (SelectionLocked) return;
        var request = new JsonObject { ["command"] = "set_battle_action", ["member_slot"] = _member, ["hand_index"] = index };
        if (targetKey is not null) request[targetKey] = target;
        _send(request);
    }

    private void StartRound() => _send(new JsonObject { ["command"] = "start_battle_round" });

    private void Escape()
    {
        if (SelectionLocked) return;
        if (_confirmEscape)
        {
            _send(new JsonObject { ["command"] = "escape_battle" });
            return;
        }
        _confirmEscape = true;
        RefreshSelection();
        (_padDispatch ? _escape : _cancel).Focus(ActionFocus);
    }

    private string MemberName(int slot, JsonNode? member) => member?["name"]?.GetValue<string>() ??
        _inn.Members.ElementAtOrDefault(slot) ?? "冒険者";

    private string BattleMemberName(int slot)
    {
        var members = Members;
        string name = MemberName(slot, members.ElementAtOrDefault(slot));
        var names = members.Select((member, index) => MemberName(index, member));
        return DistinguishName(name, slot, names);
    }

    private string BattleEnemyName(int id)
    {
        string name = EnemyName(_view, id) ?? "敵";
        return DistinguishName(name, id, Enemies.Select(enemy => enemy?["name"]?.GetValue<string>() ?? "敵"));
    }

    private static string DistinguishName(string name, int index, IEnumerable<string> names) =>
        names.Where(other => other == name).Take(2).Count() > 1 ? $"{index + 1}. {name}" : name;

    private FrameworkElement Portrait(int slot) => RegistrationScreen.PortraitPicture(_inn.MemberPortraits.ElementAtOrDefault(slot), Stretch.UniformToFill);

    private static string? EnemyName(JsonNode? result, int id) => Values(result?["battle"]?["enemies"])
        .FirstOrDefault(enemy => enemy?["id"]?.GetValue<int>() == id)?["name"]?.GetValue<string>();

    private static string TargetPrompt(string? target) => target switch
    {
        "ally" => "味方を選んでください",
        "enemy" => "敵を選んでください",
        _ => "対象を選んでください"
    };

    private static JsonArray? VisibleOwnedCards(JsonNode fighter) =>
        fighter["reversed"]?.GetValue<bool>() == true ? null :
        (NumericDisplay.Debug ? fighter["debug_details"]?["owned_cards"] as JsonArray : null) ??
        fighter["owned_cards"] as JsonArray;

    private static bool CanReadOwnedCards(JsonNode fighter) => VisibleOwnedCards(fighter) is not null;

    private static JsonObject? EnemyStats(JsonNode fighter)
    {
        if (!NumericDisplay.ShowNumbers || fighter["reversed"]?.GetValue<bool>() == true) return null;
        return NumericInspector.Read((NumericDisplay.Debug ? fighter["debug_details"]?["numeric_details"] : null) ??
            fighter["numeric_details"]);
    }

    private bool ShowEnemyStats(FrameworkElement anchor, JsonNode fighter, int id)
    {
        if (!Ready || SelectionLocked || !_content.IsEnabled || fighter["reversed"]?.GetValue<bool>() == true) return false;
        var numeric = EnemyStats(fighter);
        var debug = NumericDisplay.Debug ? fighter["debug_details"] as JsonObject : null;
        int? level = (debug?["level"] ?? fighter["level"])?.GetValue<int>();
        int? hp = (debug?["hp"] ?? fighter["hp"])?.GetValue<int>();
        int? max = (debug?["max_hp"] ?? fighter["max_hp"])?.GetValue<int>();
        bool exposed = fighter["hp"] is not null && fighter["max_hp"] is not null;
        string injury = fighter["injury"]?.GetValue<string>() switch
        {
            "unconscious" => "意識不明", "heavy" => "重傷", "injured" => "負傷", _ => ""
        };
        var health = HealthPresentation.Create(injury, hp, max, null, NumericDisplay.ShowNumbers,
            !exposed && fighter["injury"] is not null, exposed);
        if (health is { } life && !NumericDisplay.ShowNumbers && injury.Length == 0)
            health = life with { Label = "全快" };
        var conditions = BattleEffect.Read(fighter).Select(effect => effect.Detail).ToList();
        if (fighter["active"] is JsonValue active && active.TryGetValue<bool>(out var canAct) && exposed)
            conditions.Add(canAct ? "行動可能" : "行動不可");
        FrameworkElement Art() => fighter["portrait_slot"]?.GetValue<int>() is int slot ? Portrait(slot) :
            fighter["cast_id"]?.GetValue<int>() is int cast && _enemyArt.GetValueOrDefault(cast) is { } art
                ? (FrameworkElement?)ScenarioArtViewport.Status(art) ?? new Image { Source = art, Stretch = Stretch.Uniform } : Icon(Symbol.Flag);
        var person = new InspectorPerson(BattleEnemyName(id), NumericDisplay.ShowNumbers ? level : null, "",
            exposed ? "看破済み" : "", null, [], conditions.ToArray(), [], Numeric: numeric,
            EnemyArt: Art, EnemyHealth: health, EnemyDetails: true);
        return DetailInspector.ShowPeople(anchor, new[] { person }, 0, inspectionHighlight: InspectionHighlight(id));
    }

    private bool ShowEnemyOwnedCards(FrameworkElement anchor, int id)
    {
        if (!Ready || SelectionLocked || !_content.IsEnabled ||
            Enemies.FirstOrDefault(enemy => enemy?["id"]?.GetValue<int>() == id) is not JsonObject fighter ||
            VisibleOwnedCards(fighter) is not JsonArray owned) return false;

        string enemyName = BattleEnemyName(id);
        Action inspectStats = () => ShowEnemyStats(anchor, fighter, id);
        FrameworkElement? statusArt = fighter["portrait_slot"] is null &&
            IntegerCast(fighter["cast_id"]) is int cast && _enemyArt.GetValueOrDefault(cast) is { } source
            ? ScenarioArtViewport.Status(source) : null;
        // These are the enemy's owned cards, not its hand. No view here can send an engine action.
        int KindOrder(string? kind) => kind switch { "skill" => 0, "item" => 1, "beast" or "summon" => 2, _ => -1 };
        var entries = owned.OfType<JsonObject>()
            .Where(card => KindOrder(card["kind"]?.GetValue<string>()) >= 0)
            .OrderBy(card => KindOrder(card["kind"]?.GetValue<string>())).ToArray();
        if (entries.Length == 0)
            return DetailInspector.ShowEnemyOwnedCards(anchor, _shelf, enemyName, Text("所有カードはありません。", 15, Ink), statusArt, inspectStats, InspectionHighlight(id));

        var details = entries.Select(InspectorData.OwnedBattleCard).ToArray();
        var row = CardRow();
        row.Spacing = 5;
        row.Padding = _hand.Padding;
        var scroll = ScrollCards(row, "敵の所有カード");
        AutomationProperties.SetAutomationId(scroll, "EnemyOwnedScroll");
        var anchors = new List<FrameworkElement>();
        for (int i = 0; i < entries.Length; i++)
        {
            int index = i;
            var entry = entries[i];
            var detail = details[i];
            string? kind = entry["kind"]?.GetValue<string>();
            var uses = new CardUses(kind == "summon" ? "beast" : kind, CardCount(entry["remaining_uses"]),
                CardCount(entry["max_uses"]), entry["recycle"]?.GetValue<bool>() == true);
            var icon = kind switch { "skill" => Symbol.Favorite, "item" => Symbol.Library, _ => Symbol.ShowBcc };
            CardView? card = null;
            bool Inspect() => card is not null &&
                DetailInspector.ShowCards(card.Element, details, index, slot => anchors.ElementAtOrDefault(slot));
            var art = Icon(icon);
            art.Foreground = Ink;
            card = BattleCard(detail.Name, detail.Kind, art, $"EnemyOwnedCard{i}", () => Inspect(),
                _handWidth, uses: uses, legacyDetails: false);
            anchors.Add(card.Host);
            DetailInspector.Bind(card.Host, Inspect);
            row.Children.Add(card.Host);
        }
        scroll.SizeChanged += (_, _) =>
        {
            double width = CardWidth(Math.Min(_handWidth, WidthForRow(scroll.ActualWidth, row, Math.Min(6, entries.Length))));
            foreach (var card in anchors) CardFace.Resize(card, width);
        };
        return DetailInspector.ShowEnemyOwnedCards(anchor, _shelf, enemyName, scroll, statusArt, inspectStats, InspectionHighlight(id));

        static int? IntegerCast(JsonNode? value) =>
            value is JsonValue number && number.TryGetValue<int>(out int id) ? id : null;
    }

    private Action<bool>? InspectionHighlight(int id) => _enemyCards.TryGetValue(id, out var card) ? card.Face.SetInspection : null;

    private static uint? CardCount(JsonNode? value) =>
        value is JsonValue number && number.TryGetValue<uint>(out uint count) ? count : null;

    private CardView Fighter(JsonNode fighter, string name, string category, FrameworkElement art, string id, Action? click,
        bool enemy = false)
    {
        bool allowNumeric = !enemy || NumericDisplay.Debug || fighter["reversed"]?.GetValue<bool>() != true;
        var debug = enemy && NumericDisplay.Debug ? fighter["debug_details"] as JsonObject : null;
        int? hp = (debug?["hp"] ?? fighter["hp"])?.GetValue<int>();
        int? max = (debug?["max_hp"] ?? fighter["max_hp"])?.GetValue<int>();
        // Public status icons are independent of disclosure of enemy HP.
        bool disclosed = !enemy || (hp.HasValue && max is > 0);
        string injury = fighter["injury"]?.GetValue<string>() switch
        {
            "unconscious" => "意識不明", "heavy" => "重傷", "injured" => "負傷", "healthy" => "",
            _ => !disclosed ? "" : hp == 0 ? "意識不明" :
            hp is int current && max is int total && current < total
                ? current <= total / 5 ? "重傷" : "負傷" : ""
        };
        var effects = BattleEffect.Read(fighter);
        string condition = !disclosed ? "" : fighter["reversed"]?.GetValue<bool>() == true ? "反転" :
            fighter["active"]?.GetValue<bool>() == false && hp != 0 ? "行動不可" : "";
        string summary = string.Join("　", new[] { category, injury, condition }.Where(line => line.Length > 0));
        if (allowNumeric && NumericDisplay.ShowNumbers && hp.HasValue && max is > 0 &&
            !(enemy && fighter["reversed"]?.GetValue<bool>() == true)) summary += $"　HP {hp}/{max}";
        string? publicSummary = enemy && debug is not null && fighter["hp"] is null
            ? string.Join("　", new[] { category, injury }.Where(line => line.Length > 0)) : null;
        var view = BattleCard(name, summary, art, id, click, _fighterWidth, portrait: true, effects: effects,
            legacyDetails: enemy ? fighter["reversed"]?.GetValue<bool>() == true : InspectMember is null,
            publicDescription: publicSummary);
        bool reversed = fighter["reversed"]?.GetValue<bool>() == true;
        bool exposed = enemy && fighter["hp"] is not null && fighter["max_hp"] is not null && !reversed;
        bool hidden = enemy && !exposed && fighter["injury"] is not null && !reversed;
        if (!reversed || NumericDisplay.Debug)
            view.Face.ShowHealth(injury, hp, max, effects, allowNumeric, hiddenEnemy: hidden, exposedEnemy: exposed);
        return view;
    }

    private static CardView BattleCard(string name, string details, FrameworkElement art, string id, Action? click,
        double width, bool portrait = false, string status = "", CardUses uses = default,
        IReadOnlyList<BattleEffect>? effects = null, bool legacyDetails = true, string? publicDescription = null)
    {
        var face = new CardFace(name, art, portrait, status, uses: uses);
        Button? button = null;
        if (click is not null)
        {
            button = face.CreateButton();
            PadNavigation.Bind(button, click, id);
        }
        var host = face.Frame(button, width);
        FrameworkElement element = button is null ? face : button;
        AutomationProperties.SetAutomationId(element, id);
        if (legacyDetails) AttachCardDetails(host, name, details, effects);
        if (effects is { Count: > 0 })
            details = string.Join("\n", effects.Select(effect => effect.Detail).Prepend(details));
        var view = new CardView(host, element, face, details, publicDescription);
        view.Update(click is not null, false, false);
        return view;
    }

    private static void AttachCardDetails(Grid host, string name, string details, IReadOnlyList<BattleEffect>? effects)
    {
        var title = Text(name, 20, Ink, role: FontRole.Heading);
        AutomationProperties.SetAutomationId(title, "BattleCardDetailName");
        var body = Text(details, 15, Ink);
        AutomationProperties.SetAutomationId(body, "BattleCardDetailBody");
        var rows = new StackPanel { Spacing = 8, Children = { body } };
        var content = new StackPanel { MaxWidth = 290, Spacing = 6, Children = { title,
            new ScrollViewer { Content = rows, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } } };
        var presenter = new Style(typeof(FlyoutPresenter));
        presenter.Setters.Add(new Setter(Control.BackgroundProperty, PopupPaper));
        presenter.Setters.Add(new Setter(Control.BorderBrushProperty, Edge));
        presenter.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        presenter.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(13)));
        var flyout = new Flyout { Content = content, Placement = FlyoutPlacementMode.Top, FlyoutPresenterStyle = presenter };
        if (effects is { Count: > 0 })
            flyout.Opening += (_, _) =>
            {
                if (rows.Children.Count == 1)
                    foreach (var effect in effects) rows.Children.Add(effect.DetailRow());
            };
        host.ContextFlyout = flyout;
        host.AddHandler(RightTappedEvent, new RightTappedEventHandler((_, args) =>
        {
            args.Handled = true;
            flyout.ShowAt(host);
        }), true);
    }

    private sealed record CardView(Grid Host, FrameworkElement Element, CardFace Face, string Description, string? PublicDescription = null)
    {
        internal void Update(bool enabled, bool candidate, bool selected)
        {
            var button = Element as Button;
            if (button is not null && button.IsEnabled != enabled) button.IsEnabled = enabled;
            Face.SetState(unavailable: !enabled || button is null, selected: selected, target: candidate);
            string helpText = (!NumericDisplay.Debug && PublicDescription is not null ? PublicDescription : Description).Replace('\n', '　') + (selected ? "　選択中" : "") +
                (candidate ? "　対象に指定" : "");
            AutomationProperties.SetHelpText(Element, helpText);
        }
    }

    private static Button BattleButton(string label, string id, Action action, bool primary = false)
    {
        var button = Button(label, primary ? ButtonRole.Primary : ButtonRole.Standard, action);
        if (!primary)
        {
            button.Foreground = Ink;
            button.Resources["ButtonForegroundDisabled"] = Muted;
        }
        AutomationProperties.SetAutomationId(button, id);
        return button;
    }

    private IEnumerable<Button> AllyButtons() =>
        Buttons(_memberCards);

    private static IEnumerable<Button> Buttons(Dictionary<int, CardView> cards) =>
        cards.Values.Select(card => card.Element).OfType<Button>();

    private static StackPanel CardRow() => new()
    {
        Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center, Spacing = 7, Padding = new Thickness(CardRowPadding, CardMarkerPadding, CardRowPadding, CardRowPadding)
    };

    private static ScrollViewer ScrollCards(StackPanel row, string name)
    {
        var scroll = new ScrollViewer { Content = row, HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        AutomationProperties.SetName(scroll, name);
        return scroll;
    }

    private static JsonNode?[] Values(JsonNode? node) => node is JsonArray array ? array.ToArray() : [];
    private static JsonNode? Element(JsonNode? array, int index) =>
        array is JsonArray values && index >= 0 && index < values.Count ? values[index] : null;
}

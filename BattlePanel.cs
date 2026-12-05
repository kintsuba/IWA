using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class BattlePanel : Grid
{
    private const double MinimumCardWidth = 64;
    private const double IntentHeight = 46;
    private const double CardRowPadding = 3;
    private const double TableWidth = 1320;
    private static readonly SolidColorBrush CardEdge = Brush(0x5C4136);
    private static readonly SolidColorBrush SelectionEdge = Brush(0xCABCFF);
    private static readonly SolidColorBrush CandidateEdge = Brush(0xFFD566);

    private readonly InnView _inn;
    private readonly Action<JsonObject> _send;
    private readonly Dictionary<int, ImageSource?> _enemyArt = [];
    private readonly Dictionary<int, CardView> _enemyCards = [];
    private readonly Dictionary<int, CardView> _memberCards = [];
    private readonly Dictionary<int, CardView> _handCards = [];
    private readonly Dictionary<int, IntentView> _intents = [];
    private readonly StackPanel _enemies = CardRow();
    private readonly StackPanel _allies = CardRow();
    private readonly StackPanel _hand = CardRow();
    private readonly TextBlock _heading = Text("", 18, Ivory, display: true, role: FontRole.Heading);
    private readonly TextBlock _report = Text("", 14, Brush(0xE5CEAE), role: FontRole.Status);
    private readonly TextBlock _handLabel = Text("", 16, Ivory, role: FontRole.Status);
    private readonly Button _cancel;
    private readonly Button _round;
    private readonly Button _escape;
    private readonly StackPanel _actions;
    private readonly Border _banner;
    private readonly Border _shelf;
    private readonly ContentControl _content;
    private readonly Grid _board;
    private readonly Grid _table;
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

    internal BattlePanel(InnView inn, Action<JsonObject> send)
    {
        _inn = inn;
        _send = send;
        Visibility = Visibility.Collapsed;
        AutomationProperties.SetName(this, "戦闘");
        AutomationProperties.SetAutomationId(_handLabel, "BattlePrompt");
        AutomationProperties.SetLiveSetting(_handLabel, AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(_report, "BattleReport");
        AutomationProperties.SetLiveSetting(_report, AutomationLiveSetting.Polite);
        _report.MaxLines = 2;
        _report.TextTrimming = TextTrimming.CharacterEllipsis;
        _report.Visibility = Visibility.Collapsed;
        _report.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
            _report.Visibility = _report.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed);

        _cancel = BattleButton("対象選択を取り消す", "BattleCancelTarget", CancelTarget);
        _round = BattleButton("行動開始", "BattleStartRound", StartRound, primary: true);
        _escape = BattleButton("逃げる", "BattleEscape", Escape);
        _actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
            Children = { _cancel, _escape, _round }
        };
        _handScroll = ScrollCards(_hand, "手札");
        _handScroll.Margin = new Thickness(0, 5, 0, 5);
        var controls = new Grid { ColumnSpacing = 8 };
        controls.ColumnDefinitions.Add(new ColumnDefinition());
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int row = 0; row < 3; row++)
            controls.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        SetColumnSpan(_handLabel, 2);
        SetColumnSpan(_handScroll, 2);
        SetRow(_handScroll, 1);
        SetColumnSpan(_actions, 2);
        SetRow(_actions, 2);
        controls.Children.Add(_handLabel);
        controls.Children.Add(_handScroll);
        controls.Children.Add(_actions);
        _shelf = new Border
        {
            Background = Brush(0x2D263A), BorderBrush = Brush(0xAF8C61), BorderThickness = new Thickness(0, 2, 0, 0),
            Padding = new Thickness(14, 7, 14, 7), MaxWidth = TableWidth, Child = controls
        };
        var heading = new StackPanel { Spacing = 2, Children = { _heading, _report } };
        _banner = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Background = Brush(0x342B3D), BorderBrush = Brush(0xAD8F6B), BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(14, 5, 14, 5), Child = heading
        };
        _heading.TextAlignment = _report.TextAlignment = TextAlignment.Center;
        _board = new Grid { RowSpacing = 5, Margin = new Thickness(14, 4, 14, 7) };
        _board.RowDefinitions.Add(new RowDefinition());
        _board.RowDefinitions.Add(new RowDefinition());
        var enemies = ScrollCards(_enemies, "敵");
        _board.Children.Add(enemies);
        var allies = ScrollCards(_allies, "味方");
        SetRow(allies, 1);
        _board.Children.Add(allies);
        SetRowSpan(_targetLines, 2);
        _board.Children.Add(_targetLines);
        _board.LayoutUpdated += (_, _) => _targetLines.Refresh();
        enemies.ViewChanged += (_, _) => _targetLines.Refresh();
        allies.ViewChanged += (_, _) => _targetLines.Refresh();
        _table = new Grid();
        _table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _table.Children.Add(_banner);
        SetRow(_board, 1);
        _table.Children.Add(_board);
        SetRow(_shelf, 2);
        _table.Children.Add(_shelf);
        _tableScroll = new ScrollViewer
        {
            Content = _table, MaxWidth = TableWidth, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        _banner.SizeChanged += (_, _) => FitFighterCards();
        _shelf.SizeChanged += (_, _) => FitFighterCards();
        _tableScroll.SizeChanged += (_, _) =>
        {
            FitHand();
            FitFighterCards();
        };
        _content = new ContentControl
        {
            Content = _tableScroll, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch, IsTabStop = false
        };
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Children.Add(_content);

        KeyDown += (_, args) =>
        {
            if (args.Key != Windows.System.VirtualKey.Escape || _pendingCard is null && !_confirmEscape) return;
            args.Handled = true;
            CancelTarget();
        };
    }

    private bool Ready => _view?["phase"]?.GetValue<string>() == "battle";
    private JsonNode?[] Enemies => Values(_view?["battle"]?["enemies"]);
    private JsonNode?[] Members => Values(_view?["skill_members"]);
    private JsonNode?[] Hand(int slot) => Values(Element(_view?["battle_hands"], slot));

    internal void SetInputEnabled(bool enabled) => _content.IsEnabled = enabled;

    internal async Task DisplayAsync(JsonNode result, Func<JsonObject, Task<ImageSource?>> readArt, CancellationToken cancellation)
    {
        _view = result;
        _pendingCard = null;
        _confirmEscape = false;
        bool visible = result["battle"] is JsonObject;
        Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible)
        {
            _targetLines.SetRoutes([]);
            _battleId = null;
            _enemyArt.Clear();
            _report.Text = "";
            return;
        }

        int? id = result["battle"]?["id"]?.GetValue<int>();
        if (id != _battleId)
        {
            _battleId = id;
            _enemyArt.Clear();
            _member = 0;
            _report.Text = "";
            _tableScroll.ChangeView(null, 0, null, disableAnimation: true);
        }
        foreach (var enemy in Enemies.OfType<JsonObject>())
        {
            if (enemy["cast_id"]?.GetValue<int>() is not int cast || _enemyArt.ContainsKey(cast)) continue;
            _enemyArt[cast] = await readArt(enemy);
            cancellation.ThrowIfCancellationRequested();
        }
        string name = result["battle"]?["name"]?.GetValue<string>() ?? "";
        if (string.IsNullOrWhiteSpace(name)) name = "戦闘";
        _heading.Text = result["battle_round"]?.GetValue<int>() is int round ? $"{name}　·　第{round}ラウンド" : name;
        var updates = ActionLines(result).ToArray();
        if (result["battle_escape"]?.GetValue<string>() == "failure")
            _report.Text = "逃走できませんでした。";
        else if (updates.Length > 0)
            _report.Text = updates.Length == 1 ? updates[0] : $"{updates[^2]}　/　{updates[^1]}";
        if (Ready && Hand(_member).Length == 0)
        {
            int next = Enumerable.Range(0, Members.Length).FirstOrDefault(slot => Hand(slot).Length > 0, -1);
            if (next >= 0) _member = next;
        }
        SetTargetingLayout(false);
        _shelf.Visibility = Ready ? Visibility.Visible : Visibility.Collapsed;
        IsHitTestVisible = Ready;
        RebuildFighters();
        RebuildHand();
        RefreshSelection();
    }

    internal bool ApplyOrders(JsonNode result)
    {
        if (!Ready || result["phase"]?.GetValue<string>() != "battle" ||
            result["finished"]?.GetValue<bool>() == true ||
            !JsonNode.DeepEquals(_view?["battle_round"], result["battle_round"]) ||
            !JsonNode.DeepEquals(_view?["battle"], result["battle"]) ||
            !JsonNode.DeepEquals(_view?["skill_members"], result["skill_members"]) ||
            !JsonNode.DeepEquals(_view?["battle_hands"], result["battle_hands"])) return false;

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
        else if (_memberCards.GetValueOrDefault(_member)?.Element is Button member) member.Focus(FocusState.Programmatic);
        else _round.Focus(FocusState.Programmatic);
    }

    private void RebuildFighters()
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
        _enemyCards.Clear();
        _memberCards.Clear();
        _intents.Clear();
        foreach (var enemy in Enemies.OfType<JsonObject>())
        {
            int id = enemy["id"]!.GetValue<int>();
            _enemyArt.TryGetValue(enemy["cast_id"]?.GetValue<int>() ?? -1, out var art);
            var enemyArt = enemy["portrait_slot"]?.GetValue<int>() is int portrait ? Portrait(portrait) :
                art is null ? Icon(Symbol.Flag) : new Image { Source = art, Stretch = Stretch.Uniform };
            var card = Fighter(enemy, BattleEnemyName(id), "敵", enemyArt, $"BattleEnemy{id}", () => ChooseTarget("enemy_id", id));
            card.Update(Ready, false, false);
            _enemyCards.Add(id, card);
            _enemies.Children.Add(card.Host);
            WatchFighter(card.Element);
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
            _memberCards.Add(slot, card);
            var unit = new StackPanel { Width = _fighterWidth, Children = { card.Host } };
            if (Ready)
            {
                var intent = CreateIntent(slot);
                intent.Container.Margin = new Thickness(0, 4 + _allyRouteGap, 0, 0);
                _intents.Add(slot, intent);
                unit.Children.Add(intent.Container);
            }
            _allies.Children.Add(unit);
            WatchFighter(card.Element);
        }
        FitFighterCards();
    }

    private void RebuildHand()
    {
        _hand.Children.Clear();
        _handCards.Clear();
        if (!Ready) return;
        var hand = Hand(_member);
        foreach (var (card, handIndex) in hand.Select((card, index) => (card, index)))
        {
            if (card is not JsonObject entry) continue;
            string name = entry["name"]?.GetValue<string>() ?? "";
            string? kind = entry["kind"]?.GetValue<string>();
            int? uses = entry["remaining_uses"]?.GetValue<int>();
            if (kind == "skill" && entry["slot"]?.GetValue<int>() is int skill)
                uses = Element(Members.ElementAtOrDefault(_member)?["skills"], skill)?["remaining_uses"]?.GetValue<int>();
            string picture = (kind == "action" ? entry["id"]?.GetValue<int>() : null) switch
            {
                -1 => "ACTION7",
                >= 0 and <= 6 and var id => $"ACTION{id}",
                7 => "ACTION9",
                _ => ""
            };
            string? cardTarget = entry["target"]?.GetValue<string>();
            string category = kind switch { "skill" => "技能", "item" => "道具", _ => "アクション" };
            string targetDetail = cardTarget switch
            {
                "enemy" => "対象　敵",
                "ally" => "対象　味方",
                "either" => "対象　敵または味方",
                "none" => "対象の指定なし",
                _ => "選択不可"
            };
            string details = uses is int count ? $"{category}　残り{count}回\n{targetDetail}" : $"{category}\n{targetDetail}";
            var icon = kind == "skill" ? Symbol.Favorite : kind == "item" ? Symbol.Library : Symbol.Play;
            FrameworkElement art = TitleScreen.HasPicture(picture)
                ? TitleScreen.Picture(picture, Microsoft.UI.Composition.CompositionStretch.Uniform) : Icon(icon);
            var view = BattleCard(name, details, art, $"BattleCard{handIndex}",
                cardTarget is not null ? () => SelectCard(handIndex, cardTarget) : null, _handWidth);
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
                (pending?["kind"]?.GetValue<string>() != "action" || enemy["targetable"]?.GetValue<bool>() == true);
            var card = _enemyCards[id];
            card.Update(pending is null || allowed, allowed, false);
            card.Element.IsTabStop = allowed || (pending is null && HasIncomingOrder(id));
        }
        var members = Members;
        foreach (var (slot, card) in _memberCards)
        {
            var member = members[slot]!;
            bool allowed = target is "ally" or "either" && member["reversed"]?.GetValue<bool>() != true;
            card.Update(pending is null || allowed, allowed, slot == _member);
            UpdateIntent(_intents[slot], slot, member, slot == _member ? pending : null);
        }
        foreach (var (indexInHand, card) in _handCards)
            card.Update(true, false, (_pendingCard ?? orderedIndex) == indexInHand);

        RefreshTargetLines();

        _cancel.Visibility = pending is not null ? Visibility.Visible : Visibility.Collapsed;
        _round.Visibility = pending is null ? Visibility.Visible : Visibility.Collapsed;
        _round.IsEnabled = pending is null && !_confirmEscape;
        _escape.Visibility = _view?["can_escape"]?.GetValue<bool>() == true && pending is null ? Visibility.Visible : Visibility.Collapsed;
        _escape.Content = _confirmEscape ? "逃走を試みる" : "逃げる";
        if (_confirmEscape) _cancel.Visibility = Visibility.Visible;
        _cancel.Content = _confirmEscape ? "取り消す" : "対象選択を取り消す";
        string actor = BattleMemberName(_member);
        _handLabel.Text = _confirmEscape ? "戦闘からの逃走を試みますか？" : pending is not null
            ? $"{pending["name"]?.GetValue<string>()}　·　{TargetPrompt(target)}"
            : hand.Length == 0 ? $"{actor}は行動できません。"
            : $"{actor}の手札";
        SetTargetingLayout(pending is not null);
    }

    private void SetTargetingLayout(bool targeting)
    {
        _handScroll.Visibility = targeting ? Visibility.Collapsed : Visibility.Visible;
        // Keep the prompt and cancel button in view when the battlefield itself needs to scroll.
        if (targeting && _shelf.Parent == _table)
        {
            _table.Children.Remove(_shelf);
            SetColumnSpan(_handLabel, 1);
            SetColumnSpan(_actions, 1);
            SetColumn(_actions, 1);
            SetRow(_actions, 0);
            SetRow(_shelf, 1);
            Children.Add(_shelf);
            _tableScroll.ChangeView(null, 0, null, disableAnimation: true);
        }
        else if (!targeting && _shelf.Parent == this)
        {
            Children.Remove(_shelf);
            SetColumnSpan(_handLabel, 2);
            SetColumn(_actions, 0);
            SetColumnSpan(_actions, 2);
            SetRow(_actions, 2);
            SetRow(_shelf, 2);
            _table.Children.Add(_shelf);
        }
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
                routes.Add(new(actor.Element, opponent.Element, IsAlly: false));
            else if (order?["target_member_slot"]?.GetValue<int>() is int ally && _memberCards.TryGetValue(ally, out var companion))
                routes.Add(new(actor.Element, companion.Element, IsAlly: true));
        }
        _targetLines.SetRoutes(routes);
    }

    private void WatchFighter(FrameworkElement card)
    {
        card.PointerEntered += (_, _) =>
        {
            _hoveredFighter = card;
            UpdateRouteHighlight();
        };
        card.PointerExited += (_, _) =>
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

    private void UpdateRouteHighlight() => _targetLines.Highlight(_hoveredFighter ?? _focusedFighter);

    private sealed record IntentView(Border Container, TextBlock Action, TextBlock Target);

    private static IntentView CreateIntent(int slot)
    {
        var label = IntentLine("", Ivory, 14);
        var target = IntentLine("", Brush(0xD8E8CF), 12);
        var intent = new Border
        {
            Height = IntentHeight - 4, Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(3, 0, 3, 0),
            Background = Brush(0x2D263A), BorderThickness = new Thickness(0, 0, 0, 2),
            BorderBrush = Brush(0xAF8C61),
            Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { label, target } }
        };
        intent.SizeChanged += (_, args) =>
        {
            double width = args.NewSize.Width;
            label.FontSize = UiFonts.Size(FontRole.Status, Math.Clamp(width / 6, 10, 16));
            target.FontSize = UiFonts.Size(FontRole.Status, Math.Clamp(width / 7, 10, 14));
        };
        AutomationProperties.SetAutomationId(label, $"BattleIntent{slot}");
        AutomationProperties.SetAccessibilityView(target, AccessibilityView.Raw);
        return new IntentView(intent, label, target);
    }

    private void UpdateIntent(IntentView view, int slot, JsonNode member, JsonNode? pending)
    {
        var order = Element(_view?["battle_orders"], slot);
        var hand = Hand(slot);
        var card = pending ?? (order?["hand_index"]?.GetValue<int>() is int index ? hand.ElementAtOrDefault(index) : null);
        string action = card?["name"]?.GetValue<string>() ??
            (member["active"]?.GetValue<bool>() == false || hand.Length == 0 ? "行動不可" : "未選択");
        string targetName = pending is not null ? "対象選択中" :
            order?["enemy_id"]?.GetValue<int>() is int enemy ? $"→ {BattleEnemyName(enemy)}" :
            order?["target_member_slot"]?.GetValue<int>() is int ally ? $"→ {(ally == slot ? "自分" : BattleMemberName(ally))}" :
            "";
        view.Action.Text = action;
        view.Target.Text = targetName;
        view.Target.Visibility = targetName.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        view.Target.Foreground = Brush(pending is null ? 0xD8E8CFu : 0xF1CF7Du);
        view.Container.BorderBrush = Brush(slot == _member ? 0xA799D6u : 0xAF8C61u);
        string description = targetName.Length == 0 ? action : $"{action} {targetName}";
        AutomationProperties.SetName(view.Action, $"{BattleMemberName(slot)}　{description}");
    }

    private static TextBlock IntentLine(string value, SolidColorBrush foreground, double size)
    {
        var label = Text(value, size, foreground, role: FontRole.Status);
        label.TextWrapping = TextWrapping.NoWrap;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.TextAlignment = TextAlignment.Center;
        return label;
    }

    private void FitHand()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        double available = _tableScroll.ActualWidth - _shelf.Padding.Left - _shelf.Padding.Right;
        double rowWidth = WidthForRow(available, _hand, Math.Min(_hand.Children.Count, 5));
        _handWidth = CardWidth(Math.Min(rowWidth, ActualHeight * 0.165));
        foreach (var card in _handCards.Values) ResizeCard(card.Element, _handWidth);
        double scale = Math.Clamp(_handWidth / 96, 0.9, 1.35);
        _heading.FontSize = UiFonts.Size(FontRole.Heading, 18 * scale);
        _handLabel.FontSize = UiFonts.Size(FontRole.Status, 16 * scale);
        _report.FontSize = UiFonts.Size(FontRole.Status, 14 * scale);
        foreach (var button in new[] { _round, _cancel, _escape })
        {
            button.FontSize = UiFonts.Size(FontRole.Button, 16 * scale);
            button.MinHeight = 36 * scale;
        }
    }

    private void FitFighterCards()
    {
        if (_tableScroll.ActualHeight <= 0) return;
        _board.RowSpacing = Ready ? Math.Clamp(_tableScroll.ActualHeight * 0.065, 28, 44) : 5;
        double height = _tableScroll.ActualHeight - _banner.ActualHeight -
            (_pendingCard is null && _shelf.Visibility == Visibility.Visible ? _shelf.ActualHeight : 0)
            - _board.Margin.Top - _board.Margin.Bottom;
        double width = _tableScroll.ActualWidth - _board.Margin.Left - _board.Margin.Right;
        double enemyWidth = WidthForRow(width, _enemies, Math.Min(6, _enemies.Children.Count));
        double allyWidth = WidthForRow(width, _allies, _allies.Children.Count);
        double enemyPadding = FighterRowPadding(width, _enemies);
        double allyPadding = FighterRowPadding(width, _allies) + (Ready ? IntentHeight + _allyRouteGap : 0);
        double overhead = enemyPadding + allyPadding + _board.RowSpacing;
        _board.Height = Math.Max(height, 2 * TitleScreen.CardHeight(MinimumCardWidth) + overhead);
        _board.RowDefinitions[0].Height = new GridLength((_board.Height - overhead) / 2 + enemyPadding);
        double cardHeight = (_board.Height - overhead) / 2;
        _fighterWidth = CardWidth(Math.Min(Math.Min(enemyWidth, allyWidth), cardHeight * 8 / 11));
        foreach (var card in _enemyCards.Values) ResizeCard(card.Element, _fighterWidth);
        foreach (var card in _memberCards.Values) ResizeCard(card.Element, _fighterWidth);
        foreach (var unit in _allies.Children.OfType<StackPanel>())
            unit.Width = _fighterWidth;
    }

    private static double WidthForRow(double available, StackPanel row, int count) =>
        count == 0 ? double.PositiveInfinity : (available - 2 * CardRowPadding - (count - 1) * row.Spacing) / count;

    private static double FighterRowPadding(double available, StackPanel row) =>
        2 * CardRowPadding + (WidthForRow(available, row, row.Children.Count) < MinimumCardWidth ||
            row.Children.Count > 6 ? 16 : 0);

    private static double CardWidth(double desired) => desired >= TitleScreen.CardWidth
        ? TitleScreen.CardWidth
        : Math.Max(MinimumCardWidth, Math.Floor(desired / 8) * 8);

    private static void ResizeCard(FrameworkElement card, double width)
    {
        card.Width = width;
        card.Height = TitleScreen.CardHeight(width);
    }

    private void OpenHand(int slot)
    {
        if (SelectionLocked) return;
        if (_member != slot)
        {
            _member = slot;
            RebuildHand();
        }
        _confirmEscape = false;
        RefreshSelection();
        if (_handCards.GetValueOrDefault(0)?.Element is Button card) card.Focus(FocusState.Programmatic);
        else FocusCurrentAction();
    }

    private void SelectCard(int index, string target)
    {
        if (SelectionLocked) return;
        _confirmEscape = false;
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
        (first ?? _cancel).Focus(FocusState.Programmatic);
    }

    private void CancelTarget()
    {
        if (SelectionLocked) return;
        int? previous = _pendingCard;
        _pendingCard = null;
        _confirmEscape = false;
        RefreshSelection();
        if (previous is int index && _handCards.GetValueOrDefault(index)?.Element is Button card)
            card.Focus(FocusState.Programmatic);
        else _escape.Focus(FocusState.Programmatic);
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
        _cancel.Focus(FocusState.Programmatic);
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

    private FrameworkElement Portrait(int slot) => RegistrationScreen.PortraitPicture(_inn.MemberPortraits.ElementAtOrDefault(slot));

    private static string? EnemyName(JsonNode? result, int id) => Values(result?["battle"]?["enemies"])
        .FirstOrDefault(enemy => enemy?["id"]?.GetValue<int>() == id)?["name"]?.GetValue<string>();

    private static string TargetPrompt(string? target) => target switch
    {
        "ally" => "味方を選んでください",
        "enemy" => "敵を選んでください",
        _ => "対象を選んでください"
    };

    private CardView Fighter(JsonNode fighter, string name, string category, FrameworkElement art, string id, Action? click)
    {
        int? hp = fighter["hp"]?.GetValue<int>();
        int? max = fighter["max_hp"]?.GetValue<int>();
        string condition = hp == 0 ? "戦闘不能" : fighter["reversed"]?.GetValue<bool>() == true ? "反転" :
            fighter["active"]?.GetValue<bool>() == false ? "行動不可" : "";
        string life = hp is int current && max is int total ? $"HP {current}/{total}" : "";
        string details = string.Join("\n", new[] { category, life, condition }.Where(line => line.Length > 0));
        return BattleCard(name, details, art, id, click, _fighterWidth,
            vitality: hp is int value && max > 0 ? (double)value / max.Value : null);
    }

    private static CardView BattleCard(string name, string details, FrameworkElement art, string id, Action? click,
        double width, double? vitality = null)
    {
        var face = TitleScreen.CardFace(3);
        face.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        face.RowDefinitions.Add(new RowDefinition());
        face.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        // Reserve the same border space in every state so a highlight cannot cover the HP gauge or move the art.
        face.BorderThickness = new Thickness(5);

        var label = new BattleCardName(name);
        face.Children.Add(new Border { Child = label, Background = CaptionPaper, BorderBrush = Edge,
            BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(2, 1, 2, 1) });
        art.IsHitTestVisible = false;
        if (art is SymbolIcon icon)
            art = new Viewbox { Child = icon };
        art.Margin = new Thickness(2);
        SetRow(art, 1);
        face.Children.Add(art);
        face.SizeChanged += (_, args) =>
        {
            double scale = Math.Clamp(args.NewSize.Width / 88, 0.8, 1.65);
            label.SetScale(args.NewSize.Width / 88);
            if (art is Viewbox fallback) fallback.MaxWidth = fallback.MaxHeight = 31 * scale;
        };
        if (vitality is double ratio)
        {
            var gauge = new ProgressBar { Value = Math.Clamp(ratio, 0, 1) * 100, Height = 4,
                Margin = new Thickness(3, 0, 3, 2), Foreground = Brush(0xAA5351), Background = Brush(0xC6AC95) };
            AutomationProperties.SetAccessibilityView(gauge, AccessibilityView.Raw);
            SetRow(gauge, 2);
            face.Children.Add(gauge);
        }
        var candidateEdge = new Border
        {
            BorderBrush = CandidateEdge, BorderThickness = new Thickness(0, 2, 0, 0), IsHitTestVisible = false
        };
        face.Children.Add(candidateEdge);

        FrameworkElement element = face;
        if (click is not null)
        {
            var button = new Button
            {
                Padding = new Thickness(0), BorderThickness = new Thickness(0), Background = CardEdge,
                CornerRadius = new CornerRadius(0), Content = face, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch, UseSystemFocusVisuals = true
            };
            button.Click += (_, _) => click();
            element = button;
        }
        else
        {
            face.Opacity = 0.65;
        }
        var host = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Children = { element } };
        label.Track(host, element as Control);
        ResizeCard(element, width);
        AutomationProperties.SetName(element, name);
        AutomationProperties.SetAutomationId(element, id);
        AttachCardDetails(host, name, details);
        var view = new CardView(host, element, face, candidateEdge, details.Replace('\n', '　'));
        view.Update(click is not null, false, false);
        return view;
    }

    private static void AttachCardDetails(Grid host, string name, string details)
    {
        var title = Text(name, 20, Ink, role: FontRole.Heading);
        AutomationProperties.SetAutomationId(title, "BattleCardDetailName");
        var body = Text(details, 15, Ink);
        AutomationProperties.SetAutomationId(body, "BattleCardDetailBody");
        var content = new StackPanel { MaxWidth = 260, Spacing = 6, Children = { title, body } };
        var presenter = new Style(typeof(FlyoutPresenter));
        presenter.Setters.Add(new Setter(Control.BackgroundProperty, PopupPaper));
        presenter.Setters.Add(new Setter(Control.BorderBrushProperty, Edge));
        presenter.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        presenter.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(13)));
        var flyout = new Flyout { Content = content, Placement = FlyoutPlacementMode.Top, FlyoutPresenterStyle = presenter };
        host.ContextFlyout = flyout;
        host.AddHandler(RightTappedEvent, new RightTappedEventHandler((_, args) =>
        {
            args.Handled = true;
            flyout.ShowAt(host);
        }), true);
    }

    private sealed record CardView(Grid Host, FrameworkElement Element, Grid Face, Border Candidate, string Description)
    {
        internal void Update(bool enabled, bool candidate, bool selected)
        {
            if (Element is Button button && button.IsEnabled != enabled) button.IsEnabled = enabled;
            Face.BorderBrush = selected ? SelectionEdge : candidate ? CandidateEdge : CardEdge;
            Candidate.Visibility = selected && candidate ? Visibility.Visible : Visibility.Collapsed;
            string helpText = Description + (selected ? "　選択中" : "") +
                (candidate ? "　対象に指定" : "");
            AutomationProperties.SetHelpText(Element, helpText);
        }
    }

    private static Button BattleButton(string label, string id, Action action, bool primary = false)
    {
        var button = Button(label, action, primary);
        AutomationProperties.SetAutomationId(button, id);
        button.MinHeight = 34;
        button.Padding = new Thickness(10, 4, 10, 4);
        return button;
    }

    private IEnumerable<Button> AllyButtons() =>
        Buttons(_memberCards);

    private static IEnumerable<Button> Buttons(Dictionary<int, CardView> cards) =>
        cards.Values.Select(card => card.Element).OfType<Button>();

    private static StackPanel CardRow() => new()
    {
        Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center, Spacing = 7, Padding = new Thickness(CardRowPadding)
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

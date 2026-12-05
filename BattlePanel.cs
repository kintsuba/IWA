using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class BattlePanel : Grid
{
    private const double MinimumCardWidth = 64;
    private const double MaximumFighterWidth = 176;
    private const double MaximumHandWidth = 152;
    private const double IntentHeight = 46;
    private const double CardRowPadding = 3;
    private const double TableWidth = 1320;

    private readonly InnView _inn;
    private readonly Action<JsonObject> _send;
    private readonly Dictionary<int, ImageSource?> _enemyArt = [];
    private readonly StackPanel _enemies = CardRow();
    private readonly StackPanel _allies = CardRow();
    private readonly StackPanel _hand = CardRow();
    private readonly TextBlock _heading = Text("", 18, Ivory, display: true, role: FontRole.Heading);
    private readonly TextBlock _report = Text("", 14, Brush(0xE5CEAE), role: FontRole.Status);
    private readonly TextBlock _handLabel = Text("", 16, Ivory, role: FontRole.Status);
    private readonly Button _cancel;
    private readonly Button _round;
    private readonly Button _escape;
    private readonly Border _banner;
    private readonly Border _shelf;
    private readonly ContentControl _content;
    private readonly Grid _board;
    private readonly ScrollViewer _tableScroll;
    private double _fighterWidth = MinimumCardWidth;
    private double _handWidth = MinimumCardWidth;
    private JsonNode? _view;
    private int? _battleId;
    private int _member;
    private int? _pendingCard;
    private bool _confirmEscape;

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
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
            Children = { _cancel, _escape, _round }
        };
        var controls = new StackPanel { Spacing = 5, Children = { _handLabel, ScrollCards(_hand, "手札"), actions } };
        _shelf = new Border
        {
            Background = Brush(0x2D263A), BorderBrush = Brush(0xAF8C61), BorderThickness = new Thickness(0, 2, 0, 0),
            Padding = new Thickness(14, 7, 14, 7), Child = controls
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
        _board.Children.Add(ScrollCards(_enemies, "敵"));
        var allies = ScrollCards(_allies, "味方");
        SetRow(allies, 1);
        _board.Children.Add(allies);
        var table = new Grid();
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        table.Children.Add(_banner);
        SetRow(_board, 1);
        table.Children.Add(_board);
        SetRow(_shelf, 2);
        table.Children.Add(_shelf);
        _tableScroll = new ScrollViewer
        {
            Content = table, MaxWidth = TableWidth, HorizontalContentAlignment = HorizontalAlignment.Stretch,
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
        _shelf.Visibility = Ready ? Visibility.Visible : Visibility.Collapsed;
        IsHitTestVisible = Ready;
        Render();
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
        else if (FindCard(AllyButtons(), $"BattleMember{_member}") is { } member) member.Focus(FocusState.Programmatic);
        else _round.Focus(FocusState.Programmatic);
    }

    private void Render()
    {
        var hand = Hand(_member);
        var pending = _pendingCard is int index ? hand.ElementAtOrDefault(index) : null;
        string? target = pending?["target"]?.GetValue<string>();
        var order = Element(_view?["battle_orders"], _member);
        int? orderedIndex = order?["hand_index"]?.GetValue<int>();
        _enemies.Children.Clear();
        foreach (var enemy in Enemies.OfType<JsonObject>())
        {
            int id = enemy["id"]!.GetValue<int>();
            bool allowed = target is "enemy" or "either" && enemy["reversed"]?.GetValue<bool>() != true &&
                (pending?["kind"]?.GetValue<string>() != "action" || enemy["targetable"]?.GetValue<bool>() == true);
            bool aimed = Ready && pending is null && order?["enemy_id"]?.GetValue<int>() == id;
            _enemyArt.TryGetValue(enemy["cast_id"]?.GetValue<int>() ?? -1, out var art);
            var enemyArt = enemy["portrait_slot"]?.GetValue<int>() is int portrait ? Portrait(portrait) :
                art is null ? Icon(Symbol.Flag) : new Image { Source = art, Stretch = Stretch.Uniform };
            _enemies.Children.Add(Fighter(enemy, BattleEnemyName(id), enemyArt,
                $"BattleEnemy{id}", allowed ? () => Choose(_pendingCard!.Value, "enemy_id", id) : null,
                allowed, false, aimed));
        }
        _allies.Children.Clear();
        foreach (var (member, slot) in Members.Select((member, slot) => (member, slot)))
        {
            if (member is null || member["vanished"]?.GetValue<bool>() == true) continue;
            bool allowed = target is "ally" or "either" && member["reversed"]?.GetValue<bool>() != true;
            bool inspect = Ready && pending is null;
            bool aimed = Ready && pending is null && order?["target_member_slot"]?.GetValue<int>() == slot;
            var fighter = Fighter(member, BattleMemberName(slot), Portrait(slot), $"BattleMember{slot}",
                allowed ? () => Choose(_pendingCard!.Value, "target_member_slot", slot) :
                inspect ? () => OpenHand(slot) : null, allowed, Ready && slot == _member, aimed);
            var unit = new StackPanel { Width = _fighterWidth, Children = { fighter } };
            if (Ready) unit.Children.Add(ActionIntent(slot, member, slot == _member ? pending : null));
            _allies.Children.Add(unit);
        }
        _hand.Children.Clear();
        if (!Ready)
        {
            FitFighterCards();
            return;
        }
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
            bool current = (_pendingCard ?? orderedIndex) == handIndex;
            string caption = cardTarget is null ? "選択不可" : uses is int count ? $"残り{count}回" :
                kind switch { "skill" => "技能", "item" => "道具", _ => "" };
            var icon = kind == "skill" ? Symbol.Favorite : kind == "item" ? Symbol.Library : Symbol.Play;
            FrameworkElement art = TitleScreen.HasPicture(picture)
                ? TitleScreen.Picture(picture, Microsoft.UI.Composition.CompositionStretch.Uniform) : Icon(icon);
            _hand.Children.Add(BattleCard(name, caption, art, $"BattleCard{handIndex}",
                cardTarget is not null ? () => SelectCard(handIndex, cardTarget) : null, false, current, _handWidth));
        }
        FitHand();
        FitFighterCards();

        _cancel.Visibility = pending is not null ? Visibility.Visible : Visibility.Collapsed;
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
    }

    private FrameworkElement ActionIntent(int slot, JsonNode member, JsonNode? pending)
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
        var label = IntentLine(action, Ivory, 14);
        var target = IntentLine(targetName, Brush(pending is null ? 0xD8E8CFu : 0xF1CF7Du), 12);
        var intent = new Border
        {
            Height = IntentHeight - 4, Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(3, 0, 3, 0),
            Background = Brush(0x2D263A), BorderThickness = new Thickness(0, 0, 0, 2),
            BorderBrush = Brush(slot == _member ? 0xA799D6u : 0xAF8C61u),
            Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { label, target } }
        };
        intent.SizeChanged += (_, args) =>
        {
            double width = args.NewSize.Width;
            label.FontSize = UiFonts.Size(FontRole.Status, Math.Clamp(width / 6, 10, 16));
            target.FontSize = UiFonts.Size(FontRole.Status, Math.Clamp(width / 7, 10, 14));
        };
        string description = string.Join(" ", new[] { action, targetName }.Where(line => line.Length > 0));
        AutomationProperties.SetAutomationId(label, $"BattleIntent{slot}");
        AutomationProperties.SetName(label, $"{BattleMemberName(slot)}　{description}");
        AutomationProperties.SetAccessibilityView(target, AccessibilityView.Raw);
        ToolTipService.SetToolTip(intent, description);
        return intent;
    }

    private static TextBlock IntentLine(string value, SolidColorBrush foreground, double size)
    {
        var label = Text(value, size, foreground, role: FontRole.Status);
        label.TextWrapping = TextWrapping.NoWrap;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.TextAlignment = TextAlignment.Center;
        if (value.Length == 0) label.Visibility = Visibility.Collapsed;
        return label;
    }

    private void FitHand()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        double available = _tableScroll.ActualWidth - _shelf.Padding.Left - _shelf.Padding.Right;
        double rowWidth = WidthForRow(available, _hand, Math.Min(_hand.Children.Count, 5));
        _handWidth = CardWidth(Math.Min(rowWidth, ActualHeight * 0.165), MaximumHandWidth);
        foreach (var card in _hand.Children.OfType<FrameworkElement>()) ResizeCard(card, _handWidth);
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
        double height = _tableScroll.ActualHeight - _banner.ActualHeight -
            (_shelf.Visibility == Visibility.Visible ? _shelf.ActualHeight : 0) - _board.Margin.Top - _board.Margin.Bottom;
        double width = _tableScroll.ActualWidth - _board.Margin.Left - _board.Margin.Right;
        double enemyWidth = WidthForRow(width, _enemies, Math.Min(6, _enemies.Children.Count));
        double allyWidth = WidthForRow(width, _allies, _allies.Children.Count);
        double enemyPadding = FighterRowPadding(width, _enemies);
        double allyPadding = FighterRowPadding(width, _allies) + (Ready ? IntentHeight : 0);
        double overhead = enemyPadding + allyPadding + _board.RowSpacing;
        _board.Height = Math.Max(height, 2 * TitleScreen.CardHeight(MinimumCardWidth) + overhead);
        _board.RowDefinitions[0].Height = new GridLength((_board.Height - overhead) / 2 + enemyPadding);
        double cardHeight = (_board.Height - overhead) / 2;
        _fighterWidth = CardWidth(Math.Min(Math.Min(enemyWidth, allyWidth), cardHeight * 8 / 11), MaximumFighterWidth);
        foreach (var card in _enemies.Children.OfType<FrameworkElement>()) ResizeCard(card, _fighterWidth);
        foreach (var unit in _allies.Children.OfType<StackPanel>())
        {
            unit.Width = _fighterWidth;
            ResizeCard((FrameworkElement)unit.Children[0], _fighterWidth);
        }
    }

    private static double WidthForRow(double available, StackPanel row, int count) =>
        count == 0 ? double.PositiveInfinity : (available - 2 * CardRowPadding - (count - 1) * row.Spacing) / count;

    private static double FighterRowPadding(double available, StackPanel row) =>
        2 * CardRowPadding + (WidthForRow(available, row, row.Children.Count) < MinimumCardWidth ||
            row.Children.Count > 6 ? 16 : 0);

    private static double CardWidth(double desired, double maximum) =>
        Math.Clamp(Math.Floor(desired / 8) * 8, MinimumCardWidth, maximum);

    private static void ResizeCard(FrameworkElement card, double width)
    {
        card.Width = width;
        card.Height = TitleScreen.CardHeight(width);
    }

    private void OpenHand(int slot)
    {
        _member = slot;
        _confirmEscape = false;
        Render();
        if (FindCard(_hand.Children.OfType<Button>(), "BattleCard0") is { } card) card.Focus(FocusState.Programmatic);
        else FocusCurrentAction();
    }

    private void SelectCard(int index, string target)
    {
        _confirmEscape = false;
        if (target == "none")
        {
            Choose(index);
            return;
        }
        _pendingCard = index;
        Render();
        FocusTarget();
    }

    private void FocusTarget()
    {
        var first = _enemies.Children.OfType<Button>().FirstOrDefault() ?? AllyButtons().FirstOrDefault();
        (first ?? _cancel).Focus(FocusState.Programmatic);
    }

    private void CancelTarget()
    {
        int? previous = _pendingCard;
        _pendingCard = null;
        _confirmEscape = false;
        Render();
        if (previous is int index && FindCard(_hand.Children.OfType<Button>(), $"BattleCard{index}") is { } card)
            card.Focus(FocusState.Programmatic);
        else _escape.Focus(FocusState.Programmatic);
    }

    private void Choose(int index, string? targetKey = null, int target = 0)
    {
        var request = new JsonObject { ["command"] = "set_battle_action", ["member_slot"] = _member, ["hand_index"] = index };
        if (targetKey is not null) request[targetKey] = target;
        _send(request);
    }

    private void StartRound() => _send(new JsonObject { ["command"] = "start_battle_round" });

    private void Escape()
    {
        if (_confirmEscape)
        {
            _send(new JsonObject { ["command"] = "escape_battle" });
            return;
        }
        _confirmEscape = true;
        Render();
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

    private FrameworkElement Fighter(JsonNode fighter, string name, FrameworkElement art, string id, Action? click,
        bool target, bool selected, bool aimed)
    {
        int? hp = fighter["hp"]?.GetValue<int>();
        int? max = fighter["max_hp"]?.GetValue<int>();
        string condition = hp == 0 ? "戦闘不能" : fighter["reversed"]?.GetValue<bool>() == true ? "反転" :
            fighter["active"]?.GetValue<bool>() == false ? "行動不可" : "";
        string caption = hp is int life && max is int total ? $"HP {life}/{total}" : condition;
        return BattleCard(name, caption, art, id, click, target, selected, _fighterWidth,
            vitality: hp is int current && max > 0 ? (double)current / max.Value : null,
            detail: caption != condition ? condition : "", aimed: aimed);
    }

    private static FrameworkElement BattleCard(string name, string caption, FrameworkElement art, string id, Action? click,
        bool target, bool selected, double width, double? vitality = null, string detail = "", bool aimed = false)
    {
        var face = TitleScreen.CardFace(3);
        face.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        face.RowDefinitions.Add(new RowDefinition());
        face.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        face.BorderThickness = new Thickness(2);
        if (target || selected || aimed) face.BorderBrush = Brush(target ? 0xE9BF51u : aimed ? 0xBCE1AFu : 0xA799D6u);

        var label = Text(name, 13, Ink, role: FontRole.CardCaption);
        label.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        label.TextAlignment = TextAlignment.Center;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.MaxLines = 2;
        face.Children.Add(new Border { Child = label, Background = CaptionPaper, BorderBrush = Edge,
            BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(2, 1, 2, 1) });
        art.IsHitTestVisible = false;
        if (art is SymbolIcon icon)
            art = new Viewbox { Child = icon };
        art.Margin = new Thickness(2);
        SetRow(art, 1);
        face.Children.Add(art);
        var footer = new StackPanel { Background = CaptionPaper, Padding = new Thickness(3, 0, 3, 2) };
        foreach (string line in new[] { caption, detail }.Where(text => text.Length > 0))
            footer.Children.Add(new TextBlock { Text = line, FontSize = 11, Foreground = Ink,
                TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        face.SizeChanged += (_, args) =>
        {
            double scale = Math.Clamp(args.NewSize.Width / 88, 0.8, 1.65);
            label.FontSize = UiFonts.Size(FontRole.CardCaption, 13 * scale);
            foreach (var line in footer.Children.OfType<TextBlock>()) line.FontSize = 11 * scale;
            if (art is Viewbox fallback) fallback.MaxWidth = fallback.MaxHeight = 31 * scale;
        };
        if (vitality is double ratio)
        {
            var gauge = new ProgressBar { Value = Math.Clamp(ratio, 0, 1) * 100, Height = 4,
                Foreground = Brush(0xAA5351), Background = Brush(0xC6AC95) };
            AutomationProperties.SetAccessibilityView(gauge, AccessibilityView.Raw);
            footer.Children.Add(gauge);
        }
        if (footer.Children.Count > 0)
        {
            SetRow(footer, 2);
            face.Children.Add(footer);
        }
        string description = string.Join("　", new[] { name, caption, detail }.Where(text => text.Length > 0));
        string tooltip = description + (target ? "　対象に指定" : aimed ? "　行動対象" : selected ? "　選択中" : "");
        double height = TitleScreen.CardHeight(width);
        if (click is null)
        {
            face.Width = width;
            face.Height = height;
            AutomationProperties.SetName(face, name);
            AutomationProperties.SetHelpText(face, tooltip);
            AutomationProperties.SetAutomationId(face, id);
            ToolTipService.SetToolTip(face, tooltip);
            return face;
        }
        var button = new Button
        {
            Width = width, Height = height, Padding = new Thickness(0), BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0), Content = face, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch, UseSystemFocusVisuals = true
        };
        if (!target && !selected && !aimed)
        {
            var restingEdge = face.BorderBrush;
            button.PointerEntered += (_, _) => face.BorderBrush = Brush(0xE7CF94);
            button.PointerExited += (_, _) => face.BorderBrush = restingEdge;
        }
        AutomationProperties.SetName(button, name);
        AutomationProperties.SetHelpText(button, tooltip);
        AutomationProperties.SetAutomationId(button, id);
        ToolTipService.SetToolTip(button, tooltip);
        button.Click += (_, _) => click();
        return button;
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
        _allies.Children.OfType<StackPanel>().SelectMany(unit => unit.Children.OfType<Button>());

    private static Button? FindCard(IEnumerable<Button> cards, string id) => cards
        .FirstOrDefault(button => AutomationProperties.GetAutomationId(button) == id);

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

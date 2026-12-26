using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using static IWA.LedgerTheme;

namespace IWA;

// Optional API fields are translated here, rather than deriving game data from the art,
// name or description of a card. Unknown/missing fields never become zeroes.
internal static class NumericInspector
{
    private static readonly (string Key, string Label)[] Physical =
    [
        ("dexterity", "器用度"), ("agility", "敏捷度"), ("intelligence", "知力"),
        ("strength", "筋力"), ("vitality", "生命力"), ("mind", "精神力")
    ];
    private static readonly (string Key, string Label)[] Mental =
    [
        ("aggressive", "好戦性"), ("cheerful", "社交性"), ("brave", "勇猛性"),
        ("cautious", "慎重性"), ("trickish", "狡猾性")
    ];
    private static readonly (string Key, string Label)[] Modifiers =
        [("action", "行動力"), ("avoidance", "回避力"), ("resistance", "抵抗力"), ("defense", "防御力")];
    private static readonly (string Key, string Label)[] TimedStatus =
        [("bind_turns", "呪縛"), ("silence_turns", "沈黙"), ("face_up_turns", "暴露"), ("antimagic_turns", "魔法無効化")];

    internal static JsonObject? Read(JsonNode? raw) => raw is JsonObject o ? (JsonObject)o.DeepClone() : null;

    private static int? Int(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out int n) ? n : null;
    private static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out string? s) ? s : null;
    private static string? Value(JsonNode? node) =>
        node is JsonValue scalar && scalar.TryGetValue<long>(out long number) ? number.ToString(CultureInfo.InvariantCulture) : Str(node);
    private static string Signed(int n) => n > 0 ? "+" + n.ToString(CultureInfo.InvariantCulture) : n.ToString(CultureInfo.InvariantCulture);
    private static string? Signed(JsonNode? node) => Int(node) is int n ? Signed(n) : null;
    private static string? Turns(JsonNode? node) => Int(node) is int n and > 0 ? $"{n}ターン" : null;

    private static FrameworkElement Section(string title, IEnumerable<(string Label, string? Value)> values)
    {
        var items = values.Where(row => !string.IsNullOrWhiteSpace(row.Value)).ToArray();
        var stack = new StackPanel { Spacing = 4, Visibility = items.Length == 0 ? Visibility.Collapsed : Visibility.Visible };
        if (items.Length == 0) return stack;
        stack.Children.Add(Text(title, 14, AccentText, role: FontRole.FieldLabel));
        var grid = new Grid { RowSpacing = 3, ColumnSpacing = 7 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
        foreach (var (label, amount) in items)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var caption = Text(label, 14, Muted, role: FontRole.FieldLabel);
            var value = Text(amount!, 14, Ink, role: FontRole.Status);
            caption.TextWrapping = value.TextWrapping = TextWrapping.Wrap;
            Grid.SetRow(caption, row);
            Grid.SetRow(value, row);
            Grid.SetColumn(value, 1);
            grid.Children.Add(caption);
            grid.Children.Add(value);
        }
        stack.Children.Add(grid);
        return stack;
    }

    internal static FrameworkElement Person(JsonObject details, bool showLife = true)
    {
        var stack = new StackPanel { Spacing = 10 };
        AutomationProperties.SetAutomationId(stack, "InspectorNumericPerson");
        if (details["status"] is JsonObject status)
        {
            var rows = new List<(string, string?)>();
            if (showLife && Int(status["hp"]) is int hp && Int(status["max_hp"]) is int max) rows.Add(("HP", $"{hp}/{max}"));
            if (Int(status["poison"]) is int poison and > 0) rows.Add(("中毒の強度", Value(status["poison"])));
            if (Int(status["paralysis"]) is int paralysis and > 0) rows.Add(("麻痺の強度", Value(status["paralysis"])));
            var mentality = EnumLabel(Str(status["mentality"]), ("sleep", "睡眠"), ("confuse", "混乱"),
                ("overheat", "激昂"), ("brave", "勇敢"), ("panic", "恐慌"));
            if (mentality is not null) rows.Add((mentality, Turns(status["mentality_turns"])));
            rows.AddRange(TimedStatus.Select(field => (field.Label, Turns(status[field.Key]))));
            foreach (var (key, label) in Modifiers)
                if (status["enhancements"]?[key] is JsonObject modification && Int(modification["value"]) is int value && value != 0)
                    rows.Add((label, Signed(value) + (Turns(modification["turns"]) is { } turns ? $"（{turns}）" : "")));
            stack.Children.Add(Section("現在の状態", rows));
        }
        stack.Children.Add(Section("身体能力", Physical.Select(field => (field.Label, Value(details["physical"]?[field.Key])))));
        stack.Children.Add(Section("精神能力", Mental.Select(field => (field.Label, Signed(details["mental"]?[field.Key])))));
        stack.Children.Add(Section("基本補正", Modifiers.Skip(1).Select(field => (field.Label, Signed(details["innate"]?[field.Key])))));
        return stack;
    }

    internal static FrameworkElement Card(JsonObject details)
    {
        var stack = new StackPanel { Spacing = 8 };
        AutomationProperties.SetAutomationId(stack, "InspectorNumericCard");
        var physical = Int(details["physical"]) is int p && p >= 0 && p < Physical.Length ? Physical[p].Label : null;
        string? mental = null;
        if (Int(details["mental"]) is int m)
        {
            // A negative value uses the opposing side of that trait, not a negative
            // chance of success. Display the sign with the same axis as the member.
            long index = Math.Abs((long)m) - 1;
            mental = m == 0 ? "なし" : index >= 0 && index < Mental.Length
                ? Mental[(int)index].Label + (m < 0 ? "（反対側）" : "") : null;
        }
        string? Aptitude() => physical is not null && mental is not null ? $"{physical}・{mental}" : physical ?? mental;
        var rows = new List<(string, string?)>
        {
            ("適性", Aptitude()), ("成功率補正", Signed(details["success_rate"] ?? details["accuracy_modifier"])),
            ("効果属性", EnumLabel(Str(details["attribute"]), ("physical", "物理"), ("magic", "魔法"),
                ("magical_physical", "魔法的物理"), ("physical_magic", "物理的魔法"), ("none", "無属性"))),
            ("判定", Int(details["check"]) switch { 0 => "回避", 1 => "抵抗", 2 => "必中", _ => null }),
            ("対象", Int(details["target"]) switch
            {
                0 => "なし", 1 => "使用者", 2 => "味方", 3 => "敵", 4 => "双方", _ => null
            }),
            ("範囲", details["all"] is JsonValue all && all.TryGetValue<bool>(out bool whole) ? whole ? "全体" : "単体" : null),
            ("価格", Value(details["price"])),
            ("発声", details["spell"] is JsonValue spell && spell.TryGetValue<bool>(out bool needsVoice) && needsVoice ? "必要" : null),
        };
        stack.Children.Add(Section("カード性能", rows));
        var modifiers = Modifiers.Skip(1).ToArray();
        foreach (var (key, label) in new[] { ("enhancements", "使用時補正"), ("owner_enhancements", "所持時補正") })
        {
            if (details[key] is not JsonArray array) continue;
            stack.Children.Add(Section(label, array.Take(modifiers.Length).Select((value, i) =>
                (modifiers[i].Label, Int(value) is int amount && amount != 0 ? Signed(amount) : null))));
        }
        if (details["motions"] is JsonArray motions)
        {
            var effectRows = new List<(string, string?)>();
            foreach (var motion in motions.OfType<JsonObject>())
            {
                string? kind = EnumLabel(Str(motion["kind"]), ("heal", "回復"), ("damage", "ダメージ"),
                    ("absorb", "吸収"), ("condition", "状態変更"), ("enhance", "能力補正"),
                    ("poison", "中毒"), ("paralysis", "麻痺"), ("mentality", "精神状態"),
                    ("bind", "呪縛"), ("silence", "沈黙"), ("face_up", "暴露"), ("antimagic", "魔法無効化"),
                    ("deal_card", "カード配布"), ("discard_hand", "手札破棄"), ("restore_skills", "技能回復"),
                    ("lose_skills", "技能消耗"), ("summon", "召喚"), ("dismiss_summons", "召喚解除"),
                    ("vanish_target", "消去"), ("cancel_action", "行動取消"));
                if (kind is null) continue;
                string? element = EnumLabel(Str(motion["element"]), ("all", "全"), ("health", "肉体"),
                    ("mind", "精神"), ("miracle", "神聖"), ("arcane", "魔力"), ("fire", "炎"), ("ice", "冷気"));
                var mode = Str(motion["mode"]);
                string? amount = Value(motion["amount"]);
                string? magnitude = mode switch
                {
                    "full" => "最大",
                    "normal" => amount is null ? null : $"通常値 {amount}",
                    "level_ratio" => amount is null ? null : $"レベル比 {amount}",
                    "fixed_roll" => amount is null ? null : $"乱数基準 {amount}",
                    _ => amount,
                };
                if (Str(motion["enhancement"]) is string enhancement)
                    kind = Modifiers.FirstOrDefault(found => found.Key == enhancement).Label ?? kind;
                string? mood = EnumLabel(Str(motion["mentality"]), ("sleep", "睡眠"), ("confuse", "混乱"),
                    ("overheat", "激昂"), ("brave", "勇敢"), ("panic", "恐慌"));
                string[] pieces = new[] { magnitude, Signed(motion["value"]), Turns(motion["turns"]), mood,
                    Int(motion["count"]) is int count ? $"{count}体" : null,
                    element is not null ? $"（{element}属性）" : null }.OfType<string>().ToArray();
                effectRows.Add((kind, pieces.Length > 0 ? string.Join(" ", pieces) : "あり"));
            }
            stack.Children.Add(Section("効果の定義", effectRows));
            if (effectRows.Count > 0)
                stack.Children.Add(Text("実際の効果量は、使用者の適性や対象の状態、判定などで変わります。", 12, Muted, role: FontRole.Status));
        }
        return stack;
    }

    private static string? EnumLabel(string? value, params (string Key, string Label)[] options) =>
        options.FirstOrDefault(option => option.Key == value).Label;
}


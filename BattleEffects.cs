using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed record BattleEffect(string Name, string Explanation, string Drawing, int Direction = 0)
{
    // Display order is independent of the order in the engine response.
    private static readonly (string Key, BattleEffect Effect)[] Conditions =
    [
        ("petrified", new("石化", "行動できず、自然には回復しません。", "M3 10L8 3H16L21 10 16 21H8Z M3 10H21 M8 3L10 10 12 21 15 10 16 3")),
        ("paralysis", new("麻痺", "行動も回避もできません。", "M14 2L5 14H11L9 22 20 9H13Z")),
        ("bind", new("呪縛", "行動も回避もできません。攻撃を受けても解けません。", "M9 9L14 4C19 -1 25 6 20 10L16 14 M15 15L10 20C5 25 -1 19 4 14L8 10 M8 16L16 8")),
        ("sleep", new("眠り", "行動できません。攻撃でダメージを受けると目覚めます。", "M3 8H13L3 20H13 M14 3H21L14 10H21")),
        ("poison", new("中毒", "時間経過で体力が減ります。意識不明になっても残ります。", "M8 21V17C-1 12 4 3 12 3S25 12 16 17V21Z M7 11H10 M14 11H17 M12 17V21")),
        ("face_up", new("暴露", "敵なら体力ゲージが見えます。", "M2 12Q12 -1 22 12Q12 25 2 12Z M9 12A3 3 0 1 0 15 12A3 3 0 1 0 9 12")),
        ("silence", new("沈黙", "発声が必要な札を使えません。", "M3 12Q12 4 21 12Q12 21 3 12 M4 4L20 20")),
        ("antimagic", new("魔法無効化", "回復や支援を含む魔法の効果を受けません。", "M12 2L20 17H4Z M3 4L21 21 M4 8H20L12 22")),
        ("confuse", new("混乱", "冷静さを失い、判断が乱れています。", "M6 8C6 1 18 1 18 8C18 13 12 11 12 16 M12 19V21")),
        ("overheat", new("激昂", "怒りに駆られた精神状態です。", "M12 22C1 20 4 11 8 8L9 12Q14 8 12 2Q26 16 12 22Z")),
        ("brave", new("勇敢", "恐れずに立ち向かう精神状態です。", "M12 2L15 9 22 10 17 15 18 22 12 18 6 22 7 15 2 10 9 9Z")),
        ("panic", new("恐慌", "恐怖にとらわれた精神状態です。", "M3 9L8 7 M16 7L21 9 M8 12V13 M16 12V13 M7 21Q12 11 17 21Z")),
    ];

    private static readonly (string Key, string Name, string Drawing)[] Bonuses =
    [
        ("action", "行動力", "M3 20L15 8 15 4 11 4 2 16 M3 12L10 19"),
        ("avoidance", "回避力", "M2 8H11L6 3 M11 8L6 13 M2 16H11L6 21"),
        ("resistance", "抵抗力", "M2 9L7 3 12 9 7 21Z M2 9H12"),
        ("defense", "防御力", "M7 3L1 6Q1 16 7 21Q13 16 13 6Z")
    ];

    internal static List<BattleEffect> Read(JsonNode fighter)
    {
        var keys = fighter["status_effects"]?.AsArray()
            .Select(node => node?.GetValue<string>()).ToHashSet() ?? [];
        // Earlier engines only reported disclosed conditions.
        if (fighter["status_effects"] is null)
        {
            if (fighter["paralysis"]?.GetValue<int>() is > 0 and int strength)
                keys.Add(strength > 20 ? "petrified" : "paralysis");
            if (fighter["mentality"]?.GetValue<string>() is string mood) keys.Add(mood);
            foreach (var key in new[] { "bind", "silence", "face_up", "antimagic" })
                if (fighter[key + "_turns"]?.GetValue<int>() > 0) keys.Add(key);
        }
        var effects = Conditions.Where(entry => keys.Contains(entry.Key)).Select(entry => entry.Effect).ToList();
        foreach (var (key, name, drawing) in Bonuses)
        {
            if (keys.Contains(key + "_up"))
                effects.Add(new(name + "上昇", "", drawing + " M18 19V5 M14 9L18 5 22 9", 1));
            if (keys.Contains(key + "_down"))
                effects.Add(new(name + "低下", "", drawing + " M18 5V19 M14 15L18 19 22 15", -1));
        }
        return effects;
    }

    internal string Detail => Explanation.Length == 0 ? Name : $"{Name}　{Explanation}";

    private FrameworkElement Icon()
    {
        // Only constant, local path data is used here, never scenario text.
        var path = (Microsoft.UI.Xaml.Shapes.Path)XamlReader.Load($"""
            <Path xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                  Data="{Drawing}" StrokeThickness="2" StrokeLineJoin="Round"
                  StrokeStartLineCap="Round" StrokeEndLineCap="Round" />
            """);
        path.Stroke = Brush(Direction switch { 1 => 0xA9EDDA, -1 => 0xFFAC98, _ => 0xFFE4B8 });
        return new Viewbox { Child = new Canvas { Width = 24, Height = 24, Children = { path } },
            Margin = new Thickness(2) };
    }

    private static Border Medal(FrameworkElement content) => new()
    {
        Width = 22, Height = 22, Background = Brush(0x30262A), BorderBrush = Brush(0xB29065),
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11), Child = content
    };

    internal Grid DetailRow()
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var icon = Medal(Icon());
        icon.VerticalAlignment = VerticalAlignment.Top;
        row.Children.Add(icon);
        var label = Text(Detail, 15, Ink);
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        return row;
    }

    internal static FrameworkElement Row(IReadOnlyList<BattleEffect> effects)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        for (int i = 0; i < Math.Min(effects.Count, 3); i++)
        {
            FrameworkElement content = i == 2 && effects.Count > 3
                ? new Viewbox { Margin = new Thickness(1), Child = Text($"+{effects.Count - 2}", 12, Ivory, display: true) }
                : effects[i].Icon();
            row.Children.Add(Medal(content));
        }
        return new Viewbox { Child = row, StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(3), IsHitTestVisible = false };
    }
}

using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using static IWA.LedgerTheme;

namespace IWA;

// Stable identifiers are saved with the scenario's organization information.
// Never interpret a saved string as an arbitrary font glyph or color resource.
internal static class ScenarioMarks
{
    internal sealed record Shape(string? Id, string Name, string Glyph);
    internal sealed record Tone(string? Id, string Name, uint Light, uint Dark);

    internal static readonly Shape[] Shapes =
    [
        new(null, "封筒", "\uE715"), new("shield", "盾", "\uE730"),
        new("book", "本", "\uE82D"), new("chat", "会話", "\uE8BD"),
        new("shop", "買い物", "\uE7BF"), new("gift", "贈り物", "\uE719"),
        new("place", "場所", "\uE707"), new("flag", "旗", "\uE7C1"),
        new("person", "人物", "\uE77B"), new("idea", "ひらめき", "\uE82F")
    ];

    internal static readonly Tone[] Tones =
    [
        new(null, "標準色", 0, 0),
        new("red", "赤", 0xAF4943, 0xE58E87), new("orange", "橙", 0xBA713A, 0xE6A276),
        new("yellow", "黄", 0x98761F, 0xE1CA77), new("green", "緑", 0x4D824D, 0x91C58B),
        new("teal", "水色", 0x2B8783, 0x7ECAC3), new("blue", "青", 0x406FA9, 0x83ACDB),
        new("purple", "紫", 0x795BA4, 0xB4A1DB), new("pink", "桃", 0xAE5F88, 0xDCA4C0),
        new("gray", "灰", 0x737674, 0xB8BAB8)
    ];

    internal static Shape GetShape(string? id) => Shapes.FirstOrDefault(shape => shape.Id == id) ?? Shapes[0];
    internal static string? NormalizeColor(string? id) => Tones.Any(tone => tone.Id == id) ? id
        : TryHex(id, out var value) ? Hex(value) : null;

    internal static bool TryHex(string? value, out uint rgb)
    {
        rgb = 0;
        return value is { Length: 7 } && value[0] == '#' &&
            uint.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb);
    }

    internal static string Hex(uint rgb) => $"#{rgb & 0xFFFFFF:X6}";
    internal static uint Rgb(Color color) => (uint)(color.R << 16 | color.G << 8 | color.B);

    internal static uint RawColor(string? id)
    {
        if (TryHex(id, out uint custom)) return custom;
        var tone = Tones.FirstOrDefault(tone => tone.Id == id);
        if (tone?.Id is null) return Rgb(AccentText.Color);
        return DisplayTheme == ElementTheme.Dark ? tone.Dark : tone.Light;
    }

    // Preserve the requested color in the library. Only adjust its displayed lightness
    // when a custom or preset color is too close to the actual normal/selected row.
    internal static SolidColorBrush MarkBrush(string? id)
    {
        uint rgb = RawColor(id);
        if (id is null) return AccentText;
        uint surface = Rgb(PlainSurface.Color), selected = Rgb(Selection.Color);
        uint target = DisplayTheme == ElementTheme.Dark ? 0xFFFFFFu : 0u;
        for (int i = 0; i <= 100; i++)
        {
            uint adjusted = Blend(rgb, target, i / 100d);
            if (Contrast(adjusted, surface) >= 3 && Contrast(adjusted, selected) >= 3)
                return Brush(adjusted);
        }
        return Brush(target);
    }

    private static uint Blend(uint a, uint b, double amount)
    {
        uint Channel(int shift) => (uint)Math.Round(((a >> shift) & 255) * (1 - amount) + ((b >> shift) & 255) * amount);
        return Channel(16) << 16 | Channel(8) << 8 | Channel(0);
    }

    private static double Contrast(uint a, uint b)
    {
        static double Luminance(uint rgb)
        {
            static double Channel(uint value)
            {
                double s = value / 255d;
                return s <= .04045 ? s / 12.92 : Math.Pow((s + .055) / 1.055, 2.4);
            }
            return .2126 * Channel((rgb >> 16) & 255) + .7152 * Channel((rgb >> 8) & 255) + .0722 * Channel(rgb & 255);
        }
        double aa = Luminance(a), bb = Luminance(b);
        return (Math.Max(aa, bb) + .05) / (Math.Min(aa, bb) + .05);
    }

    internal static FontIcon Glyph(string? id, double size = 20) => GlyphCode(GetShape(id).Glyph, size);

    internal static FontIcon GlyphCode(string glyph, double size) => new()
    {
        FontFamily = new FontFamily(OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) ? "Segoe Fluent Icons" : "Segoe MDL2 Assets"),
        Glyph = glyph, FontSize = size,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false
    };

    internal static void Render(FontIcon glyph, string? shape, string? color)
    {
        glyph.Glyph = GetShape(shape).Glyph;
        glyph.Foreground = MarkBrush(color);
    }
}

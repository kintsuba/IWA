using System.Text.Json.Nodes;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Text;

namespace IWA;

internal static class AdventureBackgroundText
{
    internal static FrameworkElement? Create(JsonNode layer, double width, double height)
    {
        // RE sends the display text for this frame (including the author's update
        // policy). Do not expand variables or store prior text on the client.
        if (layer["text"]?.GetValue<string>() is not { Length: > 0 } text) return null;

        int style = layer["style"]?.GetValue<int>() ?? 0;
        string? family = layer["font"]?.GetValue<string>();
        var fallback = UiFonts.For(FontRole.Dialog);
        double fontSize = Math.Clamp(layer["font_size"]?.GetValue<double>() ?? 14, 1, 2048);
        TextBlock Block(Color color) => new TextBlock
        {
            Text = text,
            FontFamily = string.IsNullOrWhiteSpace(family) ? fallback : new FontFamily($"{family}, {fallback.Source}"),
            FontSize = fontSize,
            // Text cells use authored logical pixels and explicit line
            // breaks. WinUI's natural line box can be much taller than the
            // original font's line advance, especially after font fallback.
            LineHeight = fontSize,
            // Preserve the native first-line baseline; only the distance to
            // each subsequent baseline is fixed. BlockLineHeight cuts off
            // the top of tall fallback glyphs when its box is compressed.
            LineStackingStrategy = LineStackingStrategy.BaselineToBaseline,
            Foreground = new SolidColorBrush(color),
            FontWeight = (style & 1) != 0 ? FontWeights.Bold : FontWeights.Normal,
            FontStyle = (style & 2) != 0 ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal,
            TextDecorations = ((style & 4) != 0 ? TextDecorations.Underline : TextDecorations.None)
                | ((style & 8) != 0 ? TextDecorations.Strikethrough : TextDecorations.None),
            TextWrapping = TextWrapping.NoWrap,
            IsTextScaleFactorEnabled = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        var block = Block(ReadColor(layer["rgba"]));
        AutomationProperties.SetName(block, text);
        FrameworkElement content = block;
        if (layer["border"] is JsonObject border && border["rgba"] is JsonArray { Count: 4 })
        {
            // Py Outline paints four diagonal copies, independent of Bordering.width.
            // Inline (type 2) grows a border around the glyphs using the authored width.
            // Draw behind the same text layout, so line breaks, font and clip stay identical.
            int kind = border["kind"]?.GetValue<int>() ?? -1;
            if (kind is 0 or 1)
            {
                var grid = new Grid { Width = width, Height = height };
                var color = ReadColor(border["rgba"]);
                if (kind == 0)
                {
                    foreach (int x in new[] { -1, 1 })
                    foreach (int y in new[] { -1, 1 }) Add(x, y);
                }
                else
                {
                    // Bound work for malformed scenario values. Use the eight-way
                    // outline at each radius; original type 2 also covers internal holes.
                    int radius = (int)Math.Clamp(border["width"]?.GetValue<double>() ?? 1, 1, 16);
                    for (int r = 1; r <= radius; r++)
                    {
                        foreach (int x in new[] { -r, 0, r })
                        foreach (int y in new[] { -r, 0, r })
                            if (x != 0 || y != 0) Add(x, y);
                    }
                }
                grid.Children.Add(block);
                content = grid;
                void Add(int x, int y)
                {
                    var outline = Block(color);
                    outline.RenderTransform = new TranslateTransform { X = x, Y = y };
                    outline.IsHitTestVisible = false;
                    AutomationProperties.SetAccessibilityView(outline, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
                    grid.Children.Add(outline);
                }
            }
        }
        return new Border
        {
            Width = width,
            Height = height,
            Clip = new RectangleGeometry { Rect = new Rect(0, 0, width, height) },
            Child = content
        };
    }

    private static Color ReadColor(JsonNode? value)
    {
        if (value is not JsonArray { Count: >= 4 } channels) return Color.FromArgb(255, 255, 255, 255);
        byte At(int index) => (byte)Math.Clamp(channels[index]?.GetValue<int>() ?? 255, 0, 255);
        return Color.FromArgb(At(3), At(0), At(1), At(2));
    }
}

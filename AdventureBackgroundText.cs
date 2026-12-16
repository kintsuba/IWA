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
        var block = new TextBlock
        {
            Text = text,
            FontFamily = string.IsNullOrWhiteSpace(family) ? fallback : new FontFamily($"{family}, {fallback.Source}"),
            FontSize = Math.Clamp(layer["font_size"]?.GetValue<double>() ?? 14, 1, 2048),
            Foreground = new SolidColorBrush(ReadColor(layer["rgba"])),
            FontWeight = (style & 1) != 0 ? FontWeights.Bold : FontWeights.Normal,
            FontStyle = (style & 2) != 0 ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal,
            TextDecorations = ((style & 4) != 0 ? TextDecorations.Underline : TextDecorations.None)
                | ((style & 8) != 0 ? TextDecorations.Strikethrough : TextDecorations.None),
            TextWrapping = TextWrapping.NoWrap,
            IsTextScaleFactorEnabled = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        AutomationProperties.SetName(block, text);
        return new Border
        {
            Width = width,
            Height = height,
            Clip = new RectangleGeometry { Rect = new Rect(0, 0, width, height) },
            Child = block
        };
    }

    private static Color ReadColor(JsonNode? value)
    {
        if (value is not JsonArray { Count: >= 4 } channels) return Color.FromArgb(255, 255, 255, 255);
        byte At(int index) => (byte)Math.Clamp(channels[index]?.GetValue<int>() ?? 255, 0, 255);
        return Color.FromArgb(At(3), At(0), At(1), At(2));
    }
}

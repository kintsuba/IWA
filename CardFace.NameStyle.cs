using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace IWA;

// Values are persisted in settings.json and match the order of the settings picker.
internal enum CardNameStyle
{
    DarkGradient, LightGradient, DarkLabel, LightLabel, Outline, Shadow
}

internal sealed partial class CardFace
{
    internal const CardNameStyle DefaultNameStyle = CardNameStyle.Shadow;
    private static CardNameStyle _nameStyle = DefaultNameStyle;
    private static event Action<CardNameStyle>? NameStyleChanged;
    private readonly Grid _captionLayers = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Border _fade = new() { VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
    private CardNameStyle? _appliedStyle;

    internal static void SetNameStyle(CardNameStyle style)
    {
        if (_nameStyle == style) return;
        _nameStyle = style;
        NameStyleChanged?.Invoke(style);
    }

    internal void ApplyNameStyle(CardNameStyle style)
    {
        if (_appliedStyle == style) return;
        _appliedStyle = style;
        bool dark = style is CardNameStyle.DarkGradient or CardNameStyle.DarkLabel or CardNameStyle.Outline;
        var ink = new SolidColorBrush(Color.FromArgb(255, 36, 25, 16));
        var white = new SolidColorBrush(Microsoft.UI.Colors.White);
        _caption.Foreground = dark ? white : ink;
        _captionLayers.Background = null;
        _captionLayers.Padding = new Thickness(0);
        _fade.Background = null;
        while (_captionLayers.Children.Count > 1) _captionLayers.Children.RemoveAt(0);

        Color Back(byte alpha) => dark ? Color.FromArgb(alpha, 24, 16, 21) : Color.FromArgb(alpha, 255, 243, 219);
        switch (style)
        {
            case CardNameStyle.DarkGradient:
            case CardNameStyle.LightGradient:
                _fade.Background = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0), EndPoint = new Point(0, 1),
                    GradientStops =
                    {
                        new GradientStop { Offset = 0, Color = Back(238) },
                        new GradientStop { Offset = 0.48, Color = Back(dark ? (byte)179 : (byte)203) },
                        new GradientStop { Offset = 1, Color = Back(0) }
                    }
                };
                break;
            case CardNameStyle.DarkLabel:
            case CardNameStyle.LightLabel:
                _captionLayers.Background = new SolidColorBrush(Back(dark ? (byte)185 : (byte)204));
                _captionLayers.Padding = new Thickness(2, 0, 2, 0);
                break;
            case CardNameStyle.Outline:
            case CardNameStyle.Shadow:
                // Offset copies use the exact same font, trimming and bounds as the foreground.
                foreach (var (x, y) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
                {
                    var layer = Caption(_caption.Text);
                    layer.TextAlignment = TextAlignment.Left;
                    layer.FontSize = _caption.FontSize;
                    layer.Foreground = dark ? ink : white;
                    layer.Opacity = dark ? 1 : 0.72;
                    layer.RenderTransform = new TranslateTransform { X = x, Y = dark ? y : y + 0.6 };
                    AutomationProperties.SetAccessibilityView(layer, AccessibilityView.Raw);
                    _captionLayers.Children.Insert(0, layer);
                }
                break;
        }
        if (ActualWidth > 0) FitCaption(ActualWidth);
    }
}

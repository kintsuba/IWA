using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace IWA;

// A reusable shortcut marker. The accessible button name and click callback
// do not change when switching between keyboard/mouse and gamepad.
internal sealed class PadPrompt
{
    private readonly Button _button;
    private readonly PadAction _action;
    private readonly Border _badge;
    private readonly TextBlock _glyph;
    private readonly Grid _symbolHost;
    private readonly StackPanel _content;
    private readonly double _originalWidth;

    internal PadPrompt(Button button, PadAction action)
    {
        _button = button;
        _action = action;
        _originalWidth = button.Width;
        var original = button.Content;
        if (original is string title && string.IsNullOrEmpty(AutomationProperties.GetName(button)))
            AutomationProperties.SetName(button, title);
        var text = original as UIElement ?? new TextBlock
        {
            Text = original?.ToString() ?? "", FontFamily = button.FontFamily,
            FontSize = button.FontSize, FontWeight = button.FontWeight,
            CharacterSpacing = button.CharacterSpacing,
            VerticalAlignment = VerticalAlignment.Center
        };
        // Text-only button padding includes an optical offset. Putting an icon in
        // the same padded content shifts its geometric center downward as well.
        // Center the shared row instead, and compensate only the Mincho caption.
        var padding = button.Padding;
        double vertical = (padding.Top + padding.Bottom) / 2;
        button.Padding = new Thickness(padding.Left, vertical, padding.Right, vertical);
        if (text is TextBlock caption)
        {
            bool primary = caption.FontWeight.Weight >= 600;
            caption.RenderTransform = new TranslateTransform
                { Y = Math.Round(caption.FontSize * (primary ? .22 : .15), 1) };
        }
        button.Content = null;
        double size = Math.Max(12, button.FontSize * .77);
        _glyph = new TextBlock
        {
            FontFamily = new FontFamily("Segoe UI"), FontSize = size,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
        };
        _symbolHost = new Grid
        {
            Width = Math.Round(size * .88 + 2), Height = Math.Round(size * .88 + 2),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed
        };
        var badgeContent = new Grid { Children = { _glyph, _symbolHost } };
        _badge = new Border
        {
            Child = badgeContent, MinWidth = Math.Ceiling(size + 8), MinHeight = Math.Ceiling(size + 8),
            CornerRadius = new CornerRadius(Math.Ceiling(size + 8) / 2), BorderThickness = new Thickness(1),
            Padding = new Thickness(3, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed, IsHitTestVisible = false
        };
        AutomationProperties.SetAccessibilityView(_badge, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(_glyph, AccessibilityView.Raw);
        _content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center, Children = { _badge, text } };
        button.Content = _content;
        button.IsEnabledChanged += (_, _) => _badge.Opacity = _badge.Visibility == Visibility.Collapsed ? 0 : button.IsEnabled ? 1 : .5;
    }

    private void SetSymbol(string label)
    {
        // These are geometric controller symbols, not typographic glyphs. They
        // should have the same size and center regardless of font fallback.
        _symbolHost.Children.Clear();
        double side = _symbolHost.Width, inset = .75, end = side - inset;
        var stroke = _button.Foreground;
        switch (label)
        {
            case "○":
                _symbolHost.Children.Add(new Ellipse { Stroke = stroke, StrokeThickness = 1.4 });
                break;
            case "□":
                _symbolHost.Children.Add(new Rectangle { Stroke = stroke, StrokeThickness = 1.4 });
                break;
            case "△":
                _symbolHost.Children.Add(new Polygon { Stroke = stroke, StrokeThickness = 1.4,
                    Points = new PointCollection { new(side / 2, inset), new(end, end), new(inset, end) } });
                break;
            case "×":
                _symbolHost.Children.Add(new Line { Stroke = stroke, StrokeThickness = 1.6,
                    X1 = inset, Y1 = inset, X2 = end, Y2 = end });
                _symbolHost.Children.Add(new Line { Stroke = stroke, StrokeThickness = 1.6,
                    X1 = end, Y1 = inset, X2 = inset, Y2 = end });
                break;
        }
    }

    internal void SetProfile(PadButtonProfile? profile)
    {
        string label = profile?.Label(_action) ?? "";
        _glyph.Text = label;
        _glyph.Foreground = _button.Foreground;
        _badge.BorderBrush = _button.Foreground;
        bool symbol = label is "×" or "○" or "□" or "△";
        _glyph.Visibility = symbol ? Visibility.Collapsed : Visibility.Visible;
        _symbolHost.Visibility = symbol ? Visibility.Visible : Visibility.Collapsed;
        if (symbol) SetSymbol(label);
        _badge.BorderThickness = new Thickness(symbol ? 0 : 1);
        _badge.Visibility = label.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        // Detach hidden visuals as well as collapsing them: compact status-bar
        // buttons otherwise can briefly retain the old badge at their former bounds.
        if (label.Length == 0) _content.Children.Remove(_badge);
        else if (!_content.Children.Contains(_badge)) _content.Children.Insert(0, _badge);
        _badge.Opacity = label.Length == 0 ? 0 : _button.IsEnabled ? 1 : .5;
        _content.Spacing = label.Length == 0 ? 0 : 5;
        _button.Width = label.Length == 0 ? _originalWidth : double.NaN;
        _content.InvalidateMeasure();
        _button.InvalidateMeasure();
    }
}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace IWA;

// A reusable shortcut marker. The accessible button name and click callback
// do not change when switching between keyboard/mouse and gamepad.
internal sealed class PadPrompt
{
    private readonly Button _button;
    private readonly PadAction _action;
    private readonly Border _badge;
    private readonly TextBlock _glyph;
    private readonly StackPanel _content;
    private readonly double _originalWidth, _baseSize;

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
            VerticalAlignment = VerticalAlignment.Center
        };
        button.Content = null;
        double size = _baseSize = Math.Max(12, button.FontSize * .77);
        _glyph = new TextBlock
        {
            FontFamily = new FontFamily("Segoe UI"), FontSize = size,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
        };
        _badge = new Border
        {
            Child = _glyph, MinWidth = Math.Ceiling(size + 8), MinHeight = Math.Ceiling(size + 8),
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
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

    internal void SetProfile(PadButtonProfile? profile)
    {
        string label = profile?.Label(_action) ?? "";
        _glyph.Text = label;
        _glyph.Foreground = _button.Foreground;
        _badge.BorderBrush = _button.Foreground;
        bool symbol = label is "×" or "○" or "□" or "△";
        _glyph.FontSize = symbol ? _baseSize + 4 : _baseSize;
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

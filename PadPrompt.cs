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
    private readonly BitmapIcon _badge;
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
        // The source icons have 16px of transparent padding on all sides of
        // the 128px tile, so a 28-DIP tile yields a 21-DIP visible button mark.
        double size = Math.Ceiling(Math.Max(25, (button.FontSize * .77 + 8) / .75));
        _badge = new BitmapIcon
        {
            Width = size, Height = size, ShowAsMonochrome = true,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Visibility = Visibility.Collapsed, IsHitTestVisible = false
        };
        AutomationProperties.SetAccessibilityView(_badge, AccessibilityView.Raw);
        _content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center, Children = { _badge, text } };
        button.Content = _content;
        button.IsEnabledChanged += (_, _) => _badge.Opacity = _badge.Visibility == Visibility.Collapsed ? 0 : button.IsEnabled ? 1 : .5;
    }

    internal void SetProfile(PadButtonProfile? profile)
    {
        string? icon = profile?.IconName(_action);
        bool visible = icon is not null;
        _badge.Foreground = _button.Foreground;
        _badge.UriSource = visible ? new Uri($"ms-appx:///Assets/PadPrompts/{icon}") : null;
        _badge.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        // Detach hidden visuals as well as collapsing them: compact status-bar
        // buttons otherwise can briefly retain the old badge at their former bounds.
        if (!visible) _content.Children.Remove(_badge);
        else if (!_content.Children.Contains(_badge)) _content.Children.Insert(0, _badge);
        _badge.Opacity = !visible ? 0 : _button.IsEnabled ? 1 : .5;
        _content.Spacing = !visible ? 0 : 2;
        _button.Width = !visible ? _originalWidth : double.NaN;
        _content.InvalidateMeasure();
        _button.InvalidateMeasure();
    }
}

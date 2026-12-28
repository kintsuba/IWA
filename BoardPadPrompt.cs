using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using ShapePath = Microsoft.UI.Xaml.Shapes.Path;

namespace IWA;

// Same native Kenney geometry as PadPrompt, usable beside non-button controls.
internal sealed class BoardPadGlyph : Canvas
{
    private readonly ShapePath _shape = new() { Stretch = Stretch.None, IsHitTestVisible = false };
    private readonly PadAction _action;
    internal BoardPadGlyph(PadAction action, double size = 28)
    {
        _action = action;
        Width = Height = size;
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Center;
        IsHitTestVisible = false;
        Children.Add(_shape);
        Visibility = Visibility.Collapsed;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
    }
    internal void Show(PadButtonProfile? profile, Brush brush)
    {
        var name = profile?.IconName(_action);
        _shape.Fill = brush;
        _shape.Data = name is null ? null : PadPrompt.ReadGeometry(name, Width / 64);
        Visibility = name is null ? Visibility.Collapsed : Visibility.Visible;
    }
}

// Board controls frequently replace their content (filter range, party arrow,
// and action label). Preserve their mouse appearance and automation identities.
internal sealed class BoardPadPrompt
{
    private readonly Button _button;
    private PadAction _action;
    private readonly double _width;
    private Thickness _padding;
    private object? _original;
    private PadButtonProfile? _profile;
    private BoardPadGlyph? _glyph;
    private Border? _offsetHost;
    private bool _available = true;
    internal void SetAvailable(bool value) { _available = value; UpdateOpacity(); }
    private void UpdateOpacity() { if (_glyph is not null) _glyph.Opacity = !_available ? .28 : _button.IsEnabled ? 1 : .5; }

    internal BoardPadPrompt(Button button, PadAction action)
    {
        _button = button;
        _action = action;
        _width = button.Width;
        _padding = button.Padding;
        _original = button.Content;
        if (_original is string label && string.IsNullOrEmpty(AutomationProperties.GetName(button)))
            AutomationProperties.SetName(button, label);
        button.IsEnabledChanged += (_, _) => UpdateOpacity();
    }

    internal void ReplaceContent(object? content, bool styleChanged = false)
    {
        _original = content;
        if (styleChanged) _padding = _button.Padding;
        Render();
    }

    internal void SetAction(PadAction action)
    {
        if (_action == action) return;
        _action = action;
        Render();
    }

    internal void SetProfile(PadButtonProfile? profile)
    {
        if (_profile == profile) return;
        _profile = profile;
        Render();
    }

    private void Render()
    {
        if (_offsetHost is not null) { _offsetHost.Child = null; _offsetHost = null; }
        // Detach the underlying UIElement from the old wrapper before reusing it.
        if (_button.Content is StackPanel wrapper && _glyph is not null && wrapper.Children.Contains(_glyph))
            wrapper.Children.Clear();
        _button.Content = null;
        _glyph = null;
        _button.Padding = _padding;
        _button.Width = _width;
        if (_profile is null)
        {
            _button.Content = _original;
            return;
        }
        double vertical = (_padding.Top + _padding.Bottom) / 2;
        _button.Padding = new Thickness(_padding.Left, vertical, _padding.Right, vertical);
        _button.Width = double.IsNaN(_width) ? double.NaN : _width + 30;
        var visual = _original as UIElement ?? new TextBlock
        {
            Text = _original?.ToString() ?? "", FontFamily = _button.FontFamily,
            FontSize = _button.FontSize, FontWeight = _button.FontWeight,
            CharacterSpacing = _button.CharacterSpacing, VerticalAlignment = VerticalAlignment.Center,
            RenderTransform = new TranslateTransform
            { Y = Math.Round(_button.FontSize * (_button.FontWeight.Weight >= 600 ? .22 : .15), 1) }
        };
        if (_original is UIElement && _padding.Top != _padding.Bottom)
        {
            // Preserve the original optical offset only for its content, not the badge.
            _offsetHost = new Border { Child = visual, VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = new TranslateTransform { Y = (_padding.Top - _padding.Bottom) / 2 } };
            visual = _offsetHost;
        }
        _glyph = new BoardPadGlyph(_action, Math.Ceiling(Math.Max(25, (_button.FontSize * .77 + 8) / .75)));
        _glyph.Show(_profile, _button.Foreground);
        UpdateOpacity();
        _button.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { _glyph, visual }
        };
    }
}

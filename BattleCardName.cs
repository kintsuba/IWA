using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.UI.ViewManagement;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class BattleCardName : Panel
{
    private static readonly UISettings SystemUi = new();
    private readonly TextBlock _text;
    private readonly TranslateTransform _slide = new();
    private readonly RectangleGeometry _window = new();
    private Storyboard? _animation;
    private double _overflow;
    private bool _hovered;
    private bool _keyboardFocused;

    internal BattleCardName(string name)
    {
        _text = Text(name, 10.5, Ink, role: FontRole.CardCaption);
        _text.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        _text.TextWrapping = TextWrapping.NoWrap;
        _text.TextTrimming = TextTrimming.None;
        _text.RenderTransform = _slide;
        AutomationProperties.SetAccessibilityView(_text, AccessibilityView.Raw);
        Children.Add(_text);
        Clip = _window;
        Unloaded += (_, _) =>
        {
            _hovered = _keyboardFocused = false;
            UpdateMotion();
        };
    }

    internal void SetScale(double scale) =>
        _text.FontSize = UiFonts.Size(FontRole.CardCaption, 10.5 * Math.Clamp(scale, 0.86, 1.3));

    internal void Track(FrameworkElement card, Control? focusable)
    {
        card.PointerEntered += (_, _) =>
        {
            _hovered = true;
            UpdateMotion();
        };
        card.PointerExited += (_, _) =>
        {
            _hovered = false;
            UpdateMotion();
        };
        if (focusable is null) return;
        focusable.GotFocus += (_, _) =>
        {
            _keyboardFocused = focusable.FocusState == FocusState.Keyboard;
            UpdateMotion();
        };
        focusable.LostFocus += (_, _) =>
        {
            _keyboardFocused = false;
            UpdateMotion();
        };
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return new Size(0, Math.Ceiling(_text.FontSize * 1.55));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double width = _text.DesiredSize.Width;
        double left = Math.Max(0, (finalSize.Width - width) / 2);
        double top = Math.Max(0, (finalSize.Height - _text.DesiredSize.Height) / 2);
        _text.Arrange(new Rect(left, top, width, _text.DesiredSize.Height));
        _window.Rect = new Rect(0, 0, finalSize.Width, finalSize.Height);
        double overflow = Math.Max(0, width - finalSize.Width);
        if (_overflow != overflow)
        {
            _overflow = overflow;
            UpdateMotion();
        }
        return finalSize;
    }

    private void UpdateMotion()
    {
        _animation?.Stop();
        _animation = null;
        _slide.X = 0;
        if ((!_hovered && !_keyboardFocused) || _overflow <= 1 || !SystemUi.AnimationsEnabled) return;

        double travel = Math.Max(0.3, _overflow / 29);
        const double delay = 0.45;
        double farEdge = delay + travel;
        double returnStart = farEdge + 0.65;
        var motion = new DoubleAnimationUsingKeyFrames
        {
            EnableDependentAnimation = true,
            KeyFrames =
            {
                Frame(0, 0),
                Frame(delay, 0),
                Frame(farEdge, -_overflow),
                Frame(returnStart, -_overflow),
                Frame(returnStart + travel, 0)
            }
        };
        Storyboard.SetTarget(motion, _slide);
        Storyboard.SetTargetProperty(motion, nameof(TranslateTransform.X));
        _animation = new Storyboard { Children = { motion } };
        _animation.Begin();
    }

    private static LinearDoubleKeyFrame Frame(double seconds, double value) =>
        new() { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds)), Value = value };
}

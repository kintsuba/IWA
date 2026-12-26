using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;

namespace IWA;

internal static class CardMotion
{
    internal static bool Enabled => new UISettings().AnimationsEnabled;

    internal static void Deal(IEnumerable<FrameworkElement> cards)
    {
        if (!Enabled) return;
        var motion = new Storyboard();
        foreach (var card in cards)
        {
            var scale = new ScaleTransform();
            card.RenderTransform = scale;
            card.RenderTransformOrigin = new(.5, .5);
            Add(motion, scale, nameof(ScaleTransform.ScaleX), .76, 1, 155);
            Add(motion, card, nameof(UIElement.Opacity), .42, 1, 155);
        }
        if (motion.Children.Count > 0) motion.Begin();
    }

    internal static Storyboard SlideParty(FrameworkElement party, TranslateTransform offset,
        double fromOffset, double fromOpacity, bool visible, double hiddenOffset = 24)
    {
        var motion = new Storyboard();
        Add(motion, offset, nameof(TranslateTransform.Y), fromOffset, visible ? 0 : hiddenOffset, 165);
        Add(motion, party, nameof(UIElement.Opacity), fromOpacity, visible ? 1 : 0, 165);
        return motion;
    }

    internal static Storyboard Encounter(FrameworkElement overlay, FrameworkElement card)
    {
        var motion = new Storyboard();
        var scale = new ScaleTransform();
        card.RenderTransform = scale;
        card.RenderTransformOrigin = new(.5, .5);
        Add(motion, scale, nameof(ScaleTransform.ScaleX), .68, 1, 125);
        Add(motion, scale, nameof(ScaleTransform.ScaleY), .84, 1, 125);

        AddLinearFrames(motion, overlay, nameof(UIElement.Opacity), FillBehavior.Stop,
            (0, 0), (70, 1), (175, 1), (285, 0));
        return motion;
    }

    internal static Storyboard Effect(CompositeTransform transform, string style, double width, int duration)
    {
        var motion = new Storyboard();
        if (style == "reverse")
        {
            AddLinearFrames(motion, transform, nameof(CompositeTransform.ScaleX), FillBehavior.Stop,
                (0, 1), (duration / 2d, .14), (duration, 1));
        }
        else
        {
            string property = style == "horizontal"
                ? nameof(CompositeTransform.TranslateX) : nameof(CompositeTransform.TranslateY);
            double amplitude = Math.Clamp(width * .045, 2, 5);
            AddLinearFrames(motion, transform, property, FillBehavior.Stop,
                (0, 0), (duration / 4d, amplitude), (duration / 2d, -amplitude),
                (duration * .75, amplitude * .35), (duration, 0));
        }
        return motion;
    }

    internal static int WsnMoveMilliseconds(int? speed, int fallback) =>
        speed is int value ? Math.Clamp(value, 0, 10) * 32 : fallback;

    internal static void AddAuthorMove(Storyboard motion, FrameworkElement card, double x, double y,
        bool flip, int milliseconds, double fromScale = 1)
    {
        var transform = new CompositeTransform();
        card.RenderTransform = transform;
        card.RenderTransformOrigin = new(.5, .5);
        if (!flip)
        {
            Add(motion, transform, nameof(CompositeTransform.TranslateX), 0, x, milliseconds, FillBehavior.HoldEnd);
            Add(motion, transform, nameof(CompositeTransform.TranslateY), 0, y, milliseconds, FillBehavior.HoldEnd);
            return;
        }

        int midpoint = milliseconds / 2;
        AddLinearFrames(motion, transform, nameof(CompositeTransform.ScaleX), FillBehavior.HoldEnd,
            (0, fromScale), (midpoint, 0), (milliseconds, 1));
        // Change height and position only while the card is edge-on.
        if (fromScale != 1) Jump(nameof(CompositeTransform.ScaleY), fromScale, 1);
        Jump(nameof(CompositeTransform.TranslateX), 0, x);
        Jump(nameof(CompositeTransform.TranslateY), 0, y);

        void Jump(string property, double from, double to)
        {
            var jump = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.HoldEnd };
            jump.KeyFrames.Add(new DiscreteDoubleKeyFrame { Value = from, KeyTime = At(0) });
            jump.KeyFrames.Add(new DiscreteDoubleKeyFrame { Value = to, KeyTime = At(midpoint) });
            jump.KeyFrames.Add(new DiscreteDoubleKeyFrame { Value = to, KeyTime = At(milliseconds) });
            Attach(motion, transform, property, jump);
        }
    }

    private static KeyTime At(double milliseconds) =>
        KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(milliseconds));

    private static void AddLinearFrames(Storyboard motion, DependencyObject target, string property,
        FillBehavior fill, params (double Time, double Value)[] frames)
    {
        var timeline = new DoubleAnimationUsingKeyFrames { FillBehavior = fill };
        foreach (var (time, value) in frames)
            timeline.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = At(time), Value = value });
        Attach(motion, target, property, timeline);
    }

    private static void Add(Storyboard motion, DependencyObject target, string property,
        double from, double to, int milliseconds, FillBehavior fill = FillBehavior.Stop)
    {
        // Animate only rendering, not card dimensions or the flow of play.
        var animation = new DoubleAnimation
        {
            From = from, To = to, Duration = new Duration(TimeSpan.FromMilliseconds(milliseconds)),
            FillBehavior = fill,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Attach(motion, target, property, animation);
    }

    private static void Attach(Storyboard motion, DependencyObject target, string property, Timeline animation)
    {
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        motion.Children.Add(animation);
    }
}

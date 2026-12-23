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
        double fromOffset, double fromOpacity, bool visible)
    {
        var motion = new Storyboard();
        Add(motion, offset, nameof(TranslateTransform.Y), fromOffset, visible ? 0 : 24, 165);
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

        var opacity = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        foreach (var (milliseconds, value) in new[] { (0, 0d), (70, 1d), (175, 1d), (285, 0d) })
            opacity.KeyFrames.Add(new LinearDoubleKeyFrame
            {
                KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(milliseconds)),
                Value = value
            });
        Storyboard.SetTarget(opacity, overlay);
        Storyboard.SetTargetProperty(opacity, nameof(UIElement.Opacity));
        motion.Children.Add(opacity);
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
        var width = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.HoldEnd };
        width.KeyFrames.Add(new LinearDoubleKeyFrame { Value = fromScale, KeyTime = At(0) });
        width.KeyFrames.Add(new LinearDoubleKeyFrame { Value = 0, KeyTime = At(midpoint) });
        width.KeyFrames.Add(new LinearDoubleKeyFrame { Value = 1, KeyTime = At(milliseconds) });
        Target(width, nameof(CompositeTransform.ScaleX));
        if (fromScale != 1)
        {
            var height = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.HoldEnd };
            height.KeyFrames.Add(new DiscreteDoubleKeyFrame { Value = fromScale, KeyTime = At(0) });
            height.KeyFrames.Add(new DiscreteDoubleKeyFrame { Value = 1, KeyTime = At(midpoint) });
            height.KeyFrames.Add(new DiscreteDoubleKeyFrame { Value = 1, KeyTime = At(milliseconds) });
            Target(height, nameof(CompositeTransform.ScaleY));
        }
        TeleportAtMidpoint(x, nameof(CompositeTransform.TranslateX));
        TeleportAtMidpoint(y, nameof(CompositeTransform.TranslateY));

        static KeyTime At(int time) => KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(time));

        void TeleportAtMidpoint(double offset, string property)
        {
            var jump = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.HoldEnd };
            jump.KeyFrames.Add(new DiscreteDoubleKeyFrame { Value = 0, KeyTime = At(0) });
            jump.KeyFrames.Add(new DiscreteDoubleKeyFrame { Value = offset, KeyTime = At(midpoint) });
            jump.KeyFrames.Add(new DiscreteDoubleKeyFrame { Value = offset, KeyTime = At(milliseconds) });
            Target(jump, property);
        }

        void Target(Timeline timeline, string property)
        {
            Storyboard.SetTarget(timeline, transform);
            Storyboard.SetTargetProperty(timeline, property);
            motion.Children.Add(timeline);
        }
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
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        motion.Children.Add(animation);
    }
}

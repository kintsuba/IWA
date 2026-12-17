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

    private static void Add(Storyboard motion, DependencyObject target, string property,
        double from, double to, int milliseconds)
    {
        // Animate only rendering, not card dimensions or the flow of play.
        var animation = new DoubleAnimation
        {
            From = from, To = to, Duration = new Duration(TimeSpan.FromMilliseconds(milliseconds)),
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        motion.Children.Add(animation);
    }
}

using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private async Task TryPlayCardEffectAsync(JsonObject effect, int duration, CancellationToken cancellation)
    {
        if (effect["target"] is not JsonObject target || Integer(target["id"]) is not int id ||
            String(target["side"]) is not string side ||
            String(effect["style"]) is not ("reverse" or "horizontal" or "vertical")) return;
        string? style = String(effect["style"]);
        var card = _battle.Visibility == Visibility.Visible
            ? _battle.CardForEffect(side, id)
            : side == "party" && _party.Visibility == Visibility.Visible ? _party.CardForEffect(id) : null;
        if (card is not { Visibility: Visibility.Visible, ActualWidth: > 0 }) return;

        // Keep transforms on the card face, not on its layout or the surrounding table.
        // A reverse is a brief width collapse and reveal, not a persistent card flip.
        var transform = new CompositeTransform();
        Transform oldTransform = card.RenderTransform;
        var oldOrigin = card.RenderTransformOrigin;
        card.RenderTransformOrigin = new(.5, .5);
        card.RenderTransform = transform;
        var timeline = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        double amplitude = Math.Clamp(card.ActualWidth * .045, 2, 5);
        var frames = style == "reverse" ? new[] { 1d, .14, 1d }
            : new[] { 0d, amplitude, -amplitude, amplitude * .35, 0d };
        for (int i = 0; i < frames.Length; i++)
            timeline.KeyFrames.Add(new LinearDoubleKeyFrame
            {
                KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds((double)duration * i / (frames.Length - 1))),
                Value = frames[i]
            });
        Storyboard.SetTarget(timeline, transform);
        Storyboard.SetTargetProperty(timeline, style switch
        {
            "reverse" => nameof(CompositeTransform.ScaleX),
            "horizontal" => nameof(CompositeTransform.TranslateX),
            _ => nameof(CompositeTransform.TranslateY)
        });
        var animation = new Storyboard { Children = { timeline } };
        try
        {
            cancellation.ThrowIfCancellationRequested();
            animation.Begin();
            await Task.Delay(duration, cancellation);
        }
        finally
        {
            animation.Stop();
            card.RenderTransform = oldTransform;
            card.RenderTransformOrigin = oldOrigin;
        }
    }
}

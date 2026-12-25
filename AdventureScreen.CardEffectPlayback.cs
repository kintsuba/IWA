using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private async Task TryPlayCardEffectAsync(JsonObject effect, int duration, CancellationToken cancellation)
    {
        string? style = String(effect["style"]);
        if (effect["target"] is not JsonObject target || Integer(target["id"]) is not int id ||
            String(target["side"]) is not string side ||
            style is not ("reverse" or "horizontal" or "vertical")) return;
        var card = _battle.Visibility == Visibility.Visible
            ? _battle.CardForEffect(side, id)
            : side == "party" && _party.Visibility == Visibility.Visible ? _party.CardForEffect(id) : null;
        if (card is not { IsLoaded: true, Visibility: Visibility.Visible, ActualWidth: > 0, ActualHeight: > 0 }) return;
        var bounds = card.TransformToVisual(_numericEffectLayer).TransformBounds(
            new Windows.Foundation.Rect(0, 0, card.ActualWidth, card.ActualHeight));
        if (!NumericTargetVisible(card, new Windows.Foundation.Point(bounds.X + bounds.Width / 2,
            bounds.Y + bounds.Height / 2))) return;

        // Keep transforms on the card face, not on its layout or the surrounding table.
        // A reverse is a brief width collapse and reveal, not a persistent card flip.
        var transform = new CompositeTransform();
        Transform oldTransform = card.RenderTransform;
        var oldOrigin = card.RenderTransformOrigin;
        card.RenderTransformOrigin = new(.5, .5);
        card.RenderTransform = transform;
        var animation = CardMotion.Effect(transform, style, card.ActualWidth, duration);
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

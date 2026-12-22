using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace IWA;

internal sealed partial class AdventureScreen
{
    // The viewport scales the complete Py surface. Keep authored art in its
    // original 455 x 180 clip independently of the text's scroll position.
    private readonly Canvas _largeDialogueArtLayer = new()
    {
        Margin = new Thickness(15, 0, 0, 0), IsHitTestVisible = false, Visibility = Visibility.Collapsed,
        Clip = new RectangleGeometry { Rect = new Rect(0, 0, DialogueWidth - 15, DialogueHeight) }
    };
    private readonly Image _largeDialogueArt = new() { IsHitTestVisible = false, Stretch = Stretch.None };

    private void ShowLargeDialogueArt(JsonNode result, ImageSource? portrait)
    {
        if (portrait is WriteableBitmap full && ScenarioImageLayers.IsFullDialogueComposite(full))
        {
            _speakerPortrait.Opacity = 0;
            _largeDialogueArtLayer.Margin = new Thickness(0);
            _largeDialogueArtLayer.Clip = new RectangleGeometry { Rect = new Rect(0, 0, DialogueWidth, DialogueHeight) };
            ScenarioDensityArt.SetSource(_largeDialogueArt, full);
            _largeDialogueArt.Stretch = Stretch.Fill;
            Canvas.SetTop(_largeDialogueArt, 0);
            _largeDialogueArt.Width = DialogueWidth;
            _largeDialogueArt.Height = DialogueHeight;
            _largeDialogueArtLayer.Visibility = Visibility.Visible;
            return;
        }
        _largeDialogueArtLayer.Margin = new Thickness(15, 0, 0, 0);
        _largeDialogueArtLayer.Clip = new RectangleGeometry { Rect = new Rect(0, 0, DialogueWidth - 15, DialogueHeight) };
        _largeDialogueArt.Stretch = Stretch.None;
        if (IsNativeDialogueArt(result) && portrait is WriteableBitmap bitmap &&
            !ScenarioArtViewport.IsStandardCard(bitmap.PixelWidth, bitmap.PixelHeight))
        {
            _speakerPortrait.Opacity = 0; // Keep the original text inset and accessible portrait.
            ScenarioDensityArt.SetSource(_largeDialogueArt, bitmap);
            Canvas.SetTop(_largeDialogueArt, (DialogueHeight - bitmap.PixelHeight) / 2);
            _largeDialogueArt.Width = bitmap.PixelWidth;
            _largeDialogueArt.Height = bitmap.PixelHeight;
            _largeDialogueArtLayer.Visibility = Visibility.Visible;
        }
        else
        {
            _speakerPortrait.Opacity = 1;
            ScenarioDensityArt.SetSource(_largeDialogueArt, null);
            _largeDialogueArtLayer.Visibility = Visibility.Collapsed;
        }
    }

    // Only explicit imagery on message actions, never resolved adventurer/cast
    // portrait slots or JPDC captures. Py works can reuse a single large PNG in
    // the message window and in a menu/cast card, each with a different crop.
    private bool IsNativeDialogueArt(JsonNode result)
    {
        string? asset = String(result["portrait"]);
        return result["speaker_slot"] is null && result["speaker_enemy_id"] is null &&
            result["speaker_companion_id"] is null && !IsEffectBoosterAlias(asset) &&
            (!string.IsNullOrWhiteSpace(asset) || result["portrait_image"] is JsonArray { Count: > 0 });
    }
}

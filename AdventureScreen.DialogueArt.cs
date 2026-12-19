using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private readonly Canvas _largeDialogueArtLayer = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly RectangleGeometry _largeDialogueArtClip = new();
    private readonly RectangleGeometry _legacyDialogueBodyClip = new();
    private readonly Image _largeDialogueArt = new() { IsHitTestVisible = false, Stretch = Stretch.None };
    private double _largeDialogueArtHeight;

    private void AttachLargeDialogueArt()
    {
        _largeDialogueArtLayer.Clip = _largeDialogueArtClip;
        _largeDialogueArtLayer.Children.Add(_largeDialogueArt);
        SetColumnSpan(_largeDialogueArtLayer, 2);
        _messageBody.Children.Insert(0, _largeDialogueArtLayer);
        _messageBody.LayoutUpdated += (_, _) => PositionLargeDialogueArt();
    }

    private void ShowLargeDialogueArt(JsonNode result, ImageSource? portrait)
    {
        if (IsNativeDialogueArt(result) && portrait is WriteableBitmap bitmap &&
            !ScenarioArtViewport.IsStandardCard(bitmap.PixelWidth, bitmap.PixelHeight))
        {
            _speakerPortrait.Opacity = 0; // Keep the original text inset and accessible portrait.
            _largeDialogueArt.Source = bitmap;
            _largeDialogueArt.Width = bitmap.PixelWidth;
            _largeDialogueArt.Height = bitmap.PixelHeight;
            _largeDialogueArtHeight = Math.Min(180, bitmap.PixelHeight);
            _largeDialogueArtLayer.Visibility = Visibility.Visible;
            _messageBody.Height = 180;
            _messageBody.Clip = _legacyDialogueBodyClip;
            _message.LineHeight = _glyphMessage.LineHeight = 24;
            _message.MaxLines = _glyphMessage.MaxLines = _wsn ? 0 : 7;
        }
        else
        {
            _speakerPortrait.Opacity = 1;
            _largeDialogueArt.Source = null;
            _largeDialogueArtHeight = 0;
            _largeDialogueArtLayer.Visibility = Visibility.Collapsed;
            _messageBody.Height = double.NaN;
            _messageBody.Clip = null;
            _message.LineHeight = _glyphMessage.LineHeight = 0;
            _message.MaxLines = _glyphMessage.MaxLines = 0;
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

    private void PositionLargeDialogueArt()
    {
        if (_largeDialogueArtHeight == 0 || _largeDialogueArtLayer.ActualWidth <= 0 || _largeDialogueArtLayer.ActualHeight <= 0)
            return;
        double height = Math.Min(180, _largeDialogueArtLayer.ActualHeight);
        var bodyClip = new Rect(0, 0, _largeDialogueArtLayer.ActualWidth, height);
        if (_legacyDialogueBodyClip.Rect != bodyClip) _legacyDialogueBodyClip.Rect = bodyClip;
        var clip = new Rect(0, 0, Math.Min(455, _largeDialogueArtLayer.ActualWidth), height);
        if (_largeDialogueArtClip.Rect != clip) _largeDialogueArtClip.Rect = clip;
        double top = (height - _largeDialogueArt.Height) / 2;
        if (Canvas.GetTop(_largeDialogueArt) != top) Canvas.SetTop(_largeDialogueArt, top);
    }
}

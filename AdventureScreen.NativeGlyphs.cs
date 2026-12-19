using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private readonly Canvas _nativeGlyphLayer = new() { IsHitTestVisible = false };
    private readonly RectangleGeometry _nativeGlyphClip = new();
    private readonly List<(FrameworkElement Slot, Image Art)> _nativeGlyphs = [];
    private double _nativeGlyphHeight;

    private void AttachNativeGlyphLayer()
    {
        _nativeGlyphLayer.Clip = _nativeGlyphClip;
        SetColumn(_nativeGlyphLayer, 1);
        // The authored portrait is below the glyph, but regular text remains readable above it.
        _messageBody.Children.Insert(_messageBody.Children.IndexOf(_glyphMessage), _nativeGlyphLayer);
        _messageBody.LayoutUpdated += (_, _) => PlaceNativeGlyphs();
        _messageScroll.ViewChanged += (_, _) => PlaceNativeGlyphs();
    }

    private void ClearNativeGlyphs()
    {
        _nativeGlyphs.Clear();
        _nativeGlyphLayer.Children.Clear();
        _nativeGlyphHeight = 0;
    }

    private void AddNativeGlyph(FrameworkElement slot, Image glyph, double width, double height)
    {
        glyph.Width = width;
        glyph.Height = height;
        _nativeGlyphs.Add((slot, glyph));
        _nativeGlyphLayer.Children.Add(glyph);
    }

    private void PlaceNativeGlyphs()
    {
        if (_nativeGlyphs.Count == 0 || _nativeGlyphLayer.ActualWidth <= 0 ||
            _nativeGlyphLayer.ActualHeight <= 0) return;
        var clip = new Rect(0, _messageScroll.VerticalOffset, Math.Min(_nativeGlyphLayer.ActualWidth,
            _speakerPortrait.Source is null ? 455 : 356), Math.Min(170, _messageScroll.ViewportHeight));
        if (_nativeGlyphClip.Rect != clip) _nativeGlyphClip.Rect = clip;
        foreach (var (slot, art) in _nativeGlyphs)
        {
            if (slot.ActualHeight <= 0 || slot.XamlRoot is null) continue;
            Point position = slot.TransformToVisual(_nativeGlyphLayer).TransformPoint(new Point());
            // Reboot adds one logical pixel to each coordinate for a user-provided glyph.
            // Do not center by the bitmap height: tall art is authored to extend down from the cell.
            double inset = _wsn ? 1 : 0;
            double x = position.X + inset;
            double y = position.Y + inset;
            if (Canvas.GetLeft(art) != x) Canvas.SetLeft(art, x);
            if (Canvas.GetTop(art) != y) Canvas.SetTop(art, y);
        }
    }
}

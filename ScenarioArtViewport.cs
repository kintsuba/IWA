using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace IWA;

// Render exceptional scenario images in logical CardWirth pixels, not as scaled thumbnails.
// Each surface has its own origin; the same bitmap can therefore contain different artwork
// for the field and the character detail screen.
internal sealed class ScenarioArtViewport : Grid
{
    private ScenarioArtViewport(ImageSource source, double pixelWidth, double pixelHeight,
        double width, double height, double left, double top, bool adaptive = true)
    {
        IsHitTestVisible = false;
        var plane = new Canvas
        {
            Width = width, Height = height,
            Clip = new RectangleGeometry { Rect = new Rect(0, 0, width, height) }
        };
        var image = new Image { Width = pixelWidth, Height = pixelHeight, Stretch = Stretch.Fill };
        ScenarioDensityArt.SetSource(image, source, adaptive);
        Canvas.SetLeft(image, left);
        Canvas.SetTop(image, top);
        plane.Children.Add(image);
        Children.Add(new Viewbox { Child = plane, Stretch = Stretch.Uniform });
    }

    internal static (int Width, int Height) PixelSize(ImageSource source) => source switch
    {
        WriteableBitmap pixels => (pixels.PixelWidth, pixels.PixelHeight),
        BitmapImage bitmap => (bitmap.PixelWidth, bitmap.PixelHeight),
        _ => (0, 0)
    };

    internal static bool IsStandardCard(int width, int height) =>
        width <= 74 && height <= 94 || width == 148 && height == 188;

    internal static ScenarioArtViewport? Menu(ImageSource source, bool adaptive = true)
    {
        if (ScenarioImageLayers.IsComposite(source)) return new(source, 80, 110, 80, 110, 0, 0, adaptive);
        var (width, height) = PixelSize(source);
        return IsStandardCard(width, height) ? null : new(source, width, height, 80, 110, 3, 13);
    }

    internal static ScenarioArtViewport? Cast(ImageSource source, bool adaptive = true)
    {
        if (ScenarioImageLayers.IsComposite(source)) return new(source, 95, 130, 95, 130, 0, 0, adaptive);
        var (width, height) = PixelSize(source);
        const double frameWidth = 95, frameHeight = 130;
        return IsStandardCard(width, height) ? null :
            new(source, width, height, frameWidth, frameHeight, (frameWidth - width) / 2, (frameHeight - height) / 2);
    }

    internal static ScenarioArtViewport? Status(ImageSource source)
    {
        if (ScenarioImageLayers.IsComposite(source)) return Cast(source);
        var (width, height) = PixelSize(source);
        return IsStandardCard(width, height) ? null : TopLeft(source, width, height, 187, 100);
    }

    internal static ScenarioArtViewport? Notice(ImageSource source)
    {
        var (width, height) = PixelSize(source);
        return IsStandardCard(width, height) ? null : TopLeft(source, width, height, 237, 300);
    }

    private static ScenarioArtViewport TopLeft(ImageSource source, int width, int height, int maxWidth, int maxHeight)
    {
        var view = new ScenarioArtViewport(source, width, height, Math.Min(width, maxWidth),
            Math.Min(height, maxHeight), 0, 0)
        {
            MaxWidth = maxWidth, MaxHeight = maxHeight
        };
        // Width and height are bounded by the clip plane and shrink together on a narrow display.
        if (view.Children[0] is Viewbox fitted)
            fitted.StretchDirection = StretchDirection.DownOnly;
        return view;
    }
}

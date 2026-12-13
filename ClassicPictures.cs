using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace IWA;

internal static class ClassicPictures
{
    internal static bool HasPicture(string name) =>
        System.IO.File.Exists(System.IO.Path.Combine(AppContext.BaseDirectory, "ClassicTitle", name + ".png"));

    internal static FrameworkElement Picture(string name, CompositionStretch stretch)
    {
        var host = new Grid { IsHitTestVisible = false };
        if (!HasPicture(name)) return host;
        var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
        var surface = LoadedImageSurface.StartLoadFromUri(new Uri($"ms-appx:///ClassicTitle/{name}.png"));
        var brush = compositor.CreateSurfaceBrush(surface);
        brush.Stretch = stretch;
        brush.BitmapInterpolationMode = CompositionBitmapInterpolationMode.Linear;
        var sprite = compositor.CreateSpriteVisual();
        sprite.Brush = brush;
        sprite.RelativeSizeAdjustment = Vector2.One;
        ElementCompositionPreview.SetElementChildVisual(host, sprite);
        return host;
    }
}

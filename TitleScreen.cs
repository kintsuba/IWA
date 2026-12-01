using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace IWA;

internal sealed class TitleScreen : Grid
{
    public TitleScreen(Action start, Action exit)
    {
        Background = Brush(50, 46, 42);
        Children.Add(Picture("MapOfWirth", CompositionStretch.UniformToFill));
        var logo = Picture("TITLE", CompositionStretch.Uniform);
        logo.MaxWidth = 480;
        logo.Height = 118;
        logo.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(logo);
        var cards = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        cards.Children.Add(Card("スタート", "COMMAND0", start));
        cards.Children.Add(Card("終了", "COMMAND1", exit));
        Children.Add(cards);
    }

    private static SolidColorBrush Brush(byte r, byte g, byte b) => new(Color.FromArgb(255, r, g, b));

    internal static FrameworkElement Picture(string name, CompositionStretch stretch)
    {
        var host = new Grid { IsHitTestVisible = false };
        string file = System.IO.Path.Combine(AppContext.BaseDirectory, "ClassicTitle", name + ".png");
        if (!System.IO.File.Exists(file)) return host;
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

    private sealed class CardButton : Button
    {
        public CardButton() => ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
    }

    private static Grid WithCardShadow(Button button)
    {
        var layer = new Grid { IsHitTestVisible = false };
        var compositor = ElementCompositionPreview.GetElementVisual(layer).Compositor;
        var shadow = compositor.CreateDropShadow();
        shadow.Color = Color.FromArgb(255, 28, 23, 18);
        shadow.Opacity = 0.44f;
        shadow.BlurRadius = 8;
        shadow.Offset = new Vector3(0, 3, 0);
        var caster = compositor.CreateSpriteVisual();
        caster.RelativeSizeAdjustment = Vector2.One;
        caster.Brush = compositor.CreateColorBrush(shadow.Color);
        caster.Shadow = shadow;
        ElementCompositionPreview.SetElementChildVisual(layer, caster);
        var stack = new Grid();
        stack.Children.Add(layer);
        stack.Children.Add(button);
        return stack;
    }

    internal static Grid Card(string label, string image, Action? action, double scale = 1.25, FrameworkElement? customArt = null)
    {

        var face = new Grid { Width = 80 * scale, Height = 110 * scale, Background = Brush(215, 211, 201) };
        face.Children.Add(Picture("NORMAL", CompositionStretch.Fill));
        var art = customArt ?? Picture(image, CompositionStretch.Fill);
        art.IsHitTestVisible = false;
        art.Width = 74 * scale;
        art.Height = 94 * scale;
        art.Margin = new Thickness(0, 13 * scale, 0, 0);
        art.VerticalAlignment = VerticalAlignment.Top;
        face.Children.Add(art);
        face.Children.Add(new TextBlock { Text = label, FontFamily = new FontFamily("Yu Gothic UI"),
            FontSize = 12 * scale, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Brush(27, 26, 24),
            Margin = new Thickness(6, 1, 0, 0), VerticalAlignment = VerticalAlignment.Top });
        var button = new CardButton { Content = face, Padding = new Thickness(0), BorderThickness = new Thickness(0),
            UseSystemFocusVisuals = true, Translation = new Vector3(0, 0, 12),
            TranslationTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(100) } };
        AutomationProperties.SetName(button, label);
        button.PointerEntered += (_, _) => button.Translation = new Vector3(0, -2, 20);
        button.PointerExited += (_, _) => button.Translation = new Vector3(0, 0, 12);
        button.IsEnabled = action is not null;
        if (action is not null) button.Click += (_, _) => action();
        return WithCardShadow(button);
    }
}

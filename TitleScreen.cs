using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

using static IWA.LedgerTheme;

namespace IWA;

internal sealed class TitleScreen : Grid
{
    public TitleScreen(Action start, Action exit)
    {
        SetBackdrop(this);
        var title = new StackPanel { Spacing = 18, Width = 430 };
        var logo = Picture("TITLE", CompositionStretch.Uniform);
        logo.Height = 104;
        if (HasPicture("TITLE"))
            title.Children.Add(logo);
        else
        {
            var heading = Text("CardWirth REIWA", 42, display: true);
            heading.TextAlignment = TextAlignment.Center;
            title.Children.Add(heading);
        }

        var cards = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12,
            HorizontalAlignment = HorizontalAlignment.Center };
        cards.Children.Add(Card("スタート", "COMMAND0", start));
        cards.Children.Add(Card("終了", "COMMAND1", exit));
        title.Children.Add(cards);
        Children.Add(new Viewbox { Child = Cover(Page(title)), StretchDirection = StretchDirection.DownOnly });
    }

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

        var face = new Grid { Width = 80 * scale, Height = 110 * scale, Background = Brush(0xEBD1A5), BorderBrush = Edge, BorderThickness = new Thickness(1) };
        var texture = Picture("NORMAL", CompositionStretch.Fill);
        texture.Opacity = 0.37;
        face.Children.Add(texture);
        var art = customArt ?? Picture(image, CompositionStretch.Fill);
        art.IsHitTestVisible = false;
        art.Width = 74 * scale;
        art.Height = 94 * scale;
        art.Margin = new Thickness(0, 13 * scale, 0, 0);
        art.VerticalAlignment = VerticalAlignment.Top;
        face.Children.Add(art);
        var caption = Text(label, 12 * scale, display: true);
        caption.Margin = new Thickness(5, 1, 4, 0);
        caption.VerticalAlignment = VerticalAlignment.Top;
        caption.TextWrapping = TextWrapping.NoWrap;
        caption.TextTrimming = TextTrimming.CharacterEllipsis;
        face.Children.Add(caption);
        var button = new CardButton { Content = face, Padding = new Thickness(0), BorderThickness = new Thickness(0),
            UseSystemFocusVisuals = true, Translation = new Vector3(0, 0, 12),
            TranslationTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(100) } };
        AutomationProperties.SetName(button, label);
        button.PointerEntered += (_, _) => button.Translation = new Vector3(0, -2, 20);
        button.PointerExited += (_, _) => button.Translation = new Vector3(0, 0, 12);
        button.IsEnabled = action is not null;
        if (!button.IsEnabled) face.Opacity = 0.63;
        if (action is not null) button.Click += (_, _) => action();
        return WithCardShadow(button);
    }
}

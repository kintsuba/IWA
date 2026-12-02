using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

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
            var heading = Heading("CardWirth REIWA", 42);
            heading.TextAlignment = TextAlignment.Center;
            title.Children.Add(heading);
        }

        var cards = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 19,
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

    private static double CaptionHeight => UiFonts.Size(FontRole.CardCaption, 1) > 1
        ? Math.Ceiling(UiFonts.Size(FontRole.CardCaption, 13) * 2.7)
        : 20;

    internal static double CardHeight(double scale) => (90 + CaptionHeight) * scale;

    internal static Grid Card(string label, string image, Action? action, double scale = 1.25, FrameworkElement? customArt = null)
    {
        double captionHeight = CaptionHeight;
        var face = new Grid { Width = 84 * scale, Height = CardHeight(scale), Background = Brush(0xE8D7BB),
            BorderBrush = Brush(0x5C4136), BorderThickness = new Thickness(1, 1, 1, 2) };
        var texture = Picture("NORMAL", CompositionStretch.Fill);
        texture.Opacity = 0.37;
        face.Children.Add(texture);
        var art = customArt ?? Picture(image, CompositionStretch.Uniform);
        art.IsHitTestVisible = false;
        art.Width = 74 * scale;
        art.Height = 84 * scale;
        art.Margin = new Thickness(0, (captionHeight + 2) * scale, 0, 0);
        art.VerticalAlignment = VerticalAlignment.Top;
        face.Children.Add(art);
        var caption = Text(label, 13 * scale, action is null ? Muted : Ink, role: FontRole.CardCaption);
        caption.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        caption.TextAlignment = TextAlignment.Center;
        caption.TextWrapping = captionHeight > 20 ? TextWrapping.Wrap : TextWrapping.NoWrap;
        caption.MaxLines = captionHeight > 20 ? 2 : 1;
        caption.TextTrimming = TextTrimming.CharacterEllipsis;
        face.Children.Add(new Border { Child = caption, Background = Brush(0xF2E7D1), BorderBrush = Edge,
            BorderThickness = new Thickness(0, 0, 0, 1), Height = captionHeight * scale,
            VerticalAlignment = VerticalAlignment.Top });
        var button = new CardButton { Content = face, Padding = new Thickness(0), BorderThickness = new Thickness(0),
            UseSystemFocusVisuals = true, Translation = new Vector3(0, 0, 12),
            TranslationTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(100) } };
        AutomationProperties.SetName(button, label);
        button.PointerEntered += (_, _) => button.Translation = new Vector3(0, -2, 20);
        button.PointerExited += (_, _) => button.Translation = new Vector3(0, 0, 12);
        button.IsEnabled = action is not null;
        if (!button.IsEnabled) art.Opacity = 0.48;
        if (action is not null) button.Click += (_, _) => action();
        return WithShadow(button, blur: 8, depth: 4);
    }
}

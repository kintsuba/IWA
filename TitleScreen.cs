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
    internal LoadingIndicator LastInnLoading { get; } = new();

    public TitleScreen(Action start, Action exit, FrameworkElement footer)
    {
        SetBackdrop(this);
        var title = new StackPanel { Spacing = 24, HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 16, 0, 16) };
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
        title.Children.Add(LastInnLoading);
        title.SizeChanged += (_, e) => cards.Orientation = e.NewSize.Width < 2 * CardWidth + 19
            ? Orientation.Vertical : Orientation.Horizontal;
        Children.Add(new PageViewport(Cover(Page(title), width: 560, height: double.PositiveInfinity), footer, scroll: true));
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

    internal const double CardWidth = 132;
    // Classic's NORMAL.png card face is 80 × 110, regardless of caption size.
    internal static double CardHeight(double width) => width * 11 / 8;

    internal static Grid CardFace(int rows)
    {
        var face = new Grid { Background = CardPaper,
            BorderBrush = Brush(0x5C4136), BorderThickness = new Thickness(1, 1, 1, 2) };
        var texture = Picture("NORMAL", CompositionStretch.Fill);
        texture.Opacity = 0.37;
        face.Children.Add(texture);
        Grid.SetRowSpan(texture, rows);
        return face;
    }

    internal static Grid Card(string label, string image, Action? action, FrameworkElement? customArt = null,
        bool displayOnly = false, double cardWidth = CardWidth)
    {
        var face = CardFace(2);
        face.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        face.RowDefinitions.Add(new RowDefinition());
        var art = customArt;
        if (art is null && HasPicture(image))
        {
            art = Picture(image, CompositionStretch.Uniform);
            art.Margin = new Thickness(3);
        }
        art ??= Icon(image switch
        {
            "COMMAND0" or "COMMAND4" => Symbol.Play,
            "COMMAND1" => Symbol.Back,
            "COMMAND2" => Symbol.Library,
            "COMMAND3" => Symbol.Pictures,
            "COMMAND5" or "COMMAND7" => Symbol.Folder,
            "COMMAND6" => Symbol.Document,
            "COMMAND9" => Symbol.Pause,
            "COMMAND10" => Symbol.Remove,
            "COMMAND11" => Symbol.Save,
            _ => Symbol.Contact
        });
        if (art is SymbolIcon icon)
            art = new Viewbox { Child = icon, MaxWidth = 48, MaxHeight = 48, Margin = new Thickness(0, 6, 0, 6) };
        art.IsHitTestVisible = false;
        face.Children.Add(art);
        Grid.SetRow(art, 1);
        var caption = Text(label, cardWidth < CardWidth ? 14 : 17, action is null && !displayOnly ? Muted : Ink, role: FontRole.CardCaption);
        caption.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        caption.TextAlignment = TextAlignment.Center;
        caption.MaxLines = 2;
        caption.TextTrimming = TextTrimming.CharacterEllipsis;
        int lineCount = caption.FontSize * 7 > cardWidth - 10 ? 2 : 1;
        face.Children.Add(new Border { Child = caption, Background = CaptionPaper, BorderBrush = Edge,
            BorderThickness = new Thickness(0, 0, 0, 1), MinHeight = Math.Ceiling(caption.FontSize * 1.5 * lineCount) + 4,
            Padding = new Thickness(3, 3, 3, 0) });
        if (displayOnly) return FrameCard(face, cardWidth);

        var button = new CardButton { Content = face, Padding = new Thickness(0), BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
            UseSystemFocusVisuals = true, Translation = new Vector3(0, 0, 12),
            TranslationTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(100) } };
        AutomationProperties.SetName(button, label);
        button.PointerEntered += (_, _) => button.Translation = new Vector3(0, -2, 20);
        button.PointerExited += (_, _) => button.Translation = new Vector3(0, 0, 12);
        button.IsEnabled = action is not null;
        if (!button.IsEnabled) art.Opacity = 0.48;
        if (action is not null) button.Click += (_, _) => action();
        return FrameCard(button, cardWidth);
    }

    private static Grid FrameCard(FrameworkElement face, double cardWidth)
    {
        var card = WithShadow(face, blur: 8, depth: 4);
        card.Width = cardWidth;
        card.Height = CardHeight(cardWidth);
        return card;
    }
}

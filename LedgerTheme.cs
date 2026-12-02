using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace IWA;

internal static class LedgerTheme
{
    internal static readonly SolidColorBrush Ink = Brush(0x3F2C21);
    internal static readonly SolidColorBrush Muted = Brush(0x6F543B);
    internal static readonly SolidColorBrush Ivory = Brush(0xF7E7C6);
    internal static readonly SolidColorBrush Edge = Brush(0x9D784F);
    internal static readonly SolidColorBrush Olive = Brush(0x38472E);
    internal static readonly SolidColorBrush Seal = Brush(0x873D32);

    private static readonly Lazy<WriteableBitmap> Grain = new(PaperGrain);

    internal static void SetBackdrop(Grid screen)
    {
        screen.Background = Gradient(0x492D21, 0x201510, new Windows.Foundation.Point(0.8, 1));
        screen.Children.Add(TitleScreen.Picture("MapOfWirth", CompositionStretch.UniformToFill));
        screen.Children.Add(new Border { IsHitTestVisible = false,
            Background = new SolidColorBrush(Color.FromArgb(170, 36, 25, 19)) });
        screen.RequestedTheme = ElementTheme.Light;
    }

    internal static Border Cover(UIElement child, double width = 1140, double height = 650) => new()
    {
        Child = child, Background = Brush(0x583623), BorderBrush = Brush(0x9A7051),
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(6),
        Margin = new Thickness(14), MaxWidth = width, MaxHeight = height
    };

    internal static Border Footer(UIElement child) => new()
    {
        Child = child, Background = Brush(0xDDC299), BorderBrush = Edge,
        BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(16, 8, 16, 8)
    };

    internal static void StyleList(ListView list)
    {
        list.Resources["ListViewItemBackgroundPointerOver"] = Brush(0xEFE4C8);
        list.Resources["ListViewItemBackgroundPressed"] = Brush(0xDFD0AD);
        list.Resources["ListViewItemBackgroundSelected"] = Brush(0xE5CAA1);
        list.Resources["ListViewItemBackgroundSelectedPointerOver"] = Brush(0xDFC193);
        list.Resources["ListViewItemBackgroundSelectedPressed"] = Brush(0xD9B788);
        list.Resources["ListViewItemSelectionIndicatorBrush"] = Seal;
        list.Foreground = Ink;
    }

    internal static void StyleEntry(TextBox entry, double size)
    {
        entry.MinHeight = 38;
        entry.Foreground = Ink;
        entry.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        entry.BorderBrush = Edge;
        entry.BorderThickness = new Thickness(0, 0, 0, 1);
        entry.CornerRadius = new CornerRadius(0);
        entry.FontFamily = new FontFamily("Yu Mincho");
        entry.FontSize = size;
        entry.Padding = new Thickness(4, 4, 4, 3);
        entry.Resources["TextControlBackgroundPointerOver"] = entry.Background;
        entry.Resources["TextControlBackgroundFocused"] = entry.Background;
        entry.Resources["TextControlBorderBrushFocused"] = Seal;
    }

    internal static Grid Page(UIElement child, bool right = false)
    {
        var page = new Grid { Background = Gradient(right ? 0xD3AE7Eu : 0xF4E4C0u, right ? 0xF1DFB9u : 0xDDC095u, new Windows.Foundation.Point(1, 0)),
            BorderBrush = Edge, BorderThickness = new Thickness(1) };
        var texture = new Canvas { IsHitTestVisible = false };
        var grain = new Image { Source = Grain.Value, Stretch = Stretch.Fill };
        texture.Children.Add(grain);
        texture.SizeChanged += (_, args) =>
        {
            grain.Width = args.NewSize.Width;
            grain.Height = args.NewSize.Height;
        };
        page.Children.Add(texture);
        page.Children.Add(new Border { Child = child, BorderBrush = Edge, BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 14, 16, 12), Margin = new Thickness(5) });
        return page;
    }

    private static WriteableBitmap PaperGrain()
    {
        const int size = 384;
        var grain = new WriteableBitmap(size, size);
        var random = new Random(2619);
        byte[] pixels = new byte[size * size * 4];
        for (int offset = 0; offset < pixels.Length; offset += 4)
        {
            byte alpha = (byte)random.Next(12);
            // WinUI uses premultiplied BGRA. Alternate light and dark flecks.
            byte tone = random.Next(2) == 0 ? alpha : (byte)0;
            pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = tone;
            pixels[offset + 3] = alpha;
        }
        using var buffer = grain.PixelBuffer.AsStream();
        buffer.Write(pixels);
        grain.Invalidate();
        return grain;
    }

    internal static Border ProfileCard(TextBlock name, FrameworkElement portrait, TextBlock profile,
        TextBlock aptitude, TextBlock traits)
    {
        name.TextAlignment = profile.TextAlignment = TextAlignment.Center;
        var frame = new Border { Child = portrait, Background = Brush(0x66472F), BorderBrush = Edge,
            BorderThickness = new Thickness(2), Padding = new Thickness(5),
            HorizontalAlignment = HorizontalAlignment.Center };
        var details = Stack(10, Stack(3, FieldLabel("素質"), aptitude),
            Stack(3, FieldLabel("特性"), traits));
        var card = Stack(10, name, frame, profile, details);
        return new Border
        {
            Child = new Border { Child = card, BorderBrush = Edge, BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 12), Margin = new Thickness(4) },
            Background = Gradient(0xF9EDD3, 0xE0BF88, new Windows.Foundation.Point(1, 1)),
            BorderBrush = Brush(0x6B4932), BorderThickness = new Thickness(2),
            MaxWidth = 264, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top
        };
    }

    private static StackPanel Stack(double spacing, params UIElement[] elements)
    {
        var panel = new StackPanel { Spacing = spacing };
        foreach (UIElement element in elements) panel.Children.Add(element);
        return panel;
    }

    internal static Border FieldLabel(string label) => new()
    {
        Child = Text(label, 15, Muted, display: true),
        BorderBrush = Edge, BorderThickness = new Thickness(0, 0, 0, 1),
        Padding = new Thickness(0, 0, 0, 4)
    };

    internal static TextBlock Text(string value, double size, SolidColorBrush? foreground = null, bool display = false) => new()
    {
        Text = value, FontSize = size, Foreground = foreground ?? Ink, TextWrapping = TextWrapping.Wrap,
        FontFamily = new FontFamily(display ? "Yu Mincho" : "Yu Gothic UI"),
        FontWeight = display ? FontWeights.SemiBold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static Color ColorFromRgb(uint rgb) => Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    internal static SolidColorBrush Brush(uint rgb) => new(ColorFromRgb(rgb));

    private static LinearGradientBrush Gradient(uint start, uint end, Windows.Foundation.Point direction) => new()
    {
        StartPoint = new Windows.Foundation.Point(0, 0),
        EndPoint = direction,
        GradientStops =
        [
            new GradientStop { Color = ColorFromRgb(start), Offset = 0 },
            new GradientStop { Color = ColorFromRgb(end), Offset = 1 }
        ]
    };

    internal static Button Button(string label, Action? action = null, bool primary = false, string? accessibleName = null,
        string? toolTip = null)
    {
        var button = new BookButton
        {
            Content = label, Background = primary ? Olive : Brush(0xEBD1A5), Foreground = primary ? Ivory : Ink,
            BorderBrush = primary ? Olive : Edge, BorderThickness = new Thickness(1),
            Padding = new Thickness(11, 5, 11, 6), MinHeight = 36, CornerRadius = new CornerRadius(2),
            FontSize = label == "⚄" ? 20 : 14,
            FontFamily = new FontFamily("Yu Gothic UI"), UseSystemFocusVisuals = true,
            VerticalAlignment = VerticalAlignment.Center
        };
        button.Resources["ButtonBackgroundPointerOver"] = primary ? Brush(0x56623B) : Brush(0xEFE4C8);
        button.Resources["ButtonBackgroundPressed"] = primary ? Brush(0x3A4527) : Brush(0xDFD0AD);
        button.Resources["ButtonForegroundPointerOver"] = button.Foreground;
        button.Resources["ButtonForegroundPressed"] = button.Foreground;
        button.Resources["ButtonBackgroundDisabled"] = Brush(0xD5C3A0);
        button.Resources["ButtonForegroundDisabled"] = Brush(0x564233);
        button.Resources["ButtonBorderBrushDisabled"] = Edge;
        if (accessibleName is not null) AutomationProperties.SetName(button, accessibleName);
        if (toolTip is not null) ToolTipService.SetToolTip(button, toolTip);
        if (action is not null) button.Click += (_, _) => action();
        return button;
    }

    private sealed class BookButton : Button
    {
        public BookButton() => ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
    }
}

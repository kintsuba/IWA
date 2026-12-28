using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace IWA;

// A ColorCell is an operation on the pixels already drawn, not a translucent
// rectangle. Keep the authored rectangle even when it is partly offstage.
internal sealed record AdventureColorBlend(int Index, int Mode, int Gradient, Color Start, Color End,
    double X, double Y, double Width, double Height)
{
    internal static AdventureColorBlend? Read(JsonNode layer, int index, double width, double height)
    {
        if (layer["blend"]?.GetValue<int>() is not (2 or 3 or 4) || ReadColor(layer["rgba"]) is not { } start)
            return null;
        return new(index, layer["blend"]!.GetValue<int>(), layer["gradient"]?.GetValue<int>() ?? 0,
            start, ReadColor(layer["end_rgba"]) ?? start,
            layer["x"]?.GetValue<double>() ?? 0, layer["y"]?.GetValue<double>() ?? 0, width, height);
    }

    internal Image Create() => new() { Width = Width, Height = Height, Stretch = Stretch.Fill,
        Tag = this, IsHitTestVisible = false };

    internal void Apply(Image target, byte[] bgra, int stageWidth, int stageHeight, int density = 1)
    {
        int left = (int)Math.Clamp(Math.Ceiling(X * density), 0, stageWidth);
        int top = (int)Math.Clamp(Math.Ceiling(Y * density), 0, stageHeight);
        int right = (int)Math.Clamp(Math.Ceiling((X + Width) * density), 0, stageWidth);
        int bottom = (int)Math.Clamp(Math.Ceiling((Y + Height) * density), 0, stageHeight);
        int w = right - left, h = bottom - top;
        if (w <= 0 || h <= 0) return;
        byte[] output = new byte[w * h * 4];
        for (int row = 0; row < h; row++)
        for (int col = 0; col < w; col++)
        {
            int per = Gradient == 1 ? Fraction((left + col) / (double)density - X, Width) :
                Gradient == 2 ? Fraction((top + row) / (double)density - Y, Height) : 0;
            int alpha = Interpolate(Start.A, End.A, per);
            int source = ((top + row) * stageWidth + left + col) * 4;
            int dest = (row * w + col) * 4;
            output[dest] = Channel(bgra[source], Interpolate(Start.B, End.B, per), alpha, Mode);
            output[dest + 1] = Channel(bgra[source + 1], Interpolate(Start.G, End.G, per), alpha, Mode);
            output[dest + 2] = Channel(bgra[source + 2], Interpolate(Start.R, End.R, per), alpha, Mode);
            output[dest + 3] = 255;
        }
        var raster = new WriteableBitmap(w, h);
        using (var stream = raster.PixelBuffer.AsStream()) stream.Write(output);
        raster.Invalidate();
        target.Source = raster;
        target.Width = w / (double)density;
        target.Height = h / (double)density;
        Canvas.SetLeft(target, left / (double)density);
        Canvas.SetTop(target, top / (double)density);
    }

    private static int Fraction(double position, double size) =>
        (int)Math.Clamp(Math.Floor(position * 256 / size), 0, 255);

    private static int Interpolate(int from, int to, int fraction)
    {
        if (from == to || fraction == 0) return from;
        int d = to - from;
        return Math.Clamp(from + ((d * fraction + (d >= 0 ? 128 : -128)) >> 8), 0, 255);
    }

    // CardWirthPy-Reboot preserves the CW 1.50 rounding for partially transparent
    // additive/subtractive/multiplicative cells. Opaque multiply uses pygame's
    // RGB multiply (white is neutral).
    internal static byte Channel(int destination, int source, int alpha, int mode)
    {
        static int Fixed(int value) => Math.Clamp((value + 128) >> 8, 0, 255);
        int value = alpha == 0 ? destination : mode switch
        {
            2 => alpha == 255 ? destination + source : Fixed(destination * 255 + source * alpha),
            3 => alpha == 255 ? destination - source :
                Math.Max(Fixed(destination * (255 - alpha)), destination - Fixed(source * alpha)),
            4 => alpha == 255 ? (destination * source + 255) >> 8 :
                Fixed(destination * Fixed(source * alpha + (255 - alpha) * 255)),
            _ => destination,
        };
        return (byte)Math.Clamp(value, 0, 255);
    }

    internal static Color? ReadColor(JsonNode? channels)
    {
        if (channels is not JsonArray { Count: 4 } values) return null;
        var bytes = new byte[4];
        for (int i = 0; i < bytes.Length; i++)
            if (values[i] is not JsonValue channel || !channel.TryGetValue(out bytes[i])) return null;
        return Color.FromArgb(bytes[3], bytes[0], bytes[1], bytes[2]);
    }
}

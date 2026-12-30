using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace IWA;

internal static class AdventureBackgroundPortrait
{
    private const uint PortraitWidth = 74;
    private const uint PortraitHeight = 94;

    internal static async Task<Image> CreateAsync(string path, double width, double height, bool expand, bool smooth)
    {
        using var file = File.OpenRead(path);
        // With expand disabled Py keeps the native image at (0, 0) and clips
        // it to the cell. With expand enabled it clips to the Classic portrait
        // area instead, scales that transparent canvas, then draws the cell.
        var cropped = await PortraitImages.ReadAsync(file,
            expand ? PortraitWidth : (uint)Math.Min(width, uint.MaxValue),
            expand ? PortraitHeight : (uint)Math.Min(height, uint.MaxValue));
        uint cropWidth = (uint)cropped.PixelWidth, cropHeight = (uint)cropped.PixelHeight;
        if (!expand)
            return new Image { Source = cropped, Width = cropWidth, Height = cropHeight, Stretch = Stretch.Fill };

        var pixels = new byte[checked((int)(cropWidth * cropHeight * 4))];
        using (var buffer = cropped.PixelBuffer.AsStream()) buffer.ReadExactly(pixels);

        var framed = new byte[PortraitWidth * PortraitHeight * 4];
        for (int row = 0; row < cropHeight; row++)
            pixels.AsSpan(row * (int)cropWidth * 4, (int)cropWidth * 4).CopyTo(framed.AsSpan(row * (int)PortraitWidth * 4));

        using var scaled = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, scaled);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, PortraitWidth, PortraitHeight, 96, 96, framed);
        // Bound the bitmap allocation for author-defined dimensions larger than the scene.
        encoder.BitmapTransform.ScaledWidth = (uint)Math.Min(width, 1264);
        encoder.BitmapTransform.ScaledHeight = (uint)Math.Min(height, 840);
        encoder.BitmapTransform.InterpolationMode = smooth ? BitmapInterpolationMode.Linear : BitmapInterpolationMode.NearestNeighbor;
        await encoder.FlushAsync();
        scaled.Seek(0);
        var expanded = new BitmapImage();
        await expanded.SetSourceAsync(scaled);
        return new Image { Source = expanded, Width = width, Height = height, Stretch = Stretch.Fill };
    }
}

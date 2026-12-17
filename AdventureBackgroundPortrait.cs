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
        bool colorKey = path.EndsWith(".cwkey", StringComparison.Ordinal)
            || (file.ReadByte() == 'B' && file.ReadByte() == 'M');
        file.Position = 0;
        using var stream = file.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        if ((ulong)decoder.PixelWidth * decoder.PixelHeight > 8_000_000)
            throw new IOException("The background portrait is too large.");

        // With expand disabled Py keeps the native image at (0, 0) and clips
        // it to the cell. With expand enabled it clips to the Classic portrait
        // area instead, scales that transparent canvas, then draws the cell.
        uint cropWidth = Math.Min(decoder.PixelWidth, expand ? PortraitWidth : (uint)Math.Min(width, uint.MaxValue));
        uint cropHeight = Math.Min(decoder.PixelHeight, expand ? PortraitHeight : (uint)Math.Min(height, uint.MaxValue));
        var transform = new BitmapTransform { Bounds = new BitmapBounds { Width = cropWidth, Height = cropHeight } };
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8,
            colorKey ? BitmapAlphaMode.Ignore : BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        byte[] pixels = data.DetachPixelData();

        // Match IWA card art's top-left transparency key for BMP portraits.
        if (colorKey)
        {
            byte blue = pixels[0], green = pixels[1], red = pixels[2];
            for (int index = 0; index < pixels.Length; index += 4)
                if (pixels[index] == blue && pixels[index + 1] == green && pixels[index + 2] == red)
                    Array.Clear(pixels, index, 4);
                else pixels[index + 3] = 255;
        }

        if (!expand)
        {
            var bitmap = new WriteableBitmap((int)cropWidth, (int)cropHeight);
            using var bitmapPixels = bitmap.PixelBuffer.AsStream();
            bitmapPixels.Write(pixels);
            bitmap.Invalidate();
            return new Image
            {
                Source = bitmap, Width = cropWidth, Height = cropHeight, Stretch = Stretch.Fill
            };
        }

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

using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;

namespace IWA;

// Portraits use the same rules for all source paths, including legacy .cwkey/.img
// caches. General scenario materials retain their independent mask rules.
internal static class PortraitImages
{
    internal static bool UsesCornerKey(Stream stream)
    {
        stream.Position = 0;
        try
        {
            Span<byte> header = stackalloc byte[8];
            int count = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
            if (count >= 2 && header[..2].SequenceEqual("BM"u8)) return true;
            if (count != 8 || !header.SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
                return false;
            stream.Position = 0;
            return !ScenarioImages.HasPngAlpha(stream);
        }
        finally { stream.Position = 0; }
    }

    internal static async Task<WriteableBitmap> ReadAsync(Stream stream, uint? cropWidth = null, uint? cropHeight = null, uint? maxEdge = null)
    {
        bool corner = UsesCornerKey(stream);
        using var source = stream.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(source);
        if (decoder.PixelWidth == 0 || decoder.PixelHeight == 0 ||
            (ulong)decoder.PixelWidth * decoder.PixelHeight > 8_000_000 ||
            (maxEdge is uint limit && (decoder.PixelWidth > limit || decoder.PixelHeight > limit)))
            throw new IOException("The portrait is too large.");
        // Cropping starts at (0,0), so the key is always the original corner.
        uint width = Math.Min(decoder.PixelWidth, cropWidth ?? decoder.PixelWidth);
        uint height = Math.Min(decoder.PixelHeight, cropHeight ?? decoder.PixelHeight);
        if (width == 0 || height == 0) throw new IOException("The portrait has no visible area.");
        var transform = cropWidth.HasValue || cropHeight.HasValue
            ? new BitmapTransform { Bounds = new BitmapBounds { Width = width, Height = height } }
            : new BitmapTransform();
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8,
            corner ? BitmapAlphaMode.Ignore : BitmapAlphaMode.Premultiplied,
            transform, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        var pixels = data.DetachPixelData();
        if (corner) ScenarioImages.ApplyCornerKey(pixels);
        var bitmap = new WriteableBitmap((int)width, (int)height);
        using var buffer = bitmap.PixelBuffer.AsStream();
        buffer.Write(pixels);
        bitmap.Invalidate();
        return bitmap;
    }
}

using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;

namespace IWA;

internal static class ScenarioImages
{
    internal static WriteableBitmap Thumbnail(WriteableBitmap source, int edge)
    {
        int oldWidth = source.PixelWidth, oldHeight = source.PixelHeight;
        double scale = Math.Min(1, (double)edge / Math.Max(oldWidth, oldHeight));
        if (scale == 1) return source;
        int width = Math.Max(1, (int)Math.Round(oldWidth * scale));
        int height = Math.Max(1, (int)Math.Round(oldHeight * scale));
        var pixels = new byte[checked(oldWidth * oldHeight * 4)];
        using (var input = source.PixelBuffer.AsStream()) input.ReadExactly(pixels);
        var small = new byte[width * height * 4];
        for (int y = 0; y < height; ++y)
        for (int x = 0; x < width; ++x)
        {
            int sx = (2 * x + 1) * oldWidth / (2 * width), sy = (2 * y + 1) * oldHeight / (2 * height);
            Buffer.BlockCopy(pixels, (sy * oldWidth + sx) * 4, small, (y * width + x) * 4, 4);
        }
        var target = new WriteableBitmap(width, height);
        using (var output = target.PixelBuffer.AsStream()) output.Write(small);
        target.Invalidate();
        return target;
    }

    internal static async Task<ImageSource> ReadCardArtAsync(Stream stream, int decodeWidth, uint? maxEdge = null,
        bool preservePixelSize = false, bool backgroundMask = false)
    {
        bool bitmap = stream.ReadByte() == 'B' && stream.ReadByte() == 'M';
        stream.Position = 0;
        using var source = stream.AsRandomAccessStream();
        bool colorKey = bitmap || stream is FileStream file && file.Name.EndsWith(".cwkey", StringComparison.Ordinal);
        if (colorKey || maxEdge.HasValue || preservePixelSize || backgroundMask)
        {
            var decoder = await BitmapDecoder.CreateAsync(source);
            if (decoder.PixelWidth == 0 || decoder.PixelHeight == 0 ||
                (ulong)decoder.PixelWidth * decoder.PixelHeight > 8_000_000 ||
                (maxEdge is uint limit && (decoder.PixelWidth > limit || decoder.PixelHeight > limit)))
                throw new IOException("The scenario bitmap is too large to preview.");
            // Preserve intrinsic transparency. Py-Reboot ignores JPEG masks for modern scenarios.
            bool useCorner = backgroundMask && decoder.DecoderInformation.CodecId != BitmapDecoder.JpegDecoderId;
            var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8,
                colorKey ? BitmapAlphaMode.Ignore : BitmapAlphaMode.Premultiplied,
                new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            var pixels = data.DetachPixelData();
            if (useCorner && !colorKey)
            {
                colorKey = true;
                for (int i = 3; i < pixels.Length; i += 4)
                    if (pixels[i] != 255) { colorKey = false; break; }
            }
            if (colorKey)
            {
                byte blue = pixels[0], green = pixels[1], red = pixels[2];
                for (int index = 0; index < pixels.Length; index += 4)
                    if (pixels[index] == blue && pixels[index + 1] == green && pixels[index + 2] == red)
                        Array.Clear(pixels, index, 4);
                    else pixels[index + 3] = 255;
            }
            var art = new WriteableBitmap((int)decoder.PixelWidth, (int)decoder.PixelHeight);
            using var buffer = art.PixelBuffer.AsStream();
            buffer.Write(pixels);
            art.Invalidate();
            return art;
        }
        var decoded = new BitmapImage { DecodePixelWidth = decodeWidth };
        await decoded.SetSourceAsync(source);
        return decoded;
    }
}

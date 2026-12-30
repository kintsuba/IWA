using System.Buffers.Binary;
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
        bool preservePixelSize = false, bool backgroundMask = false, bool cardMask = false)
    {
        bool bitmap = stream.ReadByte() == 'B' && stream.ReadByte() == 'M';
        stream.Position = 0;
        // A PNG may explicitly supply alpha even when every decoded pixel is opaque.
        // Only assets without that information should inherit the original corner mask.
        bool pngHasAlpha = cardMask && HasPngAlpha(stream);
        using var source = stream.AsRandomAccessStream();
        bool colorKey = bitmap || stream is FileStream file && file.Name.EndsWith(".cwkey", StringComparison.Ordinal);
        if (colorKey || maxEdge.HasValue || preservePixelSize || backgroundMask || cardMask)
        {
            var decoder = await BitmapDecoder.CreateAsync(source);
            if (decoder.PixelWidth == 0 || decoder.PixelHeight == 0 ||
                (ulong)decoder.PixelWidth * decoder.PixelHeight > 8_000_000 ||
                (maxEdge is uint limit && (decoder.PixelWidth > limit || decoder.PixelHeight > limit)))
                throw new IOException("The scenario bitmap is too large to preview.");
            // CardWirth/Py apply corner masking to card and speaker art. A background
            // cell instead opts in, and Py-Reboot ignores modern JPEG background masks.
            bool useCorner = (cardMask && !pngHasAlpha) ||
                (backgroundMask && decoder.DecoderInformation.CodecId != BitmapDecoder.JpegDecoderId);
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
                ApplyCornerKey(pixels);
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

    internal static async Task<ImageSource> ReadBackgroundAsync(Stream stream, bool mask)
    {
        if (mask) return await ReadCardArtAsync(stream, 0, backgroundMask: true);
        using var source = stream.AsRandomAccessStream();
        // RE bounds the compressed material transfer; also bound decoded pixels
        // before WinUI allocates a bitmap from the returned byte buffer.
        if (stream is MemoryStream)
        {
            var decoder = await BitmapDecoder.CreateAsync(source);
            if (decoder.PixelWidth == 0 || decoder.PixelHeight == 0 ||
                (ulong)decoder.PixelWidth * decoder.PixelHeight > 16_777_216)
                throw new IOException("The scenario background image is too large.");
            source.Seek(0);
        }
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(source);
        return bitmap;
    }

    internal static void ApplyCornerKey(byte[] pixels)
    {
        byte blue = pixels[0], green = pixels[1], red = pixels[2];
        for (int index = 0; index < pixels.Length; index += 4)
            if (pixels[index] == blue && pixels[index + 1] == green && pixels[index + 2] == red)
                Array.Clear(pixels, index, 4);
            else pixels[index + 3] = 255;
    }

    internal static bool HasPngAlpha(Stream stream)
    {
        try
        {
            Span<byte> signature = stackalloc byte[8];
            if (stream.ReadAtLeast(signature, signature.Length, throwOnEndOfStream: false) != signature.Length ||
                !signature.SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return false;
            Span<byte> chunk = stackalloc byte[8];
            Span<byte> ihdr = stackalloc byte[13];
            while (stream.ReadAtLeast(chunk, chunk.Length, throwOnEndOfStream: false) == chunk.Length)
            {
                uint length = BinaryPrimitives.ReadUInt32BigEndian(chunk);
                if ((long)length + 4 > stream.Length - stream.Position) break;
                var type = chunk[4..];
                if (type.SequenceEqual("IHDR"u8) && length == ihdr.Length)
                {
                    stream.ReadExactly(ihdr);
                    if (ihdr[9] is 4 or 6) return true;
                    stream.Seek(4, SeekOrigin.Current); // CRC
                }
                else
                {
                    if (type.SequenceEqual("tRNS"u8)) return true;
                    if (type.SequenceEqual("IDAT"u8) || type.SequenceEqual("IEND"u8)) break;
                    stream.Seek((long)length + 4, SeekOrigin.Current);
                }
            }
            return false;
        }
        finally { stream.Position = 0; }
    }
}

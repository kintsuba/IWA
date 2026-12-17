using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;

namespace IWA;

internal static class ScenarioImages
{
    internal static async Task<ImageSource> ReadCardArtAsync(Stream stream, int decodeWidth)
    {
        bool bitmap = stream.ReadByte() == 'B' && stream.ReadByte() == 'M';
        stream.Position = 0;
        using var source = stream.AsRandomAccessStream();
        if (bitmap || stream is FileStream file && file.Name.EndsWith(".cwkey", StringComparison.Ordinal))
        {
            var decoder = await BitmapDecoder.CreateAsync(source);
            if ((ulong)decoder.PixelWidth * decoder.PixelHeight > 8_000_000)
                throw new IOException("The scenario bitmap is too large to preview.");
            var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
                new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            var pixels = data.DetachPixelData();
            byte blue = pixels[0], green = pixels[1], red = pixels[2];
            for (int index = 0; index < pixels.Length; index += 4)
                if (pixels[index] == blue && pixels[index + 1] == green && pixels[index + 2] == red)
                    Array.Clear(pixels, index, 4);
                else pixels[index + 3] = 255;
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

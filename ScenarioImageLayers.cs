using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace IWA;

// Authored Py ImagePaths are not individual thumbnails. Blit each source on the
// logical card plane in XML order, preserving its alpha and original placement.
internal static class ScenarioImageLayers
{
    internal sealed record Layer(byte[] Image, string Position, int Density, int? PcNumber, string? BaseCardType = null);
    private sealed class Marker { }
    private static readonly ConditionalWeakTable<ImageSource, Marker> Composites = new();
    private static readonly ConditionalWeakTable<ImageSource, Marker> FullDialogueComposites = new();
    private const int MaxBytes = 2 * 1024 * 1024;
    private const int MaxLayers = 16;
    private const int RasterScale = 2;

    internal static bool IsComposite(ImageSource source) => Composites.TryGetValue(source, out _);
    internal static bool IsFullDialogueComposite(ImageSource source) => FullDialogueComposites.TryGetValue(source, out _);

    internal static Layer[]? Read(JsonNode? value)
    {
        if (value is not JsonArray { Count: > 0 and <= MaxLayers } array) return null;
        int total = 0;
        var result = new List<Layer>(array.Count);
        foreach (var entry in array.OfType<JsonObject>())
        {
            var bytes = entry["image"] as JsonArray;
            total = checked(total + (bytes?.Count ?? 0));
            if (total > MaxBytes) throw new IOException("The scenario image layers are too large.");
            byte[] image = bytes?.Select(b => b!.GetValue<byte>()).ToArray() ?? [];
            string position = entry["position"]?.GetValue<string>() ?? "default";
            int density = entry["density"]?.GetValue<int>() ?? 1;
            if (density is not (1 or 2 or 4 or 8)) density = 1;
            int? pc = entry["pc_number"]?.GetValue<int>();
            string? baseCardType = entry["base_card_type"]?.GetValue<string>();
            if (baseCardType is null && entry["base_card"]?.GetValue<bool>() == true)
                baseCardType = entry["path"]?.GetValue<string>()?.EndsWith("??Card", StringComparison.Ordinal) == true
                    ? "normal" : "large";
            result.Add(new(image, position, density, pc is >= 1 and <= 6 ? pc : null, baseCardType));
        }
        return result.ToArray();
    }

    internal static Task<ImageSource?> ComposeAsync(JsonNode? value, bool portrait,
        Func<int, Task<ImageSource?>>? party = null) => ComposeAsync(Read(value), portrait, party);

    internal static async Task<ImageSource?> ComposeAsync(IReadOnlyList<Layer>? layers, bool portrait,
        Func<int, Task<ImageSource?>>? party = null)
    {
        if (layers is null || layers.Count == 0) return null;
        if (layers.Count > MaxLayers || layers.Sum(l => (long)l.Image.Length) > MaxBytes)
            throw new IOException("The scenario image layers exceed the supported limit.");
        int logicalWidth = portrait ? 95 : 80, logicalHeight = portrait ? 130 : 110;
        var canvas = new byte[logicalWidth * RasterScale * logicalHeight * RasterScale * 4];
        bool loaded = false;
        foreach (var layer in layers)
        {
            ImageSource? source = null;
            int density = layer.Density is 2 or 4 or 8 ? layer.Density : 1;
            if (layer.PcNumber is int pc && party is not null)
            {
                source = await party(pc - 1);
                density = 1;
            }
            else if (layer.Image.Length > 0)
            {
                using var stream = new MemoryStream(layer.Image, writable: false);
                // Decode each source separately: alpha / the corner mask must be applied
                // before blitting, not once to the flattened card.
                source = await ScenarioImages.ReadCardArtAsync(stream, 0, maxEdge: 2048,
                    preservePixelSize: true, cardMask: true);
            }
            if (source is not WriteableBitmap bitmap) continue;
            var pixels = new byte[checked(bitmap.PixelWidth * bitmap.PixelHeight * 4)];
            using (var data = bitmap.PixelBuffer.AsStream()) data.ReadExactly(pixels);
            Blit(canvas, logicalWidth, logicalHeight, pixels, bitmap.PixelWidth, bitmap.PixelHeight,
                density, layer.Position, portrait, RasterScale);
            loaded = true;
        }
        if (!loaded) return null;
        var result = new WriteableBitmap(logicalWidth * RasterScale, logicalHeight * RasterScale);
        using (var output = result.PixelBuffer.AsStream()) output.Write(canvas);
        result.Invalidate();
        Composites.Add(result, new Marker());
        return result;
    }

    // Talk art occupies a common portrait region, not a normal-card frame. Py
    // centers each image vertically and then overlays subsequent images in XML order.
    // Existing modern message text/inset stays usable at responsive window sizes.
    internal static async Task<ImageSource?> ComposeDialogueAsync(JsonNode? value,
        Func<int, Task<ImageSource?>>? party = null)
    {
        var layers = Read(value);
        if (layers is null || layers.Length == 0) return null;
        var decoded = new List<(Layer Layer, WriteableBitmap Bitmap, int Density)>();
        foreach (var layer in layers)
        {
            ImageSource? source = null;
            int density = layer.Density;
            if (layer.PcNumber is int pc && party is not null)
            {
                source = await party(pc - 1);
                density = 1;
            }
            else if (layer.Image.Length > 0)
            {
                using var stream = new MemoryStream(layer.Image, writable: false);
                source = await ScenarioImages.ReadCardArtAsync(stream, 0, maxEdge: 2048,
                    preservePixelSize: true, cardMask: true);
            }
            if (source is WriteableBitmap bitmap)
                decoded.Add((layer, bitmap, density));
        }
        if (decoded.Count == 0) return null;
        const int maxWidth = 455, maxHeight = 180;
        // Static Center is relative to the entire original message window, not
        // the left-hand speaker portrait. Keep all layers in one raster so a
        // dynamic speaker and a static overlay can overlap in authored order.
        bool fullWindow = decoded.Any(p => p.Layer.BaseCardType is null && p.Layer.Position == "center");
        // Ordinary Talk sources are 74x94. Preserve larger logical art (bounded
        // to the original dialogue rectangle) instead of rescaling each layer.
        int width = fullWindow ? 470 : Math.Min(maxWidth, decoded.Max(p => (p.Bitmap.PixelWidth + p.Density - 1) / p.Density +
            (p.Layer.BaseCardType == "normal" ? 3 : 0)));
        int height = fullWindow ? maxHeight : Math.Min(maxHeight, decoded.Max(p => (p.Bitmap.PixelHeight + p.Density - 1) / p.Density +
            (p.Layer.BaseCardType == "normal" ? 10 : 0)));
        if (width <= 0 || height <= 0) return null;
        var target = new byte[width * RasterScale * height * RasterScale * 4];
        int xmove = fullWindow ? decoded.Max(p =>
        {
            var size = DialogueCardOffset(p.Layer, (double)p.Bitmap.PixelWidth / p.Density,
                (double)p.Bitmap.PixelHeight / p.Density);
            return Math.Max(0, -size.X);
        }) : 0;
        foreach (var (layer, bitmap, density) in decoded)
        {
            var pixels = new byte[checked(bitmap.PixelWidth * bitmap.PixelHeight * 4)];
            using (var data = bitmap.PixelBuffer.AsStream()) data.ReadExactly(pixels);
            double logicalWidth = (double)bitmap.PixelWidth / density;
            double logicalHeight = (double)bitmap.PixelHeight / density;
            int dx = layer.BaseCardType == "normal" ? 3 : layer.Position == "center" ?
                (int)Math.Floor((width - logicalWidth) / 2) : 0;
            int dy = (int)Math.Floor((height - logicalHeight) / 2) + (layer.BaseCardType == "normal" ? 5 : 0);
            if (fullWindow)
            {
                var offset = DialogueCardOffset(layer, logicalWidth, logicalHeight);
                dx = layer.BaseCardType is not null ? 15 + offset.X :
                    layer.Position == "center" ? (int)Math.Floor((470 - logicalWidth) / 2) : 15;
                dx += xmove;
                dy = layer.BaseCardType is not null ? offset.Y : (int)Math.Floor((180 - logicalHeight) / 2);
            }
            BlitAt(target, width * RasterScale, height * RasterScale, pixels, bitmap.PixelWidth,
                bitmap.PixelHeight, density, RasterScale, dx * RasterScale, dy * RasterScale);
        }
        var result = new WriteableBitmap(width * RasterScale, height * RasterScale);
        using (var output = result.PixelBuffer.AsStream()) output.Write(target);
        result.Invalidate();
        if (fullWindow) FullDialogueComposites.Add(result, new Marker());
        return result;
    }

    private static (int X, int Y) DialogueCardOffset(Layer layer, double width, double height)
    {
        if (layer.BaseCardType is null) return (0, 0);
        bool large = layer.BaseCardType == "large";
        int cardWidth = large ? 95 : 80, cardHeight = large ? 130 : 110;
        bool center = layer.Position == "center" || layer.Position != "top_left" && large;
        int x = center ? (int)Math.Floor((cardWidth - width) / 2) : large ? 11 : 3;
        int y = center ? (int)Math.Floor((cardHeight - height) / 2) : large ? 18 : 13;
        if (large) x -= 10;
        return (x, (180 - cardHeight) / 2 + y);
    }

    // Pure BGRA-premultiplied compositing, split from the WinUI decoder for tests.
    internal static void Blit(byte[] target, int logicalWidth, int logicalHeight, byte[] source,
        int sourceWidth, int sourceHeight, int density, string position, bool portrait, int outputScale)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0 || density <= 0 || outputScale <= 0) return;
        int width = logicalWidth * outputScale, height = logicalHeight * outputScale;
        // Original positions are logical CardWirth pixels. Explicit Center centers
        // the art on the whole base card, including negative origins for oversized art.
        bool center = position == "center" || position != "top_left" && portrait;
        int dx = center ? (int)Math.Floor((logicalWidth - (double)sourceWidth / density) / 2) * outputScale
            : (portrait ? 11 : 3) * outputScale;
        int dy = center ? (int)Math.Floor((logicalHeight - (double)sourceHeight / density) / 2) * outputScale
            : (portrait ? 18 : 13) * outputScale;
        BlitAt(target, width, height, source, sourceWidth, sourceHeight, density, outputScale, dx, dy);
    }

    private static void BlitAt(byte[] target, int width, int height, byte[] source, int sourceWidth,
        int sourceHeight, int density, int outputScale, int dx, int dy)
    {
        int sw = checked((int)Math.Ceiling((double)sourceWidth * outputScale / density));
        int sh = checked((int)Math.Ceiling((double)sourceHeight * outputScale / density));
        for (int y = Math.Max(0, dy); y < Math.Min(height, dy + sh); ++y)
            for (int x = Math.Max(0, dx); x < Math.Min(width, dx + sw); ++x)
            {
                int sx = Math.Min(sourceWidth - 1, (x - dx) * density / outputScale);
                int sy = Math.Min(sourceHeight - 1, (y - dy) * density / outputScale);
                int si = (sy * sourceWidth + sx) * 4, ti = (y * width + x) * 4;
                // Both source and destination buffers are premultiplied.
                int inv = 255 - source[si + 3];
                for (int k = 0; k < 4; ++k)
                    target[ti + k] = (byte)Math.Min(255, source[si + k] + (target[ti + k] * inv + 127) / 255);
            }
    }
}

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
    internal sealed record Variant(int Density, byte[] Image);
    internal sealed record Layer(byte[] Image, string Position, int Density, int? PcNumber,
        string? BaseCardType = null, Variant[]? Variants = null, bool PartyPortrait = false);
    private sealed class Marker { }
    private static readonly ConditionalWeakTable<ImageSource, Marker> Composites = new();
    private static readonly ConditionalWeakTable<ImageSource, Marker> FullDialogueComposites = new();
    private const int MaxBytes = 2 * 1024 * 1024;
    private const int MaxLayers = 16;
    internal static bool ValidDensity(int density) => density is 1 or 2 or 4 or 8 or 16;

    internal static byte[] ReadBytes(JsonArray data)
    {
        var bytes = new byte[data.Count];
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] = data[i]!.GetValue<byte>();
        return bytes;
    }

    internal static Variant[] ReadVariants(JsonNode? node, ref int total)
    {
        if (node is not JsonArray variants) return [];
        var result = new List<Variant>();
        foreach (var variant in variants.OfType<JsonObject>().Take(4))
        {
            if (variant["density"] is not JsonValue densityValue || !densityValue.TryGetValue<int>(out int density)) continue;
            if (density == 1 || !ValidDensity(density) || result.Any(v => v.Density == density) ||
                variant["image"] is not JsonArray { Count: > 0 } data) continue;
            if (data.Count > MaxBytes - total) continue;
            try
            {
                byte[] bytes = ReadBytes(data);
                total += bytes.Length;
                result.Add(new(density, bytes));
            }
            catch (Exception error) when (error is InvalidOperationException or FormatException)
            {
                // A malformed optional variant never prevents a base image.
            }
        }
        return result.ToArray();
    }

    private static IEnumerable<Variant> Candidates(Layer layer, int scale)
    {
        // Old saved layers with only a high-density primary retain their
        // original meaning. New variants are selected only at eligible scales.
        var eligible = (layer.Variants ?? []).Where(v => v.Density <= scale);
        if (layer.Image.Length > 0)
            eligible = eligible.Append(new(layer.Density, layer.Image));
        return eligible.OrderByDescending(v => v.Density);
    }

    private static bool HasVariant(Layer layer) => layer.Variants is { Length: > 0 };

    private static async Task<(WriteableBitmap? Bitmap, int Density)> DecodeAsync(Layer layer, int scale,
        Func<int, Task<ImageSource?>>? party)
    {
        if (layer.PcNumber is int pc && party is not null)
            return (await party(pc - 1) as WriteableBitmap, 1);
        foreach (var candidate in Candidates(layer, scale))
        {
            try
            {
                using var stream = new MemoryStream(candidate.Image, writable: false);
                var source = layer.PartyPortrait
                    ? await PortraitImages.ReadAsync(stream, maxEdge: 8192)
                    : await ScenarioImages.ReadCardArtAsync(stream, 0, maxEdge: 8192,
                        preservePixelSize: true, cardMask: true);
                if (source is WriteableBitmap bitmap)
                    return (bitmap, candidate.Density);
            }
            catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException
                or System.Runtime.InteropServices.COMException)
            {
                System.Diagnostics.Trace.TraceWarning("Could not load scenario image density {0}: {1}",
                    candidate.Density, error.Message);
            }
        }
        return (null, 1);
    }

    private static int OutputScale(int scale, int width, int height)
    {
        while (scale > 1 && (long)width * height * scale * scale > 8_000_000) scale /= 2;
        return scale;
    }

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
            byte[] image = bytes is null ? [] : ReadBytes(bytes);
            string position = entry["position"]?.GetValue<string>() ?? "default";
            int density = entry["density"]?.GetValue<int>() ?? 1;
            if (!ValidDensity(density)) density = 1;
            int? pc = entry["pc_number"]?.GetValue<int>();
            string? baseCardType = entry["base_card_type"]?.GetValue<string>();
            if (baseCardType is null && entry["base_card"]?.GetValue<bool>() == true)
                baseCardType = entry["path"]?.GetValue<string>()?.EndsWith("??Card", StringComparison.Ordinal) == true
                    ? "normal" : "large";
            result.Add(new(image, position, density, pc is >= 1 and <= 6 ? pc : null, baseCardType,
                ReadVariants(entry["variants"], ref total), entry["party_portrait"]?.GetValue<bool>() == true));
        }
        return result.ToArray();
    }

    internal static Task<ImageSource?> ComposeAsync(JsonNode? value, bool portrait,
        Func<int, Task<ImageSource?>>? party = null, int initialScale = 1) =>
        ComposeAsync(Read(value), portrait, party, initialScale);

    internal static async Task<ImageSource?> ComposeAsync(IReadOnlyList<Layer>? layers, bool portrait,
        Func<int, Task<ImageSource?>>? party = null, int initialScale = 1)
    {
        if (layers is null || layers.Count == 0) return null;
        if (layers.Count > MaxLayers || layers.Sum(l => (long)l.Image.Length +
                (l.Variants ?? []).Sum(v => (long)v.Image.Length)) > MaxBytes)
            throw new IOException("The scenario image layers exceed the supported limit.");
        int width = portrait ? 95 : 80, height = portrait ? 130 : 110;
        bool adaptive = layers.Any(l => HasVariant(l) || l.Density > 1);
        async Task<ImageSource?> Render(int scale)
        {
            int outputScale = OutputScale(scale, width, height);
            var canvas = new byte[width * outputScale * height * outputScale * 4];
            bool loaded = false;
            foreach (var layer in layers)
            {
                var (bitmap, density) = await DecodeAsync(layer, scale, party);
                if (bitmap is null) continue;
                var pixels = new byte[checked(bitmap.PixelWidth * bitmap.PixelHeight * 4)];
                using (var data = bitmap.PixelBuffer.AsStream()) data.ReadExactly(pixels);
                Blit(canvas, width, height, pixels, bitmap.PixelWidth, bitmap.PixelHeight, density,
                    layer.Position, portrait, outputScale, layer.BaseCardType);
                loaded = true;
            }
            if (!loaded && !adaptive) return null;
            var result = new WriteableBitmap(width * outputScale, height * outputScale);
            using (var output = result.PixelBuffer.AsStream()) output.Write(canvas);
            result.Invalidate();
            Composites.Add(result, new Marker());
            return result;
        }
        var initial = await Render(initialScale);
        if (adaptive && initialScale == 1 && initial is not null)
            ScenarioDensityArt.Register(initial, width, height, Render);
        return initial;
    }

    // Talk art occupies a common portrait region, not a normal-card frame. Py
    // centers each image vertically and then overlays subsequent images in XML order.
    // Existing modern message text/inset stays usable at responsive window sizes.
    internal static async Task<ImageSource?> ComposeDialogueAsync(JsonNode? value,
        Func<int, Task<ImageSource?>>? party = null)
    {
        var layers = Read(value);
        if (layers is null || layers.Length == 0) return null;
        bool adaptive = layers.Any(l => HasVariant(l) || l.Density > 1);
        var dimensions = new List<(Layer Layer, int Width, int Height, int Density)>();
        foreach (var layer in layers)
        {
            var (bitmap, density) = await DecodeAsync(layer, 1, party);
            if (bitmap is null && HasVariant(layer))
                (bitmap, density) = await DecodeAsync(layer, 16, party);
            if (bitmap is not null) dimensions.Add((layer, bitmap.PixelWidth, bitmap.PixelHeight, density));
        }
        if (dimensions.Count == 0) return null;
        const int maxWidth = 455, maxHeight = 180;
        // Static Center is relative to the entire original message window, not
        // the left-hand speaker portrait. Keep all layers in one raster so a
        // dynamic speaker and a static overlay can overlap in authored order.
        bool fullWindow = dimensions.Any(p => p.Layer.BaseCardType is null && p.Layer.Position == "center");
        // Ordinary Talk sources are 74x94. Preserve larger logical art (bounded
        // to the original dialogue rectangle) instead of rescaling each layer.
        int width = fullWindow ? 470 : Math.Min(maxWidth, dimensions.Max(p => (p.Width + p.Density - 1) / p.Density +
            (p.Layer.BaseCardType == "normal" ? 3 : 0)));
        int height = fullWindow ? maxHeight : Math.Min(maxHeight, dimensions.Max(p => (p.Height + p.Density - 1) / p.Density +
            (p.Layer.BaseCardType == "normal" ? 10 : 0)));
        if (width <= 0 || height <= 0) return null;
        async Task<ImageSource?> Render(int scale)
        {
            int outputScale = OutputScale(scale, width, height);
            var target = new byte[width * outputScale * height * outputScale * 4];
            int xmove = fullWindow ? dimensions.Max(p =>
            {
                var size = DialogueCardOffset(p.Layer, (double)p.Width / p.Density,
                    (double)p.Height / p.Density);
                return Math.Max(0, -size.X);
            }) : 0;
            foreach (var layer in layers)
            {
                var (bitmap, density) = await DecodeAsync(layer, scale, party);
                if (bitmap is null) continue;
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
                BlitAt(target, width * outputScale, height * outputScale, pixels, bitmap.PixelWidth,
                    bitmap.PixelHeight, density, outputScale, dx * outputScale, dy * outputScale);
            }
            var result = new WriteableBitmap(width * outputScale, height * outputScale);
            using (var output = result.PixelBuffer.AsStream()) output.Write(target);
            result.Invalidate();
            if (fullWindow) FullDialogueComposites.Add(result, new Marker());
            return result;
        }
        var initial = await Render(1);
        if (adaptive && initial is not null)
            ScenarioDensityArt.Register(initial, width, height, Render);
        return initial;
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
        int sourceWidth, int sourceHeight, int density, string position, bool portrait, int outputScale,
        string? baseCardType = null)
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
        if (baseCardType is "normal" or "large")
        {
            bool largeSource = baseCardType == "large";
            bool centerSource = position == "center" || position != "top_left" && largeSource;
            int targetX = portrait ? 11 : 3, targetY = portrait ? 18 : 13;
            int sourceX = largeSource ? 11 : 3, sourceY = largeSource ? 18 : 13;
            dx = (targetX + (centerSource
                ? (int)Math.Floor(((largeSource ? 95 : 80) - (double)sourceWidth / density) / 2) - sourceX
                : 0)) * outputScale;
            dy = (targetY + (centerSource
                ? (int)Math.Floor(((largeSource ? 130 : 110) - (double)sourceHeight / density) / 2) - sourceY
                : 0)) * outputScale;
        }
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

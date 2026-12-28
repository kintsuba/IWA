using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private const int EffectBoosterPngLimit = 4 * 1024 * 1024;
    private const int EffectBoosterCacheLimit = 8 * 1024 * 1024;
    private const int EffectBoosterEntryLimit = 48;
    private readonly Dictionary<(string Path, bool Mask), byte[]?> _effectBoosterPng = new();
    private readonly Queue<(string Path, bool Mask)> _effectBoosterOrder = new();
    private int _effectBoosterCacheBytes;
    private bool _effectBoosterUnavailable;
    private ulong _effectBoosterEpoch;
    private readonly HashSet<string> _effectBoosterAliases = new(StringComparer.OrdinalIgnoreCase);

    private bool IsEffectBoosterAlias(string? path) =>
        path is { Length: > 0 and <= 1024 } && _effectBoosterAliases.Contains(path.Replace('\\', '/'));

    private void ApplyEffectBoosterEpoch(JsonNode result)
    {
        if (result["effect_booster_epoch"] is not JsonValue value || !value.TryGetValue<ulong>(out ulong epoch) ||
            epoch <= _effectBoosterEpoch) return;
        _effectBoosterEpoch = epoch;
        _effectBoosterAliases.Clear();
        if (result["effect_booster_aliases"] is JsonArray aliases)
        {
            foreach (var alias in aliases.Take(128))
                if (alias is JsonValue entry && entry.TryGetValue<string>(out var path) &&
                    path is { Length: > 0 and <= 1024 })
                    _effectBoosterAliases.Add(path.Replace('\\', '/'));
        }
        _battle.InvalidateImageCache();
        _effectBoosterPng.Clear();
        _effectBoosterOrder.Clear();
        _effectBoosterCacheBytes = 0;
    }

    private async Task<BitmapImage?> ReadEffectBoosterAsync(string asset, bool mask, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (_effectBoosterUnavailable || asset.Length > 1024) return null;
        string path = asset.Replace('\\', '/');
        var key = (path, mask);
        bool cached = _effectBoosterPng.TryGetValue(key, out byte[]? png);
        try
        {
            if (!cached)
            {
                // LoadLayersAsync is awaited by the busy adventure action, after its response.
                // A visual-playback skip must not cancel the line exchange and kill its engine.
                var result = await _engine.RequestAsync(new JsonObject
                {
                    ["command"] = "effect_booster_image",
                    ["path"] = path,
                    ["mask"] = mask
                }, _lifetime.Token);
                cancellation.ThrowIfCancellationRequested();
                png = ReadEffectBoosterPng(result["png"] as JsonArray);
                if (png is null) Trace.TraceWarning("CardWirthRE returned an invalid EffectBooster image.");
            }
            if (png is null)
            {
                if (!cached) CacheEffectBooster(key, null);
                return null;
            }
            using var file = new MemoryStream(png, writable: false);
            using var stream = file.AsRandomAccessStream();
            var image = new BitmapImage();
            await image.SetSourceAsync(stream);
            cancellation.ThrowIfCancellationRequested();
            if (!cached) CacheEffectBooster(key, png);
            return image;
        }
        catch (EngineFailure error) when (error.Code == "engine.unknown_command")
        {
            // Older engines can still play the rest of the scenario.
            _effectBoosterUnavailable = true;
            return null;
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or
            System.Runtime.InteropServices.COMException)
        {
            Trace.TraceWarning("Could not render EffectBooster background: {0}", error.Message);
            if (!cached) CacheEffectBooster(key, null);
            return null;
        }
    }

    // The permanent output of a full-screen fade can be a single opaque color.
    // Inspect the resolved PNG, not the recipe name or a sample of its pixels.
    private async Task<Windows.UI.Color?> ReadUniformEffectBackgroundAsync(JsonNode?[] layers, CancellationToken cancellation)
    {
        if (layers is not [JsonObject layer] || layer["image_path"]?.GetValue<string>() is not string path ||
            (layer["x"]?.GetValue<double>() ?? 0) != 0 || (layer["y"]?.GetValue<double>() ?? 0) != 0 ||
            (layer["width"]?.GetValue<double>() ?? SceneWidth) != SceneWidth ||
            (layer["height"]?.GetValue<double>() ?? SceneHeight) != SceneHeight ||
            layer["foreground"]?.GetValue<bool>() == true ||
            Integer(layer["layer"]) is int number && number != 0 ||
            !_effectBoosterPng.TryGetValue((path.Replace('\\', '/'), layer["mask"]?.GetValue<bool>() == true), out var png) ||
            png is null) return null;
        try
        {
            using var file = new MemoryStream(png, writable: false);
            using var stream = file.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            if (decoder.PixelWidth != SceneWidth || decoder.PixelHeight != SceneHeight) return null;
            var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            cancellation.ThrowIfCancellationRequested();
            byte[] pixels = data.DetachPixelData();
            uint color = BinaryPrimitives.ReadUInt32LittleEndian(pixels);
            if (pixels[3] != 255) return null;
            for (int i = 4; i < pixels.Length; i += 4)
                if (BinaryPrimitives.ReadUInt32LittleEndian(pixels.AsSpan(i, 4)) != color) return null;
            return Windows.UI.Color.FromArgb(255, pixels[2], pixels[1], pixels[0]);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or
            System.Runtime.InteropServices.COMException)
        {
            Trace.TraceWarning("Could not check uniform EffectBooster background: {0}", error.Message);
            return null;
        }
    }

    private static byte[]? ReadEffectBoosterPng(JsonArray? encoded)
    {
        if (encoded is null || encoded.Count is < 33 or > EffectBoosterPngLimit) return null;
        var png = new byte[encoded.Count];
        for (int i = 0; i < png.Length; i++)
        {
            if (encoded[i] is not JsonValue value || !value.TryGetValue(out png[i])) return null;
        }

        if (!png.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            !png.AsSpan(12, 4).SequenceEqual("IHDR"u8)) return null;
        uint width = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4));
        uint height = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4));
        return width is > 0 and <= 4096 && height is > 0 and <= 4096 &&
            (ulong)width * height <= 4 * 1024 * 1024 ? png : null;
    }

    private void CacheEffectBooster((string Path, bool Mask) key, byte[]? png)
    {
        int size = png?.Length ?? 0;
        while (_effectBoosterPng.Count >= EffectBoosterEntryLimit ||
            _effectBoosterCacheBytes + size > EffectBoosterCacheLimit)
        {
            var oldest = _effectBoosterOrder.Dequeue();
            _effectBoosterCacheBytes -= _effectBoosterPng[oldest]?.Length ?? 0;
            _effectBoosterPng.Remove(oldest);
        }
        _effectBoosterPng.Add(key, png);
        _effectBoosterOrder.Enqueue(key);
        _effectBoosterCacheBytes += size;
    }
}

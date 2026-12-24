using System.Diagnostics;
using System.Text.Json.Nodes;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private const int MaterialImageLimit = 2 * 1024 * 1024;
    private const int MaterialCacheLimit = 8 * 1024 * 1024;
    private const int MaterialCacheEntries = 48;
    private readonly Dictionary<string, byte[]?> _materialImages = new(StringComparer.Ordinal);
    private readonly Queue<string> _materialOrder = new();
    private int _materialCacheBytes;
    private bool _materialLookupUnavailable;

    private void UpdateMaterialScope(JsonNode result)
    {
        bool departure = result["skin_departure"]?.GetValue<bool>() == true;
        if (departure == _skinDeparture) return;
        _skinDeparture = departure;
        _materialImages.Clear();
        _materialOrder.Clear();
        _materialCacheBytes = 0;
        _materialLookupUnavailable = false;
        ClearEffectBoosterOverlay();
        ClearEffectBoosterBackdrop();
    }

    private static MemoryStream? EmbeddedImage(JsonNode? image) => image is JsonArray { Count: > 0 } bytes
        ? new MemoryStream(ScenarioImageLayers.ReadBytes(bytes), writable: false) : null;

    private async Task<Stream?> OpenScenarioMaterialAsync(string? asset, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!IsRelativeMaterialName(asset)) return null;
        string name = asset!.Replace('\\', '/');
        // A loose scenario has an exact local file of its own. Keep the original
        // decoder behavior for those files, including files larger than the API
        // transfer bound. Never use the containing folder of a WSN archive as
        // its resource root; only RE can read the archive safely.
        bool archive = _wsn && Path.GetExtension(_scenarioPath).Equals(".wsn", StringComparison.OrdinalIgnoreCase);
        if (!archive && OpenLocalMaterial(name) is { } local) return local;
        if (_materialLookupUnavailable) return OpenLegacyBundledImage(name);
        if (!_materialImages.TryGetValue(name, out byte[]? data))
        {
            try
            {
                // Skipping a visual animation must not cancel the sequential
                // exchange and disconnect the engine (same rule as EffectBooster).
                var result = await _engine.RequestAsync(new JsonObject
                {
                    ["command"] = "scenario_material", ["path"] = name
                }, _lifetime.Token);
                cancellation.ThrowIfCancellationRequested();
                data = ReadMaterialImage(result["image"] as JsonArray);
            }
            catch (EngineFailure error) when (error.Code == "engine.unknown_command")
            {
                _materialLookupUnavailable = true;
                return OpenLegacyBundledImage(name);
            }
            catch (EngineFailure error)
            {
                Trace.TraceWarning("Could not resolve scenario material: {0}", error.Message);
                data = null;
            }
            CacheMaterialImage(name, data);
        }
        cancellation.ThrowIfCancellationRequested();
        return data is null ? null : new MemoryStream(data, writable: false);
    }

    private static byte[]? ReadMaterialImage(JsonArray? image)
    {
        if (image is null || image.Count is 0 or > MaterialImageLimit) return null;
        var bytes = new byte[image.Count];
        for (int i = 0; i < bytes.Length; i++)
            if (image[i] is not JsonValue value || !value.TryGetValue(out bytes[i])) return null;
        return bytes;
    }

    private void CacheMaterialImage(string name, byte[]? data)
    {
        if (_materialImages.ContainsKey(name)) return;
        int size = data?.Length ?? 0;
        while (_materialImages.Count >= MaterialCacheEntries || _materialCacheBytes + size > MaterialCacheLimit)
        {
            var key = _materialOrder.Dequeue();
            _materialCacheBytes -= _materialImages[key]?.Length ?? 0;
            _materialImages.Remove(key);
        }
        _materialImages.Add(name, data);
        _materialOrder.Enqueue(name);
        _materialCacheBytes += size;
    }

    private Stream? OpenLocalMaterial(string name) => AssetPath(name) is string path ? File.OpenRead(path) : null;

    private static Stream? OpenLegacyBundledImage(string name)
    {
        // Old engines know only the original bundled table fallback. Do not
        // search arbitrary user paths when a legacy engine lacks the command.
        string extension = Path.GetExtension(name).ToLowerInvariant();
        if (extension is ".jpy1" or ".jptx" or ".jpdc") return null;
        string stem = Path.GetFileNameWithoutExtension(name);
        foreach (string candidateExtension in new[] { ".png", ".bmp", ".gif", ".jpg" })
        {
            string path = Path.Combine(AppContext.BaseDirectory, "ClassicTable", stem + candidateExtension);
            if (File.Exists(path)) return File.OpenRead(path);
        }
        return null;
    }

    private static bool IsRelativeMaterialName(string? asset)
    {
        if (string.IsNullOrWhiteSpace(asset) || asset.Length > 1024 || Path.IsPathRooted(asset)) return false;
        string[] parts = asset.Replace('\\', '/').Split('/');
        if (parts[^1] is "" or ".") return false;
        foreach (string part in parts)
        {
            if (part == ".") continue;
            if (part is "" or ".." || part.EndsWith(' ') || part.EndsWith('.') ||
                part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || part.Contains(':')) return false;
            string stem = part.Split('.')[0].ToUpperInvariant();
            if (stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length == 4 &&
                (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
                stem[3] is >= '1' and <= '9') return false;
        }
        return true;
    }
}

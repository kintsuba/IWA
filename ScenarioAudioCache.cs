using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace IWA;

// Materialize only bounded engine-provided audio, with a generated name. The
// scenario's filename can never participate in the cache path. The same file
// is reused across repeated requests so existing BGM/channel identity works.
internal sealed class ScenarioAudioCache : IDisposable
{
    internal const int MaxAssetBytes = 8 * 1024 * 1024;
    private const int MaxCacheBytes = 128 * 1024 * 1024;
    private static readonly string[] Extensions = ["wav", "wave", "ogg", "mp3", "mid", "midi", "rmi"];
    private readonly Dictionary<string, (string Path, int Size)> _files = new(StringComparer.Ordinal);
    private string? _directory;
    private int _size;

    internal async Task<string?> StoreAsync(string? data, string? extension, CancellationToken token)
    {
        extension = extension?.TrimStart('.').ToLowerInvariant();
        if (extension is null || !Extensions.Contains(extension) || string.IsNullOrEmpty(data) ||
            data.Length > (MaxAssetBytes + 2) / 3 * 4) return null;
        byte[] bytes;
        try { bytes = Convert.FromBase64String(data); }
        catch (FormatException) { return null; }
        if (bytes.Length == 0 || bytes.Length > MaxAssetBytes) return null;
        string key = Convert.ToHexString(SHA256.HashData(bytes)) + "." + extension;
        if (_files.TryGetValue(key, out var existing)) return existing.Path;
        if (_size > MaxCacheBytes - bytes.Length) return null;
        string? file = null;
        try
        {
            _directory ??= Directory.CreateTempSubdirectory("IWA-audio-").FullName;
            file = Path.Combine(_directory, key);
            using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, true))
                await stream.WriteAsync(bytes, token);
            _files.Add(key, (file, bytes.Length));
            _size += bytes.Length;
            return file;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            if (file is not null && !_files.ContainsKey(key)) Delete(file);
        }
    }

    private static void Delete(string file)
    {
        try { File.Delete(file); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    internal void ReleaseUnused(IReadOnlySet<string> retained)
    {
        foreach (var entry in _files.ToArray())
        {
            if (retained.Contains(entry.Value.Path)) continue;
            Delete(entry.Value.Path);
            if (File.Exists(entry.Value.Path)) continue;
            _files.Remove(entry.Key);
            _size -= entry.Value.Size;
        }
    }

    public void Dispose()
    {
        foreach (var file in _files.Values) Delete(file.Path);
        _files.Clear();
        _size = 0;
        if (_directory is not null)
        {
            try { Directory.Delete(_directory); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            _directory = null;
        }
    }
}

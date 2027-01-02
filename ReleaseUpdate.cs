using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IWA;

internal sealed record ReleaseUpdate(string Version, string Digest, long Size)
{
    internal const string Launcher = "CardWirth REIWA.exe";
    private const string VersionFile = "release-version.txt";
    private const string Repository = "kintsuba/IWA";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(15) };
    private string FileName => $"REIWA-win-x64-{Version}.zip";

    // Compare alpha numbers numerically, including the transition from .9 to .10.
    private static System.Version? Parse(string text) =>
        Regex.IsMatch(text, @"\A[0-9]+\.[0-9]+\.[0-9]+-alpha\.[0-9]+\z") &&
        System.Version.TryParse(text.Replace("-alpha.", "."), out var value) ? value : null;

    internal static ReleaseUpdate? Select(string current, JsonElement releases)
    {
        if (Parse(current) is not { } newest) return null;
        ReleaseUpdate? result = null;
        foreach (var release in releases.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean() ||
                release.GetProperty("tag_name").GetString() is not string tag || !tag.StartsWith('v') ||
                Parse(tag[1..]) is not { } version || version <= newest) continue;
            foreach (var asset in release.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() != $"REIWA-win-x64-{tag[1..]}.zip" ||
                    !asset.TryGetProperty("digest", out var hash) || hash.GetString() is not string digest ||
                    !Regex.IsMatch(digest, @"\Asha256:[0-9a-fA-F]{64}\z") ||
                    asset.GetProperty("size").GetInt64() is not (> 0 and <= 1073741824)) continue;
                newest = version;
                result = new(tag[1..], digest[7..], asset.GetProperty("size").GetInt64());
                break;
            }
        }
        return result;
    }

    internal static async Task<ReleaseUpdate?> CheckAsync()
    {
#if REIWA_DISTRIBUTION
        string current = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, VersionFile)).Trim();
        if (Parse(current) is null) return null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://api.github.com/repos/{Repository}/releases?per_page=30");
        request.Headers.UserAgent.ParseAdd("CardWirth-REIWA/" + current);
        using var response = await Client.SendAsync(request, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false));
        return Select(current, json.RootElement);
#else
        await Task.CompletedTask;
        return Environment.GetEnvironmentVariable("IWA_UPDATE_PREVIEW") == "1"
            ? new("0.1.0-alpha.99", "", 120000000) : null;
#endif
    }

    internal async Task PrepareAsync(CancellationToken token)
    {
        if (Digest.Length == 0) throw new InvalidOperationException("開発版では更新を適用できません。");
        string root = Directory.GetParent(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))!.FullName;
        string old = File.ReadAllText(Path.Combine(root, "App", VersionFile)).Trim();
        if (Parse(old) is not { } installed || Parse(Version) <= installed) throw new InvalidDataException();
        string stage = Path.Combine(root, ".update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(15));
            using var response = await Client.GetAsync($"https://github.com/{Repository}/releases/download/v{Version}/{FileName}",
                HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            await UnpackAsync(stream, stage, timeout.Token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            string folder = Path.Combine(stage, "CardWirth REIWA");
            var start = new ProcessStartInfo(Path.Combine(folder, Launcher))
            {
                WorkingDirectory = folder, UseShellExecute = false,
                ArgumentList = { "--apply-update", Environment.ProcessId.ToString(), old }
            };
            using var helper = Process.Start(start) ?? throw new IOException("更新プログラムを開始できません。");
        }
        catch
        {
            try { Directory.Delete(stage, true); } catch (IOException) { }
            throw;
        }
    }

    internal async Task UnpackAsync(Stream source, string stage, CancellationToken token)
    {
        // Only run code from the exact archive identified by the official release API.
        using var file = new FileStream(Path.Combine(stage, FileName), FileMode.CreateNew,
            FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        byte[] buffer = new byte[81920];
        int count;
        while ((count = await source.ReadAsync(buffer, token)) > 0)
        {
            if (file.Length + count > Size) throw new InvalidDataException();
            await file.WriteAsync(buffer.AsMemory(0, count), token);
        }
        file.Position = 0;
        if (file.Length != Size || !CryptographicOperations.FixedTimeEquals(
            await SHA256.HashDataAsync(file, token), Convert.FromHexString(Digest)))
            throw new InvalidDataException("ダウンロードしたファイルが公開版と一致しません。");
        file.Position = 0;
        ZipFile.ExtractToDirectory(file, stage);
        string folder = Path.Combine(stage, "CardWirth REIWA");
        if (File.ReadAllText(Path.Combine(folder, "App", VersionFile)).Trim() != Version ||
            !File.Exists(Path.Combine(folder, "App", "IWA.exe")) ||
            !File.Exists(Path.Combine(folder, "App", "cardwirth-engine.exe")) ||
            !File.Exists(Path.Combine(folder, Launcher))) throw new InvalidDataException("配布内容が不完全です。");
    }
}

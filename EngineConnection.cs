using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace IWA;

internal sealed class EngineConnection : IAsyncDisposable
{
    private readonly Process _engine;

    internal EngineConnection()
    {
        string executable = Environment.GetEnvironmentVariable("CARDWIRTHRE_ENGINE")
            ?? Path.Combine(AppContext.BaseDirectory, "cardwirth-engine.exe");
        if (!File.Exists(executable))
            throw new FileNotFoundException("CardWirthRE が見つかりません。セット版のフォルダーを確認してください。");
        var utf8 = new UTF8Encoding(false);
        _engine = Process.Start(new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardInputEncoding = utf8, StandardOutputEncoding = utf8
        }) ?? throw new IOException("CardWirthRE を起動できませんでした。");
        _engine.StandardInput.AutoFlush = true;
    }

    // Callers wait for each reply before sending the next input to this session.
    internal async Task<JsonNode> RequestAsync(JsonObject request, CancellationToken cancellation)
    {
        request["version"] = 1;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            await _engine.StandardInput.WriteLineAsync(request.ToJsonString().AsMemory(), timeout.Token);
            string? line = await _engine.StandardOutput.ReadLineAsync(timeout.Token);
            var reply = JsonNode.Parse(line ?? throw new IOException("CardWirthRE の応答がありません。"));
            if (reply?["error"] is JsonNode error)
                throw new InvalidOperationException(error.GetValue<string>());
            return reply?["result"] ?? throw new IOException("CardWirthRE から結果を取得できませんでした。");
        }
        catch (OperationCanceledException)
        {
            Stop();
            cancellation.ThrowIfCancellationRequested();
            throw new TimeoutException("CardWirthRE の応答がタイムアウトしました。");
        }
    }

    public async ValueTask DisposeAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            try { _engine.StandardInput.Close(); }
            catch (IOException) { }
            await _engine.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException) { Stop(); }
        finally { _engine.Dispose(); }
    }

    private void Stop()
    {
        try { _engine.Kill(); }
        catch (InvalidOperationException) { } // It already exited.
    }
}

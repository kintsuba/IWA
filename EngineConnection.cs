using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IWA;

internal sealed class InnConflictException(string message, Exception? inner = null) : InvalidOperationException(message, inner);

internal sealed class EngineDisconnectedException(string message, Exception inner) : IOException(message, inner);

internal sealed class EngineConnection : IAsyncDisposable
{
    private readonly Process _engine;

    private EngineConnection()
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

    internal static Task<EngineConnection> StartAsync(CancellationToken cancellation) =>
        Task.Run(() => new EngineConnection(), cancellation);

    // Callers wait for each reply before sending the next input to this session.
    internal Task<JsonNode> RequestAsync(JsonObject request, CancellationToken cancellation, TimeSpan? operationTimeout = null) =>
        Task.Run(() => ExchangeAsync(request, cancellation, operationTimeout));

    private async Task<JsonNode> ExchangeAsync(JsonObject request, CancellationToken cancellation, TimeSpan? operationTimeout)
    {
        request["version"] = 1;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(operationTimeout ?? TimeSpan.FromSeconds(15));
        try
        {
            await _engine.StandardInput.WriteLineAsync(request.ToJsonString().AsMemory(), timeout.Token);
            string? line = await _engine.StandardOutput.ReadLineAsync(timeout.Token);
            if (line is null) throw new IOException("CardWirthRE の応答がありません。");
            if (JsonNode.Parse(line) is not JsonObject reply)
                throw new JsonException("CardWirthRE の応答形式が正しくありません。");
            if (reply["error"] is JsonValue error && error.TryGetValue<string>(out var message))
            {
                const string conflict = "inn was changed by another session";
                if (message == conflict || message.EndsWith(": " + conflict, StringComparison.Ordinal))
                    throw new InnConflictException(message);
                throw new InvalidOperationException(message);
            }
            return reply["result"] ?? throw new JsonException("CardWirthRE から結果を取得できませんでした。");
        }
        catch (OperationCanceledException error)
        {
            Stop();
            cancellation.ThrowIfCancellationRequested();
            throw new EngineDisconnectedException("CardWirthRE の応答がタイムアウトしました。", error);
        }
        catch (Exception error) when (error is IOException or JsonException)
        {
            Stop();
            throw new EngineDisconnectedException("CardWirthRE との通信が切断されました。", error);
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

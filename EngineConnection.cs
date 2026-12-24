using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IWA;

internal sealed class EngineConnection : IAsyncDisposable
{
    private readonly Process _engine;

    private EngineConnection()
    {
        string executable = Environment.GetEnvironmentVariable("CARDWIRTHRE_ENGINE")
            ?? Path.Combine(AppContext.BaseDirectory, "cardwirth-engine.exe");
        if (!File.Exists(executable))
            throw new LocalizedException(L.Get("Error.EngineMissing"));
        var utf8 = new UTF8Encoding(false);
        var start = new ProcessStartInfo(executable)
        {
            Environment = { ["CARDWIRTH_MANAGED_PORTRAITS"] = DataFolders.Current.Portraits },
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardInputEncoding = utf8, StandardOutputEncoding = utf8
        };
        // Only this process receives the path selected in IWA. Neither the
        // scenario nor an inherited environment variable may choose a root.
        start.Environment.Remove("CARDWIRTH_MATERIAL_ROOT");
        if (ClientSettings.Load().MaterialFolder is { } material)
            start.Environment["CARDWIRTH_MATERIAL_ROOT"] = material;
        start.Environment["CARDWIRTH_SKIN_ROOT"] = DataFolders.Current.Skins;
        _engine = Process.Start(start) ?? throw new LocalizedException(L.Get("Error.EngineStart"));
        _engine.StandardInput.AutoFlush = true;
    }

    internal static Task<EngineConnection> StartAsync(CancellationToken cancellation) =>
        Task.Run(() => new EngineConnection(), cancellation);

    internal static TimeSpan RequestTimeout(JsonObject request, TimeSpan? operationTimeout = null)
    {
        if (operationTimeout is { } specified) return specified;
        string? command = request["command"] is JsonValue value && value.TryGetValue<string>(out var name)
            ? name : null;
        // These requests can run a chain of scenario events before replying.
        return TimeSpan.FromSeconds(command switch
        {
            "start" or "resume" or "choose" or "click" or "ack_wait" or "ack_capture"
                or "ack_effect_booster_frame" or "start_battle_round" or "escape_battle"
                or "use_item" or "use_skill" => 90,
            _ => 15
        });
    }

    // Callers wait for each reply before sending the next input to this session.
    internal Task<JsonNode> RequestAsync(JsonObject request, CancellationToken cancellation, TimeSpan? operationTimeout = null) =>
        Task.Run(() => ExchangeAsync(request, cancellation, operationTimeout));

    private async Task<JsonNode> ExchangeAsync(JsonObject request, CancellationToken cancellation, TimeSpan? operationTimeout)
    {
        request["version"] = 1;
        if (NumericDisplay.ShowNumbers) request["numeric_display"] = NumericDisplay.Debug ? "debug" : "numeric";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(RequestTimeout(request, operationTimeout));
        try
        {
            await _engine.StandardInput.WriteLineAsync(request.ToJsonString().AsMemory(), timeout.Token);
            string? line = await _engine.StandardOutput.ReadLineAsync(timeout.Token);
            if (line is null) throw new IOException("CardWirthRE の応答がありません。");
            if (JsonNode.Parse(line) is not JsonObject reply)
                throw new JsonException("CardWirthRE の応答形式が正しくありません。");
            if (reply["error"] is JsonValue error && error.TryGetValue<string>(out var message))
                throw EngineFailure.FromReply(reply, message);
            return reply["result"] ?? throw new JsonException("CardWirthRE から結果を取得できませんでした。");
        }
        catch (OperationCanceledException error)
        {
            Stop();
            cancellation.ThrowIfCancellationRequested();
            throw new EngineDisconnectedException(L.Get("Error.EngineTimeout"), error);
        }
        catch (Exception error) when (error is IOException or JsonException)
        {
            Stop();
            throw new EngineDisconnectedException(L.Get("Error.EngineDisconnected"), error);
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

using System.Text.Json.Nodes;

namespace IWA;

// The board owns a read-only detail process. Non-seekable archives can reuse
// RE's last validated private mount for image, list and document requests.
// Cancel obsolete selections rather than letting them keep the reader busy;
// the isolated detail process is discarded if its exchange was interrupted.
internal sealed class ScenarioArchiveDetails : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private EngineConnection? _connection;
    private bool _closed;

    private async Task<JsonNode> RequestAsync(JsonObject request, CancellationToken cancellation)
    {
        await _gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (_closed) throw new OperationCanceledException(cancellation);
            _connection ??= await EngineConnection.StartAsync(cancellation).ConfigureAwait(false);
            return await _connection.RequestAsync(request, cancellation, TimeSpan.FromMinutes(3)).ConfigureAwait(false);
        }
        catch (Exception error) when (error is OperationCanceledException or EngineDisconnectedException)
        {
            await ResetAsync().ConfigureAwait(false);
            throw;
        }
        finally { _gate.Release(); }
    }

    internal async Task<(byte[] Primary, ScenarioImageLayers.Variant[] Variants)> ImageAsync(ScenarioView work, CancellationToken cancellation)
    {
        var result = await RequestAsync(EngineClient.WithScenario(new() { ["command"] = "scenario_image" }, work), cancellation);
        var image = result["image"]!.AsArray(); int total = image.Count;
        return (ScenarioImageLayers.ReadBytes(image), ScenarioImageLayers.ReadVariants(result["image_variants"], ref total));
    }
    internal async Task<string[]> DocumentsAsync(ScenarioView work, CancellationToken cancellation)
    {
        var result = await RequestAsync(EngineClient.WithScenario(new() { ["command"] = "scenario_documents" }, work), cancellation);
        return result["documents"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();
    }
    internal async Task<string> DocumentAsync(ScenarioView work, string document, CancellationToken cancellation)
    {
        var result = await RequestAsync(EngineClient.WithScenario(new() { ["command"] = "scenario_document", ["document"] = document }, work), cancellation);
        return result["text"]!.GetValue<string>();
    }
    private async Task ResetAsync()
    {
        if (_connection is { } connection)
        {
            _connection = null;
            await connection.DisposeAsync().ConfigureAwait(false);
        }
    }
    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try { _closed = true; await ResetAsync().ConfigureAwait(false); }
        finally { _gate.Release(); }
    }
}

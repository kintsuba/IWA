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

    internal async Task<JsonNode> RequestAsync(JsonObject request, CancellationToken cancellation)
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

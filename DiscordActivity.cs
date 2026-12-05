using System.Diagnostics;
using System.Globalization;
using DiscordRPC;

namespace IWA;

internal sealed class DiscordActivity : IDisposable
{
    private readonly string? _applicationId = ReadApplicationId();
    private DiscordRpcClient? _client;
    private bool _disposed;

    internal bool IsAvailable => _applicationId is not null;

    internal void SetEnabled(bool enabled)
    {
        if (_disposed) return;

        if (!enabled)
        {
            Stop();
            return;
        }

        if (_client is not null || _applicationId is null) return;

        var client = new DiscordRpcClient(_applicationId) { SkipIdenticalPresence = false };
        client.SetPresence(new RichPresence { Type = ActivityType.Playing });
        if (client.Initialize())
            _client = client;
        else
            client.Dispose();
    }

    private void Stop()
    {
        // The client's graceful shutdown clears the activity and stops reconnecting.
        _client?.Dispose();
        _client = null;
    }

    public void Dispose()
    {
        _disposed = true;
        Stop();
    }

    private static string? ReadApplicationId()
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "DiscordApplicationId.txt");
            if (!File.Exists(path)) return null;

            string id = File.ReadAllText(path).Trim();
            if (ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out ulong value) && value != 0)
                return value.ToString(CultureInfo.InvariantCulture);

            Trace.TraceWarning("Invalid Discord application ID in {0}", path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not load the Discord application ID: {0}", error);
        }
        return null;
    }
}

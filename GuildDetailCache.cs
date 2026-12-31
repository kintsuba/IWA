namespace IWA;

/// <summary>Screen-local detail cache and current request. Accessed only on the UI thread.</summary>
internal sealed class GuildDetailCache
{
    private readonly Dictionary<Uri, GuildEntry> _entries = new();
    private CancellationTokenSource? _pending;

    internal GuildEntry? Get(Uri url) => _entries.GetValueOrDefault(url);

    internal CancellationTokenSource Begin()
    {
        Cancel();
        return _pending = new CancellationTokenSource();
    }

    internal bool IsCurrent(CancellationTokenSource source) =>
        ReferenceEquals(_pending, source) && !source.IsCancellationRequested;

    internal bool TryStore(CancellationTokenSource source, Uri url, GuildEntry entry)
    {
        if (!IsCurrent(source)) return false;
        _entries[url] = entry;
        return true;
    }

    internal void End(CancellationTokenSource source)
    {
        if (ReferenceEquals(_pending, source)) _pending = null;
    }

    internal void Cancel()
    {
        var source = _pending;
        _pending = null;
        source?.Cancel();
    }

    internal void Invalidate()
    {
        // Cancel and detach the old request before clearing so a late completion
        // cannot refill the cache with details from before a listing refresh.
        Cancel();
        _entries.Clear();
    }
}

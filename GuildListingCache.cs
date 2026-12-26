namespace IWA;

/// <summary>Short-lived process-local cache. Entries are only fetched on demand.</summary>
internal sealed class GuildListingCache(TimeProvider time)
{
    private sealed record Entry(long Attempt, long Updated, long? ManualAttempt, GuildPage? Page);
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RefreshCooldown = TimeSpan.FromSeconds(3);
    private const int Capacity = 32;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    internal async Task<GuildPage> GetAsync(string key, bool refresh,
        Func<CancellationToken, Task<GuildPage>> fetch, CancellationToken cancellation)
    {
        await _gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            long now = time.GetTimestamp();
            if (_entries.TryGetValue(key, out var older) && older.Page is { } saved)
            {
                if (!refresh && time.GetElapsedTime(older.Updated, now) < Lifetime)
                    return saved;
                if (refresh && older.ManualAttempt is { } last && time.GetElapsedTime(last, now) < RefreshCooldown)
                    return saved;
            }

            if (older is null && _entries.Count >= Capacity)
                _entries.Remove(_entries.MinBy(pair => pair.Value.Attempt).Key);

            // A failed refresh must not replace the previous good response or extend its life.
            // Only a successful manual refresh may satisfy the cooldown.
            // Otherwise an immediate retry after failure would silently return stale results.
            long? manual = older?.ManualAttempt;
            _entries[key] = new(now, older?.Updated ?? now, manual, older?.Page);
            var loaded = await fetch(cancellation).ConfigureAwait(false);
            long received = time.GetTimestamp();
            _entries[key] = new(received, received, refresh ? received : manual, loaded);
            return loaded;
        }
        finally { _gate.Release(); }
    }
}

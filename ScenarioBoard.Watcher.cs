using Microsoft.UI.Dispatching;

namespace IWA;

internal sealed partial class ScenarioBoard
{
    private FileSystemWatcher? _catalogWatcher;
    private DispatcherQueueTimer? _catalogWatchTimer;
    private readonly object _catalogWatchLock = new();
    private readonly HashSet<string> _watchChanges = new(StringComparer.OrdinalIgnoreCase);
    private bool _watchOverflow;
    private bool _watchQueued;

    private void StartCatalogWatcher(string directory)
    {
        if (_catalogWatcher is not null && StringComparer.OrdinalIgnoreCase.Equals(_catalogWatcher.Path, directory)) return;
        StopCatalogWatcher();
        try
        {
            var watcher = new FileSystemWatcher(directory)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                InternalBufferSize = 32 * 1024
            };
            _catalogWatcher = watcher;
            watcher.Changed += (_, e) => QueueCatalogChange(e.FullPath);
            watcher.Created += (_, e) => QueueCatalogChange(e.FullPath);
            watcher.Deleted += (_, e) => QueueCatalogChange(e.FullPath);
            watcher.Renamed += (_, e) => { QueueCatalogChange(e.OldFullPath); QueueCatalogChange(e.FullPath); };
            watcher.Error += (_, _) => QueueCatalogChange(null);
            _catalogWatchTimer = DispatcherQueue.CreateTimer();
            _catalogWatchTimer.IsRepeating = false;
            _catalogWatchTimer.Interval = TimeSpan.FromMilliseconds(400);
            _catalogWatchTimer.Tick += async (_, _) => await RecheckCatalogChangesAsync();
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            StopCatalogWatcher();
            System.Diagnostics.Trace.TraceWarning("Scenario watcher unavailable: {0}", error.Message);
        }
    }

    private void QueueCatalogChange(string? path)
    {
        lock (_catalogWatchLock)
        {
            if (path is null || _watchChanges.Count >= 512) { _watchOverflow = true; _watchChanges.Clear(); }
            else if (!_watchOverflow) _watchChanges.Add(path);
            if (_watchQueued) return;
            _watchQueued = true;
        }
        DispatcherQueue.TryEnqueue(() =>
        {
            lock (_catalogWatchLock) _watchQueued = false;
            if (_lifetime.IsCancellationRequested) return;
            _catalogWatchTimer?.Stop();
            _catalogWatchTimer?.Start();
        });
    }

    private async Task RecheckCatalogChangesAsync()
    {
        if (_lifetime.IsCancellationRequested || !_catalogSupported) return;
        if (_starting || _importing || _loading || _scanning)
        { _catalogWatchTimer?.Start(); return; }
        string[] paths; bool force;
        lock (_catalogWatchLock)
        {
            paths = _watchChanges.ToArray(); _watchChanges.Clear(); force = _watchOverflow; _watchOverflow = false;
        }
        if (paths.Length == 0 && !force) return;
        string directory = _directory;
        var changed = await Task.Run(() => FindChangedSources(directory, paths));
        if (_lifetime.IsCancellationRequested) return;
        if (_starting || _importing || _loading || _scanning)
        {
            if (force) QueueCatalogChange(null); else foreach (string path in paths) QueueCatalogChange(path);
            return;
        }
        await LoadAsync(preserveFolder: true, force: force, changedPaths: changed);
    }

    private static string[] FindChangedSources(string root, string[] paths)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string prefix = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
        foreach (string path in paths)
        {
            string name = Path.GetFileName(path);
            if (name.Equals("Summary.xml", StringComparison.OrdinalIgnoreCase) || name.Equals("Summary.wsm", StringComparison.OrdinalIgnoreCase) ||
                Path.GetExtension(path).ToLowerInvariant() is ".wsn" or ".zip" or ".cab" or ".lzh" or ".lha" or ".7z")
                result.Add(path);
            // Artwork or documents may be nested below the loose WSN/Classic work.
            // Revalidate the nearest authored summary, not every neighbouring work.
            string? parent = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            while (parent is not null && (parent.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                StringComparer.OrdinalIgnoreCase.Equals(parent, root)))
            {
                bool found = false;
                foreach (string summary in new[] { "Summary.xml", "Summary.wsm" })
                {
                    string candidate = Path.Combine(parent, summary);
                    if (File.Exists(candidate)) { result.Add(candidate); found = true; }
                }
                if (found || StringComparer.OrdinalIgnoreCase.Equals(parent, root)) break;
                parent = Path.GetDirectoryName(parent);
            }
        }
        return result.ToArray();
    }

    private void StopCatalogWatcher()
    {
        _catalogWatcher?.Dispose(); _catalogWatcher = null;
        _catalogWatchTimer?.Stop(); _catalogWatchTimer = null;
        lock (_catalogWatchLock) { _watchChanges.Clear(); _watchOverflow = false; _watchQueued = false; }
    }
}

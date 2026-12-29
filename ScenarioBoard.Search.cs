using CommunityToolkit.WinUI;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class ScenarioBoard
{
    // The list uses ItemsStackPanel and builds a visual only when a container is
    // realized. Keep the sorted, non-visual candidates across query changes.
    private sealed record CandidateKey(ScenarioFolder Folder, bool Recursive, int Scope, int Sort,
        ScenarioLibrary Library, long LibraryRevision, Dictionary<string, ScenarioView> Known,
        HashSet<string> Missing);
    private sealed record Candidate(BoardEntry Row, string? Author, string[]? Tags,
        DateTimeOffset? LastPlayed)
    {
        internal ScenarioView Work => (ScenarioView)Row.Value;
        internal bool MatchesAll(string[] words, int target, LevelFilter level, Dictionary<string, string>? fields = null)
        {
            if (!level.Matches(Work)) return false;
            foreach (var word in words)
            {
                if (MatchesField(word, target)) continue;
                if (fields is null) return false;
                bool Contains(string text) => text.Contains(word, StringComparison.CurrentCultureIgnoreCase);
                if (target == 0 ? !fields.Values.Any(Contains) :
                    !fields.TryGetValue(SearchFields[target].Key, out var text) || !Contains(text)) return false;
            }
            return true;
        }

        private bool MatchesField(string word, int target)
        {
            bool Contains(string? value) => value?.Contains(word, StringComparison.CurrentCultureIgnoreCase) == true;
            return ((target is 0 or 1) && Contains(Row.Name)) ||
                ((target is 0 or 2) && Contains(Author)) ||
                ((target is 0 or 3) && Tags?.Any(Contains) == true) ||
                ((target is 0 or 4) && Contains(Work.Description));
        }

        internal bool Matches(string query, LevelFilter level) => level.Matches(Work) &&
            (query.Length == 0 || Row.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                Author?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true ||
                Tags?.Any(tag => tag.Contains(query, StringComparison.CurrentCultureIgnoreCase)) == true);
    }
    private readonly Dictionary<CandidateKey, Candidate[]> _candidateCache = new();
    private ObservableCollection<BoardEntry> _visibleRows = [];
    private DispatcherQueueTimer? _searchTimer;
    private bool _searchPending;
    private bool _composingSearch;
    private string _appliedQuery = "";
    private int _viewportGeneration;
    private (ScenarioFolder? Folder, string Directory, int Scope, int Sort, bool Enabled)? _lastScopeIndicator;
    private readonly string? _boardPerfLog = Environment.GetEnvironmentVariable("IWA_BOARD_PERF_LOG_FILE");

    private void UpdateScopeIndicatorIfChanged()
    {
        var current = (_folder, _directory, _scope, _sort.SelectedIndex, BoardControlsEnabled);
        if (_lastScopeIndicator == current) return;
        _lastScopeIndicator = current;
        UpdateScopeIndicator();
    }

    // An explicit local test environment can record the CPU time spent applying
    // results. No query text, paths or telemetry are recorded in normal use.
    private void LogBoardPerformance(long started, long prepared, int count, bool changed)
    {
        if (started == 0 || _boardPerfLog is not { Length: > 0 } file) return;
        double prepareMs = Stopwatch.GetElapsedTime(started, prepared).TotalMilliseconds;
        double applyMs = Stopwatch.GetElapsedTime(prepared).TotalMilliseconds;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            try
            {
                File.AppendAllText(file, JsonSerializer.Serialize(new
                {
                    rows = count, changed, prepare_ms = prepareMs, apply_ms = applyMs,
                    queue_ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds
                }) + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        });
    }

    private void ConfigureSearch()
    {
        _entries.ItemsSource = _visibleRows;
        _searchTimer = DispatcherQueue.CreateTimer();
        _search.TextCompositionStarted += (_, _) =>
        {
            _composingSearch = true;
            _searchTimer?.Stop();
        };
        _search.TextCompositionEnded += (_, _) =>
        {
            _composingSearch = false;
            QueueSearch();
        };
        _search.TextChanged += (_, _) => QueueSearch();
    }

    private void QueueSearch()
    {
        _searchPending = true;
        _entryAction.IsEnabled = false;
        if (_composingSearch) return;
        _searchTimer?.Debounce(() =>
        {
            if (!_lifetime.IsCancellationRequested && !_loading && !_composingSearch && _searchPending) RefreshRows();
        }, TimeSpan.FromMilliseconds(100));
    }

    private string CurrentQuery()
    {
        // Applying another filter or a sort during IME composition must not
        // commit the intermediate conversion. The timer applies only the last text.
        if (!_composingSearch)
        {
            _searchTimer?.Stop();
            _searchPending = false;
            _appliedQuery = _search.Text.Trim();
        }
        return _appliedQuery;
    }

    // Call when a refresh mutates the catalog in place. Replacing the folder or
    // dictionaries also changes the cache key. User organization saves have a revision.
    private void InvalidateRowCandidates() => _candidateCache.Clear();

    // When a source changed without visible metadata changing, invalidate its
    // decoded illustration as well as the cached set of search candidates.
    private void InvalidateCatalogViews()
    {
        InvalidateRowCandidates();
        _overviewCache.Clear();
    }

    private Candidate[] GetCandidates(ScenarioFolder folder, bool recursive)
    {
        if (_scope == Advanced)
        {
            while (folder.Parent is { } parent) folder = parent;
            recursive = true;
        }
        bool folderView = _scope is 0 or Advanced;
        recursive &= folder.Folders.Count > 0;
        // All other scopes use the same candidate set with or without search.
        var key = new CandidateKey(folder, folderView && recursive, _scope, _sort.SelectedIndex,
            _library, _library.Revision, _knownWorks, _missingWorks);
        if (_candidateCache.TryGetValue(key, out var cached)) return cached;
        IEnumerable<ScenarioView> works = folderView
            ? recursive ? folder.AllScenarios() : folder.Scenarios
            : _library.Entries.Where(entry => _scope == 1 ? entry.Favorite : entry.LastPlayed.HasValue)
                .Select(entry => _knownWorks.TryGetValue(entry.Identity, out var current) ? current :
                    entry.Work with { Missing = _missingWorks.Contains(entry.Identity), RequirementsMet = null })
                .Where(work => work.RequirementsMet == true || (work.Missing && work.RequiresCoupons == false) || (work.Unreadable && !work.Missing));
        var materialized = works.ToArray();
        var duplicateNames = materialized.GroupBy(w => w.Name, StringComparer.CurrentCultureIgnoreCase)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var candidates = materialized.Select(work =>
        {
            var organization = _library.Get(work);
            return new Candidate(new(work, Symbol.Mail, work.Name,
                work.Missing ? "移動・削除済み" : work.Unreadable ? "読み込み不可" :
                duplicateNames.Contains(work.Name) && work.ArchiveLocation is { } location ? location : work.Level ?? "レベル未設定"),
                work.Author, organization.Tags, organization.LastPlayed);
        });
        var primary = _sort.SelectedIndex switch
        {
            1 => candidates.OrderBy(item => item.Work.LevelMin ?? uint.MaxValue).ThenBy(item => item.Work.LevelMax ?? uint.MaxValue),
            2 => candidates.OrderByDescending(item => item.LastPlayed),
            _ => null
        };
        var sorted = (primary?.ThenBy(item => item.Row.Name, StringComparer.CurrentCultureIgnoreCase)
            ?? candidates.OrderBy(item => item.Row.Name, StringComparer.CurrentCultureIgnoreCase)).ToArray();
        // Bound retained candidates while allowing common scope / sort / recursive
        // toggles without re-sorting. Old generations are unnecessary after saves.
        foreach (var old in _candidateCache.Keys.Where(old => !ReferenceEquals(old.Library, _library) ||
            old.LibraryRevision != _library.Revision || !ReferenceEquals(old.Known, _knownWorks)).ToArray())
            _candidateCache.Remove(old);
        if (_candidateCache.Count >= 8) _candidateCache.Remove(_candidateCache.Keys.First());
        return _candidateCache[key] = sorted;
    }

    private static string? RowIdentity(object? value) => value switch
    {
        ScenarioView work => "work:" + work.Identity,
        ScenarioFolder folder => "folder:" + folder.DirectoryPath,
        _ => null
    };
    private static bool SameRow(object? left, object? right) => (left, right) switch
    {
        (ScenarioView a, ScenarioView b) => StringComparer.OrdinalIgnoreCase.Equals(a.Identity, b.Identity),
        (ScenarioFolder a, ScenarioFolder b) => StringComparer.OrdinalIgnoreCase.Equals(a.DirectoryPath, b.DirectoryPath),
        _ => false
    };

    // Small changes (including independent changes far apart) update the live
    // collection in place. Large filters or reorders replace the collection once;
    // never send thousands of individual collection notifications to WinUI.
    private bool ApplyVisibleRows(List<BoardEntry> rows)
    {
        if (_visibleRows.SequenceEqual(rows)) return false;
        // A large relative filter change is one reset, even in a small list.
        // This avoids triggering a long sequence of recycling transitions.
        int maxChanges = Math.Min(32, Math.Max(1, Math.Min(rows.Count, _visibleRows.Count) / 4));
        if (Math.Abs(rows.Count - _visibleRows.Count) > maxChanges)
            return ReplaceVisibleRows(rows);
        var oldKeys = _visibleRows.Select(row => RowIdentity(row.Value)!).ToArray();
        var newKeys = rows.Select(row => RowIdentity(row.Value)!).ToArray();
        var comparer = StringComparer.OrdinalIgnoreCase;
        var oldSet = oldKeys.ToHashSet(comparer);
        var newSet = newKeys.ToHashSet(comparer);
        int changes = oldKeys.Count(key => !newSet.Contains(key)) + newKeys.Count(key => !oldSet.Contains(key));
        bool sameOrder = changes <= maxChanges && oldKeys.Where(newSet.Contains).SequenceEqual(newKeys.Where(oldSet.Contains), comparer);
        if (sameOrder)
        {
            var existing = oldKeys.Zip(_visibleRows).ToDictionary(pair => pair.First, pair => pair.Second, comparer);
            changes += rows.Count(row => existing.TryGetValue(RowIdentity(row.Value)!, out var before) && before != row);
            if (changes <= maxChanges)
            {
                for (int i = _visibleRows.Count - 1; i >= 0; i--)
                    if (!newSet.Contains(oldKeys[i])) _visibleRows.RemoveAt(i);
                for (int i = 0; i < rows.Count; i++)
                {
                    if (i >= _visibleRows.Count || !SameRow(_visibleRows[i].Value, rows[i].Value))
                        _visibleRows.Insert(i, rows[i]);
                    else if (_visibleRows[i] != rows[i]) _visibleRows[i] = rows[i];
                }
                return true;
            }
        }
        return ReplaceVisibleRows(rows);
    }

    private bool ReplaceVisibleRows(List<BoardEntry> rows)
    {
        _visibleRows = new ObservableCollection<BoardEntry>(rows);
        _entries.ItemsSource = _visibleRows;
        return true;
    }

    private readonly record struct ViewportAnchor(string? Identity, double Top, double Offset);
    private ViewportAnchor CaptureViewport()
    {
        double offset = EntriesScroll()?.VerticalOffset ?? 0;
        if (_entries.ItemsPanelRoot is ItemsStackPanel panel && panel.FirstVisibleIndex is int i &&
            i >= 0 && i < _visibleRows.Count && _entries.ContainerFromIndex(i) is FrameworkElement container &&
            EntriesScroll() is { } scroll)
        {
            try
            {
                double y = container.CoordinatesFrom(scroll).Y;
                return new(RowIdentity(_visibleRows[i].Value), y, offset);
            }
            catch (ArgumentException) { }
            catch (System.Runtime.InteropServices.COMException) { }
        }
        return new(null, 0, offset);
    }

    private void RestoreViewport(ViewportAnchor anchor, BoardEntry? selected, int generation)
    {
        if (anchor.Offset <= 0) return;
        var top = anchor.Identity is null ? null : _visibleRows.FirstOrDefault(row =>
            StringComparer.OrdinalIgnoreCase.Equals(RowIdentity(row.Value), anchor.Identity));
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (_viewportGeneration != generation || _lifetime.IsCancellationRequested || _entries.ActualHeight <= 0) return;
            if (top is null)
            {
                if (selected is not null) _entries.ScrollIntoView(selected, ScrollIntoViewAlignment.Leading);
                else EntriesScroll()?.ChangeView(null, 0, null, true);
                return;
            }
            _entries.ScrollIntoView(top, ScrollIntoViewAlignment.Leading);
            // ScrollIntoView can schedule realization; correct any partly visible
            // first row after layout, preserving its position in the viewport.
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                if (_viewportGeneration != generation || _lifetime.IsCancellationRequested ||
                    _entries.ContainerFromItem(top) is not FrameworkElement container || EntriesScroll() is not { } scroll) return;
                try
                {
                    double y = container.CoordinatesFrom(scroll).Y;
                    scroll.ChangeView(null, Math.Clamp(scroll.VerticalOffset + y - anchor.Top, 0, scroll.ScrollableHeight), null, true);
                }
                catch (ArgumentException) { }
                catch (System.Runtime.InteropServices.COMException) { }
            });
        });
    }
}

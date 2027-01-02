using System.Diagnostics;
using System.Text.Json;

namespace IWA;

internal sealed partial class ScenarioBoard
{
    private static readonly (string Label, string Key)[] SearchFields =
    [
        ("すべて", ""), ("作品名", ""), ("作者", ""), ("タグ", ""), ("貼紙の解説", ""),
        ("技能カード", "skill"), ("アイテムカード", "item"), ("召喚獣カード", "beast"),
        ("キーコード", "keycode"), ("称号・クーポン", "coupon"), ("会話・選択肢", "dialogue")
    ];

    private sealed record Terms(Dictionary<string, string> Fields, bool Partial, string? Version = null);
    private sealed record ContentQuery(Candidate[] Candidates, string Query, int Target, LevelFilter Level);
    private sealed class TermCache(TermCache? previous = null, string[]? changedPaths = null)
    {
        // One worker per board generation. Keep authored text in memory only.
        internal readonly SemaphoreSlim Gate = new(1, 1);
        internal readonly Dictionary<string, Terms> Entries = [];
        internal int Characters;
        private TermCache? _previous = previous;
        private readonly HashSet<string> _invalid = (changedPaths ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Transfer only unaffected terms after the cancelled worker has left
        // its generation. Neither UI nor a new worker reads a live dictionary.
        internal async Task HydrateAsync(CancellationToken token)
        {
            if (_previous is not { } earlier) return;
            await earlier.Gate.WaitAsync(token);
            try
            {
                await earlier.HydrateAsync(token);
                foreach (var (key, terms) in earlier.Entries)
                    if (!_invalid.Contains(SourcePath(key)))
                    {
                        Entries[key] = terms;
                        Characters += terms.Fields.Values.Sum(value => value.Length);
                    }
                _previous = null;
            }
            finally { earlier.Gate.Release(); }
        }
    }

    private TermCache _termCache = new();
    private ContentQuery? _contentQuery;
    private CancellationTokenSource? _contentRequest;
    private readonly HashSet<string> _contentMatches = [];
    private string _contentStatus = "";
    private bool _restartContent;
    private bool _accessDebug = NumericDisplay.Debug;
    private void ContentModeChanged()
    {
        if (_accessDebug == NumericDisplay.Debug) return;
        _accessDebug = NumericDisplay.Debug;
        StopContentSearch(); _termCache = new();
        RefreshRows(useAppliedQuery:true);
    }

    private static string SourcePath(string identity)
    {
        int split = identity.IndexOf('\0');
        return split < 0 ? identity : identity[..split];
    }

    private void InvalidateContentSearch(bool force, string[]? changedPaths)
    {
        _contentRequest?.Cancel();
        _restartContent = true;
        if (force) _termCache = new();
        else
        {
            var invalid = (changedPaths ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _contentMatches.RemoveWhere(identity => invalid.Contains(SourcePath(identity)));
            _termCache = new(_termCache, changedPaths);
        }
    }

    private void StopContentSearch()
    {
        _contentRequest?.Cancel();
        _contentRequest = null;
        _contentQuery = null;
        _contentMatches.Clear();
        _contentStatus = "";
        _restartContent = false;
    }

    private void EnsureContentSearch(Candidate[] candidates, string query, string[] words, int target)
    {
        if (candidates.Length == 0) { StopContentSearch(); return; }
        var key = new ContentQuery(candidates, query, target, _appliedLevel);
        if (_contentQuery == key && !_restartContent || _lifetime.IsCancellationRequested) return;
        bool sameCriteria = _contentQuery is { } previous && previous.Query == query && previous.Target == target && previous.Level == _appliedLevel;
        if (sameCriteria)
        {
            var old = _contentQuery!.Candidates.ToDictionary(c => c.Work.Identity, StringComparer.OrdinalIgnoreCase);
            bool SameVersion(Candidate candidate) => old.TryGetValue(candidate.Work.Identity, out var prior) &&
                prior.Work == candidate.Work && (prior.Tags ?? []).SequenceEqual(candidate.Tags ?? []);
            if (!_restartContent && old.Count == candidates.Length && candidates.All(SameVersion)) return;
            // Added/removed/changed works must not make matches from unchanged
            // works disappear while their search is restarted.
            _contentMatches.IntersectWith(candidates.Where(SameVersion).Select(c => c.Work.Identity));
            _contentRequest?.Cancel();
        }
        else StopContentSearch();
        _restartContent = false;
        _contentQuery = key;
        _contentStatus = "作品内を検索中…";
        _contentRequest = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _ = SearchContentsAsync(key, words, _termCache, _contentRequest);
    }

    private async Task SearchContentsAsync(ContentQuery key, string[] words, TermCache cache, CancellationTokenSource request)
    {
        var token = request.Token;
        bool debug = _accessDebug;
        var queue = DispatcherQueue;
        void Publish(IEnumerable<string> matches, string status, bool replace = true)
        {
            if (token.IsCancellationRequested || !ReferenceEquals(key, _contentQuery)) return;
            if (replace) _contentMatches.Clear();
            _contentMatches.UnionWith(matches);
            _contentStatus = status;
            RefreshRows(useAppliedQuery: true);
        }

        try
        {
            await Task.Run(async () =>
            {
                await cache.Gate.WaitAsync(token);
                EngineConnection? engine = null;
                try
                {
                    await cache.HydrateAsync(token);
                    int incomplete = 0, processed = 0;
                    var matches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var timer = Stopwatch.StartNew();
                    var pending = new Dictionary<string, Candidate>(StringComparer.OrdinalIgnoreCase);
                    string TermKey(ScenarioView work) => work.Identity + "\0" + (work.PosterVersion ?? work.ArchiveRevision ?? "");
                    void Match(Candidate item, Terms? terms)
                    {
                        if (terms is not null && item.MatchesAll(words, key.Target, key.Level, terms.Fields)) matches.Add(item.Work.Identity);
                        else matches.Remove(item.Work.Identity);
                    }
                    void Remember(ScenarioView work, Terms terms)
                    {
                        string cacheKey = TermKey(work);
                        if (cache.Entries.Remove(cacheKey, out var old)) cache.Characters -= old.Fields.Values.Sum(value => value.Length);
                        if (terms.Partial) return;
                        int size = terms.Fields.Values.Sum(value => value.Length);
                        if (cache.Characters + size > 64 * 1024 * 1024) return;
                        cache.Entries[cacheKey] = terms; cache.Characters += size;
                    }
                    void Send(string status)
                    {
                        var batch = matches.ToArray();
                        queue.TryEnqueue(() => Publish(batch, status));
                    }
                    foreach (var item in key.Candidates)
                    {
                        token.ThrowIfCancellationRequested();
                        if (!key.Level.Matches(item.Work) || item.MatchesAll(words, key.Target, key.Level)) continue;
                        if (cache.Entries.TryGetValue(TermKey(item.Work), out var terms))
                        {
                            Match(item, terms); processed++; if (terms.Partial) incomplete++;
                        }
                        else pending[item.Work.Identity] = item;
                    }
                    if (pending.Count > 0)
                    {
                        if (processed > 0) Send("作品内を検索中…");
                        engine = await EngineConnection.StartAsync(token);
                        if (engine.HasCapability(ScenarioCachePages.Capability) && engine.HasCapability(ScenarioCachePages.AccessCapability))
                        {
                            var begin = ScenarioCachePages.Begin(null, pending.Values.Select(c => c.Work.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                                _innPath, _editId, ["poster", "terms"], "terms");
                            ScenarioCachePages.Scope(begin,debug);
                            var provisional = new Dictionary<string, Terms>(StringComparer.OrdinalIgnoreCase);
                            bool failed = false, sentPage = false;
                            await foreach (var page in ScenarioCachePages.ReadAsync(engine, begin, token))
                            {
                                token.ThrowIfCancellationRequested();
                                foreach (var record in page.Records)
                                {
                                    if (!pending.TryGetValue(record.Work.Identity, out var item)) continue;
                                    if (record.Work.RequirementsMet != true || !ScenarioCachePages.CanRead(record.Work,debug) || record.Work.Unreadable ||
                                        item.Work.PosterVersion is { } version && record.Work.PosterVersion != version)
                                    {
                                        provisional.Remove(item.Work.Identity); Match(item, null);
                                        queue.TryEnqueue(() => QueueCatalogChange(item.Work.Path));
                                        continue;
                                    }
                                    if (record.Invalidated.Contains("terms")) { provisional.Remove(item.Work.Identity); Match(item, null); }
                                    if (record.Terms is not { } data) continue;
                                    var terms = new Terms(data["fields"]!.Deserialize<Dictionary<string, string>>()!,
                                        data["partial"]?.GetValue<bool>() == true, record.Work.CacheVersion);
                                    provisional[item.Work.Identity] = terms; Match(item, terms);
                                }
                                foreach (var removed in page.Removed)
                                {
                                    if (!pending.TryGetValue(removed, out var item)) continue;
                                    provisional.Remove(removed); Match(item, null);
                                    queue.TryEnqueue(() => QueueCatalogChange(item.Work.Path));
                                }
                                failed |= page.Errors || page.Complete && page.Unconfirmed > 0;
                                if (page.Complete)
                                {
                                    // Snapshot pages are provisional until validation
                                    // completes. Cancelling a query must not cache an
                                    // unverified term row as if it were current.
                                    foreach (var (identity, terms) in provisional)
                                        if (!failed) Remember(pending[identity].Work, terms);
                                    incomplete += pending.Count - provisional.Count + provisional.Values.Count(t => t.Partial);
                                    if (failed) incomplete = Math.Max(1, incomplete);
                                }
                                else if (provisional.Count > 0 && (!sentPage || timer.ElapsedMilliseconds >= 150))
                                {
                                    Send($"作品内を検索中… {provisional.Count + processed}件");
                                    timer.Restart(); sentPage = true;
                                }
                            }
                        }
                        else
                        {
                            if (!engine.HasCapability(ScenarioCachePages.AccessCapability) || !engine.Supports("scenario_search_terms"))
                                throw new LocalizedException("作品内の検索には対応するエンジンが必要です。");
                            foreach (var item in pending.Values)
                            {
                                token.ThrowIfCancellationRequested();
                                Terms terms;
                                try
                                {
                                    var result = await engine.RequestAsync(EngineClient.WithEdit(EngineClient.WithScenario(ScenarioCachePages.Scope(new() { ["command"] = "scenario_search_terms", ["inn_path"]=_innPath },debug), item.Work),_editId), token);
                                    terms = new(result["fields"]!.Deserialize<Dictionary<string, string>>()!, result["partial"]!.GetValue<bool>());
                                    Remember(item.Work, terms);
                                }
                                catch (EngineFailure) { terms = new([], true); }
                                Match(item, terms); processed++;
                                if (terms.Partial) incomplete++;
                                if (timer.ElapsedMilliseconds >= 400) { Send($"作品内を検索中… {processed}件"); timer.Restart(); }
                            }
                        }
                    }
                    string message = incomplete == 0 ? "" : $"{incomplete}件の作品で検索できない部分があります。";
                    Send(message);
                }
                finally
                {
                    cache.Gate.Release();
                    if (engine is not null) await engine.DisposeAsync();
                }
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            Publish([], "作品内の検索を中断しました。" + ErrorMessages.Describe(error), replace: false);
        }
        finally
        {
            if (ReferenceEquals(request, _contentRequest)) _contentRequest = null;
            request.Dispose();
        }
    }
}

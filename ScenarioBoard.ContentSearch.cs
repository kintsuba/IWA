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

    private sealed record Terms(Dictionary<string, string> Fields, bool Partial);
    private sealed record ContentQuery(Candidate[] Candidates, string Query, int Target, LevelFilter Level);
    private sealed class TermCache
    {
        // One worker per board generation. Keep authored text in memory only.
        internal readonly SemaphoreSlim Gate = new(1, 1);
        internal readonly Dictionary<string, Terms> Entries = [];
        internal int Characters;
    }

    private TermCache _termCache = new();
    private ContentQuery? _contentQuery;
    private CancellationTokenSource? _contentRequest;
    private readonly HashSet<string> _contentMatches = [];
    private string _contentStatus = "";

    private void StopContentSearch()
    {
        _contentRequest?.Cancel();
        _contentRequest = null;
        _contentQuery = null;
        _contentMatches.Clear();
        _contentStatus = "";
    }

    private void EnsureContentSearch(Candidate[] candidates, string query, string[] words, int target)
    {
        var key = new ContentQuery(candidates, query, target, _appliedLevel);
        if (_contentQuery == key || _lifetime.IsCancellationRequested) return;
        StopContentSearch();
        _contentQuery = key;
        _contentStatus = "作品内を検索中…";
        _contentRequest = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _ = SearchContentsAsync(key, words, _termCache, _contentRequest);
    }

    private async Task SearchContentsAsync(ContentQuery key, string[] words, TermCache cache, CancellationTokenSource request)
    {
        var token = request.Token;
        var queue = DispatcherQueue;
        void Publish(List<string> matches, string status)
        {
            if (token.IsCancellationRequested || !ReferenceEquals(key, _contentQuery)) return;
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
                    int incomplete = 0, processed = 0;
                    var matches = new List<string>();
                    var timer = Stopwatch.StartNew();
                    foreach (var item in key.Candidates)
                    {
                        token.ThrowIfCancellationRequested();
                        processed++;
                        var work = item.Work;
                        if (!key.Level.Matches(work) || item.MatchesAll(words, key.Target, key.Level)) continue;
                        if (!cache.Entries.TryGetValue(work.Identity, out var terms))
                        {
                            engine ??= await EngineConnection.StartAsync(token);
                            if (!engine.Supports("scenario_search_terms"))
                                throw new LocalizedException("作品内の検索には対応するエンジンが必要です。");
                            try
                            {
                                var command = EngineClient.WithScenario(new() { ["command"] = "scenario_search_terms" }, work);
                                var result = await engine.RequestAsync(command, token);
                                var fields = result["fields"]!.Deserialize<Dictionary<string, string>>()!;
                                terms = new(fields, result["partial"]!.GetValue<bool>());
                                int size = fields.Values.Sum(value => value.Length);
                                if (cache.Characters + size <= 64 * 1024 * 1024)
                                {
                                    cache.Entries.Add(work.Identity, terms);
                                    cache.Characters += size;
                                }
                            }
                            catch (EngineFailure) { terms = new([], true); }
                        }
                        if (terms.Partial) incomplete++;
                        if (item.MatchesAll(words, key.Target, key.Level, terms.Fields)) matches.Add(work.Identity);
                        if (timer.ElapsedMilliseconds < 400) continue;
                        var batch = matches;
                        matches = [];
                        var status = $"作品内を検索中… {processed} / {key.Candidates.Length}件";
                        queue.TryEnqueue(() => Publish(batch, status));
                        timer.Restart();
                    }
                    string message = incomplete == 0 ? "" : $"{incomplete}件の作品で検索できない部分があります。";
                    queue.TryEnqueue(() => Publish(matches, message));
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
            Publish([], "作品内の検索を中断しました。" + ErrorMessages.Describe(error));
        }
        finally
        {
            if (ReferenceEquals(request, _contentRequest)) _contentRequest = null;
            request.Dispose();
        }
    }
}

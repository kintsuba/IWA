using System.Text.Json;
using System.Text.Json.Nodes;
using System.Diagnostics;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Dispatching;
using static IWA.LedgerTheme;

namespace IWA;

// First opening can negotiate while the screen constructs its controls. Only
// one load takes ownership; an abandoned screen disposes an unclaimed process.
internal sealed class PreparedCatalogueConnection(CancellationToken lifetime)
{
    private Task<EngineConnection>? _pending = EngineConnection.StartAsync(lifetime);

    internal async Task<EngineConnection> TakeAsync(CancellationToken cancellation)
    {
        var pending=Interlocked.Exchange(ref _pending,null);
        if(pending is null)return await EngineConnection.StartAsync(cancellation);
        var engine=await pending.ConfigureAwait(false);
        if(!cancellation.IsCancellationRequested)return engine;
        await engine.DisposeAsync().ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        throw new OperationCanceledException(cancellation);
    }

    internal async Task DisposeUnusedAsync()
    {
        var pending=Interlocked.Exchange(ref _pending,null);
        if(pending is null)return;
        try { await using var engine=await pending.ConfigureAwait(false); }
        catch(Exception error) when(error is not OutOfMemoryException) { }
    }
}

internal sealed class ListFirstPerf(string screen)
{
    private Stopwatch _watch = Stopwatch.StartNew();
    private string _cycle = Guid.NewGuid().ToString("N");
    private static readonly object Gate = new();
    private static readonly string? FileName = Environment.GetEnvironmentVariable("IWA_LIST_FIRST_PERF_LOG_FILE");
    internal void Reset() { _watch = Stopwatch.StartNew(); _cycle = Guid.NewGuid().ToString("N"); }
    internal void Mark(string phase, string target, int count, bool complete)
    {
        if (FileName is null) return;
        try { lock (Gate) File.AppendAllText(FileName, JsonSerializer.Serialize(new { screen, phase, target, count, elapsed_ms = _watch.Elapsed.TotalMilliseconds, cycle = _cycle, list_complete = complete }) + Environment.NewLine); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
    internal void Ready(DispatcherQueue queue, string target, int count, bool complete, bool applied = true)
    {
        if(applied)Mark("list_apply", target, count, complete);
        var cycle = _cycle;
        if (FileName is not null) queue.TryEnqueue(DispatcherQueuePriority.Low, () => { if (cycle == _cycle) Mark("input_ready", target, count, complete); });
    }
}

internal sealed partial class InformantScreen
{
    private readonly ListFirstPerf _perf = new("informant");
    private string TargetName => _state.Target switch { 0 => "scenario", 2 => "person", _ => "card" };
    private static string WorkKey(ScenarioView work) => work.Identity + "\0" + work.CacheVersion;
    private static string CardKey(Card card) => card.Identity + "\0" + card.Work.CacheVersion;
    private CancellationTokenSource? _queryRequest, _selectedRequest;
    private Task? _queryTask;
    private string? _querySignature;
    private bool _queryLoading;
    private string? _requestedDetail;
    private object? _logicalQuery;
    private void ClearPartialDetails()
    {
        foreach(var key in _state.PartialDefinitions)_state.Definitions.Remove(key);
        foreach(var key in _state.PartialTerms)_state.Terms.Remove(key);
        _state.PartialDefinitions.Clear();_state.PartialTerms.Clear();
    }
    private void PrepareQuery(object key)
    {
        if(Equals(_logicalQuery,key))return;
        CancelQuery();ClearPartialDetails();_logicalQuery=key;
    }
    private void CancelQuery() { if (_queryRequest is { } q) try { q.Cancel(); } catch(ObjectDisposedException) { } _queryRequest = null; _queryTask = null; _querySignature = null; _queryLoading = false; }
    private void CancelSelectedDetail() { if (_selectedRequest is { } r) try { r.Cancel(); } catch(ObjectDisposedException) { } _selectedRequest = null; _requestedDetail = null; }

    private void HideQueryResults()
    {
        _publishing=true;
        try { if (_state.Target==0) _works.ItemsSource=null; else _cards.ItemsSource=null; }
        finally { _publishing=false; }
        CancelSelectedDetail(); _detail.Content=null; _detailIdentity=null;
        _empty.Visibility=Microsoft.UI.Xaml.Visibility.Collapsed;
        _resultCount="";
    }

    private async Task FetchQueryAsync(ScenarioView[] candidates, bool definitions, bool terms, int generation)
    {
        if (!definitions && !terms) { CancelQuery(); return; }
        var requested = candidates.Where(CanRead).DistinctBy(WorkKey).Where(w =>
            definitions && !_state.Definitions.ContainsKey(WorkKey(w)) || terms && !_state.Terms.ContainsKey(WorkKey(w))).ToArray();
        if (requested.Length == 0) { CancelQuery(); return; }
        string signature = $"{definitions}/{terms}/" + string.Join("\n", requested.Select(WorkKey).OrderBy(k => k, StringComparer.Ordinal));
        if (_querySignature != signature || _queryTask is null)
        {
            CancelQuery();
            var request = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
            _queryRequest = request; _querySignature = signature; _queryLoading = true;
            _perf.Mark("query_start", TargetName, requested.Length, false);
            UpdateScanProgress();
            _queryTask = RunQueryAsync(requested, definitions, terms, request);
        }
        var task = _queryTask;
        try { await task; }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is not OutOfMemoryException) { System.Diagnostics.Trace.TraceWarning("Informant search: {0}", error.Message); }
        if (ReferenceEquals(task, _queryTask))
        {
            _queryTask = null; _querySignature = null; _queryRequest = null; _queryLoading = false;
            _perf.Mark("query_end", TargetName, requested.Length, !_life.IsCancellationRequested); UpdateScanProgress();
        }
    }

    private async Task RunQueryAsync(ScenarioView[] candidates, bool definitions, bool terms, CancellationTokenSource request)
    {
        var token = request.Token;
        try
        {
            var wanted = candidates.ToDictionary(w => w.Identity, StringComparer.OrdinalIgnoreCase);
            var result = await Task.Run(async () =>
            {
                var defs = new Dictionary<string, Card[]>(StringComparer.Ordinal);
                var texts = new Dictionary<string, WorkResult>(StringComparer.Ordinal);
                var partialDefs = new HashSet<string>(StringComparer.Ordinal);
                var partialTerms = new HashSet<string>(StringComparer.Ordinal);
                await using var engine = await EngineConnection.StartAsync(token);
                if (!engine.HasCapability(ScenarioCachePages.AccessCapability)) return (defs, texts, partialDefs, partialTerms);
                foreach (var chunk in candidates.Chunk(256))
                {
                    string[] kinds = definitions && terms ? ["definitions", "terms"] : definitions ? ["definitions"] : ["terms"];
                    var begin = ScenarioCachePages.Begin(null, chunk.Select(w=>w.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), _innPath, _editId, kinds, kinds[0]);
                    ScenarioCachePages.Scope(begin,_accessDebug);
                    begin["candidate_works"] = new JsonArray(chunk.Select(w =>
                    {
                        var candidate = new JsonObject { ["path"] = w.Path };
                        if (w.ArchiveMember is { } member) candidate["archive_member"] = member;
                        return (JsonNode)candidate;
                    }).ToArray());
                    await foreach (var page in ScenarioCachePages.ReadAsync(engine, begin, token))
                    {
                        foreach (var record in page.Records)
                        {
                            if (!wanted.TryGetValue(record.Work.Identity, out var work) || work.CacheVersion != record.Work.CacheVersion || record.Work.RequirementsMet != true || !CanRead(record.Work) || record.Work.Unreadable) continue;
                            string key = WorkKey(work);
                            if (record.Invalidated.Contains("definitions")) { defs.Remove(key); partialDefs.Remove(key); }
                            if (record.Invalidated.Contains("terms")) { texts.Remove(key); partialTerms.Remove(key); }
                            if (record.Definitions is JsonNode data)
                            {
                                var parsed = ParseCards(work,data);
                                defs[key] = parsed.Cards;
                                if(parsed.Partial)partialDefs.Add(key); else partialDefs.Remove(key);
                            }
                            if (record.Terms is JsonNode t)
                            {
                                texts[key] = new(work,t["fields"]?.Deserialize<Dictionary<string,string>>()??[],t["relations"]?.Deserialize<Dictionary<string,string>>()??[],new ScenarioBookmark(work));
                                if(t["partial"]?.GetValue<bool>() == true)partialTerms.Add(key); else partialTerms.Remove(key);
                            }
                        }
                    }
                }
                return (defs,texts,partialDefs,partialTerms);
            }, token);
            token.ThrowIfCancellationRequested();
            foreach(var (key,rows) in result.defs) { _state.Definitions[key]=rows; if(result.partialDefs.Contains(key))_state.PartialDefinitions.Add(key);else _state.PartialDefinitions.Remove(key); }
            foreach(var (key,row) in result.texts) { _state.Terms[key]=row with { Bookmark = _state.CacheRecords.GetValueOrDefault(row.Work.Identity)?.Metadata.Bookmark ?? row.Bookmark }; if(result.partialTerms.Contains(key))_state.PartialTerms.Add(key);else _state.PartialTerms.Remove(key); }
        }
        finally { request.Dispose(); }
    }

    private Card? CachedDefinition(Card card)
    {
        if (card.DetailsKnown) return card;
        return _state.SelectedDetails.GetValueOrDefault(CardKey(card)) ?? _state.Definitions.GetValueOrDefault(WorkKey(card.Work))?.FirstOrDefault(c=>c.Id==card.Id);
    }

    private void RequestSelectedDetail(Card card)
    {
        string key = CardKey(card);
        if (_requestedDetail == key) return;
        CancelSelectedDetail(); _requestedDetail = key;
        var request = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
        _selectedRequest = request; _ = LoadSelectedDetailAsync(card, request);
    }

    private async Task LoadSelectedDetailAsync(Card card, CancellationTokenSource request)
    {
        try
        {
            var token = request.Token;
            if (!CanRead(card.Work)) return;
            await using var engine = await EngineConnection.StartAsync(token);
            if (!engine.HasCapability(ScenarioCachePages.AccessCapability)) return;
            var data = await engine.RequestAsync(EngineClient.WithEdit(EngineClient.WithScenario(ScenarioCachePages.Scope(new() {
                ["command"] = "scenario_card_definitions", ["definition_id"] = card.Id, ["inn_path"] = _innPath
            },_accessDebug),card.Work),_editId),token);
            var (rows,_) = await Task.Run(()=>ParseCards(card.Work,data),token);
            token.ThrowIfCancellationRequested();
            var full = rows.FirstOrDefault(r=>r.Id==card.Id);
            if (full is null || _cards.SelectedItem is not Card selected || CardKey(selected)!=CardKey(card) || _state.Target==0) return;
            _state.SelectedDetails[CardKey(card)]=full;
            _detailIdentity=null; ShowDetail();
        }
        catch (OperationCanceledException) { }
        catch (EngineFailure error) when (error.Code == "scenario.source_changed")
        {
            if(!_life.IsCancellationRequested && _cards.SelectedItem is Card selected && CardKey(selected)==CardKey(card))
            { _detail.Content=Stack(8,DetailHeader(card),Text("収録作品が変更されました。再確認してください。",16,Muted)); if(!_loadingCards)_=LoadAsync(); }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (!_life.IsCancellationRequested && _cards.SelectedItem is Card selected && CardKey(selected)==CardKey(card) && _state.Target!=0)
                _detail.Content=Stack(8,DetailHeader(card),Text("詳細を確認できませんでした。",16,Muted));
        }
        finally { if (ReferenceEquals(_selectedRequest,request)) { _selectedRequest=null; _requestedDetail=null; } request.Dispose(); }
    }
}

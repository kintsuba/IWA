using System.Text.Json;

namespace IWA;

internal sealed partial class InformantScreen
{
    private async Task LoadCachePagesAsync(EngineConnection engine, string root, bool force, CancellationToken token, bool listFirst = false)
    {
        _cacheScanActive = true;
        _scanningScenarios = true;
        UpdateScanProgress(); ArrangePanes();
        var library = await Task.Run(() =>
        {
            try { return ScenarioLibrary.Load(); }
            catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException) { return new ScenarioLibrary(); }
        }, token);
        var current = new Dictionary<string, CachedWork>(_state.CacheRecords, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, work) in current.ToArray())
        {
            var bookmark = library.Get(work.Work);
            var previous = work.Metadata.Bookmark;
            if (bookmark.Favorite != previous.Favorite || bookmark.LastPlayed != previous.LastPlayed ||
                !(bookmark.Tags ?? []).SequenceEqual(previous.Tags ?? []))
                current[key] = work with { Metadata = work.Metadata with { Bookmark = bookmark },
                    Terms = work.Terms is { } terms ? terms with { Bookmark = bookmark } : null };
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool dirty = current.Count > 0, failed = false, persistent = true, hadResults = false, snapshotReceived = false;
        long lastPublish = 0;
        bool verifiedListComplete = false;
        string priority = !_accessSupported ? "poster" : listFirst ? "list_rows" : _state.Target == 0 ? "terms" : "definitions";
        var begin = ScenarioCachePages.Begin(root, [], _innPath, _editId, !_accessSupported ? ["poster"] : listFirst ? ["poster", "list_rows"] : ["poster", "definitions", "terms"], priority, force);
        if (_accessSupported) ScenarioCachePages.Scope(begin,_accessDebug);
        try
        {
            await foreach (var page in ScenarioCachePages.ReadAsync(engine, begin, token))
            {
                token.ThrowIfCancellationRequested();
                // Build new definitions and search text on a worker, never on
                // the UI thread. Retain identical objects for unchanged versions
                // so realized cards/details don't reload their image or scroll.
                (string Key, CachedWork? Value)[] changes = await Task.Run(() =>
                {
                    var result = new Dictionary<string, CachedWork?>(StringComparer.OrdinalIgnoreCase);
                    foreach (var record in page.Records)
                    {
                        var work = record.Work;
                        if (!result.TryGetValue(work.Identity, out var prior)) current.TryGetValue(work.Identity, out prior);
                        if (work.Unreadable || work.RequirementsMet != true)
                        {
                            if (prior is not null) result[work.Identity] = null;
                            continue;
                        }
                        bool unlocked = CanRead(work);
                        bool sameVersion = prior is not null && prior.Work == work;
                        Card[]? cards = sameVersion && !record.Invalidated.Contains(listFirst ? "list_rows" : "definitions") ? prior!.Cards : null;
                        WorkResult? terms = sameVersion && !record.Invalidated.Contains("terms") ? prior!.Terms : null;
                        bool definitionsPartial = cards is not null && prior!.DefinitionPartial;
                        bool termsPartial = terms is not null && prior!.TermsPartial;
                        if (!unlocked) { cards = []; terms = null; definitionsPartial = termsPartial = false; }
                        if (unlocked && (listFirst ? record.ListRows : record.Definitions) is { } definitions && (cards is null || definitionsPartial))
                            (cards, definitionsPartial) = ParseCards(work, definitions, listFirst);
                        if (unlocked && record.Terms is { } data && (terms is null || termsPartial))
                        {
                            terms = new(work, data["fields"]?.Deserialize<Dictionary<string, string>>() ?? [],
                                data["relations"]?.Deserialize<Dictionary<string, string>>() ?? [], library.Get(work));
                            termsPartial = data["partial"]?.GetValue<bool>() == true;
                        }
                        // RE reports source-level unconfirmed counts for either
                        // kind. A failed term index must not invalidate a valid
                        // card/person index from the very same work.
                        definitionsPartial |= record.Errors.Any(error => error.StartsWith(listFirst ? "list_rows:" : "definitions:", StringComparison.Ordinal));
                        termsPartial |= record.Errors.Any(error => error.StartsWith("terms:", StringComparison.Ordinal));
                        var metadata = sameVersion ? prior!.Metadata : new WorkResult(work, [], [], library.Get(work), TermsKnown: false);
                        var next = new CachedWork(work, cards, terms, definitionsPartial, termsPartial, metadata);
                        if (prior != next) result[work.Identity] = next;
                    }
                    return result.Select(pair => (pair.Key, pair.Value)).ToArray();
                }, token);
                token.ThrowIfCancellationRequested();
                foreach (var record in page.Records) seen.Add(record.Work.Identity);
                foreach (string key in page.Removed) { seen.Remove(key); dirty |= current.Remove(key); }
                foreach (var (key, value) in changes)
                {
                    if (value is null) dirty |= current.Remove(key);
                    else { current[key] = value; dirty = true; }
                }
                failed |= page.Errors || page.Complete && page.Unconfirmed > 0;
                persistent &= page.Persistent;
                _cacheProcessed = page.Indexed;
                if (!snapshotReceived && page.Records.Length > 0) _cacheHadSnapshot = true;
                bool snapshotEnded = !snapshotReceived && page.SnapshotDone;
                snapshotReceived |= page.SnapshotDone;
                if (listFirst && snapshotEnded)
                {
                    var delivered=current.Values.Where(w=>seen.Contains(w.Work.Identity)&&CanRead(w.Work)).ToArray();
                    var rows=delivered.SelectMany(w=>w.Cards??[]).DistinctBy(c=>c.Identity).ToArray();
                    verifiedListComplete=page.ListDone && page.ListComplete && page.ListMissing==0 &&
                        delivered.Length==page.ListWorks && delivered.All(w=>w.Cards is not null&&!w.DefinitionPartial) &&
                        rows.Count(c=>c.Kind!="person")==page.ListCards && rows.Count(c=>c.Kind=="person")==page.ListPeople;
                    _perf.Mark("snapshot_end", TargetName, delivered.Length, verifiedListComplete);
                }
                if (page.Complete && !failed)
                    foreach (var key in current.Keys.Where(key => !seen.Contains(key)).ToArray()) dirty |= current.Remove(key);

                long now = Environment.TickCount64;
                bool ready = current.Values.Any(work => _state.Target == 0 || work.Cards is not null);
                if (listFirst ? page.Complete || snapshotEnded || snapshotReceived && dirty && now - lastPublish >= 350 : page.Complete || dirty && (ready && !hadResults || now - lastPublish >= 150))
                {
                    // Preserve the private scope and versioned record map even
                    // if the user goes back before all work is indexed.
                    _state.CacheRecords = new(current, StringComparer.OrdinalIgnoreCase);
                    var snapshot = current.Values.Where(w=>seen.Contains(w.Work.Identity)).ToArray();
                    var prepared = await Task.Run(() =>
                    {
                        const int limit = 250_000;
                        var cards = new List<Card>(); var works = new List<WorkResult>();
                        int cardIncomplete = 0, workIncomplete = 0, sourceIncomplete = 0;
                        foreach (var entry in snapshot)
                        {
                            if (CanRead(entry.Work) && (entry.DefinitionPartial || entry.Cards is null || !listFirst && (entry.TermsPartial || entry.Terms is null))) sourceIncomplete++;
                            if (CanRead(entry.Work) && (entry.DefinitionPartial || entry.Cards is null)) cardIncomplete++;
                            if (entry.Cards is { } definitions)
                            {
                                int room = limit - cards.Count;
                                cards.AddRange(definitions.Take(room));
                                if (definitions.Length > room && !entry.DefinitionPartial) cardIncomplete++;
                            }
                            if (CanRead(entry.Work) && !listFirst && (entry.TermsPartial || entry.Terms is null)) workIncomplete++;
                            works.Add(entry.Terms ?? entry.Metadata);
                        }
                        return (Cards: cards.ToArray(), Terms: works.ToArray(), Works: snapshot.Select(w => w.Work).ToArray(),
                            CardIncomplete: cardIncomplete, WorkIncomplete: workIncomplete, SourceIncomplete: sourceIncomplete);
                    }, token);
                    token.ThrowIfCancellationRequested();
                    _state.Cards = prepared.Cards; _state.Scenarios = prepared.Terms; _state.Works = prepared.Works;
                    _state.Incomplete = prepared.CardIncomplete;
                    _state.ScenarioIncomplete = prepared.WorkIncomplete;
                    if (page.Complete || listFirst && verifiedListComplete)
                    {
                        _state.CardsComplete = _cardsComplete = true;
                        _state.ScenariosComplete = _worksComplete = true;
                        if (page.Complete) _cacheScanActive = false;
                        if (listFirst && page.Complete) _perf.Mark("validation_end", TargetName, prepared.Works.Length, !failed);
                        if (page.Complete && (page.Unconfirmed > prepared.SourceIncomplete || failed && prepared.SourceIncomplete == 0))
                            _catalogError = "確認できなかった作品があります。情報を再確認してください。";
                        else if (!persistent) _catalogError = "検索データを保存できませんでした。今回の検索結果は利用できます。";
                    }
                    Refresh(); lastPublish = now; dirty = false; hadResults |= ready;
                }
                UpdateScanProgress(throttle: true);
            }
        }
        finally
        {
            _scanningScenarios = false;
        }
    }
}

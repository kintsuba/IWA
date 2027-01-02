using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IWA;

// A negotiated, isolated scan session. A cancelled generation cannot update a
// newer screen, and a fragmented work is not published until its final piece.
internal static class ScenarioCachePages
{
    internal const string Capability = "scenario_cache_pages";
    internal const string ListCapability = "scenario_list_rows";
    internal const string AccessCapability = "scenario_content_access";
    internal static bool CanRead(ScenarioView work, bool debug) => work.ContentUnlocked is bool unlocked && (unlocked || debug);
    internal static JsonObject Scope(JsonObject request, bool debug)
    { request["content_access"] = debug ? "debug" : "normal"; return request; }

    internal sealed record Record(ScenarioView Work, JsonNode? Definitions, JsonNode? Terms, JsonNode? ListRows,
        string[] Invalidated, string[] Errors);
    internal sealed record Page(Record[] Records, string[] Removed, bool SnapshotDone, bool Complete,
        int Processed, int Indexed, int Unconfirmed, bool Persistent, bool Errors, ulong? Cursor,
        bool ListDone, bool ListComplete, int ListMissing, int ListWorks, int ListCards, int ListPeople);

    internal static JsonObject Begin(string? directory, string[] additional, string inn, string? editId,
        string[] kinds, string priority, bool force = false, string[]? changedPaths = null)
    {
        var request = EngineClient.WithEdit(new() { ["command"] = "scenario_scan_begin", ["inn_path"] = inn,
            ["additional_paths"] = JsonSerializer.SerializeToNode(additional), ["cache_kinds"] = JsonSerializer.SerializeToNode(kinds),
            ["priority_kind"] = priority, ["force"] = force }, editId);
        if (directory is not null) request["directory"] = directory;
        if (changedPaths is { Length: > 0 }) request["changed_paths"] = JsonSerializer.SerializeToNode(changedPaths);
        return request;
    }

    internal static async IAsyncEnumerable<Page> ReadAsync(EngineConnection engine, JsonObject begin,
        [EnumeratorCancellation] CancellationToken token)
    {
        if (!engine.HasCapability(Capability)) throw new InvalidOperationException("Scenario cache pages were not negotiated.");
        ulong? scanId = null, generation = null;
        ulong nextSequence = 0;
        bool snapshotDone = false;
        var decoder = new Decoder(engine);
        JsonObject request = begin;
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var reply = await engine.RequestAsync(request, token).ConfigureAwait(false);
                var id = reply["scan_id"]!.GetValue<ulong>();
                var actualGeneration = reply["generation"]!.GetValue<ulong>();
                var sequence = reply["sequence"]!.GetValue<ulong>();
                scanId ??= id;
                generation ??= actualGeneration;
                if (scanId != id || generation != actualGeneration || sequence != nextSequence++)
                    throw new JsonException("シナリオ一覧の走査世代が一致しません。");
                var page = await Task.Run(() => decoder.Read(reply), token).ConfigureAwait(false);
                if (snapshotDone && !page.SnapshotDone || page.Complete && !page.SnapshotDone ||
                    page.SnapshotDone && page.Cursor is not null || page.Complete && decoder.HasFragments)
                    throw new JsonException("シナリオ一覧の走査状態が正しくありません。");
                snapshotDone = page.SnapshotDone;
                token.ThrowIfCancellationRequested();
                yield return page;
                if (page.Complete) yield break;
                // Drain pages immediately. A genuinely empty poll is the only
                // time we idle, allowing the engine's background scan to work.
                if (page.Cursor is null && page.Records.Length == 0 && page.Removed.Length == 0)
                    await Task.Delay(40, token).ConfigureAwait(false);
                request = new() { ["command"] = "scenario_scan_poll", ["scan_id"] = id };
                if (page.Cursor is ulong cursor) request["cursor"] = cursor;
            }
        }
        finally
        {
            if (scanId is ulong id && !token.IsCancellationRequested)
                try { await engine.RequestAsync(new() { ["command"] = "scenario_scan_cancel", ["scan_id"] = id }, CancellationToken.None).ConfigureAwait(false); }
                catch (Exception error) when (error is EngineFailure or EngineDisconnectedException) { }
        }
    }

    private sealed class Decoder(EngineConnection engine)
    {
        private sealed record Fragment(int Count, StringBuilder Data) { internal int Next; }
        private readonly Dictionary<string, Fragment> _fragments = new(StringComparer.Ordinal);
        internal bool HasFragments => _fragments.Count != 0;

        internal Page Read(JsonNode reply)
        {
            var records = new List<Record>();
            void Add(JsonNode? node)
            {
                if (node is not JsonObject row || row["poster"] is not JsonObject poster)
                    throw new JsonException("シナリオの保存行が正しくありません。");
                var path = row["path"]!.GetValue<string>();
                var member = row["archive_member"]?.GetValue<string>();
                var version = row["version"]!.GetValue<string>();
                var posterVersion = row["poster_version"]?.GetValue<string>() ?? version;
                if (string.IsNullOrWhiteSpace(version) || string.IsNullOrWhiteSpace(path) ||
                    path != poster["path"]?.GetValue<string>() || member != poster["archive_member"]?.GetValue<string>())
                    throw new JsonException("シナリオの識別子または版が一致しません。");
                if (poster["format"]?.GetValue<string>() is { } format && !engine.SupportsFormat(format)) return;
                var work = EngineClient.ReadScenarioRows(new JsonArray(poster.DeepClone()))[0] with
                    { CacheVersion = version, PosterVersion = posterVersion, ContentUnlocked = engine.HasCapability(AccessCapability) ? row["content_unlocked"]?.GetValue<bool>() : null };
                records.Add(new(work, row["definitions"], row["terms"], row["list_rows"],
                    row["invalidated"]?.Deserialize<string[]>() ?? [], row["errors"]?.Deserialize<string[]>() ?? []));
            }
            foreach (var row in reply["records"]?.AsArray() ?? throw new JsonException("シナリオの保存行がありません。")) Add(row);
            foreach (var raw in reply["fragments"]?.AsArray() ?? [])
            {
                var row = raw!.AsObject();
                var id = row["id"]!.GetValue<string>();
                var index = row["index"]!.GetValue<int>();
                var count = row["count"]!.GetValue<int>();
                var data = row["data"]!.GetValue<string>();
                if (count <= 0 || count > 4096 || index < 0 || index >= count) throw new JsonException("断片が正しくありません。");
                if (!_fragments.TryGetValue(id, out var fragment))
                {
                    if (index != 0 || _fragments.Count >= 4) throw new JsonException("シナリオの断片が欠落しています。");
                    _fragments[id] = fragment = new(count, new());
                }
                if (fragment.Count != count || fragment.Next != index || fragment.Data.Length + data.Length > 128 * 1024 * 1024)
                    throw new JsonException("シナリオの断片が正しくありません。");
                fragment.Data.Append(data);
                fragment.Next++;
                if (fragment.Next == count)
                {
                    Add(JsonNode.Parse(fragment.Data.ToString()));
                    _fragments.Remove(id);
                }
            }
            string[] removed = (reply["remove"]?.AsArray() ?? []).Select(row => ScenarioView.IdentityFor(
                row!["path"]!.GetValue<string>(), row["archive_member"]?.GetValue<string>())).ToArray();
            return new(records.ToArray(), removed, reply["snapshot_done"]!.GetValue<bool>(), reply["complete"]!.GetValue<bool>(),
                reply["processed"]?.GetValue<int>() ?? 0, (reply["indexed"]?.GetValue<int>() ?? 0) + (reply["index_reused"]?.GetValue<int>() ?? 0), reply["unconfirmed"]?.GetValue<int>() ?? 0,
                reply["persistent"]?.GetValue<bool>() != false, (reply["errors"] is JsonArray errors && errors.Count > 0) || records.Any(r => r.Errors.Length > 0),
                reply["cursor"]?.GetValue<ulong>(), reply["list_done"]?.GetValue<bool>() == true,
                reply["list_complete"]?.GetValue<bool>() == true, reply["list_missing"]?.GetValue<int>() ?? 0,
                reply["list_works"]?.GetValue<int>() ?? 0, reply["list_cards"]?.GetValue<int>() ?? 0, reply["list_people"]?.GetValue<int>() ?? 0);
        }
    }
}

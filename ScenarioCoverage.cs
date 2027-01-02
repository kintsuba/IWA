using System.Text.Json.Nodes;

namespace IWA;

internal static class ScenarioCoverage
{
    internal static async Task<(JsonNode Summary, JsonArray Rows)> ReadAsync(Func<int, Task<JsonNode>> fetch)
    {
        var collected = new JsonArray();
        JsonNode? first = null;
        // RE paginates the union of definitions and observations, each with its own limit.
        while (true)
        {
            var page = await fetch(collected.Count);
            first ??= page;
            var rows = page["rows"]!.AsArray();
            foreach (var row in rows) collected.Add(row!.DeepClone());
            bool more = page["has_more"]?.GetValue<bool>() == true;
            if ((more && rows.Count == 0) ||
                (first["total"]?.GetValue<int>() is int total &&
                 (page["total"]?.GetValue<int>() != total || collected.Count > total || more != (collected.Count < total))))
                throw new InvalidDataException("通過状況の件数が一致しません。もう一度取得してください。");
            if (!more) return (first, collected);
        }
    }
}

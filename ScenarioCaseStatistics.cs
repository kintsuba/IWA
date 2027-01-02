using System.Text.Json.Nodes;

namespace IWA;

internal static class ScenarioCaseStatistics
{
    private static string? Fingerprint(JsonNode? result) =>
        result is JsonObject row && row["fingerprint"] is JsonValue value && value.TryGetValue<string>(out var fingerprint)
        && !string.IsNullOrWhiteSpace(fingerprint) ? fingerprint : null;

    // Pin the first trial's actual source version, not the version at case recording.
    // A changed or unverifiable version ends the whole batch, even if no trial passed yet.
    internal static bool CheckVersion(ref string? baseline, JsonNode result)
    {
        var fingerprint=Fingerprint(result);
        if(fingerprint is null)return false;
        baseline??=fingerprint;
        return string.Equals(baseline,fingerprint,StringComparison.Ordinal)
            &&result["status"]?.ToString()!="source_changed";
    }

    internal static string Format(JsonArray results, string? baseline)
    {
        var valid=results.OfType<JsonObject>().Where(r=>baseline is not null
            &&string.Equals(baseline,Fingerprint(r),StringComparison.Ordinal)
            &&r["status"]?.ToString()=="sample_completed"
            &&r["outcome"] is JsonObject outcome&&outcome["rewards"]?["incomplete"]?.GetValue<bool>()==false).ToArray();
        long wins=0,losses=0,escape=0;
        foreach(var r in valid){
            var o=r["outcome"]?["battle_outcomes"];
            wins+=o?["victory"]?.GetValue<long>()??0;losses+=o?["defeat"]?.GetValue<long>()??0;escape+=o?["escape"]?.GetValue<long>()??0;
        }
        long total=wins+losses+escape;
        return $"集計対象：有効 {valid.Length} 回 / 対象外 {results.Count-valid.Length} 回\n"+
            (total>0?$"有効試行の戦闘：勝利 {wins}/{total}・敗北 {losses}・逃走 {escape}":"有効試行の戦闘結果なし");
    }
}

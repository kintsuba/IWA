using System.Text.Json.Nodes;

namespace IWA;

internal static class ScenarioCaseStatistics
{
    internal static string Format(JsonArray results)
    {
        var valid=results.OfType<JsonObject>().Where(r=>r["status"]?.ToString()=="sample_completed"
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

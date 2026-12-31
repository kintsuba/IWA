using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;

namespace IWA;

internal static class InspectorData
{
    private static string? Text(JsonNode? value) => value is JsonValue v && v.TryGetValue<string>(out var text) ? text : null;
    private static int? Number(JsonNode? value) => value is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
    private static IEnumerable<string> Strings(JsonNode? node) =>
        node is JsonArray list ? list.Select(Text).OfType<string>() : [];
    internal static bool HasVanished(JsonNode? member) =>
        member?["vanished"] is JsonValue v && v.TryGetValue<bool>(out bool gone) && gone;

    internal static InspectorPerson ReadPerson(JsonNode? member, string fallbackName, string? portrait)
    {
        var details = member?["details"];
        var profile = member?["profile"];
        string name = Text(details?["name"]) ?? Text(member?["name"]) ?? fallbackName;
        string traits = string.Join(" ・ ", new[] {
            Text(details?["age"]) ?? Text(profile?["age"]),
            Text(details?["sex"]) ?? Text(profile?["sex"]),
            Text(details?["aptitude"]) ?? Text(profile?["aptitude"]),
        }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var titles = Strings(details?["titles"]).Where(t => t.Length > 0 && t[0] is not ('＠' or '＿' or '：' or '；' or '@' or '_' or ':' or ';')).ToArray();
        string? injury = Text(member?["injury"]) switch
        {
            "unconscious" => "意識不明", "heavy" => "重傷", "injured" => "負傷", _ => null,
        };
        var conditions = Strings(details?["conditions"]).Select(Condition).OfType<string>().Distinct().ToArray();
        if (injury is not null && !conditions.Contains(injury)) conditions = [injury, .. conditions];
        return new(name, Number(details?["level"]) ?? Number(member?["level"]),
            Text(details?["description"]) ?? Text(member?["description"]) ?? "", traits,
            portrait, titles, conditions, [], Number(details?["ep"]),
            Strings(profile?["traits"]).ToArray() is { Length: > 0 } names ? string.Join(" ・ ", names) : null,
            Numeric: NumericInspector.Read(details?["numeric_details"]),
            Aptitude: Text(profile?["aptitude"]) ?? Text(details?["aptitude"]),
            TraitNames: profile?["traits"] is JsonArray ? Strings(profile["traits"]).ToArray() : null,
            DescriptionKnown: details is JsonObject || Text(member?["description"]) is not null,
            DebugHistory: ReadDebugHistory(details), LevelLimit: Number(member?["level_limit"]));
    }

    internal static string[]? ReadDebugHistory(JsonNode? details) =>
        NumericDisplay.Debug && details?["debug_details"]?["titles"] is JsonArray titles
            ? Strings(titles).Where(t => !t.StartsWith('＠') && !t.StartsWith('@')).ToArray() : null;

    private static string? Condition(string key) => key switch
    {
        "unconscious" => "意識不明", "heavy_injured" => "重傷", "injured" => "負傷",
        "petrified" => "石化", "paralyzed" => "麻痺", "poisoned" => "中毒",
        "bind" => "呪縛", "silence" => "沈黙", "face_up" => "暴露", "antimagic" => "魔法無効化",
        "sleep" => "睡眠", "confuse" => "混乱", "overheat" => "激昂", "brave" => "勇敢", "panic" => "恐慌",
        _ => null,
    };

    internal static string CardKind(string? value) => value switch
    {
        "skill" => "技能カード", "item" => "アイテムカード", "summon" or "beast" => "召喚獣カード",
        "action" => "アクションカード", _ => "カード",
    };

    internal static InspectorCard BattleCard(JsonObject raw)
    {
        var kind = Text(raw["kind"]) ?? "";
        return new(Text(raw["name"]) ?? "カード", CardKind(kind), Text(raw["description"]) ?? "",
            Text(raw["scenario"]), Text(raw["author"]),
            raw["target"] is null ? "使用不可" : null, Numeric: NumericInspector.Read(raw["numeric_details"]), Uses: ReadUses(raw));
    }

    internal static InspectorCard OwnedBattleCard(JsonObject raw) =>
        new(Text(raw["name"]) ?? "カード", CardKind(Text(raw["kind"])), Text(raw["description"]) ?? "",
            Text(raw["scenario"]), Text(raw["author"]), Numeric: NumericInspector.Read(raw["numeric_details"]), Uses: ReadUses(raw));

    internal static InspectorCard Card(InventoryCard entry, int? owner = null, Action? operations = null) =>
        new(entry.Name, CardKind(entry.Kind), entry.Description,
            entry.Scenario, entry.Author, InventoryScreen.IsDepleted(entry, owner) ? "使用不可" : null, operations, entry, entry.Numeric);

    private static CardUses ReadUses(JsonObject raw) => new(Text(raw["kind"]) == "summon" ? "beast" : Text(raw["kind"]),
        raw["remaining_uses"] is JsonValue r && r.TryGetValue<uint>(out uint remaining) ? remaining : null,
        raw["max_uses"] is JsonValue m && m.TryGetValue<uint>(out uint maximum) ? maximum : null,
        raw["recycle"] is JsonValue b && b.TryGetValue<bool>(out bool recycle) && recycle);

    internal static bool ShowInn(FrameworkElement anchor, InnView inn, int slot,
        Func<Task<(InnView Inn, InventoryView Inventory)>>? load = null, InventoryView? existing = null, Func<int, InspectorPerson, Task>? editDescription = null, bool refresh = false, Func<string, int, InspectorPerson, Task>? editCoupons = null,
        Func<string, int, InspectorPerson, Task>? adjustLevel = null)
    {
        var people = inn.Members.Select((name, index) =>
        {
            var person = inn.InspectorMembers?.ElementAtOrDefault(index) ??
                ReadPerson(null, name, inn.MemberPortraits.ElementAtOrDefault(index));
            person = person with { EditDescription = editDescription is not null && inn.InspectorMembers?.ElementAtOrDefault(index) is { DescriptionKnown: true } loaded
                    ? () => editDescription(index, loaded) : null,
                AdjustLevel = adjustLevel is null ? null : () => adjustLevel(inn.Revision, index, person),
                EditCoupons = editCoupons is null ? null : () => editCoupons(inn.Revision, index, person),
                LoadDebugHistory = load is null ? null : async () =>
                {
                    var current = await load();
                    return current.Inn.Revision == inn.Revision
                        ? current.Inn.InspectorMembers?.ElementAtOrDefault(index)?.DebugHistory : null;
                } };
            if (existing is not null)
                return person with { Cards = (existing.Pockets.ElementAtOrDefault(index) ?? []).Select(c => Card(c, index)).ToArray() };
            return load is null ? person : person with
            {
                LoadNumeric = person.Numeric is null ? async () =>
                {
                    var current = await load();
                    if (current.Inn.Revision != inn.Revision) return null;
                    return current.Inn.InspectorMembers?.ElementAtOrDefault(index)?.Numeric;
                } : null,
                LoadCards = async () =>
                {
                    var current = await load();
                    if (current.Inn.Revision != inn.Revision) return [];
                    return (current.Inventory.Pockets.ElementAtOrDefault(index) ?? []).Select(c => Card(c, index)).ToArray();
                }
            };
        }).ToArray();
        return refresh ? DetailInspector.RefreshPeople(anchor, people, slot) : DetailInspector.ShowPeople(anchor, people, slot);
    }
}

using System.Text.Json.Nodes;

namespace IWA;

internal sealed record SkinFeature(string Name, string Description, string SubName, string Abbr, bool Special, bool FirstSelect)
{
    internal static SkinFeature Read(JsonNode node) => new(
        node["name"]!.GetValue<string>(), node["description"]?.GetValue<string>() ?? "",
        node["sub_name"]?.GetValue<string>() ?? "", node["abbr"]?.GetValue<string>() ?? "",
        string.Equals(node["attributes"]?["special"]?.GetValue<string>(), "true", StringComparison.OrdinalIgnoreCase),
        string.Equals(node["attributes"]?["firstSelect"]?.GetValue<string>(), "true", StringComparison.OrdinalIgnoreCase));
}

internal sealed record SkinDefinition(string Id, string Type, string Name, int InitialCash,
    SkinFeature[] Sexes, SkinFeature[] Periods, SkinFeature[] Natures, SkinFeature[] Makings, string[] Races, IReadOnlyDictionary<string, string> Sounds)
{
    internal static SkinDefinition Read(JsonNode node)
    {
        var rules = node["registration"];
        SkinFeature[] ReadFeatures(string key) => rules?[key]?.AsArray().Select(n => SkinFeature.Read(n!)).ToArray() ?? [];
        return new(node["id"]!.GetValue<string>(), node["type"]!.GetValue<string>(),
            node["name"]!.GetValue<string>(), node["initial_cash"]!.GetValue<int>(),
            ReadFeatures("sexes"), ReadFeatures("periods"), ReadFeatures("natures"), ReadFeatures("makings"),
            rules?["races"]?.AsArray().Select(n => n!["name"]!.GetValue<string>()).ToArray() ?? [],
            node["sounds"] is JsonObject sounds ? sounds.ToDictionary(p => p.Key, p => p.Value?.GetValue<string>() ?? "") : new Dictionary<string,string>());
    }

    internal bool RegistrationAvailable => Sexes.Length > 0 && Periods.Length > 0 && Natures.Any(n => !n.Special);
    internal string Label => $"{Name} ({Type})";
}

internal sealed record SkinParent(JsonObject Reference, string Name, int Level, int Ep, int Cost)
{
    internal string Label => $"{Name} · Lv.{Level}（EP {Ep} / 消費 {Cost}）";
    internal static SkinParent Read(JsonNode node) => new((JsonObject)node["reference"]!.DeepClone(),
        node["name"]!.GetValue<string>(), node["level"]!.GetValue<int>(), node["ep"]!.GetValue<int>(), node["cost"]!.GetValue<int>());
}
internal sealed record SkinParents(SkinParent[] Fathers, SkinParent[] Mothers)
{
    internal static SkinParents? Read(JsonNode? node) => node is null ? null : new(
        node["fathers"]?.AsArray().Select(n => SkinParent.Read(n!)).ToArray() ?? [],
        node["mothers"]?.AsArray().Select(n => SkinParent.Read(n!)).ToArray() ?? []);
}

internal sealed record InnSkin(string Id, string Type, bool Available, SkinDefinition? Definition, string? Error, SkinParents? Parents = null)
{
    internal static InnSkin? Read(JsonNode? node) => node is null ? null : new(
        node["selection"]!["id"]!.GetValue<string>(), node["selection"]!["type"]!.GetValue<string>(),
        node["available"]?.GetValue<bool>() ?? false,
        node["definition"] is { } definition ? SkinDefinition.Read(definition) : null,
        node["error"]?.GetValue<string>(), SkinParents.Read(node["parent_candidates"]));
}

internal sealed record SkinCatalog(SkinDefinition[] Skins, string[] Errors)
{
    internal static SkinCatalog Read(JsonNode node) => new(
        node["skins"]!.AsArray().Select(n => SkinDefinition.Read(n!)).ToArray(),
        node["errors"]?.AsArray().Select(n => $"{n!["id"]}: {n["error"]}").ToArray() ?? []);
}

internal sealed record SkinChoice(string? Id, string Label);

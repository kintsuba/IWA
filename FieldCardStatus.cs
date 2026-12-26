using System.Text.Json.Nodes;

namespace IWA;

// The scenario response carries public display data even when a message or
// wait interrupts the usual skill_members view. No engine state is inferred.
internal sealed record FieldCardStatus(bool Reversed, bool Vanished, string Injury,
    int? Segments, int? Hp, int? Maximum, IReadOnlyList<BattleEffect> Effects)
{
    internal bool Concealed => Reversed || Vanished;

    internal static FieldCardStatus Read(JsonNode? member, JsonNode? skillMember)
    {
        var card = member?["card_status"] as JsonObject;
        bool vanished = True(member?["vanished"]) || True(card?["vanished"]) || True(skillMember?["vanished"]);
        bool reversed = True(card?["reversed"]) || (card is null && True(skillMember?["reversed"]));
        if (vanished || reversed) return new(reversed, vanished, "", null, null, null, []);

        int? hp = Number(card?["hp"]), maximum = Number(card?["max_hp"]);
        int? segments = Number(card?["hp_segments"]);
        string? injury = card?["injury"]?.GetValue<string>();
        IReadOnlyList<BattleEffect> effects;
        if (card is not null)
        {
            effects = BattleEffect.Read(card);
        }
        else
        {
            // Older engines expose the battle-equivalent values only during
            // idle phases. Use those when present; during a message, the
            // public conditions alone cannot reconstruct a five-segment gauge.
            hp = Number(skillMember?["hp"]);
            maximum = Number(skillMember?["max_hp"]);
            var conditions = member?["details"]?["conditions"] as JsonArray;
            var labels = conditions?.Select(label => label?.GetValue<string>()).ToHashSet() ?? [];
            injury = labels.Contains("unconscious") || hp == 0 ? "unconscious" :
                labels.Contains("heavy_injured") || hp is int current && maximum is > 0 && current <= maximum / 5 ? "heavy" :
                labels.Contains("injured") || hp is int life && maximum is > 0 && life < maximum ? "injured" : "healthy";
            if (skillMember is not null) effects = BattleEffect.Read(skillMember);
            else
            {
                var mapped = new JsonArray();
                foreach (var label in labels)
                    if (label is not null)
                        mapped.Add(JsonValue.Create(label switch
                        {
                            "poisoned" => "poison", "paralyzed" => "paralysis", _ => label
                        }));
                effects = BattleEffect.Read(new JsonObject { ["status_effects"] = mapped });
            }
            if (segments is null && injury == "unconscious") segments = 0;
        }
        return new(false, false, injury switch
        {
            "unconscious" => "意識不明", "heavy" => "重傷", "injured" => "負傷", _ => ""
        }, segments, hp, maximum, effects);

        static bool True(JsonNode? node) => node is JsonValue flag && flag.TryGetValue<bool>(out bool result) && result;
        static int? Number(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out int result) ? result : null;
    }

    internal static FieldCardStatus At(JsonNode view, int slot) =>
        Read((view["members"] as JsonArray)?.ElementAtOrDefault(slot),
            (view["skill_members"] as JsonArray)?.ElementAtOrDefault(slot));

    internal void Apply(CardFace face, bool allowNumeric = true, bool hiddenEnemy = false, bool exposedEnemy = false)
    {
        face.SetFieldConcealment(Reversed, Vanished);
        if (!Concealed) face.ShowHealth(Injury, Hp, Maximum, Effects, allowNumeric, Segments, hiddenEnemy, exposedEnemy);
    }
}

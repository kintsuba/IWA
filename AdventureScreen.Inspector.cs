using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Text.Json.Nodes;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private JsonNode? _inspectView;

    private bool OpenMemberInspector(FrameworkElement anchor, int selected) => OpenMemberInspector(anchor, selected, null);

    private bool OpenMemberInspector(FrameworkElement anchor, int selected, InventoryView? inventory)
    {
        if (_busy || !_active || _disconnected || _closing is not null || _waitingForScenario || _menuPlayback is not null ||
            _inspectView is not { } view || (inventory is null ? GameOverlayOpen : DetailInspector.IsOpen(this))) return false;
        if (view["party_visible"]?.GetValue<bool>() == false) return false;
        var members = (view["members"] as JsonArray) ?? (view["skill_members"] as JsonArray);
        var battleMembers = view["skill_members"] as JsonArray;
        var visible = new List<InspectorPerson>();
        int index = -1;
        for (int slot = 0; slot < _inn.Members.Length; slot++)
        {
            var member = members?.ElementAtOrDefault(slot);
            if (InspectorData.HasVanished(member) || InspectorData.HasVanished(battleMembers?.ElementAtOrDefault(slot))) continue;
            if (slot == selected) index = visible.Count;
            var portrait = _inn.MemberPortraits.ElementAtOrDefault(slot);
            var person = InspectorData.ReadPerson(member, _inn.Members[slot], portrait);
            var standby = _inn.InspectorMembers?.ElementAtOrDefault(slot);
            if (member?["details"] is null && standby is not null)
                person = standby with { Conditions = person.Conditions };
            int requestSlot = slot;
            if (member?["details"] is not null)
                person = person with
                {
                    LoadCards = async () =>
                    {
                        var result = await _engine.RequestAsync(new()
                        {
                            ["command"] = "inspect_member", ["member_slot"] = requestSlot,
                        }, _lifetime.Token);
                        return EngineClient.ReadCards(result["cards"]).Select(card => InspectorData.Card(card, requestSlot)).ToArray();
                    }
                };
            if (inventory is not null)
                person = person with { LoadCards = null,
                    Cards = (inventory.Pockets.ElementAtOrDefault(slot) ?? []).Select(card => InspectorData.Card(card, slot)).ToArray() };
            visible.Add(person);
        }
        if (index < 0) return false;
        _holdCtrl.Stop();
        return DetailInspector.ShowPeople(anchor, visible, index);
    }

    private FrameworkElement InspectorHandArt(JsonObject entry, string kind, int owner)
    {
        if (kind == "action")
        {
            string action = entry["id"]?.GetValue<int>() switch
            {
                -1 => "ACTION7", >= 0 and <= 6 and var id => $"ACTION{id}", 7 => "ACTION9", _ => "",
            };
            if (ClassicPictures.HasPicture(action))
                return ClassicPictures.Picture(action, Microsoft.UI.Composition.CompositionStretch.Uniform);
        }

        var fallback = Icon(kind switch { "skill" => Symbol.Favorite, "item" => Symbol.Library,
            "summon" or "beast" => Symbol.ShowBcc, _ => Symbol.Play });
        var slot = entry["slot"] is JsonValue v && v.TryGetValue<int>(out var index) ? index : (int?)null;
        bool owned = slot is not null && kind is "skill" or "item" or "beast" or "summon";
        if (!owned && entry["image_path"] is null && entry["image"] is null) return fallback;
        var image = new Image { Stretch = Stretch.Uniform };
        int requested = 0;
        image.Loaded += async (_, _) =>
        {
            if (requested++ != 0) return;
            var picture = await ReadCardImageAsync(entry);
            if (picture is null && owned && image.IsLoaded && DetailInspector.IsOpen(this))
            {
                try
                {
                    // Hand responses stay small. Read illustrations only after a player opens the details.
                    var pocket = await _engine.RequestAsync(new()
                    {
                        ["command"] = "inspect_member", ["member_slot"] = owner,
                    }, _lifetime.Token);
                    string pocketKind = kind == "summon" ? "beast" : kind;
                    var card = (pocket["cards"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(item =>
                        InspectorData.Text(item["kind"]) == pocketKind &&
                        item["index"] is JsonValue position && position.TryGetValue<int>(out int i) && i == slot &&
                        InspectorData.Text(item["name"]) == InspectorData.Text(entry["name"]));
                    if (card?["image"] is JsonArray { Count: > 0 } && image.IsLoaded)
                        picture = await ReadCardImageAsync(card);
                }
                catch (OperationCanceledException) { }
                catch (Exception error) { System.Diagnostics.Trace.TraceWarning("Hand artwork: {0}", error.Message); }
            }
            if (picture is null || !image.IsLoaded) return;
            image.Source = picture;
            fallback.Visibility = Visibility.Collapsed;
        };
        return new Grid { Children = { fallback, image } };
    }
}

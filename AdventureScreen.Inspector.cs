using Microsoft.UI.Xaml;
using System.Text.Json.Nodes;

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
}

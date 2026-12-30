using Microsoft.UI.Xaml;
using System.Text.Json.Nodes;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private JsonNode? _inspectView;

    private async Task RefreshNumericSnapshotAsync()
    {
        // Hide debug-only data immediately, including when an older engine has no
        // read-only snapshot command. No start/choose actions are replayed.
        _battle.RefreshNumericDisplay();
        if (_inspectView is { } field) _party.ApplyAdventureStatus(field);
        if (!_engine.Supports("numeric_snapshot") || !_engine.HasCapability("numeric_display")) return;
        if (_busy || _closing is not null || _disconnected || _inspectView is not JsonObject view) return;
        _busy = true;
        RefreshCamp();
        async Task FetchAsync()
        {
            try
            {
                var snapshot = await _engine.RequestAsync(new() { ["command"] = "numeric_snapshot" }, _lifetime.Token);
                if (!ReferenceEquals(view, _inspectView)) return;
                if (snapshot["members"] is JsonArray members)
                    view["members"] = members.DeepClone();
                // Preserve phase, choices and animations. The snapshot updates
                // only public member records, without executing game input.
                _party.ApplyAdventureStatus(view);
                _battle.RefreshNumericDisplay(snapshot);
            }
            catch (EngineFailure error)
            {
                // Optional in protocol v1. Existing HP and skill fields still work.
                System.Diagnostics.Trace.TraceWarning("Numeric snapshot: {0}", error.Message);
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
            catch (EngineDisconnectedException error) { HandleDisconnect(error); }
        }
        try
        {
            var refresh = FetchAsync();
            _pending = refresh;
            await refresh;
        }
        finally
        {
            _busy = false;
            RefreshCamp();
        }
    }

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
            if (InspectorData.HasVanished(member) || InspectorData.HasVanished(battleMembers?.ElementAtOrDefault(slot)) ||
                view["battle"] is null && FieldCardStatus.Read(member, battleMembers?.ElementAtOrDefault(slot)).Concealed) continue;
            if (slot == selected) index = visible.Count;
            var portrait = _inn.MemberPortraits.ElementAtOrDefault(slot);
            var person = InspectorData.ReadPerson(member, _inn.Members[slot], portrait);
            var standby = _inn.InspectorMembers?.ElementAtOrDefault(slot);
            if (member?["details"] is null && standby is not null)
                person = standby with { Conditions = person.Conditions, Numeric = person.Numeric ?? standby.Numeric };
            // Adventure details may omit the registered profile. Use the known traits only
            // for an exact generated-description match, without hiding scenario-authored text.
            else if (person.TraitNames is null && standby is not null &&
                person.Aptitude == standby.Aptitude &&
                FormationDescription.IsGenerated(person.Description, person.Aptitude, standby.TraitNames))
                person = person with { TraitNames = standby.TraitNames };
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

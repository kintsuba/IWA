using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json.Nodes;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private JsonNode? _inspectView;

    private bool _numericRefreshNeeded, _numericRefreshQueued;
    internal bool CanToggleSceneUtility => _canSave && !_busy && !_disconnected &&
        !_returnPlaying && _closing is null && !_overlayOpen && _panel.Visibility != Visibility.Visible &&
        _inspectView?["battle"] is null;
    internal void ToggleSceneUtility()
    {
        if (!CanToggleSceneUtility || NumericDisplay.Debug) return;
        NumericDisplay.ToggleUtility();
        Report(NumericDisplay.UtilityEnabled ? "ユーティリティモードを有効にしました。" :
            "ユーティリティモードを解除しました。", InfoBarSeverity.Informational);
    }

    internal void CancelControlAdvanceForShortcut()
    {
        _holdCtrl.Stop();
        _controlTapPending = false;
    }

    private void CheckUtilityBattleBoundary(JsonNode result)
    {
        // Battle can begin in the opening event, after a choice, or after an
        // intermediate round reply. Clear utility before any new input.
        if (result["battle"] is JsonObject battle && (_inspectView?["battle"] is not JsonObject previous ||
            !JsonNode.DeepEquals(battle["id"], previous["id"])))
            NumericDisplay.ExitUtility();
    }

    private void RequestNumericRefresh()
    {
        _numericRefreshNeeded = true;
        if (!NumericDisplay.Debug) _battle.ConcealDebugPresentation();
        TryQueueNumericRefresh();
    }

    private void TryQueueNumericRefresh()
    {
        if (!_numericRefreshNeeded || _numericRefreshQueued || _busy || _overlayOpen ||
            _closing is not null || _disconnected || !IsLoaded) return;
        _numericRefreshQueued = true;
        if (!DispatcherQueue.TryEnqueue(async () =>
        {
            _numericRefreshQueued = false;
            if (!_numericRefreshNeeded || _busy || _overlayOpen || _closing is not null || _disconnected) return;
            await RefreshNumericSnapshotAsync();
        })) _numericRefreshQueued = false;
    }

    private async Task RefreshNumericSnapshotAsync()
    {
        if (_busy || _closing is not null || _disconnected || _inspectView is not JsonObject view) return;
        _numericRefreshNeeded = false;
        long version = NumericDisplay.DisplayVersion;
        _battle.RefreshNumericDisplay();
        _party.ApplyAdventureStatus(view);
        if (!_engine.Supports("numeric_snapshot") || !_engine.HasCapability("numeric_display")) return;
        _busy = true;
        RefreshCamp();
        async Task FetchAsync()
        {
            try
            {
                var snapshot = await _engine.RequestAsync(new() { ["command"] = "numeric_snapshot" }, _lifetime.Token);
                if (!ReferenceEquals(view, _inspectView) || version != NumericDisplay.DisplayVersion)
                    return; // A newer mode change will request its own snapshot.
                if (snapshot["members"] is JsonArray members)
                    view["members"] = members.DeepClone();
                _party.ApplyAdventureStatus(view);
                _battle.RefreshNumericDisplay(snapshot);
                if (NumericDisplay.ShowNumbers && _panel.Children.OfType<InventoryScreen>().FirstOrDefault() is { } panel)
                {
                    var inventory = panel.FieldMember is int slot
                        ? await ReadFieldInventoryAsync(slot, _lifetime.Token)
                        : EngineClient.ReadInventory(await _engine.RequestAsync(new() { ["command"] = "adventure_inventory" }, _lifetime.Token));
                    if (version == NumericDisplay.DisplayVersion && ReferenceEquals(view, _inspectView) && _panel.Children.Contains(panel))
                        panel.ApplyAdventureNumericInventory(inventory);
                }
            }
            catch (EngineFailure error)
            {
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
            // Adventure details may omit the registered profile. For the same party
            // member, retain the known registration traits regardless of the description.
            // The adventure description itself still comes from the current snapshot.
            else if (person.TraitNames is null && standby is not null &&
                person.Name == standby.Name && person.Aptitude == standby.Aptitude)
                person = person with { TraitNames = standby.TraitNames };
            int requestSlot = slot;
            if (member?["details"] is not null)
                person = person with
                {
                    LoadDebugHistory = async () =>
                    {
                        var result = await _engine.RequestAsync(new()
                        {
                            ["command"] = "inspect_member", ["member_slot"] = requestSlot,
                        }, _lifetime.Token);
                        return InspectorData.ReadDebugHistory(result["details"]);
                    },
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

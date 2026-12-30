namespace IWA;

internal sealed partial class InventoryScreen
{
    internal static bool MatchesInventoryQuery(InventoryCard card, string query, bool includeKeycodes) =>
        card.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
        (includeKeycodes && card.Keycodes is { } keycodes && keycodes.Any(key =>
            key.Contains(query, StringComparison.CurrentCultureIgnoreCase)));

    private void ApplyUtilitySearchMode()
    {
        // An older engine omits keycodes. In that case retain the ordinary name
        // search, rather than advertising a search that silently misses cards.
        bool supported = _inventory is { } inventory &&
            inventory.Backpack.Concat(inventory.Pockets.SelectMany(cards => cards))
                .Concat(inventory.Storage ?? []).Any(card => card.Keycodes is not null);
        bool enabled = NumericDisplay.UtilityEnabled && supported;
        foreach (var pane in new[] { _bag, _pocket, _storage }) pane.SetKeycodeSearch(enabled);
    }

    private void OnUtilitySearchModeChanged()
    {
        CancelClick();
        DismissDetail();
        FinishPress();
        ClearBatchSelection();
        ApplyUtilitySearchMode();
        DrawCards(_bag, null);
        DrawCards(_pocket, _member);
        DrawCards(_storage, null);
    }
}

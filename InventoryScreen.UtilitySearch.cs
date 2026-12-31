namespace IWA;

internal sealed partial class InventoryScreen
{
    private bool _inventoryDisplayRefreshNeeded, _inventoryDisplayRefreshQueued;
    private long _inventoryDisplayEpoch;
    internal bool CanToggleUtilityOperation => !_adventureInventory && _move is not null && !_busy &&
        _inventory is { HasCheckpoint: false };
    internal InventoryView? CurrentInventory => _inventory;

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

    // Numeric fields are optional and excluded from standard responses. Refresh
    // the read-only inventory rather than keeping an old standard-mode record.
    // Adventure inventories use the existing scene snapshot exchange.
    private void OnEffectiveInventoryDisplayChanged()
    {
        DismissDetail();
        ClearBatchSelection();
        DrawCards(_bag, null);
        DrawCards(_pocket, _member);
        DrawCards(_storage, null);
        _inventoryDisplayRefreshNeeded = !_adventureInventory && _move is not null && NumericDisplay.ShowNumbers;
        TryQueueInventoryDisplayRefresh();
    }

    private void TryQueueInventoryDisplayRefresh()
    {
        if (!_inventoryDisplayRefreshNeeded || _inventoryDisplayRefreshQueued ||
            _busy || _inventory is null || !IsLoaded) return;
        _inventoryDisplayRefreshQueued = true;
        if (!DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                if (!_inventoryDisplayRefreshNeeded || _busy || _inventory is not { } prior || !IsLoaded)
                    return;
                long version = NumericDisplay.DisplayVersion;
                long epoch = _inventoryDisplayEpoch;
                _inventoryDisplayRefreshNeeded = false;
                try
                {
                    var (inn, inventory) = await _read();
                    if (!IsLoaded || epoch != _inventoryDisplayEpoch ||
                        version != NumericDisplay.DisplayVersion) return;
                    if (_busy || !ReferenceEquals(prior, _inventory))
                    {
                        // A move/confirmation owns the current snapshot. Once
                        // it settles and releases its gate, retry read-only.
                        _inventoryDisplayRefreshNeeded = NumericDisplay.ShowNumbers;
                        return;
                    }
                    ApplyDisplayInventory(inn, inventory);
                }
                catch (Exception error)
                {
                    System.Diagnostics.Trace.TraceWarning("Inventory display refresh: {0}", error.Message);
                }
            }
            finally
            {
                _inventoryDisplayRefreshQueued = false;
                TryQueueInventoryDisplayRefresh();
            }
        })) _inventoryDisplayRefreshQueued = false;
    }

    private void ApplyDisplayInventory(InnView inn, InventoryView inventory)
    {
        if (inventory.Pockets.Length != inn.Members.Length) return;
        var panes = new[] { _bag, _pocket, _storage };
        var scroll = panes.Select(pane => pane.Scroll.VerticalOffset).ToArray();
        _inn = inn;
        _member = Math.Clamp(_member, 0, Math.Max(0, inn.Members.Length - 1));
        Apply(inventory);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!IsLoaded || !ReferenceEquals(inventory, _inventory)) return;
            for (int i = 0; i < panes.Length; i++)
                panes[i].Scroll.ChangeView(null, scroll[i], null, disableAnimation: true);
        });
    }

    // The AdventureScreen owns its single serialized engine exchange. It can
    // update an open panel using the same display-version guarded read.
    internal void ApplyAdventureNumericInventory(InventoryView inventory)
    {
        if (_adventureInventory && IsLoaded && !_busy && NumericDisplay.ShowNumbers)
            ApplyDisplayInventory(_inn, inventory);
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

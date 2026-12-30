using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class ScenarioBoard
{
    private bool _padScopeSelection, _padFilter;
    private PadButtonProfile? _boardPadProfile;
    private BoardPadPrompt? _backPrompt, _detailBackPrompt, _partyPrompt, _entryPrompt,
        _filterAcceptPrompt, _filterCancelPrompt;
    private readonly BoardPadGlyph _searchPadHint = new(PadAction.Search);
    private readonly BoardPadGlyph _scopePadHint = new(PadAction.Inspect);
    private readonly BoardPadGlyph _sortPadHint = new(PadAction.ToggleCamp);
    private PadFlyoutMenu? _padSortMenu;
    private bool _padSortActive;
    private FrameworkElement? _searchGlyph;
    private Grid? _scopeToolbar;
    private void UpdateBoardBackPrompts()
    {
        bool sortOpen = _padSortMenu?.IsOpen == true;
        bool overlay = _partyCheck.IsOpen || _filterOpen || sortOpen;
        _backPrompt?.SetProfile(_boardPadProfile);
        _detailBackPrompt?.SetProfile(_boardPadProfile);
        // Keep the layout fixed when a drawer or flyout temporarily changes the
        // meaning of A/B; the dimmed hints behind it are not active shortcuts.
        _backPrompt?.SetAvailable(!overlay && !(_compact && _readingCompact));
        _detailBackPrompt?.SetAvailable(!overlay);
        _entryPrompt?.SetAvailable(!overlay);
        _partyPrompt?.SetAvailable(!_filterOpen && !sortOpen);
        _sortPadHint.Opacity = _partyCheck.IsOpen || _filterOpen ? .28 : 1;
        _searchPadHint.Opacity = _scopePadHint.Opacity = overlay ? .28 : 1;
    }
    internal void SetPadProfile(PadButtonProfile? profile)
    {
        if (_boardPadProfile == profile) return;
        _boardPadProfile = profile;
        UpdateBoardBackPrompts();
        _partyPrompt?.SetProfile(profile);
        _entryPrompt?.SetProfile(profile);
        _filterAcceptPrompt?.SetProfile(profile);
        _filterCancelPrompt?.SetProfile(profile);
        _partyCheck.SetPadProfile(profile);
        _searchPadHint.Show(profile, Muted);
        _scopePadHint.Show(profile, Ink);
        _sortPadHint.Show(profile, Ink);
        double extra = profile is null ? 0 : _searchPadHint.Width + 4;
        if (_searchGlyph is not null) _searchGlyph.Margin = new Thickness(8 + extra, 0, 0, 0);
        _search.Padding = new Thickness(36 + extra, 4, 8, 4);
        if (_scopeToolbar is not null) ArrangeScopeToolbar(_scopeToolbar.ActualWidth);
    }
    private int _padScopeIndex;
    internal object PadScope => _padSortMenu?.IsOpen == true ? _sortMenu : _filterOpen ? _levelFlyout : _partyCheck.IsOpen ? _partyCheck :
        _compact && _readingCompact ? _detail : _entries;
    internal bool PadBusy => _starting || _importing || _loading || _searchPending || _utilityRecordBusy;
    internal bool PadPopupOpen => _filterOpen || _padSortMenu?.IsOpen == true || _markFlyout is not null;
    internal bool PadInitialFocus { get; set; }
    internal void ClearPadScope() { _padScopeSelection = false; _padFilter = false; }

    private void FocusPadList()
    {
        _padScopeSelection = false;
        if (PadNavigation.Focus(_entries)) PadInitialFocus = false;
    }

    private void TryInitialPadFocus()
    {
        if (!PadInitialFocus || PadBusy || _lifetime.IsCancellationRequested || !IsLoaded) return;
        RestoreBoardPadFocus();
    }

    private void RestoreBoardPadFocus()
    {
        _padScopeSelection = false;
        if (_compact && _readingCompact) PadNavigation.Focus(_entryAction);
        else FocusPadList();
    }

    private void QueueBoardPadFocus() => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
    {
        if (!_lifetime.IsCancellationRequested && !PadBusy && !_filterOpen && !_partyCheck.IsOpen)
            RestoreBoardPadFocus();
    });

    private Control ScopeControl(int index) => _scopeTabs.Visibility == Visibility.Visible
        ? _scopeTabs.Items[index] : _collection;

    private void HandlePadScope(PadAction action)
    {
        if (action is PadAction.Left or PadAction.Right)
        {
            _padScopeIndex = (_padScopeIndex + (action == PadAction.Left ? -1 : 1) + _scopeTabs.Items.Count) % _scopeTabs.Items.Count;
            // The compact ComboBox can show only one choice at a time.
            // Preview the scope immediately, rather than opening a native popup.
            if (_collection.Visibility == Visibility.Visible) SwitchScope(_padScopeIndex);
            PadNavigation.Focus(ScopeControl(_padScopeIndex));
        }
        else if (action == PadAction.Accept)
        {
            SwitchScope(_padScopeIndex);
            FocusPadList();
        }
        else if (action is PadAction.Down or PadAction.Inspect)
            FocusPadList();
    }

    private Control[] FilterControls() =>
        (_rangeLevel.IsChecked == true
            ? new Control[] { _anyLevel, _unsetLevel, _rangeLevel, _minimumLevel, _maximumLevel, _applyLevel }
            : new Control[] { _anyLevel, _unsetLevel, _rangeLevel, _applyLevel })
        .Where(PadNavigation.Available).ToArray();

    private void HandlePadFilter(PadAction action, XamlRoot root)
    {
        _padFilter = true;
        if (action == PadAction.Back) { _levelFlyout.Hide(); return; }
        if (action == PadAction.ToggleCamp) return;
        var controls = FilterControls();
        if (controls.Length == 0) return;
        var focus = FocusManager.GetFocusedElement(root) as DependencyObject;
        int index = Array.FindIndex(controls, c => PadNavigation.Within(focus, c));
        if (index < 0) { PadNavigation.Focus(controls[0]); return; }
        var control = controls[index];
        if (action is PadAction.Up or PadAction.Down)
            PadNavigation.Focus(controls[Math.Clamp(index + (action == PadAction.Up ? -1 : 1), 0, controls.Length - 1)]);
        else if (action == PadAction.Accept)
        {
            if (control is RadioButton radio)
            {
                radio.IsChecked = true;
                if (radio == _rangeLevel)
                    DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                        () => { if (_filterOpen) PadNavigation.Focus(_minimumLevel); });
            }
            else if (control == _applyLevel) ApplyLevelDraft();
            else if (control == _minimumLevel || control == _maximumLevel)
                PadNavigation.Focus(controls[Math.Min(index + 1, controls.Length - 1)]);
        }
        else if (action is PadAction.Left or PadAction.Right && control is TextBox entry)
        {
            // The blank value means no bound. Keep it reachable with the pad.
            uint.TryParse(entry.Text, out uint value);
            value = action == PadAction.Left ? value == 0 ? 0 : value - 1 :
                value == uint.MaxValue ? value : value + 1;
            entry.Text = value == 0 ? "" : value.ToString();
        }
    }

    private void ScrollScenario(PadAction action)
    {
        var reader = _compact && !_readingCompact ? EntriesScroll() : PadNavigation.FindReadingScroll(_detail);
        if (reader is null) return;
        bool up = action is PadAction.StickScrollUp or PadAction.ScrollUp;
        bool stick = action is PadAction.StickScrollUp or PadAction.StickScrollDown;
        double amount = stick ? Math.Max(24, reader.ViewportHeight * .14) : reader.ViewportHeight * .8;
        reader.ChangeView(null, Math.Clamp(reader.VerticalOffset + (up ? -amount : amount), 0, reader.ScrollableHeight), null, stick);
    }

    internal void HandlePad(PadAction action)
    {
        if (XamlRoot is not { } root || _lifetime.IsCancellationRequested) return;
        if (_padSortMenu?.IsOpen == true)
        {
            _padSortActive = true;
            if (action == PadAction.ToggleCamp) _sortMenu.Hide();
            else _padSortMenu.Handle(action);
            return;
        }
        if (_filterOpen) { HandlePadFilter(action, root); return; }
        if (_markFlyout is not null) { if (action == PadAction.Back) _markFlyout.Hide(); return; }
        if (action == PadAction.Back)
        {
            _padScopeSelection = false;
            _padBack?.Invoke();
            if (IsLoaded) QueueBoardPadFocus();
            return;
        }
        if (PadBusy) return;
        if (_partyCheck.IsOpen)
        {
            if (action == PadAction.Log) { TogglePartyCheck(false); RestoreBoardPadFocus(); }
            else if (action is PadAction.ScrollDown or PadAction.ScrollUp or PadAction.StickScrollDown or PadAction.StickScrollUp)
                _partyCheck.ScrollDetails(action is PadAction.ScrollDown or PadAction.StickScrollDown ? 1 : -1);
            else PadNavigation.Route(action, root, _partyCheck, PadNavigation.Candidates(_partyCheck));
            return;
        }
        if (action == PadAction.Search)
        {
            if (_compact && _readingCompact) return;
            if (PadNavigation.Within(FocusManager.GetFocusedElement(root) as DependencyObject, _search))
                FocusPadList();
            else { _padScopeSelection = false; PadNavigation.Focus(_search); }
            return;
        }
        if (PadNavigation.Editing(root))
        {
            // R3 or Down returns from the keyboard search field to the list.
            if (action == PadAction.Down) FocusPadList();
            return;
        }
        if (action == PadAction.Log)
        {
            _padScopeSelection = false;
            TogglePartyCheck(true);
            if (_partyCheck.IsOpen)
                DispatcherQueue.TryEnqueue(() => _partyCheck.FocusSelectedForPad());
            return;
        }
        if (action == PadAction.ToggleCamp && (!_compact || !_readingCompact))
        {
            _padScopeSelection = false;
            _padSortActive = true;
            _padSortMenu?.Show(_wideToolbar ? _sort : _compactSort);
            return;
        }
        if (action == PadAction.Inspect && !_padScopeSelection && (!_compact || !_readingCompact))
        {
            _padScopeSelection = true;
            _padScopeIndex = _scope;
            PadNavigation.Focus(ScopeControl(_padScopeIndex));
            return;
        }
        if (_padScopeSelection)
        {
            HandlePadScope(action);
            return;
        }
        if (action is PadAction.ScrollUp or PadAction.ScrollDown or PadAction.StickScrollUp or PadAction.StickScrollDown)
        {
            ScrollScenario(action);
            return;
        }
        if (_compact && _readingCompact)
        {
            if (action == PadAction.Accept) PadNavigation.Activate(_entryAction);
            return;
        }
        bool focused = PadNavigation.Focused(root, [_entries]) == _entries;
        if (PadInitialFocus || !focused)
        {
            PadInitialFocus = false;
            FocusPadList();
            // An initial A establishes list focus; it never starts a scenario.
            if (action is PadAction.Accept or PadAction.Up or PadAction.Down) return;
        }
        if (action is PadAction.Up or PadAction.Down)
            PadNavigation.MoveList(_entries, action == PadAction.Up ? -1 : 1);
        else if (action is PadAction.Previous or PadAction.Next)
        {
            var row = _entries.ContainerFromIndex(_entries.SelectedIndex) as FrameworkElement;
            int count = row is { ActualHeight: > 0 } && EntriesScroll() is { } scroll
                ? Math.Max(1, (int)(scroll.ViewportHeight / row.ActualHeight)) : 5;
            PadNavigation.MoveList(_entries, action == PadAction.Previous ? -count : count);
        }
        else if (action == PadAction.Left && _scope == 0 && _folder?.Parent is { } parent)
        {
            OpenFolder(parent, _folder);
            FocusPadList();
        }
        else if (action == PadAction.Accept)
        {
            bool folder = _shownEntry is ScenarioFolder;
            PadNavigation.Activate(_entryAction);
            if (folder) FocusPadList();
            else if (_compact && _readingCompact) QueueBoardPadFocus();
        }
        // Right and the edges of the list never move focus to unrelated controls.
    }
}

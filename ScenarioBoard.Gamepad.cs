using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace IWA;

internal sealed partial class ScenarioBoard
{
    internal object PadScope => _partyCheck.IsOpen ? _partyCheck : _compact && _readingCompact ? _detail : _entries;
    internal bool PadBusy => _starting || _importing || _loading || _searchPending;
    internal bool PadPopupOpen => _filterOpen || _markFlyout is not null;
    internal bool PadInitialFocus { get; set; }

    internal void HandlePad(PadAction action)
    {
        if (XamlRoot is not { } root || _lifetime.IsCancellationRequested || PadNavigation.Editing(root)) return;
        if (action == PadAction.Back) { _padBack?.Invoke(); return; }
        if (PadBusy || PadPopupOpen) return;
        if (PadInitialFocus)
        {
            PadInitialFocus = false;
            if (PadNavigation.Available(_entries))
            {
                PadNavigation.Focus(_entries);
                // An initial A can only establish the list position.
                if (action == PadAction.Accept) return;
            }
        }
        if (_partyCheck.IsOpen)
        {
            if (action is PadAction.ScrollDown or PadAction.ScrollUp)
                _partyCheck.ScrollDetails(action == PadAction.ScrollDown ? 1 : -1);
            else PadNavigation.Route(action, root, _partyCheck, PadNavigation.Candidates(_partyCheck));
            return;
        }
        var candidates = PadNavigation.Candidates(this);
        var focused = PadNavigation.Focused(root, candidates);
        if (focused == _entries)
        {
            if (action is PadAction.Previous or PadAction.Next)
            {
                // Approximate one visible page from the current row and actual viewport.
                var row = _entries.ContainerFromIndex(_entries.SelectedIndex) as FrameworkElement;
                int count = row is { ActualHeight: > 0 } && EntriesScroll() is { } scroll
                    ? Math.Max(1, (int)(scroll.ViewportHeight / row.ActualHeight)) : 5;
                PadNavigation.MoveList(_entries, action == PadAction.Previous ? -count : count);
                return;
            }
            if (action == PadAction.Right)
            {
                PadNavigation.Activate(_entries);
                return;
            }
        }
        if (action == PadAction.Left && !_compact &&
            (focused == _entryAction || focused == _partyCheckButton || PadNavigation.Within(focused, _detail)))
        {
            PadNavigation.Focus(_entries);
            return;
        }
        if (action is PadAction.ScrollUp or PadAction.ScrollDown)
        {
            if (PadNavigation.FindReadingScroll(_detail) is { } reader)
                PadNavigation.Scroll(reader, action == PadAction.ScrollUp ? -1 : 1);
            return;
        }
        PadNavigation.Route(action, root, this, candidates, preferred: _compact && _readingCompact ? null : _entries);
    }
}

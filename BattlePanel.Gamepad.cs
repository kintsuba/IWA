using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace IWA;

internal sealed partial class BattlePanel
{
    internal object PadState => (_view, _pendingCard, _confirmEscape, _member, SelectionLocked);

    private bool _padDispatch;
    private FocusState ActionFocus => _padDispatch ? FocusState.Keyboard : FocusState.Programmatic;

    internal void HandlePad(PadAction action)
    {
        _padDispatch = true;
        try { HandlePadCore(action); }
        finally { _padDispatch = false; }
    }

    private void HandlePadCore(PadAction action)
    {
        if (!Ready || SelectionLocked || !_content.IsEnabled || XamlRoot is not { } root) return;
        var focused = FocusManager.GetFocusedElement(root) as DependencyObject;
        bool handFocused = PadNavigation.Within(focused, _hand);
        if (action == PadAction.Back)
        {
            if (TryCancelTarget()) return;
            if (handFocused && _memberCards.GetValueOrDefault(_member)?.Element is Button member)
                PadNavigation.Focus(member);
            return; // Never translate B into Escape().
        }

        Control[] candidates;
        if (_confirmEscape)
            candidates = new[] { _cancel, _escape }.Where(PadNavigation.Available).ToArray();
        else if (_pendingCard is not null)
            candidates = Buttons(_enemyCards).Concat(AllyButtons()).Append(_cancel)
                .Where(PadNavigation.Available).Cast<Control>().ToArray();
        else
            candidates = PadNavigation.Candidates(this);

        if (action == PadAction.Inspect)
        {
            if (!_confirmEscape && _pendingCard is null) DetailInspector.TryInspect(focused);
            return;
        }
        if (action is PadAction.Previous or PadAction.Next)
        {
            if (_pendingCard is not null || _confirmEscape || !handFocused) return;
            var slots = _memberCards.Keys.Where(slot => Hand(slot).Length > 0 &&
                Members.ElementAtOrDefault(slot)?["active"]?.GetValue<bool>() != false).Order().ToArray();
            int index = Array.IndexOf(slots, _member);
            int next = index + (action == PadAction.Previous ? -1 : 1);
            if (index >= 0 && next >= 0 && next < slots.Length) OpenHand(slots[next]);
            return;
        }
        if (handFocused && action is PadAction.Left or PadAction.Right && _pendingCard is null && !_confirmEscape)
            candidates = _handCards.Values.Select(card => card.Element).OfType<Control>().Where(PadNavigation.Available).ToArray();
        Control? preferred = _confirmEscape ? _cancel : _pendingCard is not null
            ? candidates.FirstOrDefault() : _memberCards.GetValueOrDefault(_member)?.Element as Control;
        PadNavigation.Route(action, root, this, candidates, preferred: preferred);
    }
}

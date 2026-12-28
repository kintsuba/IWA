using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace IWA;

internal sealed partial class PartyFormationScreen
{
    internal object PadScope => (this, _busy);
    private Control? SelectedEnlistButton() =>
        PadNavigation.Candidates(_roster.SelectedItem as FrameworkElement).FirstOrDefault();

    internal void HandlePad(PadAction action)
    {
        if (_busy || XamlRoot is not { } root || PadNavigation.Editing(root)) return;
        if (action == PadAction.Back) { PadNavigation.Activate(_back); return; }
        if (action == PadAction.Inspect)
        {
            DetailInspector.TryInspect(FocusManager.GetFocusedElement(root) as DependencyObject);
            return;
        }
        if (action is PadAction.ScrollUp or PadAction.ScrollDown)
        {
            if (_traits is { } traits) PadNavigation.Scroll(traits, action == PadAction.ScrollUp ? -1 : 1);
            return;
        }
        var candidates = PadNavigation.Candidates(this);
        if (SelectedEnlistButton() is { } enlist)
            candidates = new[] { enlist }.Concat(candidates).Distinct().ToArray();
        var focused = PadNavigation.Focused(root, candidates);
        if (focused == _roster && action == PadAction.Right)
        { if (SelectedEnlistButton() is { } button) PadNavigation.Focus(button); return; }
        if (focused == SelectedEnlistButton() && action == PadAction.Left)
        { PadNavigation.Focus(_roster); return; }
        PadNavigation.Route(action, root, this, candidates, preferred: _roster.Items.Count > 0 ? _roster : null);
    }
}

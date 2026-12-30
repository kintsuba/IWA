using CommunityToolkit.WinUI;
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
        if (action == PadAction.Back) { if(_compact&&_reading)_closeProfile?.Invoke();else PadNavigation.Activate(_back); return; }
        if (action == PadAction.Inspect)
        {
            var focus=FocusManager.GetFocusedElement(root) as DependencyObject;
            if(_compact&&_reading)return;
            if(_compact&&PadNavigation.Within(focus,_roster)){_openProfile?.Invoke();return;}
            DetailInspector.TryInspect(focus);
            return;
        }
        if (action is PadAction.ScrollUp or PadAction.ScrollDown)
        {
            int direction = action == PadAction.ScrollUp ? -1 : 1;
            if (!_compact || _reading) PadNavigation.Scroll(_detailScroll, direction);
            else if (_waitingScroll is { } outer && (direction < 0 && outer.VerticalOffset > 0 ||
                direction > 0 && outer.VerticalOffset < outer.ScrollableHeight))
                PadNavigation.Scroll(outer, direction);
            else if (_roster.FindDescendant<ScrollViewer>() is { } rosterScroll) PadNavigation.Scroll(rosterScroll, direction);
            return;
        }
        var candidates = PadNavigation.Candidates(this);
        if (SelectedEnlistButton() is { } enlist)
            candidates = new[] { enlist }.Concat(candidates).Distinct().ToArray();
        var focused = PadNavigation.Focused(root, candidates);
        if (focused == _roster && action is PadAction.Right or PadAction.Accept)
        { if (SelectedEnlistButton() is { IsEnabled:true } button) PadNavigation.Focus(button);return; }
        if (focused == SelectedEnlistButton() && action == PadAction.Left)
        { PadNavigation.Focus(_roster); return; }
        PadNavigation.Route(action, root, this, candidates, preferred: _roster.Items.Count > 0 ? _roster : null);
    }
}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace IWA;

internal sealed partial class InventoryScreen
{
    internal bool PadDetailOpen => _detail is not null || _disposalPadMenu?.IsOpen == true;
    internal object PadScope => (this, _detail, _disposalPadMenu, _busy, _member, _kind, _showPocket, _showStorage, _batch.Count > 0);

    internal void HandlePad(PadAction action)
    {
        if (_busy || _press is not null || XamlRoot is not { } root || PadNavigation.Editing(root)) return;
        if (_disposalPadMenu?.Handle(action) == true) return;
        if (_detail is { Content: FrameworkElement body })
        {
            if (action == PadAction.Back) { DismissDetail(); return; }
            if (action is PadAction.ScrollUp or PadAction.ScrollDown)
            {
                if (PadNavigation.FindReadingScroll(body) is { } scroll)
                    PadNavigation.Scroll(scroll, action == PadAction.ScrollUp ? -1 : 1);
                return;
            }
            PadNavigation.Route(action, root, body, PadNavigation.Candidates(body));
            return;
        }
        if (action == PadAction.Back)
        {
            if (_batch.Count > 0) ClearBatchSelection();
            else PadNavigation.Activate(_back);
            return;
        }
        if (action is PadAction.Previous or PadAction.Next)
        {
            int next = _member + (action == PadAction.Previous ? -1 : 1);
            if (next >= 0 && next < _memberSelectors.Count)
            {
                SelectMember(next);
                PadNavigation.Focus(_memberSelectors[next].Button);
            }
            return;
        }
        var candidates = PadNavigation.Candidates(this);
        var focused = PadNavigation.Focused(root, candidates);
        if (action == PadAction.Inspect)
        {
            if (focused is Button { Content: CardFace } card) PadNavigation.Activate(card);
            else DetailInspector.TryInspect(FocusManager.GetFocusedElement(root) as DependencyObject);
            return;
        }
        PadNavigation.Route(action, root, this, candidates);
    }
}

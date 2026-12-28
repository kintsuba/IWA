using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace IWA;

// One explicit existing flyout scope. All items share their original native
// click callbacks. Execute a pad action only after the flyout has closed.
internal sealed class PadFlyoutMenu
{
    private readonly MenuFlyout _menu;
    private readonly FrameworkElement _anchor;
    private readonly Action _changed;
    private readonly Dictionary<MenuFlyoutItem, Action> _actions = [];
    private Action? _pending;
    internal bool IsOpen { get; private set; }
    internal PadFlyoutMenu(MenuFlyout menu, FrameworkElement anchor, Action changed)
    {
        _menu = menu; _anchor = anchor; _changed = changed;
        _menu.Opened += (_, _) => { IsOpen = true; _changed(); };
        _menu.Closed += (_, _) =>
        {
            IsOpen = false;
            _changed();
            var action = _pending; _pending = null;
            if (action is not null)
                _anchor.DispatcherQueue.TryEnqueue(() => { if (_anchor.IsLoaded) action(); });
        };
    }
    internal void Bind(MenuFlyoutItem item, Action action)
    {
        _actions.Add(item, action);
        item.Click += (_, _) => action();
        item.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(PadModalScope.SuppressNativePadKey), true);
        item.AddHandler(UIElement.PreviewKeyUpEvent, new KeyEventHandler(PadModalScope.SuppressNativePadKey), true);
    }
    internal void Show() => Show(_anchor);
    internal void Show(FrameworkElement anchor)
    {
        if (!IsOpen && anchor.IsLoaded) _menu.ShowAt(anchor);
    }
    internal bool Handle(PadAction action)
    {
        if (!IsOpen) return false;
        if (action is PadAction.Back or PadAction.Log) { _menu.Hide(); return true; }
        var items = _menu.Items.OfType<MenuFlyoutItem>().Where(i => i.IsEnabled && _actions.ContainsKey(i)).ToArray();
        if (items.Length == 0) return true;
        int index = Array.FindIndex(items, item => item.FocusState != FocusState.Unfocused);
        if (action is PadAction.Up or PadAction.Down)
        {
            int delta = action == PadAction.Up ? -1 : 1;
            items[index < 0 ? (delta > 0 ? 0 : items.Length - 1) : Math.Clamp(index + delta, 0, items.Length - 1)].Focus(FocusState.Keyboard);
        }
        else if (action == PadAction.Accept)
        {
            if (index < 0) items[0].Focus(FocusState.Keyboard);
            else { _pending = _actions[items[index]]; _menu.Hide(); }
        }
        return true;
    }
}

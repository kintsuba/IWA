using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace IWA;

internal sealed partial class AdventureScreen
{
    internal InventoryScreen? PadInventory => _panel.Visibility == Visibility.Visible ? _panel.Children.OfType<InventoryScreen>().FirstOrDefault() : null;
    internal object PadScope => (this, _inspectView, _busy, _camping, _waitingForScenario,
        _menuPlayback, _panel.Visibility, _overlayOpen, _log.PadOpen, _battle.PadState, PadInventory?.PadScope);

    internal void HandlePad(PadAction action)
    {
        if (XamlRoot is not { } root || _closing is not null || PadNavigation.Editing(root)) return;
        if (_menuPlayback is not null)
        {
            if (action is PadAction.Accept or PadAction.Back) _menuPlayback.Cancel();
            return;
        }
        if (_log.HandlePad(action)) return;
        if (_overlayOpen) return;
        if (_panel.Visibility == Visibility.Visible)
        {
            if (_busy) return;
            if (PadInventory is { } inventory) { inventory.HandlePad(action); return; }
            if (action == PadAction.Back) ClosePanel();
            else PadNavigation.Route(action, root, _panel, PadNavigation.Candidates(_panel));
            return;
        }
        if (_busy) return;
        if (_disconnected)
        {
            PadNavigation.Route(action, root, this, PadNavigation.Candidates(_leave), preferred: _leave);
            return;
        }
        if (_waitingForScenario)
        {
            if (_effectBoosterRequiresClick && action == PadAction.Accept && _effectBoosterContinue.IsEnabled)
                AcknowledgeEffectBoosterFrame(userClick: true);
            return;
        }
        if (action == PadAction.Log)
        {
            // WGI calls this only for the foreground HWND; reuse the log's
            // existing asynchronous overlay and native close/restore path.
            _ = WithOverlayAsync(() => _log.ShowAsync(this, _dialog));
            return;
        }
        if (_choices.Children.Count != 0 && _dialog.Visibility == Visibility.Visible)
        {
            var choices = PadNavigation.Candidates(_choices);
            if (action is PadAction.ScrollUp or PadAction.ScrollDown)
                PadNavigation.Scroll(_messageScroll, action == PadAction.ScrollUp ? -1 : 1);
            else if (action == PadAction.Accept && _advanceMessage is { } advance && choices.Length == 1)
                advance();
            else if (PadNavigation.Focused(root, choices) is null && action is PadAction.Up or PadAction.Left)
                PadNavigation.Restore(choices, null, choices.LastOrDefault());
            else PadNavigation.Route(action, root, _choices, choices);
            return; // Never route selection inputs into a battle behind dialogue.
        }
        if (_battle.Visibility == Visibility.Visible)
        {
            _battle.HandlePad(action);
            return;
        }
        if (action == PadAction.ToggleCamp)
        {
            if (CanSwitchCamp(!_camping)) RunCamp(!_camping);
            return;
        }
        if (action == PadAction.Back)
        {
            if (_camping && CanSwitchCamp(false)) RunCamp(false);
            else if (CanUseSkinBackground) RunInput(new System.Text.Json.Nodes.JsonObject { ["command"] = "skin_background" });
            return;
        }
        if (action == PadAction.Inspect)
        {
            DetailInspector.TryInspect(FocusManager.GetFocusedElement(root) as DependencyObject);
            return;
        }
        PadNavigation.Route(action, root, this, PadNavigation.Candidates(this),
            preferred: _camping ? PadNavigation.Candidates(_campCards).FirstOrDefault() : null);
    }
}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private Button _modeSettingsButton = null!;
    internal void SetPadProfile(PadButtonProfile? profile) => _battle.SetPadProfile(profile);

    internal InventoryScreen? PadInventory => _panel.Visibility == Visibility.Visible ? _panel.Children.OfType<InventoryScreen>().FirstOrDefault() : null;
    internal object PadScope => (this, _inspectView, _busy, _camping, _waitingForScenario,
        _menuPlayback, _fieldTarget, _panel.Visibility, _overlayOpen, _log.PadOpen, _battle.PadState, PadInventory?.PadScope);

    internal void HandlePad(PadAction action)
    {
        if (XamlRoot is not { } root || _closing is not null || PadNavigation.Editing(root)) return;
        if (_returnPlaying)
        {
            if (action == PadAction.Accept) AcknowledgeReturn();
            return;
        }
        if (_menuPlayback is not null)
        {
            if (action is PadAction.Accept or PadAction.Back) _menuPlayback.Cancel();
            return;
        }
        if (_log.HandlePad(action)) return;
        if (_overlayOpen) return;
        if (action == PadAction.Menu)
        {
            PadNavigation.Activate(_modeSettingsButton);
            return;
        }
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
        if (_fieldTarget is not null)
        {
            if (action == PadAction.Back) CancelFieldTarget();
            else PadNavigation.Route(action, root, this, FieldTargetCandidates());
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
            if (_canAcceptDefeat)
            {
                // The alternative to accepting defeat lives in the bottom bar.
                if (action == PadAction.Back) PadNavigation.Activate(_leave);
                else if (action is PadAction.Down or PadAction.Right) PadNavigation.Focus(_leave);
                else if (action is PadAction.Up or PadAction.Left) PadNavigation.Restore(choices, null);
                else PadNavigation.Route(action, root, this, [.. choices, _leave], preferred: _leave);
                return;
            }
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
        var candidates = PadNavigation.Candidates(this);
        if (RoutePartyRow(action, root, candidates)) return;
        PadNavigation.Route(action, root, this, candidates,
            preferred: _camping ? PadNavigation.Candidates(_campCards).FirstOrDefault() : null);
    }

    private bool RoutePartyRow(PadAction action, XamlRoot root, Control[] candidates)
    {
        if (!_partyVisible || action is not (PadAction.Up or PadAction.Down or PadAction.Left or PadAction.Right))
            return false;
        var members = _party.MemberButtons.Where(PadNavigation.Available).Cast<Control>().ToArray();
        if (members.Length == 0 || PadNavigation.Focused(root, candidates) is not { } focused ||
            PadNavigation.Bounds(focused, this) is not { } origin) return false;
        var menus = candidates.Where(c => PadNavigation.Within(c, _areaRows) ||
            PadNavigation.Within(c, _positionedCards) || PadNavigation.Within(c, _frontCards) ||
            PadNavigation.Within(c, _campCards)).ToArray();
        var footer = PadNavigation.Candidates(_footer);

        Control? Nearest(IEnumerable<Control> controls) =>
            controls.Select(c => (Control: c, Bounds: PadNavigation.Bounds(c, this)))
                .Where(c => c.Bounds is not null)
                .OrderBy(c => Math.Abs(c.Bounds!.Value.CenterX - origin.CenterX))
                .FirstOrDefault().Control;

        if (action == PadAction.Down && menus.Contains(focused))
        {
            // Respect additional menu rows first, but never skip the visible
            // party row to reach the status bar from the last menu row.
            var member = Nearest(members);
            var partyBounds = member is null ? null : PadNavigation.Bounds(member, this);
            var nextMenu = menus.Where(c => c != focused)
                .Select(c => (Control: c, Bounds: PadNavigation.Bounds(c, this)))
                .Where(c => c.Bounds is { } b && (partyBounds is null || b.CenterY < partyBounds.Value.CenterY))
                .Select(c => (c.Control, Score: PadSpatial.Score(origin, c.Bounds!.Value, action)))
                .Where(c => c.Score.HasValue).OrderBy(c => c.Score!.Value.Band)
                .ThenBy(c => c.Score!.Value.Distance).FirstOrDefault().Control;
            if (nextMenu is not null) return PadNavigation.Focus(nextMenu);
            return member is not null && PadNavigation.Focus(member);
        }
        if (action == PadAction.Up && footer.Contains(focused))
            return Nearest(members) is { } member && PadNavigation.Focus(member);
        if (!members.Contains(focused)) return false;
        if (action is PadAction.Left or PadAction.Right)
            return PadNavigation.Route(action, root, this, members);
        if (action == PadAction.Down)
            return footer.Length == 0 || PadNavigation.Route(action, root, this, [focused, .. footer]);
        if (action == PadAction.Up && menus.Length != 0)
        {
            // Positioned cards can sit outside the usual row. Prefer an actual
            // upward candidate; fall back to the closest menu if none is above.
            var target = menus.Select(c => (Control: c, Bounds: PadNavigation.Bounds(c, this)))
                .Where(c => c.Bounds is not null)
                .Select(c => (c.Control, Score: PadSpatial.Score(origin, c.Bounds!.Value, action)))
                .Where(c => c.Score.HasValue).OrderBy(c => c.Score!.Value.Band)
                .ThenBy(c => c.Score!.Value.Distance).FirstOrDefault().Control ?? Nearest(menus);
            return target is not null && PadNavigation.Focus(target);
        }
        return false;
    }
}

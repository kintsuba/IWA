using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace IWA;

internal sealed partial class MainWindow
{
    private Action? _padPickerBack;
    private Button? _padPickerEnter;
    private bool _padUsed;
    private PadButtonProfile _padProfile = PadButtonProfile.Standard;
    private Func<bool>? _padPickerSelecting;
    private Dictionary<PadAction, Button> _padPickerShortcuts = [];
    private PadPrompt[] _padPickerPrompts = [];
    private PadPrompt? _padPickerSettings;
    private PadFlyoutMenu? _padInnMenu;

    private void UpdatePickerPrompts()
    {
        var profile = _padUsed && _screenHost.Child == _pickerScreen &&
            _padPickerSelecting?.Invoke() == true ? _padProfile : null;
        foreach (var prompt in _padPickerPrompts) prompt.SetProfile(profile);
        if (_screenHost.Child is ScenarioBoard board)
        {
            var boardProfile = _padUsed ? _padProfile : null;
            board.SetPadProfile(boardProfile);
            _padPickerSettings?.SetProfile(boardProfile);
        }
        else _padPickerSettings?.SetProfile(profile);
        if (_screenHost.Child is InformantScreen informant) informant.SetPadProfile(_padUsed ? _padProfile : null);
        if (_screenHost.Child is AdventureScreen adventure)
            adventure.SetPadProfile(_padUsed ? _padProfile : null);
    }

    private void SetPadMode(PadButtonProfile? profile = null)
    {
        profile ??= _padProfile;
        if (_padUsed && _padProfile == profile) return;
        _padUsed = true;
        _padProfile = profile;
        UpdatePickerPrompts();
    }

    private void ClearPadMode()
    {
        if (!_padUsed) return;
        _padUsed = false;
        if (_screenHost.Child is ScenarioBoard board) board.ClearPadScope();
        UpdatePickerPrompts();
    }
    private object? _lastPadScope;
    private bool _lastPadBlocked;
    private bool _lastPadCamp;
    private readonly Dictionary<Type, string> _padFocus = [];

    private void PadDiagnostic(string message)
    {
        System.Diagnostics.Trace.WriteLine(message);
#if !REIWA_DISTRIBUTION
        if (Environment.GetEnvironmentVariable("IWA_PAD_RUNTIME_LOG") is { Length: > 0 } path &&
            Environment.GetEnvironmentVariable("IWA_INN_DIRECTORY") is { Length: > 0 })
        {
            try { File.AppendAllText(path, $"[{DateTimeOffset.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}"); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
#endif
    }

#if !REIWA_DISTRIBUTION
    private string PadFocusedName()
    {
        if (_layout.XamlRoot is not { } root || FocusManager.GetFocusedElement(root) is not DependencyObject element) return "(none)";
        string name = Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(element);
        if (string.IsNullOrEmpty(name) && element is ContentControl { Content: string label }) name = label;
        return $"{name} [{Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(element)}]";
    }
#endif

    private void RestoreInnPadFocus(InnScreen inn)
    {
        if (!_padUsed || !ReferenceEquals(_screenHost.Child, inn)) return;
        PadNavigation.Restore(PadNavigation.Candidates(inn, inn.BottomBar), RememberedPadFocus(inn), inn.FirstMenuButton);
    }
    private string? RememberedPadFocus(FrameworkElement screen) =>
        _padFocus.GetValueOrDefault(screen.GetType());

    private void RememberPadFocus()
    {
        if (!_padUsed || _screenHost.Child is not FrameworkElement screen) return;
        if (PadNavigation.FocusedKey(_layout.XamlRoot, screen, _statusHost.Child as FrameworkElement) is { Length: > 0 } key)
            _padFocus[screen.GetType()] = key;
    }

    private void ObserveGamepad(PadFrame frame)
    {
        if (frame.Connected == 0) ClearPadMode();
        var screen = _screenHost.Child as FrameworkElement;
        var scope = _inspector.PadScope ?? (screen as ScenarioBoard)?.PadScope ?? (screen as AdventureScreen)?.PadScope ?? (screen as InventoryScreen)?.PadScope ?? (screen as PartyFormationScreen)?.PadScope ?? screen;
        bool blocked = _busy || _openingFormation || !_screenHost.IsHitTestVisible || _settingsOpen ||
            screen is TitleScreen { LastInnLoading.Visibility: Visibility.Visible } || screen is ScenarioBoard { PadBusy: true };
        if (frame.Active && _layout.XamlRoot is { } root)
            blocked |= PadNavigation.Editing(root) ||
                VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Any(popup => popup.IsOpen);
        bool camping = screen is InnScreen { IsCamping: true };
        if (!Equals(scope, _lastPadScope) || blocked != _lastPadBlocked || camping != _lastPadCamp)
        {
            _lastPadScope = scope; _lastPadBlocked = blocked; _lastPadCamp = camping;
            _gamepad?.BlockHeld();
            // A sample received during the transition is not a new decision.
            if (frame.Action is not null) return;
        }
        if (!frame.Active || frame.Action is not { } action) return;
        SetPadMode(frame.Profile ?? PadButtonProfile.Standard);
#if !REIWA_DISTRIBUTION
        PadDiagnostic($"Action {action} before: {Title} / {PadFocusedName()}");
#endif
        RouteGamepad(action);
#if !REIWA_DISTRIBUTION
        DispatcherQueue.TryEnqueue(() => PadDiagnostic($"Action {action} after: {Title} / {PadFocusedName()}"));
#endif
    }

    private void RouteGamepad(PadAction action)
    {
        if (_layout.XamlRoot is not { } root || _screenHost.Child is not FrameworkElement screen) return;
        SetPadMode();
        if (PadModalScope.Dispatch(root, action)) return;
        if (screen == _pickerScreen && _padInnMenu?.Handle(action) == true) return;
        if (screen is InnScreen innMenu && innMenu.PadOperationMenu?.Handle(action) == true) return;
        if (screen is InventoryScreen { PadDetailOpen: true } detailInventory)
        { detailInventory.HandlePad(action); return; }
        if (screen is AdventureScreen { PadInventory: { PadDetailOpen: true } adventureInventory })
        { adventureInventory.HandlePad(action); return; }
        // Native dropdowns, other flyouts and file pickers are not yet pad scopes.
        // Never execute an action on the screen behind a popup.
        if (VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Any(popup => popup.IsOpen))
        {
            if (screen is ScenarioBoard { PadPopupOpen: true } boardPopup)
                boardPopup.HandlePad(action);
            return;
        }
        if (_inspector.HandlePad(action)) return;
        if (_busy || _openingFormation || !_screenHost.IsHitTestVisible || _settingsOpen) return;
        if (screen is ScenarioBoard boardEditing && PadNavigation.Editing(root))
        { boardEditing.HandlePad(action); return; }
        // Informant search deliberately focuses its text fields from pad shortcuts.
        // Allow explicit navigation out of them without activating a control behind a popup.
        if (screen is InformantScreen informantEditing && PadNavigation.Editing(root))
        {
            if (action is PadAction.Back or PadAction.ToggleCamp or PadAction.Search or PadAction.Previous or PadAction.Next or PadAction.Left or PadAction.Right or PadAction.Up or PadAction.Down)
                informantEditing.HandlePad(action);
            return;
        }
        if (PadNavigation.Editing(root))
        {
            if (screen == _pickerScreen && _padPickerSelecting?.Invoke() == false && action == PadAction.Back && string.IsNullOrEmpty(_innName.Text))
            { _padPickerBack?.Invoke(); _gamepad.BlockHeld(); }
            return;
        }
        if (screen is TitleScreen { LastInnLoading.Visibility: Visibility.Visible }) return;
        if (screen is AdventureScreen adventure)
        {
            adventure.HandlePad(action);
            return;
        }
        if (screen is ScenarioBoard board)
        {
            if (action == PadAction.Menu && !board.PadBusy) _ = ShowSettingsAsync();
            else board.HandlePad(action);
            return;
        }
        if (screen is InformantScreen informant) { if (action == PadAction.Menu) _ = ShowSettingsAsync(); else informant.HandlePad(action); return; }
        if (screen is InventoryScreen inventory) { if (action == PadAction.Menu) _ = ShowSettingsAsync(); else inventory.HandlePad(action); return; }
        if (screen is PartyFormationScreen formation) { if (action == PadAction.Menu) _ = ShowSettingsAsync(); else formation.HandlePad(action); return; }
        // Screens requiring text editing or OS dialogs retain their existing controls.
        if (screen is not (TitleScreen or InnScreen) && screen != _pickerScreen) return;
        var candidates = PadNavigation.Candidates(screen, _statusHost.Child as FrameworkElement);
        var focused = PadNavigation.Focused(root, candidates);
        if (screen is InnScreen inn)
        {
            if (inn.HandlePadDirection(action, focused))
            { RememberPadFocus(); return; }
            if (action == PadAction.ToggleCamp || action == PadAction.Back && inn.IsCamping)
            {
                inn.ToggleCamp(action == PadAction.Back ? false : null);
                _gamepad.BlockHeld();
                if (focused is null || !PadNavigation.Available(focused))
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (_screenHost.Child == inn)
                            PadNavigation.Restore(PadNavigation.Candidates(inn, inn.BottomBar), null, inn.FirstMenuButton);
                    });
                return;
            }
            if (action == PadAction.Inspect)
            {
                if (focused is not null && DetailInspector.TryInspect(focused))
                    _gamepad.BlockHeld();
                return;
            }
        }
        if (screen == _pickerScreen)
        {
            if (action == PadAction.Back) { _padPickerBack?.Invoke(); _gamepad.BlockHeld(); return; }
            if (_padPickerSelecting?.Invoke() == true && action == PadAction.Accept && focused is null && _padPickerEnter is { } directEnter)
            { if (PadNavigation.Activate(directEnter)) return; }
            if (_padPickerSelecting?.Invoke() == true && _padPickerShortcuts.TryGetValue(action, out var shortcut))
            { PadNavigation.Activate(shortcut); _gamepad.BlockHeld(); return; }
            if (focused == _innList && action == PadAction.Right && _padPickerEnter is { } enter)
            { PadNavigation.Focus(enter); return; }
            if (focused == _padPickerEnter && action == PadAction.Left)
            { PadNavigation.Focus(_innList); return; }
        }
        if (action == PadAction.Menu)
        {
            _ = ShowSettingsAsync();
            return;
        }
        PadNavigation.Route(action, root, _layout, candidates, RememberedPadFocus(screen),
            screen == _pickerScreen && _innList.Items.Count > 0 ? _innList : (screen as InnScreen)?.FirstMenuButton);
        RememberPadFocus();
    }

#if !REIWA_DISTRIBUTION
    // Opt-in, local development fixture only. Requires an explicitly isolated
    // inn directory and accepts only enumerated pad actions, never commands.
    private void StartPadTestDriver()
    {
        if (Environment.GetEnvironmentVariable("IWA_PAD_TEST_INPUT") is not { Length: > 0 } path ||
            Environment.GetEnvironmentVariable("IWA_INN_DIRECTORY") is not { Length: > 0 }) return;
        path = Path.GetFullPath(path);
        int processed = 0;
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(100);
        timer.IsRepeating = true;
        timer.Tick += (_, _) =>
        {
            try
            {
                if (!File.Exists(path)) return;
                var lines = File.ReadAllLines(path);
                if (processed >= lines.Length) return;
                var line = lines[processed++].Trim();
                if (line == "profile:sony") SetPadMode(PadButtonProfile.FromLabels("Cross","Circle","Square","Triangle","Share","Options"));
                else if (line == "profile:xbox") SetPadMode(PadButtonProfile.Standard);
                else if (line == "profile:nintendo") SetPadMode(PadButtonProfile.FromLabels("LetterB","LetterA","LetterY","LetterX","Minus","Plus"));
                else if (line == "profile:mouse") ClearPadMode();
                else if (Enum.TryParse<PadAction>(line, out var action) && Enum.IsDefined(action)) RouteGamepad(action);
            }
            catch (IOException) { }
        };
        timer.Start();
        Closed += (_, _) => timer.Stop();
    }
#endif
}

using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;

namespace IWA;

internal sealed partial class MainWindow
{
    private string? _operationInnPath;
    private bool HasOperationInn => _operationInnPath is not null && SelectedInn?.Path == _operationInnPath &&
        _screenHost.Child is not TitleScreen && _screenHost.Child != _pickerScreen;

    private void TrackOperationInn(string? path)
    {
        if (StringComparer.OrdinalIgnoreCase.Equals(_operationInnPath, path)) return;
        _operationInnPath = path;
        NumericDisplay.ResetOperation();
    }

    private void OperationModeChanged()
    {
        // Any previously open detail may have captured hidden information or
        // an editable action. Close it synchronously before rendering again.
        _inspector?.Close(restoreFocus: false);
        if (_settingsOpen || _busy || !NumericDisplay.ShowNumbers) return;
        DispatcherQueue.TryEnqueue(async () => await RefreshInnOperationRecordAsync());
    }

    private async Task RefreshInnOperationRecordAsync()
    {
        if (_busy || _settingsOpen || !HasOperationInn || !NumericDisplay.ShowNumbers ||
            _screenHost.Child is not InnScreen screen || SelectedInn is not { } inn) return;
        long version = NumericDisplay.ModeVersion;
        _busy = true;
        try
        {
            var updated = await EngineClient.GetAsync(inn.Path, EditIdFor(inn.Path));
            if (version != NumericDisplay.ModeVersion || _screenHost.Child != screen || SelectedInn?.Path != inn.Path)
                return;
            ReplaceInn(inn, updated, _partyList.SelectedIndex);
            screen.RefreshInspectorRecord(updated);
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceWarning("Mode data refresh: {0}", error.Message);
        }
        finally { _busy = false; UpdateControls(); }
    }

    private bool CanToggleUtilityFromInn => HasOperationInn && !_busy && !_settingsOpen &&
        _screenHost.Child is not AdventureScreen && (_screenHost.Child is not InventoryScreen inventory || inventory.CanToggleUtilityOperation) && SelectedInn is { View.HasCheckpoint: false };

    private void ToggleUtilityFromInn()
    {
        if (!CanToggleUtilityFromInn || NumericDisplay.Debug) return;
        NumericDisplay.ToggleUtility();
        ShowNotice(NumericDisplay.UtilityEnabled ? "ユーティリティモードを有効にしました。" :
            "ユーティリティモードを解除しました。", InfoBarSeverity.Informational);
    }

    private void ToggleDebugFromMenu()
    {
        if (!HasOperationInn || _busy || _settingsOpen) return;
        NumericDisplay.SetDebug(!NumericDisplay.Debug);
        ShowNotice(NumericDisplay.Debug ? "デバッグモードを有効にしました。" :
            "デバッグモードを解除しました。", InfoBarSeverity.Informational);
    }

    private static bool IsKeyDown(VirtualKey key) =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(key) & CoreVirtualKeyStates.Down) != 0;

    private void OnOperationShortcut(object sender, KeyRoutedEventArgs args)
    {
        if (args.Handled || args.Key != VirtualKey.D ||
            !(IsKeyDown(VirtualKey.Control) || IsKeyDown(VirtualKey.LeftControl) || IsKeyDown(VirtualKey.RightControl)) ||
            IsKeyDown(VirtualKey.Menu) || IsKeyDown(VirtualKey.LeftWindows) || IsKeyDown(VirtualKey.RightWindows) ||
            _layout.XamlRoot is not { } root || PadNavigation.Editing(root) ||
            VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Any(p => p.IsOpen)) return;
        bool debug = IsKeyDown(VirtualKey.Shift);
        if (_screenHost.Child is AdventureScreen scene) scene.CancelControlAdvanceForShortcut();
        // Consume the chord even when utility is unavailable, preventing
        // fast-forward or an accidental repeated toggle.
        if (!HasOperationInn) return;
        args.Handled = true;
        if (args.KeyStatus.WasKeyDown || _settingsOpen) return;
        if (debug) ToggleDebugFromMenu();
        else if (_screenHost.Child is AdventureScreen adventure) adventure.ToggleSceneUtility();
        else ToggleUtilityFromInn();
    }
}

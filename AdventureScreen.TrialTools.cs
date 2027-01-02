using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinUIEx;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private WindowEx? _toolWindow;
    private FrameworkElement? _dockedTools;
    private DebugCheckpointDialogs.Choice? _returnPoint;
    private Action? _updateTools;
    private long _traceEpoch;

    private Border WithDebugTools(Border status, Window owner)
    {
        if (_engine.DebugEnvironmentId is null) return status;
        _dockedTools = CreateTools(owner, false);
        return new Border { Child = new StackPanel { Children = { _dockedTools, status } } };
    }

    private FrameworkElement CreateTools(Window owner, bool separate)
    {
        var row = new WrapPanel { HorizontalSpacing = 6, VerticalSpacing = 5 };
        var host = new Border
        {
            Background = UseContrastTheme ? null : PlainSurface,
            Padding = new Thickness(10, 5, 10, 5), Child = row
        };
        var badge = Text("検証中", 14, Ink, role: FontRole.Status);
        badge.VerticalAlignment = VerticalAlignment.Center;
        badge.Margin = new Thickness(2, 0, 6, 0);
        AutomationProperties.SetAutomationId(badge, "DebugEnvironmentBadge");
        AutomationProperties.SetName(badge, $"検証中 · {_inn.Name}");
        row.Children.Add(badge);

        Button Add(string title, string id, Func<Task> run, bool inMain = true)
        {
            var button = Button(title, id switch
            {
                "Restore" => ButtonRole.Primary,
                "Move" or "Points" => ButtonRole.Subtle,
                _ => ButtonRole.Standard
            });
            AutomationProperties.SetAutomationId(button, "Trial" + id);
            async void Invoke()
            {
                if (_closing is not null || _disconnected || GameOverlayOpen) return;
                if (separate && inMain) owner.Activate();
                await run();
            }
            PadNavigation.Bind(button, Invoke);
            row.Children.Add(button);
            return button;
        }

        var save = Add("地点保存", "Save", () => OpenDebugCheckpointsAsync("save"));
        var restore = Add("復元", "Restore", () => OpenDebugCheckpointsAsync("restore"));
        var points = Add("地点一覧", "Points", () => OpenDebugCheckpointsAsync());
        var trace = Add("実行履歴", "Trace", () => { OpenTrace(); return Task.CompletedTask; }, false);
        var step = Add("ステップ", "Step", OpenTrialStepAsync);
        var variables = Add("変数", "Variables", () => OpenDebugCheckpointsAsync("variables"));
        var diagnosis = Add("診断", "Diagnosis", OpenDiagnosticsAsync, false);
        trace.Margin = new Thickness(6,0,0,0);
        var move = Add(separate ? "下部に戻す" : "別窓", "Move", () =>
        {
            if (separate) _toolWindow?.Close();
            else DetachTools(owner);
            return Task.CompletedTask;
        }, false);
        move.Margin = new Thickness(6,0,0,0);
        AutomationProperties.SetName(move, separate ? "検証操作を下部に戻す" : "検証操作を別窓に移す");

        void Update()
        {
            bool ready = !_busy && !_waitingForScenario && !_disconnected && _closing is null && _fieldTarget is null;
            bool wide = separate || host.ActualWidth >= UiFonts.Size(FontRole.Button, 16) * 53;
            bool medium = wide || host.ActualWidth >= UiFonts.Size(FontRole.Button, 16) * 38;
            save.IsEnabled = ready && _canSave;
            restore.IsEnabled = ready && _returnPoint is not null;
            string name = _returnPoint?.Name ?? "";
            restore.Content = wide && name.Length is > 0 and <= 12 ? $"復元 · {name}" : "復元";
            AutomationProperties.SetName(restore, name.Length == 0 ? "地点を復元" : $"復元 · {name}");
            points.IsEnabled = step.IsEnabled = diagnosis.IsEnabled = ready;
            variables.IsEnabled = ready && _canSave && _inArea && !_camping;
            trace.Visibility = TraceSupported && NumericDisplay.Debug ? Visibility.Visible : Visibility.Collapsed;
            step.Visibility = medium && _engine.SupportsDebugStepping ? Visibility.Visible : Visibility.Collapsed;
            variables.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
            diagnosis.Visibility = wide && _engine.SupportsDebugDiagnostics ? Visibility.Visible : Visibility.Collapsed;
            badge.Visibility = !separate && host.ActualWidth >= UiFonts.Size(FontRole.Button,16)*25 ? Visibility.Visible : Visibility.Collapsed;
        }
        host.SizeChanged += (_, _) => Update();
        _updateTools = Update;
        host.Loaded += (_, _) => Update();
        return host;
    }

    private void DetachTools(Window owner)
    {
        if (_toolWindow is not null || _dockedTools is null) return;
        var dockUpdate = _updateTools;
        var window = new WindowEx
        {
            Title = $"検証中 · {_inn.Name}", Width = 760, Height = 154, MinWidth = 310, MinHeight = 108,
            PersistenceId = "ScenarioTrialTools"
        };
        _toolWindow = window;
        var root = new ScrollViewer
        {
            Content = CreateTools(owner, true), RequestedTheme = DisplayTheme,
            Background = UseContrastTheme ? null : PlainSurface,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        window.Content = root;
        WindowAppearance.Apply(window, root);
        window.Closed += (_, _) =>
        {
            if (_toolWindow != window) return;
            _toolWindow = null;
            _updateTools = dockUpdate;
            _dockedTools.Visibility = Visibility.Visible;
            _updateTools?.Invoke();
        };
        _dockedTools.Visibility = Visibility.Collapsed;
        window.Activate();
    }

    private void CloseTools()
    {
        var window = _toolWindow;
        _toolWindow = null;
        _updateTools = null;
        window?.Close();
    }

    private void ResetTrialTrace()
    {
        // Discard an in-flight page from the previous checkpoint, keeping the author's window.
        _traceEpoch++;
        _traceWindow?.Reset();
        _traceWindow?.SetStatus("復元後の履歴を取得しています。");
    }

    private Task OpenTrialStepAsync() =>
        RunCampActionAsync(token => _engine.OpenDebugStepperAsync(token));
}

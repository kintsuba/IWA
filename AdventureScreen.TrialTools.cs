using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class AdventureScreen
{
    private Canvas? _trialToolsLayer;
    private DebugCheckpointDialogs.Choice? _returnPoint;
    private Action? _updateTools;
    private long _traceEpoch;

    // The canvas is a sibling of the game viewport, so its size and position
    // cannot resize the scene or change card coordinates. Its empty area has
    // no background/hit target; only the toolbar receives input.
    private void AddTrialTools(Action<double, double>? savePosition)
    {
        if (_engine.DebugEnvironmentId is null) return;
        var layer = new Canvas();
        _trialToolsLayer = layer;
        Grid.SetRow(layer, 0);

        const double inset = 8;
        var row = new WrapPanel { HorizontalSpacing = 6, VerticalSpacing = 5 };
        var host = new Border
        {
            Background = UseContrastTheme ? null : PlainSurface,
            BorderBrush = UseContrastTheme ? null : Edge,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 5, 8, 5), Child = row
        };
        // A small, distinct grip beside the status text avoids accidentally
        // dragging when pressing one of the actual debugger commands.
        var grip = new TrialToolbarGrip { Background = Clear, VerticalAlignment = VerticalAlignment.Stretch };
        var dots = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < 3; i++)
        {
            var pair = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
            for (int j = 0; j < 2; j++)
                pair.Children.Add(new Ellipse { Width = 3, Height = 3, Fill = Muted, IsHitTestVisible = false });
            dots.Children.Add(pair);
        }
        var badge = Text("検証中", 14, Ink, role: FontRole.Status);
        badge.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(badge, "DebugEnvironmentBadge");
        AutomationProperties.SetName(badge, $"検証中 · {_inn.Name}（ドラッグで移動）");
        grip.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6,
            Margin = new Thickness(2, 0, 6, 0), IsHitTestVisible = false, Children = { dots, badge } });
        row.Children.Add(grip);

        Button Add(string title, string id, Func<Task> run)
        {
            var button = Button(title, id switch
            {
                "Restore" => ButtonRole.Primary,
                "Points" => ButtonRole.Subtle,
                _ => ButtonRole.Standard
            });
            AutomationProperties.SetAutomationId(button, "Trial" + id);
            async void Invoke()
            {
                if (_closing is not null || _disconnected || GameOverlayOpen) return;
                await run();
            }
            PadNavigation.Bind(button, Invoke);
            row.Children.Add(button);
            return button;
        }

        var save = Add("地点保存", "Save", () => OpenDebugCheckpointsAsync("save"));
        var restore = Add("復元", "Restore", () => OpenDebugCheckpointsAsync("restore"));
        var points = Add("地点一覧", "Points", () => OpenDebugCheckpointsAsync());
        var trace = Add("実行履歴", "Trace", () => { OpenTrace(); return Task.CompletedTask; });
        var step = Add("ステップ", "Step", OpenTrialStepAsync);
        var variables = Add("変数", "Variables", () => OpenDebugCheckpointsAsync("variables"));
        var diagnosis = Add("診断", "Diagnosis", OpenDiagnosticsAsync);

        void Update()
        {
            bool ready = !_busy && !_waitingForScenario && !_disconnected && _closing is null && _fieldTarget is null;
            double width = layer.ActualWidth - 2 * inset;
            bool wide = width >= UiFonts.Size(FontRole.Button, 16) * 53;
            bool medium = wide || width >= UiFonts.Size(FontRole.Button, 16) * 38;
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
        }

        // Remember a proportion of the freely available travel range, not a
        // screen coordinate. This keeps the grip reachable after resize/zoom.
        var settings = _settings();
        double x = Math.Clamp(settings.TrialToolbarX, 0, 1);
        double y = Math.Clamp(settings.TrialToolbarY, 0, 1);
        double TravelX() => Math.Max(0, layer.ActualWidth - host.ActualWidth - 2 * inset);
        double TravelY() => Math.Max(0, layer.ActualHeight - host.ActualHeight - 2 * inset);
        void Place()
        {
            Canvas.SetLeft(host, inset + x * TravelX());
            Canvas.SetTop(host, inset + y * TravelY());
        }
        void Layout()
        {
            if (layer.ActualWidth > 2 * inset) host.MaxWidth = layer.ActualWidth - 2 * inset;
            Update();
            Place();
        }

        uint? dragId = null;
        Point start = default;
        double left = 0, top = 0;
        bool moved = false;
        void Finish(PointerRoutedEventArgs args)
        {
            if (dragId != args.Pointer.PointerId) return;
            dragId = null;
            grip.ReleasePointerCapture(args.Pointer);
            if (moved) savePosition?.Invoke(x, y);
            moved = false;
            args.Handled = true;
        }
        grip.AddHandler(PointerPressedEvent, new PointerEventHandler((_, args) =>
        {
            var point = args.GetCurrentPoint(layer);
            if (dragId is not null || GameOverlayOpen || !point.Properties.IsLeftButtonPressed) return;
            if (!grip.CapturePointer(args.Pointer)) return;
            dragId = args.Pointer.PointerId;
            start = point.Position;
            left = Canvas.GetLeft(host); top = Canvas.GetTop(host);
            moved = false;
            args.Handled = true;
        }), true);
        grip.AddHandler(PointerMovedEvent, new PointerEventHandler((_, args) =>
        {
            if (dragId != args.Pointer.PointerId) return;
            var point = args.GetCurrentPoint(layer).Position;
            if (!moved && Math.Max(Math.Abs(point.X - start.X), Math.Abs(point.Y - start.Y)) < 3) return;
            moved = true;
            if (TravelX() > 0) x = Math.Clamp((left + point.X - start.X - inset) / TravelX(), 0, 1);
            if (TravelY() > 0) y = Math.Clamp((top + point.Y - start.Y - inset) / TravelY(), 0, 1);
            Place();
            args.Handled = true;
        }), true);
        grip.PointerReleased += (_, args) => Finish(args);
        grip.PointerCanceled += (_, args) => Finish(args);
        grip.PointerCaptureLost += (_, args) => Finish(args);
        layer.SizeChanged += (_, _) => Layout();
        host.SizeChanged += (_, _) => Place();
        host.Loaded += (_, _) => Layout();
        layer.Children.Add(host);
        Children.Add(layer);
        _updateTools = Update;
        Layout();
    }

    private sealed class TrialToolbarGrip : Grid
    {
        private static readonly InputSystemCursor MoveCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeAll);
        internal TrialToolbarGrip() => ProtectedCursor = MoveCursor;
    }

    private void CloseTools()
    {
        _updateTools = null;
        if (_trialToolsLayer is { } layer) layer.Visibility = Visibility.Collapsed;
        _trialToolsLayer = null;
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

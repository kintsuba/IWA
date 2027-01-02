#if !REIWA_DISTRIBUTION
using System.Diagnostics;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using WinUIEx;

namespace IWA;

// Diagnostic only: no actual game controls or game data. The same modal routing
// as the application is exercised; outside the dialog raw actions are logged.
internal sealed class GamepadDiagnosticWindow : WindowEx
{
    private readonly TextBlock _connection = new() { FontSize = 20, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _raw = new() { FontSize = 15, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _counts = new() { FontSize = 17 };
    private readonly TextBlock _events = new() { FontSize = 14, TextWrapping = TextWrapping.Wrap };
    private readonly string _logPath;
    private readonly Queue<string> _lines = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly GamepadSource? _source;
    private int _actions, _clicks, _keys, _focusChanges;
    private string[] _lastRaw = [];

    internal GamepadDiagnosticWindow(string logPath)
    {
        _logPath = Path.GetFullPath(logPath);
        Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
        Title = "REIWA ゲームパッド入力の確認（開発用）";
        Width = 850; Height = 730; MinWidth = 470; MinHeight = 400;
        this.CenterOnScreen();
        var title = new TextBlock { Text = "ゲームパッド入力の確認", FontSize = 26 };
        var instructions = new TextBlock
        {
            Text = "パッドを接続し、ボタンと左スティックを操作してください。\n" +
                "ゲームの処理は実行しません。パッド入力とWinUIキーを記録します。ダイアログ内は十字キー・A・Bで操作できます。",
            TextWrapping = TextWrapping.Wrap, FontSize = 16
        };
        AutomationProperties.SetAutomationId(_connection, "PadConnection");
        AutomationProperties.SetAutomationId(_raw, "PadRaw");
        AutomationProperties.SetAutomationId(_counts, "PadCounts");
        AutomationProperties.SetAutomationId(_events, "PadEvents");
        var refresh = new Button { Content = "接続を再確認" };
        refresh.Click += (_, _) => _source?.Recheck();
        var first = new Button { Content = "標準ボタン 1", MinWidth = 150 };
        var second = new Button { Content = "標準ボタン 2", MinWidth = 150 };
        var modal = new Button { Content = "ダイアログを開く", MinWidth = 180 };
        first.Click += (_, _) => CountClick("標準ボタン 1");
        second.Click += (_, _) => CountClick("標準ボタン 2");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { first, second, modal } };
        var list = new ListView { MaxHeight = 110, SelectionMode = ListViewSelectionMode.Single,
            Items = { "一覧 1", "一覧 2", "一覧 3" } };
        list.SelectionChanged += (_, _) => Log($"WinUI list selection: {list.SelectedIndex + 1}");
        AutomationProperties.SetName(list, "標準一覧");
        var body = new StackPanel { Spacing = 10, Padding = new Thickness(20),
            Children = { title, instructions, _connection, _raw, refresh, _counts, buttons, list,
                new TextBlock { Text = "直近の記録", FontSize = 17 }, _events } };
        var root = new ScrollViewer { Content = body, HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        root.SizeChanged += (_, e) => buttons.Orientation = e.NewSize.Width < 565
            ? Orientation.Vertical : Orientation.Horizontal;
        modal.Click += async (_, _) =>
        {
            CountClick("ダイアログを開く");
            _source?.BlockHeld();
            var dialog = new CenteredActionDialog { Title = "ダイアログ操作の確認", Content = "決定またはキャンセルを選択してください。",
                PrimaryButtonText = "決定", CloseButtonText = "キャンセル", DefaultButton = ContentDialogButton.Primary,
                XamlRoot = root.XamlRoot };
            AttachTelemetry(dialog);
            dialog.PrimaryButtonClick += (_, _) => CountClick("ダイアログ・決定");
            dialog.CloseButtonClick += (_, _) => CountClick("ダイアログ・キャンセル");
            Log("Dialog opened");
            var result = await dialog.ShowAsync();
            Log($"Dialog closed: {result}");
            _source?.BlockHeld();
        };
        AttachTelemetry(root);
        var settings = ClientSettings.Load();
        var dark = Environment.GetEnvironmentVariable("IWA_GAMEPAD_DIAGNOSTIC_DARK");
        LedgerTheme.ApplyTheme(settings.ThemeColor, dark is null ? settings.DarkMode : dark == "1");
        root.RequestedTheme = LedgerTheme.DisplayTheme;
        if (!LedgerTheme.UseContrastTheme) root.Background = LedgerTheme.PlainSurface;
        Content = root;
        WindowAppearance.Apply(this, root);
        void ScopeChanged(XamlRoot changed) { if (ReferenceEquals(root.XamlRoot, changed)) _source?.BlockHeld(); }
        PadModalScope.Changed += ScopeChanged;
        Closed += (_, _) => PadModalScope.Changed -= ScopeChanged;
        Log("=== REIWA gamepad diagnostic session ===");
        Log($"Log: {_logPath}");
        _source = new GamepadSource(this, Observe, Log, diagnosticMonitor: true);
        Closed += (_, _) => Log("Diagnostic window closed");
        if (Environment.GetEnvironmentVariable("IWA_GAMEPAD_DIAGNOSTIC_SELFTEST") == "1")
            root.Loaded += async (_, _) => await SelfTestAsync(root);
    }

    private async Task SelfTestAsync(FrameworkElement root)
    {
        try
        {
            var xaml = root.XamlRoot;
            async Task Check(string label, ContentDialogResult expected, PadAction[] actions,
                bool disabled = false, bool validation = false)
            {
                int validations = 0;
                var dialog = new CenteredActionDialog
                {
                    Title = label, Content = "ゲームパッドのテスト", PrimaryButtonText = "決定",
                    CloseButtonText = "キャンセル", DefaultButton = ContentDialogButton.Close,
                    IsPrimaryButtonEnabled = !disabled, XamlRoot = xaml
                };
                if (validation) dialog.BeforePrimaryAsync = async () =>
                {
                    await Task.Delay(20);
                    return ++validations > 1;
                };
                var opened = new TaskCompletionSource();
                dialog.Opened += (_, _) => opened.TrySetResult();
                var result = dialog.ShowAsync();
                await opened.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await Task.Delay(200);
                foreach (var action in actions)
                {
                    if (!PadModalScope.Dispatch(xaml, action)) throw new Exception("No modal scope");
                    await Task.Delay(120);
                }
                var actual = await result.WaitAsync(TimeSpan.FromSeconds(5));
                if (actual != expected || PadModalScope.Dispatch(xaml, PadAction.Accept) ||
                    validation && validations != 2)
                    throw new Exception($"{label}: {actual} != {expected}, validations={validations}");
                Log($"SELFTEST PASS: {label} = {actual}");
            }
            await Check("primary", ContentDialogResult.Primary, [PadAction.Left, PadAction.Accept]);
            await Check("back", ContentDialogResult.None, [PadAction.Back]);
            await Check("disabled primary", ContentDialogResult.None, [PadAction.Left, PadAction.Accept], disabled: true);
            await Check("validation retry", ContentDialogResult.Primary, [PadAction.Left, PadAction.Accept, PadAction.Accept], validation: true);
            Log("SELFTEST PASS ALL");
        }
        catch (Exception error) { Log($"SELFTEST FAIL: {error}"); }
    }
    private void AttachTelemetry(UIElement element)
    {
        element.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler((_, args) =>
        {
            _keys++;
            Log($"WinUI PreviewKeyDown: key={args.Key} original={args.OriginalKey} repeat={args.KeyStatus.WasKeyDown} handled={args.Handled}");
            UpdateCounts();
        }), true);
        element.GotFocus += (_, args) =>
        {
            _focusChanges++;
            var elementName = args.OriginalSource is DependencyObject target ? AutomationProperties.GetName(target) : "";
            if (string.IsNullOrEmpty(elementName) && args.OriginalSource is ContentControl control)
                elementName = control.Content as string ?? control.GetType().Name;
            Log($"WinUI focus: {elementName} ({args.OriginalSource?.GetType().Name})");
            UpdateCounts();
        };
    }

    private void CountClick(string name)
    {
        _clicks++;
        Log($"WinUI Click: {name}");
        UpdateCounts();
    }

    private void Observe(PadFrame frame)
    {
        _connection.Text = $"接続: {frame.Connected} 台　操作元: {(frame.OwnerIndex == 0 ? "未決定" : frame.OwnerIndex.ToString())}　" +
            (frame.Suspended ? "読み取り停止" : frame.Active ? "アクティブ" : "非アクティブ");
        var raw = string.Join("\n", frame.Samples.Select((sample, i) => $"#{i + 1} {Describe(sample)}"));
        _raw.Text = raw.Length > 0 ? raw : "入力待ち";
        var samples = frame.Samples.Select(s => Describe(new(s.Buttons, Quantize(s.LeftX), Quantize(s.LeftY),
            Quantize(s.LT), Quantize(s.RT), Quantize(s.RightX), Quantize(s.RightY)))).ToArray();
        if (!samples.SequenceEqual(_lastRaw))
        {
            Log($"Raw: {string.Join(", ", samples.Select((sample, i) => $"#{i + 1} {sample}"))}");
            _lastRaw = samples;
        }
        if (frame.Action is { } action)
        {
            _actions++;
            var sample = frame.OwnerIndex >= 1 && frame.OwnerIndex <= frame.Samples.Count
                ? Describe(frame.Samples[frame.OwnerIndex - 1]) : "";
            Log($"PadAction: {action} owner=#{frame.OwnerIndex} {sample}");
            if (PadModalScope.Dispatch((Content as FrameworkElement)?.XamlRoot, action)) Log($"Modal routed: {action}");
        }
        UpdateCounts();
    }

    private static double Quantize(double value) => Math.Round(value * 4) / 4;

    private static string Describe(PadSample sample) => string.Create(CultureInfo.InvariantCulture,
        $"buttons={sample.Buttons}  X={sample.LeftX:0.00} Y={sample.LeftY:0.00} LT={sample.LT:0.00} RT={sample.RT:0.00} RX={sample.RightX:0.00} RY={sample.RightY:0.00}");

    private void UpdateCounts() =>
        _counts.Text = $"判定器: {_actions}　WinUIキー: {_keys}　フォーカス変化: {_focusChanges}　クリック: {_clicks}";

    private void Log(string message)
    {
        string line = $"[{DateTimeOffset.Now:HH:mm:ss.fff} +{_clock.ElapsedMilliseconds}ms] {message}";
        try { File.AppendAllText(_logPath, line + Environment.NewLine, System.Text.Encoding.UTF8); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Trace.TraceWarning("Gamepad diagnostic log: {0}", error.Message); }
        _lines.Enqueue(line);
        while (_lines.Count > 13) _lines.Dequeue();
        _events.Text = string.Join("\n", _lines);
    }
}
#endif

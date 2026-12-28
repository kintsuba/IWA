using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Windows.Gaming.Input;

namespace IWA;

internal sealed record PadFrame(bool Active, int Connected, int OwnerIndex,
    IReadOnlyList<PadSample> Samples, PadAction? Action, bool Suspended, PadButtonProfile? Profile = null);

// Owned by one window. The stage-1 diagnostic window uses the same source
// that MainWindow will own when the screen router is connected.
internal sealed class GamepadSource : IDisposable
{
    private readonly Window _window;
    private readonly DispatcherQueue _queue;
    private readonly DispatcherQueueTimer _timer;
    private readonly DispatcherQueueTimer? _diagnosticMonitor;
    private readonly nint _windowHandle;
    private readonly PadDeviceSelector<Gamepad> _selector = new();
    private readonly Dictionary<Gamepad, PadButtonProfile> _profiles = [];
    private readonly Action<PadFrame> _observe;
    private readonly Action<string> _diagnostic;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private bool _active, _disposed, _suspended;
    private int _failures;

    internal GamepadSource(Window window, Action<PadFrame> observe, Action<string> diagnostic, bool diagnosticMonitor = false)
    {
        _window = window;
        _windowHandle = WinRT.Interop.WindowNative.GetWindowHandle(window);
        _queue = window.DispatcherQueue;
        _observe = observe;
        _diagnostic = diagnostic;
        _timer = _queue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(33);
        _timer.IsRepeating = true;
        _timer.Tick += Tick;
        _window.Activated += Activated;
        _window.Closed += Closed;
        try
        {
            Gamepad.GamepadAdded += Changed;
            Gamepad.GamepadRemoved += Changed;
            Refresh();
        }
        catch (Exception error) { Suspend(error); }

        if (diagnosticMonitor)
        {
            // Observe actual HWND activation and enumerate even when WinUI or
            // WGI callbacks are delayed. Never read gamepad input in the background.
            _diagnosticMonitor = _queue.CreateTimer();
            _diagnosticMonitor.Interval = TimeSpan.FromMilliseconds(250);
            _diagnosticMonitor.IsRepeating = true;
            _diagnosticMonitor.Tick += CheckDiagnosticState;
            _diagnosticMonitor.Start();
            _diagnostic($"Diagnostic window HWND=0x{_windowHandle:X}, foreground=0x{GetForegroundWindow():X}");
        }
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    private bool IsForeground => _windowHandle != 0 && GetForegroundWindow() == _windowHandle;

    private void CheckDiagnosticState(DispatcherQueueTimer sender, object args)
    {
        if (_disposed) return;
        SetActive(IsForeground, "HWND check");
        if (_suspended) return;
        try { Refresh(reportFrame: false); }
        catch (Exception error) { Suspend(error); }
    }

    internal void Recheck()
    {
        if (_disposed) return;
        _diagnostic($"Manual recheck: HWND=0x{_windowHandle:X}, foreground=0x{GetForegroundWindow():X}");
        _suspended = false;
        _failures = 0;
        _selector.RequireNeutral();
        SetActive(IsForeground, "manual recheck");
        try { Refresh(); }
        catch (Exception error) { Suspend(error); }
    }

    private void Changed(object? sender, Gamepad device) => _queue.TryEnqueue(() =>
    {
        if (_disposed) return;
        _diagnostic("WGI connection notification");
        _suspended = false;
        _failures = 0;
        try { Refresh(); }
        catch (Exception error) { Suspend(error); }
    });

    private void Activated(object sender, WindowActivatedEventArgs args)
    {
        _diagnostic($"WinUI Activated event: {args.WindowActivationState}");
        SetActive(_diagnosticMonitor is not null ? IsForeground : args.WindowActivationState != WindowActivationState.Deactivated,
            "WinUI activation");
    }

    private void SetActive(bool active, string source)
    {
        if (_active == active || _disposed) return;
        _active = active;
        _selector.RequireNeutral();
        if (active)
        {
            _suspended = false;
            _failures = 0;
            try { Refresh(); }
            catch (Exception error) { Suspend(error); }
        }
        else
        {
            _timer.Stop();
            Publish([], null);
        }
        _diagnostic(active ? $"Window activated ({source}): neutral required" : $"Window deactivated ({source}): polling stopped");
    }

    private void Refresh(bool reportFrame = true)
    {
        var before = _selector.Devices.ToArray();
        _selector.SetDevices(Gamepad.Gamepads);
        bool changed = !before.SequenceEqual(_selector.Devices);
        foreach (var removed in _profiles.Keys.Where(device => !_selector.Devices.Contains(device)).ToArray())
            _profiles.Remove(removed);
        foreach (var device in _selector.Devices.Where(device => !_profiles.ContainsKey(device)))
        {
            var profile = ReadProfile(device);
            _profiles.Add(device, profile);
            _diagnostic($"Pad labels: {profile.Accept}/{profile.Back}/{profile.Inspect}/{profile.Toggle}");
        }
        if (changed)
            _diagnostic($"Connected gamepads: {_selector.Devices.Count}");
        if (_active && !_suspended && _selector.Devices.Count > 0)
        {
            if (!_timer.IsRunning) _timer.Start();
        }
        else _timer.Stop();
        if (changed || reportFrame) Publish([], null);
    }

    private void Tick(DispatcherQueueTimer sender, object args)
    {
        if (_disposed || !_active || _suspended) return;
        if (_diagnosticMonitor is not null && !IsForeground)
        {
            SetActive(false, "HWND check");
            return;
        }
        try
        {
            var samples = new Dictionary<Gamepad, PadSample>();
            foreach (var device in _selector.Devices)
                samples.Add(device, Convert(device.GetCurrentReading(), _profiles.GetValueOrDefault(device) ?? PadButtonProfile.Standard));
            _failures = 0;
            var action = _selector.Read(samples, _clock.ElapsedMilliseconds);
            Publish(_selector.Devices.Select(device => samples[device]).ToArray(), action);
        }
        catch (Exception error)
        {
            // A controller can disappear between enumeration and Read.
            _selector.RequireNeutral();
            if (++_failures >= 3) { Suspend(error); return; }
            try { Refresh(); }
            catch (Exception refreshError) { Suspend(refreshError); }
        }
    }

    internal void BlockHeld() => _selector.BlockHeld();

    private void Publish(IReadOnlyList<PadSample> samples, PadAction? action)
    {
        int owner = _selector.Owner is { } selected ? Array.IndexOf(_selector.Devices.ToArray(), selected) + 1 : 0;
        var profile = _selector.Owner is { } gamepad ? _profiles.GetValueOrDefault(gamepad) : null;
        _observe(new(_active, _selector.Devices.Count, owner, samples, action, _suspended, profile));
    }

    private void Suspend(Exception error)
    {
        _timer.Stop();
        _suspended = true;
        _selector.RequireNeutral();
        _diagnostic($"Gamepad polling suspended: {error.GetType().Name}: {error.Message}");
        Publish([], null);
    }

    private static PadButtonProfile ReadProfile(Gamepad device)
    {
        string Label(GamepadButtons button)
        {
            try { return device.GetButtonLabel(button).ToString(); }
            catch (Exception error) { Trace.TraceWarning("Gamepad label: {0}", error.Message); return "None"; }
        }
        return PadButtonProfile.FromLabels(Label(GamepadButtons.A), Label(GamepadButtons.B),
            Label(GamepadButtons.X), Label(GamepadButtons.Y), Label(GamepadButtons.View), Label(GamepadButtons.Menu));
    }

    private static PadSample Convert(GamepadReading reading, PadButtonProfile profile)
    {
        var b = reading.Buttons;
        PadButtons mapped = PadButtons.None;
        void Add(GamepadButtons source, PadButtons target) { if ((b & source) != 0) mapped |= target; }
        Add(GamepadButtons.A, PadButtons.A); Add(GamepadButtons.B, PadButtons.B);
        Add(GamepadButtons.X, PadButtons.X); Add(GamepadButtons.Y, PadButtons.Y);
        Add(GamepadButtons.LeftShoulder, PadButtons.LeftShoulder);
        Add(GamepadButtons.RightShoulder, PadButtons.RightShoulder);
        Add(GamepadButtons.View, PadButtons.View); Add(GamepadButtons.Menu, PadButtons.Menu);
        Add(GamepadButtons.RightThumbstick, PadButtons.RightStick);
        Add(GamepadButtons.DPadUp, PadButtons.Up); Add(GamepadButtons.DPadDown, PadButtons.Down);
        Add(GamepadButtons.DPadLeft, PadButtons.Left); Add(GamepadButtons.DPadRight, PadButtons.Right);
        return new(profile.Map(mapped), reading.LeftThumbstickX, reading.LeftThumbstickY, reading.LeftTrigger, reading.RightTrigger,
            reading.RightThumbstickX, reading.RightThumbstickY);
    }

    private void Closed(object sender, WindowEventArgs args) => Dispose();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _timer.Tick -= Tick;
        if (_diagnosticMonitor is not null)
        {
            _diagnosticMonitor.Stop();
            _diagnosticMonitor.Tick -= CheckDiagnosticState;
        }
        _window.Activated -= Activated;
        _window.Closed -= Closed;
        try { Gamepad.GamepadAdded -= Changed; } catch (Exception error) { Trace.TraceWarning("GamepadAdded unsubscribe: {0}", error.Message); }
        try { Gamepad.GamepadRemoved -= Changed; } catch (Exception error) { Trace.TraceWarning("GamepadRemoved unsubscribe: {0}", error.Message); }
        _selector.SetDevices([]);
    }
}


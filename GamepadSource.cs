using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Windows.Gaming.Input;

namespace IWA;

internal sealed record PadFrame(bool Active, int Connected, int OwnerIndex,
    IReadOnlyList<PadSample> Samples, PadAction? Action, bool Suspended);

// Owned by one window. The stage-1 diagnostic window uses the same source
// that MainWindow will own when the screen router is connected.
internal sealed class GamepadSource : IDisposable
{
    private readonly Window _window;
    private readonly DispatcherQueue _queue;
    private readonly DispatcherQueueTimer _timer;
    private readonly PadDeviceSelector<Gamepad> _selector = new();
    private readonly Action<PadFrame> _observe;
    private readonly Action<string> _diagnostic;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private bool _active, _disposed, _suspended;
    private int _failures;

    internal GamepadSource(Window window, Action<PadFrame> observe, Action<string> diagnostic)
    {
        _window = window;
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
    }

    private void Changed(object? sender, Gamepad device) => _queue.TryEnqueue(() =>
    {
        if (_disposed) return;
        _suspended = false;
        _failures = 0;
        try { Refresh(); }
        catch (Exception error) { Suspend(error); }
    });

    private void Activated(object sender, WindowActivatedEventArgs args)
    {
        bool active = args.WindowActivationState != WindowActivationState.Deactivated;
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
        _diagnostic(active ? "Window activated: neutral required" : "Window deactivated: polling stopped");
    }

    private void Refresh()
    {
        var before = _selector.Devices.ToArray();
        _selector.SetDevices(Gamepad.Gamepads);
        if (!before.SequenceEqual(_selector.Devices))
            _diagnostic($"Connected gamepads: {_selector.Devices.Count}");
        if (_active && !_suspended && _selector.Devices.Count > 0)
        {
            if (!_timer.IsRunning) _timer.Start();
        }
        else _timer.Stop();
        Publish([], null);
    }

    private void Tick(DispatcherQueueTimer sender, object args)
    {
        if (_disposed || !_active || _suspended) return;
        try
        {
            var samples = new Dictionary<Gamepad, PadSample>();
            foreach (var device in _selector.Devices)
                samples.Add(device, Convert(device.GetCurrentReading()));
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
        _observe(new(_active, _selector.Devices.Count, owner, samples, action, _suspended));
    }

    private void Suspend(Exception error)
    {
        _timer.Stop();
        _suspended = true;
        _selector.RequireNeutral();
        _diagnostic($"Gamepad polling suspended: {error.GetType().Name}: {error.Message}");
        Publish([], null);
    }

    private static PadSample Convert(GamepadReading reading)
    {
        var b = reading.Buttons;
        PadButtons mapped = PadButtons.None;
        void Add(GamepadButtons source, PadButtons target) { if ((b & source) != 0) mapped |= target; }
        Add(GamepadButtons.A, PadButtons.A); Add(GamepadButtons.B, PadButtons.B);
        Add(GamepadButtons.X, PadButtons.X); Add(GamepadButtons.Y, PadButtons.Y);
        Add(GamepadButtons.LeftShoulder, PadButtons.LeftShoulder);
        Add(GamepadButtons.RightShoulder, PadButtons.RightShoulder);
        Add(GamepadButtons.View, PadButtons.View); Add(GamepadButtons.Menu, PadButtons.Menu);
        Add(GamepadButtons.DPadUp, PadButtons.Up); Add(GamepadButtons.DPadDown, PadButtons.Down);
        Add(GamepadButtons.DPadLeft, PadButtons.Left); Add(GamepadButtons.DPadRight, PadButtons.Right);
        return new(mapped, reading.LeftThumbstickX, reading.LeftThumbstickY, reading.LeftTrigger, reading.RightTrigger);
    }

    private void Closed(object sender, WindowEventArgs args) => Dispose();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _timer.Tick -= Tick;
        _window.Activated -= Activated;
        _window.Closed -= Closed;
        try { Gamepad.GamepadAdded -= Changed; } catch (Exception error) { Trace.TraceWarning("GamepadAdded unsubscribe: {0}", error.Message); }
        try { Gamepad.GamepadRemoved -= Changed; } catch (Exception error) { Trace.TraceWarning("GamepadRemoved unsubscribe: {0}", error.Message); }
        _selector.SetDevices([]);
    }
}


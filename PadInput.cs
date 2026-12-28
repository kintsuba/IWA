namespace IWA;

[Flags]
internal enum PadButtons : uint
{
    None = 0, A = 1 << 0, B = 1 << 1, X = 1 << 2, Y = 1 << 3,
    LeftShoulder = 1 << 4, RightShoulder = 1 << 5, View = 1 << 6, Menu = 1 << 7,
    Up = 1 << 8, Down = 1 << 9, Left = 1 << 10, Right = 1 << 11,
    LeftTrigger = 1 << 12, RightTrigger = 1 << 13, RightStick = 1 << 14,
}

internal readonly record struct PadSample(PadButtons Buttons, double LeftX, double LeftY, double LT, double RT, double RightX = 0, double RightY = 0);
internal enum PadAction { Up, Down, Left, Right, Accept, Back, Inspect, ToggleCamp, Previous, Next, ScrollUp, ScrollDown, Log, Menu, Search, StickScrollUp, StickScrollDown }
internal enum PadDirection { None, Up, Down, Left, Right }

// Pure state machine: no WinUI, clock or device dependency.
internal sealed class PadInterpreter
{
    internal const double PressThreshold = .55, ReleaseThreshold = .35, AxisSwitchMargin = .15;
    internal const long InitialRepeatMs = 350, RepeatMs = 110;
    private const PadButtons Directions = PadButtons.Up | PadButtons.Down | PadButtons.Left | PadButtons.Right;
    private const PadButtons Actions = PadButtons.A | PadButtons.B | PadButtons.X | PadButtons.Y |
        PadButtons.LeftShoulder | PadButtons.RightShoulder | PadButtons.View | PadButtons.Menu |
        PadButtons.LeftTrigger | PadButtons.RightTrigger | PadButtons.RightStick;
    private static readonly (PadButtons Button, PadAction Action)[] Priority =
    [
        (PadButtons.B, PadAction.Back), (PadButtons.A, PadAction.Accept),
        (PadButtons.X, PadAction.Inspect), (PadButtons.Y, PadAction.ToggleCamp),
        (PadButtons.LeftShoulder, PadAction.Previous), (PadButtons.RightShoulder, PadAction.Next),
        (PadButtons.LeftTrigger, PadAction.ScrollUp), (PadButtons.RightTrigger, PadAction.ScrollDown),
        (PadButtons.View, PadAction.Log), (PadButtons.Menu, PadAction.Menu), (PadButtons.RightStick, PadAction.Search)
    ];

    private PadButtons _previous, _blocked;
    private PadDirection _direction;
    private bool _neutralRequired = true, _directionBlocked, _directionInput;
    private long _nextRepeat, _nextScroll;
    private int _scrollDirection;
    private bool _scrollBlocked, _scrollInput;

    // Call on connection, activation or ownership loss.
    internal void RequireNeutral()
    {
        _previous = _blocked = PadButtons.None;
        _direction = PadDirection.None;
        _neutralRequired = true;
        _directionBlocked = _directionInput = false;
        _nextRepeat = _nextScroll = 0;
        _scrollDirection = 0;
        _scrollBlocked = _scrollInput = false;
    }

    // Call when a screen/modal/input phase changes, after handling the action
    // that caused the change. Previously held buttons must be released first.
    internal void BlockHeld()
    {
        _blocked |= _previous & Actions;
        _directionBlocked |= _directionInput;
        _scrollBlocked |= _scrollInput;
        _nextRepeat = _nextScroll = 0;
    }

    internal PadAction? Read(PadSample sample, long nowMs, bool enabled = true)
    {
        var buttons = sample.Buttons & (Actions | Directions);
        buttons &= ~(PadButtons.LeftTrigger | PadButtons.RightTrigger);
        if (TriggerPressed(sample.LT, _previous.HasFlag(PadButtons.LeftTrigger))) buttons |= PadButtons.LeftTrigger;
        if (TriggerPressed(sample.RT, _previous.HasFlag(PadButtons.RightTrigger))) buttons |= PadButtons.RightTrigger;
        var direction = Direction(buttons, sample.LeftX, sample.LeftY, _direction);
        bool directionInput = (buttons & Directions) != 0 ||
            Math.Abs(sample.LeftX) > ReleaseThreshold || Math.Abs(sample.LeftY) > ReleaseThreshold;
        int scroll = sample.RightY >= PressThreshold ? 1 : sample.RightY <= -PressThreshold ? -1 :
            _scrollDirection * sample.RightY > ReleaseThreshold ? _scrollDirection : 0;
        bool scrollChanged = scroll != _scrollDirection;
        _scrollDirection = scroll;
        _scrollInput = Math.Abs(sample.RightX) > ReleaseThreshold || Math.Abs(sample.RightY) > ReleaseThreshold;
        if (!_scrollInput) _scrollBlocked = false;
        var pressed = buttons & ~_previous & ~_blocked;
        bool directionChanged = direction != _direction;
        _previous = buttons;
        _direction = direction;
        _directionInput = directionInput;
        _blocked &= buttons;
        if (!directionInput) _directionBlocked = false;

        if (_neutralRequired)
        {
            if (buttons == PadButtons.None && !directionInput && !_scrollInput &&
                sample.LT <= ReleaseThreshold && sample.RT <= ReleaseThreshold)
                _neutralRequired = false;
            return null;
        }
        if (!enabled) { BlockHeld(); return null; }

        foreach (var (button, action) in Priority)
        {
            if ((pressed & button) == 0) continue;
            if (directionInput) _directionBlocked = true;
            if (_scrollInput) _scrollBlocked = true;
            _nextRepeat = _nextScroll = 0;
            return action;
        }
        if (direction == PadDirection.None || _directionBlocked) _nextRepeat = 0;
        else if (directionChanged || (_nextRepeat != 0 && nowMs >= _nextRepeat))
        {
            _nextRepeat = nowMs + (directionChanged ? InitialRepeatMs : RepeatMs);
            return direction switch
            {
                PadDirection.Up => PadAction.Up, PadDirection.Down => PadAction.Down,
                PadDirection.Left => PadAction.Left, PadDirection.Right => PadAction.Right,
                _ => null
            };
        }
        if (scroll == 0 || _scrollBlocked) { _nextScroll = 0; return null; }
        if (!scrollChanged && (_nextScroll == 0 || nowMs < _nextScroll)) return null;
        _nextScroll = nowMs + RepeatMs;
        return scroll > 0 ? PadAction.StickScrollUp : PadAction.StickScrollDown;
    }

    private static bool TriggerPressed(double value, bool wasPressed) =>
        wasPressed ? value > ReleaseThreshold : value >= PressThreshold;

    private static PadDirection Direction(PadButtons buttons, double x, double y, PadDirection previous)
    {
        if ((buttons & Directions) != 0)
        {
            bool up = buttons.HasFlag(PadButtons.Up), down = buttons.HasFlag(PadButtons.Down);
            bool left = buttons.HasFlag(PadButtons.Left), right = buttons.HasFlag(PadButtons.Right);
            var vertical = up == down ? PadDirection.None : up ? PadDirection.Up : PadDirection.Down;
            var horizontal = left == right ? PadDirection.None : left ? PadDirection.Left : PadDirection.Right;
            if (previous != PadDirection.None && (previous == vertical || previous == horizontal)) return previous;
            return vertical != PadDirection.None ? vertical : horizontal;
        }

        double ax = Math.Abs(x), ay = Math.Abs(y);
        var hx = x >= 0 ? PadDirection.Right : PadDirection.Left;
        var vy = y >= 0 ? PadDirection.Up : PadDirection.Down;
        double old = previous switch
        {
            PadDirection.Right => x, PadDirection.Left => -x,
            PadDirection.Up => y, PadDirection.Down => -y, _ => 0
        };
        if (old > ReleaseThreshold)
        {
            bool horizontal = previous is PadDirection.Left or PadDirection.Right;
            double other = horizontal ? ay : ax;
            return other >= PressThreshold && other >= old + AxisSwitchMargin
                ? horizontal ? vy : hx : previous;
        }
        if (Math.Max(ax, ay) < PressThreshold) return PadDirection.None;
        if (ax == ay && previous != PadDirection.None && (previous == hx || previous == vy)) return previous;
        return ay >= ax ? vy : hx;
    }
}

// Keeps device identity independent of Windows.Gaming.Input. Enumeration
// order breaks ties; removing the owner requires every remaining pad to re-arm.
internal sealed class PadDeviceSelector<T> where T : class
{
    private readonly Dictionary<T, PadInterpreter> _states = new();
    private T[] _devices = [];
    internal T? Owner { get; private set; }
    internal IReadOnlyList<T> Devices => _devices;

    internal void SetDevices(IEnumerable<T> devices)
    {
        var next = devices.Distinct().ToArray();
        foreach (var removed in _states.Keys.Where(d => !next.Contains(d)).ToArray()) _states.Remove(removed);
        foreach (var device in next)
            if (!_states.ContainsKey(device)) _states.Add(device, new PadInterpreter());
        _devices = next;
        if (Owner is { } owner && !_states.ContainsKey(owner)) RequireNeutral();
    }

    internal void RequireNeutral()
    {
        Owner = null;
        foreach (var state in _states.Values) state.RequireNeutral();
    }

    internal void BlockHeld()
    {
        foreach (var state in _states.Values) state.BlockHeld();
    }

    internal PadAction? Read(IReadOnlyDictionary<T, PadSample> samples, long nowMs, bool enabled = true)
    {
        foreach (var device in _devices)
        {
            if (Owner is { } owner && !EqualityComparer<T>.Default.Equals(owner, device)) continue;
            if (!samples.TryGetValue(device, out var sample)) continue;
            var action = _states[device].Read(sample, nowMs, enabled);
            if (action is null) continue;
            Owner ??= device;
            return action;
        }
        return null;
    }
}


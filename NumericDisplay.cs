namespace IWA;

// The saved display preference is independent of the transient operation mode.
internal enum NumericDisplayMode { Standard, Numeric, Debug }
internal enum OperationMode { Normal, Utility, Debug }

internal static class NumericDisplay
{
    private static volatile NumericDisplayMode _preference;
    private static volatile OperationMode _operation;
    private static long _modeVersion, _displayVersion;
    internal static NumericDisplayMode Mode => Debug ? NumericDisplayMode.Debug : _preference;
    internal static OperationMode Operation => _operation;
    internal static bool ShowNumbers => Mode != NumericDisplayMode.Standard;
    internal static bool Debug => _operation == OperationMode.Debug;
    internal static bool UtilityEnabled => _operation != OperationMode.Normal;
    internal static long ModeVersion => Interlocked.Read(ref _modeVersion);
    internal static long DisplayVersion => Interlocked.Read(ref _displayVersion);
    internal static event Action? Changed;
    internal static event Action? OperationModeChanged;

    internal static NumericDisplayMode NormalizePreference(NumericDisplayMode mode) => mode switch
    {
        NumericDisplayMode.Numeric or NumericDisplayMode.Debug => NumericDisplayMode.Numeric,
        _ => NumericDisplayMode.Standard,
    };

    internal static void Apply(NumericDisplayMode mode)
    {
        var previous = Mode;
        _preference = NormalizePreference(mode);
        PublishDisplay(previous);
    }

    internal static void ToggleUtility()
    {
        if (Debug) return;
        SetOperation(UtilityEnabled ? OperationMode.Normal : OperationMode.Utility);
    }

    internal static void SetDebug(bool enabled)
    {
        if (enabled) SetOperation(OperationMode.Debug);
        else if (Debug) SetOperation(OperationMode.Normal);
    }

    internal static void ExitUtility()
    {
        if (_operation == OperationMode.Utility) SetOperation(OperationMode.Normal);
    }

    internal static void ResetOperation() => SetOperation(OperationMode.Normal);

    private static void SetOperation(OperationMode mode)
    {
        if (_operation == mode) return;
        var previous = Mode;
        _operation = mode;
        Interlocked.Increment(ref _modeVersion);
        OperationModeChanged?.Invoke();
        PublishDisplay(previous);
    }

    private static void PublishDisplay(NumericDisplayMode previous)
    {
        if (previous == Mode) return;
        Interlocked.Increment(ref _displayVersion);
        Changed?.Invoke();
    }
}

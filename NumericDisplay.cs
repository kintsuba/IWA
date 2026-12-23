namespace IWA;

// A display preference, not a change to the rules or saved game.
internal enum NumericDisplayMode { Standard, Numeric, Debug }

internal static class NumericDisplay
{
    private static volatile NumericDisplayMode _mode;
    internal static NumericDisplayMode Mode => _mode;
    internal static bool ShowNumbers => _mode != NumericDisplayMode.Standard;
    internal static bool Debug => _mode == NumericDisplayMode.Debug;
    internal static event Action? Changed;

    internal static void Apply(NumericDisplayMode mode)
    {
        if (_mode == mode) return;
        _mode = mode;
        Changed?.Invoke();
    }
}

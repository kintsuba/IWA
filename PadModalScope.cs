using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace IWA;

// Only the top registered modal receives pad actions. A scope change blocks
// the current held sample even when a dialog opens/closes during dispatch.
internal static class PadModalScope
{
    private static readonly Dictionary<XamlRoot, List<CenteredActionDialog>> Dialogs = new();
    internal static event Action<XamlRoot>? Changed;

    internal static void Push(XamlRoot root, CenteredActionDialog dialog)
    {
        if (!Dialogs.TryGetValue(root, out var stack)) Dialogs[root] = stack = [];
        stack.Add(dialog);
        Changed?.Invoke(root);
    }

    internal static void Remove(XamlRoot root, CenteredActionDialog dialog)
    {
        if (!Dialogs.TryGetValue(root, out var stack) || !stack.Remove(dialog)) return;
        if (stack.Count == 0) Dialogs.Remove(root);
        Changed?.Invoke(root);
    }

    internal static bool Dispatch(XamlRoot? root, PadAction action)
    {
        if (root is null || !Dialogs.TryGetValue(root, out var stack) || stack.Count == 0) return false;
        stack[^1].HandlePad(action);
        return true; // Even unsupported actions must never reach the background.
    }

    // Only identifiable native controller keys; never discard keyboard keys
    // by timing, since the player can switch input devices at any time.
    internal static void SuppressNativePadKey(object sender, KeyRoutedEventArgs args)
    {
        if (IsPadKey(args.OriginalKey) || IsPadKey(args.Key)) args.Handled = true;
    }

    private static bool IsPadKey(VirtualKey key) => (int)key is >= 195 and <= 218;
}

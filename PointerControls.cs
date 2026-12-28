using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace IWA;

// Keep cursor ownership local: text, scrolling, resize and drag surfaces keep their native cursors.
internal static class ClickableCursor
{
    private static InputSystemCursor? _hand;
    internal static InputCursor? For(bool enabled) =>
        enabled ? _hand ??= InputSystemCursor.Create(InputSystemCursorShape.Hand) : null;
}

internal sealed class PointerButton : Button
{
    internal PointerButton() : this(true) { }
    internal PointerButton(bool clickable)
    {
        if (!clickable) return;
        ProtectedCursor = ClickableCursor.For(IsEnabled);
        IsEnabledChanged += (_, _) => ProtectedCursor = ClickableCursor.For(IsEnabled);
    }
}

internal class PointerToggleButton : ToggleButton
{
    internal PointerToggleButton()
    {
        ProtectedCursor = ClickableCursor.For(IsEnabled);
        IsEnabledChanged += (_, _) => ProtectedCursor = ClickableCursor.For(IsEnabled);
    }
}

internal sealed class PointerLinkButton : HyperlinkButton
{
    internal PointerLinkButton()
    {
        ProtectedCursor = ClickableCursor.For(IsEnabled);
        IsEnabledChanged += (_, _) => ProtectedCursor = ClickableCursor.For(IsEnabled);
    }
}

internal sealed class PointerCheckBox : CheckBox
{
    internal PointerCheckBox()
    {
        ProtectedCursor = ClickableCursor.For(IsEnabled);
        IsEnabledChanged += (_, _) => ProtectedCursor = ClickableCursor.For(IsEnabled);
    }
}

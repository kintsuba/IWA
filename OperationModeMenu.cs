using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

internal static class OperationModeMenu
{
    // Shared inn/adventure entries; the current state is explicit in text and
    // accessible names, without adding a card or changing the game canvas.
    internal static void Add(MenuFlyout menu, Func<bool> canUtility, Action? toggleUtility,
        Action? toggleDebug, PadFlyoutMenu? pad = null)
    {
        var utility = new MenuFlyoutItem { FontFamily = UiFonts.For(FontRole.MenuItem),
            KeyboardAcceleratorTextOverride = "Ctrl+D" };
        var debug = new MenuFlyoutItem { FontFamily = UiFonts.For(FontRole.MenuItem),
            KeyboardAcceleratorTextOverride = "Ctrl+Shift+D" };
        AutomationProperties.SetAutomationId(utility, "ToggleUtilityMode");
        AutomationProperties.SetAutomationId(debug, "ToggleDebugMode");
        void Update()
        {
            utility.Text = NumericDisplay.Debug ? "ユーティリティ機能を適用中（デバッグ）" :
                NumericDisplay.UtilityEnabled ? "ユーティリティモードを解除" : "ユーティリティモードを有効にする";
            utility.IsEnabled = toggleUtility is not null && !NumericDisplay.Debug && canUtility();
            debug.Text = NumericDisplay.Debug ? "デバッグモードを解除" : "デバッグモードを有効にする";
            debug.IsEnabled = toggleDebug is not null;
            AutomationProperties.SetName(utility, utility.Text);
            AutomationProperties.SetName(debug, debug.Text);
        }
        void Bind(MenuFlyoutItem item, Action action)
        {
            if (pad is null) item.Click += (_, _) => action();
            else pad.Bind(item, action);
            menu.Items.Add(item);
        }
        Bind(utility, () => { if (!NumericDisplay.Debug && canUtility()) toggleUtility?.Invoke(); });
        Bind(debug, () => toggleDebug?.Invoke());
        menu.Opening += (_, _) => Update();
        Update();
    }
}

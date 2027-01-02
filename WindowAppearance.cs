using Microsoft.UI.System;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using WinUIEx;
using static IWA.LedgerTheme;

namespace IWA;

// All top-level REIWA windows use the same native caption and approved local
// icon. Keep the normal system caption when contrast themes are active.
internal static class WindowAppearance
{
    internal static void Apply(WindowEx window, FrameworkElement? root = null)
    {
        var icon = Path.Combine(AppContext.BaseDirectory, "REIWA.ico");
        if (File.Exists(icon)) window.AppWindow.SetIcon(icon);
        if (root is not null) root.RequestedTheme = DisplayTheme;
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;

        var titleBar = window.AppWindow.TitleBar;
        var themeSettings = ThemeSettings.CreateForWindowId(window.AppWindow.Id);
        void UpdateColors()
        {
            if (root is not null && root.RequestedTheme != DisplayTheme)
                root.RequestedTheme = DisplayTheme;
            if (themeSettings.HighContrast)
            {
                titleBar.ResetToDefault();
                return;
            }

            bool dark = DisplayTheme == ElementTheme.Dark;
            titleBar.BackgroundColor = titleBar.ButtonBackgroundColor = PlainSurface.Color;
            titleBar.ForegroundColor = titleBar.ButtonForegroundColor = Ink.Color;
            titleBar.InactiveBackgroundColor = titleBar.ButtonInactiveBackgroundColor = ColorFromRgb(dark ? 0x403D39u : 0xD8D5CEu);
            titleBar.InactiveForegroundColor = titleBar.ButtonInactiveForegroundColor = ColorFromRgb(dark ? 0xC9C4B9u : 0x625E56u);
            titleBar.ButtonHoverBackgroundColor = Seal.Color;
            titleBar.ButtonPressedBackgroundColor = Seal.Color;
            titleBar.ButtonHoverForegroundColor = titleBar.ButtonPressedForegroundColor = Ivory.Color;
        }

        long colorCallback = PlainSurface.RegisterPropertyChangedCallback(
            SolidColorBrush.ColorProperty, (_, _) => UpdateColors());
        long accentCallback = Seal.RegisterPropertyChangedCallback(
            SolidColorBrush.ColorProperty, (_, _) => UpdateColors());
        bool closed = false;
        void ContrastChanged(ThemeSettings sender, object args) => window.DispatcherQueue.TryEnqueue(() =>
        {
            if (!closed) UpdateColors();
        });
        themeSettings.Changed += ContrastChanged;
        window.Closed += (_, _) =>
        {
            closed = true;
            PlainSurface.UnregisterPropertyChangedCallback(SolidColorBrush.ColorProperty, colorCallback);
            Seal.UnregisterPropertyChangedCallback(SolidColorBrush.ColorProperty, accentCallback);
            themeSettings.Changed -= ContrastChanged;
        };
        UpdateColors();
    }
}

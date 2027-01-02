using System.Diagnostics;
using CommunityToolkit.WinUI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static IWA.LedgerTheme;

namespace IWA;

internal static class UpdateMenu
{
    private static ReleaseUpdate? available;
    private static event Action? Changed;
    private static bool active;

    internal static async Task CheckAsync()
    {
        try
        {
            available = await ReleaseUpdate.CheckAsync();
            if (available != null) Changed?.Invoke();
        }
        catch (Exception error) { Trace.TraceInformation("Update check: {0}", error.Message); }
    }

    internal static void Attach(Button button, MenuFlyout menu, PadFlyoutMenu? pad = null)
    {
        var icon = (UIElement)button.Content;
        var separator = new MenuFlyoutSeparator();
        var item = new MenuFlyoutItem
        {
            Text = "最新版に更新…", FontFamily = UiFonts.For(FontRole.MenuItem),
            FontWeight = FontWeights.SemiBold, Icon = new SymbolIcon(Symbol.Download)
        };
        if (!UseContrastTheme)
        {
            item.Foreground = UpdateInk;
            item.Resources["MenuFlyoutItemForegroundPointerOver"] = UpdateInk;
            item.Resources["MenuFlyoutItemForegroundPressed"] = UpdateInk;
        }
        AutomationProperties.SetAutomationId(item, "ReleaseUpdate");
        item.Loaded += (_, _) =>
        {
            // WinUI centers the line box, leaving the Mincho glyphs above the download icon.
            if (item.FontFamily.Source == "Yu Mincho" && item.FindDescendant("TextBlock") is TextBlock label)
                label.RenderTransform = new TranslateTransform { Y = 2 };
        };
        void Refresh()
        {
            if (available != null && !menu.Items.Contains(item))
            {
                button.Content = null;
                var badge = new InfoBadge { Width = 8, Height = 8, Background = Brush(0xFF796B),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, -3, -4, 0), IsHitTestVisible = false };
                button.Content = new Grid { Children = { icon, badge } };
                AutomationProperties.SetHelpText(button, "最新版に更新できます");
                menu.Items.Add(separator);
                menu.Items.Add(item);
            }
            else if (available == null && menu.Items.Remove(item))
            {
                menu.Items.Remove(separator);
                ((Grid)button.Content).Children.Clear();
                button.Content = icon;
                AutomationProperties.SetHelpText(button, "");
            }
        }
        void Open() => _ = ShowAsync(button);
        if (pad != null) pad.Bind(item, Open);
        else item.Click += (_, _) => Open();
        button.Loaded += (_, _) => { Changed += Refresh; Refresh(); };
        button.Unloaded += (_, _) => Changed -= Refresh;
    }

    private static async Task ShowAsync(Button button)
    {
        if (active || available is not { } update || button.XamlRoot is not { } root) return;
        active = true;
        try
        {
            var dialog = new CenteredActionDialog
            {
                XamlRoot = root, Title = "最新版に更新",
                Content = $"REIWA {update.Version}（約{Math.Ceiling(update.Size / 1e6)} MB）をダウンロードします。\nゲーム終了後に更新するので、今のプレイは続けられます。",
                PrimaryButtonText = "ダウンロード", CloseButtonText = "キャンセル", DefaultButton = ContentDialogButton.Close
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            using var cancel = new CancellationTokenSource();
            var progress = new CenteredActionDialog { XamlRoot = root, Title = "更新を準備しています",
                Content = new ProgressBar { IsIndeterminate = true }, CloseButtonText = "キャンセル" };
            progress.Closing += (_, _) => cancel.Cancel();
            var shown = progress.ShowAsync();
            try
            {
                await update.PrepareAsync(cancel.Token);
                available = null;
                Changed?.Invoke();
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return; }
            finally { progress.Hide(); await shown; }
            if (button.IsLoaded) App.UpdateNotice("ゲーム終了後に更新します。");
        }
        catch (Exception error)
        {
            if (button.IsLoaded) App.UpdateNotice("更新を準備できませんでした。", error);
        }
        finally { active = false; }
    }
}

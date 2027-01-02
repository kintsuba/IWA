using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace IWA;

public sealed partial class App : Application
{
    private Window? window;
    private AppNotificationManager? notificationManager;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // The release launcher obtains explicit consent. A direct App/IWA.exe
        // start cannot silently bypass it, even with an incomplete ZIP.
#if REIWA_DISTRIBUTION
        {
#else
        if (File.Exists(DistributionTerms.TermsPath(AppContext.BaseDirectory)))
        {
#endif
            bool accepted = false;
            try { accepted = DistributionTerms.IsAccepted(AppContext.BaseDirectory, DistributionTerms.DefaultReceiptDirectory); }
            catch (Exception error) { Trace.TraceWarning("Could not check distribution terms: {0}", error); }
            if (!accepted)
            {
                MessageBox(0, "配布版の利用条件を確認するため、CardWirth REIWA.exe から起動してください。",
                    "CardWirth REIWA - 利用条件", 0x40);
                Exit();
                return;
            }
        }
#if !REIWA_DISTRIBUTION
        // An explicitly launched diagnostic window neither opens an inn nor sends game commands.
        if (Environment.GetEnvironmentVariable("IWA_GAMEPAD_DIAGNOSTIC_LOG") is { Length: > 0 } logPath)
        {
            LedgerTheme.InstallPopupResources(Resources);
            window = new GamepadDiagnosticWindow(logPath);
            window.Activate();
            return;
        }
#endif
        EngineConnection.PinExecutable();
        LedgerTheme.InstallPopupResources(Resources);
        window = new MainWindow();
        window.Closed += (_, _) => UnregisterNotifications();
        window.Activate();
        _ = UpdateMenu.CheckAsync();
    }

    internal static void UpdateNotice(string message, Exception? error = null) =>
        ((Current as App)?.window as MainWindow)?.UpdateNotice(message, error);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int MessageBox(nint window, string text, string caption, uint type);

    internal bool NotifyScreenshotSaved(string path)
    {
        try
        {
            if (notificationManager is null)
            {
                var manager = AppNotificationManager.Default;
                manager.NotificationInvoked += OnNotificationInvoked;
                try { manager.Register(); }
                catch
                {
                    manager.NotificationInvoked -= OnNotificationInvoked;
                    throw;
                }
                notificationManager = manager;
            }

            if (notificationManager.Setting != AppNotificationSetting.Enabled) return false;
            var notification = new AppNotificationBuilder()
                .AddText("スクリーンショットを保存しました")
                .AddText(Path.GetFileName(path))
                .SetInlineImage(new Uri(path))
                .MuteAudio()
                .BuildNotification();
            notificationManager.Show(notification);
            return notification.Id != 0;
        }
        catch (Exception error)
        {
            Trace.TraceWarning("Could not show the screenshot notification: {0}", error);
            return false;
        }
    }

    private void OnNotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args) =>
        window?.DispatcherQueue.TryEnqueue(() => window?.Activate());

    private void UnregisterNotifications()
    {
        if (notificationManager is not { } manager) return;
        notificationManager = null;
        manager.NotificationInvoked -= OnNotificationInvoked;
        try { manager.Unregister(); }
        catch (Exception error) { Trace.TraceWarning("Could not unregister notifications: {0}", error); }
    }
}

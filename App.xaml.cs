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
        EngineConnection.PinExecutable();
        LedgerTheme.InstallPopupResources(Resources);
        window = new MainWindow();
        window.Closed += (_, _) => UnregisterNotifications();
        window.Activate();
    }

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

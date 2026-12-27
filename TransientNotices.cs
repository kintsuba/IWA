using CommunityToolkit.WinUI.Behaviors;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Xaml.Interactivity;

namespace IWA;

// A single passive, in-window host. Canvas is deliberately outside the normal
// screen layout: opening/closing an InfoBar must never resize lists or footers.
internal sealed class TransientNotices : Canvas
{
    private readonly InfoBar _bar = new()
    {
        IsOpen = false, IsClosable = false, IsTabStop = false,
        FontFamily = UiFonts.For(FontRole.Status), FontSize = UiFonts.Size(FontRole.Status, 14),
        CornerRadius = new CornerRadius(6)
    };
    private readonly Border _backing = new() { CornerRadius = new CornerRadius(6) };
    private readonly NotificationBehavior _behavior = new();
    private bool _loaded;
    private double _bottomInset = 88;

    internal TransientNotices()
    {
        IsHitTestVisible = false;
        AutomationProperties.SetAutomationId(_bar, "TransientNotice");
        AutomationProperties.SetLiveSetting(_bar, AutomationLiveSetting.Polite);
        _backing.Child = _bar;
        Children.Add(_backing);
        Interaction.GetBehaviors(_bar).Add(_behavior);
        SizeChanged += (_, _) => PositionBar();
        _backing.SizeChanged += (_, _) => PositionBar();
        _bar.Loaded += (_, _) => ApplyNoticeFont();
        _bar.RegisterPropertyChangedCallback(InfoBar.IsOpenProperty, (_, _) =>
        {
            // The default informational severity brush is translucent: on a
            // light scenario image it can make dark-mode white text unreadable.
            // Underlay the native severity colors with an opaque theme surface.
            _backing.Background = _bar.IsOpen ? LedgerTheme.PopupPaper : null;
            if (_bar.IsOpen) DispatcherQueue.TryEnqueue(ApplyNoticeFont);
        });
        Loaded += (_, _) => _loaded = true;
        Unloaded += (_, _) =>
        {
            Clear();
            _loaded = false;
        };
    }

    internal void Show(string message, InfoBarSeverity severity)
    {
        if (!_loaded || !IsLoaded || !_behavior.Attached || string.IsNullOrWhiteSpace(message)) return;
        if (severity is not (InfoBarSeverity.Informational or InfoBarSeverity.Success))
            throw new ArgumentOutOfRangeException(nameof(severity), "Only transient information and success notices may be shown.");
        _behavior.Show(new Notification
        {
            Message = message, Severity = severity, Duration = TimeSpan.FromSeconds(3.5)
        });
        PositionBar();
    }

    internal void SetBottomInset(double value)
    {
        _bottomInset = value;
        PositionBar();
    }

    internal void Clear()
    {
        if (_loaded && _behavior.Attached) _behavior.Clear();
    }

    // WinUI's InfoBar template fixes the message font at 14 by default and
    // ignores the control's FontSize. Respect REIWA's status-font setting
    // while keeping the native severity colors, icon and accessibility peer.
    private void ApplyNoticeFont()
    {
        if (!_bar.IsLoaded) return;
        static FrameworkElement? Find(DependencyObject root, string name)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is FrameworkElement element && element.Name == name) return element;
                if (Find(child, name) is { } found) return found;
            }
            return null;
        }
        if (Find(_bar, "Message") is TextBlock message)
        {
            message.FontSize = _bar.FontSize;
            message.FontFamily = _bar.FontFamily;
        }
        if (Find(_bar, "StandardIconArea") is { } area) area.VerticalAlignment = VerticalAlignment.Center;
        foreach (string name in new[] { "IconBackground", "StandardIcon" })
        {
            if (Find(_bar, name) is not TextBlock icon) continue;
            icon.Margin = new Thickness(icon.Margin.Left, 0, icon.Margin.Right, 0);
            icon.VerticalAlignment = VerticalAlignment.Center;
        }
    }

    // BehaviorBase exposes its attachment state to derived behaviors only.
    private sealed class NotificationBehavior : StackedNotificationsBehavior
    {
        internal bool Attached => IsAttached;
    }

    private void PositionBar()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        _bar.MaxWidth = Math.Max(1, Math.Min(520, ActualWidth - 32));
        SetLeft(_backing, Math.Max(0, (ActualWidth - _backing.ActualWidth) / 2));
        // This Canvas is in the screen's row, above the separate status row.
        // Reserve the board's action row. Formation has no bottom action row,
        // so its notice can sit just above the app's status bar.
        SetTop(_backing, Math.Max(0, ActualHeight - _backing.ActualHeight - _bottomInset));
    }
}

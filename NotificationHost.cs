using CommunityToolkit.WinUI;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media;
using CommunityToolkit.WinUI.Behaviors;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Xaml.Interactivity;

namespace IWA;

// A single in-window host. Canvas is deliberately outside the normal
// screen layout: opening/closing an InfoBar must never resize lists or footers.
internal sealed class NotificationHost : Canvas
{
    private readonly InfoBar _bar = new()
    {
        IsOpen = false, IsClosable = true, IsTabStop = false,
        FontFamily = UiFonts.For(FontRole.Status), FontSize = UiFonts.Size(FontRole.Status, 14),
        CornerRadius = new CornerRadius(6)
    };
    private readonly Border _backing = new() { CornerRadius = new CornerRadius(6) };
    private readonly NotificationBehavior _behavior = new();
    private sealed record Entry(string Message, InfoBarSeverity Severity, string Title, Exception? Error, string Key);
    private static readonly ConditionalWeakTable<FrameworkElement, NotificationHost> Hosts = new();
    private readonly List<Entry> _pending = [];
    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
    private Entry? _current;
    private Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase? _detailsFlyout;
    private FrameworkElement? _screen;
    private bool _loaded, _minimized, _suppressClosed;
    private const double CornerInset = 24;

    internal NotificationHost()
    {
        // No Canvas background: only the visible notification receives input.
        _backing.IsHitTestVisible = false;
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
            _backing.IsHitTestVisible = _bar.IsOpen;
            if (_bar.IsOpen) DispatcherQueue.TryEnqueue(ApplyNoticeFont);
            else { _detailsFlyout?.Hide(); _detailsFlyout = null; }
        });
        _bar.Closed += (_, _) =>
        {
            if (_suppressClosed) return;
            _current = null;
            DispatcherQueue.TryEnqueue(Pump);
        };
        Loaded += (_, _) =>
        {
            _loaded = true;
            DispatcherQueue.TryEnqueue(Pump);
        };
        Unloaded += (_, _) =>
        {
            Clear();
            _loaded = false;
        };
    }

    // A root identifies the lifetime of its notifications. A late callback
    // from an unloaded page cannot publish into the next one.
    internal void SetScreen(FrameworkElement screen)
    {
        if (_screen is not null)
        {
            _screen.LayoutUpdated -= ScreenLayoutUpdated;
            Hosts.Remove(_screen);
        }
        Clear();
        _seen.Clear();
        _screen = screen;
        Hosts.Add(screen, this);
        screen.LayoutUpdated += ScreenLayoutUpdated;
        PositionBar();
    }

    private void ScreenLayoutUpdated(object? sender, object args)
    {
        if (_bar.IsOpen) PositionBar();
    }

    internal static void Report(FrameworkElement source, string message, InfoBarSeverity severity,
        string title = "", Exception? error = null, string? onceKey = null)
    {
        for (DependencyObject? element = source; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (element is FrameworkElement candidate && Hosts.TryGetValue(candidate, out var host)
                && ReferenceEquals(host._screen, candidate))
            {
                host.Show(message, severity, title, error, onceKey);
                return;
            }
        }
    }

    internal void Show(string message, InfoBarSeverity severity, string title = "",
        Exception? error = null, string? onceKey = null)
    {
        if (string.IsNullOrWhiteSpace(message) || (_minimized && severity != InfoBarSeverity.Error)) return;
        string key = $"{severity}:{title}:{message}:{onceKey}";
        if (onceKey is not null && _seen.Contains(key)) return;
        if (_current?.Key == key || _pending.Any(n => n.Key == key)) return;
        var entry = new Entry(message, severity, title, error, key);
        if (severity == InfoBarSeverity.Error)
        {
            int index = _pending.FindIndex(n => n.Severity != InfoBarSeverity.Error);
            _pending.Insert(index < 0 ? _pending.Count : index, entry);
            if (_current is { Severity: not InfoBarSeverity.Error })
            {
                CloseCurrent();
            }
        }
        else
        {
            // Avoid unbounded material warnings on fast-forward.
            if (_pending.Count(n => n.Severity != InfoBarSeverity.Error) >= 8) return;
            _pending.Add(entry);
        }
        if (onceKey is not null) _seen.Add(key);
        Pump();
    }

    private void Pump()
    {
        if (!_loaded || !IsLoaded || !_behavior.Attached || _current is not null || _bar.IsOpen || _pending.Count == 0) return;
        if (_minimized) return;
        _current = _pending[0];
        _pending.RemoveAt(0);
        AutomationProperties.SetLiveSetting(_bar, _current.Severity == InfoBarSeverity.Error
            ? AutomationLiveSetting.Assertive : AutomationLiveSetting.Polite);
        var detailButton = _current.Error is null ? null : ErrorMessages.Details(_current.Error);
        _detailsFlyout = detailButton?.Flyout;
        _bar.ActionButton = detailButton;
        _behavior.Show(new Notification
        {
            Title = _current.Title, Message = _current.Message, Severity = _current.Severity,
            ActionButton = _bar.ActionButton,
            Duration = _current.Severity == InfoBarSeverity.Error ? null
                : TimeSpan.FromSeconds(new Windows.UI.ViewManagement.UISettings().MessageDuration)
        });
        PositionBar();
    }

    internal void SetMinimized(bool minimized)
    {
        if (_minimized == minimized) return;
        _minimized = minimized;
        if (minimized)
        {
            _pending.RemoveAll(n => n.Severity != InfoBarSeverity.Error);
            if (_current is { Severity: not InfoBarSeverity.Error }) CloseCurrent();
        }
        else Pump();
    }

    private void CloseCurrent()
    {
        _suppressClosed = true;
        try { if (_loaded && _behavior.Attached) _behavior.Clear(); }
        finally { _suppressClosed = false; _current = null; }
    }

    internal void Clear()
    {
        _pending.Clear();
        CloseCurrent();
    }

    // WinUI's InfoBar template fixes the message font at 14 by default and
    // ignores the control's FontSize. Respect REIWA's status-font setting
    // while keeping the native severity colors, icon and accessibility peer.
    private void ApplyNoticeFont()
    {
        if (!_bar.IsLoaded) return;
        bool single = string.IsNullOrEmpty(_bar.Title) && _bar.ActionButton is null;
        foreach (string part in new[] { "Message", "Title" })
            if (_bar.FindDescendant(part) is TextBlock message)
            {
                message.FontSize = _bar.FontSize;
                message.FontFamily = _bar.FontFamily;
                // Mincho ink lies higher than the native InfoBar line box.
                // Match the visible message to the centered severity/close icons.
                double shift = single && part == "Message" && message.FontFamily.Source == "Yu Mincho"
                    ? Math.Round(message.FontSize * .28, 1) : 0;
                if (message.RenderTransform is not TranslateTransform offset || offset.Y != shift)
                    message.RenderTransform = new TranslateTransform { Y = shift };
            }
        if (_bar.FindDescendant("StandardIconArea") is { } area) area.VerticalAlignment = VerticalAlignment.Center;
        if (_bar.FindDescendant("CloseButton") is Button close)
        {
            close.VerticalAlignment = single ? VerticalAlignment.Center : VerticalAlignment.Top;
            if (single) close.Margin = new Thickness(close.Margin.Left, 0, close.Margin.Right, 0);
        }
        foreach (string name in new[] { "IconBackground", "StandardIcon" })
        {
            if (_bar.FindDescendant(name) is not TextBlock icon) continue;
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
        var transform = TransformToVisual(null);
        var origin = transform.TransformPoint(new Windows.Foundation.Point(0, 0));
        var unit = transform.TransformPoint(new Windows.Foundation.Point(0, 1));
        double scale = Math.Clamp(Math.Abs(unit.Y - origin.Y), .4, 1);
        double font = UiFonts.Size(FontRole.Status, 14) / scale;
        if (Math.Abs(_bar.FontSize - font) > .1)
        {
            _bar.FontSize = font;
            ApplyNoticeFont();
        }
        // The lower-right anchor never changes with dialogue, battle, party size,
        // or available space. Compensate for HeightFitViewport scaling so the
        // 24 epx margin is constant even on compact windows.
        double margin = CornerInset / scale;
        _bar.MaxWidth = Math.Max(1, Math.Min(520 / scale, ActualWidth - 2 * margin));
        double x = Math.Max(0, ActualWidth - _backing.ActualWidth - margin);
        if (Math.Abs(GetLeft(_backing) - x) > .1 || double.IsNaN(GetLeft(_backing))) SetLeft(_backing, x);

        // The host is in the content row above the main status bar. Adventure
        // has its own status bar; screens with an action footer anchor above it
        // so the notification cannot cover the primary action.
        FrameworkElement? footer = _screen switch
        {
            AdventureScreen adventure => adventure.NotificationFooter,
            ScenarioBoard board => board.NotificationFooter,
            InnSnapshotScreen snapshots => snapshots.NotificationFooter,
            RegistrationScreen registration => registration.NotificationFooter,
            _ => null
        };
        double bottom = footer is { IsLoaded: true, Visibility: Visibility.Visible, ActualHeight: > 0 }
            ? Math.Min(ActualHeight, footer.TransformToVisual(this)
                .TransformPoint(new Windows.Foundation.Point(0, 0)).Y) : ActualHeight;
        double y = bottom - _backing.ActualHeight - margin;
        y = Math.Clamp(y, 0, Math.Max(0, ActualHeight - _backing.ActualHeight));
        if (Math.Abs(GetTop(_backing) - y) > .1 || double.IsNaN(GetTop(_backing))) SetTop(_backing, y);
    }
}

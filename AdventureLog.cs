using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class AdventureLog
{
    private enum Kind { Dialogue, Reply, Battle }
    private readonly List<(string Text, Kind Kind, AdventureMessage? Message)> _entries = [];
    private static readonly SolidColorBrush Gold = Brush(0xE6C48E);
    private Action? _padClose;
    private ScrollViewer? _padScroll;
    internal bool PadOpen => _padClose is not null;
    internal bool HandlePad(PadAction action)
    {
        if (_padClose is null) return false;
        if (action is PadAction.Back or PadAction.Accept or PadAction.Log) _padClose();
        else if (_padScroll is { } scroll && action is PadAction.Up or PadAction.Down or PadAction.ScrollUp or PadAction.ScrollDown)
            PadNavigation.Scroll(scroll, action is PadAction.Up or PadAction.ScrollUp ? -1 : 1);
        return true;
    }

    internal void Add(string? message, string? choice = null)
    {
        if (!string.IsNullOrWhiteSpace(choice)) _entries.Add((choice, Kind.Reply, null));
        if (!string.IsNullOrWhiteSpace(message)) _entries.Add((message.TrimEnd().TrimStart('\r', '\n'), Kind.Dialogue, null));
    }

    internal void AddMessage(AdventureMessage message)
    {
        if (!string.IsNullOrWhiteSpace(message.Text)) _entries.Add((message.Text, Kind.Dialogue, message.ForLog()));
    }

    internal static bool ShouldCloseOnWheel(int delta, double distanceToEnd, long elapsed)
        => delta < 0 && distanceToEnd <= 0.5 && elapsed >= 180;

    internal void Clear() => _entries.Clear();
    internal void AddBattle(string action) => _entries.Add((action, Kind.Battle, null));

    internal async Task ShowAsync(Grid host, UIElement dialogue)
    {
        if (host.XamlRoot is not { } root) return;
        var previousFocus = FocusManager.GetFocusedElement(root) as Control;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Close() => finished.TrySetResult();

        var text = new RichTextBlock
        {
            FontFamily = UiFonts.For(FontRole.Dialog), FontSize = UiFonts.Size(FontRole.Dialog, 20),
            Foreground = Ivory, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
            Margin = new Thickness(0, 8, 16, 16)
        };
        AutomationProperties.SetAutomationId(text, "AdventureLogText");
        void AddLine(string value, Kind kind, AdventureMessage? message = null)
        {
            var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, kind == Kind.Dialogue ? 14 : 8) };
            if (message is not null) message.AppendInlines(paragraph.Inlines, text.FontSize, trim: true);
            else paragraph.Inlines.Add(new Run
            {
                Text = (kind == Kind.Reply ? "›  " : "") + value,
                Foreground = kind == Kind.Dialogue ? Ivory : Gold,
                FontSize = UiFonts.Size(FontRole.Dialog, kind == Kind.Battle ? 16 : kind == Kind.Reply ? 18 : 20)
            });
            text.Blocks.Add(paragraph);
        }
        if (_entries.Count == 0) AddLine("まだ記録がありません。", Kind.Dialogue);
        else foreach (var (value, kind, message) in _entries) AddLine(value, kind, message);

        var scroll = new ScrollViewer
        {
            Content = text, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        AutomationProperties.SetAutomationId(scroll, "AdventureLogScroll");
        AutomationProperties.SetName(scroll, "会話ログの本文");

        var close = DismissIconButton(Close);
        close.Foreground = Ivory;
        close.FocusVisualPrimaryBrush = Gold;
        var title = Text("会話ログ", PageTitleSize, Gold, role: FontRole.Heading);
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        var header = new Grid { ColumnSpacing = 12, MinHeight = 56 };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(title);
        Grid.SetColumn(close, 1);
        header.Children.Add(close);
        var page = new Grid
        {
            MaxWidth = 800, HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(20, 4, 20, 12)
        };
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.RowDefinitions.Add(new RowDefinition());
        page.Children.Add(new Border
        {
            BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(140, 179, 144, 99)),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 0, 0, 2),
            Child = header
        });
        Grid.SetRow(scroll, 1);
        page.Children.Add(scroll);

        var overlay = new Grid
        {
            RequestedTheme = ElementTheme.Dark,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(229, 49, 43, 39)),
            TabFocusNavigation = KeyboardNavigationMode.Cycle
        };
        AutomationProperties.SetName(overlay, "会話ログ");
        AutomationProperties.SetAutomationId(overlay, "AdventureLogDialog");
        Grid.SetRowSpan(overlay, Math.Max(1, host.RowDefinitions.Count));
        overlay.Children.Add(page);
        overlay.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (VirtualKey.Escape or VirtualKey.F5)) return;
            e.Handled = true;
            if (!e.KeyStatus.WasKeyDown) Close();
        };
        overlay.AddHandler(UIElement.RightTappedEvent, new RightTappedEventHandler((_, e) =>
        {
            e.Handled = true;
            Close();
        }), handledEventsToo: true);

        // A touchpad burst that arrives at the bottom is still one gesture, not an extra turn.
        long lastScroll = long.MinValue / 2;
        bool initialPlacementDone = false;
        scroll.ViewChanged += (_, _) => lastScroll = Environment.TickCount64;
        overlay.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, e) =>
        {
            var wheel = e.GetCurrentPoint(overlay).Properties;
            if (wheel.IsHorizontalMouseWheel || wheel.MouseWheelDelta == 0) return;

            long now = Environment.TickCount64;
            bool closeAtEnd = initialPlacementDone && ShouldCloseOnWheel(wheel.MouseWheelDelta,
                scroll.ScrollableHeight - scroll.VerticalOffset, now - lastScroll);
            lastScroll = now;
            if (!closeAtEnd) return;

            e.Handled = true;
            Close();
        }), handledEventsToo: true);
        overlay.Unloaded += (_, _) => Close();

        // Wait for initial layout and position once; never override the reader's scroll afterward.
        void ShowLatest(object? sender, object? args)
        {
            if (scroll.ViewportHeight <= 0 || scroll.ExtentHeight <= 0) return;
            if (scroll.ScrollableHeight - scroll.VerticalOffset > 0.5 &&
                !scroll.ChangeView(null, scroll.ScrollableHeight, null, disableAnimation: true)) return;
            initialPlacementDone = true;
            scroll.LayoutUpdated -= ShowLatest;
        }
        overlay.Loaded += (_, _) =>
        {
            close.Focus(FocusState.Programmatic);
            scroll.LayoutUpdated += ShowLatest;
            scroll.UpdateLayout();
            ShowLatest(null, null);
        };

        double dialogueOpacity = dialogue.Opacity;
        _padClose = Close; _padScroll = scroll;
        host.Children.Add(overlay);
        dialogue.Opacity = 0;
        try { await finished.Task; }
        finally
        {
            _padClose = null; _padScroll = null;
            scroll.LayoutUpdated -= ShowLatest;
            host.Children.Remove(overlay);
            dialogue.Opacity = dialogueOpacity;
            if (host.XamlRoot == root && previousFocus is { IsLoaded: true, IsEnabled: true })
                previousFocus.Focus(FocusState.Programmatic);
        }
    }
}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class CardScreenLayout : Grid
{
    internal CardNamePreview CardNames { get; } = new();
}

internal sealed class CardNamePreview : Canvas
{
    private readonly TextBlock _caption = CardFace.Caption("");
    private readonly TextBlock _shortcut = Text("F2", 11, Ink, role: FontRole.Status);
    private readonly Border _band;
    private readonly List<ScrollViewer> _scrollers = [];
    private readonly HashSet<ScrollViewer> _scrolling = [];
    private CardFace? _hovered;
    private CardFace? _focused;
    private CardFace? _active;
    private Point _pointer;
    private BandLayout? _displayed;
    private bool _refreshQueued;
    private double _textWidth;

    internal CardNamePreview()
    {
        IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(_caption, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(_shortcut, AccessibilityView.Raw);
        _shortcut.Margin = new Thickness(6, 0, 0, 0);
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_shortcut, 1);
        row.Children.Add(_caption);
        row.Children.Add(_shortcut);
        _band = new Border
        {
            Child = row, Padding = new Thickness(3, 0, 3, 0), BorderThickness = new Thickness(0, 0, 0, 1),
            Visibility = Visibility.Collapsed
        };
        Children.Add(_band);
        SizeChanged += (_, _) => _hovered?.SetHover(false);
    }

    internal static CardNamePreview? Find(CardFace face)
    {
        for (DependencyObject? parent = face; parent is not null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is CardScreenLayout layout) return layout.CardNames;
        return null;
    }

    internal void Hover(CardFace face, Point position)
    {
        _pointer = position;
        if (_hovered == face) return;
        _hovered = face;
        UpdateActive();
    }

    internal void Leave(CardFace face)
    {
        if (_hovered != face) return;
        _hovered = null;
        UpdateActive();
    }

    internal void Focus(CardFace face)
    {
        _focused = face;
        _hovered?.SetHover(false);
        UpdateActive();
    }

    internal void Blur(CardFace face)
    {
        if (_focused != face) return;
        _focused = null;
        UpdateActive();
    }

    internal void CaptionChanged(CardFace face)
    {
        if (_active == face) Refresh();
    }

    internal void Clear()
    {
        _focused?.SetFocus(false);
        _hovered?.SetHover(false);
    }

    private void UpdateActive()
    {
        var next = _hovered ?? _focused;
        if (_active != next)
        {
            Hide();
            foreach (var scroll in _scrollers) scroll.ViewChanged -= Scrolled;
            _scrollers.Clear();
            _scrolling.Clear();
            if (_active is not null) LayoutUpdated -= Reposition;
            _active = next;
            if (next is not null)
            {
                LayoutUpdated += Reposition;
                for (var parent = VisualTreeHelper.GetParent(next); parent is not null;
                    parent = VisualTreeHelper.GetParent(parent))
                {
                    if (parent is not ScrollViewer scroll) continue;
                    _scrollers.Add(scroll);
                    scroll.ViewChanged += Scrolled;
                }
            }
        }
        Refresh();
    }

    private void Reposition(object? sender, object args)
    {
        if (_refreshQueued) return;
        _refreshQueued = DispatcherQueue.TryEnqueue(() =>
        {
            _refreshQueued = false;
            Refresh();
        });
    }

    private void Scrolled(object? sender, ScrollViewerViewChangedEventArgs args)
    {
        var scroll = (ScrollViewer)sender!;
        if (args.IsIntermediate) _scrolling.Add(scroll);
        else _scrolling.Remove(scroll);
        Refresh();
    }

    private Rect Bounds(FrameworkElement element) => element.TransformToVisual(this)
        .TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    private void Refresh()
    {
        if (_active is not { } face || face.XamlRoot is null || face.XamlRoot != XamlRoot || _scrolling.Count > 0)
        {
            Hide();
            return;
        }
        var screen = new Rect(0, 0, ActualWidth, ActualHeight);
        var visible = screen;
        for (var parent = VisualTreeHelper.GetParent(face); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is ScrollContentPresenter viewport) visible.Intersect(Bounds(viewport));
        if (face == _hovered && (!visible.Contains(_pointer) || !Bounds(face).Contains(_pointer)))
        {
            face.SetHover(false);
            return;
        }

        var anchor = Bounds(face.NameBand);
        if (!face.NameNeedsExpansion || anchor.Width <= 0 || anchor.Height <= 0 ||
            visible.IsEmpty || anchor.Right <= visible.Left || anchor.Left >= visible.Right ||
            anchor.Top < visible.Top || anchor.Bottom > visible.Bottom)
        {
            Hide();
            return;
        }

        // The card may itself be in a Viewbox. Use the same rendered type size in the overlay.
        double scale = anchor.Height / face.NameBand.ActualHeight;
        double fontSize = face.CaptionSize * scale;
        if (_caption.Text != face.CaptionText || _caption.FontSize != fontSize)
        {
            _caption.Text = face.CaptionText;
            _caption.FontSize = fontSize;
            _caption.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _textWidth = _caption.DesiredSize.Width;
        }
        double width = Math.Ceiling(_textWidth) + _band.Padding.Left + _band.Padding.Right + 2;
        var horizontal = width <= visible.Width ? visible : screen;
        bool overflow = width > horizontal.Width;
        width = Math.Min(width, horizontal.Width);
        double left = Math.Clamp(anchor.Left + (anchor.Width - width) / 2, horizontal.Left, horizontal.Right - width);

        // Keep the selected card's top-corner action visible while its full name is open.
        bool besideCaptionAction = face.CaptionActionHeight > 0;
        double top = anchor.Top;
        if (besideCaptionAction)
        {
            const double gap = 2;
            double above = anchor.Top - anchor.Height - gap;
            double below = Bounds(face).Top + face.CaptionActionHeight * scale + gap;
            top = above >= visible.Top ? above : Math.Max(anchor.Bottom, below);
            if (top + anchor.Height > visible.Bottom)
            {
                Hide();
                return;
            }
        }
        var display = new BandLayout(new Rect(left, top, width, anchor.Height), fontSize,
            LedgerTheme.CaptionPaper, LedgerTheme.Ink, face == _focused, overflow);
        if (_displayed == display) return;
        _displayed = display;
        _caption.Foreground = display.Foreground;
        _shortcut.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
        _band.Background = display.Background;
        _band.BorderBrush = display.Focused ? Selection : Edge;
        _band.Width = width;
        _band.Height = anchor.Height;
        SetLeft(_band, left);
        SetTop(_band, anchor.Top);
        _band.Visibility = Visibility.Visible;
        face.ShowInlineCaption(besideCaptionAction);
    }

    private void Hide()
    {
        if (_displayed is null) return;
        _displayed = null;
        _band.Visibility = Visibility.Collapsed;
        _active?.ShowInlineCaption(true);
    }

    internal void ShowFullName(KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_displayed is not { Overflow: true } || _active is not { } face) return;
        args.Handled = true;
        var fullName = CardFace.Caption(face.FullName);
        fullName.TextWrapping = TextWrapping.Wrap;
        fullName.TextTrimming = TextTrimming.None;
        fullName.TextAlignment = TextAlignment.Left;
        fullName.IsTextSelectionEnabled = true;
        AutomationProperties.SetAutomationId(fullName, "FullCardName");
        var flyout = new Flyout
        {
            Placement = FlyoutPlacementMode.Top,
            Content = new ScrollViewer
            {
                Width = Math.Clamp(ActualWidth - 80, 160, 420),
                MaxHeight = Math.Clamp(ActualHeight - 100, 90, 240),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = fullName
            }
        };
        flyout.ShowAt(face);
    }

    private readonly record struct BandLayout(Rect Bounds, double FontSize, Brush Background,
        Brush Foreground, bool Focused, bool Overflow);
}

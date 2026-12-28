using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class DetailInspector
{
    private const double TooltipWidth = 315;
    private const double TooltipHeight = 220;
    private const double TooltipInset = 10;
    private const double TooltipGap = 10;

    private readonly Grid _tooltipOverlay = new() { Visibility = Visibility.Collapsed };
    private readonly Canvas _tooltipLayer = new();
    private readonly Border _tooltipCard = new();
    private readonly Polygon _tooltipPointer = new() { IsHitTestVisible = false };
    private readonly ScrollViewer _tooltipScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

    private InspectorCard[]? _tooltipCards;
    private Func<int, FrameworkElement?>? _tooltipAnchors;
    private FrameworkElement? _tooltipOrigin;
    private Control? _tooltipFocus;
    private FocusState _tooltipFocusState;
    private Rect _lastAnchor;
    private (Rect Anchor, double Width, double Height)? _lastPlacement;
    private int _tooltipSelected;

    private void InitializeCardTooltip()
    {
        // Transparent, but clickable: a dismissal must never hit a card or choose a target behind it.
        var backdrop = new Border { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        backdrop.Tapped += (_, e) => { e.Handled = true; DismissCardTooltip(); };
        backdrop.RightTapped += (_, e) =>
        {
            e.Handled = true;
            SwitchOrDismissCardTooltip(e.GetPosition(this));
        };
        _tooltipOverlay.TabFocusNavigation = KeyboardNavigationMode.Cycle;
        _tooltipOverlay.Children.Add(backdrop);
        _tooltipOverlay.Children.Add(_tooltipLayer);
        _tooltipLayer.Children.Add(_tooltipCard);
        _tooltipLayer.Children.Add(_tooltipPointer);
        Children.Add(_tooltipOverlay);
        AutomationProperties.SetAutomationId(_tooltipCard, "CardTooltip");
        _tooltipPointer.Fill = InspectorPaper;
        _tooltipPointer.Stroke = Edge;
        _tooltipPointer.StrokeThickness = 1;
        _tooltipOverlay.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape) return;
            e.Handled = true;
            DismissCardTooltip();
        };
        _tooltipOverlay.AddHandler(RightTappedEvent, new RightTappedEventHandler((_, e) =>
        {
            if (e.Handled) return;
            e.Handled = true;
            DismissCardTooltip();
        }), true);

        // A reading surface, not a miniature card browser: the card's name comes first.
        _tooltipScroll.IsTabStop = true;
        _tooltipScroll.UseSystemFocusVisuals = false;
        AutomationProperties.SetAutomationId(_tooltipScroll, "CardTooltipContent");
        AutomationProperties.SetHelpText(_tooltipScroll, "Escapeキーで閉じる");
        _tooltipCard.Child = _tooltipScroll;
        _tooltipCard.Padding = new Thickness(12, 9, 12, 10);
        _tooltipCard.Background = InspectorPaper;
        _tooltipCard.BorderBrush = Edge;
        _tooltipCard.BorderThickness = new Thickness(1);
        _tooltipCard.CornerRadius = new CornerRadius(6);
        // The game and inventory reflow at different widths. Anchor after each arrange, not only at SizeChanged.
        LayoutUpdated += (_, _) => PlaceCardTooltip();
    }

    internal static bool ShowCards(FrameworkElement anchor, IReadOnlyList<InspectorCard> cards, int selected,
        Func<int, FrameworkElement?>? anchors = null)
    {
        if (Find(anchor) is not { } host || selected < 0 || selected >= cards.Count) return false;
        host.OpenCardTooltip(anchor, cards, selected, anchors);
        return true;
    }

    private void OpenCardTooltip(FrameworkElement anchor, IReadOnlyList<InspectorCard> cards, int selected,
        Func<int, FrameworkElement?>? anchors)
    {
        if (anchor.XamlRoot is { } root && FocusManager.GetFocusedElement(root) is Control focused &&
            PadNavigation.Within(focused, anchor))
        {
            _tooltipFocus = focused;
            _tooltipFocusState = focused.FocusState;
        }
        else if (_tooltipCards is null) _tooltipFocus = null;
        _tooltipOrigin = anchor;
        _tooltipCards = cards.ToArray();
        _tooltipAnchors = anchors;
        _tooltipSelected = selected;
        _lastAnchor = default;
        _lastPlacement = null;
        _tooltipOverlay.Visibility = Visibility.Visible;
        _game.IsHitTestVisible = false;
        RenderCardTooltip();
        _tooltipScroll.Focus(FocusState.Programmatic);
    }

    private void DismissCardTooltip(bool restoreFocus = true)
    {
        if (_tooltipCards is null) return;
        _tooltipOverlay.Visibility = Visibility.Collapsed;
        _tooltipCards = null;
        _tooltipAnchors = null;
        _tooltipScroll.Content = null;
        _lastPlacement = null;
        if (_overlay.Visibility != Visibility.Visible && !EnemyOwnedOpen) _game.IsHitTestVisible = true;
        bool focused = restoreFocus && _tooltipFocus is { IsLoaded: true } source &&
            source.Focus(_tooltipFocusState == FocusState.Keyboard ? FocusState.Keyboard : FocusState.Programmatic);
        if (!focused && restoreFocus && _tooltipOrigin is Control { IsLoaded: true } control)
            focused = control.Focus(FocusState.Programmatic);
        _tooltipFocus = null;
        if (restoreFocus && !focused && EnemyOwnedOpen) _enemyOwnedClose?.Focus(FocusState.Programmatic);
        if (restoreFocus && !focused && _overlay.Visibility == Visibility.Visible)
        {
            _tabs.ElementAtOrDefault(_tab)?.Focus(FocusState.Programmatic);
        }
        _tooltipOrigin = null;
    }

    private void SwitchOrDismissCardTooltip(Point point)
    {
        // Only known cards in this inspection list may switch the read panel. Never replay
        // the pointer event into the game: even a click on a target must dismiss only.
        if (_tooltipCards is { } cards && _tooltipAnchors is { } anchors)
        {
            for (int i = 0; i < cards.Length; i++)
            {
                var anchor = anchors(i);
                if (anchor is not { IsLoaded: true } || !VisibleAnchorContains(anchor, point)) continue;
                if (i == _tooltipSelected) break;
                if (_inspectionActions.TryGetValue(anchor, out var open))
                {
                    // Re-evaluate the caller's validity guard and obtain its own card actions.
                    if (open()) return;
                }
                else
                {
                    OpenCardTooltip(anchor, cards, i, anchors);
                    return;
                }
                break;
            }
        }
        DismissCardTooltip();
    }

    private bool VisibleAnchorContains(FrameworkElement anchor, Point point)
    {
        // The game is deliberately not hit-testable while the bubble is open. Inspect only
        // known anchor bounds, clipped by every ancestor, instead of enabling the game.
        for (DependencyObject? node = anchor; node != this; node = VisualTreeHelper.GetParent(node))
        {
            if (node is null) return false;
            if (node is not FrameworkElement element) continue;
            if (!element.IsLoaded || element.Visibility != Visibility.Visible || element.XamlRoot != XamlRoot)
                return false;
            var bounds = element.TransformToVisual(this).TransformBounds(
                new Rect(0, 0, element.ActualWidth, element.ActualHeight));
            if (!bounds.Contains(point)) return false;
        }
        return true;
    }

    private void RenderCardTooltip()
    {
        if (_tooltipCards is not { } cards) return;
        var card = cards[_tooltipSelected];
        AutomationProperties.SetName(_tooltipScroll, card.Name + "の詳細");
        var content = new StackPanel { Spacing = 8 };
        string kind = string.Join("　", new[] { card.Kind, card.Availability ?? "" }.Where(s => s.Length > 0));
        var heading = Line(card.Name, 21, Ink);
        AutomationProperties.SetAutomationId(heading, "InspectorTitle");
        content.Children.Add(new StackPanel { Spacing = 3, Children = { heading, Line(kind, 14, Muted) } });
        content.Children.Add(new Border { Height = 1, Background = Edge, Opacity = 0.45 });
        content.Children.Add(Line(string.IsNullOrWhiteSpace(card.Description) ? "解説はありません。" : card.Description, 16, Ink));
        if (NumericDisplay.ShowNumbers)
        {
            var uses = card.Uses ?? card.Inventory?.Uses;
            if (uses is { } readout && readout.Description.Length > 0)
                content.Children.Add(Line(readout.Description, 14, AccentText));
            if (card.Numeric is { } numeric) content.Children.Add(NumericInspector.Card(numeric));
        }
        var source = string.Join("　／　", new[] { card.Scenario, card.Author }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (source.Length > 0) content.Children.Add(Line(source, 14, Muted));
        if (card.Operations is { } operations)
            content.Children.Add(Button("カードの操作", ButtonRole.Standard, () => { DismissCardTooltip(); operations(); }));
        _tooltipScroll.Content = content;
        _tooltipScroll.ChangeView(null, 0, null, true);
        PlaceCardTooltip();
    }

    private void PlaceCardTooltip()
    {
        if (_tooltipCards is null || ActualWidth < 50 || ActualHeight < 50) return;
        var anchor = _tooltipAnchors?.Invoke(_tooltipSelected) ?? _tooltipOrigin;
        if (anchor is { IsLoaded: true, ActualWidth: > 0, ActualHeight: > 0 } && anchor.XamlRoot == XamlRoot)
        {
            _lastAnchor = anchor.TransformToVisual(this).TransformBounds(new Rect(0, 0, anchor.ActualWidth, anchor.ActualHeight));
        }
        double viewWidth = ActualWidth, viewHeight = ActualHeight;
        Rect bounds = _lastAnchor;
        if (_lastPlacement is { } old && old.Anchor.Equals(bounds) && old.Width == viewWidth && old.Height == viewHeight) return;
        _lastPlacement = (bounds, viewWidth, viewHeight);
        double width = Math.Min(TooltipWidth, viewWidth - TooltipInset * 2);
        double height = Math.Min(TooltipHeight, viewHeight - TooltipInset * 2);
        _tooltipCard.Width = width;
        _tooltipCard.Height = height;
        double cx = bounds.X + bounds.Width / 2, cy = bounds.Y + bounds.Height / 2;
        double x = cx - width * 0.35, y;
        Point start, end, tip;
        if (bounds.Height > 0 && bounds.Top - TooltipGap - height >= TooltipInset)
        {
            y = bounds.Top - TooltipGap - height;
            x = Math.Clamp(x, TooltipInset, viewWidth - TooltipInset - width);
            double baseX = Math.Clamp(cx, x + 12, x + width - 12);
            start = new(baseX - 6, y + height - 1); end = new(baseX + 6, y + height - 1);
            tip = new(Math.Clamp(cx, TooltipInset, viewWidth - TooltipInset), y + height + 7);
        }
        else if (bounds.Height > 0 && bounds.Bottom + TooltipGap + height <= viewHeight - TooltipInset)
        {
            y = bounds.Bottom + TooltipGap;
            x = Math.Clamp(x, TooltipInset, viewWidth - TooltipInset - width);
            double baseX = Math.Clamp(cx, x + 12, x + width - 12);
            start = new(baseX - 6, y + 1); end = new(baseX + 6, y + 1);
            tip = new(Math.Clamp(cx, TooltipInset, viewWidth - TooltipInset), y - 7);
        }
        else if (bounds.Width > 0 && (bounds.Right + TooltipGap + width <= viewWidth - TooltipInset ||
                     bounds.Left - TooltipGap - width >= TooltipInset))
        {
            bool right = bounds.Right + TooltipGap + width <= viewWidth - TooltipInset;
            x = right ? bounds.Right + TooltipGap : bounds.Left - TooltipGap - width;
            y = Math.Clamp(cy - height * 0.35, TooltipInset, viewHeight - TooltipInset - height);
            double baseY = Math.Clamp(cy, y + 12, y + height - 12);
            double edge = right ? x + 1 : x + width - 1;
            start = new(edge, baseY - 6); end = new(edge, baseY + 6);
            tip = new(right ? x - 7 : x + width + 7, Math.Clamp(cy, TooltipInset, viewHeight - TooltipInset));
        }
        else
        {
            // In an unusually small viewport, preserve a scrollable card rather than clip off its contents.
            x = bounds.Width > 0 ? x : (viewWidth - width) / 2;
            y = cy >= viewHeight / 2 ? TooltipInset : viewHeight - TooltipInset - height;
            start = end = tip = default;
        }
        Canvas.SetLeft(_tooltipCard, Math.Clamp(x, TooltipInset, viewWidth - TooltipInset - width));
        Canvas.SetTop(_tooltipCard, Math.Clamp(y, TooltipInset, viewHeight - TooltipInset - height));
        bool pointed = !start.Equals(end);
        _tooltipPointer.Visibility = pointed ? Visibility.Visible : Visibility.Collapsed;
        if (pointed) _tooltipPointer.Points = new PointCollection { start, tip, end };
    }
}

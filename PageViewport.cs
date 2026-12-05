using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace IWA;

internal sealed class PageViewport : Panel
{
    private readonly Border _cover;
    private readonly FrameworkElement _content;
    private readonly FrameworkElement? _footer;
    private readonly FrameworkElement? _notice;
    private readonly bool _scroll;

    internal PageViewport(Border cover, FrameworkElement? footer, bool scroll = false, FrameworkElement? notice = null)
        : this(cover, footer, scroll ? LedgerTheme.ScrollPage(cover) : null, notice)
    {
    }

    internal PageViewport(Border cover, FrameworkElement? footer, ScrollViewer? scrollViewer, FrameworkElement? notice)
    {
        _cover = cover;
        _footer = footer;
        _notice = notice;
        _scroll = scrollViewer is not null;
        _content = (FrameworkElement?)scrollViewer ?? cover;
        Children.Add(_content);
        Loaded += (_, _) =>
        {
            if (_footer is not null) _footer.SizeChanged += FooterSizeChanged;
            if (_notice is not null) _notice.SizeChanged += FooterSizeChanged;
            InvalidateArrange();
        };
        Unloaded += (_, _) =>
        {
            if (_footer is not null) _footer.SizeChanged -= FooterSizeChanged;
            if (_notice is not null) _notice.SizeChanged -= FooterSizeChanged;
        };
    }

    private void FooterSizeChanged(object sender, SizeChangedEventArgs args) => InvalidateArrange();

    protected override Size MeasureOverride(Size availableSize)
    {
        _content.Measure(availableSize);
        return _content.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // Compensate for the bottom rows only where the cover has room to move.
        // A full or scrolling page keeps its entire viewport.
        double coverHeight = _scroll ? _cover.DesiredSize.Height : _cover.MaxHeight + VerticalMargin(_cover);
        double spareHeight = Math.Max(0, finalSize.Height - coverHeight);
        double inset = Math.Min(spareHeight, ReservedHeight(_footer) + ReservedHeight(_notice));
        _content.Arrange(new Rect(0, inset, finalSize.Width, finalSize.Height - inset));
        return finalSize;
    }

    private static double ReservedHeight(FrameworkElement? element) =>
        element is { Visibility: Visibility.Visible } ? element.ActualHeight + VerticalMargin(element) : 0;

    private static double VerticalMargin(FrameworkElement element) => element.Margin.Top + element.Margin.Bottom;
}

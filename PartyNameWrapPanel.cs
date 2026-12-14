using System;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace IWA;

internal sealed class PartyNameWrapPanel : Panel
{
    private const double NameSpacing = 14;
    private const double LineSpacing = 2;

    protected override Size MeasureOverride(Size available)
    {
        foreach (var child in Children)
            child.Measure(new Size(available.Width, double.PositiveInfinity));
        return Layout(available.Width, arrange: false);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Layout(finalSize.Width, arrange: true);
        return finalSize;
    }

    private Size Layout(double width, bool arrange)
    {
        double x = 0, y = 0, lineHeight = 0, usedWidth = 0;
        foreach (var child in Children)
        {
            var size = child.DesiredSize;
            double start = x == 0 ? 0 : x + NameSpacing;
            if (start > 0 && start + size.Width > width)
            {
                y += lineHeight + LineSpacing;
                lineHeight = 0;
                start = 0;
            }

            if (arrange)
                child.Arrange(new Rect(start, y, size.Width, size.Height));
            x = start + size.Width;
            usedWidth = Math.Max(usedWidth, x);
            lineHeight = Math.Max(lineHeight, size.Height);
        }
        return new Size(usedWidth, y + lineHeight);
    }
}

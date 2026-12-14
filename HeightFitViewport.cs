using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace IWA;

internal sealed class HeightFitViewport : Panel
{
    private readonly Border _host;
    private readonly CompositeTransform _transform = new();
    private double _minimumHeight;
    private readonly double _compactWidth;
    private double _layoutWidth;
    private double _scale = 1;

    internal HeightFitViewport(FrameworkElement content, double minimumHeight = 0, double compactWidth = 0)
    {
        _minimumHeight = minimumHeight;
        _compactWidth = compactWidth;
        _host = new Border { Child = content, RenderTransform = _transform };
        Children.Add(_host);
    }

    internal void SetMinimumHeight(double height)
    {
        if (_minimumHeight == height) return;
        _minimumHeight = height;
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size available)
    {
        _layoutWidth = available.Width;
        if (_minimumHeight > 0)
        {
            _scale = Fit(available.Height, _minimumHeight);
            _layoutWidth = available.Width / _scale;
            _host.Measure(new Size(_layoutWidth, Math.Max(available.Height, _minimumHeight)));
        }
        else
        {
            var natural = new Size(available.Width, double.PositiveInfinity);
            _host.Measure(natural);
            _scale = Fit(available.Height, _host.DesiredSize.Height);

            // A wider layout can fit larger cards if it needs fewer rows.
            if (_scale < 1 && _compactWidth > available.Width)
            {
                _host.Measure(new Size(_compactWidth, double.PositiveInfinity));
                double wideScale = Math.Min(available.Width / _compactWidth, Fit(available.Height, _host.DesiredSize.Height));
                if (wideScale > _scale)
                {
                    _layoutWidth = _compactWidth;
                    _scale = wideScale;
                }
                else
                    _host.Measure(natural);
            }

            // Give the cover room to use the available width after scaling.
            double fillWidth = available.Width / _scale;
            if (fillWidth > _layoutWidth)
            {
                _layoutWidth = fillWidth;
                _host.Measure(new Size(_layoutWidth, double.PositiveInfinity));
                _scale = Math.Min(_scale, Fit(available.Height, _host.DesiredSize.Height));
            }
        }

        return new Size(Math.Min(available.Width, _host.DesiredSize.Width * _scale),
            Math.Min(available.Height, _host.DesiredSize.Height * _scale));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _transform.ScaleX = _transform.ScaleY = _scale;
        double width = double.IsFinite(_layoutWidth) ? _layoutWidth : finalSize.Width;
        double left = (finalSize.Width - width * _scale) / 2;
        _host.Arrange(new Rect(left, 0, width, finalSize.Height / _scale));
        return finalSize;
    }

    private static double Fit(double available, double desired) =>
        available > 0 && available < desired ? available / desired : 1;
}

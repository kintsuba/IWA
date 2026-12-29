using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using static IWA.LedgerTheme;

namespace IWA;

// Keep these persisted values in the same order as the settings picker.
internal enum GaugeStyle { Thin, Standard, ShortTicks, Shaded }

internal sealed class PartyHealthTrack : Grid
{
    private static GaugeStyle _current;
    private static event Action<GaugeStyle>? Changed;
    private readonly Border _fill = new();
    private readonly Grid _ticks = new();
    private readonly HealthPresentation _health;
    private double _cardWidth = 95;
    private GaugeStyle _style;

    internal static void Apply(GaugeStyle style)
    {
        if (_current == style) return;
        _current = style;
        Changed?.Invoke(style);
    }

    internal PartyHealthTrack(HealthPresentation health, GaugeStyle? preview = null)
    {
        _health = health;
        Background = Brush(0x454240);
        ColumnDefinitions.Add(new() { Width = new GridLength(health.Fill, GridUnitType.Star) });
        ColumnDefinitions.Add(new() { Width = new GridLength(1 - health.Fill, GridUnitType.Star) });
        if (health.Fill > 0) Children.Add(_fill);

        // Overlay ticks independently of the fill so numeric HP remains continuous.
        SetColumnSpan(_ticks, 2);
        for (int i = 0; i < 5; i++)
        {
            _ticks.ColumnDefinitions.Add(new());
            if (i == 0) continue;
            var tick = new Border { Width = 1, HorizontalAlignment = HorizontalAlignment.Left, Background = Brush(0x242527) };
            SetColumn(tick, i);
            _ticks.Children.Add(tick);
        }
        Children.Add(_ticks);
        RenderStyle(preview ?? _current);
        if (preview is null)
        {
            Loaded += (_, _) =>
            {
                if (_style != _current) RenderStyle(_current);
                Changed += RenderStyle;
            };
            Unloaded += (_, _) => Changed -= RenderStyle;
        }
    }

    private void RenderStyle(GaugeStyle style)
    {
        _style = style;
        _fill.Background = style == GaugeStyle.Shaded ? new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(0, 1),
            GradientStops = { new GradientStop { Color = ColorFromRgb(_health.Top), Offset = 0 },
                new GradientStop { Color = ColorFromRgb(_health.Bottom), Offset = 1 } }
        } : Brush(_health.Top);
        Fit(_cardWidth);
    }

    internal void Fit(double width)
    {
        _cardWidth = width;
        Height = _style == GaugeStyle.Thin ? Math.Clamp(Math.Round(width * .04), 3, 7)
            : Math.Clamp(Math.Round(width * .085), 5, 14);
        bool shortTicks = _style == GaugeStyle.ShortTicks;
        _ticks.VerticalAlignment = shortTicks ? VerticalAlignment.Top : VerticalAlignment.Stretch;
        _ticks.Height = shortTicks ? Math.Round(Height * .4) : double.NaN;
    }
}

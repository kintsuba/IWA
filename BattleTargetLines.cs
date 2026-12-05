using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Path = Microsoft.UI.Xaml.Shapes.Path;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class BattleTargetLines : Canvas
{
    private const double FirstAllyLane = 14;
    private const double AllyLaneSpacing = 5;
    private static readonly SolidColorBrush Hostile = Brush(0xFFC092);
    private static readonly SolidColorBrush Friendly = Brush(0x9DE6DE);
    private static readonly SolidColorBrush Outline = Brush(0x211B25);
    private Route[] _routes = [];
    private Placement[] _drawn = [];
    private FrameworkElement? _highlight;
    private Size _size;
    private bool _refreshQueued;

    internal BattleTargetLines()
    {
        IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        SizeChanged += (_, _) => Refresh();
    }

    internal static double AllyRouteHeight(int count) => count == 0 ? 0 : AllyLaneDepth(count - 1) + 7;

    private static double AllyLaneDepth(int lane) => FirstAllyLane + AllyLaneSpacing * lane;

    internal sealed record Route(FrameworkElement Actor, FrameworkElement Target, bool IsAlly)
    {
        internal bool Matches(FrameworkElement? fighter) => Actor == fighter || !IsAlly && Target == fighter;
    }

    private readonly record struct Placement(Point From, Point To, bool IsAlly, double Depth, bool Highlighted);

    internal void SetRoutes(IEnumerable<Route> routes)
    {
        _routes = routes.ToArray();
        Refresh();
    }

    internal void Highlight(FrameworkElement? fighter)
    {
        if (_highlight == fighter) return;
        _highlight = fighter;
        Refresh();
    }

    internal void Refresh()
    {
        if (_refreshQueued || (_routes.Length == 0 && _drawn.Length == 0)) return;
        _refreshQueued = DispatcherQueue.TryEnqueue(() =>
        {
            _refreshQueued = false;
            DrawRoutes();
        });
    }

    private void DrawRoutes()
    {
        var size = new Size(ActualWidth, ActualHeight);
        if (_size != size)
        {
            _size = size;
            Clip = new RectangleGeometry { Rect = new Rect(0, 0, size.Width, size.Height) };
        }
        bool emphasize = _routes.Any(route => route.Matches(_highlight));
        var paths = _routes.Length == 0 || size.Width == 0 || size.Height == 0
            ? [] : PlaceRoutes().OrderBy(path => path.Highlighted).ToArray();
        if (_drawn.AsSpan().SequenceEqual(paths)) return;
        _drawn = paths;
        Children.Clear();
        foreach (var path in paths)
            Draw(path, emphasize);
    }

    private IEnumerable<Placement> PlaceRoutes()
    {
        var allyLanes = _routes.Where(route => route.IsAlly).Select((route, index) => (route, index))
            .ToDictionary(entry => entry.route, entry => entry.index);
        foreach (var incoming in _routes.GroupBy(route => route.Target))
        {
            var routes = incoming.ToArray();
            var target = incoming.Key;
            Point targetOrigin = target.TransformToVisual(this).TransformPoint(new Point());
            for (int i = 0; i < routes.Length; i++)
            {
                var route = routes[i];
                var actor = route.Actor;
                Point actorOrigin = actor.TransformToVisual(this).TransformPoint(new Point());
                // Assign the arrowheads left to right in party order to keep the fan readable.
                double share = (i + 1d) / (routes.Length + 1);
                double targetAnchor = route.IsAlly ? 0.26 + 0.72 * share : share;
                var end = new Point(targetOrigin.X + target.ActualWidth * targetAnchor,
                    targetOrigin.Y + target.ActualHeight + 3);
                var start = route.IsAlly
                    ? new Point(actorOrigin.X + actor.ActualWidth * 0.14, actorOrigin.Y + actor.ActualHeight + 3)
                    : new Point(actorOrigin.X + actor.ActualWidth * 0.5, actorOrigin.Y - 3);
                double depth = route.IsAlly ? AllyLaneDepth(allyLanes[route]) : 0;
                yield return new(start, end, route.IsAlly, depth, route.Matches(_highlight));
            }
        }
    }

    private void Draw(Placement placement, bool emphasize)
    {
        double thickness = placement.Highlighted ? 4 : 2.5;
        double opacity = emphasize && !placement.Highlighted ? 0.55 : 1;
        AddStroke(Geometry(placement), Outline, thickness + 2, opacity);
        AddStroke(Geometry(placement), placement.IsAlly ? Friendly : Hostile, thickness, opacity);
    }

    private static PathGeometry Geometry(Placement placement)
    {
        var (from, to, ally, depth, _) = placement;
        var shaft = new PathFigure { StartPoint = from };
        if (ally)
        {
            // Route each ally order in its own lane below the cards.
            double laneY = Math.Max(from.Y, to.Y) + depth;
            double bend = Math.Clamp((to.X - from.X) / 2, -14, 14);
            shaft.Segments.Add(Curve(new(from.X, laneY), new(from.X + bend / 2, laneY), new(from.X + bend, laneY)));
            shaft.Segments.Add(new LineSegment { Point = new Point(to.X - bend, laneY) });
            shaft.Segments.Add(Curve(new(to.X - bend / 2, laneY), new(to.X, laneY), to));
        }
        else
        {
            double midY = (from.Y + to.Y) / 2;
            shaft.Segments.Add(Curve(new(from.X, midY), new(to.X, midY), to));
        }

        double halfHead = ally ? 3.5 : 4.5;
        const double headHeight = 8;
        var head = new PathFigure
        {
            StartPoint = new Point(to.X - halfHead, to.Y + headHeight),
            Segments =
            {
                new LineSegment { Point = to },
                new LineSegment { Point = new Point(to.X + halfHead, to.Y + headHeight) }
            }
        };
        return new PathGeometry { Figures = { shaft, head } };
    }

    private static BezierSegment Curve(Point first, Point second, Point end) =>
        new() { Point1 = first, Point2 = second, Point3 = end };

    private void AddStroke(PathGeometry geometry, Brush brush, double thickness, double opacity) =>
        Children.Add(new Path
        {
            Data = geometry, Stroke = brush, StrokeThickness = thickness, Opacity = opacity,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        });
}

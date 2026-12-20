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
            Draw(path, emphasize, headOnly: false);
        foreach (var path in paths)
            Draw(path, emphasize, headOnly: true);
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

    private void Draw(Placement placement, bool emphasize, bool headOnly)
    {
        double thickness = placement.Highlighted ? 4 : 2.5;
        double opacity = emphasize && !placement.Highlighted ? 0.55 : 1;
        var ink = placement.IsAlly ? Friendly : Hostile;
        if (!headOnly)
        {
            AddStroke(Shaft(placement), Outline, thickness + 2, opacity);
            AddStroke(Shaft(placement), ink, thickness, opacity);
            return;
        }

        // The head is a rigid filled triangle in canvas DIPs, never part of a
        // stretched curve. Stop the shaft inside its base, not at its tip.
        var tip = placement.To;
        var head = new PathFigure { StartPoint = tip, IsClosed = true, IsFilled = true };
        head.Segments.Add(Line(tip.X - 4.5, tip.Y + HeadLength));
        head.Segments.Add(Line(tip.X + 4.5, tip.Y + HeadLength));
        Children.Add(new Path { Data = new PathGeometry { Figures = { head } },
            Fill = ink, Stroke = Outline, StrokeThickness = 1, StrokeLineJoin = PenLineJoin.Round,
            Stretch = Stretch.None, Opacity = opacity });
    }

    private const double HeadLength = 8;

    private static PathGeometry Shaft(Placement placement)
    {
        var (from, tip, ally, depth, _) = placement;
        var to = new Point(tip.X, tip.Y + HeadLength - 1);
        var shaft = new PathFigure { StartPoint = from, IsFilled = false };
        double dx = to.X - from.X;
        if (ally)
        {
            double lane = Math.Max(from.Y, tip.Y) + depth;
            double bend = Math.Min(Math.Abs(dx) / 2, 12);
            double sign = Math.Sign(dx);
            double enter = Math.Min(bend, lane - from.Y);
            double exit = Math.Min(bend, lane - to.Y);
            shaft.Segments.Add(Line(from.X, lane - enter));
            shaft.Segments.Add(Turn(new(from.X, lane), new(from.X + sign * bend, lane)));
            shaft.Segments.Add(Line(to.X - sign * bend, lane));
            shaft.Segments.Add(Turn(new(to.X, lane), new(to.X, lane - exit)));
            shaft.Segments.Add(Line(to.X, to.Y));
        }
        else
        {
            // A straight journey between two compact turns. The vertical
            // departure and arrival tangents keep even wide fans readable.
            double gap = Math.Max(0, from.Y - to.Y);
            double rise = Math.Min(14, gap * 0.24);
            var join = new Point(dx * 0.18, (to.Y - from.Y + 2 * rise) * 0.18);
            var first = new Point(from.X, from.Y - rise);
            var last = new Point(to.X, to.Y + rise);
            shaft.Segments.Add(Turn(first, new(first.X + join.X, first.Y + join.Y)));
            shaft.Segments.Add(Line(last.X - join.X, last.Y - join.Y));
            shaft.Segments.Add(Turn(last, to));
        }
        return new PathGeometry { Figures = { shaft } };
    }

    private static LineSegment Line(double x, double y) => new() { Point = new Point(x, y) };
    private static QuadraticBezierSegment Turn(Point control, Point end) =>
        new() { Point1 = control, Point2 = end };
    private void AddStroke(PathGeometry geometry, Brush brush, double thickness, double opacity) =>
        Children.Add(new Path
        {
            Data = geometry, Stretch = Stretch.None, Stroke = brush, StrokeThickness = thickness, Opacity = opacity,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        });
}

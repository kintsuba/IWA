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

    internal sealed record Route(FrameworkElement Actor, FrameworkElement Target, bool IsAlly, FrameworkElement? AuthoredBounds = null,
        FrameworkElement? ActorCaption = null, FrameworkElement? TargetCaption = null)
    {
        internal bool Matches(FrameworkElement? fighter) => Actor == fighter || !IsAlly && Target == fighter;
    }

    private readonly record struct Placement(Point From, Point To, bool IsAlly, double Depth, bool Highlighted,
        Point Outward, bool Authored);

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
                // Friendly routes run below the action labels, not through the
                // gap between a character's HP gauge and its chosen action.
                var targetBase = route.IsAlly ? route.TargetCaption ?? target : target;
                var actorBase = route.IsAlly ? route.ActorCaption ?? actor : actor;
                Point targetBaseOrigin = targetBase.TransformToVisual(this).TransformPoint(default);
                Point actorBaseOrigin = actorBase.TransformToVisual(this).TransformPoint(default);
                var end = new Point(targetBaseOrigin.X + targetBase.ActualWidth * targetAnchor,
                    targetBaseOrigin.Y + targetBase.ActualHeight + 3);
                var start = route.IsAlly
                    ? new Point(actorBaseOrigin.X + actorBase.ActualWidth * 0.14, actorBaseOrigin.Y + actorBase.ActualHeight + 3)
                    : new Point(actorOrigin.X + actor.ActualWidth * 0.5, actorOrigin.Y - 13);
                double depth = route.IsAlly ? AllyLaneDepth(allyLanes[route]) : 0;
                var outward = new Point(0, 1);
                if (route.AuthoredBounds is { } stage)
                {
                    // The logical canvas can clip a large enemy at its edge. Use
                    // its visible bounds, not an offscreen endpoint or the area
                    // covered by the party at the bottom of the canvas.
                    var origin = stage.TransformToVisual(this).TransformPoint(default);
                    double left = Math.Max(targetOrigin.X, origin.X);
                    double right = Math.Min(targetOrigin.X + target.ActualWidth, origin.X + stage.ActualWidth);
                    double top = Math.Max(targetOrigin.Y, origin.Y);
                    double bottom = Math.Min(targetOrigin.Y + target.ActualHeight, origin.Y + stage.ActualHeight);
                    if (right <= left || bottom <= top) continue;
                    if (bottom + 3 < start.Y)
                        end = new Point(left + (right - left) * share, bottom + 3);
                    else
                    {
                        // Overlap is legitimate. Aim at a visible side above the
                        // party, or the top when the card spans that side too.
                        double exposedBottom = Math.Min(bottom, start.Y - 3);
                        bool fromLeft = start.X < (left + right) / 2;
                        bool sideVisible = fromLeft ? targetOrigin.X >= origin.X
                            : targetOrigin.X + target.ActualWidth <= origin.X + stage.ActualWidth;
                        if (exposedBottom > top + 8 && sideVisible)
                        {
                            outward = new Point(fromLeft ? -1 : 1, 0);
                            end = new Point(fromLeft ? left - 3 : right + 3, top + (exposedBottom - top) * share);
                        }
                        else
                        {
                            outward = new Point(0, -1);
                            end = new Point(left + (right - left) * share, top - 3);
                        }
                    }
                }
                yield return new(start, end, route.IsAlly, depth, route.Matches(_highlight), outward, route.AuthoredBounds is not null);
            }
        }
    }

    private void Draw(Placement placement, bool emphasize, bool headOnly)
    {
        double thickness = placement.Highlighted ? 4 : 2.5;
        double opacity = emphasize && !placement.Highlighted ? 0.40 : 1;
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
        var outward = placement.Outward;
        var basis = new Point(tip.X + outward.X * HeadLength, tip.Y + outward.Y * HeadLength);
        head.Segments.Add(Line(basis.X - outward.Y * 4.5, basis.Y + outward.X * 4.5));
        head.Segments.Add(Line(basis.X + outward.Y * 4.5, basis.Y - outward.X * 4.5));
        Children.Add(new Path { Data = new PathGeometry { Figures = { head } },
            Fill = ink, Stroke = Outline, StrokeThickness = 1, StrokeLineJoin = PenLineJoin.Round,
            Stretch = Stretch.None, Opacity = opacity });
    }

    private const double HeadLength = 8;

    private static PathGeometry Shaft(Placement placement)
    {
        var (from, tip, ally, depth, _, outward, authored) = placement;
        var to = new Point(tip.X + outward.X * (HeadLength - 1), tip.Y + outward.Y * (HeadLength - 1));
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
        else if (authored && outward != new Point(0, 1))
        {
            // Enter the selected visible edge perpendicular to its boundary.
            double distance = Math.Clamp(Math.Sqrt(dx * dx + (to.Y - from.Y) * (to.Y - from.Y)) * 0.3, 12, 70);
            shaft.Segments.Add(new BezierSegment
            {
                Point1 = new Point(from.X, from.Y - distance),
                Point2 = new Point(to.X + outward.X * distance, to.Y + outward.Y * distance),
                Point3 = to
            });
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

namespace IWA;

internal readonly record struct PadRect(double X, double Y, double Width, double Height)
{
    internal double CenterX => X + Width / 2;
    internal double CenterY => Y + Height / 2;
}

internal static class PadSpatial
{
    // Projected overlap is preferred to diagonal jumps; within a band,
    // choose the nearest center. Equal scores retain the visible tree order.
    internal static (int Band, double Distance)? Score(PadRect from, PadRect to, PadAction direction)
    {
        double dx = to.CenterX - from.CenterX, dy = to.CenterY - from.CenterY;
        bool horizontal = direction is PadAction.Left or PadAction.Right;
        double forward = direction switch { PadAction.Left => -dx, PadAction.Right => dx,
            PadAction.Up => -dy, PadAction.Down => dy, _ => 0 };
        if (forward <= 1) return null;
        bool overlap = horizontal ? to.Y < from.Y + from.Height && from.Y < to.Y + to.Height :
            to.X < from.X + from.Width && from.X < to.X + to.Width;
        return (overlap ? 0 : 1, dx * dx + dy * dy);
    }
}

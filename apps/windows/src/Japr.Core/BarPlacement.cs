namespace Japr.Core;

public enum BarEdge { Bottom, Top, Left, Right }

/// <summary>A rectangle in physical screen pixels.</summary>
public readonly record struct PxRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
    public double CenterX => Left + Width / 2;
    public double CenterY => Top + Height / 2;
}

/// <summary>Where the floating bar sits on a monitor: a screen edge plus a 0–1 position along it (0.5 = middle).
/// Stored relative to the work area so the same spot applies on every monitor.</summary>
public static class BarPlacement
{
    const double SnapToMiddle = 0.04;

    public static (double X, double Y) Position(PxRect work, double width, double height, BarEdge edge, double offset, double margin)
    {
        offset = Math.Clamp(double.IsFinite(offset) ? offset : 0.5, 0, 1);
        double Along(double start, double length, double size)
        {
            var min = start + margin;
            var max = Math.Max(min, start + length - size - margin);
            return Math.Clamp(start + offset * length - size / 2, min, max);
        }
        return edge switch
        {
            BarEdge.Top => (Along(work.Left, work.Width, width), work.Top + margin),
            BarEdge.Left => (work.Left + margin, Along(work.Top, work.Height, height)),
            BarEdge.Right => (work.Right - width - margin, Along(work.Top, work.Height, height)),
            _ => (Along(work.Left, work.Width, width), work.Bottom - height - margin),
        };
    }

    /// <summary>After a drag: the nearest edge of the work area and how far along it the bar's centre is.</summary>
    public static (BarEdge Edge, double Offset) Snap(PxRect work, PxRect bar)
    {
        var distances = new[]
        {
            (Edge: BarEdge.Bottom, D: work.Bottom - bar.CenterY),
            (Edge: BarEdge.Top, D: bar.CenterY - work.Top),
            (Edge: BarEdge.Left, D: bar.CenterX - work.Left),
            (Edge: BarEdge.Right, D: work.Right - bar.CenterX),
        };
        var edge = distances.MinBy(d => d.D).Edge;
        var offset = edge is BarEdge.Bottom or BarEdge.Top
            ? (bar.CenterX - work.Left) / work.Width
            : (bar.CenterY - work.Top) / work.Height;
        offset = Math.Clamp(offset, 0, 1);
        if (Math.Abs(offset - 0.5) < SnapToMiddle) offset = 0.5;
        return (edge, Math.Round(offset, 4));
    }
}

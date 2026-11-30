using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Ufuq.App.UI;

/// <summary>
/// Builds the exact Mac `JellyShape` silhouette (flat top edge at y=0, concave top-corner ears,
/// circular bottom corners, sideways lean/skew) and drives smooth 60fps damped spring physics.
/// </summary>
internal static class JellyPathBuilder
{
    public static PathGeometry Create(
        double canvasWidth,
        double bodyWidth,
        double bodyHeight,
        double bottomRadius,
        double earRadius,
        double lean = 0)
    {
        var geometry = new PathGeometry();
        if (bodyWidth <= 1 || bodyHeight <= 1) return geometry;

        var r = Math.Min(Math.Max(0, bottomRadius), Math.Min(bodyHeight / 2.0, bodyWidth / 2.0));
        var ear = earRadius > 0
            ? Math.Min(earRadius, Math.Min(Math.Max(0, (bodyHeight - r) * 0.75), Math.Max(0, bodyWidth / 4.0)))
            : 0;
        var dx = Math.Clamp(lean, -6.0, 6.0);

        var midX = canvasWidth / 2.0;
        var x0 = midX - bodyWidth / 2.0;
        var x1 = midX + bodyWidth / 2.0;
        const double top = 0.0;
        var bottom = bodyHeight;

        var fig = new PathFigure { IsClosed = true, IsFilled = true };
        if (ear > 0.5)
        {
            fig.StartPoint = new Point(x0 - ear, top);
            fig.Segments.Add(new LineSegment { Point = new Point(x0, top) });
            fig.Segments.Add(new LineSegment { Point = new Point(x1, top) });
            fig.Segments.Add(new LineSegment { Point = new Point(x1 + ear, top) });
            fig.Segments.Add(new ArcSegment
            {
                Point = new Point(x1 + (dx * (ear / bodyHeight)), ear),
                Size = new Size(ear, ear),
                SweepDirection = SweepDirection.Counterclockwise,
            });
        }
        else
        {
            fig.StartPoint = new Point(x0, top);
            fig.Segments.Add(new LineSegment { Point = new Point(x1, top) });
        }

        fig.Segments.Add(new LineSegment { Point = new Point(x1 + dx, bottom - r) });
        if (r > 0.5)
        {
            fig.Segments.Add(new ArcSegment
            {
                Point = new Point(x1 + dx - r, bottom),
                Size = new Size(r, r),
                SweepDirection = SweepDirection.Clockwise,
            });
        }

        fig.Segments.Add(new LineSegment { Point = new Point(x0 + dx + r, bottom) });
        if (r > 0.5)
        {
            fig.Segments.Add(new ArcSegment
            {
                Point = new Point(x0 + dx, bottom - r),
                Size = new Size(r, r),
                SweepDirection = SweepDirection.Clockwise,
            });
        }

        if (ear > 0.5)
        {
            fig.Segments.Add(new LineSegment { Point = new Point(x0 + (dx * (ear / bodyHeight)), ear) });
            fig.Segments.Add(new ArcSegment
            {
                Point = new Point(x0 - ear, top),
                Size = new Size(ear, ear),
                SweepDirection = SweepDirection.Counterclockwise,
            });
        }
        else
        {
            fig.Segments.Add(new LineSegment { Point = new Point(x0, top) });
        }

        geometry.Figures.Add(fig);
        return geometry;
    }

    /// <summary>Samples the notch outline as DIP polygon points for DWM blur region clipping.</summary>
    public static List<Point> SamplePolygonPoints(
        double canvasWidth,
        double bodyWidth,
        double bodyHeight,
        double bottomRadius,
        double earRadius)
    {
        var pts = new List<Point>(32);
        if (bodyWidth <= 1 || bodyHeight <= 1) return pts;

        var r = Math.Min(Math.Max(0, bottomRadius), Math.Min(bodyHeight / 2.0, bodyWidth / 2.0));
        var ear = earRadius > 0
            ? Math.Min(earRadius, Math.Min(Math.Max(0, (bodyHeight - r) * 0.75), Math.Max(0, bodyWidth / 4.0)))
            : 0;
        var midX = canvasWidth / 2.0;
        var x0 = midX - bodyWidth / 2.0;
        var x1 = midX + bodyWidth / 2.0;

        pts.Add(new Point(x0 - ear, 0));
        pts.Add(new Point(x1 + ear, 0));
        if (ear > 0.5) pts.Add(new Point(x1, ear));
        for (var i = 0; i <= 6; i++)
        {
            var a = (Math.PI / 2.0) * (i / 6.0);
            pts.Add(new Point((x1 - r) + (r * Math.Cos(a)), (bodyHeight - r) + (r * Math.Sin(a))));
        }
        for (var i = 0; i <= 6; i++)
        {
            var a = (Math.PI / 2.0) + ((Math.PI / 2.0) * (i / 6.0));
            pts.Add(new Point((x0 + r) + (r * Math.Cos(a)), (bodyHeight - r) + (r * Math.Sin(a))));
        }
        if (ear > 0.5) pts.Add(new Point(x0, ear));
        return pts;
    }
}

/// <summary>Second-order spring solver matching SwiftUI `.spring(response:dampingFraction:)`.</summary>
internal struct SpringValue
{
    public double Value;
    public double Velocity;

    public SpringValue(double initial)
    {
        Value = initial;
        Velocity = 0;
    }

    public bool Step(double target, double dt, double response, double dampingFraction)
    {
        if (dt <= 0) return false;
        dt = Math.Min(dt, 0.05);
        var omega = (2.0 * Math.PI) / Math.Max(response, 0.05);
        var stiffness = omega * omega;
        var damping = 2.0 * dampingFraction * omega;
        var accel = (stiffness * (target - Value)) - (damping * Velocity);
        Velocity += accel * dt;
        Value += Velocity * dt;

        var settled = Math.Abs(target - Value) < 0.25 && Math.Abs(Velocity) < 0.5;
        if (settled)
        {
            Value = target;
            Velocity = 0;
        }
        return !settled;
    }
}

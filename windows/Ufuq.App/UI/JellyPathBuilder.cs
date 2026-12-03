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
        double lean = 0) =>
        UpdateOrCreate(null, canvasWidth, bodyWidth, bodyHeight, bottomRadius, earRadius, lean);

    public static PathGeometry UpdateOrCreate(
        PathGeometry? existing,
        double canvasWidth,
        double bodyWidth,
        double bodyHeight,
        double bottomRadius,
        double earRadius,
        double lean = 0)
    {
        if (bodyWidth <= 1 || bodyHeight <= 1)
        {
            if (existing is not null)
            {
                existing.Figures.Clear();
                return existing;
            }
            return new PathGeometry();
        }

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

        var hasEar = ear > 0.5;
        var hasRadius = r > 0.5;
        var expectedCount = (hasEar ? 6 : 2) + (hasRadius ? 4 : 2);

        if (existing is not null &&
            existing.Figures.Count == 1 &&
            existing.Figures[0] is { } fig &&
            fig.Segments.Count == expectedCount &&
            TryMutateFigure(fig, x0, x1, top, bottom, r, ear, dx, bodyHeight, hasEar, hasRadius))
        {
            return existing;
        }

        var geometry = existing ?? new PathGeometry();
        geometry.Figures.Clear();
        geometry.Figures.Add(BuildFigure(x0, x1, top, bottom, r, ear, dx, bodyHeight, hasEar, hasRadius));
        return geometry;
    }

    private static bool TryMutateFigure(
        PathFigure fig,
        double x0,
        double x1,
        double top,
        double bottom,
        double r,
        double ear,
        double dx,
        double bodyHeight,
        bool hasEar,
        bool hasRadius)
    {
        var i = 0;
        if (hasEar)
        {
            fig.StartPoint = new Point(x0 - ear, top);
            if (fig.Segments[i++] is not LineSegment s0) return false;
            s0.Point = new Point(x0, top);
            if (fig.Segments[i++] is not LineSegment s1) return false;
            s1.Point = new Point(x1, top);
            if (fig.Segments[i++] is not LineSegment s2) return false;
            s2.Point = new Point(x1 + ear, top);
            if (fig.Segments[i++] is not ArcSegment a0) return false;
            a0.Point = new Point(x1 + (dx * (ear / bodyHeight)), ear);
            a0.Size = new Size(ear, ear);
        }
        else
        {
            fig.StartPoint = new Point(x0, top);
            if (fig.Segments[i++] is not LineSegment s0) return false;
            s0.Point = new Point(x1, top);
        }

        if (fig.Segments[i++] is not LineSegment sr) return false;
        sr.Point = new Point(x1 + dx, bottom - r);

        if (hasRadius)
        {
            if (fig.Segments[i++] is not ArcSegment abr) return false;
            abr.Point = new Point(x1 + dx - r, bottom);
            abr.Size = new Size(r, r);
        }

        if (fig.Segments[i++] is not LineSegment sb) return false;
        sb.Point = new Point(x0 + dx + r, bottom);

        if (hasRadius)
        {
            if (fig.Segments[i++] is not ArcSegment abl) return false;
            abl.Point = new Point(x0 + dx, bottom - r);
            abl.Size = new Size(r, r);
        }

        if (hasEar)
        {
            if (fig.Segments[i++] is not LineSegment sl) return false;
            sl.Point = new Point(x0 + (dx * (ear / bodyHeight)), ear);
            if (fig.Segments[i++] is not ArcSegment al) return false;
            al.Point = new Point(x0 - ear, top);
            al.Size = new Size(ear, ear);
        }
        else
        {
            if (fig.Segments[i++] is not LineSegment sl) return false;
            sl.Point = new Point(x0, top);
        }

        return i == fig.Segments.Count;
    }

    private static PathFigure BuildFigure(
        double x0,
        double x1,
        double top,
        double bottom,
        double r,
        double ear,
        double dx,
        double bodyHeight,
        bool hasEar,
        bool hasRadius)
    {
        var fig = new PathFigure { IsClosed = true, IsFilled = true };
        if (hasEar)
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
        if (hasRadius)
        {
            fig.Segments.Add(new ArcSegment
            {
                Point = new Point(x1 + dx - r, bottom),
                Size = new Size(r, r),
                SweepDirection = SweepDirection.Clockwise,
            });
        }

        fig.Segments.Add(new LineSegment { Point = new Point(x0 + dx + r, bottom) });
        if (hasRadius)
        {
            fig.Segments.Add(new ArcSegment
            {
                Point = new Point(x0 + dx, bottom - r),
                Size = new Size(r, r),
                SweepDirection = SweepDirection.Clockwise,
            });
        }

        if (hasEar)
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

        return fig;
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

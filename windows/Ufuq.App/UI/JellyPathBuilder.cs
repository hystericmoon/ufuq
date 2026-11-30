using System.Numerics;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Ufuq.App.UI;

/// <summary>
/// Builds the exact Mac `JellyShape` silhouette (flat top edge at y=0, concave top-corner ears,
/// circular bottom corners, sideways lean/skew) and drives smooth 60fps damped spring physics.
/// </summary>
internal static class JellyPathBuilder
{
    private static bool EmitOutline(
        double canvasWidth,
        double bodyWidth,
        double bodyHeight,
        double bottomRadius,
        double earRadius,
        double lean,
        Action<double, double> beginFigure,
        Action<double, double> addLine,
        Action<double, double, double, bool> addArc)
    {
        if (bodyWidth <= 1 || bodyHeight <= 1) return false;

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

        if (ear > 0.5)
        {
            beginFigure(x0 - ear, top);
            addLine(x0, top);
            addLine(x1, top);
            addLine(x1 + ear, top);
            addArc(x1 + (dx * (ear / bodyHeight)), ear, ear, false);
        }
        else
        {
            beginFigure(x0, top);
            addLine(x1, top);
        }

        addLine(x1 + dx, bottom - r);
        if (r > 0.5) addArc(x1 + dx - r, bottom, r, true);

        addLine(x0 + dx + r, bottom);
        if (r > 0.5) addArc(x0 + dx, bottom - r, r, true);

        if (ear > 0.5)
        {
            addLine(x0 + (dx * (ear / bodyHeight)), ear);
            addArc(x0 - ear, top, ear, false);
        }
        else
        {
            addLine(x0, top);
        }

        return true;
    }

    public static PathGeometry Create(
        double canvasWidth,
        double bodyWidth,
        double bodyHeight,
        double bottomRadius,
        double earRadius,
        double lean = 0)
    {
        var geometry = new PathGeometry();
        var fig = new PathFigure { IsClosed = true, IsFilled = true };
        var ok = EmitOutline(
            canvasWidth, bodyWidth, bodyHeight, bottomRadius, earRadius, lean,
            (x, y) => fig.StartPoint = new Point(x, y),
            (x, y) => fig.Segments.Add(new LineSegment { Point = new Point(x, y) }),
            (x, y, rad, cw) => fig.Segments.Add(new ArcSegment
            {
                Point = new Point(x, y),
                Size = new Size(rad, rad),
                SweepDirection = cw ? SweepDirection.Clockwise : SweepDirection.Counterclockwise,
            }));
        if (ok) geometry.Figures.Add(fig);
        return geometry;
    }

    /// <summary>Builds a matching Win2D CanvasGeometry for anti-aliased CompositionGeometricClip behind Acrylic glass.</summary>
    public static CanvasGeometry? CreateWin2D(
        double canvasWidth,
        double bodyWidth,
        double bodyHeight,
        double bottomRadius,
        double earRadius,
        double lean = 0)
    {
        using var builder = new CanvasPathBuilder(null);
        var ok = EmitOutline(
            canvasWidth, bodyWidth, bodyHeight, bottomRadius, earRadius, lean,
            (x, y) => builder.BeginFigure((float)x, (float)y),
            (x, y) => builder.AddLine((float)x, (float)y),
            (x, y, rad, cw) => builder.AddArc(
                new Vector2((float)x, (float)y),
                (float)rad,
                (float)rad,
                0f,
                cw ? CanvasSweepDirection.Clockwise : CanvasSweepDirection.Counterclockwise,
                CanvasArcSize.Small));
        if (!ok) return null;
        builder.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(builder);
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

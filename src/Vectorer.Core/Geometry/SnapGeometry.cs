using SkiaSharp;

namespace Vectorer.Core.Geometry;

public readonly record struct SnapEdge(SKPoint Start, SKPoint End)
{
    public SKPoint Project(SKPoint point) => Start.X == End.X
        ? new SKPoint(Start.X, Math.Clamp(point.Y, Math.Min(Start.Y, End.Y), Math.Max(Start.Y, End.Y)))
        : new SKPoint(Math.Clamp(point.X, Math.Min(Start.X, End.X), Math.Max(Start.X, End.X)), Start.Y);
}

public static class SnapGeometry
{
    public static SKPoint? Nearest(SKPoint point, IEnumerable<SKPoint> candidates, float tolerance)
    {
        SKPoint? result = null;
        var best = tolerance * tolerance;
        foreach (var candidate in candidates)
        {
            var offset = candidate - point;
            var distance = offset.X * offset.X + offset.Y * offset.Y;
            if (distance <= best) { best = distance; result = candidate; }
        }
        return result;
    }

    public static (SKPoint Point, SnapEdge Edge)? NearestEdge(SKPoint point, IEnumerable<SnapEdge> edges, float tolerance)
    {
        (SKPoint, SnapEdge)? result = null;
        var best = tolerance * tolerance;
        foreach (var edge in edges)
        {
            var projected = edge.Project(point);
            var offset = projected - point;
            var distance = offset.X * offset.X + offset.Y * offset.Y;
            if (distance <= best)
            {
                best = distance;
                result = (projected, edge);
            }
        }
        return result;
    }
}

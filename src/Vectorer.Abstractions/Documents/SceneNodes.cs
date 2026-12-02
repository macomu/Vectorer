using SkiaSharp;
using Vectorer.Abstractions.Styling;

namespace Vectorer.Abstractions.Documents;

/// <summary>
/// Represents a complete Vectorer SVG document containing layers, metadata, and canvas settings.
/// </summary>
public sealed class SvgDocument
{
    public string Title { get; set; } = "Untitled";
    public float Width { get; set; } = 800f;
    public float Height { get; set; } = 600f;
    public SKRect ViewBox { get; set; } = new(0, 0, 800, 600);
    public string PreserveAspectRatio { get; set; } = "xMidYMid meet";
    public float Opacity { get; set; } = 1f;
    public SKColor BackgroundColor { get; set; } = SKColors.Transparent;
    public List<LayerNode> Layers { get; } = [];
    public List<ColorPreset> ColorPresets { get; } = new[]
    {
        "#FFFFFF", "#0F172A", "#64748B", "#EF4444", "#F97316", "#EAB308",
        "#22C55E", "#14B8A6", "#0EA5E9", "#3B82F6", "#8B5CF6", "#EC4899"
    }.Select(value => new ColorPreset(SKColor.Parse(value))).ToList();

    public SKMatrix GetViewportTransform() => GetViewportTransform(Width, Height, ViewBox, PreserveAspectRatio);

    internal static SKMatrix GetViewportTransform(float width, float height, SKRect viewBox, string aspectRatio)
    {
        if (viewBox.Width <= 0 || viewBox.Height <= 0) return SKMatrix.CreateIdentity();
        var sx = width / viewBox.Width;
        var sy = height / viewBox.Height;
        var origin = SKMatrix.CreateTranslation(-viewBox.Left, -viewBox.Top);
        if (aspectRatio.Trim() == "none") return SKMatrix.Concat(SKMatrix.CreateScale(sx, sy), origin);
        var scale = aspectRatio.Contains("slice", StringComparison.Ordinal) ? Math.Max(sx, sy) : Math.Min(sx, sy);
        var x = width - viewBox.Width * scale;
        var y = height - viewBox.Height * scale;
        x *= aspectRatio.Contains("xMin", StringComparison.Ordinal) ? 0 : aspectRatio.Contains("xMax", StringComparison.Ordinal) ? 1 : 0.5f;
        y *= aspectRatio.Contains("YMin", StringComparison.Ordinal) ? 0 : aspectRatio.Contains("YMax", StringComparison.Ordinal) ? 1 : 0.5f;
        return SKMatrix.Concat(SKMatrix.CreateTranslation(x, y), SKMatrix.Concat(SKMatrix.CreateScale(scale, scale), origin));
    }

    public static SvgDocument CreateDefault(float width = 800f, float height = 600f)
    {
        var doc = new SvgDocument
        {
            Width = width,
            Height = height,
            ViewBox = new SKRect(0, 0, width, height)
        };
        doc.Layers.Add(new LayerNode { Name = "Layer 1" });
        return doc;
    }

    public SceneNode? FindNodeById(string id)
    {
        foreach (var layer in Layers)
        {
            if (layer.Id == id)
            {
                return layer;
            }

            var found = layer.FindNodeById(id);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }
}

/// <summary>
/// Base class for all elements in the SVG scene graph.
/// </summary>
public abstract class SceneNode
{
    public string Id { get; set; } = $"node_{Guid.NewGuid():N}"[..13];
    public string Name { get; set; } = "Element";
    public bool IsVisible { get; set; } = true;
    public bool IsLocked { get; set; }
    public float Opacity { get; set; } = 1.0f;
    public SKMatrix Transform { get; set; } = SKMatrix.CreateIdentity();
    public LayerBlendMode BlendMode { get; set; } = LayerBlendMode.Normal;
    public FilterSettings? Filter { get; set; }
    public ShaderEffectDescriptor? ShaderEffect { get; set; }
    public Dictionary<string, string> CustomAttributes { get; } = [];

    /// <summary>
    /// Computes the bounding box of the node in world (document) coordinates.
    /// </summary>
    public abstract SKRect GetWorldBounds();
}

/// <summary>
/// Base class for container nodes that hold child nodes (Layers and Groups).
/// </summary>
public abstract class ContainerNode : SceneNode
{
    public List<SceneNode> Children { get; } = [];

    public SceneNode? FindNodeById(string id)
    {
        foreach (var child in Children)
        {
            if (child.Id == id)
            {
                return child;
            }

            if (child is ContainerNode container)
            {
                var found = container.FindNodeById(id);
                if (found is not null)
                {
                    return found;
                }
            }
        }

        return null;
    }

    public override SKRect GetWorldBounds()
    {
        var bounds = SKRect.Empty;
        foreach (var child in Children.Where(c => c.IsVisible))
        {
            var childBounds = child.GetWorldBounds();
            if (!childBounds.IsEmpty)
            {
                bounds = bounds.IsEmpty ? childBounds : SKRect.Union(bounds, childBounds);
            }
        }

        return Transform.IsIdentity || bounds.IsEmpty ? bounds : Transform.MapRect(bounds);
    }
}

/// <summary>
/// Represents an editor layer supporting blend modes, filters, and batch export.
/// </summary>
public sealed class LayerNode : ContainerNode
{
    public LayerNode()
    {
        Name = "Layer";
    }
}

/// <summary>
/// Represents a group of SVG elements (&lt;g&gt;).
/// </summary>
public sealed class GroupNode : ContainerNode
{
    public GroupNode()
    {
        Name = "Group";
    }
}

/// <summary>
/// Base class for drawable vector shapes.
/// </summary>
public abstract class ShapeNode : SceneNode
{
    public ShapeStyle Style { get; set; } = new();

    /// <summary>
    /// Builds a new <see cref="SKPath"/> in local coordinates. Caller is responsible for disposing it.
    /// </summary>
    public abstract SKPath BuildLocalPath();

    /// <summary>
    /// Builds a new <see cref="SKPath"/> transformed by <see cref="SceneNode.Transform"/>. Caller must dispose.
    /// </summary>
    public SKPath BuildTransformedPath()
    {
        var path = BuildLocalPath();
        if (!Transform.IsIdentity)
        {
            path.Transform(Transform);
        }

        return path;
    }

    public override SKRect GetWorldBounds()
    {
        using var path = BuildTransformedPath();
        var bounds = path.TightBounds;
        if (Style.Stroke is { IsVisible: true } stroke)
        {
            bounds.Inflate(stroke.Width * 0.5f, stroke.Width * 0.5f);
        }

        return bounds;
    }
}

/// <summary>
/// Represents a rectangle or rounded rectangle shape.
/// </summary>
public sealed class RectangleShapeNode : ShapeNode
{
    public SKRect Rect { get; set; } = new(50, 50, 250, 180);
    public float CornerRadiusX { get; set; }
    public float CornerRadiusY { get; set; }

    public RectangleShapeNode()
    {
        Name = "Rectangle";
    }

    public override SKPath BuildLocalPath()
    {
        var path = new SKPath();
        if (CornerRadiusX > 0f || CornerRadiusY > 0f)
        {
            path.AddRoundRect(Rect, CornerRadiusX, CornerRadiusY);
        }
        else
        {
            path.AddRect(Rect);
        }

        return path;
    }
}

/// <summary>
/// Represents a circle or ellipse shape.
/// </summary>
public sealed class EllipseShapeNode : ShapeNode
{
    public SKPoint Center { get; set; } = new(200, 200);
    public float RadiusX { get; set; } = 80f;
    public float RadiusY { get; set; } = 80f;

    public EllipseShapeNode()
    {
        Name = "Ellipse";
    }

    public override SKPath BuildLocalPath()
    {
        var path = new SKPath();
        path.AddOval(new SKRect(
            Center.X - RadiusX,
            Center.Y - RadiusY,
            Center.X + RadiusX,
            Center.Y + RadiusY));
        return path;
    }
}

/// <summary>
/// Represents a convex or concave polygon shape defined by a list of vertices.
/// Includes helper factories for regular convex polygons and star/concave polygons.
/// </summary>
public enum PolygonKind { Freeform, RegularConvex, ConcaveStar }

public sealed class PolygonShapeNode : ShapeNode
{
    public List<SKPoint> Points { get; set; } = [];
    public PolygonKind PolygonKind { get; set; }
    public SKPoint Center { get; set; }
    public int PointCount { get; set; } = 5;
    public float OuterRadius { get; set; } = 100;
    public float InnerRadius { get; set; } = 45;
    public float StartAngleDegrees { get; set; } = -90;

    public void ConvertToFreeform() => PolygonKind = PolygonKind.Freeform;

    public void RegeneratePoints()
    {
        if (PolygonKind == PolygonKind.Freeform) return;
        ArgumentOutOfRangeException.ThrowIfLessThan(PointCount, 3);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(PointCount, 64);
        Points.Clear();
        var count = PolygonKind == PolygonKind.ConcaveStar ? PointCount * 2 : PointCount;
        for (var i = 0; i < count; i++)
        {
            var radius = PolygonKind == PolygonKind.ConcaveStar && i % 2 == 1 ? InnerRadius : OuterRadius;
            var angle = (StartAngleDegrees + 360f * i / count) * MathF.PI / 180;
            Points.Add(new SKPoint(Center.X + radius * MathF.Cos(angle), Center.Y + radius * MathF.Sin(angle)));
        }
    }

    public bool IsClosed { get; set; } = true;

    public PolygonShapeNode()
    {
        Name = "Polygon";
    }

    public static PolygonShapeNode CreateRegularConvex(SKPoint center, float radius, int sides, float startAngleDegrees = -90f)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sides, 3);
        var node = new PolygonShapeNode { Name = $"Convex Polygon ({sides})", PolygonKind = PolygonKind.RegularConvex,
            Center = center, OuterRadius = radius, PointCount = sides, StartAngleDegrees = startAngleDegrees };
        node.RegeneratePoints();

        return node;
    }

    public static PolygonShapeNode CreateConcaveStar(SKPoint center, float outerRadius, float innerRadius, int pointsCount, float startAngleDegrees = -90f)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pointsCount, 3);
        var node = new PolygonShapeNode { Name = $"Concave Star ({pointsCount})", PolygonKind = PolygonKind.ConcaveStar,
            Center = center, OuterRadius = outerRadius, InnerRadius = innerRadius, PointCount = pointsCount, StartAngleDegrees = startAngleDegrees };
        node.RegeneratePoints();

        return node;
    }

    public override SKPath BuildLocalPath()
    {
        var path = new SKPath();
        if (Points.Count > 0)
        {
            path.AddPoly(Points.ToArray(), IsClosed);
        }

        return path;
    }
}

/// <summary>
/// How an arc path should be closed.
/// </summary>
public enum ArcCloseMode
{
    Open,
    PieSlice,
    Chord
}

/// <summary>
/// Represents an elliptical or circular arc / pie sector shape.
/// </summary>
public sealed class ArcShapeNode : ShapeNode
{
    public SKPoint Center { get; set; } = new(200, 200);
    public float RadiusX { get; set; } = 90f;
    public float RadiusY { get; set; } = 90f;
    public float StartAngleDegrees { get; set; } = 0f;
    public float SweepAngleDegrees { get; set; } = 240f;
    public ArcCloseMode CloseMode { get; set; } = ArcCloseMode.PieSlice;

    public ArcShapeNode()
    {
        Name = "Arc";
    }

    public override SKPath BuildLocalPath()
    {
        var path = new SKPath();
        var oval = new SKRect(
            Center.X - RadiusX,
            Center.Y - RadiusY,
            Center.X + RadiusX,
            Center.Y + RadiusY);

        switch (CloseMode)
        {
            case ArcCloseMode.PieSlice:
                path.MoveTo(Center);
                path.ArcTo(oval, StartAngleDegrees, SweepAngleDegrees, false);
                path.Close();
                break;
            case ArcCloseMode.Chord:
                path.AddArc(oval, StartAngleDegrees, SweepAngleDegrees);
                path.Close();
                break;
            default:
                path.AddArc(oval, StartAngleDegrees, SweepAngleDegrees);
                break;
        }

        return path;
    }
}

/// <summary>
/// Represents an arbitrary vector path (e.g., from SVG path data or boolean path operations).
/// </summary>
public sealed class PathShapeNode : ShapeNode
{
    private sealed record GeometryBounds(string Data, SKRect Bounds);
    private GeometryBounds? _geometryBounds;

    public string SvgPathData { get; set; } = string.Empty;
    public string NodeKinds { get; set; } = string.Empty;
    public SKPathFillType FillType { get; set; } = SKPathFillType.Winding;

    public PathShapeNode()
    {
        Name = "Path";
    }

    public PathShapeNode(string svgPathData)
    {
        Name = "Path";
        SvgPathData = svgPathData;
    }

    /// <summary>Conservative control-point bounds in local coordinates, cached in managed memory.</summary>
    public SKRect GetLocalGeometryBounds()
    {
        var data = SvgPathData;
        if (_geometryBounds is { } cached && cached.Data == data) return cached.Bounds;
        using var path = BuildLocalPath();
        return path.Bounds;
    }

    public override SKPath BuildLocalPath()
    {
        var data = SvgPathData;
        var path = string.IsNullOrWhiteSpace(data) ? new SKPath() : SKPath.ParseSvgPathData(data) ?? new SKPath();
        path.FillType = FillType;
        if (_geometryBounds?.Data != data)
            _geometryBounds = new GeometryBounds(data, path.Bounds);
        return path;
    }
}

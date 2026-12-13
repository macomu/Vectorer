using SkiaSharp;
using Vectorer.Abstractions.Documents;
using Vectorer.Abstractions.Services;
using Vectorer.Abstractions.Styling;
using Vectorer.Rendering.Shaders;

namespace Vectorer.Rendering;

/// <summary>
/// Renders <see cref="SvgDocument"/> and <see cref="SceneNode"/> hierarchies onto a <see cref="SKCanvas"/>,
/// supporting layer blend modes (Overlay, Add, Subtract, etc.), Gaussian blur filters, texture fills,
/// outlines, and per-object SkiaSharp runtime shaders.
/// </summary>
public sealed class SkiaDocumentRenderer(ShaderEffectRegistry? shaderRegistry = null) : IDocumentRenderer
{
    public ShaderEffectRegistry ShaderRegistry { get; } = shaderRegistry ?? new ShaderEffectRegistry();

    public void RenderDocument(SvgDocument document, SKCanvas canvas)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(canvas);

        if (document.Opacity <= 0f) return;

        using var opacityPaint = CreateDocumentOpacityPaint(document);
        if (opacityPaint is null) canvas.Save();
        else canvas.SaveLayer(opacityPaint);
        try
        {
            canvas.ClipRect(new SKRect(0, 0, document.Width, document.Height));
            if (document.BackgroundColor.Alpha > 0)
            {
                using var bgPaint = new SKPaint { Color = document.BackgroundColor, Style = SKPaintStyle.Fill };
                canvas.DrawRect(0, 0, document.Width, document.Height, bgPaint);
            }
            var viewport = document.GetViewportTransform(); canvas.Concat(ref viewport);
            foreach (var layer in document.Layers)
                if (layer.IsVisible) RenderNode(layer, canvas);
        }
        finally { canvas.Restore(); }
    }

    internal static SKPaint? CreateDocumentOpacityPaint(SvgDocument? document) =>
        document is { Opacity: < 1f }
            ? new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Clamp(MathF.Round(document.Opacity * 255f), 0f, 255f)) }
            : null;

    public void RenderLayer(LayerNode layer, SKCanvas canvas)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(canvas);
        if (layer.IsVisible)
        {
            RenderNode(layer, canvas);
        }
    }

    public void RenderNodes(IEnumerable<SceneNode> nodes, SKCanvas canvas)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(canvas);
        foreach (var node in nodes)
        {
            if (node.IsVisible)
            {
                RenderNode(node, canvas);
            }
        }
    }

    public void RenderNode(SceneNode node, SKCanvas canvas) => RenderNodeCore(node, canvas, null, insideFilteredLayer: false);

    private void RenderNodeCore(SceneNode node, SKCanvas canvas, ShaderEffectDescriptor? inheritedShader, bool insideFilteredLayer)
    {
        if (!node.IsVisible || node.Opacity <= 0f)
        {
            return;
        }

        if (!insideFilteredLayer && node is ShapeNode shapeToCull && IsOutsideClip(shapeToCull, canvas))
            return;

        var activeShader = node.ShaderEffect ?? inheritedShader;

        var requiresLayerSave = node.Opacity < 0.999f
            || node.BlendMode != LayerBlendMode.Normal
            || (node.Filter is { HasActiveFilter: true });

        SKPaint? layerPaint = null;
        SKImageFilter? imageFilter = null;

        try
        {
            if (requiresLayerSave)
            {
                layerPaint = new SKPaint
                {
                    Color = new SKColor(255, 255, 255, (byte)Math.Clamp(node.Opacity * 255f, 0f, 255f)),
                    BlendMode = ToSkiaBlendMode(node.BlendMode),
                    IsAntialias = true
                };

                if (node.Filter is { HasActiveFilter: true } filter)
                {
                    imageFilter = SKImageFilter.CreateBlur(filter.BlurSigmaX, filter.BlurSigmaY);
                    layerPaint.ImageFilter = imageFilter;
                }

                canvas.SaveLayer(layerPaint);
            }
            else
            {
                canvas.Save();
            }

            if (!node.Transform.IsIdentity)
            {
                var transform = node.Transform;
                canvas.Concat(ref transform);
            }

            switch (node)
            {
                case ContainerNode container:
                    var filtered = insideFilteredLayer || node.Filter is { HasActiveFilter: true };
                    foreach (var child in container.Children)
                        RenderNodeCore(child, canvas, activeShader, filtered);
                    break;

                case EmbeddedImageNode image:
                    RenderImage(image, canvas);
                    break;
                case ShapeNode shape:
                    RenderShape(shape, canvas, activeShader);
                    break;
            }
        }
        finally
        {
            canvas.Restore();
            imageFilter?.Dispose();
            layerPaint?.Dispose();
        }
    }

    private static bool IsOutsideClip(ShapeNode shape, SKCanvas canvas)
    {
        if (shape.Transform.Persp0 != 0 || shape.Transform.Persp1 != 0 || shape.Transform.Persp2 != 1
            || shape.BlendMode != LayerBlendMode.Normal) return false;

        var geometryBounds = shape switch
        {
            RectangleShapeNode rectangle => rectangle.Rect,
            PathShapeNode path when path.FillType is SKPathFillType.Winding or SKPathFillType.EvenOdd => path.GetLocalGeometryBounds(),
            EmbeddedImageNode image => image.Viewport,
            _ => (SKRect?)null
        };
        if (geometryBounds is not { } bounds) return false;

        if (shape.Style.Stroke is { IsVisible: true } stroke)
        {
            var miter = stroke.Join == SKStrokeJoin.Miter ? stroke.MiterLimit : 1;
            var outset = stroke.Width / 2 * Math.Max(1.415f, miter);
            bounds.Inflate(outset, outset);
        }
        bounds = shape.Transform.IsIdentity ? bounds : shape.Transform.MapRect(bounds);
        if (shape.Filter is { HasActiveFilter: true } blur)
        {
            // The filter acts in the parent's coordinate system and can contribute beyond the path.
            bounds.Inflate(4 * blur.BlurSigmaX + 1, 4 * blur.BlurSigmaY + 1);
        }
        return canvas.QuickReject(bounds);
    }

    private static void RenderImage(EmbeddedImageNode node, SKCanvas canvas)
    {
        using var image = SKImage.FromEncodedData(node.Png.Span);
        if (image is null) return;
        canvas.ClipRect(node.Viewport);
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.Low };
        canvas.DrawImage(image, node.GetImageBounds(), paint);
    }

    private void RenderShape(ShapeNode shape, SKCanvas canvas, ShaderEffectDescriptor? activeShader)
    {
        using var path = shape.BuildLocalPath();
        if (path.IsEmpty)
        {
            return;
        }

        var bounds = path.TightBounds;
        var shaderDescriptor = shape.ShaderEffect ?? activeShader;

        using var customShader = shaderDescriptor is null ? null : ShaderRegistry.CreateShaderForDescriptor(shaderDescriptor, bounds);
        if (customShader is not null)
        {
            using var shaderPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Shader = customShader,
                IsAntialias = true
            };
            canvas.DrawPath(path, shaderPaint);
        }
        else if (shape.Style.Fill is not null)
        {
            RenderShapeFill(shape.Style.Fill, path, canvas);
        }

        // 2. Outline (Stroke)
        if (shape.Style.Stroke is { IsVisible: true } stroke)
        {
            using var strokeShader = CreatePaintShader(stroke.Paint, bounds);
            using var strokePaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = PaintColor(stroke.Paint, stroke.Color),
                Shader = strokeShader,
                StrokeWidth = stroke.Width,
                StrokeCap = stroke.Cap,
                StrokeJoin = stroke.Join,
                StrokeMiter = stroke.MiterLimit,
                IsAntialias = true
            };

            SKPathEffect? dashEffect = null;
            try
            {
                if (stroke.DashArray is { Length: >= 2 })
                {
                    dashEffect = SKPathEffect.CreateDash(stroke.DashArray, stroke.DashPhase);
                    strokePaint.PathEffect = dashEffect;
                }

                canvas.DrawPath(path, strokePaint);
            }
            finally
            {
                dashEffect?.Dispose();
            }
        }
    }

    private static void RenderShapeFill(ShapeFill fill, SKPath path, SKCanvas canvas)
    {
        using var shader = CreatePaintShader(fill, path.TightBounds);
        using var paint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = PaintColor(fill, SKColors.Transparent),
            Shader = shader,
            IsAntialias = true
        };
        canvas.DrawPath(path, paint);
    }

    private static SKColor PaintColor(ShapeFill? paint, SKColor fallback) => paint switch
    {
        SolidColorFill solid => solid.Color,
        GradientFill gradient => SKColors.White.WithAlpha(
            (byte)Math.Clamp(MathF.Round(gradient.Opacity * 255f), 0f, 255f)),
        TextureFill => SKColors.White,
        _ => fallback
    };

    private static SKShader? CreatePaintShader(ShapeFill? paint, SKRect bounds) => paint switch
    {
        GradientFill gradient => CreateGradientShader(gradient, bounds),
        TextureFill texture => CreateTexturePatternShader(texture),
        _ => null
    };

    private static SKShader CreateGradientShader(GradientFill gradient, SKRect bounds)
    {
        var stops = gradient.Stops.Where(s => float.IsFinite(s.Offset))
            .OrderBy(s => s.Offset).ToArray();
        if (stops.Length == 0 || gradient.UseObjectBoundingBox && (bounds.Width <= 0 || bounds.Height <= 0))
            return SKShader.CreateColor(SKColors.Transparent);
        if (stops.Length == 1 || gradient is LinearGradientFill linear && linear.Start == linear.End
            || gradient is RadialGradientFill { Radius: <= 0 })
            return SKShader.CreateColor(stops[^1].Color);
        var matrix = GradientGeometry.GetLocalMatrix(gradient, bounds);
        if (!matrix.TryInvert(out _)) return SKShader.CreateColor(SKColors.Transparent);
        var colors = stops.Select(s => s.Color).ToArray();
        var offsets = stops.Select(s => Math.Clamp(s.Offset, 0f, 1f)).ToArray();
        var tile = gradient.SpreadMethod switch
        {
            GradientSpreadMethod.Repeat => SKShaderTileMode.Repeat,
            GradientSpreadMethod.Reflect => SKShaderTileMode.Mirror,
            _ => SKShaderTileMode.Clamp
        };
        return gradient switch
        {
            LinearGradientFill line => SKShader.CreateLinearGradient(line.Start, line.End, colors, offsets, tile, matrix),
            RadialGradientFill radial => CreateRadialShader(radial, colors, offsets, tile, matrix),
            _ => SKShader.CreateColor(SKColors.Transparent)
        };
    }

    private static SKShader CreateRadialShader(RadialGradientFill gradient, SKColor[] colors, float[] offsets,
        SKShaderTileMode tile, SKMatrix matrix)
    {
        var focus = gradient.Focus ?? gradient.Center;
        var focalRadius = Math.Clamp(gradient.FocalRadius, 0, gradient.Radius);
        if (focus == gradient.Center && focalRadius == 0)
            return SKShader.CreateRadialGradient(gradient.Center, gradient.Radius, colors, offsets, tile, matrix);
        if (focalRadius == gradient.Radius && focus == gradient.Center)
            return SKShader.CreateColor(colors[^1]);

        if (focalRadius == 0)
        {
            var offset = focus - gradient.Center;
            var distance = MathF.Sqrt(offset.X * offset.X + offset.Y * offset.Y);
            if (distance >= gradient.Radius)
            {
                var scale = gradient.Radius * 0.99999f / distance;
                focus = gradient.Center + new SKPoint(offset.X * scale, offset.Y * scale);
            }
        }
        return SKShader.CreateTwoPointConicalGradient(focus, focalRadius, gradient.Center, gradient.Radius,
            colors, offsets, tile, matrix) ?? SKShader.CreateColor(colors[^1]);
    }

    private static SKShader CreateTexturePatternShader(TextureFill texture)
    {
        var tileSize = Math.Max(4, (int)MathF.Round(texture.Scale));
        using var bitmap = new SKBitmap(tileSize, tileSize);
        using (var tileCanvas = new SKCanvas(bitmap))
        {
            tileCanvas.Clear(texture.SecondaryColor);
            using var primaryPaint = new SKPaint
            {
                Color = texture.PrimaryColor,
                IsAntialias = true,
                Style = SKPaintStyle.Fill
            };

            var half = tileSize * 0.5f;
            switch (texture.PatternKind)
            {
                case TexturePatternKind.Checkerboard:
                    tileCanvas.DrawRect(0, 0, half, half, primaryPaint);
                    tileCanvas.DrawRect(half, half, half, half, primaryPaint);
                    break;

                case TexturePatternKind.DiagonalStripes:
                    primaryPaint.Style = SKPaintStyle.Stroke;
                    primaryPaint.StrokeWidth = Math.Max(1.5f, tileSize * 0.2f);
                    tileCanvas.DrawLine(-half, half, half, -half, primaryPaint);
                    tileCanvas.DrawLine(0, tileSize, tileSize, 0, primaryPaint);
                    tileCanvas.DrawLine(half, tileSize + half, tileSize + half, half, primaryPaint);
                    break;

                case TexturePatternKind.Crosshatch:
                    primaryPaint.Style = SKPaintStyle.Stroke;
                    primaryPaint.StrokeWidth = Math.Max(1f, tileSize * 0.12f);
                    tileCanvas.DrawLine(0, half, tileSize, half, primaryPaint);
                    tileCanvas.DrawLine(half, 0, half, tileSize, primaryPaint);
                    break;

                case TexturePatternKind.Dots:
                default:
                    tileCanvas.DrawCircle(half, half, Math.Max(1.5f, tileSize * 0.25f), primaryPaint);
                    break;
            }
        }

        var localMatrix = Math.Abs(texture.AngleDegrees) > 0.01f
            ? SKMatrix.CreateRotationDegrees(texture.AngleDegrees)
            : SKMatrix.CreateIdentity();

        return SKShader.CreateBitmap(bitmap, SKShaderTileMode.Repeat, SKShaderTileMode.Repeat, localMatrix);
    }

    public static SKBlendMode ToSkiaBlendMode(LayerBlendMode blendMode) => blendMode switch
    {
        LayerBlendMode.Normal => SKBlendMode.SrcOver,
        LayerBlendMode.Multiply => SKBlendMode.Multiply,
        LayerBlendMode.Screen => SKBlendMode.Screen,
        LayerBlendMode.Overlay => SKBlendMode.Overlay,
        LayerBlendMode.Add => SKBlendMode.Plus,
        LayerBlendMode.Subtract => SKBlendMode.Exclusion,
        LayerBlendMode.Difference => SKBlendMode.Difference,
        LayerBlendMode.Darken => SKBlendMode.Darken,
        LayerBlendMode.Lighten => SKBlendMode.Lighten,
        _ => SKBlendMode.SrcOver
    };

}

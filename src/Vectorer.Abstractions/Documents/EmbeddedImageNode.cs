using SkiaSharp;
using Vectorer.Abstractions.Styling;

namespace Vectorer.Abstractions.Documents;

/// <summary>An embedded PNG, with a local SVG viewport and no external file dependency.</summary>
public sealed class EmbeddedImageNode : ShapeNode
{
    public EmbeddedImageNode()
    {
        Name = "Image";
        Style = new ShapeStyle { Fill = new SolidColorFill(SKColors.White), Stroke = null };
    }

    public ReadOnlyMemory<byte> Png { get; init; }
    public SKSizeI PixelSize { get; init; }
    public SKRect Viewport { get; set; }
    public string PreserveAspectRatio { get; init; } = "xMidYMid meet";

    public SKRect GetImageBounds()
    {
        if (PreserveAspectRatio == "none" || PixelSize.Width <= 0 || PixelSize.Height <= 0) return Viewport;
        var pixels = SKRect.Create(PixelSize.Width, PixelSize.Height);
        var image = SvgDocument.GetViewportTransform(Viewport.Width, Viewport.Height, pixels, PreserveAspectRatio).MapRect(pixels);
        image.Offset(Viewport.Left, Viewport.Top);
        return image;
    }

    public override SKPath BuildLocalPath()
    {
        var bounds = SKRect.Intersect(GetImageBounds(), Viewport);
        var path = new SKPath();
        if (!bounds.IsEmpty) path.AddRect(bounds);
        return path;
    }
}

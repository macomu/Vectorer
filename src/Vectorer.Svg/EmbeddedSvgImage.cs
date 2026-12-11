using System.Xml.Linq;
using SkiaSharp;
using Vectorer.Abstractions.Documents;

namespace Vectorer.Svg;

public sealed partial class SvgSerializer
{
    private const string PngDataPrefix = "data:image/png;base64,";
    private const int MaxEmbeddedPixels = 32_000_000;
    private const int MaxEncodedLength = (MaxEmbeddedPixels * 4 * 4 / 3) + 1_000_000;

    private static XElement SerializeImage(EmbeddedImageNode node)
    {
        var element = EmbedImage(node.Viewport, node.Png.Span);
        element.SetAttributeValue("preserveAspectRatio", node.PreserveAspectRatio);
        return element;
    }

    private static XElement EmbedImage(SKRect bounds, ReadOnlySpan<byte> png) => new(SvgNs + "image",
        new XAttribute("x", FormatFloat(bounds.Left)), new XAttribute("y", FormatFloat(bounds.Top)),
        new XAttribute("width", FormatFloat(bounds.Width)), new XAttribute("height", FormatFloat(bounds.Height)),
        new XAttribute("preserveAspectRatio", "none"),
        new XAttribute(XLink + "href", PngDataPrefix + Convert.ToBase64String(png)));

    private static EmbeddedImageNode? ReadEmbeddedImage(XElement element)
    {
        if (element.Annotation<EmbeddedImageNode>() is { } cached) return cached;
        var href = element.Attribute("href")?.Value ?? element.Attribute(XLink + "href")?.Value;
        if (href is null || href.Length > MaxEncodedLength || !href.StartsWith(PngDataPrefix, StringComparison.OrdinalIgnoreCase))
            return null;

        var x = ParseFloat(element.Attribute("x")?.Value, 0);
        var y = ParseFloat(element.Attribute("y")?.Value, 0);
        var width = ParseFloat(element.Attribute("width")?.Value, 0);
        var height = ParseFloat(element.Attribute("height")?.Value, 0);
        if (width <= 0 || height <= 0) return null;
        byte[] png;
        try { png = Convert.FromBase64String(href[PngDataPrefix.Length..]); }
        catch (FormatException) { return null; }

        using var data = SKData.CreateCopy(png);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat != SKEncodedImageFormat.Png
            || (long)codec.Info.Width * codec.Info.Height > MaxEmbeddedPixels) return null;

        var image = new EmbeddedImageNode
        {
            Viewport = SKRect.Create(x, y, width, height), Png = png,
            PixelSize = new SKSizeI(codec.Info.Width, codec.Info.Height),
            PreserveAspectRatio = element.Attribute("preserveAspectRatio")?.Value ?? "xMidYMid meet"
        };
        element.AddAnnotation(image);
        return image;
    }
}

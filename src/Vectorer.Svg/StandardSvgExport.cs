using System.Xml.Linq;
using SkiaSharp;
using Vectorer.Abstractions.Documents;
using Vectorer.Abstractions.Styling;

namespace Vectorer.Svg;

public sealed record SvgRasterImage(SKRect Bounds, byte[] Png);
public sealed record StandardSvgExport(string Svg, int RasterImageCount);

public sealed partial class SvgSerializer
{
    private static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";

    /// <summary>Writes a standalone SVG. The caller supplies rasterization through the document renderer.</summary>
    public StandardSvgExport ExportStandard(SvgDocument document,
        Func<SvgDocument, byte[]> renderComposite, Func<SceneNode, SKMatrix, SvgRasterImage?> renderNode)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(renderComposite);
        ArgumentNullException.ThrowIfNull(renderNode);
        if (!float.IsFinite(document.Width) || !float.IsFinite(document.Height) || document.Width <= 0 || document.Height <= 0)
            throw new ArgumentException("The document needs a positive, finite canvas size.", nameof(document));

        var width = FormatFloat(document.Width);
        var height = FormatFloat(document.Height);
        var root = new XElement(SvgNs + "svg", new XAttribute("width", width), new XAttribute("height", height),
            new XAttribute("viewBox", $"0 0 {width} {height}"), new XAttribute("overflow", "hidden"),
            new XElement(SvgNs + "title", document.Title));
        var scene = new XElement(SvgNs + "g");
        if (document.Opacity < 1)
            scene.SetAttributeValue("opacity", FormatFloat(MathF.Round(document.Opacity * 255) / 255));
        root.Add(scene);
        var viewport = document.GetViewportTransform();
        var context = new WriteContext(document);
        var layers = document.Layers.Where(IsPainted).ToArray();
        var compositeThrough = Array.FindLastIndex(layers, HasBackdropBlend);
        var rasterCount = 0;
        if (compositeThrough >= 0)
        {
            // Blend modes can depend on everything painted earlier, including the canvas background.
            var prefix = new SvgDocument
            {
                Width = document.Width, Height = document.Height, ViewBox = document.ViewBox,
                PreserveAspectRatio = document.PreserveAspectRatio, BackgroundColor = document.BackgroundColor
            };
            prefix.Layers.AddRange(layers.Take(compositeThrough + 1));
            scene.Add(EmbedImage(SKRect.Create(document.Width, document.Height), renderComposite(prefix)));
            rasterCount++;
        }
        else if (document.BackgroundColor.Alpha > 0)
        {
            var color = document.BackgroundColor;
            scene.Add(new XElement(SvgNs + "rect", new XAttribute("width", width), new XAttribute("height", height),
                new XAttribute("fill", Rgb(color)), new XAttribute("fill-opacity", FormatFloat(color.Alpha / 255f))));
        }

        var content = new XElement(SvgNs + "g");
        if (!viewport.IsIdentity) content.SetAttributeValue("transform", FormatMatrix(viewport));
        foreach (var layer in layers.Skip(compositeThrough + 1))
            content.Add(WriteStandardNode(layer, viewport));
        if (content.HasElements) scene.Add(content);
        if (context.Definitions.HasElements) root.AddFirst(context.Definitions);
        if (rasterCount > 0 || root.Descendants(SvgNs + "image").Any())
            root.SetAttributeValue(XNamespace.Xmlns + "xlink", XLink.NamespaceName);
        using var writer = new Utf8StringWriter();
        new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root).Save(writer, SaveOptions.None);
        return new StandardSvgExport(writer.ToString(), rasterCount);

        XElement? WriteStandardNode(SceneNode node, SKMatrix parent)
        {
            if (!IsPainted(node)) return null;
            if (NeedsRasterization(node))
            {
                var image = renderNode(node, parent);
                if (image is null) return null;
                rasterCount++;
                var embedded = EmbedImage(image.Bounds, image.Png);
                embedded.SetAttributeValue("id", node.Id);
                return embedded;
            }

            var element = node switch
            {
                ContainerNode => new XElement(SvgNs + "g"),
                TextShapeNode text => OutlineText(text),
                _ => SerializeNode(node, context)
            };
            foreach (var attribute in element.Attributes().Where(a => a.Name.Namespace == VectorerNs).ToArray())
                attribute.Remove();
            element.SetAttributeValue("id", node.Id);
            if (!node.Transform.IsIdentity) element.SetAttributeValue("transform", FormatMatrix(node.Transform));
            // Match the renderer's threshold and byte precision for opacity on compositing layers.
            element.SetAttributeValue("opacity", node.Opacity < 0.999f
                ? FormatFloat((int)(node.Opacity * 255) / 255f) : null);
            if (node is ContainerNode container)
            {
                var world = SKMatrix.Concat(parent, node.Transform);
                foreach (var child in container.Children) element.Add(WriteStandardNode(child, world));
            }
            else if (node is TextShapeNode shape)
                WriteShapeStyleAttributes(element, shape.Style, context);
            return element;
        }
    }

    private static XElement OutlineText(TextShapeNode text)
    {
        using var outline = text.BuildLocalPath();
        return new XElement(SvgNs + "path", new XAttribute("d", outline.ToSvgPathData()),
            new XAttribute("fill-rule", outline.FillType == SKPathFillType.EvenOdd ? "evenodd" : "nonzero"));
    }

    private static bool IsPainted(SceneNode node) => node.IsVisible && node.Opacity > 0;

    private static bool HasBackdropBlend(SceneNode node) => IsPainted(node) &&
        (node.BlendMode != LayerBlendMode.Normal || node is ContainerNode container && container.Children.Any(HasBackdropBlend));

    private static bool NeedsRasterization(SceneNode node) =>
        node.ShaderEffect is { } effect && string.IsNullOrWhiteSpace(effect.InlineSksl) || node.Filter is { HasActiveFilter: true }
        || node is ShapeNode shape && (NeedsRasterPaint(shape.Style.Fill) || NeedsRasterPaint(shape.Style.Stroke?.Paint))
        || node.Transform.Persp0 != 0 || node.Transform.Persp1 != 0 || node.Transform.Persp2 != 1;

    private static bool NeedsRasterPaint(ShapeFill? paint) => paint is TextureFill or RadialGradientFill { FocalRadius: > 0 }
        || paint is GradientFill { GradientTransform: { } matrix } && (matrix.Persp0 != 0 || matrix.Persp1 != 0 || matrix.Persp2 != 1);

    private static string FormatMatrix(SKMatrix m) =>
        $"matrix({FormatFloat(m.ScaleX)} {FormatFloat(m.SkewY)} {FormatFloat(m.SkewX)} {FormatFloat(m.ScaleY)} {FormatFloat(m.TransX)} {FormatFloat(m.TransY)})";
}

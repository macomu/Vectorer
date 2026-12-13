using SkiaSharp;
using Vectorer.Abstractions.Documents;
using Vectorer.Abstractions.Services;
using Vectorer.Rendering.Export;
using Vectorer.Svg;

namespace Vectorer.App.Services;

internal sealed class StandardSvgExporter(SvgSerializer serializer, PngExportService png)
{
    private const int PreferredScale = 2;
    private const int MaxDimension = 8192;
    private const int MaxPixels = 24_000_000;

    public StandardSvgExport Export(SvgDocument document) =>
        serializer.ExportStandard(document,
            prefix => png.ExportDocumentToBytes(prefix, Options(prefix.Width, prefix.Height, PreferredScale)),
            BakeNode);

    private SvgRasterImage? BakeNode(SceneNode node, SKMatrix parent)
    {
        // Two transparent units also preserve antialiasing at the crop and avoid subpixel-sized surfaces.
        const float padding = 2;
        SceneNode[] nodes = [node];
        if (PngExportService.TryGetSelectionRenderBounds(null, nodes, padding) is not { } bounds)
            return null;
        var scale = Math.Max(1, Math.Max(
            Math.Sqrt((double)parent.ScaleX * parent.ScaleX + (double)parent.SkewY * parent.SkewY),
            Math.Sqrt((double)parent.SkewX * parent.SkewX + (double)parent.ScaleY * parent.ScaleY)));
        var options = Options(bounds.Width, bounds.Height, PreferredScale * scale) with { Padding = padding };
        return new SvgRasterImage(bounds, png.ExportSelectionToBytes(nodes, options));
    }

    private static PngExportOptions Options(float width, float height, double preferredScale)
    {
        if (!float.IsFinite(width) || !float.IsFinite(height) || width <= 0 || height <= 0)
            throw new InvalidOperationException("The SVG raster bounds are invalid.");
        var scale = Math.Min(preferredScale, Math.Min(MaxDimension / Math.Max((double)width, height),
            Math.Sqrt(MaxPixels / ((double)width * height))));
        return new PngExportOptions(Math.Max(1, (int)Math.Floor(width * scale)),
            Math.Max(1, (int)Math.Floor(height * scale)));
    }
}

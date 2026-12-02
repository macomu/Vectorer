using System.Text;
using SkiaSharp;
using Vectorer.Abstractions.Documents;
using Vectorer.Abstractions.Styling;
using Xunit;

namespace Vectorer.Svg.Tests;

public sealed class SvgImportDiagnosticTests
{
    [Fact]
    public void Import_IdentifiesElementsAttributesAndStylesBeforeExpandingTheXml()
    {
        const string svg = """
            <?xml-stylesheet type="text/css" href="external.css"?>
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 120 64">
              <defs><clipPath id="crop"><circle cx="16" cy="16" r="16"/></clipPath></defs>
              <g transform="translate(12 4)">
                <path d="M0 12 H32 V36 H0 Z" clip-path="url(#crop)" style="fill: #28699c; mask: url(#mask)"/>
                <image href="external.png" width="20" height="20"/>
              </g>
            </svg>
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(svg));
        var reader = new SvgSerializer();
        var import = reader.Import(input);

        Assert.Equal(new[]
        {
            new SvgImportDiagnostic(SvgImportIssue.ProcessingInstruction, "xml-stylesheet", null, 1),
            new SvgImportDiagnostic(SvgImportIssue.UnsupportedElement, "clipPath", null, 3),
            new SvgImportDiagnostic(SvgImportIssue.UnsupportedAttribute, "path", "clip-path", 5),
            new SvgImportDiagnostic(SvgImportIssue.UnsupportedStyle, "path", "mask", 5),
            new SvgImportDiagnostic(SvgImportIssue.UnsupportedElement, "image", null, 6)
        }, import.Diagnostics);
        var group = Assert.IsType<GroupNode>(Assert.Single(import.Document.Layers[0].Children));
        var path = Assert.IsType<PathShapeNode>(Assert.Single(group.Children));
        Assert.Equal(new SolidColorFill(SKColor.Parse("#28699C")), path.Style.Fill);
    }

    [Fact]
    public void ImportAndSave_RetainRadialPaintTemplatesUnitsAndFocus()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"
                 width="200" height="100" viewBox="10 20 200 100">
              <defs>
                <linearGradient id="colors">
                  <stop offset="0" stop-color="#124780"/><stop offset="1" stop-color="#ffffff"/>
                </linearGradient>
                <radialGradient id="light" xlink:href="#colors" gradientUnits="userSpaceOnUse"
                    cx="50%" cy="50%" fx="25%" r="50%" fr="5%" gradientTransform="translate(2 3)" spreadMethod="reflect"/>
              </defs>
              <rect x="10" y="20" width="200" height="100" fill="url(#light)" fill-opacity=".55"
                    stroke="url(#light)" stroke-width="4" />
            </svg>
            """;
        var reader = new SvgSerializer();
        var imported = Read(svg);
        Assert.Empty(imported.Diagnostics);
        var rectangle = Assert.IsType<RectangleShapeNode>(Assert.Single(imported.Document.Layers[0].Children));
        var paint = Assert.IsType<RadialGradientFill>(rectangle.Style.Fill);
        Assert.Equal(new SKPoint(100, 50), paint.Center);
        Assert.Equal(new SKPoint(50, 50), paint.Focus);
        Assert.Equal(79.05694f, paint.Radius, 4);
        Assert.Equal(7.905694f, paint.FocalRadius, 4);
        Assert.Equal(.55f, paint.Opacity);
        Assert.Equal(GradientSpreadMethod.Reflect, paint.SpreadMethod);
        Assert.Equal(SKMatrix.CreateTranslation(2, 3), paint.GradientTransform);
        Assert.Equal(2, paint.Stops.Count);
        Assert.IsType<RadialGradientFill>(rectangle.Style.Stroke!.Paint);

        var saved = Read(reader.SerializeToString(imported.Document));
        Assert.Empty(saved.Diagnostics);
        var restored = Assert.IsType<RectangleShapeNode>(Assert.Single(saved.Document.Layers[0].Children));
        var restoredPaint = Assert.IsType<RadialGradientFill>(restored.Style.Fill);
        Assert.Equal(paint.Stops, restoredPaint.Stops);
        Assert.Equal(paint with { Stops = restoredPaint.Stops }, restoredPaint);

        SvgImportResult Read(string xml)
        {
            using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
            return reader.Import(input);
        }
    }
}

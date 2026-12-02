using SkiaSharp;
using Vectorer.Abstractions.Documents;
using Vectorer.Abstractions.Services;
using Vectorer.Abstractions.Styling;
using Vectorer.Rendering.Export;
using Vectorer.Rendering.Shaders;
using Vectorer.SamplePlugin;
using Xunit;

namespace Vectorer.Rendering.Tests;

public sealed class RenderingAndPngExportTests
{
    [Fact]
    public void ExportDocument_ReportsAnUnavailablePngSurface()
    {
        var service = new PngExportService(new SkiaDocumentRenderer());
        var error = Assert.Throws<InvalidOperationException>(() => service.ExportDocumentToBytes(
            SvgDocument.CreateDefault(), new PngExportOptions(TargetWidth: 0, TargetHeight: 10)));
        Assert.Contains("Cannot allocate", error.Message);
    }
    [Fact]
    public void RenderDocumentAndExport_ApplyRootOpacityOnceAfterCompositingLayers()
    {
        var document = SvgDocument.CreateDefault(20, 20);
        document.Opacity = 0.5f;
        var top = new LayerNode();
        document.Layers.Add(top);
        document.Layers[0].Children.Add(new RectangleShapeNode
        {
            Rect = new SKRect(0, 0, 20, 20),
            Style = new ShapeStyle { Fill = new SolidColorFill(SKColors.Red) }
        });
        top.Children.Add(new RectangleShapeNode
        {
            Rect = new SKRect(0, 0, 20, 20),
            Style = new ShapeStyle { Fill = new SolidColorFill(SKColors.Blue) }
        });
        var renderer = new SkiaDocumentRenderer();
        using var bitmap = new SKBitmap(20, 20);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        renderer.RenderDocument(document, canvas);
        var expected = SKColors.Blue.WithAlpha(128);
        Assert.Equal(expected, bitmap.GetPixel(10, 10));

        using var png = SKBitmap.Decode(new PngExportService(renderer).ExportDocumentToBytes(document));
        Assert.Equal(expected, png.GetPixel(10, 10));
    }

    [Fact]
    public void RenderDocument_UsesRegularFillForInactiveInlineShader()
    {
        var document = SvgDocument.CreateDefault(20, 20);
        document.Layers[0].Children.Add(new RectangleShapeNode
        {
            Rect = new SKRect(0, 0, 20, 20),
            Style = new ShapeStyle { Fill = new SolidColorFill(SKColors.Blue) },
            ShaderEffect = new ShaderEffectDescriptor("custom", "half4 main(float2 p) { return half4(1, 0, 0, 1); }")
        });
        using var bitmap = new SKBitmap(20, 20);
        using var canvas = new SKCanvas(bitmap);
        new SkiaDocumentRenderer().RenderDocument(document, canvas);
        Assert.Equal(SKColors.Blue, bitmap.GetPixel(10, 10));
    }
    [Fact]
    public void ViewportCulling_PreservesExtendedStrokeAndBlurAndRefreshesEditedBounds()
    {
        using var bitmap = new SKBitmap(40, 40);
        using var canvas = new SKCanvas(bitmap);
        var renderer = new SkiaDocumentRenderer();
        var path = new PathShapeNode("M -3,1 V 17")
        {
            Style = new ShapeStyle { Fill = null, Stroke = new StrokeStyle(SKColors.Red, 10) }
        };
        renderer.RenderNode(path, canvas);
        Assert.Equal(SKColors.Red, bitmap.GetPixel(0, 8));

        canvas.Clear(SKColors.Transparent);
        path.SvgPathData = "M -8,10 H -1 V 26 H -8 Z";
        path.Style = new ShapeStyle { Fill = new SolidColorFill(SKColors.Blue), Stroke = null };
        path.Filter = new FilterSettings(4, 2);
        renderer.RenderNode(path, canvas);
        Assert.True(bitmap.GetPixel(1, 18).Alpha > 0);
        Assert.Equal(0, bitmap.GetPixel(22, 18).Alpha);

        canvas.Clear(SKColors.Transparent);
        path.SvgPathData = "M 21,10 H 32 V 26 H 21 Z";
        path.Filter = null;
        renderer.RenderNode(path, canvas);
        Assert.Equal(SKColors.Blue, bitmap.GetPixel(22, 18));
    }

    [Fact]
    public void RenderDocument_AppliesNonZeroViewBoxAndRestoresCanvasMatrix()
    {
        var document = SvgDocument.CreateDefault(100, 100); document.ViewBox = new SKRect(10, 20, 60, 70);
        var rect = new RectangleShapeNode { Rect = new SKRect(10, 20, 35, 45) };
        rect.Style.Fill = new SolidColorFill(SKColors.Red); rect.Style.Stroke = null;
        document.Layers[0].Children.Add(rect);
        using var bitmap = new SKBitmap(100, 100); using var canvas = new SKCanvas(bitmap); canvas.Clear(SKColors.Transparent);
        var matrix = canvas.TotalMatrix; new SkiaDocumentRenderer().RenderDocument(document, canvas);
        Assert.Equal(SKColors.Red, bitmap.GetPixel(20, 20)); Assert.Equal(0, bitmap.GetPixel(80, 80).Alpha);
        Assert.Equal(matrix, canvas.TotalMatrix);
    }
    [Fact]
    public void RenderDocument_AppliesNestedTransformsWithoutLosingGeometry()
    {
        var document = SvgDocument.CreateDefault(200, 200);
        document.Layers[0].Transform = SKMatrix.CreateTranslation(50, 20);
        var group = new GroupNode { Transform = SKMatrix.CreateScale(2, 2) };
        var shape = new RectangleShapeNode { Rect = new SKRect(0, 0, 20, 20), Transform = SKMatrix.CreateTranslation(10, 15) };
        shape.Style.Fill = new SolidColorFill(SKColors.Red);
        shape.Style.Stroke = null;
        group.Children.Add(shape);
        document.Layers[0].Children.Add(group);
        using var bitmap = new SKBitmap(200, 200);
        using var canvas = new SKCanvas(bitmap);
        var renderer = new SkiaDocumentRenderer();
        for (var i = 0; i < 3; i++)
        {
            canvas.Clear(SKColors.Transparent);
            renderer.RenderDocument(document, canvas);
            Assert.Equal(SKColors.Red, bitmap.GetPixel(80, 60));
            Assert.Equal(0, bitmap.GetPixel(10, 10).Alpha);
        }
        Assert.Equal(SKMatrix.CreateTranslation(10, 15), shape.Transform);
    }

    [Fact]
    public void ExportDocumentToBytes_RespectsTargetDimensions()
    {
        var doc = SvgDocument.CreateDefault(400, 300);
        doc.Layers[0].Children.Add(new EllipseShapeNode
        {
            Center = new SKPoint(200, 150),
            RadiusX = 90,
            RadiusY = 90
        });

        var shaderRegistry = new ShaderEffectRegistry();
        shaderRegistry.Register(new SunsetWaveShaderProvider());
        var renderer = new SkiaDocumentRenderer(shaderRegistry);
        var exporter = new PngExportService(renderer);

        var pngBytes = exporter.ExportDocumentToBytes(doc, new PngExportOptions(TargetWidth: 800, TargetHeight: 600));
        Assert.NotEmpty(pngBytes);

        using var bitmap = SKBitmap.Decode(pngBytes);
        Assert.NotNull(bitmap);
        Assert.Equal(800, bitmap.Width);
        Assert.Equal(600, bitmap.Height);
    }

    [Fact]
    public void ExportSelectionToBytes_ExportsOnlySelectedObjectWithSpecifiedSize()
    {
        var star = PolygonShapeNode.CreateConcaveStar(new SKPoint(150, 150), 80f, 35f, 6);
        star.ShaderEffect = new ShaderEffectDescriptor(SampleVectorerPlugin.SunsetWaveShaderId);

        var shaderRegistry = new ShaderEffectRegistry();
        shaderRegistry.Register(new SunsetWaveShaderProvider());
        var renderer = new SkiaDocumentRenderer(shaderRegistry);
        var exporter = new PngExportService(renderer);

        var pngBytes = exporter.ExportSelectionToBytes([star], new PngExportOptions(TargetWidth: 256, TargetHeight: 256));
        Assert.NotEmpty(pngBytes);

        using var bitmap = SKBitmap.Decode(pngBytes);
        Assert.NotNull(bitmap);
        Assert.Equal(256, bitmap.Width);
        Assert.Equal(256, bitmap.Height);
    }

    [Fact]
    public async Task ExportLayersBatchAsync_ExportsEachVisibleLayerToSeparatePngFile()
    {
        var doc = new SvgDocument { Width = 300, Height = 200 };
        var layer1 = new LayerNode { Name = "Background", BlendMode = LayerBlendMode.Normal };
        layer1.Children.Add(new RectangleShapeNode { Rect = new SKRect(10, 10, 290, 190) });

        var layer2 = new LayerNode { Name = "Foreground Add", BlendMode = LayerBlendMode.Add };
        layer2.Children.Add(new EllipseShapeNode { Center = new SKPoint(150, 100), RadiusX = 60, RadiusY = 60 });

        doc.Layers.Add(layer1);
        doc.Layers.Add(layer2);

        var renderer = new SkiaDocumentRenderer();
        var exporter = new PngExportService(renderer);

        var tempDir = Path.Combine(Path.GetTempPath(), $"vectorer_batch_test_{Guid.NewGuid():N}");
        try
        {
            var files = await exporter.ExportLayersBatchAsync(
                doc,
                tempDir,
                filePrefix: "batch",
                visibleLayersOnly: true,
                options: new PngExportOptions(TargetWidth: 600, TargetHeight: 400));

            Assert.Equal(2, files.Count);
            foreach (var file in files)
            {
                Assert.True(File.Exists(file));
                using var bmp = SKBitmap.Decode(file);
                Assert.Equal(600, bmp.Width);
                Assert.Equal(400, bmp.Height);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}

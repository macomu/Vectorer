using System.Diagnostics;
using SkiaSharp;
using Vectorer.Abstractions.Documents;
using Vectorer.Abstractions.Styling;
using Vectorer.App.ViewModels;
using Vectorer.Rendering;
using Vectorer.Svg;
using Xunit;

namespace Vectorer.App.Tests;

public sealed class LargeDocumentPerformanceTests
{
    [Fact]
    public void LargeDocument_RoundTripsRendersAndReusesSnapGeometryDuringPreview()
    {
        const int count = 5000;
        var document = SvgDocument.CreateDefault(1000, 500);
        for (var i = 0; i < count; i++)
        {
            var x = i % 100 * 10; var y = i / 100 * 10;
            var rectangle = new RectangleShapeNode { Rect = SKRect.Create(x, y, 6, 6) };
            rectangle.Style.Fill = new SolidColorFill(SKColors.Red); rectangle.Style.Stroke = null;
            document.Layers[0].Children.Add(rectangle);
        }
        var serializer = new SvgSerializer(); var stopwatch = Stopwatch.StartNew();
        var xml = serializer.SerializeToString(document); var serializeMs = stopwatch.Elapsed.TotalMilliseconds;
        stopwatch.Restart(); var restored = serializer.DeserializeFromString(xml); var parseMs = stopwatch.Elapsed.TotalMilliseconds;
        Assert.Equal(count, restored.Layers[0].Children.Count);
        using var bitmap = new SKBitmap(1000, 500); using var canvas = new SKCanvas(bitmap); var renderer = new SkiaDocumentRenderer();
        renderer.RenderDocument(restored, canvas); stopwatch.Restart();
        for (var i = 0; i < 3; i++) { canvas.Clear(SKColors.Transparent); renderer.RenderDocument(restored, canvas); }
        var renderMs = stopwatch.Elapsed.TotalMilliseconds / 3;
        Assert.Equal(SKColors.Red, bitmap.GetPixel(2, 2)); Assert.Equal(0, bitmap.GetPixel(8, 8).Alpha);
        var vm = new MainWindowViewModel { CurrentDocument = restored, ActiveLayer = restored.Layers[0], SnapToGrid = true }; vm.SelectNodes([]);
        stopwatch.Restart(); vm.SnapPoint(new(51, 51)); var buildSnapMs = stopwatch.Elapsed.TotalMilliseconds;
        stopwatch.Restart(); for (var i = 0; i < 100; i++) { vm.SnapPoint(new(51, 51)); vm.RequestRedraw(false); }
        var previewSnapMs = stopwatch.Elapsed.TotalMilliseconds / 100;
        // This is a reproducible measurement, not a machine-dependent timing assertion.
        Console.WriteLine($"[PERF] shapes={count}; svgBytes={System.Text.Encoding.UTF8.GetByteCount(xml)}; serializeMs={serializeMs:F2}; parseMs={parseMs:F2}; renderMs={renderMs:F2}; snapBuildMs={buildSnapMs:F2}; previewSnapMs={previewSnapMs:F2}");
        Assert.Equal(new SKPoint(50, 50), vm.SnapPoint(new(51, 51)));
    }

    [Fact]
    public void MixedDocument_MeasuresZoomPanAndDragThroughRasterization()
    {
        var document = SvgDocument.CreateDefault(2400, 1500);
        var layer = document.Layers[0];
        var pathData = "M 0 12 C 6 -10 21 35 33 10 S 58 -5 63 22 Q 22 44 0 12 Z";
        for (var i = 0; i < 5000; i++)
        {
            ShapeNode node = (i % 25) switch
            {
                0 => new TextShapeNode { Text = "Vectorer", Position = new SKPoint(0, 14), FontSize = 14 },
                1 or 2 => new PathShapeNode(pathData) { Filter = new FilterSettings(2, 3) },
                _ => new PathShapeNode(pathData)
            };
            node.Transform = SKMatrix.CreateTranslation(i % 100 * 24, i / 100 * 30);
            node.Style.Stroke = null;
            layer.Children.Add(node);
        }

        var vm = new MainWindowViewModel { CurrentDocument = document, ActiveLayer = layer };
        var selected = new RectangleShapeNode { Rect = SKRect.Create(38, 42, 35, 30) };
        selected.Style.Fill = new SolidColorFill(SKColors.Red);
        layer.Children.Add(selected);
        vm.SelectNodes([selected]);
        vm.SnapToGrid = true;
        using var bitmap = new SKBitmap(720, 480);
        using var canvas = new SKCanvas(bitmap);
        var renderer = vm.DocumentRenderer;
        Render(2, 0);
        var zoom = Measure(i => Render(1.5f + i * 0.1f, 0));
        var pan = Measure(i => Render(2, -i * 15));
        vm.BeginInteraction(new SKPoint(48, 57), false);
        var drag = Measure(i =>
        {
            vm.UpdateInteraction(new SKPoint(79 + i * 4, 80 + i * 2), false, false);
            Render(2, 0);
        });
        vm.EndInteraction();
        Console.WriteLine($"[PERF] mixed shapes={layer.Children.Count} zoom p50/p95={zoom} ms; pan p50/p95={pan} ms; drag p50/p95={drag} ms");
        Assert.False(selected.Transform.IsIdentity);
        Assert.Contains(bitmap.Pixels, color => color.Red == 255 && color.Green == 0);

        void Render(float scale, float offset)
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Save();
            canvas.Translate(offset, 0);
            canvas.Scale(scale);
            renderer.RenderDocument(document, canvas);
            canvas.Restore();
        }

        static string Measure(Action<int> operation)
        {
            const int samples = 12;
            var times = new double[samples];
            for (var i = 0; i < samples; i++)
            {
                var start = Stopwatch.GetTimestamp();
                operation(i);
                times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            Array.Sort(times);
            return $"{times[(samples - 1) / 2]:F2}/{times[(int)Math.Ceiling(samples * 0.95) - 1]:F2}";
        }
    }
}

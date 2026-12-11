using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using SkiaSharp;
using Vectorer.Abstractions.Documents;
using Vectorer.Abstractions.Plugins;
using Vectorer.Abstractions.Styling;
using Vectorer.App.Services;
using Vectorer.App.ViewModels;
using Vectorer.Rendering;
using Vectorer.Svg;
using Xunit;

namespace Vectorer.App.Tests;

public sealed class RecoveryAndStandardSvgTests
{
    [Fact]
    public async Task StandardSvg_BakesShaderAndBackdropButKeepsLaterVectorsAndPortableText()
    {
        var document = SvgDocument.CreateDefault(160, 108);
        document.Title = "Delivery";
        document.BackgroundColor = new SKColor(60, 70, 80);
        document.Opacity = .8f;
        var first = document.Layers[0];
        first.Children.Add(Rect(0, 0, 60, 72, new SKColor(90, 210, 70)));
        var blend = Rect(26, 0, 48, 60, new SKColor(180, 40, 120));
        blend.BlendMode = LayerBlendMode.Subtract;
        first.Children.Add(blend);
        var last = new LayerNode { Transform = SKMatrix.CreateTranslation(10, 6) };
        document.Layers.Add(last);
        var shader = Rect(78, 10, 36, 32, SKColors.Black);
        shader.ShaderEffect = new ShaderEffectDescriptor("test.pattern");
        last.Children.Add(shader);
        last.Children.Add(Rect(118, 55, 25, 35, SKColors.RoyalBlue));
        var texture = Rect(0, 76, 46, 21, SKColors.Transparent);
        texture.Style.Fill = new TextureFill(TexturePatternKind.Checkerboard, SKColors.Yellow, SKColors.Crimson);
        last.Children.Add(texture);
        last.Children.Add(new TextShapeNode { Text = "SVG", Position = new SKPoint(70, 86), FontSize = 18 });
        var dialogs = new MemoryDialogs();
        var vm = new MainWindowViewModel { CurrentDocument = document, FileDialogs = dialogs };
        Assert.IsType<SkiaDocumentRenderer>(vm.DocumentRenderer).ShaderRegistry.Register(new ColorShaderProvider());

        await vm.ExportStandardSvgCommand.ExecuteAsync(null);

        var xml = XDocument.Parse(Encoding.UTF8.GetString(dialogs.Saved!));
        var ns = SvgSerializer.SvgNs;
        Assert.Equal(3, xml.Descendants(ns + "image").Count());
        Assert.Single(xml.Descendants(ns + "rect"));
        Assert.Single(xml.Descendants(ns + "path"));
        Assert.Empty(xml.Descendants(ns + "text"));
        Assert.DoesNotContain(xml.Descendants().Attributes(), a => a.Name.Namespace == SvgSerializer.VectorerNs
            || a.Value == SvgSerializer.VectorerNs.NamespaceName);
        Assert.Same(document, vm.CurrentDocument);

        using var svg = new MemoryStream(dialogs.Saved!);
        var imported = new SvgSerializer().Import(svg);
        Assert.Empty(imported.Diagnostics);
        using var original = Draw(document, vm);
        using var exported = Draw(imported.Document, vm);
        foreach (var point in new[] { new SKPointI(9, 20), new(29, 20), new(72, 31), new(90, 22), new(112, 22), new(136, 68), new(12, 84), new(22, 84), new(2, 105) })
        {
            var before = original.GetPixel(point.X, point.Y);
            var after = exported.GetPixel(point.X, point.Y);
            // Rasterizing at 2x and resampling can round color channels differently.
            Assert.InRange(Math.Abs(before.Red - after.Red), 0, 2);
            Assert.InRange(Math.Abs(before.Green - after.Green), 0, 2);
            Assert.InRange(Math.Abs(before.Blue - after.Blue), 0, 2);
            Assert.Equal(before.Alpha, after.Alpha);
        }
        Assert.NotEqual(original.GetPixel(90, 22), original.GetPixel(112, 22));
    }

    [Fact]
    public async Task StandardSvg_RefusesToReplaceTheEditableSource()
    {
        var dialogs = new MemoryDialogs { Source = "<svg xmlns='http://www.w3.org/2000/svg'><rect width='5' height='6'/></svg>", SameTarget = true };
        var vm = new MainWindowViewModel { FileDialogs = dialogs };
        await vm.OpenDocumentCommand.ExecuteAsync(null);
        await vm.ExportStandardSvgCommand.ExecuteAsync(null);
        Assert.Null(dialogs.Saved);
        Assert.NotEmpty(dialogs.Errors);
    }

    [Fact]
    public async Task Recovery_OffersOrphanedWorkAndProtectsAnImportedOriginal()
    {
        var directory = Path.Combine(Path.GetTempPath(), "vectorer-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".json");
        var original = new Uri(Path.Combine(directory, "source.svg"));
        try
        {
            var snapshot = SvgDocument.CreateDefault();
            snapshot.Title = "Unsaved";
            snapshot.Layers[0].Children.Add(Rect(4, 4, 8, 8, SKColors.Red));
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { Svg = new SvgSerializer().SerializeToString(snapshot), ProtectedSource = original.AbsoluteUri }));
            var dialogs = new MemoryDialogs { Recovery = RecoveryDecision.Recover, Destination = original };
            var vm = new MainWindowViewModel { FileDialogs = dialogs };
            await vm.InitializeDocumentRecoveryAsync(directory);
            Assert.Equal("Unsaved", vm.CurrentDocument.Title);
            Assert.True(vm.HasUnsavedChanges);
            Assert.Single(vm.CurrentDocument.Layers[0].Children);

            var otherDialogs = new MemoryDialogs { Recovery = RecoveryDecision.Recover };
            var other = new MainWindowViewModel { FileDialogs = otherDialogs };
            await other.InitializeDocumentRecoveryAsync(directory);
            Assert.Equal(0, otherDialogs.RecoveryPrompts);
            await vm.SaveDocumentAsCommand.ExecuteAsync(null);
            Assert.Null(dialogs.Saved);
            Assert.True(File.Exists(path));

            dialogs.Destination = new Uri(Path.Combine(directory, "copy.svg"));
            await vm.SaveDocumentAsCommand.ExecuteAsync(null);
            Assert.NotNull(dialogs.Saved);
            Assert.False(vm.HasUnsavedChanges);
            Assert.False(File.Exists(path));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task Recovery_CapturesNewDocumentsAndClearsTheSnapshotOnSave()
    {
        var directory = Path.Combine(Path.GetTempPath(), "vectorer-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var dialogs = new MemoryDialogs();
            var vm = new MainWindowViewModel { FileDialogs = dialogs };
            await vm.InitializeDocumentRecoveryAsync(directory);
            vm.AddCircleCommand.Execute(null);
            await vm.CaptureDocumentRecoveryAsync();
            var path = Assert.Single(Directory.GetFiles(directory, "*.json"));
            Assert.Contains("ellipse", await File.ReadAllTextAsync(path));
            await vm.SaveDocumentCommand.ExecuteAsync(null);
            Assert.NotNull(dialogs.Saved);
            Assert.Empty(Directory.GetFiles(directory));
            Assert.False(vm.HasUnsavedChanges);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static RectangleShapeNode Rect(float x, float y, float w, float h, SKColor fill) => new()
    {
        Rect = SKRect.Create(x, y, w, h), Style = new ShapeStyle { Fill = new SolidColorFill(fill), Stroke = null }
    };

    private static SKBitmap Draw(SvgDocument document, MainWindowViewModel vm)
    {
        var bitmap = new SKBitmap((int)document.Width, (int)document.Height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        vm.DocumentRenderer.RenderDocument(document, canvas);
        return bitmap;
    }

    private sealed class ColorShaderProvider : IShaderEffectProvider
    {
        public string ShaderId => "test.pattern";
        public string DisplayName => "Test pattern";
        public string SkslSource => "";
        public IReadOnlyDictionary<string, float> DefaultUniforms { get; } = new Dictionary<string, float>();
        public SKShader CreateShader(SKRect objectBounds, IReadOnlyDictionary<string, float>? uniforms) =>
            SKShader.CreateLinearGradient(new SKPoint(objectBounds.Left, 0), new SKPoint(objectBounds.Right, 0),
                [SKColors.Orange, SKColors.Purple], [0, 1], SKShaderTileMode.Clamp);
    }

    private sealed class MemoryDialogs : IEditorFileDialogs
    {
        private static readonly Uri Original = new(Path.Combine(Path.GetTempPath(), "vectorer-original.svg"));
        public string? Source { get; init; }
        public bool SameTarget { get; init; }
        public Uri? Destination { get; set; }
        public byte[]? Saved { get; private set; }
        public RecoveryDecision Recovery { get; init; }
        public int RecoveryPrompts { get; private set; }
        public List<string> Errors { get; } = [];

        public Task<EditorFile?> OpenSvgAsync() => Task.FromResult<EditorFile?>(new("original.svg",
            () => Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes(Source!))),
            () => throw new NotSupportedException(), Original));

        public Task<EditorFile?> SaveSvgAsync(string suggestedName) => Task.FromResult<EditorFile?>(
            new EditorFile(suggestedName, () => throw new NotSupportedException(), () => throw new NotSupportedException(),
                SameTarget ? Original : Destination ?? new Uri(Path.Combine(Path.GetTempPath(), "vectorer-copy.svg")))
            {
                SaveContentsAsync = bytes => { Saved = bytes.ToArray(); return Task.CompletedTask; }
            });

        public Task<bool> ConfirmDiscardAsync() => Task.FromResult(true);
        public Task ShowErrorAsync(string message) { Errors.Add(message); return Task.CompletedTask; }
        public Task<RecoveryDecision> ConfirmRecoveryAsync(DateTimeOffset savedAt)
        {
            RecoveryPrompts++;
            return Task.FromResult(Recovery);
        }
    }
}

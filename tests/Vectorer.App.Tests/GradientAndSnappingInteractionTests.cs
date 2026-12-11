using SkiaSharp;
using Vectorer.Abstractions.Documents;
using Vectorer.Abstractions.Styling;
using Vectorer.App.ViewModels;
using Xunit;

namespace Vectorer.App.Tests;

public sealed class GradientAndSnappingInteractionTests
{
    [Fact]
    public void CanvasGradientDrag_UsesLocalPaintCoordinatesAndOneUndoStep()
    {
        var vm = new MainWindowViewModel();
        var original = new LinearGradientFill([new(0, SKColors.Red), new(1, SKColors.Blue)], new(0, 0.5f), new(1, 0.5f));
        var shape = new RectangleShapeNode { Rect = SKRect.Create(20, 30, 100, 80), Transform = SKMatrix.CreateTranslation(45, 0) };
        shape.Style.Fill = original;
        vm.ActiveLayer!.Children.Add(shape);
        vm.SelectNodes([shape]);
        vm.FillPaintEditor.IsCanvasEditing = true;

        vm.BeginInteraction(new(165, 70), false);
        vm.UpdateInteraction(new(150, 74), false, false);
        vm.UpdateInteraction(new(125, 90), false, false);
        vm.EndInteraction();
        var moved = Assert.IsType<LinearGradientFill>(shape.Style.Fill);
        Assert.Equal(.6f, moved.End.X, 5);
        Assert.Equal(.75f, moved.End.Y, 5);
        vm.UndoCommand.Execute(null);
        Assert.Equal(original, shape.Style.Fill);
        Assert.False(vm.HasUnsavedChanges);
        vm.RedoCommand.Execute(null);
        Assert.Equal(moved, shape.Style.Fill);
    }

    [Fact]
    public void RadialStroke_InspectorAndCanvasShareGeometryAndCancelRestoresIt()
    {
        var vm = new MainWindowViewModel();
        var shape = new RectangleShapeNode { Rect = SKRect.Create(20, 30, 100, 100) };
        vm.ActiveLayer!.Children.Add(shape);
        vm.SelectNodes([shape]);
        vm.StrokePaintEditor.ModeIndex = 4;
        vm.StrokePaintEditor.Radius = 35;
        var original = Assert.IsType<RadialGradientFill>(shape.Style.Stroke!.Paint);
        vm.StrokePaintEditor.IsCanvasEditing = true;

        vm.BeginInteraction(new(105, 80), false);
        vm.UpdateInteraction(new(125, 80), false, false);
        Assert.Equal(.55f, Assert.IsType<RadialGradientFill>(shape.Style.Stroke!.Paint).Radius, 5);
        vm.CancelInteraction();
        Assert.Equal(original, shape.Style.Stroke!.Paint);
        Assert.Equal(35, vm.StrokePaintEditor.Radius);
    }

    [Fact]
    public void SnapTargets_CanBeUsedIndependently()
    {
        var vm = new MainWindowViewModel
        {
            SnapToGrid = true, SnapGrid = false, SnapVertices = true, SnapBounds = false
        };
        vm.ActiveLayer!.Children.Add(new RectangleShapeNode { Rect = SKRect.Create(40, 40, 60, 60) });
        Assert.Equal(new SKPoint(40, 40), vm.SnapPoint(new(43, 44)));
        Assert.Equal(new SKPoint(72, 42), vm.SnapPoint(new(72, 42)));

        vm.SnapVertices = false;
        vm.SnapBounds = true;
        Assert.Equal(new SKPoint(72, 40), vm.SnapPoint(new(72, 42)));
        vm.SnapBounds = false;
        vm.SnapGrid = true;
        Assert.Equal(new SKPoint(60, 60), vm.SnapPoint(new(51, 51)));
        vm.SnapToGrid = false;
        Assert.Equal(new SKPoint(51, 51), vm.SnapPoint(new(51, 51)));
    }
}

using SkiaSharp;
using Vectorer.Abstractions.Documents;
using Vectorer.Abstractions.Styling;
using Vectorer.App.ViewModels;
using Vectorer.Core.Commands;
using Vectorer.Core.Geometry;

namespace Vectorer.App.Tools;

internal sealed class GradientGesture(MainWindowViewModel workspace)
{
    private ShapeNode? _shape;
    private GradientFill? _before;
    private SKMatrix _inverse;
    private SKPoint _grabOffset;
    private bool _stroke;
    private int _handle;

    public bool IsActive => _shape is not null;

    internal static SKPoint[] GetHandles(MainWindowViewModel workspace) =>
        TryGetTarget(workspace, out _, out var positions, out _) ? positions : [];

    private static bool TryGetTarget(MainWindowViewModel workspace, out ShapeNode? shape, out SKPoint[] positions,
        out SKMatrix matrix)
    {
        shape = null;
        positions = [];
        matrix = SKMatrix.CreateIdentity();
        if (workspace.GradientCanvasStroke is not { } stroke || workspace.SelectedNodes.Count != 1
            || workspace.ActiveTool != DrawingTool.Select || workspace.IsShapeEditing)
            return false;

        var entry = workspace.GetEditableNodes().FirstOrDefault(e => e.Node == workspace.SelectedNodes[0]);
        if (entry.Node is not ShapeNode candidate || GetPaint(candidate, stroke) is not { } gradient)
            return false;
        using var path = candidate.BuildLocalPath();
        matrix = SKMatrix.Concat(SKMatrix.Concat(entry.Parent, candidate.Transform),
            GradientGeometry.GetLocalMatrix(gradient, path.TightBounds));
        positions = gradient switch
        {
            LinearGradientFill linear => [matrix.MapPoint(linear.Start), matrix.MapPoint(linear.End)],
            RadialGradientFill radial => [matrix.MapPoint(radial.Center), matrix.MapPoint(radial.Center + new SKPoint(radial.Radius, 0))],
            _ => []
        };
        shape = candidate;
        return positions.Length == 2;
    }

    public bool Begin(SKPoint point)
    {
        if (!TryGetTarget(workspace, out var shape, out var positions, out var matrix) || !matrix.TryInvert(out _inverse))
            return false;

        var first = MainWindowViewModel.Distance(positions[0], point);
        var second = MainWindowViewModel.Distance(positions[1], point);
        if (Math.Min(first, second) > 8 / workspace.Zoom) return false;
        _handle = first < second ? 0 : 1;
        _grabOffset = positions[_handle] - point;
        _stroke = workspace.GradientCanvasStroke == true;
        _shape = shape;
        _before = GetPaint(shape!, _stroke);
        return true;
    }

    public void Move(SKPoint point)
    {
        if (_shape is not { } shape || _before is not { } before) return;
        var local = _inverse.MapPoint(point + _grabOffset);
        if (!float.IsFinite(local.X) || !float.IsFinite(local.Y)) return;
        var after = before switch
        {
            LinearGradientFill linear => _handle == 0 ? linear with { Start = local } : linear with { End = local },
            RadialGradientFill radial => _handle == 0
                ? radial with { Center = local, Focus = radial.Focus is { } focus ? focus + local - radial.Center : null }
                : radial with { Radius = MainWindowViewModel.Distance(radial.Center, local) },
            _ => before
        };
        SetPaint(shape, _stroke, after);
        workspace.SyncPaintEditors();
        workspace.RequestRedraw(false);
    }

    public void End()
    {
        if (_shape is not { } shape || _before is not { } before) return;
        _shape = null;
        _before = null;
        var stroke = _stroke;
        var after = GetPaint(shape, stroke);
        if (after is null || Equals(before, after)) return;
        workspace.ExecuteCommand(new DelegateDocumentCommand("Move gradient handle",
            () => SetPaint(shape, stroke, after), () => SetPaint(shape, stroke, before)));
    }

    public void Cancel()
    {
        if (_shape is not { } shape || _before is not { } before) return;
        SetPaint(shape, _stroke, before);
        _shape = null;
        _before = null;
        workspace.SyncPaintEditors();
    }

    private static GradientFill? GetPaint(ShapeNode shape, bool stroke) =>
        (stroke ? shape.Style.Stroke?.Paint : shape.Style.Fill) as GradientFill;

    private static void SetPaint(ShapeNode shape, bool stroke, GradientFill paint)
    {
        if (!stroke) shape.Style.Fill = paint;
        else if (shape.Style.Stroke is { } outline) shape.Style.Stroke = outline with { Paint = paint };
    }
}

using Vectorer.App.Localization;
using CommunityToolkit.Mvvm.Input;
using SkiaSharp;
using Vectorer.Abstractions.Documents;
using Vectorer.Abstractions.Styling;
using Vectorer.Core.Commands;
using Vectorer.Core.Geometry;

namespace Vectorer.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    public ShapeStyle DefaultCreationStyle { get; } = new()
    {
        Fill = new SolidColorFill(new SKColor(56, 141, 255)),
        Stroke = new StrokeStyle(new SKColor(226, 232, 240))
    };
    private readonly List<(GroupNode Group, SKMatrix Parent)> _scope = [];
    public GroupNode? EditingGroup => _scope.Count > 0 ? _scope[^1].Group : null;
    public SKMatrix ScopeParent => _scope.Count > 0 ? _scope[^1].Parent : SKMatrix.CreateIdentity();
    public string ScopePath => _scope.Count == 0 ? L10n.Ui_Document : string.Join(" > ", _scope.Select(s => s.Group.Name));
    public bool IsInGroup => _scope.Count > 0;

    public IEnumerable<(SceneNode Node, SKMatrix Parent)> GetEditableNodes()
    {
        ValidateScope();
        if (EditingGroup is { } group)
        {
            if (CurrentDocument.FindNodeById(group.Id) != group || !group.IsVisible || group.IsLocked) yield break;
            var parent = SKMatrix.Concat(ScopeParent, group.Transform);
            if (!parent.TryInvert(out _)) yield break;
            foreach (var child in group.Children.Where(n => n.IsVisible && !n.IsLocked && n.Opacity > 0)) yield return (child, parent);
        }
        else foreach (var entry in CanvasGeometry.EditableNodes(CurrentDocument)) yield return entry;
    }
    public IEnumerable<(ContainerNode Container, SceneNode Node, int Index, SKMatrix Parent)> GetEditableEntries()
    {
        foreach (var (node, parent) in GetEditableNodes())
        {
            ContainerNode? container = EditingGroup ?? (ContainerNode?)CurrentDocument.Layers.FirstOrDefault(l => l.Children.Contains(node));
            if (container is not null) yield return (container, node, container.Children.IndexOf(node), parent);
        }
    }
    public (ContainerNode Container, SKMatrix World)? GetDrawingTarget()
    {
        ValidateScope();
        ContainerNode container = EditingGroup ?? (ContainerNode)EnsureActiveLayer();
        var world = EditingGroup is null ? SKMatrix.Concat(CurrentDocument.GetViewportTransform(), container.Transform) : SKMatrix.Concat(ScopeParent, container.Transform);
        if (container.IsLocked || !container.IsVisible || !world.TryInvert(out _))
        { SetStatus(nameof(Strings.Status_CannotDraw)); return null; }
        return (container, world);
    }
    private void ValidateScope()
    {
        if (_scope.Count == 0) return;
        ContainerNode? container = CurrentDocument.Layers.FirstOrDefault(l => l.Children.Contains(_scope[0].Group) && !l.IsLocked && l.IsVisible);
        var parent = container is null ? SKMatrix.CreateIdentity() : SKMatrix.Concat(CurrentDocument.GetViewportTransform(), container.Transform);
        for (var i = 0; i < _scope.Count; i++)
        {
            var group = _scope[i].Group;
            if (container is null || !container.Children.Contains(group) || group.IsLocked || !group.IsVisible)
            { _scope.RemoveRange(i, _scope.Count - i); return; }
            _scope[i] = (group, parent);
            parent = SKMatrix.Concat(parent, group.Transform); container = group;
        }
    }
    [RelayCommand] private void EnterGroup()
    {
        if (IsInteracting || SelectedNodes.Count != 1 || SelectedNodes[0] is not GroupNode group) return;
        var entry = GetEditableNodes().FirstOrDefault(e => e.Node == group);
        if (entry.Node is null) return;
        _scope.Add((group, entry.Parent)); SelectNodes([]); NotifyScope();
    }
    [RelayCommand] private void ExitGroup()
    {
        CancelInteraction();
        if (_scope.Count == 0) return;
        _scope.RemoveAt(_scope.Count - 1); SelectNodes([]); NotifyScope();
    }
    private void NotifyScope()
    {
        OnPropertyChanged(nameof(ScopePath)); OnPropertyChanged(nameof(IsInGroup)); RequestRedraw();
    }
    public void HandleEscape()
    {
        if (IsInteracting) { CancelInteraction(); return; }
        if (CanvasTool is Tools.NodeEditTool tool && tool.SelectedAnchors.Count > 0) { tool.ClearNodeSelection(); return; }
        if (SelectedNodes.Count > 0) SelectNodes([]); else ExitGroup();
    }
    public void HandleDoubleClick(SKPoint point)
    {
        if (CanvasTool is Tools.BezierPenTool pen) { pen.Finish(); return; }
        if (CanvasTool is Tools.NodeEditTool nodes) { nodes.InsertAt(point); return; }
        if (ActiveTool == DrawingTool.Select)
        {
            var hit = GetEditableNodes().Reverse().FirstOrDefault(e => CanvasGeometry.HitTest(e.Node, e.Parent, point, (float)(4 / Zoom))).Node;
            if (hit is GroupNode) { SelectNodes([hit]); EnterGroup(); }
            else if (hit is null && IsInGroup) ExitGroup();
        }
    }
    private sealed class SnapCandidates
    {
        public List<SKPoint> Vertices { get; } = [];
        public List<SnapEdge> Edges { get; } = [];
        public List<SKPoint> Centers { get; } = [];
    }

    private SnapCandidates? _snapCandidates;
    private bool _snapExcludedSelection;
    internal (SKPoint Position, SnapEdge? Edge)? SnapGuide { get; private set; }

    public SKPoint SnapPoint(SKPoint point, bool excludeSelection = false)
    {
        SnapGuide = null;
        if (!SnapToGrid) return point;
        if ((SnapVertices || SnapBounds) && (_snapCandidates is null || _snapExcludedSelection != excludeSelection))
        {
            _snapExcludedSelection = excludeSelection;
            _snapCandidates = BuildSnapCandidates(excludeSelection);
        }
        var tolerance = (float)(8 / Zoom);
        var vertex = SnapVertices && _snapCandidates is { } candidates
            ? SnapGeometry.Nearest(point, candidates.Vertices, tolerance) : null;
        var edge = SnapBounds && vertex is null && _snapCandidates is { } bounds
            ? SnapGeometry.NearestEdge(point, bounds.Edges, tolerance) : null;
        var center = SnapBounds && vertex is null && _snapCandidates is { } centerCandidates
            ? SnapGeometry.Nearest(point, centerCandidates.Centers, tolerance) : null;
        if (center is { } c && edge is { } e && Distance(e.Point, point) <= Distance(c, point)) center = null;
        var grid = SnapGrid ? CanvasGeometry.Snap(point) : (SKPoint?)null;
        var target = vertex ?? center ?? edge?.Point;
        if (target is { } position && (grid is null || Distance(position, point) <= Distance(grid.Value, point)))
        {
            SnapGuide = (position, vertex is null && center is null ? edge?.Edge : null);
            return position;
        }
        if (grid is { } gridPosition)
        {
            SnapGuide = (gridPosition, null);
            return gridPosition;
        }
        return point;
    }

    private SnapCandidates BuildSnapCandidates(bool excludeSelection)
    {
        var result = new SnapCandidates();
        var selected = excludeSelection ? SelectedNodes.ToHashSet() : [];
        foreach (var (node, parent) in GetEditableNodes())
        {
            if (selected.Contains(node)) continue;
            using var path = CanvasGeometry.BuildWorldPath(node, parent);
            if (path.IsEmpty) continue;
            var bounds = path.TightBounds;
            var topLeft = new SKPoint(bounds.Left, bounds.Top);
            var topRight = new SKPoint(bounds.Right, bounds.Top);
            var bottomLeft = new SKPoint(bounds.Left, bounds.Bottom);
            var bottomRight = new SKPoint(bounds.Right, bounds.Bottom);
            result.Edges.Add(new(topLeft, topRight));
            result.Edges.Add(new(bottomLeft, bottomRight));
            result.Edges.Add(new(topLeft, bottomLeft));
            result.Edges.Add(new(topRight, bottomRight));
            result.Centers.Add(new(bounds.MidX, bounds.MidY));
            var world = SKMatrix.Concat(parent, node.Transform);
            switch (node)
            {
                case RectangleShapeNode rectangle:
                    result.Vertices.AddRange(new[] { new SKPoint(rectangle.Rect.Left, rectangle.Rect.Top),
                        new SKPoint(rectangle.Rect.Right, rectangle.Rect.Top), new SKPoint(rectangle.Rect.Right, rectangle.Rect.Bottom),
                        new SKPoint(rectangle.Rect.Left, rectangle.Rect.Bottom) }.Select(world.MapPoint));
                    break;
                case PolygonShapeNode polygon:
                    result.Vertices.AddRange(polygon.Points.Select(world.MapPoint));
                    break;
                case PathShapeNode shape:
                    var model = EditablePath.Parse(shape.SvgPathData);
                    result.Vertices.AddRange(model.Contours.SelectMany(c => c.Anchors).Select(a => world.MapPoint(a.Position)));
                    break;
            }
        }
        return result;
    }

    private void ClearSnapGuide()
    {
        if (SnapGuide is null) return;
        SnapGuide = null;
        RenderVersion++;
    }
    [RelayCommand] private void GroupSelection()
    {
        var entries = GetEditableEntries().Where(e => SelectedNodes.Contains(e.Node)).ToArray();
        if (IsInteracting || entries.Length < 2 || entries.Select(e => e.Container).Distinct().Count() != 1) return;
        var container = entries[0].Container; var group = new GroupNode { Name = "Group" };
        group.Children.AddRange(entries.Select(e => e.Node));
        ExecuteCommand(new DelegateDocumentCommand("Group selection",
            () => { foreach (var e in entries) container.Children.Remove(e.Node); container.Children.Insert(entries[0].Index, group); },
            () => { container.Children.Remove(group); foreach (var e in entries) container.Children.Insert(e.Index, e.Node); }));
        SelectNodes([group]);
    }
    [RelayCommand] private void UngroupSelection()
    {
        var entry = GetEditableEntries().FirstOrDefault(e => SelectedNodes.Count == 1 && e.Node == SelectedNodes[0] && e.Node is GroupNode);
        if (IsInteracting || entry.Node is not GroupNode group) return;
        var children = group.Children.Select(n => (Node: n, Before: n.Transform, After: SKMatrix.Concat(group.Transform, n.Transform))).ToArray();
        ExecuteCommand(new DelegateDocumentCommand("Ungroup selection", () =>
        {
            entry.Container.Children.Remove(group);
            for (var i = 0; i < children.Length; i++) { children[i].Node.Transform = children[i].After; entry.Container.Children.Insert(entry.Index + i, children[i].Node); }
        }, () =>
        {
            foreach (var c in children) { entry.Container.Children.Remove(c.Node); c.Node.Transform = c.Before; }
            entry.Container.Children.Insert(entry.Index, group);
        }));
        SelectNodes(children.Select(c => c.Node));
    }
}

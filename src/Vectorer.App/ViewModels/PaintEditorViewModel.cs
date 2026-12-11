using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkiaSharp;
using Vectorer.Abstractions.Styling;
using Vectorer.App.Localization;
using GradientSpreadMethod = Vectorer.Abstractions.Styling.GradientSpreadMethod;
using GradientStop = Vectorer.Abstractions.Styling.GradientStop;

namespace Vectorer.App.ViewModels;

public sealed class ColorPresetViewModel(ColorPreset preset)
{
    public ColorPreset Preset { get; } = preset;
    public Color Color => Color.FromArgb(Preset.Color.Alpha, Preset.Color.Red, Preset.Color.Green, Preset.Color.Blue);
    public IBrush Brush => new SolidColorBrush(Color);
    public string Name => Preset.Name ?? Preset.Color.ToString();
}

/// <summary>Edits one paint target; preset colors are snapshots, independent of shape styles.</summary>
public sealed partial class PaintEditorViewModel : ObservableObject
{
    private readonly MainWindowViewModel _workspace;
    private readonly bool _stroke;
    private bool _synchronizing;
    private bool _applying;

    public AppLocalization L10n => _workspace.L10n;
    public bool SupportsTexture => !_stroke;
    public ObservableCollection<ColorPresetViewModel> Palette { get; } = [];
    [ObservableProperty] private int _modeIndex = 1;
    [ObservableProperty] private bool _isMixed;
    [ObservableProperty] private Color _color = Colors.Black;
    [ObservableProperty] private IReadOnlyList<GradientStop> _gradientStops = new[] { new GradientStop(0, SKColors.Black), new GradientStop(1, SKColors.White) };
    [ObservableProperty] private int _selectedStopIndex;
    [ObservableProperty] private decimal _selectedStopOffset;
    [ObservableProperty] private decimal _startX;
    [ObservableProperty] private decimal _startY;
    [ObservableProperty] private decimal _endX = 100;
    [ObservableProperty] private decimal _endY;
    [ObservableProperty] private bool _usesObjectBoundingBox = true;
    [ObservableProperty] private decimal _gradientOpacity = 100;
    [ObservableProperty] private decimal _radius = 50;
    [ObservableProperty] private bool _isEditingPalette;

    public bool IsGradient => ModeIndex is 2 or 4;
    public bool IsLinear => ModeIndex == 2;
    public bool IsRadial => ModeIndex == 4;
    public bool CanEditOnCanvas => IsGradient && _workspace.SelectedNodes.Count == 1
        && _workspace.SelectedNodes[0] is Vectorer.Abstractions.Documents.ShapeNode and not Vectorer.Abstractions.Documents.EmbeddedImageNode;
    public bool IsCanvasEditing
    {
        get => _workspace.GradientCanvasStroke == _stroke;
        set
        {
            if (!value || CanEditOnCanvas) _workspace.SetGradientCanvasTarget(_stroke, value);
        }
    }

    internal void NotifyCanvasTarget() => OnPropertyChanged(nameof(IsCanvasEditing));
    public bool CanDeleteSelectedStop => IsGradient && GradientStops.Count > 2 && SelectedStopIndex >= 0 && SelectedStopIndex < GradientStops.Count;

    internal PaintEditorViewModel(MainWindowViewModel workspace, bool stroke)
    {
        _workspace = workspace;
        _stroke = stroke;
    }

    public void BeginEdit() => _workspace.BeginPaintEdit();
    public void EndEdit() => _workspace.FinishPaintEdit();

    internal void Synchronize(IReadOnlyList<ShapeFill?> paints)
    {
        SyncPalette();
        if (_applying || paints.Count == 0) return;
        _synchronizing = true;
        try
        {
            var first = paints[0];
            IsMixed = paints.Skip(1).Any(p => !PaintEquals(first, p));
            var mode = PaintMode(first);
            ModeIndex = paints.All(p => PaintMode(p) == mode) ? mode : -1;
            if (first is GradientFill gradient)
            {
                GradientStops = gradient.Stops;
                SelectedStopIndex = Math.Clamp(SelectedStopIndex, 0, Math.Max(0, GradientStops.Count - 1));
                UsesObjectBoundingBox = gradient.UseObjectBoundingBox;
                var factor = UsesObjectBoundingBox ? 100m : 1m;
                var start = gradient switch
                {
                    LinearGradientFill line => line.Start,
                    RadialGradientFill radial => radial.Center,
                    _ => default
                };
                StartX = SafeDecimal(start.X) * factor;
                StartY = SafeDecimal(start.Y) * factor;
                if (gradient is LinearGradientFill linear)
                {
                    EndX = SafeDecimal(linear.End.X) * factor;
                    EndY = SafeDecimal(linear.End.Y) * factor;
                }
                else if (gradient is RadialGradientFill radial)
                    Radius = SafeDecimal(radial.Radius) * factor;
                GradientOpacity = SafeDecimal(gradient.Opacity) * 100;
                SyncSelectedStop();
            }
            else if (first is SolidColorFill solid) Color = ToColor(solid.Color);
            else if (first is TextureFill texture) Color = ToColor(texture.PrimaryColor);
        }
        finally { _synchronizing = false; }
        NotifyGradientProperties();
    }

    private static decimal SafeDecimal(float value) => float.IsFinite(value) ? (decimal)Math.Clamp(value, -1e20f, 1e20f) : 0;
    private static int PaintMode(ShapeFill? fill) => fill switch { null => 0, SolidColorFill => 1, LinearGradientFill => 2, TextureFill => 3, RadialGradientFill => 4, _ => 0 };

    internal static bool PaintEquals(ShapeFill? left, ShapeFill? right)
    {
        if (left is GradientFill a && right is GradientFill b)
            return a.Stops.SequenceEqual(b.Stops) && (a with { Stops = b.Stops }) == b;
        return Equals(left, right);
    }

    private void Apply(Func<ShapeFill?, ShapeFill?> change, string description)
    {
        if (_synchronizing) return;
        _applying = true;
        try { _workspace.EditPaint(_stroke, change, description); }
        finally { _applying = false; }
        // Read back clamped/normalized values without triggering another mutation.
        _workspace.SyncPaintEditors();
    }

    private GradientFill NewGradient(ShapeFill? previous, bool radial)
    {
        var color = previous is SolidColorFill solid ? solid.Color : ToSkColor(Color);
        var gradient = previous as GradientFill;
        var stops = gradient?.Stops ?? new[] { new GradientStop(0, color), new GradientStop(1, color.WithAlpha(0)) };
        var center = gradient is LinearGradientFill line ? new SKPoint(
            (line.Start.X + line.End.X) / 2, (line.Start.Y + line.End.Y) / 2) : new SKPoint(0.5f, 0.5f);
        var radius = gradient is LinearGradientFill existing
            ? MainWindowViewModel.Distance(existing.Start, existing.End) / 2 : 0.5f;
        var start = gradient is RadialGradientFill circle ? circle.Center - new SKPoint(circle.Radius, 0) : new SKPoint(0, 0);
        var end = gradient is RadialGradientFill source ? source.Center + new SKPoint(source.Radius, 0) : new SKPoint(1, 0);
        return radial
            ? new RadialGradientFill(stops, center, radius, UseObjectBoundingBox: gradient?.UseObjectBoundingBox ?? true,
                GradientTransform: gradient?.GradientTransform, SpreadMethod: gradient?.SpreadMethod ?? GradientSpreadMethod.Pad,
                Opacity: gradient?.Opacity ?? 1)
            : new LinearGradientFill(stops, start, end, gradient?.UseObjectBoundingBox ?? true,
                gradient?.GradientTransform, gradient?.SpreadMethod ?? GradientSpreadMethod.Pad, gradient?.Opacity ?? 1);
    }

    partial void OnModeIndexChanged(int value)
    {
        NotifyGradientProperties();
        if (_synchronizing || value is < 0 or > 4 || value == 3 && !SupportsTexture) return;
        if (value is not (2 or 4)) IsCanvasEditing = false;
        Apply(previous => value switch
        {
            0 => null,
            1 => previous is SolidColorFill ? previous : new SolidColorFill(previous is GradientFill gradient && gradient.Stops.Count > 0 ? gradient.Stops[Math.Clamp(SelectedStopIndex, 0, gradient.Stops.Count - 1)].Color : ToSkColor(Color)),
            2 => previous is LinearGradientFill ? previous : NewGradient(previous, radial: false),
            4 => previous is RadialGradientFill ? previous : NewGradient(previous, radial: true),
            _ => previous is TextureFill ? previous : new TextureFill(TexturePatternKind.Checkerboard, ToSkColor(Color), SKColors.White)
        }, "Paint type");
        NotifyGradientProperties();
    }

    partial void OnColorChanged(Color value)
    {
        ApplyColor(value);
    }

    private void ApplyColor(Color value)
    {
        var color = ToSkColor(value);
        Apply(previous => previous switch
        {
            GradientFill gradient when gradient.Stops.Count > 0 => gradient with
            {
                Stops = gradient.Stops.Select((stop, i) => i == Math.Clamp(SelectedStopIndex, 0, gradient.Stops.Count - 1) ? stop with { Color = color } : stop).ToArray()
            },
            TextureFill texture => texture with { PrimaryColor = color },
            _ => new SolidColorFill(color)
        }, "Paint color");
    }

    partial void OnGradientStopsChanged(IReadOnlyList<GradientStop> value)
    {
        if (_synchronizing || value.Count < 2 || value.Any(s => !float.IsFinite(s.Offset))) return;
        // Sorting is stable, so coincident stops retain their intentional hard edge order.
        var stops = value.Select(s => s with { Offset = Math.Clamp(s.Offset, 0, 1) }).OrderBy(s => s.Offset).ToArray();
        Apply(previous => (previous as GradientFill ?? NewGradient(previous, IsRadial)) with { Stops = stops }, "Gradient stops");
        NotifyGradientProperties();
    }

    partial void OnSelectedStopIndexChanged(int value)
    {
        var wasSyncing = _synchronizing;
        _synchronizing = true;
        try { SyncSelectedStop(); }
        finally { _synchronizing = wasSyncing; }
        NotifyGradientProperties();
    }

    private void SyncSelectedStop()
    {
        if (SelectedStopIndex < 0 || SelectedStopIndex >= GradientStops.Count) return;
        var stop = GradientStops[SelectedStopIndex];
        Color = ToColor(stop.Color);
        SelectedStopOffset = SafeDecimal(stop.Offset) * 100;
    }

    partial void OnSelectedStopOffsetChanged(decimal value)
    {
        if (_synchronizing || SelectedStopIndex < 0 || SelectedStopIndex >= GradientStops.Count || value is < 0 or > 100) return;
        var selected = SelectedStopIndex;
        var indexed = GradientStops.Select((stop, index) => (Stop: index == selected ? stop with { Offset = (float)(value / 100) } : stop, Index: index)).OrderBy(s => s.Stop.Offset).ToArray();
        _synchronizing = true;
        try { SelectedStopIndex = Array.FindIndex(indexed, s => s.Index == selected); }
        finally { _synchronizing = false; }
        GradientStops = indexed.Select(s => s.Stop).ToArray();
    }

    partial void OnStartXChanged(decimal value) => ChangeStart(p => new SKPoint(Coordinate(value), p.Y));
    partial void OnStartYChanged(decimal value) => ChangeStart(p => new SKPoint(p.X, Coordinate(value)));
    partial void OnEndXChanged(decimal value) => ChangeGeometry(g => g is LinearGradientFill line
        ? line with { End = new SKPoint(Coordinate(value), line.End.Y) } : g);
    partial void OnEndYChanged(decimal value) => ChangeGeometry(g => g is LinearGradientFill line
        ? line with { End = new SKPoint(line.End.X, Coordinate(value)) } : g);
    partial void OnRadiusChanged(decimal value) => ChangeGeometry(g => g is RadialGradientFill radial
        ? radial with { Radius = Math.Max(0, Coordinate(value)) } : g);

    private void ChangeStart(Func<SKPoint, SKPoint> change) => ChangeGeometry(g => g switch
    {
        LinearGradientFill line => line with { Start = change(line.Start) },
        RadialGradientFill radial => radial with { Center = change(radial.Center) },
        _ => g
    });
    private float Coordinate(decimal value) => (float)(UsesObjectBoundingBox ? value / 100 : value);
    private void ChangeGeometry(Func<GradientFill, GradientFill> change)
    {
        if (!IsGradient) return;
        Apply(previous => change(previous as GradientFill ?? NewGradient(previous, IsRadial)), "Gradient geometry");
    }

    partial void OnUsesObjectBoundingBoxChanged(bool value) => ChangeGeometry(g => g with { UseObjectBoundingBox = value });
    partial void OnGradientOpacityChanged(decimal value)
    {
        if (value is >= 0 and <= 100) ChangeGeometry(g => g with { Opacity = (float)(value / 100) });
    }

    [RelayCommand(CanExecute = nameof(CanDeleteSelectedStop))]
    private void DeleteSelectedStop()
    {
        var index = SelectedStopIndex;
        var stops = GradientStops.Where((_, i) => i != index).ToArray();
        _synchronizing = true;
        try { SelectedStopIndex = Math.Min(index, stops.Length - 1); }
        finally { _synchronizing = false; }
        GradientStops = stops;
    }

    [RelayCommand] private void SelectPreset(ColorPresetViewModel? preset)
    {
        if (preset is not null && !IsEditingPalette) ApplyColor(preset.Color);
    }
    [RelayCommand] private void AddPreset() => _workspace.EditPalette(presets => presets.Add(new ColorPreset(ToSkColor(Color))), "Add color preset");
    [RelayCommand] private void TogglePaletteEditing() => IsEditingPalette = !IsEditingPalette;
    [RelayCommand] private void RemovePreset(ColorPresetViewModel? preset)
    {
        if (preset is null) return;
        var index = Palette.IndexOf(preset);
        if (index >= 0) _workspace.EditPalette(presets => presets.RemoveAt(index), "Remove color preset");
    }
    [RelayCommand] private void MovePresetUp(ColorPresetViewModel? preset) => MovePreset(preset, -1);
    [RelayCommand] private void MovePresetDown(ColorPresetViewModel? preset) => MovePreset(preset, 1);
    private void MovePreset(ColorPresetViewModel? preset, int direction)
    {
        if (preset is null) return;
        var index = Palette.IndexOf(preset);
        var target = index + direction;
        if (index < 0 || target < 0 || target >= Palette.Count) return;
        _workspace.EditPalette(presets => (presets[index], presets[target]) = (presets[target], presets[index]), "Reorder color presets");
    }

    internal void SyncPalette()
    {
        var presets = _workspace.CurrentDocument.ColorPresets;
        if (Palette.Select(p => p.Preset).SequenceEqual(presets)) return;
        Palette.Clear();
        foreach (var preset in presets) Palette.Add(new ColorPresetViewModel(preset));
    }

    private void NotifyGradientProperties()
    {
        OnPropertyChanged(nameof(IsGradient));
        OnPropertyChanged(nameof(IsLinear));
        OnPropertyChanged(nameof(IsRadial));
        OnPropertyChanged(nameof(CanEditOnCanvas));
        OnPropertyChanged(nameof(CanDeleteSelectedStop));
        DeleteSelectedStopCommand.NotifyCanExecuteChanged();
    }

    private static Color ToColor(SKColor color) => Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);
    private static SKColor ToSkColor(Color color) => new(color.R, color.G, color.B, color.A);
}

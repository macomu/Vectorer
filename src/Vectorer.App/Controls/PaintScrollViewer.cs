using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Vectorer.App.Controls;

/// <summary>Scroll over paint fields without spinning the focused value or switching paint modes.</summary>
public sealed class PaintScrollViewer : ScrollViewer
{
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    public PaintScrollViewer() =>
        AddHandler(PointerWheelChangedEvent, OnFieldWheel, RoutingStrategies.Tunnel);

    private void OnFieldWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Delta.Y == 0 || e.Source is not Visual source || Presenter is not ScrollContentPresenter presenter)
            return;

        for (var current = source; current != null && current != presenter; current = current.GetVisualParent())
        {
            if (current is ComboBox { IsDropDownOpen: true }) return;
            if (current is not (NumericUpDown or ComboBox or Slider)) continue;

            // Let Avalonia apply the normal wheel speed, precision and boundary handling.
            // Starting at the presenter bypasses the field even at the end of the scroll range.
            e.Handled = true;
            var root = this.GetVisualRoot() as Visual ?? this;
            var point = e.GetCurrentPoint(root);
            presenter.RaiseEvent(new PointerWheelEventArgs(presenter, e.Pointer, root, point.Position,
                e.Timestamp, point.Properties, e.KeyModifiers, e.Delta));
            return;
        }
    }
}

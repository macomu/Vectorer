using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Vectorer.App.Controls;
using Xunit;

namespace Vectorer.App.Tests;

public sealed class PaintScrollViewerTests
{
    [Theory]
    [InlineData(0.25)]
    [InlineData(-1)]
    public void WheelBypassesFieldsAndReachesPresenterOnce(double delta)
    {
        var fields = new StackPanel();
        fields.Children.Add(new ColorNumericUpDown { Value = 56 });
        fields.Children.Add(new SafeNumericUpDown { Value = 2 });
        fields.Children.Add(new ComboBox());
        fields.Children.Add(new Slider());
        var presenter = new ScrollContentPresenter { Name = "PART_ContentPresenter", Content = fields };
        var viewer = new PaintScrollViewer
        {
            Content = fields,
            Template = new FuncControlTemplate<ScrollViewer>((_, scope) =>
            {
                scope.Register(presenter.Name!, presenter);
                return presenter;
            })
        };
        viewer.ApplyTemplate();
        presenter.UpdateChild();
        var received = new List<Vector>();
        presenter.AddHandler(InputElement.PointerWheelChangedEvent, (_, e) => received.Add(e.Delta),
            RoutingStrategies.Bubble);
        var wheel = new Vector(0, delta);
        using var pointer = new Pointer(1, PointerType.Mouse, true);
        foreach (var field in fields.Children)
        {
            field.PointerWheelChanged += (_, _) => Assert.Fail("A wheel event reached an editable field.");
            field.RaiseEvent(new PointerWheelEventArgs(field, pointer, viewer, default, 1,
                new PointerPointProperties(), KeyModifiers.None, wheel));
        }
        Assert.Equal(Enumerable.Repeat(wheel, fields.Children.Count), received);
    }
}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Lumen.App.Controls;

/// <summary>Mette gli elementi in fila e va a capo quando non c'è più posto.</summary>
public sealed partial class FlowPanel : Panel
{
    private const double Gap = 6;

    protected override Size MeasureOverride(Size available)
    {
        foreach (var child in Children) child.Measure(new Size(available.Width, double.PositiveInfinity));
        return new Size(double.IsFinite(available.Width) ? available.Width : 0, Flow(available.Width, null));
    }

    protected override Size ArrangeOverride(Size size)
    {
        Flow(size.Width, (child, at) => child.Arrange(at));
        return size;
    }

    private double Flow(double width, Action<UIElement, Rect>? place)
    {
        double x = 0, y = 0, line = 0;
        foreach (var child in Children)
        {
            var size = child.DesiredSize;
            if (x > 0 && x + size.Width > width) (x, y, line) = (0, y + line + Gap, 0);
            place?.Invoke(child, new Rect(x, y, size.Width, size.Height));
            x += size.Width + Gap;
            line = Math.Max(line, size.Height);
        }
        return y + line;
    }
}

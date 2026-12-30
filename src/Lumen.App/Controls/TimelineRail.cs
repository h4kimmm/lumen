using Lumen.App.Services;
using Lumen.Core.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Lumen.App.Controls;

/// <summary>La linea del tempo: un tratto per mese, più lungo se contiene più foto. Si clicca o si trascina.</summary>
public sealed partial class TimelineRail : UserControl
{
    private const double Edge = 54, LabelHeight = 24, MaxStep = 13;

    private readonly Canvas _canvas = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Width = Edge + 22 };
    private readonly List<(double Y, Border Mark)> _marks = [];
    private IReadOnlyList<TimelineMonth> _months = [];
    private int _current = -1;

    public event Action<double>? Navigate;

    public TimelineRail()
    {
        IsTabStop = false;
        Content = _canvas;
        SizeChanged += (_, _) => Draw();
        _canvas.PointerPressed += (_, e) => { _canvas.CapturePointer(e.Pointer); Go(e); };
        _canvas.PointerMoved += (_, e) => { if (e.Pointer.IsInContact) Go(e); else Hint(e); };
        _canvas.PointerReleased += (_, e) => _canvas.ReleasePointerCapture(e.Pointer);
    }

    public void SetMonths(IReadOnlyList<TimelineMonth> months, double offset)
    {
        _months = months;
        Draw();
        SetOffset(offset);
    }

    public void SetOffset(double offset)
    {
        if (_marks.Count == 0) return;
        var index = TimelineScale.IndexAt(_months, offset);
        if (index == _current) return;
        if (_current >= 0 && _current < _marks.Count) Mark(_current, false);
        _current = index;
        Mark(index, true);
        AutomationProperties.SetName(this, Label(index));
    }

    private void Draw()
    {
        _canvas.Children.Clear();
        _marks.Clear();
        _current = -1;
        if (_months.Count == 0 || ActualHeight <= 0) return;

        // Con molti anni i tratti si avvicinano; le etichette restano solo dove c'è posto.
        var years = _months.Select(m => m.Year).Distinct().Count();
        var step = Math.Clamp((ActualHeight - years * LabelHeight) / _months.Count, 0, MaxStep);
        var labelRoom = LabelHeight;
        if (step < 3)
        {
            labelRoom = 0;
            step = Math.Min(MaxStep, ActualHeight / _months.Count);
        }
        double y = 0, lastLabel = double.NegativeInfinity;
        for (var i = 0; i < _months.Count; i++)
        {
            if (i == 0 || _months[i].Year != _months[i - 1].Year)
            {
                if (y - lastLabel >= LabelHeight)
                {
                    var label = new TextBlock { Text = _months[i].Year.ToString(), FontSize = 12, Style = (Style)Application.Current.Resources["QuietText"], IsHitTestVisible = false };
                    label.FontSize = 12;
                    label.Width = Edge;
                    label.TextAlignment = TextAlignment.Right;
                    // Senza spazio riservato l'etichetta sta a sinistra dei tratti.
                    if (labelRoom == 0) label.Width = 26;
                    Canvas.SetTop(label, y);
                    _canvas.Children.Add(label);
                    lastLabel = y;
                }
                y += labelRoom;
            }
            var mark = new Border();
            _marks.Add((y, mark));
            _canvas.Children.Add(mark);
            Mark(i, false);
            y += step;
        }
    }

    private void Mark(int index, bool current)
    {
        var (y, mark) = _marks[index];
        mark.Style = (Style)Application.Current.Resources[current ? "CurrentTickMark" : "TickMark"];
        mark.Width = current ? 30 : 4 + 20 * _months[index].Weight;
        mark.Height = current ? 3 : 1.5;
        Canvas.SetLeft(mark, Edge - mark.Width);
        Canvas.SetTop(mark, y);
    }

    private int Nearest(PointerRoutedEventArgs e)
    {
        var y = e.GetCurrentPoint(_canvas).Position.Y;
        return Enumerable.Range(0, _marks.Count).MinBy(i => Math.Abs(_marks[i].Y - y));
    }

    private void Go(PointerRoutedEventArgs e)
    {
        if (_marks.Count > 0) Navigate?.Invoke(_months[Nearest(e)].Top);
    }

    private void Hint(PointerRoutedEventArgs e)
    {
        if (_marks.Count == 0) return;
        var text = Label(Nearest(e));
        if (ToolTipService.GetToolTip(_canvas) as string != text) ToolTipService.SetToolTip(_canvas, text);
    }

    private string Label(int index) =>
        Texts.Format("TimelineMonth", Texts.Month(new DateOnly(_months[index].Year, _months[index].Month, 1)), Texts.Photos(_months[index].Count));
}

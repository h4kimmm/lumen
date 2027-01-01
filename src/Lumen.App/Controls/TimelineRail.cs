using Lumen.App.Services;
using Lumen.Core.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Lumen.App.Controls;

/// <summary>La linea del tempo: un tratto per mese, più lungo se contiene più foto. Si clicca o si trascina.</summary>
public sealed partial class TimelineRail : UserControl
{
    private const double Edge = 54, MaxStep = 13;

    private readonly Canvas _canvas = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Width = Edge + 22 };
    private readonly List<(double Y, Border Mark)> _marks = [];
    private IReadOnlyList<TimelineMonth> _months = [];
    private int _current = -1;
    private static double LabelHeight => 24 * TextScale.Factor;

    public event Action<double>? Navigate;

    public TimelineRail()
    {
        IsTabStop = true;
        AutomationProperties.SetName(this, Texts.Get("TimelineName"));
        KeyDown += OnKeyDown;
        Content = _canvas;
        SizeChanged += (_, _) => Draw();
        TextScale.Changed += () => DispatcherQueue.TryEnqueue(Draw);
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
        (FrameworkElementAutomationPeer.FromElement(this) as RailPeer)?.Moved();
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_marks.Count == 0) return;
        int? target = e.Key switch
        {
            VirtualKey.Up or VirtualKey.Left => _current - 1,
            VirtualKey.Down or VirtualKey.Right => _current + 1,
            VirtualKey.PageUp => YearFrom(-1),
            VirtualKey.PageDown => YearFrom(1),
            VirtualKey.Home => 0,
            VirtualKey.End => _months.Count - 1,
            _ => null,
        };
        if (target is null) return;
        e.Handled = true;
        GoTo(target.Value);
    }

    /// <summary>Il primo mese mostrato dell'anno accanto.</summary>
    private int YearFrom(int direction)
    {
        var years = _months.Select(m => m.Year).Distinct().ToList();
        var year = years[Math.Clamp(years.IndexOf(_months[_current].Year) + direction, 0, years.Count - 1)];
        return Enumerable.Range(0, _months.Count).First(i => _months[i].Year == year);
    }

    private void GoTo(int index)
    {
        if (_marks.Count == 0) return;
        index = Math.Clamp(index, 0, _months.Count - 1);
        Navigate?.Invoke(_months[index].Top);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new RailPeer(this);

    /// <summary>Per l'Assistente vocale è un cursore: il valore è il numero del mese, il testo dice quale.</summary>
    private sealed partial class RailPeer(TimelineRail owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider, IValueProvider
    {
        private double _last;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        protected override string GetClassNameCore() => nameof(TimelineRail);
        protected override object? GetPatternCore(PatternInterface pattern) =>
            pattern is PatternInterface.RangeValue or PatternInterface.Value ? this : base.GetPatternCore(pattern);

        public bool IsReadOnly => false;
        public double Minimum => 0;
        public double Maximum => Math.Max(0, owner._months.Count - 1);
        public double SmallChange => 1;
        public double LargeChange => 12;
        public double Value => Math.Max(0, owner._current);
        string IValueProvider.Value => owner._current < 0 || owner._current >= owner._months.Count ? "" : owner.Label(owner._current);
        public void SetValue(double value) => owner.GoTo((int)Math.Round(value));
        public void SetValue(string value) { }

        public void Moved()
        {
            RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, _last, Value);
            _last = Value;
            // Solo se è l'utente a muovere la linea: durante lo scorrimento della griglia sarebbe un disturbo.
            if (owner.FocusState != FocusState.Unfocused)
                RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, ((IValueProvider)this).Value, "mese");
        }
    }

    private void Draw()
    {
        var current = _current;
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
                    if (labelRoom == 0) label.Width = 26 * TextScale.Factor;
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
        // Ridisegnando per una nuova misura, il mese segnato resta quello.
        if (current < 0 || current >= _marks.Count) return;
        _current = current;
        Mark(current, true);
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

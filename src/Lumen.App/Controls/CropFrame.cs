using Lumen.App.Services;
using Lumen.Core.Editing;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;

namespace Lumen.App.Controls;

/// <summary>Il riquadro di ritaglio, sopra la foto intera: si trascina tutto, un lato o un angolo.</summary>
public sealed partial class CropFrame : UserControl
{
    private const double Reach = 18, Smallest = 40, Corner = 22, Thick = 4;

    private readonly Canvas _canvas = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly Rectangle[] _outside = Enumerable.Range(0, 4).Select(_ => new Rectangle { Fill = new SolidColorBrush(Windows.UI.Color.FromArgb(0xA6, 0x17, 0x18, 0x19)) }).ToArray();
    private readonly Rectangle _border = new() { Stroke = White(255), StrokeThickness = 1 };
    private readonly Rectangle[] _thirds = Enumerable.Range(0, 4).Select(_ => new Rectangle { Fill = White(0x8C) }).ToArray();
    private readonly Rectangle[] _corners = Enumerable.Range(0, 8).Select(_ => new Rectangle { Fill = White(255) }).ToArray();
    private CropRect _crop = CropRect.Full, _start;
    private CropSide _side;
    private Windows.Foundation.Point _from;

    public event Action<CropRect>? Changed;
    /// <summary>Il trascinamento è finito.</summary>
    public event Action? Settled;

    /// <summary>Larghezza su altezza in parti della foto, o null se il riquadro è libero.</summary>
    public double? Part { get; set; }

    public CropRect Crop
    {
        get => _crop;
        set { _crop = value; Place(); }
    }

    public CropFrame()
    {
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        AutomationProperties.SetName(this, Texts.Get("CropFrame"));
        AutomationProperties.SetHelpText(this, Texts.Get("CropFrameHelp"));
        foreach (var shape in _outside.Concat(_thirds).Append(_border).Concat(_corners)) { shape.IsHitTestVisible = false; _canvas.Children.Add(shape); }
        Content = _canvas;
        SizeChanged += (_, _) => Place();
        PointerPressed += (_, e) =>
        {
            _from = e.GetCurrentPoint(this).Position;
            _side = SideAt(_from);
            if (_side == CropSide.None || !CapturePointer(e.Pointer)) return;
            _start = _crop;
            e.Handled = true;
            Focus(FocusState.Pointer);
        };
        PointerMoved += (_, e) =>
        {
            var at = e.GetCurrentPoint(this).Position;
            if (PointerCaptures is not { Count: > 0 }) { ProtectedCursor = InputSystemCursor.Create(CursorFor(SideAt(at))); return; }
            Set(CropMath.Drag(_start, _side, (at.X - _from.X) / ActualWidth, (at.Y - _from.Y) / ActualHeight, Smallest / ActualWidth, Smallest / ActualHeight, Part));
        };
        PointerReleased += (_, e) => ReleasePointerCapture(e.Pointer);
        PointerCaptureLost += (_, _) => Settled?.Invoke();
        KeyDown += OnKeyDown;
    }

    private static SolidColorBrush White(byte alpha) => new(Windows.UI.Color.FromArgb(alpha, 255, 255, 255));

    private void Set(CropRect crop)
    {
        if (crop == _crop) return;
        Crop = crop;
        Changed?.Invoke(crop);
    }

    /// <summary>Le frecce spostano il riquadro; con Maiusc ne cambiano la misura dall'angolo in basso a destra.</summary>
    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        (double X, double Y) step = e.Key switch { VirtualKey.Left => (-0.01, 0), VirtualKey.Right => (0.01, 0), VirtualKey.Up => (0, -0.01), VirtualKey.Down => (0, 0.01), _ => (0, 0) };
        if (step == (0, 0)) return;
        var resize = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        // Con le proporzioni fisse basta un lato, l'altro lo segue.
        var side = !resize ? CropSide.All : Part is null ? CropSide.Right | CropSide.Bottom : step.X != 0 ? CropSide.Right : CropSide.Bottom;
        Set(CropMath.Drag(_crop, side, step.X, step.Y, Smallest / ActualWidth, Smallest / ActualHeight, Part));
        e.Handled = true;
    }

    private CropSide SideAt(Windows.Foundation.Point at)
    {
        double left = _crop.X * ActualWidth, top = _crop.Y * ActualHeight, right = left + _crop.Width * ActualWidth, bottom = top + _crop.Height * ActualHeight;
        if (at.X < left - Reach || at.X > right + Reach || at.Y < top - Reach || at.Y > bottom + Reach) return CropSide.None;
        // In un riquadro piccolo resta sempre una parte centrale da afferrare.
        var (reachX, reachY) = (Math.Min(Reach, (right - left) / 3), Math.Min(Reach, (bottom - top) / 3));
        var side = CropSide.None;
        if (at.X < left + reachX) side |= CropSide.Left; else if (at.X > right - reachX) side |= CropSide.Right;
        if (at.Y < top + reachY) side |= CropSide.Top; else if (at.Y > bottom - reachY) side |= CropSide.Bottom;
        return side == CropSide.None ? CropSide.All : side;
    }

    private static InputSystemCursorShape CursorFor(CropSide side) => side switch
    {
        CropSide.None => InputSystemCursorShape.Arrow,
        CropSide.All => InputSystemCursorShape.SizeAll,
        CropSide.Left or CropSide.Right => InputSystemCursorShape.SizeWestEast,
        CropSide.Top or CropSide.Bottom => InputSystemCursorShape.SizeNorthSouth,
        CropSide.Left | CropSide.Top or CropSide.Right | CropSide.Bottom => InputSystemCursorShape.SizeNorthwestSoutheast,
        _ => InputSystemCursorShape.SizeNortheastSouthwest,
    };

    private void Place()
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        // Bordi su pixel interi: altrimenti tra le ombre resta una riga appena visibile.
        double left = Math.Round(_crop.X * w), top = Math.Round(_crop.Y * h), right = Math.Round((_crop.X + _crop.Width) * w), bottom = Math.Round((_crop.Y + _crop.Height) * h);
        double width = right - left, height = bottom - top;
        Put(_outside[0], 0, 0, w, top);
        Put(_outside[1], 0, bottom, w, h - bottom);
        Put(_outside[2], 0, top, left, height);
        Put(_outside[3], right, top, w - right, height);
        Put(_border, left, top, width, height);
        for (var i = 0; i < 2; i++)
        {
            Put(_thirds[i], left + width * (i + 1) / 3, top, 1, height);
            Put(_thirds[i + 2], left, top + height * (i + 1) / 3, width, 1);
        }
        for (var i = 0; i < 4; i++)
        {
            var (x, y) = (i % 2 == 0 ? left - 2 : right + 2, i < 2 ? top - 2 : bottom + 2);
            Put(_corners[i * 2], i % 2 == 0 ? x : x - Corner, i < 2 ? y : y - Thick, Corner, Thick);
            Put(_corners[i * 2 + 1], i % 2 == 0 ? x : x - Thick, i < 2 ? y : y - Corner, Thick, Corner);
        }

        static void Put(Rectangle shape, double x, double y, double width, double height)
        {
            Canvas.SetLeft(shape, x);
            Canvas.SetTop(shape, y);
            (shape.Width, shape.Height) = (Math.Max(0, width), Math.Max(0, height));
        }
    }
}

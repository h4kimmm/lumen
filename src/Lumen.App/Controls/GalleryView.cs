using Lumen.App.Services;
using Lumen.Core.Data;
using Lumen.Core.Layout;
using Lumen.Core.Thumbnails;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Lumen.App.Controls;

/// <summary>
/// La griglia della Home. Crea solo le celle visibili, più un margine sopra e sotto,
/// quindi costa lo stesso con cento foto o con centomila.
/// </summary>
public sealed partial class GalleryView : UserControl
{
    private const double Gap = 4;
    /// <summary>Le quattro grandezze del cursore. In ogni riga le foto si allargano un poco per arrivare al bordo.</summary>
    private static readonly double[] RowHeights = { 130, 175, 230, 340 };
    /// <summary>Il formato con cui le foto scelte viaggiano verso un album.</summary>
    public const string DragFormat = "LUMEN.Foto";

    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly Canvas _canvas = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    // Copia dell'intestazione del mese, ferma in alto mentre le sue foto scorrono sotto.
    private readonly TextBlock _monthText = new() { Style = Styled("MonthText") };
    private readonly Border _month = new() { Style = Styled("StickyMonth"), VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
    private readonly TranslateTransform _monthShift = new();
    private readonly Dictionary<int, PhotoCell> _cells = [];
    private readonly Dictionary<int, FrameworkElement> _headers = [];
    private readonly Stack<PhotoCell> _spareCells = new();

    private IReadOnlyList<PhotoItem> _photos = [];
    private GalleryLayout _layout = GalleryLayout.Empty;
    private Func<PhotoItem, string> _pathOf = p => p.RelativePath;
    private ThumbnailStore? _thumbnails;
    private int _size = 2;
    private bool _asList, _grouped = true;
    private readonly Selection _selection = new();
    private IReadOnlyList<PhotoItem>? _chosen;

    public event Action? LayoutChanged;
    public event Action<double>? Scrolled;
    public event Action<IReadOnlyList<PhotoItem>>? FavoriteToggled, DeleteRequested;
    public event Action? SelectionChanged;
    /// <summary>Doppio clic o Invio.</summary>
    public event Action<int>? OpenRequested;
    /// <summary>Tasto destro, tasto Menu o Maiusc+F10 sulle foto scelte, con il punto in cui aprire il menu.</summary>
    public event Action<IReadOnlyList<PhotoItem>, FrameworkElement, Windows.Foundation.Point>? MenuRequested;

    public PhotoItem? Selected => IndexOf(_selection.Current) is >= 0 and var index ? _photos[index] : null;

    /// <summary>Le foto scelte, nell'ordine in cui si vedono.</summary>
    public IReadOnlyList<PhotoItem> Chosen => _chosen ??= _photos.Where(p => _selection.Contains(p.Id)).ToList();

    public IReadOnlyList<PhotoItem> Photos => _photos;
    public GalleryLayout Layout => _layout;
    public double Offset => _scroll.VerticalOffset;

    public GalleryView()
    {
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        FocusVisualMargin = new Thickness(-6, 0, -6, 0);
        _scroll.Content = _canvas;
        _scroll.IsTabStop = false;
        _month.Height = JustifiedLayout.MonthHeightAt(TextScale.Factor);
        TextScale.Changed += () => DispatcherQueue.TryEnqueue(Rebuild);
        _month.Child = _monthText;
        _month.RenderTransform = _monthShift;
        var root = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        root.PointerPressed += OnPressed;
        root.Children.Add(_scroll);
        root.Children.Add(_month);
        // Il mese uscente viene spinto fuori dal bordo: senza ritaglio coprirebbe la barra del titolo.
        root.SizeChanged += (_, e) => root.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
        Content = root;
        AutomationProperties.SetName(this, Texts.Get("Gallery"));
        _scroll.ViewChanged += (_, _) => { Realize(); PinMonth(); Scrolled?.Invoke(_scroll.VerticalOffset); };
        _scroll.SizeChanged += (_, e) =>
        {
            if (e.NewSize.Width != e.PreviousSize.Width) Rebuild(); else Realize();
        };
        GotFocus += (_, _) =>
        {
            // Arrivando con Tab si deve vedere subito da quale foto si parte.
            if (FocusState == FocusState.Keyboard && IndexOf(_selection.Current) < 0) Select(FirstVisible(), true);
        };
        ContextRequested += OnContextRequested;
        KeyDown += OnKeyDown;
        // Lo ScrollViewer consumerebbe le frecce prima di noi.
        _scroll.PreviewKeyDown += OnKeyDown;
    }

    public void SetPhotos(IReadOnlyList<PhotoItem> photos, ThumbnailStore thumbnails, Func<PhotoItem, string> pathOf, bool grouped)
    {
        // La prima foto visibile resta ferma mentre la libreria si riempie.
        var anchor = Anchor();
        _photos = photos;
        _selection.Keep(photos);
        _chosen = null;
        _thumbnails = thumbnails;
        _pathOf = pathOf;
        _grouped = grouped;
        Rebuild(anchor);
    }

    public void ClearSelection()
    {
        _selection.Clear();
        _chosen = null;
        foreach (var cell in _cells.Values) cell.SetSelected(false);
    }

    /// <param name="size">Da 0 a 3.</param>
    public void SetSize(int size)
    {
        size = Math.Clamp(size, 0, RowHeights.Length - 1);
        if (size == _size) return;
        var anchor = Anchor();
        _size = size;
        // Le miniature vanno rilette alla nuova misura, altrimenti ingrandite sarebbero sfocate.
        foreach (var index in _cells.Keys.ToList()) Recycle(index);
        Rebuild(anchor);
    }

    public void SetList(bool asList)
    {
        if (asList == _asList) return;
        var anchor = Anchor();
        _asList = asList;
        foreach (var index in _cells.Keys.ToList()) Recycle(index);
        Rebuild(anchor);
    }

    public void ScrollTo(double offset, bool animate = false) => _scroll.ChangeView(null, offset, null, !animate);

    private (long Id, double Delta)? Anchor()
    {
        // Una foto selezionata e visibile resta dov'è, anche quando il pannello si apre e la griglia si stringe.
        if (IndexOf(_selection.Current) is >= 0 and var selected && RowOf(selected) is { } at
            && at.Top + at.Height > _scroll.VerticalOffset + _month.Height && at.Top < _scroll.VerticalOffset + _scroll.ViewportHeight)
            return (_selection.Current!.Value, _scroll.VerticalOffset - at.Top);
        if (_scroll.VerticalOffset <= 0) return null;
        foreach (var block in _layout.Blocks.Take(_layout.Visible(_scroll.VerticalOffset, _scroll.VerticalOffset + _scroll.ViewportHeight)))
            if (block.Kind == BlockKind.Row) return (_photos[block.First].Id, _scroll.VerticalOffset - block.Top);
        return null;
    }

    private void Rebuild() => Rebuild(Anchor());

    private void Rebuild((long Id, double Delta)? anchor)
    {
        var width = Math.Floor(_scroll.ActualWidth);
        if (width <= 0) return;
        _layout = _asList ? ListLayout.Build(_photos, width, _grouped, TextScale.Factor) : JustifiedLayout.Build(_photos, width, RowHeights[_size], Gap, _grouped, TextScale.Factor);
        _month.Height = JustifiedLayout.MonthHeightAt(TextScale.Factor);
        _canvas.Width = width;
        _canvas.Height = _layout.TotalHeight;

        foreach (var index in _cells.Keys.ToList()) if (index >= _photos.Count) Recycle(index);
        foreach (var header in _headers.Values) _canvas.Children.Remove(header);
        _headers.Clear();

        if (anchor is { } a && IndexOf(a.Id) is >= 0 and var at && RowOf(at) is { } row)
        {
            _scroll.UpdateLayout();
            _scroll.ChangeView(null, row.Top + a.Delta, null, true);
        }
        Realize();
        PinMonth();
        LayoutChanged?.Invoke();
    }

    private void Realize()
    {
        if (_thumbnails is null) return;
        var margin = Math.Max(_scroll.ViewportHeight, 400) / 2;
        var top = _scroll.VerticalOffset - margin;
        var range = _layout.Visible(top, _scroll.VerticalOffset + _scroll.ViewportHeight + margin);
        var (start, count) = range.GetOffsetAndLength(_layout.Blocks.Count);

        var photosNeeded = new HashSet<int>();
        for (var b = start; b < start + count; b++)
            if (_layout.Blocks[b] is { Kind: BlockKind.Row } row)
                for (var i = row.First; i < row.First + row.Count; i++) photosNeeded.Add(i);
        foreach (var index in _cells.Keys.Where(i => !photosNeeded.Contains(i)).ToList()) Recycle(index);
        foreach (var index in _headers.Keys.Where(b => b < start || b >= start + count).ToList())
        {
            _canvas.Children.Remove(_headers[index]);
            _headers.Remove(index);
        }

        for (var b = start; b < start + count; b++)
        {
            var block = _layout.Blocks[b];
            if (block.Kind != BlockKind.Row)
            {
                if (_headers.ContainsKey(b)) continue;
                var header = Header(block);
                Canvas.SetTop(header, block.Top);
                Canvas.SetLeft(header, block.X);
                _headers[b] = header;
                _canvas.Children.Add(header);
                continue;
            }
            for (var i = block.First; i < block.First + block.Count; i++) Place(i, block);
        }
    }

    private void PinMonth()
    {
        var offset = _scroll.VerticalOffset;
        var (current, next) = _layout.MonthAt(offset);
        if (current is null || offset <= current.Top)
        {
            _month.Visibility = Visibility.Collapsed;
            return;
        }
        _monthText.Text = Texts.Month(current.Date);
        _monthShift.Y = next is null ? 0 : Math.Min(0, next.Top - offset - _month.Height);
        _month.Visibility = Visibility.Visible;
    }

    private int FirstVisible()
    {
        var top = _scroll.VerticalOffset + _month.Height;
        foreach (var block in _layout.Blocks.Take(_layout.Visible(top, top + _scroll.ViewportHeight)))
            if (block.Kind == BlockKind.Row && block.Top >= top) return block.First;
        return 0;
    }

    private void Place(int index, GalleryBlock row)
    {
        var photo = _photos[index];
        if (!_cells.TryGetValue(index, out var cell))
        {
            if (!_spareCells.TryPop(out cell!))
            {
                cell = new PhotoCell { CanDrag = true };
                cell.DragStarting += (s, e) =>
                {
                    if (((PhotoCell)s).Photo is not { } dragged) { e.Cancel = true; return; }
                    if (!_selection.Contains(dragged.Id)) Select(IndexOf(dragged.Id), false);
                    e.Data.SetData(DragFormat, string.Join(' ', Chosen.Select(p => p.Id)));
                    e.Data.RequestedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
                };
                cell.Tapped += (s, _) => { Focus(FocusState.Pointer); Pick(((PhotoCell)s).Index); };
                cell.FavoriteClicked += photo => FavoriteToggled?.Invoke(new[] { photo });
                _canvas.Children.Add(cell);
            }
            cell.Visibility = Visibility.Visible;
            _cells[index] = cell;
        }
        cell.AsRow = _asList;
        cell.Width = _layout.CellWidth[index];
        cell.Height = row.Height;
        Canvas.SetLeft(cell, _layout.CellX[index]);
        Canvas.SetTop(cell, row.Top);
        if (cell.Photo != photo) cell.Show(photo, index, _selection.Contains(photo.Id), _thumbnails!, _pathOf(photo));
    }

    private void Recycle(int index)
    {
        if (!_cells.Remove(index, out var cell)) return;
        cell.Release();
        cell.Visibility = Visibility.Collapsed;
        _spareCells.Push(cell);
    }

    private FrameworkElement Header(GalleryBlock block)
    {
        if (block.Kind == BlockKind.Month)
            return new TextBlock { Text = Texts.Month(block.Date), Style = Styled("MonthText") };
        var line = new StackPanel { MaxWidth = block.Width, Orientation = Orientation.Horizontal, Spacing = 12 };
        line.Children.Add(new TextBlock { Text = Texts.Day(block.Date), Style = Styled("DayText") });
        line.Children.Add(new TextBlock { Text = Texts.Photos(_photos.Skip(block.First).Take(block.Count)), Style = Styled("QuietText"), VerticalAlignment = VerticalAlignment.Bottom });
        return line;
    }

    private static Style Styled(string key) => (Style)Application.Current.Resources[key];

    private void Select(int index, bool reveal)
    {
        if (index < 0 || index >= _photos.Count) return;
        _selection.Only(_photos[index].Id);
        Update(index, reveal);
    }

    /// <summary>Un clic: con Ctrl aggiunge o toglie, con Maiusc sceglie tutto l'intervallo.</summary>
    private void Pick(int index)
    {
        if (index < 0 || index >= _photos.Count) return;
        if (IsDown(VirtualKey.Shift)) _selection.Extend(index, _photos);
        else if (IsDown(VirtualKey.Control)) _selection.Toggle(_photos[index].Id);
        else _selection.Only(_photos[index].Id);
        Update(index, false);
    }

    /// <summary>Uno spostamento con la tastiera: con Maiusc la selezione si allunga.</summary>
    private void Step(int index)
    {
        if (IsDown(VirtualKey.Shift)) _selection.Extend(index, _photos); else _selection.Only(_photos[index].Id);
        Update(index, true);
    }

    private void Update(int index, bool reveal)
    {
        _chosen = null;
        foreach (var cell in _cells.Values) cell.SetSelected(cell.Photo is { } photo && _selection.Contains(photo.Id));
        var text = PhotoCell.Describe(_photos[index]);
        Announce(_selection.Count > 1 ? $"{text}. {Texts.Chosen(_selection.Count)}" : text);
        if (reveal) Reveal(index);
        SelectionChanged?.Invoke();
    }

    private static bool IsDown(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void Reveal(int index)
    {
        if (RowOf(index) is not { } row) return;
        // Sopra resta il mese fisso, e la riga deve mostrare anche la sua data.
        const double air = 16;
        var above = !_grouped ? 0 : _month.Height + (_asList ? 0 : JustifiedLayout.DayHeightAt(TextScale.Factor));
        if (row.Top - above < _scroll.VerticalOffset) ScrollTo(row.Top - above);
        else if (row.Top + row.Height + air > _scroll.VerticalOffset + _scroll.ViewportHeight)
            ScrollTo(row.Top + row.Height + air - _scroll.ViewportHeight);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ListPeer(this);

    /// <summary>L'Assistente vocale legge la foto selezionata: il focus resta sulla griglia.</summary>
    private void Announce(string text) =>
        (FrameworkElementAutomationPeer.FromElement(this))?.RaiseNotificationEvent(
            AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, text, "foto");

    private sealed partial class ListPeer(GalleryView owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;
        protected override string GetClassNameCore() => nameof(GalleryView);
    }

    private const int DoubleClickTime = 500, DoubleClickReach = 12;
    private (long Time, Windows.Foundation.Point At, long? Id) _lastPress;

    /// <summary>
    /// Il primo clic può aprire il pannello e stringere la griglia sotto il puntatore: il doppio clic
    /// apre quindi la foto del primo clic, non quella finita in quel punto.
    /// </summary>
    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) return;
        var (now, at, last) = (Environment.TickCount64, point.Position, _lastPress);
        if (last.Id is not null && !IsDown(VirtualKey.Control) && !IsDown(VirtualKey.Shift) && now - last.Time <= DoubleClickTime && Math.Abs(at.X - last.At.X) <= DoubleClickReach && Math.Abs(at.Y - last.At.Y) <= DoubleClickReach
            && IndexOf(last.Id) is >= 0 and var index)
        {
            _lastPress = default;
            e.Handled = true;
            Select(index, false);
            OpenRequested?.Invoke(index);
            return;
        }
        var cell = VisualTreeHelper.FindElementsInHostCoordinates(TransformToVisual(null).TransformPoint(at), _canvas).OfType<PhotoCell>().FirstOrDefault();
        _lastPress = (now, at, cell?.Photo?.Id);
    }

    /// <summary>Si torna dal visualizzatore: la griglia è dov'era, con l'ultima foto guardata selezionata e visibile.</summary>
    public void Return(long? id)
    {
        Focus(FocusState.Programmatic);
        Select(IndexOf(id), true);
    }

    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        int index;
        Windows.Foundation.Point point;
        if (e.TryGetPosition(this, out point))
        {
            var cell = VisualTreeHelper.FindElementsInHostCoordinates(TransformToVisual(null).TransformPoint(point), _canvas).OfType<PhotoCell>().FirstOrDefault();
            index = cell?.Photo is null ? -1 : cell.Index;
        }
        else
        {
            // Da tastiera il menu si apre al centro della foto selezionata.
            index = IndexOf(_selection.Current);
            if (RowOf(index) is { } row && index >= 0)
                point = new(_layout.CellX[index] + _layout.CellWidth[index] / 2, Math.Clamp(row.Top + row.Height / 2 - _scroll.VerticalOffset, 0, ActualHeight));
        }
        if (index < 0) return;
        e.Handled = true;
        // Il menu su una delle foto scelte vale per tutte.
        if (!_selection.Contains(_photos[index].Id)) Select(index, false);
        MenuRequested?.Invoke(Chosen, this, point);
    }

    private int IndexOf(long? id)
    {
        if (id is null) return -1;
        for (var i = 0; i < _photos.Count; i++) if (_photos[i].Id == id) return i;
        return -1;
    }

    private GalleryBlock? RowOf(int index)
    {
        int low = 0, high = _layout.Blocks.Count;
        while (low < high)
        {
            var mid = (low + high) / 2;
            if (_layout.Blocks[mid].First + (_layout.Blocks[mid].Kind == BlockKind.Row ? _layout.Blocks[mid].Count : 0) > index) high = mid; else low = mid + 1;
        }
        // Le intestazioni puntano alla stessa foto della riga che le segue.
        while (low < _layout.Blocks.Count && _layout.Blocks[low].Kind != BlockKind.Row) low++;
        return low < _layout.Blocks.Count ? _layout.Blocks[low] : null;
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled || _photos.Count == 0) return;
        var current = IndexOf(_selection.Current);
        switch (e.Key)
        {
            case VirtualKey.Left: Step(Math.Max(current - 1, 0)); break;
            case VirtualKey.Right: Step(Math.Min(current + 1, _photos.Count - 1)); break;
            case VirtualKey.Up: Step(Beside(current, -1)); break;
            case VirtualKey.Down: Step(Beside(current, 1)); break;
            case VirtualKey.PageUp: ScrollTo(_scroll.VerticalOffset - _scroll.ViewportHeight * 0.9, true); break;
            case VirtualKey.PageDown: ScrollTo(_scroll.VerticalOffset + _scroll.ViewportHeight * 0.9, true); break;
            case VirtualKey.Home: Step(0); ScrollTo(0); break;
            case VirtualKey.End: Step(_photos.Count - 1); break;
            case VirtualKey.Enter when current >= 0: OpenRequested?.Invoke(current); break;
            case VirtualKey.F when current >= 0: FavoriteToggled?.Invoke(Chosen); break;
            case VirtualKey.Delete when current >= 0: DeleteRequested?.Invoke(Chosen); break;
            case VirtualKey.A when IsDown(VirtualKey.Control): _selection.All(_photos); Update(IndexOf(_selection.Current), false); break;
            case VirtualKey.Escape when _selection.Count > 1: Select(current, false); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>La foto più vicina in verticale, nella riga sopra o sotto.</summary>
    private int Beside(int index, int direction)
    {
        if (index < 0) return 0;
        if (RowOf(index) is not { } row) return index;
        var edge = direction < 0 ? row.First - 1 : row.First + row.Count;
        if (edge < 0 || edge >= _photos.Count || RowOf(edge) is not { } target) return index;
        var center = _layout.CellX[index] + _layout.CellWidth[index] / 2;
        return Enumerable.Range(target.First, target.Count).MinBy(i => Math.Abs(_layout.CellX[i] + _layout.CellWidth[i] / 2 - center));
    }
}

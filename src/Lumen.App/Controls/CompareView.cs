using Lumen.App.Services;
using Lumen.Core.Data;
using Lumen.Core.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;

namespace Lumen.App.Controls;

/// <summary>Due foto affiancate. Zoom e spostamento valgono per entrambe, così si guarda lo stesso punto.</summary>
public sealed partial class CompareView : UserControl
{
    private readonly ComparePane[] _panes;
    private readonly Button _back;
    private readonly Grid _bar = new() { Height = 56, Padding = new Thickness(10, 0, 150, 0), ColumnDefinitions = { new() { Width = GridLength.Auto }, new() } };
    private IReadOnlyList<PhotoItem> _photos = [];
    private int _active;
    private double _barWidth;

    public event Action? CloseRequested, TitleBarChanged;
    public event Action<PhotoItem>? FavoriteToggled, DeleteRequested;

    public bool IsOpen => Visibility == Visibility.Visible;
    public IEnumerable<FrameworkElement> TitleBarButtons => new FrameworkElement[] { _back };
    /// <summary>La foto su cui agiscono le frecce.</summary>
    public PhotoItem? Active => _panes[_active].Photo;

    public CompareView()
    {
        Visibility = Visibility.Collapsed;
        RequestedTheme = ElementTheme.Dark;
        IsTabStop = true;
        UseSystemFocusVisuals = false;
        TabFocusNavigation = KeyboardNavigationMode.Cycle;
        AutomationProperties.SetName(this, Texts.Get("Compare"));
        _back = ComparePane.Tool("\uE72B", "BackFromCompare", () => CloseRequested?.Invoke());
        var title = new TextBlock { Text = Texts.Get("Compare"), Style = ComparePane.Styled("DayText"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        Grid.SetColumn(title, 1);
        _bar.Children.Add(_back); _bar.Children.Add(title);
        _panes = new[] { new ComparePane("LeftPhoto"), new ComparePane("RightPhoto") };
        var body = new Grid { ColumnSpacing = 2, ColumnDefinitions = { new(), new() } };
        for (var i = 0; i < 2; i++)
        {
            var side = i;
            var pane = _panes[i];
            Grid.SetColumn(pane, i);
            body.Children.Add(pane);
            pane.Moved += look => _panes[1 - side].Look(look);
            pane.Touched += () => Activate(side);
            pane.StepRequested += by => { Activate(side); Step(by); };
            pane.FavoriteToggled += photo => FavoriteToggled?.Invoke(photo);
            pane.DeleteRequested += photo => DeleteRequested?.Invoke(photo);
        }
        Grid.SetRow(body, 1);
        Content = new Grid { Style = ComparePane.Styled("ViewerSurface"), RowDefinitions = { new() { Height = GridLength.Auto }, new() }, Children = { _bar, body } };
        KeyDown += OnKeyDown;
        _bar.LayoutUpdated += (_, _) => { if (IsOpen && _bar.ActualWidth != _barWidth) { _barWidth = _bar.ActualWidth; TitleBarChanged?.Invoke(); } };
    }

    /// <param name="photos">Le foto tra cui muoversi, almeno due.</param>
    public void Open(IReadOnlyList<PhotoItem> photos, int left, int right, Func<PhotoItem, string> pathOf)
    {
        _photos = photos;
        Visibility = Visibility.Visible;
        UpdateLayout();
        foreach (var pane in _panes) pane.PathOf = pathOf;
        _panes[0].Show(photos[left]);
        _panes[1].Show(photos[right]);
        Activate(1);
        Focus(FocusState.Programmatic);
    }

    public void Close()
    {
        Visibility = Visibility.Collapsed;
        foreach (var pane in _panes) pane.Clear();
        _photos = [];
        _barWidth = 0;
    }

    /// <summary>La libreria è cambiata: preferiti, ritocchi, foto eliminate.</summary>
    public void Update(IReadOnlyList<PhotoItem> library)
    {
        var known = library.ToDictionary(p => p.Id);
        // Una foto scelta che non risponde più al filtro della pagina resta nel confronto.
        _photos = _photos.Select(p => known.GetValueOrDefault(p.Id, p)).ToList();
        foreach (var pane in _panes) if (pane.Photo is { } photo && known.TryGetValue(photo.Id, out var fresh) && fresh != photo) pane.Show(fresh);
    }

    public void Remove(IReadOnlySet<long> ids)
    {
        if (ids.Count == 0) return;
        var before = _photos;
        _photos = _photos.Where(p => !ids.Contains(p.Id)).ToList();
        if (_photos.Count < 2) { CloseRequested?.Invoke(); return; }
        for (var i = 0; i < 2; i++)
        {
            if (_panes[i].Photo is not { } gone || !ids.Contains(gone.Id)) continue;
            // Al suo posto la prima foto successiva che non sia già dall'altra parte.
            var at = before.TakeWhile(p => p.Id != gone.Id).Count(p => !ids.Contains(p.Id));
            var other = _panes[1 - i].Photo?.Id;
            _panes[i].Show(Enumerable.Range(0, _photos.Count).Select(n => _photos[(at + n) % _photos.Count]).First(p => p.Id != other));
        }
        Activate(_active);
    }

    private void Activate(int side)
    {
        _active = side;
        for (var i = 0; i < 2; i++) _panes[i].SetActive(i == side, _photos.Count);
    }

    private void Step(int by)
    {
        var (current, other) = (_panes[_active].Photo?.Id, _panes[1 - _active].Photo?.Id);
        var at = 0;
        while (at < _photos.Count && _photos[at].Id != current) at++;
        do at += by; while (at >= 0 && at < _photos.Count && _photos[at].Id == other);
        if (at < 0 || at >= _photos.Count) return;
        _panes[_active].Show(_photos[at]);
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var pane = _panes[_active];
        switch (e.Key)
        {
            case VirtualKey.Escape: CloseRequested?.Invoke(); break;
            case VirtualKey.Left: Step(-1); break;
            case VirtualKey.Right: Step(1); break;
            case VirtualKey.Up or VirtualKey.Down: Activate(1 - _active); break;
            case VirtualKey.F when pane.Photo is { } photo: FavoriteToggled?.Invoke(photo); break;
            case VirtualKey.Delete when pane.Photo is { } photo: DeleteRequested?.Invoke(photo); break;
            case VirtualKey.Add or (VirtualKey)187: pane.Zoom(1.25); break;
            case VirtualKey.Subtract or (VirtualKey)189: pane.Zoom(0.8); break;
            case VirtualKey.Number0 or VirtualKey.NumberPad0: pane.Zoom(0); break;
            default: return;
        }
        e.Handled = true;
    }
}

/// <summary>Una delle due foto del confronto.</summary>
internal sealed partial class ComparePane : UserControl
{
    private readonly Canvas _stage = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly CompositeTransform _transform = new();
    private readonly Border _mark = new() { Height = 2, Style = Styled("CurrentTickMark") };
    private readonly TextBlock _name = new() { Style = Styled("DayText"), FontSize = 14 }, _about = new() { Style = Styled("QuietText") };
    private readonly TextBlock _message = new() { Style = Styled("QuietText"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly FontIcon _heartIcon = new() { FontSize = 16 };
    private readonly Button _heart, _previous, _next, _delete;
    private ZoomState _state;
    private (double Scale, double X, double Y) _look = (1, 0.5, 0.5);
    private bool _whole;
    private double _width, _height;
    private CancellationTokenSource _loading = new();

    public event Action<(double Scale, double X, double Y)>? Moved;
    public event Action? Touched;
    public event Action<int>? StepRequested;
    public event Action<PhotoItem>? FavoriteToggled, DeleteRequested;

    public PhotoItem? Photo { get; private set; }
    public Func<PhotoItem, string> PathOf { get; set; } = p => p.RelativePath;

    public ComparePane(string name)
    {
        AutomationProperties.SetName(this, Texts.Get(name));
        _previous = Tool("\uE76B", "PreviousPhoto", () => StepRequested?.Invoke(-1));
        _next = Tool("\uE76C", "NextPhoto", () => StepRequested?.Invoke(1));
        _heart = Tool("", "AddFavorite", () => { if (Photo is { } p) FavoriteToggled?.Invoke(p); });
        _heart.Content = _heartIcon;
        _delete = Tool("\uE74D", "DeletePhotos", () => { if (Photo is { } p) DeleteRequested?.Invoke(p); });

        _image.RenderTransform = _transform;
        _stage.Children.Add(_image);
        _stage.ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY | ManipulationModes.Scale;
        _stage.ManipulationDelta += (_, e) =>
        {
            var state = Math.Move(_state, e.Delta.Translation.X, e.Delta.Translation.Y);
            Set(e.Delta.Scale != 1 ? Math.ZoomAt(state, state.Zoom * e.Delta.Scale, e.Position.X, e.Position.Y) : state);
        };
        _stage.PointerWheelChanged += (_, e) =>
        {
            var point = e.GetCurrentPoint(_stage);
            Set(Math.ZoomAt(_state, _state.Zoom * System.Math.Pow(1.25, point.Properties.MouseWheelDelta / 120.0), point.Position.X, point.Position.Y));
            e.Handled = true;
        };
        _stage.DoubleTapped += (_, e) => { var at = e.GetPosition(_stage); Set(Math.Toggle(_state, at.X, at.Y)); };
        AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => Touched?.Invoke()), handledEventsToo: true);
        GotFocus += (_, _) => Touched?.Invoke();
        _stage.SizeChanged += (_, e) =>
        {
            _stage.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
            if (Photo is not null) { Look(_look); Load(); }
        };

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 8, 0), Children = { _name, _about } };
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 0, 10, 0) };
        foreach (var tool in new[] { _previous, _next, _heart, _delete }) tools.Children.Add(tool);
        Grid.SetColumn(tools, 1);
        var foot = new Grid { Height = 64, ColumnDefinitions = { new(), new() { Width = GridLength.Auto } }, Children = { text, tools } };
        Grid.SetRow(_mark, 1); Grid.SetRow(foot, 2);
        Content = new Grid { RowDefinitions = { new(), new() { Height = GridLength.Auto }, new() { Height = GridLength.Auto } }, Children = { _stage, _message, _mark, foot } };
    }

    internal static Style Styled(string key) => (Style)Application.Current.Resources[key];

    internal static Button Tool(string glyph, string key, Action action)
    {
        var button = new Button { Style = Styled("SidebarButton"), AllowFocusOnInteraction = false, VerticalAlignment = VerticalAlignment.Center, Width = 44, Height = 44, Content = new FontIcon { Glyph = glyph, FontSize = 16 } };
        AutomationProperties.SetName(button, Texts.Get(key));
        ToolTipService.SetToolTip(button, Texts.Get(key));
        button.Click += (_, _) => action();
        return button;
    }

    private double PixelScale => XamlRoot?.RasterizationScale ?? 1;
    private ZoomMath Math => new(_width / PixelScale, _height / PixelScale, _stage.ActualWidth, _stage.ActualHeight);

    public void SetActive(bool active, int photos)
    {
        _mark.Opacity = active ? 1 : 0;
        _previous.Visibility = _next.Visibility = photos > 2 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Show(PhotoItem photo)
    {
        var same = Photo is { } old && old.Id == photo.Id && old.Picture == photo.Picture && old.Rotation == photo.Rotation;
        Photo = photo;
        _name.Text = Path.GetFileName(photo.RelativePath);
        _about.Text = (photo.Width > 0 ? $"{photo.Width} × {photo.Height}, " : "") + Texts.Moment(photo.TakenAt);
        _heartIcon.Glyph = photo.IsFavorite ? "\uEB52" : "\uEB51";
        var heart = Texts.Get(photo.IsFavorite ? "RemoveFavorite" : "AddFavorite");
        AutomationProperties.SetName(_heart, heart);
        ToolTipService.SetToolTip(_heart, heart);
        if (same) return;
        _image.Source = null;
        (_width, _height) = (photo.Width, photo.Height);
        Look(_look);
        Load();
    }

    public void Clear()
    {
        _loading.Cancel();
        (Photo, _image.Source, _look) = (null, null, (1, 0.5, 0.5));
    }

    /// <summary>Lo stesso punto che si guarda nell'altra foto.</summary>
    public void Look((double Scale, double X, double Y) look)
    {
        _look = look;
        Place(Math.From(look));
    }

    /// <param name="by">Quanto ingrandire attorno al centro; 0 per tornare a tutta la foto.</param>
    public void Zoom(double by) => Set(by == 0 ? Math.Fit() : Math.ZoomAt(_state, _state.Zoom * by, _stage.ActualWidth / 2, _stage.ActualHeight / 2));

    private void Set(ZoomState state)
    {
        Place(state);
        if (_width <= 0) return;
        _look = Math.Look(state);
        Moved?.Invoke(_look);
    }

    private void Place(ZoomState state)
    {
        _state = state;
        var (math, turn) = (Math, Photo?.Rotation ?? 0);
        (_image.Width, _image.Height) = turn % 180 == 0 ? (math.ImageWidth, math.ImageHeight) : (math.ImageHeight, math.ImageWidth);
        _transform.ScaleX = _transform.ScaleY = state.Zoom;
        _transform.Rotation = turn;
        _transform.TranslateX = state.X + (turn is 90 or 180 ? math.ImageWidth * state.Zoom : 0);
        _transform.TranslateY = state.Y + (turn is 180 or 270 ? math.ImageHeight * state.Zoom : 0);
        if (!_whole && _image.Source is not null && !math.IsFit(state)) Load(whole: true);
    }

    private async void Load(bool whole = false)
    {
        _loading.Cancel();
        _loading = new();
        var ct = _loading.Token;
        var photo = Photo!;
        _whole = whole;
        try
        {
            var bitmap = await PhotoPixels.OpenAsync(PathOf(photo), photo, _stage.ActualWidth * PixelScale, _stage.ActualHeight * PixelScale, whole);
            if (ct.IsCancellationRequested) return;
            _message.Text = bitmap is null ? Texts.Get("PhotoUnreadable") : "";
            if (bitmap is null) return;
            // Le foto solo nel cloud non hanno misure finché non si aprono.
            if (_width <= 0) (_width, _height) = photo.Rotation % 180 == 0 ? (bitmap.PixelWidth, bitmap.PixelHeight) : (bitmap.PixelHeight, bitmap.PixelWidth);
            _image.Source = bitmap;
            Look(_look);
        }
        catch (Exception e) { Log.Write(e); }
    }
}

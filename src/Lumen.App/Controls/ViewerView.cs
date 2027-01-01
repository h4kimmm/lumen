using Lumen.App.Services;
using Lumen.Core.Data;
using Lumen.Core.Editing;
using Lumen.Core.Imaging;
using Lumen.Core.Layout;
using Lumen.Core.Thumbnails;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;
using Windows.UI.ViewManagement;

namespace Lumen.App.Controls;

/// <summary>
/// Una foto o un video alla volta, a tutta finestra. Mostra subito l'anteprima, poi la foto alla misura dello schermo,
/// e la legge per intero solo quando la si ingrandisce.
/// </summary>
public sealed partial class ViewerView : UserControl
{
    private const double Step = 1.25, CaptionButtons = 150;
    private enum Detail { Thumbnail, Screen, Full }

    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly CompositeTransform _transform = new();
    private readonly Canvas _stage = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly Grid _bar = new() { Height = 56, ColumnSpacing = 4, Padding = new Thickness(10, 0, CaptionButtons, 0), ColumnDefinitions = { new() { Width = GridLength.Auto }, new(), new() { Width = GridLength.Auto } } };
    private readonly Grid _foot = new() { Height = 44, ColumnSpacing = 10, Padding = new Thickness(22, 0, 12, 0), ColumnDefinitions = { new() { Width = GridLength.Auto }, new(), new() { Width = GridLength.Auto }, new() { Width = GridLength.Auto }, new() { Width = GridLength.Auto } } };
    private readonly Border _barScrim = new() { Style = Styled("ViewerScrim"), Opacity = 0 }, _footScrim = new() { Style = Styled("ViewerScrim"), Opacity = 0 };
    private readonly Grid _top = new(), _bottom = new(), _body = new();
    private readonly TextBlock _position = new() { Style = Styled("QuietText"), VerticalAlignment = VerticalAlignment.Center };
    private readonly Slider _zoom = new() { Width = 130, Minimum = 0, Maximum = 100, StepFrequency = 1, IsThumbToolTipEnabled = false, AllowFocusOnInteraction = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly InspectorView _info = new() { HasPreview = false, Visibility = Visibility.Collapsed };
    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private readonly TextBlock _name = new() { Style = Styled("DayText") }, _date = new() { Style = Styled("QuietText") };
    private readonly TextBlock _message = new() { Style = Styled("QuietText"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 20) };
    private readonly StackPanel _codecs = Codecs("HeicTitle", "HeicBody", ("HeifExtension", "9PMMSR1CGPWG"), ("HevcExtension", "9NMZLZ57R3T7")),
        _videoCodecs = Codecs("VideoTitle", "VideoBody", ("HevcExtension", "9NMZLZ57R3T7"));
    private readonly VideoPlayer _video = new() { Visibility = Visibility.Collapsed };
    private readonly Border _still = new()
    {
        Width = 72, Height = 72, CornerRadius = new CornerRadius(36), Style = Styled("ViewerScrim"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false, Visibility = Visibility.Collapsed, Child = new FontIcon { Glyph = "\uE768", FontSize = 28 },
    };
    private readonly ProgressRing _ring = new() { Width = 24, Height = 24, IsActive = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _back, _edit, _compare, _alike, _heart, _rotate, _showInfo, _fullScreen, _previous, _next;
    private readonly FontIcon _heartIcon = new() { FontSize = 16 };

    private IReadOnlyList<PhotoItem> _photos = [];
    private int _index;
    private Func<PhotoItem, string> _pathOf = p => p.RelativePath;
    private ThumbnailStore? _thumbnails;
    private ZoomState _state;
    private Detail _detail;
    private double _barWidth;
    private bool _syncing;
    private readonly TextBlock _zoomLabel = new() { Text = Texts.Get("Zoom"), Style = Styled("QuietText"), VerticalAlignment = VerticalAlignment.Center };
    private Windows.Foundation.Point _pointer;
    private double _pixelWidth, _pixelHeight;
    private CancellationTokenSource _loading = new();
    // La foto accanto è già pronta quando si preme la freccia.
    private readonly Dictionary<long, Task<BitmapSource?>> _ready = [];

    public event Action? CloseRequested, FullScreenRequested, TitleBarChanged;
    public event Action<PhotoItem>? FavoriteToggled, RotateRequested, DeleteRequested, EditRequested, AlikeRequested;

    /// <summary>Se le foto simili si possono cercare.</summary>
    public bool CanFindAlike { get; set; }
    /// <summary>Le foto che si stanno guardando e quella aperta.</summary>
    public event Action<IReadOnlyList<PhotoItem>, int>? CompareRequested;

    public bool IsOpen => Visibility == Visibility.Visible;
    public PhotoItem? Photo => _index >= 0 && _index < _photos.Count ? _photos[_index] : null;

    /// <summary>I pulsanti che stanno nella barra del titolo.</summary>
    public IEnumerable<FrameworkElement> TitleBarButtons => new FrameworkElement[] { _back, _edit, _compare, _alike, _heart, _rotate, _showInfo };

    /// <summary>Il pannello informazioni, chiuso finché non lo si chiede.</summary>
    internal InspectorView Info => _info;

    public ViewerView()
    {
        Visibility = Visibility.Collapsed;
        // Il buio fa risaltare la foto, anche quando il resto di LUMEN è chiaro.
        RequestedTheme = ElementTheme.Dark;
        IsTabStop = true;
        UseSystemFocusVisuals = false;
        TabFocusNavigation = KeyboardNavigationMode.Cycle;
        AutomationProperties.SetName(this, Texts.Get("Viewer"));

        _back = Tool("\uE72B", Texts.Get("BackToPhotos"), () => CloseRequested?.Invoke());
        _edit = Tool("\uE70F", Texts.Get("EditPhoto"), () => { if (Photo is { } p) EditRequested?.Invoke(p); });
        _compare = Tool("\uE8A9", Texts.Get("ComparePhotos"), () => CompareRequested?.Invoke(_photos, _index));
        _alike = Tool("\uE8B9", Texts.Get("AlikePhotos"), () => { if (Photo is { } p) AlikeRequested?.Invoke(p); });
        _heart = Tool("", Texts.Get("AddFavorite"), () => { if (Photo is { } p) FavoriteToggled?.Invoke(p); });
        _heart.Content = _heartIcon;
        _rotate = Tool("\uE7AD", Texts.Get("Rotate"), () => { if (Photo is { } p) RotateRequested?.Invoke(p); });
        _showInfo = Tool("\uE946", Texts.Get("ShowInspector"), ToggleInfo);
        _fullScreen = Tool("\uE740", Texts.Get("FullScreen"), () => FullScreenRequested?.Invoke());
        _previous = Tool("\uE76B", Texts.Get("PreviousPhoto"), () => Go(_index - 1));
        _next = Tool("\uE76C", Texts.Get("NextPhoto"), () => Go(_index + 1));
        (_previous.HorizontalAlignment, _next.HorizontalAlignment) = (HorizontalAlignment.Left, HorizontalAlignment.Right);
        _previous.Style = _next.Style = Styled("ViewerArrow");
        _previous.Margin = _next.Margin = new Thickness(16, 0, 16, 0);

        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        title.Children.Add(_name);
        if (!TextScale.IsLarge) title.Children.Add(_date);
        Grid.SetColumn(title, 1);
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var tool in new[] { _edit, _compare, _alike, _heart, _rotate, _showInfo }) tools.Children.Add(tool);
        Grid.SetColumn(tools, 2);
        _bar.Children.Add(_back); _bar.Children.Add(title); _bar.Children.Add(tools);

        AutomationProperties.SetName(_zoom, Texts.Get("Zoom"));
        _zoom.ValueChanged += (_, e) =>
        {
            Wake();
            if (!_syncing) Apply(Math.ZoomAt(_state, Math.ZoomFor(e.NewValue / 100), _stage.ActualWidth / 2, _stage.ActualHeight / 2));
        };
        var footer = new FrameworkElement[] { _position, _video, _zoomLabel, _zoom, _fullScreen };
        for (var i = 0; i < footer.Length; i++) { Grid.SetColumn(footer[i], i); _foot.Children.Add(footer[i]); }

        _image.RenderTransform = _transform;
        _stage.Children.Add(_image);
        _stage.Children.Add(_video.Surface);
        _video.Surface.RenderTransform = _transform;
        _video.PlayingChanged += ShowStill;
        _video.Ready += () => _ring.IsActive = false;
        _video.Failed += () =>
        {
            _ring.IsActive = false;
            _still.Visibility = Visibility.Collapsed;
            // Il primo fotogramma, se c'è, farebbe da sfondo alla spiegazione.
            _image.Source = null;
            var connected = Directory.Exists(Path.GetPathRoot(_pathOf(Photo!)));
            _videoCodecs.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
            _message.Text = connected ? "" : Texts.Get("FolderOffline");
        };
        _stage.Tapped += (_, _) => { if (IsVideo) _video.Toggle(); };
        _stage.ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY | ManipulationModes.Scale;
        _stage.ManipulationDelta += (_, e) =>
        {
            Apply(Math.Move(_state, e.Delta.Translation.X, e.Delta.Translation.Y));
            if (e.Delta.Scale != 1) Apply(Math.ZoomAt(_state, _state.Zoom * e.Delta.Scale, e.Position.X, e.Position.Y));
        };
        _stage.PointerWheelChanged += (_, e) =>
        {
            var point = e.GetCurrentPoint(_stage);
            Apply(Math.ZoomAt(_state, _state.Zoom * System.Math.Pow(Step, point.Properties.MouseWheelDelta / 120.0), point.Position.X, point.Position.Y));
            e.Handled = true;
        };
        _stage.DoubleTapped += (_, e) =>
        {
            if (!IsVideo) { var at = e.GetPosition(_stage); Apply(Math.Toggle(_state, at.X, at.Y)); return; }
            // Il primo dei due clic ha già fermato o avviato il video: torna com'era.
            _video.Toggle();
            FullScreenRequested?.Invoke();
        };
        _stage.SizeChanged += (_, e) =>
        {
            _stage.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
            // Cambiata la finestra, le foto pronte hanno la misura sbagliata.
            _ready.Clear();
            if (Photo is not null) { _detail = Detail.Thumbnail; Apply(Math.Fit()); if (!IsVideo) Load(); }
        };

        foreach (var child in new FrameworkElement[] { _stage, _still, _ring, _message, _codecs, _videoCodecs, _previous, _next }) _body.Children.Add(child);
        _top.Children.Add(_barScrim); _top.Children.Add(_bar);
        _bottom.Children.Add(_footScrim); _bottom.Children.Add(_foot);
        Grid.SetRow(_body, 1); Grid.SetRow(_info, 1); Grid.SetRow(_bottom, 2);
        Grid.SetColumn(_info, 1); Grid.SetColumnSpan(_top, 2); Grid.SetColumnSpan(_bottom, 2);
        Content = new Grid
        {
            Style = Styled("ViewerSurface"),
            RowDefinitions = { new() { Height = GridLength.Auto }, new(), new() { Height = GridLength.Auto } },
            ColumnDefinitions = { new(), new() { Width = GridLength.Auto } },
            Children = { _body, _info, _top, _bottom },
        };

        if (new UISettings().AnimationsEnabled)
            foreach (var command in Commands) command.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(180) };
        _idle.Tick += (_, _) => Rest();
        AddHandler(PointerMovedEvent, new PointerEventHandler((_, e) =>
        {
            // Windows segnala un movimento anche quando è la foto a cambiare sotto un mouse fermo.
            var at = e.GetCurrentPoint(this).Position;
            if (System.Math.Abs(at.X - _pointer.X) + System.Math.Abs(at.Y - _pointer.Y) < 1) return;
            _pointer = at;
            Wake();
        }), handledEventsToo: true);
        AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => Wake()), handledEventsToo: true);
        AddHandler(KeyDownEvent, new KeyEventHandler((_, _) => Wake()), handledEventsToo: true);
        GotFocus += (_, _) => Wake();
        KeyDown += OnKeyDown;
        _bar.LayoutUpdated += (_, _) => { if (IsOpen && _bar.ActualWidth != _barWidth) { _barWidth = _bar.ActualWidth; TitleBarChanged?.Invoke(); } };
    }

    private bool IsVideo => Photo is { IsVideo: true };

    private void ShowStill() => _still.Visibility = IsVideo && !_video.IsPlaying ? Visibility.Visible : Visibility.Collapsed;

    private UIElement[] Commands => [_top, _bottom, _previous, _next];

    /// <summary>Riporta i comandi e ricomincia a contare il tempo senza movimenti.</summary>
    public void Wake()
    {
        if (!IsOpen) return;
        foreach (var command in Commands) command.Opacity = 1;
        _idle.Stop();
        _idle.Start();
    }

    /// <summary>Toglie i comandi, tranne a chi li sta usando con la tastiera o con l'Assistente vocale.</summary>
    private void Rest()
    {
        // Un clic non dà il focus ai comandi: se uno ce l'ha, ci si è arrivati con Tab.
        if (AutomationPeer.ListenerExists(AutomationEvents.AutomationFocusChanged)
            || XamlRoot is not null && FocusManager.GetFocusedElement(XamlRoot) is Control focused && focused != this) return;
        _idle.Stop();
        foreach (var command in Commands) command.Opacity = 0;
    }

    private void ToggleInfo()
    {
        _info.Visibility = _info.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        Named(_showInfo, Texts.Get(_info.Visibility == Visibility.Visible ? "HideInspector" : "ShowInspector"));
        ShowInfo();
    }

    private void ShowInfo()
    {
        if (_info.Visibility == Visibility.Visible && Photo is { } photo) _info.Show(photo, _pathOf(photo), _thumbnails);
    }

    private static void Named(Button button, string name)
    {
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
    }

    private static Style Styled(string key) => (Style)Application.Current.Resources[key];

    private static Button Tool(string glyph, string name, Action action)
    {
        var button = new Button { Style = Styled("SidebarButton"), AllowFocusOnInteraction = false, VerticalAlignment = VerticalAlignment.Center, Content = new FontIcon { Glyph = glyph, FontSize = 16 } };
        (button.Width, button.Height) = (44, 44);
        Named(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    // Le misure della foto sono in pixel, quelle della finestra in unità ridimensionate da Windows.
    private ZoomMath Math => new(_pixelWidth / PixelScale, _pixelHeight / PixelScale, _stage.ActualWidth, _stage.ActualHeight);
    private double PixelScale => XamlRoot?.RasterizationScale ?? 1;

    /// <summary>Windows legge le foto HEIC solo con due estensioni, che spesso mancano. LUMEN non può installarle: apre la loro pagina.</summary>
    private static StackPanel Codecs(string title, string body, params (string Text, string Product)[] products)
    {
        var panel = new StackPanel { Spacing = 8, MaxWidth = 420, Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new TextBlock { Text = Texts.Get(title), Style = Styled("DayText"), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = Texts.Get(body), Style = Styled("QuietText"), TextWrapping = TextWrapping.Wrap });
        foreach (var (text, product) in products)
            panel.Children.Add(new HyperlinkButton { Content = Texts.Get(text), NavigateUri = new Uri("ms-windows-store://pdp/?ProductId=" + product), Padding = new Thickness(0, 4, 0, 4) });
        return panel;
    }

    public void Open(IReadOnlyList<PhotoItem> photos, int index, ThumbnailStore thumbnails, Func<PhotoItem, string> pathOf)
    {
        (_photos, _index, _thumbnails, _pathOf) = (photos, index, thumbnails, pathOf);
        _ready.Clear();
        Visibility = Visibility.Visible;
        UpdateLayout();
        // Chi apre un video vuole vederlo; chi ci arriva con le frecce lo trova fermo, senza sorprese sonore.
        Show(play: true);
        Focus(FocusState.Programmatic);
        Wake();
    }

    /// <summary>Mostra un'altra foto dell'elenco, per esempio quella scelta nel confronto.</summary>
    public void GoTo(long id)
    {
        for (var i = 0; i < _photos.Count; i++) if (_photos[i].Id == id) { Go(i); return; }
    }

    public void Close()
    {
        Visibility = Visibility.Collapsed;
        _idle.Stop();
        if (_info.Visibility == Visibility.Visible) ToggleInfo();
        _loading.Cancel();
        _video.Stop();
        _ready.Clear();
        _image.Source = null;
        _photos = [];
        _barWidth = 0;
    }

    /// <summary>A schermo intero la foto prende tutto lo spazio e i comandi le stanno sopra.</summary>
    public void SetFullScreen(bool on)
    {
        Grid.SetRow(_body, on ? 0 : 1);
        Grid.SetRowSpan(_body, on ? 3 : 1);
        _barScrim.Opacity = _footScrim.Opacity = on ? 1 : 0;
        _bar.Padding = new Thickness(10, 0, on ? 12 : CaptionButtons, 0);
        ((FontIcon)_fullScreen.Content).Glyph = on ? "\uE73F" : "\uE740";
        Named(_fullScreen, Texts.Get(on ? "ExitFullScreen" : "FullScreen"));
    }

    /// <summary>La libreria è cambiata: la foto aperta resta la stessa, con i dati nuovi.</summary>
    public void Update(IReadOnlyList<PhotoItem> photos)
    {
        if (Photo is not { } current) return;
        for (var i = 0; i < photos.Count; i++)
        {
            if (photos[i].Id != current.Id) continue;
            (_photos, _index) = (photos, i);
            Describe();
            if (photos[i].Picture != current.Picture) { _ready.Clear(); Show(); }
            else if (photos[i].Rotation != current.Rotation)
            {
                // Girata, la foto può stare più grande nello schermo: va riletta alla nuova misura.
                _ready.Clear();
                (_pixelWidth, _pixelHeight, _detail) = (_pixelHeight, _pixelWidth, Detail.Thumbnail);
                if ((photos[i].Rotation - current.Rotation) % 180 == 0) (_pixelWidth, _pixelHeight) = (_pixelHeight, _pixelWidth);
                Apply(Math.Fit());
                if (!IsVideo) Load();
            }
            return;
        }
    }

    /// <summary>Foto eliminate: si passa alla successiva, o si esce se non ne restano.</summary>
    public void Remove(IReadOnlySet<long> ids)
    {
        if (Photo is not { } current || ids.Count == 0) return;
        var before = _photos.Take(_index).Count(p => !ids.Contains(p.Id));
        _photos = _photos.Where(p => !ids.Contains(p.Id)).ToList();
        _index = System.Math.Min(before, _photos.Count - 1);
        if (_photos.Count == 0) CloseRequested?.Invoke();
        else if (ids.Contains(current.Id)) Show();
    }

    private void Go(int index)
    {
        if (index < 0 || index >= _photos.Count || index == _index) return;
        _index = index;
        Show();
        (FrameworkElementAutomationPeer.FromElement(this))?.RaiseNotificationEvent(
            AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, _photos[index].IsOutside ? _name.Text : PhotoCell.Describe(_photos[index]), "foto");
    }

    /// <summary>Lascia il file del video aperto: Windows non mette nel Cestino un file in uso.</summary>
    /// <returns>Vero se c'era un video.</returns>
    public bool LetGo()
    {
        if (!IsVideo) return false;
        _video.Stop();
        return true;
    }

    /// <summary>Riprende il video lasciato, se non è finito nel Cestino.</summary>
    public void TakeBack() { if (IsOpen && IsVideo) Show(); }

    private void Show(bool play = false)
    {
        var photo = Photo!;
        _video.Stop();
        Describe();
        ShowStill();
        _videoCodecs.Visibility = Visibility.Collapsed;
        _message.Text = "";
        _codecs.Visibility = Visibility.Collapsed;
        _image.Source = null;
        _detail = Detail.Thumbnail;
        (_pixelWidth, _pixelHeight) = (photo.Width, photo.Height);
        Apply(Math.Fit());
        if (photo.IsVideo) LoadVideo(photo, play); else Load();
    }

    private async void LoadVideo(PhotoItem video, bool play)
    {
        _loading.Cancel();
        _loading = new CancellationTokenSource();
        var ct = _loading.Token;
        var path = _pathOf(video);
        try
        {
            if (video.Picture is not null && _thumbnails!.PathFor(video.Picture) is var small && File.Exists(small)) _image.Source = new BitmapImage(new Uri(small));
            _ring.IsActive = _image.Source is null;
            var length = video.Duration;
            if (_pixelWidth <= 0 || length is null)
            {
                // Di un video fuori dalla libreria, o rimasto nel cloud, non si sa ancora nulla.
                var found = await Task.Run(() =>
                {
                    using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    return MetadataReader.Read(file, path, default, () => WindowsVideo.Details(path));
                });
                if (ct.IsCancellationRequested) return;
                length = found.Duration;
                if (_pixelWidth <= 0) (_pixelWidth, _pixelHeight) = video.Rotation % 180 == 0 ? (found.Width, found.Height) : (found.Height, found.Width);
                if (_pixelWidth <= 0) (_pixelWidth, _pixelHeight) = (1280, 720);
                Apply(Math.Fit());
            }
            _video.Open(path, length, play);
        }
        catch (Exception e)
        {
            if (e is not (IOException or UnauthorizedAccessException)) Log.Write(e);
            if (ct.IsCancellationRequested) return;
            _ring.IsActive = false;
            _still.Visibility = Visibility.Collapsed;
            _message.Text = Texts.Get(Directory.Exists(Path.GetPathRoot(path)) ? "PhotoUnreadable" : "FolderOffline");
        }
    }

    /// <summary>I video non si confrontano.</summary>
    private bool CanCompare => Photo is { IsOutside: false, IsVideo: false } && _photos.Where(p => !p.IsVideo).Skip(1).Any();

    private void Describe()
    {
        var photo = Photo!;
        _name.Text = Path.GetFileName(photo.RelativePath);
        _date.Text = photo.IsOutside ? Texts.Get("OutsideLibrary") : Texts.Moment(photo.TakenAt);
        // Fuori dalla libreria la foto si guarda soltanto.
        _heart.Visibility = _rotate.Visibility = photo.IsOutside ? Visibility.Collapsed : Visibility.Visible;
        _edit.Visibility = photo.IsOutside || photo.IsVideo ? Visibility.Collapsed : Visibility.Visible;
        _video.Visibility = photo.IsVideo ? Visibility.Visible : Visibility.Collapsed;
        _zoom.Visibility = _zoomLabel.Visibility = photo.IsVideo ? Visibility.Collapsed : Visibility.Visible;
        _compare.Visibility = CanCompare ? Visibility.Visible : Visibility.Collapsed;
        _alike.Visibility = photo.IsOutside || !CanFindAlike ? Visibility.Collapsed : Visibility.Visible;
        _heartIcon.Glyph = photo.IsFavorite ? "\uEB52" : "\uEB51";
        Named(_heart, Texts.Get(photo.IsFavorite ? "RemoveFavorite" : "AddFavorite"));
        _position.Text = Texts.Format("PhotoPosition", Texts.Number(_index + 1), Texts.Number(_photos.Count));
        ShowInfo();
        _previous.IsEnabled = _index > 0;
        _next.IsEnabled = _index < _photos.Count - 1;
    }

    private void Apply(ZoomState state)
    {
        _state = state;
        var math = Math;
        var turn = Photo?.Rotation ?? 0;
        (_image.Width, _image.Height) = (_video.Surface.Width, _video.Surface.Height) = turn % 180 == 0 ? (math.ImageWidth, math.ImageHeight) : (math.ImageHeight, math.ImageWidth);
        _transform.ScaleX = _transform.ScaleY = state.Zoom;
        _transform.Rotation = turn;
        // La rotazione avviene attorno all'angolo in alto a sinistra: si riporta la foto nel suo riquadro.
        _transform.TranslateX = state.X + (turn is 90 or 180 ? math.ImageWidth * state.Zoom : 0);
        _transform.TranslateY = state.Y + (turn is 180 or 270 ? math.ImageHeight * state.Zoom : 0);
        _syncing = true;
        _zoom.Value = math.PartOf(state) * 100;
        _syncing = false;
        if (_detail == Detail.Screen && !math.IsFit(state)) LoadFull();
    }

    private async void Load()
    {
        _loading.Cancel();
        _loading = new CancellationTokenSource();
        var ct = _loading.Token;
        var photo = Photo!;
        var shown = Measures.Start("apertura");
        try
        {
            var screen = Ready(photo);
            if (!screen.IsCompleted && photo.Picture is not null && _image.Source is null
                && _thumbnails!.PathFor(photo.Picture) is var small && File.Exists(small))
                _image.Source = new BitmapImage(new Uri(small));
            _ring.IsActive = _image.Source is null && !screen.IsCompleted;
            var bitmap = await screen;
            if (ct.IsCancellationRequested) return;
            _ring.IsActive = false;
            if (bitmap is null)
            {
                var heic = Texts.PhotoFormat(photo.RelativePath) == "HEIC" && File.Exists(_pathOf(photo));
                _codecs.Visibility = heic ? Visibility.Visible : Visibility.Collapsed;
                _message.Text = heic ? "" : Texts.Get(Directory.Exists(Path.GetPathRoot(_pathOf(photo))) ? "PhotoUnreadable" : "FolderOffline");
                return;
            }
            Sized(bitmap);
            _image.Source = bitmap;
            _detail = Detail.Screen;
            Apply(_state);
            shown();

            var near = new[] { _index + 1, _index - 1 }.Where(i => i >= 0 && i < _photos.Count).Select(i => _photos[i]).Where(p => !p.IsCloudOnly && !p.IsVideo).ToList();
            foreach (var id in _ready.Keys.Where(id => id != photo.Id && near.All(p => p.Id != id)).ToList()) _ready.Remove(id);
            foreach (var other in near) _ = Ready(other);
        }
        catch (Exception e) { Log.Write(e); }
    }

    /// <summary>Le foto solo nel cloud non hanno misure finché non si aprono.</summary>
    private void Sized(BitmapSource bitmap)
    {
        if (_pixelWidth > 0 && _pixelHeight > 0) return;
        (_pixelWidth, _pixelHeight) = Photo!.Rotation % 180 == 0 ? (bitmap.PixelWidth, bitmap.PixelHeight) : (bitmap.PixelHeight, bitmap.PixelWidth);
        Apply(Math.Fit());
    }

    private async void LoadFull()
    {
        _detail = Detail.Full;
        var ct = _loading.Token;
        var bitmap = await ReadAsync(_pathOf(Photo!), Photo!, whole: true);
        if (!ct.IsCancellationRequested && bitmap is not null) _image.Source = bitmap;
    }

    private Task<BitmapSource?> Ready(PhotoItem photo)
    {
        if (!_ready.TryGetValue(photo.Id, out var task)) _ready[photo.Id] = task = ReadAsync(_pathOf(photo), photo);
        return task;
    }

    private Task<BitmapSource?> ReadAsync(string path, PhotoItem photo, bool whole = false) =>
        PhotoPixels.OpenAsync(path, photo, _stage.ActualWidth * PixelScale, _stage.ActualHeight * PixelScale, whole);

    private static bool IsControlDown => Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var (x, y) = (_stage.ActualWidth / 2, _stage.ActualHeight / 2);
        switch (e.Key)
        {
            case VirtualKey.Space when IsVideo: _video.Toggle(); break;
            case VirtualKey.M when IsVideo: _video.ToggleSound(); break;
            case VirtualKey.Left when IsVideo && IsControlDown: _video.Move(-VideoPlayer.Jump); break;
            case VirtualKey.Right when IsVideo && IsControlDown: _video.Move(VideoPlayer.Jump); break;
            case VirtualKey.Left: Go(_index - 1); break;
            case VirtualKey.Right: Go(_index + 1); break;
            case VirtualKey.Home: Go(0); break;
            case VirtualKey.End: Go(_photos.Count - 1); break;
            case VirtualKey.Escape: CloseRequested?.Invoke(); break;
            case VirtualKey.F11: FullScreenRequested?.Invoke(); break;
            case VirtualKey.F when Photo is { IsOutside: false } photo: FavoriteToggled?.Invoke(photo); break;
            case VirtualKey.R when Photo is { IsOutside: false } photo: RotateRequested?.Invoke(photo); break;
            case VirtualKey.E when Photo is { IsOutside: false, IsVideo: false } photo: EditRequested?.Invoke(photo); break;
            case VirtualKey.C when CanCompare: CompareRequested?.Invoke(_photos, _index); break;
            case VirtualKey.S when CanFindAlike && Photo is { IsOutside: false } photo: AlikeRequested?.Invoke(photo); break;
            case VirtualKey.Delete when Photo is { IsOutside: false } photo: DeleteRequested?.Invoke(photo); break;
            case VirtualKey.I: ToggleInfo(); break;
            case VirtualKey.Add or (VirtualKey)187: Apply(Math.ZoomAt(_state, _state.Zoom * Step, x, y)); break;
            case VirtualKey.Subtract or (VirtualKey)189: Apply(Math.ZoomAt(_state, _state.Zoom / Step, x, y)); break;
            case VirtualKey.Number0 or VirtualKey.NumberPad0: Apply(Math.Fit()); break;
            case VirtualKey.Number1 or VirtualKey.NumberPad1: Apply(Math.ZoomAt(_state, 1, x, y)); break;
            default: return;
        }
        e.Handled = true;
    }
}

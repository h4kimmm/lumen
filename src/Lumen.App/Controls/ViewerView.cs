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
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;

namespace Lumen.App.Controls;

/// <summary>
/// Una foto alla volta, a tutta finestra. Mostra subito l'anteprima, poi la foto alla misura dello schermo,
/// e la legge per intero solo quando la si ingrandisce.
/// </summary>
public sealed partial class ViewerView : UserControl
{
    private const double Step = 1.25;
    private enum Detail { Thumbnail, Screen, Full }

    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly CompositeTransform _transform = new();
    private readonly Canvas _stage = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly Grid _bar = new() { Height = 60, ColumnSpacing = 8, Padding = new Thickness(14, 0, 160, 0), ColumnDefinitions = { new() { Width = GridLength.Auto }, new(), new() { Width = GridLength.Auto } } };
    private readonly TextBlock _name = new() { Style = Styled("DayText") }, _date = new() { Style = Styled("QuietText") };
    private readonly TextBlock _message = new() { Style = Styled("QuietText"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 20) };
    private readonly ProgressRing _ring = new() { Width = 24, Height = 24, IsActive = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _back, _heart, _previous, _next;
    private readonly FontIcon _heartIcon = new() { FontSize = 16 };

    private IReadOnlyList<PhotoItem> _photos = [];
    private int _index;
    private Func<PhotoItem, string> _pathOf = p => p.RelativePath;
    private ThumbnailStore? _thumbnails;
    private ZoomState _state;
    private Detail _detail;
    private double _barWidth;
    private double _pixelWidth, _pixelHeight;
    private CancellationTokenSource _loading = new();
    // La foto accanto è già pronta quando si preme la freccia.
    private readonly Dictionary<long, Task<BitmapImage?>> _ready = [];

    public event Action? CloseRequested, FullScreenRequested, TitleBarChanged;
    public event Action<PhotoItem>? FavoriteToggled;

    public bool IsOpen => Visibility == Visibility.Visible;
    public PhotoItem? Photo => _index >= 0 && _index < _photos.Count ? _photos[_index] : null;

    /// <summary>I pulsanti che stanno nella barra del titolo.</summary>
    public IEnumerable<FrameworkElement> TitleBarButtons => new FrameworkElement[] { _back, _heart };

    public ViewerView()
    {
        Visibility = Visibility.Collapsed;
        IsTabStop = true;
        UseSystemFocusVisuals = false;
        TabFocusNavigation = KeyboardNavigationMode.Cycle;
        AutomationProperties.SetName(this, Texts.Get("Viewer"));

        _back = Tool("\uE72B", Texts.Get("BackToPhotos"), () => CloseRequested?.Invoke());
        _heart = Tool("", "", () => { if (Photo is { } p) FavoriteToggled?.Invoke(p); });
        _heart.Content = _heartIcon;
        _previous = Tool("\uE76B", Texts.Get("PreviousPhoto"), () => Go(_index - 1));
        _next = Tool("\uE76C", Texts.Get("NextPhoto"), () => Go(_index + 1));
        (_previous.HorizontalAlignment, _next.HorizontalAlignment) = (HorizontalAlignment.Left, HorizontalAlignment.Right);
        _previous.Margin = _next.Margin = new Thickness(12, 0, 12, 0);

        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        title.Children.Add(_name);
        title.Children.Add(_date);
        Grid.SetColumn(title, 1);
        Grid.SetColumn(_heart, 2);
        _bar.Children.Add(_back); _bar.Children.Add(title); _bar.Children.Add(_heart);

        _image.RenderTransform = _transform;
        _stage.Children.Add(_image);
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
        _stage.DoubleTapped += (_, e) => { var at = e.GetPosition(_stage); Apply(Math.Toggle(_state, at.X, at.Y)); };
        _stage.SizeChanged += (_, e) =>
        {
            _stage.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
            // Cambiata la finestra, le foto pronte hanno la misura sbagliata.
            _ready.Clear();
            if (Photo is not null) { _detail = Detail.Thumbnail; Apply(Math.Fit()); Load(); }
        };

        var body = new Grid();
        foreach (var child in new FrameworkElement[] { _stage, _ring, _message, _previous, _next }) body.Children.Add(child);
        Grid.SetRow(body, 1);
        Content = new Grid
        {
            Style = Styled("ViewerSurface"),
            RowDefinitions = { new() { Height = GridLength.Auto }, new() },
            Children = { _bar, body },
        };
        KeyDown += OnKeyDown;
        _bar.LayoutUpdated += (_, _) => { if (IsOpen && _bar.ActualWidth != _barWidth) { _barWidth = _bar.ActualWidth; TitleBarChanged?.Invoke(); } };
    }

    private static Style Styled(string key) => (Style)Application.Current.Resources[key];

    private static Button Tool(string glyph, string name, Action action)
    {
        var button = new Button { Style = Styled("SidebarButton"), Width = 40, Height = 40, VerticalAlignment = VerticalAlignment.Center, Content = new FontIcon { Glyph = glyph, FontSize = 16 } };
        AutomationProperties.SetName(button, name);
        if (name.Length > 0) ToolTipService.SetToolTip(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    // Le misure della foto sono in pixel, quelle della finestra in unità ridimensionate da Windows.
    private ZoomMath Math => new(_pixelWidth / PixelScale, _pixelHeight / PixelScale, _stage.ActualWidth, _stage.ActualHeight);
    private double PixelScale => XamlRoot?.RasterizationScale ?? 1;

    public void Open(IReadOnlyList<PhotoItem> photos, int index, ThumbnailStore thumbnails, Func<PhotoItem, string> pathOf)
    {
        (_photos, _index, _thumbnails, _pathOf) = (photos, index, thumbnails, pathOf);
        Visibility = Visibility.Visible;
        UpdateLayout();
        Show();
        Focus(FocusState.Programmatic);
    }

    public void Close()
    {
        Visibility = Visibility.Collapsed;
        _loading.Cancel();
        _ready.Clear();
        _image.Source = null;
        _photos = [];
        _barWidth = 0;
    }

    public void SetFullScreen(bool on) => _bar.Visibility = on ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>La libreria è cambiata: la foto aperta resta la stessa, con i dati nuovi.</summary>
    public void Update(IReadOnlyList<PhotoItem> photos)
    {
        if (Photo is not { } current) return;
        for (var i = 0; i < photos.Count; i++)
        {
            if (photos[i].Id != current.Id) continue;
            (_photos, _index) = (photos, i);
            Describe();
            if (photos[i].Fingerprint != current.Fingerprint) { _ready.Clear(); Show(); }
            return;
        }
    }

    private void Go(int index)
    {
        if (index < 0 || index >= _photos.Count || index == _index) return;
        _index = index;
        Show();
        (FrameworkElementAutomationPeer.FromElement(this))?.RaiseNotificationEvent(
            AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, PhotoCell.Describe(_photos[index]), "foto");
    }

    private void Show()
    {
        var photo = Photo!;
        Describe();
        _message.Text = "";
        _image.Source = null;
        _detail = Detail.Thumbnail;
        (_pixelWidth, _pixelHeight) = (photo.Width, photo.Height);
        Apply(Math.Fit());
        Load();
    }

    private void Describe()
    {
        var photo = Photo!;
        _name.Text = Path.GetFileName(photo.RelativePath);
        _date.Text = Texts.Moment(photo.TakenAt);
        _heartIcon.Glyph = photo.IsFavorite ? "\uEB52" : "\uEB51";
        var name = Texts.Get(photo.IsFavorite ? "RemoveFavorite" : "AddFavorite");
        AutomationProperties.SetName(_heart, name);
        ToolTipService.SetToolTip(_heart, name);
        _previous.IsEnabled = _index > 0;
        _next.IsEnabled = _index < _photos.Count - 1;
    }

    private void Apply(ZoomState state)
    {
        _state = state;
        var math = Math;
        (_image.Width, _image.Height) = (math.ImageWidth, math.ImageHeight);
        _transform.ScaleX = _transform.ScaleY = state.Zoom;
        (_transform.TranslateX, _transform.TranslateY) = (state.X, state.Y);
        if (_detail == Detail.Screen && !math.IsFit(state)) LoadFull();
    }

    private async void Load()
    {
        _loading.Cancel();
        _loading = new CancellationTokenSource();
        var ct = _loading.Token;
        var photo = Photo!;
        try
        {
            var screen = Ready(photo);
            if (!screen.IsCompleted && photo.Fingerprint is not null && _image.Source is null
                && _thumbnails!.PathFor(photo.Fingerprint) is var small && File.Exists(small))
                _image.Source = new BitmapImage(new Uri(small));
            _ring.IsActive = _image.Source is null && !screen.IsCompleted;
            var bitmap = await screen;
            if (ct.IsCancellationRequested) return;
            _ring.IsActive = false;
            if (bitmap is null)
            {
                _message.Text = Texts.Get(Directory.Exists(Path.GetPathRoot(_pathOf(photo))) ? "PhotoUnreadable" : "FolderOffline");
                return;
            }
            Sized(bitmap);
            _image.Source = bitmap;
            _detail = Detail.Screen;
            Apply(_state);

            var near = new[] { _index + 1, _index - 1 }.Where(i => i >= 0 && i < _photos.Count).Select(i => _photos[i]).Where(p => !p.IsCloudOnly).ToList();
            foreach (var id in _ready.Keys.Where(id => id != photo.Id && near.All(p => p.Id != id)).ToList()) _ready.Remove(id);
            foreach (var other in near) _ = Ready(other);
        }
        catch (Exception e) { Log.Write(e); }
    }

    /// <summary>Le foto solo nel cloud non hanno misure finché non si aprono.</summary>
    private void Sized(BitmapImage bitmap)
    {
        if (_pixelWidth > 0 && _pixelHeight > 0) return;
        (_pixelWidth, _pixelHeight) = (bitmap.PixelWidth, bitmap.PixelHeight);
        Apply(Math.Fit());
    }

    private async void LoadFull()
    {
        _detail = Detail.Full;
        var ct = _loading.Token;
        var bitmap = await ReadAsync(_pathOf(Photo!), null);
        if (!ct.IsCancellationRequested && bitmap is not null) _image.Source = bitmap;
    }

    private Task<BitmapImage?> Ready(PhotoItem photo)
    {
        if (!_ready.TryGetValue(photo.Id, out var task)) _ready[photo.Id] = task = ReadAsync(_pathOf(photo), photo);
        return task;
    }

    /// <param name="fit">La foto da leggere alla misura dello schermo, o null per leggerla per intero.</param>
    private async Task<BitmapImage?> ReadAsync(string path, PhotoItem? fit)
    {
        try
        {
            // Lettura fuori dal thread della finestra: un disco lento o OneDrive non devono bloccarla.
            var bytes = await Task.Run(() =>
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var memory = new MemoryStream((int)file.Length);
                file.CopyTo(memory);
                memory.Position = 0;
                return memory;
            });
            var bitmap = new BitmapImage();
            if (fit is { Width: > 0, Height: > 0 })
            {
                var size = new ZoomMath(fit.Width, fit.Height, _stage.ActualWidth * PixelScale, _stage.ActualHeight * PixelScale);
                // Si fissa il lato lungo: così basta anche per le foto ruotate dall'orientamento EXIF.
                if (size.FitZoom < 1 && fit.Width >= fit.Height) bitmap.DecodePixelWidth = (int)System.Math.Ceiling(fit.Width * size.FitZoom);
                else if (size.FitZoom < 1) bitmap.DecodePixelHeight = (int)System.Math.Ceiling(fit.Height * size.FitZoom);
            }
            await bitmap.SetSourceAsync(bytes.AsRandomAccessStream());
            return bitmap;
        }
        catch (Exception e)
        {
            // Un file illeggibile riguarda solo questa foto: la finestra lo dice e resta usabile.
            if (e is not (IOException or UnauthorizedAccessException)) Log.Write(e);
            return null;
        }
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var (x, y) = (_stage.ActualWidth / 2, _stage.ActualHeight / 2);
        switch (e.Key)
        {
            case VirtualKey.Left: Go(_index - 1); break;
            case VirtualKey.Right: Go(_index + 1); break;
            case VirtualKey.Home: Go(0); break;
            case VirtualKey.End: Go(_photos.Count - 1); break;
            case VirtualKey.Escape: CloseRequested?.Invoke(); break;
            case VirtualKey.F11: FullScreenRequested?.Invoke(); break;
            case VirtualKey.F when Photo is { } photo: FavoriteToggled?.Invoke(photo); break;
            case VirtualKey.Add or (VirtualKey)187: Apply(Math.ZoomAt(_state, _state.Zoom * Step, x, y)); break;
            case VirtualKey.Subtract or (VirtualKey)189: Apply(Math.ZoomAt(_state, _state.Zoom / Step, x, y)); break;
            case VirtualKey.Number0 or VirtualKey.NumberPad0: Apply(Math.Fit()); break;
            case VirtualKey.Number1 or VirtualKey.NumberPad1: Apply(Math.ZoomAt(_state, 1, x, y)); break;
            default: return;
        }
        e.Handled = true;
    }
}

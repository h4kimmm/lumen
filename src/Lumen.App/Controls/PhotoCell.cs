using Lumen.App.Services;
using Lumen.Core.Data;
using Lumen.Core.Editing;
using Lumen.Core.Scanning;
using Lumen.Core.Thumbnails;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI.ViewManagement;

namespace Lumen.App.Controls;

/// <summary>Una foto nella griglia. Viene riusata per foto diverse mentre si scorre.</summary>
public sealed partial class PhotoCell : UserControl
{
    private const string HeartGlyph = "\uEB51", FullHeartGlyph = "\uEB52", CloudGlyph = "\uE753", VideoGlyph = "\uE714", BrokenGlyph = "\uE91B";
    private static readonly UISettings Settings = new();

    private readonly TurnedImage _image = new();
    private readonly FontIcon _heartIcon = new() { Glyph = HeartGlyph, FontSize = 14, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White) };
    private readonly Button _heart = new() { Style = Styled("HeartButton"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed };
    private readonly FontIcon _state = Icon(BrokenGlyph, 22, HorizontalAlignment.Center);
    private readonly Grid _selection = new() { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    private readonly TextBlock _copiesText = new() { FontSize = 12, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White) };
    private readonly Border _copies = new()
    {
        Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x8C, 0x1D, 0x1F, 0x22)), CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(8),
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed, IsHitTestVisible = false,
    };
    private readonly Grid _picture = new();
    private readonly Border _rowBack = new() { Style = Styled("RowBack"), Visibility = Visibility.Collapsed };
    private readonly TextBlock _name = Text("BodyText"), _date = Text("QuietText"), _size = Text("QuietText"), _format = Text("QuietText");
    private Grid? _row;
    private CancellationTokenSource? _loading;
    private string? _shown;
    private bool _hovered;

    public event Action<PhotoItem>? FavoriteClicked;

    public PhotoItem? Photo { get; private set; }
    public int Index { get; private set; }

    public PhotoCell()
    {
        IsTabStop = false;
        _heart.Content = _heartIcon;
        _heart.Click += (_, _) => { if (Photo is { } photo) FavoriteClicked?.Invoke(photo); };
        // Il tocco sul cuore non deve anche selezionare la foto.
        _heart.Tapped += (_, e) => e.Handled = true;
        PointerEntered += (_, _) => Hover(true);
        PointerExited += (_, _) => Hover(false);
        PointerCanceled += (_, _) => Hover(false);
        _selection.Children.Add(new Border { Style = Styled("SelectionOuter") });
        _selection.Children.Add(new Border { Style = Styled("SelectionInner"), Margin = new Thickness(3) });
        _selection.Children.Add(new Border { Style = Styled("SelectionCheck"), Child = new FontIcon { Glyph = "\uE73E", FontSize = 12, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White) } });
        _copies.Child = _copiesText;
        _picture.Children.Add(new Border { Style = Styled("PhotoPlaceholder") });
        _picture.Children.Add(_state);
        _picture.Children.Add(_image);
        var root = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        root.Children.Add(_rowBack);
        root.Children.Add(_picture);
        root.Children.Add(_copies);
        root.Children.Add(_heart);
        root.Children.Add(_selection);
        // L'immagine riempie la cella e può sporgere: il ritaglio segue le dimensioni.
        _picture.SizeChanged += (_, e) => _picture.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
        Content = root;
    }

    /// <summary>Nella vista a elenco la foto è piccola a sinistra, con i suoi dati accanto.</summary>
    public bool AsRow
    {
        get => _row is { Visibility: Visibility.Visible };
        set
        {
            if (value == AsRow) return;
            if (value && _row is null) ((Grid)Content).Children.Insert(2, _row = Columns());
            _row!.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            (_picture.Width, _picture.Height) = value ? (64, 44) : (double.NaN, double.NaN);
            _picture.HorizontalAlignment = value ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            _picture.Margin = new Thickness(value ? 8 : 0, 0, 0, 0);
            _heart.HorizontalAlignment = value ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            _heart.VerticalAlignment = value ? VerticalAlignment.Center : VerticalAlignment.Bottom;
            _copies.VerticalAlignment = value ? VerticalAlignment.Center : VerticalAlignment.Bottom;
            _copies.Margin = value ? new Thickness(8, 8, 52, 8) : new Thickness(8);
        }
    }

    private Grid Columns()
    {
        var row = new Grid { Margin = new Thickness(88, 0, 130, 0), ColumnSpacing = 16, IsHitTestVisible = false };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        foreach (var width in new[] { 150, 110, 56 }) row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
        foreach (var (text, column) in new[] { (_name, 0), (_date, 1), (_size, 2), (_format, 3) })
        {
            Grid.SetColumn(text, column);
            row.Children.Add(text);
        }
        // Quando il pannello stringe l'elenco restano nome e data.
        SizeChanged += (_, e) =>
        {
            var wide = e.NewSize.Width >= 640;
            _size.Visibility = _format.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
            for (var i = 2; i < 4; i++) row.ColumnDefinitions[i].Width = new GridLength(wide ? (i == 2 ? 110 : 56) : 0);
        };
        return row;
    }

    private static TextBlock Text(string style) => new() { Style = Styled(style), VerticalAlignment = VerticalAlignment.Center };

    private static Style Styled(string key) => (Style)Application.Current.Resources[key];

    private static FontIcon Icon(string glyph, double size, HorizontalAlignment alignment) =>
        new() { Glyph = glyph, FontSize = size, HorizontalAlignment = alignment, Visibility = Visibility.Collapsed, IsHitTestVisible = false };

    public void Show(PhotoItem photo, int index, bool selected, ThumbnailStore thumbnails, string sourcePath)
    {
        var sameImage = Photo is not null && Photo.Id == photo.Id && _shown == photo.Picture && _shown is not null;
        Photo = photo;
        Index = index;
        ShowHeart();
        SetSelected(selected);
        _image.Turn = photo.Rotation;
        // "RAW" distingue i due file di chi scatta in RAW e JPEG insieme, che nella griglia stanno vicini.
        string?[] marks = { photo.IsVideo ? photo.Duration is { } length ? Texts.Lasting(length) : Texts.Get("Video") : null, PhotoFormats.IsRaw(photo.RelativePath) ? "RAW" : null, photo.Copies > 1 ? Texts.Format("Copies", Texts.Number(photo.Copies)) : null };
        _copiesText.Text = string.Join(", ", marks.Where(m => m is not null));
        _copies.Visibility = _copiesText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(this, Describe(photo));
        if (AsRow)
        {
            _name.Text = Path.GetFileName(photo.RelativePath);
            _date.Text = Texts.Moment(photo.TakenAt);
            _size.Text = photo.Width > 0 ? $"{photo.Width} × {photo.Height}" : "";
            _format.Text = Texts.PhotoFormat(photo.RelativePath);
        }
        if (sameImage) return;

        Release();
        Photo = photo;
        ShowHeart();
        if (photo.Picture is null)
        {
            ShowState(CloudGlyph);
            return;
        }
        _shown = photo.Picture;
        _loading = new CancellationTokenSource();
        _ = LoadAsync(photo.Picture, photo.Edit, thumbnails, sourcePath, _loading.Token);
    }

    public static string Describe(PhotoItem photo)
    {
        var date = DateOnly.FromDateTime(photo.TakenAt);
        var text = $"{Path.GetFileName(photo.RelativePath)}, {Texts.Day(date)} {Texts.Month(date)}";
        if (PhotoFormats.IsRaw(photo.RelativePath)) text += ", RAW";
        if (photo.IsVideo) text += ", " + (photo.Duration is { } length ? Texts.Format("VideoOf", Texts.Lasting(length)) : Texts.Get("Video").ToLowerInvariant());
        if (photo.Copies > 1) text += ", " + Texts.Format("Copies", Texts.Number(photo.Copies));
        return photo.IsFavorite ? Texts.Format("FavoritePhoto", text) : text;
    }

    private void Hover(bool hovered)
    {
        _hovered = hovered;
        ShowHeart();
    }

    private void ShowHeart()
    {
        if (Photo is null) return;
        _heart.Visibility = _hovered || Photo.IsFavorite ? Visibility.Visible : Visibility.Collapsed;
        _heartIcon.Glyph = Photo.IsFavorite ? FullHeartGlyph : HeartGlyph;
        var name = Texts.Get(Photo.IsFavorite ? "RemoveFavorite" : "AddFavorite");
        AutomationProperties.SetName(_heart, name);
        ToolTipService.SetToolTip(_heart, name);
    }

    public void SetSelected(bool selected)
    {
        _selection.Visibility = selected && !AsRow ? Visibility.Visible : Visibility.Collapsed;
        _rowBack.Visibility = selected && AsRow ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Libera l'immagine quando la cella esce dallo schermo.</summary>
    public void Release()
    {
        _loading?.Cancel();
        _loading?.Dispose();
        _loading = null;
        _image.Image.Source = null;
        _state.Visibility = Visibility.Collapsed;
        _shown = null;
        _heart.Visibility = Visibility.Collapsed;
        Photo = null;
    }

    private async Task LoadAsync(string picture, PhotoEdit? edit, ThumbnailStore thumbnails, string sourcePath, CancellationToken ct)
    {
        try
        {
            var ready = File.Exists(thumbnails.PathFor(picture));
            var path = await thumbnails.GetAsync(picture, sourcePath, edit, ct);
            if (ct.IsCancellationRequested) return;
            if (path is null)
            {
                ShowState(Photo is { IsVideo: true } ? VideoGlyph : BrokenGlyph);
                return;
            }
            var bitmap = new BitmapImage { DecodePixelType = DecodePixelType.Logical, DecodePixelHeight = (int)Math.Clamp(_image.Turn % 180 == 0 ? ActualHeight : ActualWidth, 160, 480) };
            bitmap.ImageFailed += (_, _) => { if (!ct.IsCancellationRequested) ShowState(Photo is { IsVideo: true } ? VideoGlyph : BrokenGlyph); };
            bitmap.UriSource = new Uri(path);
            _image.Image.Source = bitmap;
            if (!ready && Settings.AnimationsEnabled) FadeIn();
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Log.Write(e);
        }
    }

    private void FadeIn()
    {
        var fade = new DoubleAnimation { From = 0, To = 1, Duration = TimeSpan.FromMilliseconds(160) };
        Storyboard.SetTarget(fade, _image);
        Storyboard.SetTargetProperty(fade, "Opacity");
        var story = new Storyboard();
        story.Children.Add(fade);
        story.Begin();
    }

    private void ShowState(string glyph)
    {
        _state.Glyph = glyph;
        _state.Visibility = Visibility.Visible;
    }
}

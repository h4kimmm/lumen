using Lumen.App.Services;
using Lumen.Core.Data;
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
    private const string HeartGlyph = "\uEB52", CloudGlyph = "\uE753", BrokenGlyph = "\uE91B";
    private static readonly UISettings Settings = new();

    private readonly Image _image = new() { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly FontIcon _heart = Icon(HeartGlyph, 15, HorizontalAlignment.Left);
    private readonly FontIcon _state = Icon(BrokenGlyph, 22, HorizontalAlignment.Center);
    private readonly Grid _selection = new() { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    private CancellationTokenSource? _loading;
    private string? _shown;

    public PhotoItem? Photo { get; private set; }
    public int Index { get; private set; }

    public PhotoCell()
    {
        IsTabStop = false;
        _heart.VerticalAlignment = VerticalAlignment.Bottom;
        _heart.Margin = new Thickness(10, 0, 0, 9);
        _heart.Foreground = new SolidColorBrush(Microsoft.UI.Colors.White);
        _selection.Children.Add(new Border { Style = Styled("SelectionOuter") });
        _selection.Children.Add(new Border { Style = Styled("SelectionInner"), Margin = new Thickness(3) });
        var root = new Grid();
        root.Children.Add(new Border { Style = Styled("PhotoPlaceholder") });
        root.Children.Add(_state);
        root.Children.Add(_image);
        root.Children.Add(_heart);
        root.Children.Add(_selection);
        // L'immagine riempie la cella e può sporgere: il ritaglio segue le dimensioni.
        root.SizeChanged += (_, e) => root.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
        Content = root;
    }

    private static Style Styled(string key) => (Style)Application.Current.Resources[key];

    private static FontIcon Icon(string glyph, double size, HorizontalAlignment alignment) =>
        new() { Glyph = glyph, FontSize = size, HorizontalAlignment = alignment, Visibility = Visibility.Collapsed, IsHitTestVisible = false };

    public void Show(PhotoItem photo, int index, bool selected, ThumbnailStore thumbnails, string sourcePath)
    {
        var sameImage = Photo is not null && Photo.Id == photo.Id && _shown == photo.Fingerprint && _shown is not null;
        Photo = photo;
        Index = index;
        _heart.Visibility = photo.IsFavorite ? Visibility.Visible : Visibility.Collapsed;
        SetSelected(selected);
        AutomationProperties.SetName(this, $"{Path.GetFileName(photo.RelativePath)}, {Texts.Day(DateOnly.FromDateTime(photo.TakenAt))} {Texts.Month(DateOnly.FromDateTime(photo.TakenAt))}");
        if (sameImage) return;

        Release();
        Photo = photo;
        if (photo.Fingerprint is null)
        {
            ShowState(CloudGlyph);
            return;
        }
        _shown = photo.Fingerprint;
        _loading = new CancellationTokenSource();
        _ = LoadAsync(photo.Fingerprint, thumbnails, sourcePath, _loading.Token);
    }

    public void SetSelected(bool selected) => _selection.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Libera l'immagine quando la cella esce dallo schermo.</summary>
    public void Release()
    {
        _loading?.Cancel();
        _loading?.Dispose();
        _loading = null;
        _image.Source = null;
        _state.Visibility = Visibility.Collapsed;
        _shown = null;
        Photo = null;
    }

    private async Task LoadAsync(string fingerprint, ThumbnailStore thumbnails, string sourcePath, CancellationToken ct)
    {
        try
        {
            var ready = File.Exists(thumbnails.PathFor(fingerprint));
            var path = await thumbnails.GetAsync(fingerprint, sourcePath, ct);
            if (ct.IsCancellationRequested) return;
            if (path is null)
            {
                ShowState(BrokenGlyph);
                return;
            }
            var bitmap = new BitmapImage { DecodePixelType = DecodePixelType.Logical, DecodePixelHeight = (int)Math.Clamp(ActualHeight, 160, 480) };
            bitmap.ImageFailed += (_, _) => { if (!ct.IsCancellationRequested) ShowState(BrokenGlyph); };
            bitmap.UriSource = new Uri(path);
            _image.Source = bitmap;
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

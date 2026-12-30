using Lumen.App.Services;
using Lumen.Core.Data;
using Lumen.Core.Thumbnails;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Lumen.App.Controls;

/// <summary>Il pannello a destra con i dati della foto selezionata.</summary>
public sealed partial class InspectorView : UserControl
{
    public const double PanelWidth = 300;
    private const double PreviewWidth = PanelWidth - 41, PreviewHeight = 190;

    private readonly TurnedImage _preview = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly StackPanel _sections = new() { Spacing = 20, Padding = new Thickness(20) };
    private CancellationTokenSource? _loading;
    private PhotoItem? _photo;
    private string? _path;

    /// <summary>Accanto alla foto aperta l'anteprima sarebbe un doppione.</summary>
    public bool HasPreview { get; set; } = true;

    public InspectorView()
    {
        Width = PanelWidth;
        IsTabStop = false;
        Content = new Border
        {
            Style = (Style)Application.Current.Resources["InspectorPanel"],
            Child = new ScrollViewer { Content = _sections, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
        };
        AutomationProperties.SetName(this, Texts.Get("InspectorName"));
        AutomationProperties.SetName(_preview.Image, Texts.Get("InspectorPreview"));
    }

    public async void Show(PhotoItem? photo, string? path, ThumbnailStore? thumbnails)
    {
        if (photo == _photo && path == _path) return;
        var samePicture = photo?.Fingerprint is not null && photo.Fingerprint == _photo?.Fingerprint && _preview.Image.Source is not null;
        (_photo, _path) = (photo, path);
        _loading?.Cancel();
        _loading?.Dispose();
        _loading = null;
        if (!samePicture) _preview.Image.Source = null;
        _sections.Children.Clear();
        if (photo is null || path is null || thumbnails is null) return;

        var loading = _loading = new CancellationTokenSource();
        var ct = loading.Token;
        var info = new InfoSection(Texts.Get("InspectorInfo"));
        if (HasPreview)
        {
            var ratio = photo.Width > 0 && photo.Height > 0 ? (double)photo.Width / photo.Height : 4 / 3.0;
            _preview.Width = Math.Min(PreviewWidth, PreviewHeight * ratio);
            _preview.Height = _preview.Width / ratio;
            _preview.Turn = photo.Rotation;
            _sections.Children.Add(_preview);
        }
        _sections.Children.Add(info);
        info.Add(Texts.Get("InfoName"), Path.GetFileName(photo.RelativePath));
        info.Add(Texts.Get("InfoFormat"), Format(photo.RelativePath));
        if (photo.Width > 0) info.Add(Texts.Get("InfoResolution"), $"{photo.Width} × {photo.Height}");
        if (!photo.IsOutside) info.Add(Texts.Get("InfoTaken"), Texts.Moment(photo.TakenAt));
        try
        {
            // La dimensione si legge dal disco, che può essere lento o scollegato: il resto è già visibile.
            var size = await Task.Run(() => new FileInfo(path) is { Exists: true } file ? file.Length : (long?)null, ct);
            if (ct.IsCancellationRequested) return;
            if (size is { } bytes) info.Add(Texts.Get("InfoSize"), Texts.FileSize(bytes));
            if (!HasPreview || samePicture || photo.Fingerprint is null) return;
            var thumbnail = await thumbnails.GetAsync(photo.Fingerprint, path, ct);
            if (!ct.IsCancellationRequested && thumbnail is not null) _preview.Image.Source = new BitmapImage(new Uri(thumbnail));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Write(e); }
    }

    private static string Format(string path) => Path.GetExtension(path).TrimStart('.').ToUpperInvariant() switch
    {
        "JPG" or "JPEG" => "JPEG",
        "WEBP" => "WebP",
        "HEIF" or "HEIC" => "HEIC",
        var other => other,
    };

    /// <summary>Un titolo e le sue righe "etichetta, valore".</summary>
    private sealed partial class InfoSection : StackPanel
    {
        public InfoSection(string title)
        {
            Spacing = 6;
            var heading = new TextBlock { Text = title, Style = Styled("DayText"), Margin = new Thickness(0, 0, 0, 4) };
            AutomationProperties.SetHeadingLevel(heading, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
            Children.Add(heading);
        }

        public void Add(string label, string value)
        {
            var row = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new() { Width = GridLength.Auto }, new() } };
            row.Children.Add(new TextBlock { Text = label, Style = Styled("QuietText") });
            var text = new TextBlock { Text = value, Style = Styled("BodyText"), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Right };
            ToolTipService.SetToolTip(text, value);
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            Children.Add(row);
        }

        private static Style Styled(string key) => (Style)Application.Current.Resources[key];
    }
}

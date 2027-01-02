using Lumen.App.Services;
using Lumen.Core.Data;
using Lumen.Core.Exporting;
using Lumen.Core.Imaging;
using Lumen.Core.Scanning;
using Lumen.Core.Thumbnails;
using Lumen.Core.Writing;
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
    private FileDetails _changed = new();
    private LibraryDatabase? _library;
    private readonly FlowPanel _tags = new();
    private readonly StackPanel _tagSection = new() { Spacing = 10 };
    private readonly Button _addTag = new() { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Padding = new Thickness(0), Content = new FontIcon { Glyph = "\uE710", FontSize = 11 } };

    /// <summary>Il pulsante + accanto ai tag, con l'elemento a cui agganciare il menu.</summary>
    public event Action<PhotoItem, FrameworkElement>? TagsRequested;
    /// <summary>Cambiare i dati della foto, partendo da quelli che si vedono.</summary>
    public event Action<PhotoItem, PhotoDetails>? EditRequested;
    public event Action<PhotoItem>? WriteRequested;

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
        var heading = Heading(Texts.Get("Tags"));
        _tagSection.Children.Add(heading);
        _tagSection.Children.Add(_tags);
        AutomationProperties.SetName(_addTag, Texts.Get("ChangeTags"));
        ToolTipService.SetToolTip(_addTag, Texts.Get("ChangeTags"));
        _addTag.Click += (_, _) => { if (_photo is { } p) TagsRequested?.Invoke(p, _addTag); };
        AutomationProperties.SetName(this, Texts.Get("InspectorName"));
        AutomationProperties.SetName(_preview.Image, Texts.Get("InspectorPreview"));
    }

    public void Connect(LibraryDatabase library) => _library = library;

    public async void Show(PhotoItem? photo, string? path, ThumbnailStore? thumbnails)
    {
        var changed = photo is { IsOutside: false } && _library is not null ? _library.Details(photo.Id) : new();
        if (photo == _photo && path == _path && changed == _changed)
        {
            ShowTags();
            return;
        }
        var samePicture = photo?.Picture is not null && photo.Picture == _photo?.Picture && _preview.Image.Source is not null;
        (_photo, _path, _changed) = (photo, path, changed);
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
        info.Add(Texts.Get("InfoFormat"), Texts.PhotoFormat(photo.RelativePath));
        if (photo.Width > 0) info.Add(Texts.Get("InfoResolution"), $"{photo.Width} × {photo.Height}");
        if (photo.Duration is { } length) info.Add(Texts.Get("InfoLength"), Texts.Lasting(length));
        if (!photo.IsOutside) info.Add(Texts.Get(photo.IsVideo ? "InfoFilmed" : "InfoTaken"), Texts.Moment(photo.TakenAt));
        var texts = new StackPanel { Spacing = 6 };
        info.Children.Add(texts);
        var commands = new FlowPanel { Margin = new Thickness(0, 6, 0, 0) };
        var edit = new Button { Content = Texts.Get("ChangeDetails"), IsEnabled = false };
        var write = new Button { Content = Texts.Get("WriteToFile"), IsEnabled = false };
        ToolTipService.SetToolTip(write, Texts.Get("WriteHint"));
        commands.Children.Add(edit);
        // Nei video e nei file HEIC e RAW LUMEN non scrive.
        if (FileWriter.CanWrite(photo.RelativePath)) commands.Children.Add(write);
        if (!photo.IsOutside) info.Children.Add(commands);
        var shot = new InfoSection(Texts.Get("Shot")) { Visibility = Visibility.Collapsed };
        _sections.Children.Add(shot);
        if (!photo.IsOutside) _sections.Children.Add(_tagSection);
        ShowTags();
        if (photo.Copies > 1 && _library is not null)
        {
            var copies = new InfoSection(Texts.Format("Copies", Texts.Number(photo.Copies)));
            foreach (var file in _library.Copies(photo.Id)) copies.Add(file.FullPath);
            _sections.Children.Add(copies);
        }
        try
        {
            // La dimensione si legge dal disco, che può essere lento o scollegato: il resto è già visibile.
            var size = await Task.Run(() => new FileInfo(path) is { Exists: true } file ? file.Length : (long?)null, ct);
            if (ct.IsCancellationRequested) return;
            if (size is { } bytes) info.Add(Texts.Get("InfoSize"), Texts.FileSize(bytes), before: texts);
            // Leggere una foto che sta solo nel cloud la scaricherebbe.
            var (details, inFile) = photo.IsCloudOnly || size is null ? (null, new PhotoDetails(photo.TakenAt)) : await Task.Run(() =>
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (photo.IsVideo)
                {
                    var video = VideoFile.Read(file);
                    return (new ShotDetails(ShotDetails.Name(video.Make, video.Model), null, null, null, null, null), new PhotoDetails(photo.TakenAt, Latitude: video.Latitude, Longitude: video.Longitude));
                }
                var shotDetails = ShotDetails.Read(file, PhotoFormats.IsRaw(path));
                file.Position = 0;
                return (shotDetails, DetailsReader.Read(file, photo.TakenAt));
            }, ct);
            if (ct.IsCancellationRequested) return;
            var shown = inFile.With(changed);
            if (shown is { Latitude: { } latitude, Longitude: { } longitude }) InfoSection.Row(texts, Texts.Get("PlaceShort"), Coordinates.Format(latitude, longitude));
            if (shown.Author is { } author) InfoSection.Row(texts, Texts.Get("AuthorLabel"), author);
            if (shown.Description is { } description) texts.Children.Add(new TextBlock { Text = description, Style = Styled("BodyText"), FontSize = 13, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Margin = new Thickness(0, 4, 0, 0) });
            edit.Click += (_, _) => EditRequested?.Invoke(photo, shown);
            write.Click += (_, _) => WriteRequested?.Invoke(photo);
            edit.IsEnabled = true;
            write.IsEnabled = size is not null && !photo.IsCloudOnly;
            if (details is { IsEmpty: false })
            {
                if (details.Camera is { } camera) shot.Add(Texts.Get("Camera"), camera);
                if (details.Lens is { } lens) shot.Add(Texts.Get("Lens"), lens);
                if (details.FocalLength is { } focal) shot.Add(Texts.Get("Focal"), Texts.Decimal(focal) + " mm");
                if (details.Aperture is { } aperture) shot.Add(Texts.Get("Aperture"), "f/" + Texts.Decimal(aperture));
                if (details.Exposure is { } exposure) shot.Add(Texts.Get("Exposure"), Texts.Exposure(exposure));
                if (details.Iso is { } iso) shot.Add("ISO", Texts.Number(iso));
                shot.Visibility = Visibility.Visible;
            }
            if (!HasPreview || samePicture || photo.Picture is null) return;
            var thumbnail = await thumbnails.GetAsync(photo.Picture, path, photo.Edit, ct);
            if (!ct.IsCancellationRequested && thumbnail is not null) _preview.Image.Source = new BitmapImage(new Uri(thumbnail));
        }
        catch (OperationCanceledException) { }
        // Un file occupato da un altro programma: i dati di scatto mancano e basta.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        catch (Exception e) { Log.Write(e); }
    }

    private void ShowTags()
    {
        if (_library is null || _photo is not { IsOutside: false } photo) return;
        _tags.Children.Clear();
        foreach (var name in _library.TagNames(photo.Id))
            _tags.Children.Add(new Border { Style = Styled("Chip"), Child = new TextBlock { Text = name, Style = Styled("BodyText"), FontSize = 13 } });
        _tags.Children.Add(_addTag);
    }

    private static TextBlock Heading(string title)
    {
        var heading = new TextBlock { Text = title, Style = Styled("DayText"), Margin = new Thickness(0, 0, 0, 4) };
        AutomationProperties.SetHeadingLevel(heading, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        return heading;
    }

    private static Style Styled(string key) => (Style)Application.Current.Resources[key];

    /// <summary>Un titolo e le sue righe "etichetta, valore".</summary>
    private sealed partial class InfoSection : StackPanel
    {
        public InfoSection(string title)
        {
            Spacing = 6;
            Children.Add(Heading(title));
        }

        public void Add(string text)
        {
            var line = new TextBlock { Text = text, Style = Styled("QuietText"), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
            Children.Add(line);
        }

        public void Add(string label, string value, UIElement? before = null) => Row(this, label, value, before is null ? null : Children.IndexOf(before));

        public static void Row(Panel to, string label, string value, int? at = null)
        {
            var row = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new() { Width = GridLength.Auto }, new() } };
            row.Children.Add(new TextBlock { Text = label, Style = Styled("QuietText") });
            var text = new TextBlock { Text = value, Style = Styled("BodyText"), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Right, TextAlignment = TextAlignment.Right };
            // Con il testo grande un valore tagliato non si leggerebbe più: va a capo.
            if (TextScale.IsLarge) text.TextWrapping = TextWrapping.Wrap;
            ToolTipService.SetToolTip(text, value);
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            to.Children.Insert(at ?? to.Children.Count, row);
        }
    }
}

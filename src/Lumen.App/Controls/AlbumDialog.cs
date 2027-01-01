using System.Globalization;
using Lumen.App.Services;
using Lumen.Core.Data;
using Lumen.Core.Thumbnails;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Lumen.App.Controls;

/// <summary>Crea o cambia un album: a mano, oppure intelligente con le sue regole e l'anteprima di ciò che trovano.</summary>
public sealed class AlbumDialog
{
    private const int PreviewCount = 6;
    private static readonly RuleKind[] Kinds = { RuleKind.Tag, RuleKind.Date, RuleKind.Folder, RuleKind.Shape, RuleKind.Favorite, RuleKind.Color, RuleKind.Format };

    private readonly ContentDialog _dialog;
    private readonly TextBox _name = new() { MaxLength = 100, Header = Texts.Get("AlbumName") };
    private readonly RadioButtons _type = new() { MaxColumns = 2 };
    private readonly ComboBox _all = new();
    private readonly StackPanel _smart = new() { Spacing = 8 }, _rows = new() { Spacing = 8 }, _preview = new() { Orientation = Orientation.Horizontal, Spacing = 8, Height = 80 };
    private readonly TextBlock _hint = new() { Style = (Style)Application.Current.Resources["QuietText"], TextWrapping = TextWrapping.Wrap };
    private readonly List<RuleRow> _rules = new();
    private readonly LibraryService _library;
    private readonly SidebarData _data;
    private readonly IReadOnlyDictionary<RuleKind, IReadOnlyList<Choice>> _choices;
    private int _asked;

    private sealed record Choice(string Text, string Value);
    private sealed record RuleRow(Grid View, ComboBox Kind, ComboBox Value);

    /// <param name="album">L'album intelligente da cambiare, o null per uno nuovo.</param>
    /// <param name="handOnly">Quando si parte da foto già scelte, che un album intelligente non può accogliere.</param>
    public AlbumDialog(XamlRoot root, LibraryService library, SidebarData data, IEnumerable<DateTime> dates, Album? album, bool handOnly)
    {
        (_library, _data) = (library, data);
        _choices = Choices(data, dates, library.Analysis.IsAvailable);
        _dialog = new ContentDialog
        {
            XamlRoot = root, Title = Texts.Get(album is null ? "NewAlbum" : "EditAlbum"), DefaultButton = ContentDialogButton.Primary,
            PrimaryButtonText = Texts.Get(album is null ? "Create" : "Save"), CloseButtonText = Texts.Get("Cancel"), IsPrimaryButtonEnabled = album is not null,
        };
        _dialog.Resources["ContentDialogMaxWidth"] = 720.0;

        _name.Text = album?.Name ?? "";
        _name.SelectAll();
        _name.TextChanged += (_, _) => Check();
        _type.Items.Add(Texts.Get("ByHand"));
        _type.Items.Add(Texts.Get("Smart"));
        _type.SelectedIndex = album?.Rules is null ? 0 : 1;
        AutomationProperties.SetName(_type, Texts.Get("AlbumType"));
        _type.SelectionChanged += (_, _) => ShowType();
        _type.Visibility = handOnly || album is not null ? Visibility.Collapsed : Visibility.Visible;

        _all.Items.Add(Texts.Get("AllRules"));
        _all.Items.Add(Texts.Get("AnyRule"));
        _all.SelectedIndex = album?.Rules is { All: false } ? 1 : 0;
        AutomationProperties.SetName(_all, Texts.Get("HowManyRules"));
        _all.SelectionChanged += (_, _) => Preview();
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        line.Children.Add(new TextBlock { Text = Texts.Get("PhotosMatching"), VerticalAlignment = VerticalAlignment.Center });
        line.Children.Add(_all);
        var add = new HyperlinkButton { Content = Texts.Get("AddRule"), Padding = new Thickness(0, 6, 0, 6) };
        add.Click += (_, _) => { AddRule(new(Free(), "")); Preview(); };
        foreach (var element in new UIElement[] { line, _rows, add, _hint, _preview }) _smart.Children.Add(element);
        foreach (var rule in album?.Rules?.Rules ?? new[] { new AlbumRule(Free(), "") }) AddRule(rule);

        var content = new StackPanel { Spacing = 16, Width = 600 };
        foreach (var element in new UIElement[] { _name, _type, _smart }) content.Children.Add(element);
        _dialog.Content = new ScrollViewer { Content = content };
        ShowType();
    }

    /// <returns>Null se si annulla. Le regole sono null per un album a mano.</returns>
    public async Task<(string Name, AlbumRules? Rules)?> AskAsync() =>
        await _dialog.ShowAsync() == ContentDialogResult.Primary ? (_name.Text.Trim(), IsSmart ? Rules : null) : null;

    private bool IsSmart => _type.SelectedIndex == 1;

    private AlbumRules Rules => new(_all.SelectedIndex == 0, _rules.Where(r => r.Value.SelectedItem is ComboBoxItem || KindOf(r) == RuleKind.Favorite)
        .Select(r => new AlbumRule(KindOf(r), (r.Value.SelectedItem as ComboBoxItem)?.Tag as string ?? "")).ToList());

    private static RuleKind KindOf(RuleRow row) => (RuleKind)((ComboBoxItem)row.Kind.SelectedItem).Tag;

    /// <summary>Il primo criterio che ha qualcosa da proporre: senza tag non si parte dai tag.</summary>
    private RuleKind Free() => Kinds.First(k => k == RuleKind.Favorite || _choices[k].Count > 0);

    private void ShowType()
    {
        _smart.Visibility = IsSmart ? Visibility.Visible : Visibility.Collapsed;
        Check();
        Preview();
    }

    private void Check() => _dialog.IsPrimaryButtonEnabled = _name.Text.Trim().Length > 0 && (!IsSmart || Rules.Rules.Count > 0);

    private void AddRule(AlbumRule rule)
    {
        var kind = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var k in Kinds.Where(k => k == RuleKind.Favorite || k == rule.Kind || _choices[k].Count > 0))
        {
            kind.Items.Add(new ComboBoxItem { Content = Texts.Get("Rule" + k), Tag = k });
            if (k == rule.Kind) kind.SelectedIndex = kind.Items.Count - 1;
        }
        AutomationProperties.SetName(kind, Texts.Get("RuleKind"));
        var value = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 320 };
        AutomationProperties.SetName(value, Texts.Get("RuleValue"));
        var remove = new Button { Style = (Style)Application.Current.Resources["SidebarButton"], Width = 32, Height = 32, Content = new FontIcon { Glyph = "\uE711", FontSize = 12 } };
        AutomationProperties.SetName(remove, Texts.Get("RemoveRule"));
        ToolTipService.SetToolTip(remove, Texts.Get("RemoveRule"));

        var view = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new() { Width = new GridLength(200) }, new(), new() { Width = GridLength.Auto } } };
        Grid.SetColumn(value, 1);
        Grid.SetColumn(remove, 2);
        view.Children.Add(kind); view.Children.Add(value); view.Children.Add(remove);
        var row = new RuleRow(view, kind, value);
        Fill(row, rule.Value);
        kind.SelectionChanged += (_, _) => { Fill(row, ""); Preview(); };
        value.SelectionChanged += (_, _) => Preview();
        remove.Click += (_, _) => { _rules.Remove(row); _rows.Children.Remove(view); Preview(); };
        _rules.Add(row);
        _rows.Children.Add(view);
    }

    private void Fill(RuleRow row, string selected)
    {
        row.Value.Items.Clear();
        var kind = KindOf(row);
        row.Value.Visibility = kind == RuleKind.Favorite ? Visibility.Collapsed : Visibility.Visible;
        if (kind == RuleKind.Favorite) return;
        foreach (var choice in _choices[kind])
        {
            row.Value.Items.Add(new ComboBoxItem { Content = choice.Text, Tag = choice.Value });
            if (choice.Value == selected) row.Value.SelectedIndex = row.Value.Items.Count - 1;
        }
        // Una regola senza valore non troverebbe nulla: si parte dal primo.
        if (row.Value.SelectedIndex < 0 && row.Value.Items.Count > 0 && selected.Length == 0) row.Value.SelectedIndex = 0;
    }

    private async void Preview()
    {
        Check();
        if (!IsSmart) return;
        var mine = ++_asked;
        try
        {
            var photos = await _library.LoadAsync(new(Rules: Rules));
            if (mine != _asked) return;
            _hint.Text = Texts.Format("SmartHint", Texts.Photos(photos));
            _preview.Children.Clear();
            foreach (var photo in photos.Where(p => p.Picture is not null).Take(PreviewCount))
            {
                if (_library.Thumbnails.PathFor(photo.Picture!) is not { } path || !File.Exists(path)) continue;
                var image = new TurnedImage { Turn = photo.Rotation };
                image.Image.Source = new BitmapImage(new Uri(path)) { DecodePixelType = DecodePixelType.Logical, DecodePixelHeight = 120 };
                _preview.Children.Add(new Grid { Width = 92, Height = 80, CornerRadius = new CornerRadius(6), Children = { image } });
            }
        }
        catch (Exception e) { Log.Write(e); }
    }

    private static Dictionary<RuleKind, IReadOnlyList<Choice>> Choices(SidebarData data, IEnumerable<DateTime> dates, bool colors)
    {
        var months = dates.Select(d => new DateOnly(d.Year, d.Month, 1)).Distinct().OrderDescending().ToList();
        var when = new List<Choice>();
        foreach (var year in months.GroupBy(m => m.Year))
        {
            when.Add(new(year.Key.ToString(CultureInfo.InvariantCulture), year.Key.ToString("0000", CultureInfo.InvariantCulture)));
            when.AddRange(year.Select(m => new Choice(Texts.Month(m), m.ToString("yyyy-MM", CultureInfo.InvariantCulture))));
        }
        var folders = new List<Choice>();
        foreach (var folder in data.Folders) Add(folder, "");
        return new()
        {
            [RuleKind.Tag] = data.Tags.Select(t => new Choice(t.Name, t.Id.ToString(CultureInfo.InvariantCulture))).ToList(),
            [RuleKind.Date] = when,
            [RuleKind.Folder] = folders,
            [RuleKind.Shape] = new Choice[] { new(Texts.Get("Landscape"), "landscape"), new(Texts.Get("Portrait"), "portrait"), new(Texts.Get("Square"), "square") },
            [RuleKind.Color] = colors ? Enum.GetNames<Lumen.Core.Vision.NamedColor>().Select(c => new Choice(Texts.Get("Color" + c), c)).ToList() : new List<Choice>(),
            [RuleKind.Format] = new Choice[] { new("JPEG", "jpeg"), new("PNG", "png"), new("WebP", "webp"), new("HEIC", "heic"), new("RAW", "raw"), new(Texts.Get("Video"), "video") },
        };

        void Add(FolderNode node, string parent)
        {
            var name = parent + node.Name;
            folders.Add(new(name, $"{node.FolderId.ToString(CultureInfo.InvariantCulture)}|{node.SubPath}"));
            foreach (var child in node.Children) Add(child, name + " › ");
        }
    }
}

using Lumen.App.Services;
using Lumen.Core.Importing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Markup;

namespace Lumen.App.Controls;

/// <summary>Sceglie cosa importare, se copiare o spostare, e dove. Le foto già in LUMEN partono escluse.</summary>
public sealed class ImportDialog
{
    private const double Tile = 122;

    private readonly ContentDialog _dialog;
    private readonly LibraryService _library;
    private readonly Func<Task<string?>> _pickFolder;
    private readonly GridView _grid = new() { SelectionMode = ListViewSelectionMode.Multiple, IsMultiSelectCheckBoxEnabled = true, Height = 330 };
    private readonly TextBlock _from = new() { Style = Styled("QuietText") }, _summary = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _empty = new() { Style = Styled("QuietText"), TextWrapping = TextWrapping.Wrap, MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _note = new() { Style = Styled("QuietText"), TextWrapping = TextWrapping.Wrap, MinHeight = 36 }, _status = new() { Style = Styled("QuietText") };
    private readonly HyperlinkButton _all = new() { Padding = new Thickness(0, 4, 0, 4) };
    private readonly Button _source = new(), _target = new();
    private readonly RadioButtons _mode = new() { MaxColumns = 2 };
    private readonly ProgressBar _bar = new() { Visibility = Visibility.Collapsed };
    private readonly string _pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

    private IReadOnlyList<ImportSource> _sources = [];
    private ImportSource? _current;
    private IReadOnlyList<ImportItem> _items = [];
    private string? _folder;
    private CancellationTokenSource _reading = new();
    private CancellationTokenSource? _importing;

    public ImportOutcome? Outcome { get; private set; }
    public bool Moved { get; private set; }

    /// <summary>Le cartelle da seguire: per le foto divise per mese basta quella dell'anno.</summary>
    public IEnumerable<string> Followed => _folder is not null ? new[] { _folder } : Outcome!.Directories.Select(d => Path.GetDirectoryName(d)!).Distinct(StringComparer.OrdinalIgnoreCase);

    public ImportDialog(XamlRoot root, LibraryService library, Func<Task<string?>> pickFolder)
    {
        (_library, _pickFolder) = (library, pickFolder);
        _dialog = new ContentDialog { XamlRoot = root, Title = Texts.Get("ImportTitle"), CloseButtonText = Texts.Get("Cancel"), DefaultButton = ContentDialogButton.Primary, IsPrimaryButtonEnabled = false };
        _dialog.Resources["ContentDialogMaxWidth"] = 860.0;
        _dialog.PrimaryButtonClick += (_, e) => { e.Cancel = true; Import(); };
        // Annullare durante l'importazione la ferma dopo la foto in corso; la finestra si chiude quando è davvero ferma.
        _dialog.CloseButtonClick += (_, e) => { if (_importing is { } running) { e.Cancel = true; running.Cancel(); } };
        _dialog.Closing += (_, e) => { if (_importing is not null) e.Cancel = true; };

        _grid.ItemTemplate = (DataTemplate)XamlReader.Load($"""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid Width="{Tile}" Height="{Tile}" CornerRadius="6" Background="{"{ThemeResource PlaceholderBrush}"}">
                    <Image Stretch="UniformToFill" HorizontalAlignment="Center" VerticalAlignment="Center" />
                    <Border Background="#D91D1F22" CornerRadius="5" Padding="7,2,7,3" Margin="6" HorizontalAlignment="Left" VerticalAlignment="Bottom" Visibility="Collapsed">
                        <TextBlock FontSize="12" Foreground="White" />
                    </Border>
                </Grid>
            </DataTemplate>
            """);
        _grid.ContainerContentChanging += OnTile;
        _grid.SelectionChanged += (_, _) => Count();
        AutomationProperties.SetName(_grid, Texts.Get("ImportPhotos"));
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_empty, AutomationLiveSetting.Polite);

        _mode.Items.Add(Texts.Get("CopyMode"));
        _mode.Items.Add(Texts.Get("MoveMode"));
        _mode.SelectedIndex = 0;
        AutomationProperties.SetName(_mode, Texts.Get("ImportMode"));
        _mode.SelectionChanged += (_, _) => ShowNote();
        _all.Click += (_, _) => { if (ChosenCount == _items.Count) SelectNew(); else _grid.SelectAll(); };
        _target.Click += async (_, _) =>
        {
            if (await _pickFolder() is not { } picked) return;
            _folder = picked;
            ShowTarget();
        };
        _source.Content = Texts.Get("ChangeSource");

        var head = Line(_from, _source);
        var count = Line(_summary, _all);
        var photos = new Grid { Children = { _grid, _empty } };
        var where = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        foreach (var element in new UIElement[] { _mode, new TextBlock { Text = Texts.Get("InFolder"), Style = Styled("QuietText"), VerticalAlignment = VerticalAlignment.Center }, _target }) where.Children.Add(element);
        var content = new StackPanel { Width = 800, Spacing = 10 };
        foreach (var element in new UIElement[] { head, count, photos, where, _note, _bar, _status }) content.Children.Add(element);
        _dialog.Content = new ScrollViewer { Content = content };
        ShowNote();
    }

    public async Task ShowAsync(IReadOnlyList<ImportSource> sources)
    {
        _sources = sources;
        ShowSources();
        Open(sources.FirstOrDefault());
        await _dialog.ShowAsync();
        _reading.Cancel();
        foreach (var source in _sources) source.Dispose();
    }

    private void ShowSources()
    {
        var menu = new MenuFlyout();
        foreach (var source in _sources) Add(source.Name, () => { Open(source); return Task.CompletedTask; });
        if (_sources.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        Add(Texts.Get("ImportFolder"), async () =>
        {
            if (await _pickFolder() is { } picked) Open(new FolderSource(picked, picked));
        });
        _source.Flyout = menu;

        void Add(string text, Func<Task> action)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += async (_, _) => { try { await action(); } catch (Exception e) { Log.Write(e); } };
            menu.Items.Add(item);
        }
    }

    private async void Open(ImportSource? source)
    {
        _reading.Cancel();
        _reading = new();
        var ct = _reading.Token;
        _current = source;
        Fill(new List<ImportItem>());
        if (source is null)
        {
            _from.Text = "";
            _empty.Text = Texts.Get("NoSources");
            return;
        }
        _from.Text = Texts.Format("ImportFrom", source.Name);
        _empty.Text = Texts.Get("ReadingSource");
        try
        {
            var progress = new Progress<int>(n => { if (!ct.IsCancellationRequested && _items.Count == 0) _empty.Text = Texts.Format("ReadingCount", Texts.Number(n)); });
            var items = await source.ListAsync(_library, progress, ct);
            if (ct.IsCancellationRequested) return;
            Fill(items);
            _empty.Text = items.Count == 0 ? Texts.Get("SourceEmpty") : "";
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Log.Write(e);
            if (!ct.IsCancellationRequested) _empty.Text = Texts.Get("SourceUnreadable");
        }
    }

    private void Fill(IReadOnlyList<ImportItem> items)
    {
        _items = items;
        _grid.ItemsSource = items.Cast<object>().ToList();
        SelectNew();
        ShowTarget();
        Count();
    }

    private int ChosenCount => (int)_grid.SelectedRanges.Sum(r => r.Length);

    private void SelectNew()
    {
        if (_items.Count == 0) return;
        _grid.DeselectRange(new ItemIndexRange(0, (uint)_items.Count));
        for (var at = 0; at < _items.Count; at++)
        {
            if (_items[at].Known) continue;
            var first = at;
            while (at + 1 < _items.Count && !_items[at + 1].Known) at++;
            _grid.SelectRange(new ItemIndexRange(first, (uint)(at - first + 1)));
        }
    }

    private void Count()
    {
        var (chosen, known) = (ChosenCount, _items.Count(i => i.Known));
        _summary.Text = _items.Count == 0 ? "" : Texts.Format("ImportSummary", Texts.Number(chosen), Texts.Number(_items.Count), Texts.Number(known));
        _all.Visibility = _items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _all.Content = Texts.Get(chosen < _items.Count ? "SelectAll" : known > 0 ? "SelectNew" : "SelectAll");
        _dialog.PrimaryButtonText = chosen == 0 ? Texts.Get("ImportAction") : Texts.Format("ImportCount", Texts.Photos(_grid.SelectedRanges.SelectMany(r => Enumerable.Range(r.FirstIndex, (int)r.Length)).Select(i => _items[i].Name)));
        _dialog.IsPrimaryButtonEnabled = chosen > 0 && _importing is null;
    }

    /// <summary>Senza una scelta, le foto vanno in Immagini divise per anno e mese; nella cartella scelta vanno tutte insieme.</summary>
    private string DirectoryOf(ImportItem item) => _folder ?? Path.Combine(_pictures, item.TakenAt.Year.ToString(), Texts.MonthName(item.TakenAt));

    private void ShowTarget()
    {
        var months = _items.Select(DirectoryOf).Distinct().Take(2).ToList();
        _target.Content = _folder ?? (months.Count == 1 ? Path.Combine(Texts.Get("Pictures"), Path.GetRelativePath(_pictures, months[0])) : Texts.Get("ByMonth"));
        AutomationProperties.SetName(_target, Texts.Format("ImportTarget", _target.Content));
    }

    private void ShowNote() => _note.Text = Texts.Get(_mode.SelectedIndex == 0 ? "CopyNote" : "MoveNote");

    private async void OnTile(ListViewBase sender, ContainerContentChangingEventArgs e)
    {
        var tile = (Grid)e.ItemContainer.ContentTemplateRoot;
        var (image, badge) = ((Image)tile.Children[0], (Border)tile.Children[1]);
        image.Source = null;
        if (e.InRecycleQueue || e.Item is not ImportItem item || _current is not { } source) { tile.Tag = null; return; }
        tile.Tag = item;
        badge.Visibility = item.Known ? Visibility.Visible : Visibility.Collapsed;
        ((TextBlock)badge.Child).Text = Texts.Get("AlreadyHere");
        AutomationProperties.SetName(e.ItemContainer, item.Known ? $"{item.Name}, {Texts.Get("AlreadyHere")}" : item.Name);
        ToolTipService.SetToolTip(e.ItemContainer, item.Name);
        try
        {
            var picture = await source.PictureAsync(item, _library, _reading.Token);
            if (ReferenceEquals(tile.Tag, item)) image.Source = picture;
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { Log.Write(error); }
    }

    private async void Import()
    {
        if (_current is not { } source) return;
        var chosen = _grid.SelectedRanges.SelectMany(r => Enumerable.Range(r.FirstIndex, (int)r.Length)).Order().Select(i => _items[i]).ToList();
        if (chosen.Count == 0) return;
        _importing = new();
        Moved = _mode.SelectedIndex == 1;
        _grid.IsEnabled = _mode.IsEnabled = _source.IsEnabled = _target.IsEnabled = _all.IsEnabled = _dialog.IsPrimaryButtonEnabled = false;
        _bar.Maximum = chosen.Count;
        _bar.Visibility = Visibility.Visible;
        Show(0);
        try
        {
            Outcome = await source.ImportAsync(chosen, DirectoryOf, Moved, new Progress<int>(Show), _importing.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Log.Write(e);
            Outcome = new ImportOutcome(0, 0, chosen.Count, new HashSet<string>());
        }
        _importing = null;
        _dialog.Hide();

        void Show(int done)
        {
            _bar.Value = done;
            _status.Text = Texts.Format("ImportProgress", Texts.Number(done), Texts.Number(chosen.Count));
        }
    }

    private static Grid Line(FrameworkElement left, FrameworkElement right)
    {
        var line = new Grid { ColumnDefinitions = { new(), new() { Width = GridLength.Auto } } };
        left.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(right, 1);
        line.Children.Add(left);
        line.Children.Add(right);
        return line;
    }

    private static Style Styled(string key) => (Style)Application.Current.Resources[key];
}

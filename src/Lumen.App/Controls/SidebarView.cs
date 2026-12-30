using Lumen.App.Services;
using Lumen.Core.Data;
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

/// <summary>La barra laterale: foto, album e cartelle. Tab la attraversa in un passo, le frecce scorrono le voci.</summary>
public sealed partial class SidebarView : UserControl
{
    private const string PhotosGlyph = "\uE8B9", HeartGlyph = "\uEB51", ClockGlyph = "\uE823", AlbumGlyph = "\uE93C",
        FolderGlyph = "\uE8B7", OfflineGlyph = "\uE8CD", AddGlyph = "\uE710";

    private sealed record Entry(string? Heading, Destination? Destination, string Glyph, string Name, int Count,
        int Level = 0, bool? Expanded = null, bool Offline = false, string? ToolTip = null, string? Cover = null, int CoverRotation = 0, bool TakesPhotos = false);

    private readonly StackPanel _list = new() { Padding = new Thickness(12, 2, 12, 12), TabFocusNavigation = KeyboardNavigationMode.Once, XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled };
    private readonly Dictionary<Destination, SidebarRow> _rows = [];
    private readonly Dictionary<Destination, SidebarRow> _fixed = [];
    private readonly HashSet<Destination> _expanded = [];
    private readonly HashSet<long> _seenFolders = [];
    private SidebarData? _data;
    private ThumbnailStore? _thumbnails;
    private Destination? _active;
    private List<Entry> _shown = [];

    public event Action<Destination>? Navigate;
    public event Action? AddAlbum, AddFolder;
    public event Action<Album>? RenameAlbum, DeleteAlbum;
    public event Action<LibraryFolder>? RemoveFolder;
    /// <summary>Foto trascinate su un album.</summary>
    public event Action<long, long[]>? PhotosDropped;

    public SidebarView()
    {
        IsTabStop = false;
        // Cestino e Impostazioni restano in vista anche con molti album.
        foreach (var (place, glyph, name) in new[] { (Place.Bin, "\uE74D", "Bin"), (Place.Settings, "\uE713", "Settings") })
        {
            var destination = new Destination(place);
            var row = _fixed[destination] = new SidebarRow(glyph, Texts.Get(name), 0, null);
            AutomationProperties.SetName(row, Texts.Get(name));
            row.Click += (_, _) => Navigate?.Invoke(destination);
        }
        var foot = new StackPanel { Padding = new Thickness(12, 8, 12, 8), TabFocusNavigation = KeyboardNavigationMode.Once, XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled };
        foreach (var row in _fixed.Values) foot.Children.Add(row);
        var line = new Border { Style = Styled("FootLine"), Child = foot };
        Grid.SetRow(line, 1);
        Content = new Grid
        {
            RowDefinitions = { new(), new() { Height = GridLength.Auto } },
            Children = { new ScrollViewer { Content = _list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, line },
        };
        AutomationProperties.SetName(this, Texts.Get("Library"));
    }

    public void Show(SidebarData data, ThumbnailStore thumbnails)
    {
        _data = data;
        _thumbnails = thumbnails;
        // Le cartelle aggiunte si presentano aperte, le sottocartelle chiuse.
        foreach (var folder in data.Folders.Where(f => _seenFolders.Add(f.FolderId))) _expanded.Add(new(Place.Folder, folder.FolderId));
        Update();
    }

    /// <summary>La voce attiva. Null durante una ricerca, che riguarda tutta la libreria.</summary>
    public void SetActive(Destination? destination)
    {
        _active = destination;
        foreach (var (key, row) in _rows.Concat(_fixed)) row.SetActive(key == destination?.Entry);
    }

    private void Update()
    {
        if (_data is not { } data) return;
        var entries = Entries(data).ToList();
        // Durante la scansione cambiano solo i numeri: ricreare le voci farebbe perdere il focus.
        if (entries.Select(e => e with { Count = 0 }).SequenceEqual(_shown.Select(e => e with { Count = 0 })))
        {
            foreach (var entry in entries) if (entry.Destination is { IsList: false } d) _rows[d].SetCount(entry.Count);
            _shown = entries;
            return;
        }
        var focused = _rows.FirstOrDefault(r => r.Value.FocusState != FocusState.Unfocused);
        // Tolta dalla finestra, la voce non ricorda più come aveva ricevuto il focus.
        var state = focused.Value?.FocusState ?? FocusState.Programmatic;
        _shown = entries;
        _rows.Clear();
        _list.Children.Clear();
        foreach (var entry in entries) _list.Children.Add(entry.Heading is null ? Row(entry) : Heading(entry));
        SetActive(_active);
        if (focused.Key is not null && _rows.TryGetValue(focused.Key, out var again)) again.Focus(state);
    }

    private IEnumerable<Entry> Entries(SidebarData data)
    {
        yield return new(null, new(Place.Photos), PhotosGlyph, Texts.Get("AllPhotos"), data.Counts.All);
        yield return new(null, new(Place.Favorites), HeartGlyph, Texts.Get("Favorites"), data.Counts.Favorites);
        yield return new(null, new(Place.Recent), ClockGlyph, Texts.Get("Recent"), data.Counts.Recent, ToolTip: Texts.Format("RecentHint", Destination.RecentDays));
        yield return new(null, new(Place.Tags), "\uE8EC", Texts.Get("Tags"), 0);
        yield return new("AlbumsSection", null, "", Texts.Get("AlbumsSection"), 0);
        foreach (var album in data.Albums) yield return new(null, new(Place.Album, album.Id), AlbumGlyph, album.Name, album.Count, Cover: album.Cover, CoverRotation: album.CoverRotation, TakesPhotos: album.Rules is null);
        if (data.Albums.Count > 0) yield return new(null, new(Place.Albums), "\uE8A9", Texts.Get("AllAlbums"), 0);
        yield return new("FoldersSection", null, "", Texts.Get("FoldersSection"), 0);
        foreach (var folder in data.Folders)
        {
            var offline = data.Offline.Contains(folder.FolderId);
            var path = data.Roots.First(r => r.Id == folder.FolderId).Path;
            foreach (var entry in Folders(folder, 0, offline, path)) yield return entry;
        }
    }

    private IEnumerable<Entry> Folders(FolderNode node, int level, bool offline, string root)
    {
        var destination = new Destination(Place.Folder, node.FolderId, node.SubPath);
        var path = Path.Combine(root, node.SubPath);
        var expanded = _expanded.Contains(destination);
        yield return new(null, destination, offline ? OfflineGlyph : FolderGlyph, node.Name, node.Count, level,
            node.Children.Count > 0 ? expanded : null, offline, offline ? $"{path}\n{Texts.Get("FolderOffline")}" : path);
        if (!expanded) yield break;
        foreach (var child in node.Children)
            foreach (var entry in Folders(child, level + 1, offline, root)) yield return entry;
    }

    private static Style Styled(string key) => (Style)Application.Current.Resources[key];

    private Grid Heading(Entry entry)
    {
        var line = new Grid { Margin = new Thickness(10, 16, 4, 2), Height = 28 };
        var text = new TextBlock { Text = entry.Name, Style = Styled("SectionText"), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetHeadingLevel(text, AutomationHeadingLevel.Level2);
        var isAlbums = entry.Heading == "AlbumsSection";
        var add = new Button { Style = Styled("SidebarButton"), Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Right, Content = new FontIcon { Glyph = AddGlyph, FontSize = 12 } };
        var name = Texts.Get(isAlbums ? "NewAlbum" : "AddFolder");
        AutomationProperties.SetName(add, name);
        ToolTipService.SetToolTip(add, name);
        add.Click += (_, _) => (isAlbums ? AddAlbum : AddFolder)?.Invoke();
        line.Children.Add(text);
        line.Children.Add(add);
        return line;
    }

    private SidebarRow Row(Entry entry)
    {
        var destination = entry.Destination!;
        var row = new SidebarRow(entry.Glyph, entry.Name, entry.Level, entry.Expanded);
        if (entry.Destination!.IsList) AutomationProperties.SetName(row, entry.Name); else row.SetCount(entry.Count);
        if (entry.Cover is { } cover && _thumbnails!.PathFor(cover) is var path && File.Exists(path)) row.SetCover(path, entry.CoverRotation);
        if (entry.ToolTip is { } tip) ToolTipService.SetToolTip(row, tip);
        if (entry.Offline) row.Opacity = 0.6;
        row.Click += (_, _) => Navigate?.Invoke(destination);
        row.ToggleRequested += () => Expand(destination, entry.Expanded != true);
        row.KeyDown += (_, e) =>
        {
            if (entry.Expanded is not { } open || e.Key is not (VirtualKey.Left or VirtualKey.Right) || open == (e.Key == VirtualKey.Right)) return;
            e.Handled = true;
            Expand(destination, !open);
        };
        if (entry.TakesPhotos)
        {
            row.AllowDrop = true;
            row.DragOver += (_, e) =>
            {
                if (!e.DataView.Contains(GalleryView.DragFormat)) return;
                e.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
                e.DragUIOverride.Caption = Texts.Format("AddTo", entry.Name);
            };
            row.Drop += async (_, e) =>
            {
                if (!e.DataView.Contains(GalleryView.DragFormat)) return;
                try
                {
                    if (await e.DataView.GetDataAsync(GalleryView.DragFormat) is string ids) PhotosDropped?.Invoke(destination.Id, ids.Split(' ').Select(long.Parse).ToArray());
                }
                catch (Exception error) { Log.Write(error); }
            };
        }
        if (Menu(destination) is { } menu) row.ContextFlyout = menu;
        _rows[destination] = row;
        return row;
    }

    private void Expand(Destination destination, bool open)
    {
        if (open) _expanded.Add(destination); else _expanded.Remove(destination);
        Update();
    }

    private MenuFlyout? Menu(Destination destination)
    {
        var menu = new MenuFlyout();
        if (destination.Place == Place.Album)
        {
            // Il nome può essere cambiato dopo la creazione del menu: l'album si rilegge al momento del clic.
            Add(Find()?.Rules is null ? "Rename" : "EditAlbumMenu", () => { if (Find() is { } a) RenameAlbum?.Invoke(a); });
            Add("DeleteAlbum", () => { if (Find() is { } a) DeleteAlbum?.Invoke(a); });
            Album? Find() => _data!.Albums.FirstOrDefault(a => a.Id == destination.Id);
        }
        else if (destination.Place == Place.Folder)
        {
            var root = _data!.Roots.First(r => r.Id == destination.Id);
            Add("ShowInExplorer", () => Explorer.Open(Path.Combine(root.Path, destination.SubPath)));
            if (destination.SubPath.Length == 0) Add("RemoveFolder", () => RemoveFolder?.Invoke(root));
        }
        else return null;
        return menu;

        void Add(string text, Action action)
        {
            var item = new MenuFlyoutItem { Text = Texts.Get(text) };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
    }
}

/// <summary>Una voce: freccia per aprire, icona o miniatura, nome, numero di foto.</summary>
public sealed partial class SidebarRow : Button
{
    private readonly FontIcon _icon;
    private readonly TextBlock _text, _count;
    private readonly Grid _grid;
    private readonly string _name;
    private bool _active;

    public event Action? ToggleRequested;

    public SidebarRow(string glyph, string name, int level, bool? expanded)
    {
        _name = name;
        Style = Styled("SidebarRow");
        _icon = new FontIcon { Glyph = glyph, Style = Styled("SidebarIcon"), Width = 18 };
        _text = new TextBlock { Text = name, Style = Styled("BodyText"), VerticalAlignment = VerticalAlignment.Center };
        _count = new TextBlock { Style = Styled("QuietText"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        _grid = new Grid { ColumnSpacing = 11, Margin = new Thickness(level * 18, 0, 0, 0), ColumnDefinitions = { new() { Width = GridLength.Auto }, new(), new() { Width = GridLength.Auto } } };
        Put(_icon, 0); Put(_text, 1); Put(_count, 2);
        if (expanded is { } open)
        {
            // La freccia sta nel margine, così i nomi restano allineati con le voci senza sottocartelle.
            var toggle = new Button { Style = Styled("SidebarButton"), Width = 20, Height = 34, IsTabStop = false, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-14, 0, 0, 0), Content = new FontIcon { Glyph = open ? "\uE70D" : "\uE76C", FontSize = 8 } };
            AutomationProperties.SetName(toggle, Texts.Format(open ? "CollapseFolder" : "ExpandFolder", name));
            toggle.Click += (_, _) => ToggleRequested?.Invoke();
            _icon.Margin = new Thickness(6, 0, 0, 0);
            Put(toggle, 0);
        }
        else if (glyph is "\uE8B7" or "\uE8CD") _icon.Margin = new Thickness(6, 0, 0, 0);
        Content = _grid;

        void Put(FrameworkElement element, int column) { Grid.SetColumn(element, column); _grid.Children.Add(element); }
    }

    public void SetCount(int count)
    {
        _count.Text = count > 0 ? Texts.Number(count) : "";
        AutomationProperties.SetName(this, $"{_name}, {Texts.Photos(count)}");
    }

    public void SetCover(string path, int rotation)
    {
        _icon.Visibility = Visibility.Collapsed;
        _grid.Children.Add(new Border
        {
            Width = 22, Height = 22, Margin = new Thickness(-2, 0, -2, 0), CornerRadius = new CornerRadius(5),
            Background = new ImageBrush { ImageSource = new BitmapImage(new Uri(path)) { DecodePixelHeight = 44 }, Stretch = Stretch.UniformToFill, RelativeTransform = new RotateTransform { Angle = rotation, CenterX = 0.5, CenterY = 0.5 } },
        });
    }

    /// <summary>La voce scelta ha testo in grassetto e icona blu, oltre allo sfondo grigio.</summary>
    public void SetActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        Style = Styled(active ? "ActiveSidebarRow" : "SidebarRow");
        _icon.Style = Styled(active ? "ActiveSidebarIcon" : "SidebarIcon");
        _text.Style = Styled(active ? "ActiveText" : "BodyText");
        AutomationProperties.SetItemStatus(this, active ? Texts.Get("Selected") : "");
    }

    private static Style Styled(string key) => (Style)Application.Current.Resources[key];
}

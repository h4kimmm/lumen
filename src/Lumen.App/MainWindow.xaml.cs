using Lumen.App.Services;
using Lumen.Core.Data;
using Lumen.Core.Layout;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace Lumen.App;

public sealed partial class MainWindow : Window
{
    private enum Place { All, Favorites, Folder }
    private sealed record Destination(Place Place, long? FolderId = null);

    private LibraryService? _library;
    private Destination _destination = new(Place.All);
    private Dictionary<long, string> _folders = [];
    private string _sidebarState = "";
    private bool _refreshing, _refreshAgain;
    private bool _wantsInspector = true;

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragArea);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.TitleBar.PreferredTheme = TitleBarTheme.UseDefaultAppMode;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = 900;
            presenter.PreferredMinimumHeight = 600;
        }
        FitToScreen();

        AutomationProperties.SetName(Sidebar, Texts.Get("Library"));
        AutomationProperties.SetName(AddButton, Texts.Get("AddFolder"));
        ToolTipService.SetToolTip(AddButton, Texts.Get("AddFolder"));

        Gallery.LayoutChanged += () => Timeline.SetMonths(TimelineScale.Build(Gallery.Layout), Gallery.Offset);
        Gallery.Scrolled += Timeline.SetOffset;
        Gallery.FavoriteToggled += ToggleFavorite;
        Gallery.SelectionChanged += _ => ShowInspector();
        ShowInspector();
        Timeline.Navigate += offset => Gallery.ScrollTo(offset);
        Closed += (_, _) => _library?.Dispose();

        try
        {
            _library = new LibraryService(DispatcherQueue);
            _library.Changed += Refresh;
            // Per le prove automatiche, che non possono usare la finestra di scelta.
            if (Environment.GetEnvironmentVariable("LUMEN_FOLDER") is { Length: > 0 } folder) _library.AddFolder(folder);
            Refresh();
        }
        catch (Exception e)
        {
            Log.Write(e);
            ShowEmpty(Texts.Get("OpenFailed"), e.Message, canAdd: false);
        }
    }

    /// <summary>1440 x 900 come nel disegno, o meno se lo schermo è più piccolo.</summary>
    private void FitToScreen()
    {
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        var width = Math.Min((int)(1440 * scale), area.Width);
        var height = Math.Min((int)(900 * scale), area.Height);
        AppWindow.MoveAndResize(new(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    private async void Refresh()
    {
        if (_library is null) return;
        // Più avvisi ravvicinati diventano un solo aggiornamento in più.
        if (_refreshing) { _refreshAgain = true; return; }
        _refreshing = true;
        try
        {
            do
            {
                _refreshAgain = false;
                var destination = _destination;
                var folders = _library.Folders();
                _folders = folders.ToDictionary(f => f.Id, f => f.Path);
                BuildSidebar(folders);
                var photos = await _library.LoadAsync(new(Favorites: destination.Place == Place.Favorites, FolderId: destination.FolderId));
                if (destination != _destination) { _refreshAgain = true; continue; }
                Show(photos, folders.Count);
            } while (_refreshAgain);
        }
        catch (Exception e) { Log.Write(e); }
        finally { _refreshing = false; }
    }

    private void Show(IReadOnlyList<PhotoItem> photos, int folderCount)
    {
        Gallery.SetPhotos(photos, _library!.Thumbnails, PathOf);
        ShowInspector();
        Progress.IsActive = _library.IsScanning;
        Status.Text = _library.IsScanning ? Texts.Get("Scanning") : "";
        Count.Text = photos.Count > 0 ? Texts.Photos(photos.Count) : "";

        if (photos.Count > 0)
        {
            Empty.Visibility = Visibility.Collapsed;
            GalleryArea.Visibility = Visibility.Visible;
        }
        else if (folderCount == 0) ShowEmpty(Texts.Get("EmptyTitle"), Texts.Get("EmptyBody"), canAdd: true);
        else if (_destination.Place == Place.Favorites) ShowEmpty(Texts.Get("NoFavoritesTitle"), Texts.Get("NoFavoritesBody"), canAdd: false);
        else if (_library.IsScanning) ShowEmpty(Texts.Get("Scanning"), "", canAdd: false);
        else ShowEmpty(Texts.Get("NoPhotosTitle"), Texts.Get("NoPhotosBody"), canAdd: _destination.Place == Place.All);
    }

    private string PathOf(PhotoItem photo) =>
        _folders.TryGetValue(photo.FolderId, out var root) ? Path.Combine(root, photo.RelativePath) : photo.RelativePath;

    /// <summary>Il pannello si apre con la prima foto selezionata; se viene nascosto resta nascosto finché non lo si riapre.</summary>
    private void ShowInspector()
    {
        var photo = Gallery.Selected;
        var visible = _wantsInspector && photo is not null;
        Inspector.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (visible) Inspector.Show(photo, PathOf(photo!), _library?.Thumbnails);
        InspectorButton.IsEnabled = photo is not null;
        var name = Texts.Get(visible ? "HideInspector" : "ShowInspector");
        AutomationProperties.SetName(InspectorButton, name);
        ToolTipService.SetToolTip(InspectorButton, name);
    }

    private void OnToggleInspector(object sender, RoutedEventArgs e)
    {
        _wantsInspector = !_wantsInspector;
        ShowInspector();
    }

    private void ShowEmpty(string title, string body, bool canAdd)
    {
        EmptyTitle.Text = title;
        EmptyBody.Text = body;
        EmptyButton.Visibility = canAdd ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = Visibility.Visible;
        // Resta misurata, così la griglia è pronta appena arriva la prima foto.
        GalleryArea.Visibility = Visibility.Visible;
    }

    private void BuildSidebar(IReadOnlyList<LibraryFolder> folders)
    {
        var offline = _library!.OfflineFolders;
        var state = string.Join('|', folders.Select(f => $"{f.Id}:{f.Path}:{offline.Contains(f.Id)}"));
        if (state == _sidebarState && Sidebar.Items.Count > 0) return;
        _sidebarState = state;

        Sidebar.SelectionChanged -= OnSidebarChanged;
        Sidebar.Items.Clear();
        Sidebar.Items.Add(Item(new Destination(Place.All), "\uE8B9", Texts.Get("AllPhotos")));
        Sidebar.Items.Add(Item(new Destination(Place.Favorites), "\uEB51", Texts.Get("Favorites")));
        if (folders.Count > 0)
            Sidebar.Items.Add(new ListViewItem
            {
                Content = new TextBlock { Text = Texts.Get("FoldersSection/Text"), Style = (Style)Application.Current.Resources["SectionText"] },
                IsEnabled = false, Margin = new Thickness(0, 18, 0, 0), IsTabStop = false,
            });
        foreach (var folder in folders)
        {
            var name = Path.GetFileName(folder.Path) is { Length: > 0 } last ? last : folder.Path;
            var isOffline = offline.Contains(folder.Id);
            var item = Item(new Destination(Place.Folder, folder.Id), isOffline ? "\uE8CD" : "\uE8B7", name);
            ToolTipService.SetToolTip(item, isOffline ? $"{folder.Path}\n{Texts.Get("FolderOffline")}" : folder.Path);
            if (isOffline) item.Opacity = 0.6;
            var remove = new MenuFlyoutItem { Text = Texts.Get("RemoveFolder") };
            remove.Click += async (_, _) => await RemoveFolderAsync(folder, name);
            item.ContextFlyout = new MenuFlyout { Items = { remove } };
            Sidebar.Items.Add(item);
        }
        var selected = Sidebar.Items.OfType<ListViewItem>().FirstOrDefault(i => _destination.Equals(i.Tag));
        if (selected is null)
        {
            _destination = new(Place.All);
            _refreshAgain = true;
            selected = (ListViewItem)Sidebar.Items[0];
        }
        Sidebar.SelectedItem = selected;
        MarkActive();
        Sidebar.SelectionChanged += OnSidebarChanged;
    }

    private static ListViewItem Item(Destination destination, string glyph, string name)
    {
        var row = new Grid { ColumnSpacing = 11, ColumnDefinitions = { new() { Width = GridLength.Auto }, new() } };
        row.Children.Add(new FontIcon { Glyph = glyph, Style = (Style)Application.Current.Resources["SidebarIcon"] });
        var text = new TextBlock { Text = name, Style = (Style)Application.Current.Resources["BodyText"], VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        var item = new ListViewItem { Content = row, Tag = destination };
        AutomationProperties.SetName(item, name);
        return item;
    }

    /// <summary>La voce scelta ha testo in grassetto e icona blu, oltre allo sfondo grigio.</summary>
    private void MarkActive()
    {
        foreach (var item in Sidebar.Items.OfType<ListViewItem>())
        {
            if (item.Content is not Grid row) continue;
            var active = ReferenceEquals(item, Sidebar.SelectedItem);
            ((FontIcon)row.Children[0]).Style = (Style)Application.Current.Resources[active ? "ActiveSidebarIcon" : "SidebarIcon"];
            ((TextBlock)row.Children[1]).Style = (Style)Application.Current.Resources[active ? "ActiveText" : "BodyText"];
        }
    }

    private void OnSidebarChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Sidebar.SelectedItem is not ListViewItem { Tag: Destination destination } || destination == _destination) return;
        _destination = destination;
        MarkActive();
        Gallery.ScrollTo(0);
        Refresh();
    }

    private void ToggleFavorite(PhotoItem photo)
    {
        _library?.SetFavorite(photo.Id, !photo.IsFavorite);
        Refresh();
    }

    private async void OnAddFolder(object sender, RoutedEventArgs e)
    {
        if (_library is null) return;
        try
        {
            var picker = new FolderPicker(AppWindow.Id) { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
            if (await picker.PickSingleFolderAsync() is not { } picked) return;
            if (_library.AddFolder(picked.Path) == FolderAddStatus.AlreadyIncluded)
                await Dialog(Texts.Get("FolderAlreadyIncluded"), picked.Path).ShowAsync();
            Refresh();
        }
        catch (Exception error) { Log.Write(error); }
    }

    private async Task RemoveFolderAsync(LibraryFolder folder, string name)
    {
        var dialog = Dialog(Texts.Format("RemoveFolderTitle", name), Texts.Get("RemoveFolderBody"));
        dialog.PrimaryButtonText = Texts.Get("RemoveFolder");
        dialog.CloseButtonText = Texts.Get("Cancel");
        dialog.DefaultButton = ContentDialogButton.Close;
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        _library?.RemoveFolder(folder.Id);
        Refresh();
    }

    private ContentDialog Dialog(string title, string body) =>
        new() { XamlRoot = Root.XamlRoot, Title = title, Content = body, CloseButtonText = "OK" };
}

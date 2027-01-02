using Lumen.App.Services;
using Lumen.Core.Data;
using Lumen.Core.Layout;
using Lumen.Core.Search;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Lumen.App;

public sealed partial class MainWindow : Window
{
    private LibraryService? _library;
    private Destination _destination = new(Place.Photos);
    private string _search = "";
    private Dictionary<long, string> _folders = [];
    private bool _refreshing, _refreshAgain, _sidebarChanged, _closed;
    private SidebarData? _sidebar;
    private bool _wantsInspector = true;
    private readonly Settings _settings = Settings.Load();

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragArea);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "lumen.ico"));
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        ApplyTheme();
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = 900;
            presenter.PreferredMinimumHeight = 600;
        }
        FitToScreen();
        if (MicaController.IsSupported())
        {
            // Su Windows 11 la barra laterale prende il tono dello sfondo del PC; le foto restano su un piano opaco.
            SystemBackdrop = new MicaBackdrop();
            SidebarSurface.Style = (Style)Application.Current.Resources["VeiledSidebar"];
        }

        PrepareSearch();
        Sidebar.Navigate += Go;
        Sidebar.AddAlbum += () => Run(async () => await CreateAlbumAsync([]));
        Sidebar.RenameAlbum += album => Run(() => RenameAlbumAsync(album));
        Sidebar.DeleteAlbum += album => Run(() => DeleteAlbumAsync(album));
        Sidebar.AddFolder += () => Run(AddFolderAsync);
        Sidebar.RemoveFolder += folder => Run(() => RemoveFolderAsync(folder));
        Sidebar.PhotosDropped += (album, photos) => Run(() => { _library!.Data.AddToAlbum(album, photos); return Task.CompletedTask; });
        Sidebar.SetActive(_destination);

        PrepareAddMenu();
        ShowView();
        ShowFilterAndSort();
        Gallery.SetSize(_settings.PhotoSize);
        SizeSlider.Value = Math.Clamp(_settings.PhotoSize, 0, 3);
        SizeSlider.ValueChanged += (_, e) =>
        {
            _settings.PhotoSize = (int)e.NewValue;
            _settings.Save();
            Gallery.SetSize(_settings.PhotoSize);
        };

        Gallery.LayoutChanged += () => Timeline.SetMonths(TimelineScale.Build(Gallery.Layout), Gallery.Offset);
        Gallery.Scrolled += Timeline.SetOffset;
        if (Measures.On) Gallery.Scrolled += _ => Measures.Scrolled();
        Gallery.FavoriteToggled += ToggleFavorites;
        Gallery.MenuRequested += ShowPhotoMenu;
        Gallery.DeleteRequested += photos => Run(() => DeletePhotosAsync(photos));
        PrepareViewer();
        PrepareEditor();
        PreparePages();
        Gallery.SelectionChanged += ShowInspector;
        // Senza questo, all'avvio il cursore finirebbe nella ricerca.
        Root.Loaded += (_, _) => Gallery.Focus(FocusState.Programmatic);
        ShowInspector();
        Timeline.Navigate += offset => Gallery.ScrollTo(offset);
        Closed += (_, _) => { _closed = true; Viewer.LetGo(); _library?.Dispose(); };

        try
        {
            _library = new LibraryService(DispatcherQueue, _settings.AnalysisPaused);
            _library.Changed += () => Refresh();
            PrepareAnalysis();
            foreach (var panel in new[] { Inspector, Viewer.Info })
            {
                panel.Connect(_library.Data);
                PrepareDetails(panel);
                panel.TagsRequested += (photo, at) => ShowTagMenu(photo, at);
            }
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

    private void ApplyTheme()
    {
        Root.RequestedTheme = _settings.Theme;
        // Il visualizzatore è sempre scuro, anche nei pulsanti di Windows.
        AppWindow.TitleBar.PreferredTheme = Viewer.IsOpen || Editor.IsOpen || Compare.IsOpen || _settings.Theme == ElementTheme.Dark ? TitleBarTheme.Dark
            : _settings.Theme == ElementTheme.Light ? TitleBarTheme.Light : TitleBarTheme.UseDefaultAppMode;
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

    /// <param name="photosOnly">Cambia solo ciò che si cerca: la barra laterale resta com'è, e i risultati arrivano prima.</param>
    private async void Refresh(bool photosOnly = false)
    {
        if (_library is null) return;
        _sidebarChanged |= !photosOnly;
        // Più avvisi ravvicinati diventano un solo aggiornamento in più.
        if (_refreshing) { _refreshAgain = true; return; }
        _refreshing = true;
        try
        {
            do
            {
                _refreshAgain = false;
                var (destination, search) = (_destination, _search);
                var shown = search.Length > 0 ? Measures.Start("ricerca") : null;
                // Contare album e cartelle di una libreria grande richiede tempo: quando si può, prima si mostrano le foto.
                var data = (_sidebar ?? SidebarData.Empty) with { Roots = await _library.LoadRootsAsync() };
                var photosFirst = (search.Length > 0 || !destination.IsList) && Exists(destination, data);
                if (!photosFirst) data = await LoadSidebarAsync();
                _folders = data.Roots.ToDictionary(f => f.Id, f => f.Path);
                // L'album o la cartella che si stava guardando può non esserci più.
                if (!Exists(destination, data) && destination == _destination)
                {
                    Go(new(Place.Photos));
                    continue;
                }
                if (destination.IsList && search.Length == 0) { await ShowListAsync(data); continue; }
                var (also, sort) = (_also, _settings.Sort);
                var filter = destination.Filter with { Also = new(true, also), Sort = sort };
                var photos = search.Length > 0 ? await _library.FindAsync(new(Search: SearchQuery.Parse(search, DateOnly.FromDateTime(DateTime.Now)), Also: filter.Also, Sort: sort))
                    : destination.Place == Place.Alike ? await _library.AlikeAsync(destination.Id, filter)
                    : new PhotoList(await _library.LoadAsync(filter));
                if (destination != _destination || search != _search || also != _also || sort != _settings.Sort) { _refreshAgain = true; continue; }
                // La foto di partenza può essere stata eliminata.
                if (destination.Place == Place.Alike && search.Length == 0 && also.Count == 0 && photos is not null && photos.Photos.All(p => p.Id != destination.Id)) { Go(new(Place.Photos)); continue; }
                Show(photos, data);
                shown?.Invoke();
                if (!photosFirst || !_sidebarChanged) continue;
                data = await LoadSidebarAsync();
                if (destination != _destination || search != _search) continue;
                if (!Exists(destination, data)) Go(new(Place.Photos));
                else if (photos is { Photos.Count: 0 }) Show(photos, data);
                else PageTitle.Text = PageName(data);
            } while (_refreshAgain);
        }
        catch (Exception e) { Log.Write(e); }
        finally { _refreshing = false; }
    }

    private async Task<SidebarData> LoadSidebarAsync()
    {
        _sidebarChanged = false;
        _sidebar = await _library!.LoadSidebarAsync();
        Texts.HasVideos = _sidebar.Counts.HasVideos;
        Sidebar.Show(_sidebar, _library.Thumbnails);
        return _sidebar;
    }

    private static bool Exists(Destination destination, SidebarData data) => destination.Place switch
    {
        Place.Album => data.Albums.Any(a => a.Id == destination.Id),
        Place.Tag => data.Tags.Any(t => t.Id == destination.Id),
        Place.Folder => data.Roots.Any(f => f.Id == destination.Id),
        _ => true,
    };

    private async Task ShowListAsync(SidebarData data)
    {
        var place = _destination.Place;
        PageTitle.Text = PageName(data);
        Status.Text = "";
        Progress.IsActive = false;
        GalleryArea.Visibility = GalleryActions.Visibility = Visibility.Collapsed;
        var bin = place == Place.Bin ? await Task.Run(() => RecycleBin.Find(_library!.Data.Deleted())) : [];
        if (place != _destination.Place) return;
        Count.Text = "";
        PageNote.Text = Texts.Get("BinBody");
        var count = place switch { Place.Tags => data.Tags.Count, Place.Albums => data.Albums.Count, Place.Bin => bin.Count, _ => 1 };
        switch (place)
        {
            case Place.Tags: Tags.Show(data.Tags, data.Categories); break;
            case Place.Albums: Albums.Show(data.Albums, _library!.Thumbnails); break;
            case Place.Bin: Bin.Show(bin, _library!.Thumbnails); ShowBinActions(); break;
            case Place.Settings: SettingsPage.Show(_settings, _library!.Analysis); break;
        }
        ShowPage(count > 0 ? place : null);
        if (count > 0) Empty.Visibility = Visibility.Collapsed;
        else ShowEmpty(Texts.Get($"No{place}Title"), Texts.Get($"No{place}Body"), canAdd: false);
    }

    /// <summary>Una pagina per volta; null per la griglia delle foto o per una pagina vuota.</summary>
    private void ShowPage(Place? place)
    {
        foreach (var (page, element) in new (Place, UIElement)[] { (Place.Tags, Tags), (Place.Albums, Albums), (Place.Bin, Bin), (Place.Bin, BinActions), (Place.Settings, SettingsPage) })
            element.Visibility = page == place ? Visibility.Visible : Visibility.Collapsed;
        PageNote.Visibility = place == Place.Bin ? Visibility.Visible : Visibility.Collapsed;
        PageHeader.Margin = new Thickness(0, 0, place == Place.Bin ? 300 : 400, 0);
    }

    /// <summary>La riga o la finestra da cui si arriva non c'è più: la tastiera passa alle foto.</summary>
    private bool _focusGallery;

    /// <param name="found">Null se si chiedono foto simili a una che non si può leggere.</param>
    private void Show(PhotoList? found, SidebarData data)
    {
        var photos = found?.Photos ?? Array.Empty<PhotoItem>();
        _found = found;
        ShowPage(null);
        GalleryActions.Visibility = Visibility.Visible;
        Gallery.SetPhotos(photos, _library!.Thumbnails, PathOf, InDays);
        Timeline.Visibility = InDays ? Visibility.Visible : Visibility.Collapsed;
        if (Viewer.IsOpen) Viewer.Update(photos);
        if (Compare.IsOpen) Compare.Update(photos);
        ShowInspector();
        PageTitle.Text = PageName(data);
        ShowStatus();

        if (photos.Count > 0)
        {
            Empty.Visibility = Visibility.Collapsed;
            GalleryArea.Visibility = Visibility.Visible;
            Measures.Started();
            if (_focusGallery) Gallery.Focus(FocusState.Programmatic);
        }
        else if (data.Roots.Count == 0) ShowEmpty(Texts.Get("EmptyTitle"), Texts.Get("EmptyBody"), canAdd: true);
        else if (found is null) ShowEmpty(Texts.Get("AlikeFailedTitle"), Texts.Get("AlikeFailedBody"), canAdd: false);
        else if (_also.Count > 0) ShowEmpty(Texts.Get("NoFilteredTitle"), Texts.Get("NoFilteredBody"), canAdd: false);
        else if (_search.Length > 0) ShowEmpty(Texts.Get("NoResultsTitle"), Texts.Get(_library.Analysis.IsAvailable ? "NoResultsDescribed" : "NoResultsBody"), canAdd: false);
        else if (_destination.Place == Place.Favorites) ShowEmpty(Texts.Get("NoFavoritesTitle"), Texts.Get("NoFavoritesBody"), canAdd: false);
        else if (_destination.Place == Place.Album) ShowEmpty(Texts.Get("EmptyAlbumTitle"),
            Texts.Get(data.Albums.Any(a => a.Id == _destination.Id && a.Rules is not null) ? "EmptySmartAlbumBody" : "EmptyAlbumBody"), canAdd: false);
        else if (_destination.Place == Place.Tag) ShowEmpty(Texts.Get("NoPhotosTitle"), Texts.Get("EmptyTagBody"), canAdd: false);
        else if (_library.IsScanning) ShowEmpty(Texts.Get("Scanning"), "", canAdd: false);
        else if (_destination.Place == Place.Recent) ShowEmpty(Texts.Get("NoPhotosTitle"), Texts.Get("NoRecentBody"), canAdd: false);
        else ShowEmpty(Texts.Get("NoPhotosTitle"), Texts.Get("NoPhotosBody"), canAdd: _destination.Place == Place.Photos);
        _focusGallery = false;
    }

    private string PageName(SidebarData data)
    {
        if (_search.Length > 0) return Texts.Get("SearchResults");
        switch (_destination.Place)
        {
            case Place.Favorites: return Texts.Get("Favorites");
            case Place.Recent: return Texts.Get("Recent");
            case Place.Album: return data.Albums.First(a => a.Id == _destination.Id).Name;
            case Place.Tags: return Texts.Get("Tags");
            case Place.Albums: return Texts.Get("AllAlbums");
            case Place.Bin: return Texts.Get("Bin");
            case Place.Settings: return Texts.Get("Settings");
            case Place.Tag: return data.Tags.First(t => t.Id == _destination.Id).Name;
            case Place.Alike: return Texts.Format("AlikeTitle", _destination.Name);
            case Place.Folder:
                var path = Path.Combine(_folders[_destination.Id], _destination.SubPath);
                return Path.GetFileName(path) is { Length: > 0 } name ? name : path;
            default: return Texts.Get("AllPhotos");
        }
    }

    private void Go(Destination destination)
    {
        var searching = _search.Length > 0;
        if (destination == _destination && !searching) return;
        _destination = destination;
        // Un filtro dimenticato farebbe credere che manchino delle foto.
        SetFilter(Array.Empty<AlbumRule>());
        _search = SearchBox.Text = "";
        Sidebar.SetActive(destination);
        // Scelte fatte altrove potrebbero restare fuori vista e finire eliminate per sbaglio.
        Gallery.ClearSelection();
        Gallery.ScrollTo(0);
        Refresh();
    }

    private string PathOf(PhotoItem photo) =>
        _folders.TryGetValue(photo.FolderId, out var root) ? Path.Combine(root, photo.RelativePath) : photo.RelativePath;

    /// <summary>Il pannello si apre con la prima foto selezionata; se viene nascosto resta nascosto finché non lo si riapre.</summary>
    private void ShowInspector()
    {
        var photo = Gallery.Selected;
        // Con più foto scelte i dati di una sola confonderebbero: il conteggio dice cosa si sta facendo.
        var visible = _wantsInspector && photo is not null && Gallery.Chosen.Count == 1;
        ShowCount();
        Inspector.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (visible) Inspector.Show(photo, PathOf(photo!), _library?.Thumbnails);
        InspectorButton.IsEnabled = photo is not null && Gallery.Chosen.Count == 1;
        var name = Texts.Get(visible ? "HideInspector" : "ShowInspector");
        AutomationProperties.SetName(InspectorButton, name);
        ToolTipService.SetToolTip(InspectorButton, name);
    }

    private void ShowCount()
    {
        var (all, chosen) = (Gallery.Photos.Count, Gallery.Chosen.Count);
        Count.Text = all == 0 ? "" : _found is { IsRanked: true } ? Recognized(_found) : _also.Count > 0 ? Texts.Format("Filtered", Texts.Photos(Gallery.Photos)) : Texts.Photos(Gallery.Photos);
        // Una foto sola si vede già dal suo segno.
        ChosenCount.Text = chosen < 2 ? "" : Texts.Chosen(chosen);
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
        GalleryArea.Visibility = _destination.IsList && _search.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
}

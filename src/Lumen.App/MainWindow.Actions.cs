using Lumen.App.Services;
using Lumen.Core.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Windows.Storage.Pickers;
using Windows.Foundation;
using Windows.System;

namespace Lumen.App;

/// <summary>I comandi su foto, album e cartelle.</summary>
public sealed partial class MainWindow
{
    /// <summary>Un comando che fallisce va nel registro e non chiude LUMEN.</summary>
    private async void Run(Func<Task> action)
    {
        if (_library is null) return;
        try
        {
            await action();
            Refresh();
        }
        catch (Exception e) { Log.Write(e); }
    }

    private void ToggleFavorite(PhotoItem photo) => ToggleFavorites(new[] { photo });

    /// <summary>Se manca anche solo a una foto, il preferito va a tutte.</summary>
    private void ToggleFavorites(IReadOnlyList<PhotoItem> photos)
    {
        _library?.Data.SetFavorite(photos.Select(p => p.Id), !photos.All(p => p.IsFavorite));
        Refresh();
    }

    private void Rotate(IReadOnlyList<PhotoItem> photos)
    {
        _library?.Data.Rotate(photos.Select(p => p.Id));
        Refresh();
    }

    private void ShowPhotoMenu(IReadOnlyList<PhotoItem> photos, FrameworkElement at, Point point)
    {
        if (_library is null || photos.Count == 0) return;
        var ids = photos.Select(p => p.Id).ToArray();
        // Modificare, confrontare ed esportare valgono solo per le foto.
        var still = photos.Where(p => !p.IsVideo).ToList();
        var menu = new MenuFlyout();
        var favorite = new ToggleMenuFlyoutItem { Text = Texts.Get("FavoriteMenu"), IsChecked = photos.All(p => p.IsFavorite), KeyboardAcceleratorTextOverride = "F" };
        favorite.Click += (_, _) => ToggleFavorites(photos);
        menu.Items.Add(favorite);
        menu.Items.Add(Item("Rotate", () => { Rotate(photos); return Task.CompletedTask; }));
        if (photos.Count == 1 && still.Count == 1) menu.Items.Add(Item("Edit", () => { Edit(photos[0]); return Task.CompletedTask; }));
        if (photos.Count == 1 && _library.Analysis.IsAvailable) menu.Items.Add(Item("FindAlike", () => { ShowAlike(photos[0]); return Task.CompletedTask; }));
        if (still.Count > 1) menu.Items.Add(Item("Compare", () => { CompareWith(still, 0, 1); return Task.CompletedTask; }));

        var albums = new MenuFlyoutSubItem { Text = Texts.Get("AddToAlbum") };
        foreach (var album in _library.Data.Albums().Where(a => a.Rules is null))
        {
            var item = new MenuFlyoutItem { Text = album.Name };
            item.Click += (_, _) => Run(() => { _library.Data.AddToAlbum(album.Id, ids); return Task.CompletedTask; });
            albums.Items.Add(item);
        }
        if (albums.Items.Count > 0) albums.Items.Add(new MenuFlyoutSeparator());
        albums.Items.Add(Item("NewAlbumMenu", () => CreateAlbumAsync(ids)));
        menu.Items.Add(albums);
        menu.Items.Add(TagMenu(ids));
        if (_search.Length == 0 && _destination.Place == Place.Album && _library.Data.Albums().Any(a => a.Id == _destination.Id && a.Rules is null))
        {
            var album = _destination.Id;
            menu.Items.Add(Item("RemoveFromAlbum", () => { _library.Data.RemoveFromAlbum(album, ids); return Task.CompletedTask; }));
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        if (still.Count > 0) menu.Items.Add(Item("ExportMenu", () => ExportAsync(still)));
        if (photos.Count == 1) menu.Items.Add(Item("ShowInExplorer", () => { Explorer.Select(PathOf(photos[0])); return Task.CompletedTask; }));
        menu.Items.Add(Item("DeletePhotos", () => DeletePhotosAsync(photos)));
        menu.ShowAt(at, point);

        MenuFlyoutItem Item(string text, Func<Task> action)
        {
            var item = new MenuFlyoutItem { Text = Texts.Get(text) };
            item.Click += (_, _) => Run(action);
            return item;
        }
    }

    private async Task CreateAlbumAsync(IReadOnlyList<long> photos)
    {
        if (await AskAlbumAsync(null, photos.Count > 0) is not { } made) return;
        var album = _library!.Data.CreateAlbum(made.Name, made.Rules);
        if (made.Rules is null) _library.Data.AddToAlbum(album, photos);
        // Chi crea un album vuoto vuole riempirlo; chi parte da una foto resta dov'è.
        if (photos.Count > 0) return;
        _focusGallery = true;
        Go(new(Place.Album, album));
    }

    private async Task RenameAlbumAsync(Album album)
    {
        if (album.Rules is null)
        {
            if (await AskNameAsync(Texts.Get("RenameAlbum"), Texts.Get("AlbumName"), album.Name, Texts.Get("Save")) is { } name) _library!.Data.RenameAlbum(album.Id, name);
            return;
        }
        if (await AskAlbumAsync(album, false) is not { Rules: { } rules } made) return;
        _library!.Data.RenameAlbum(album.Id, made.Name);
        _library.Data.SetRules(album.Id, rules);
    }

    private async Task<(string Name, AlbumRules? Rules)?> AskAlbumAsync(Album? album, bool handOnly)
    {
        var data = await _library!.LoadSidebarAsync();
        var photos = await _library.LoadAsync(new());
        return await new Controls.AlbumDialog(Root.XamlRoot, _library, data, photos.Select(p => p.TakenAt), album, handOnly).AskAsync();
    }

    private async Task DeleteAlbumAsync(Album album)
    {
        if (await ConfirmAsync(Texts.Format("DeleteAlbumTitle", album.Name), Texts.Get("DeleteAlbumBody"), Texts.Get("DeleteAlbum"))) _library!.Data.DeleteAlbum(album.Id);
    }

    private void OnAddFolder(object sender, RoutedEventArgs e) => Run(AddFolderAsync);

    private async Task AddFolderAsync()
    {
        var picker = new FolderPicker(AppWindow.Id) { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        if (await picker.PickSingleFolderAsync() is not { } picked) return;
        if (_library!.AddFolder(picked.Path) == FolderAddStatus.AlreadyIncluded)
            await TellAsync(Texts.Get("FolderAlreadyIncluded"), picked.Path);
    }

    private async Task RemoveFolderAsync(LibraryFolder folder)
    {
        var name = Path.GetFileName(folder.Path) is { Length: > 0 } last ? last : folder.Path;
        if (await ConfirmAsync(Texts.Format("RemoveFolderTitle", name), Texts.Get("RemoveFolderBody"), Texts.Get("RemoveFolder"))) _library!.RemoveFolder(folder.Id);
    }

    private async Task TellAsync(string title, string? body = null) =>
        await new ContentDialog { XamlRoot = Root.XamlRoot, Title = title, Content = body, CloseButtonText = "OK" }.ShowAsync();

    private async Task<bool> ConfirmAsync(string title, string body, string action) => await new ContentDialog
    {
        XamlRoot = Root.XamlRoot, Title = title, Content = body, PrimaryButtonText = action,
        CloseButtonText = Texts.Get("Cancel"), DefaultButton = ContentDialogButton.Close,
    }.ShowAsync() == ContentDialogResult.Primary;

    /// <returns>Null se si annulla.</returns>
    private async Task<string?> AskNameAsync(string title, string label, string current, string action)
    {
        var box = new TextBox { Text = current, MaxLength = 100, Header = label, MinWidth = 320 };
        box.SelectAll();
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot, Title = title, Content = box, PrimaryButtonText = action, IsPrimaryButtonEnabled = current.Length > 0,
            CloseButtonText = Texts.Get("Cancel"), DefaultButton = ContentDialogButton.Primary,
        };
        box.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = box.Text.Trim().Length > 0;
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? box.Text.Trim() : null;
    }
}

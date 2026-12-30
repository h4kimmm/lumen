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

    private void ToggleFavorite(PhotoItem photo)
    {
        _library?.SetFavorite(photo.Id, !photo.IsFavorite);
        Refresh();
    }

    private void Rotate(PhotoItem photo)
    {
        _library?.Rotate(new[] { photo.Id });
        Refresh();
    }

    private void ShowPhotoMenu(PhotoItem photo, FrameworkElement at, Point point)
    {
        if (_library is null) return;
        var menu = new MenuFlyout();
        var favorite = new ToggleMenuFlyoutItem { Text = Texts.Get("FavoriteMenu"), IsChecked = photo.IsFavorite, KeyboardAcceleratorTextOverride = "F" };
        favorite.Click += (_, _) => ToggleFavorite(photo);
        menu.Items.Add(favorite);
        menu.Items.Add(Item("Rotate", () => { Rotate(photo); return Task.CompletedTask; }));

        var albums = new MenuFlyoutSubItem { Text = Texts.Get("AddToAlbum") };
        foreach (var album in _library.Albums())
        {
            var item = new MenuFlyoutItem { Text = album.Name };
            item.Click += (_, _) => Run(() => { _library.AddToAlbum(album.Id, new[] { photo.Id }); return Task.CompletedTask; });
            albums.Items.Add(item);
        }
        if (albums.Items.Count > 0) albums.Items.Add(new MenuFlyoutSeparator());
        albums.Items.Add(Item("NewAlbumMenu", () => CreateAlbumAsync(new[] { photo.Id })));
        menu.Items.Add(albums);
        if (_search.Length == 0 && _destination.Place == Place.Album)
        {
            var album = _destination.Id;
            menu.Items.Add(Item("RemoveFromAlbum", () => { _library.RemoveFromAlbum(album, new[] { photo.Id }); return Task.CompletedTask; }));
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item("ShowInExplorer", () => { Explorer.Select(PathOf(photo)); return Task.CompletedTask; }));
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
        if (await AskNameAsync(Texts.Get("NewAlbum"), "", Texts.Get("Create")) is not { } name) return;
        var album = _library!.CreateAlbum(name);
        _library.AddToAlbum(album, photos);
        // Chi crea un album vuoto vuole riempirlo; chi parte da una foto resta dov'è.
        if (photos.Count == 0) Go(new(Place.Album, album));
    }

    private async Task RenameAlbumAsync(Album album)
    {
        if (await AskNameAsync(Texts.Get("RenameAlbum"), album.Name, Texts.Get("Save")) is { } name) _library!.RenameAlbum(album.Id, name);
    }

    private async Task DeleteAlbumAsync(Album album)
    {
        if (await ConfirmAsync(Texts.Format("DeleteAlbumTitle", album.Name), Texts.Get("DeleteAlbumBody"), Texts.Get("DeleteAlbum"))) _library!.DeleteAlbum(album.Id);
    }

    private void OnAddFolder(object sender, RoutedEventArgs e) => Run(AddFolderAsync);

    private async Task AddFolderAsync()
    {
        var picker = new FolderPicker(AppWindow.Id) { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        if (await picker.PickSingleFolderAsync() is not { } picked) return;
        if (_library!.AddFolder(picked.Path) == FolderAddStatus.AlreadyIncluded)
            await new ContentDialog { XamlRoot = Root.XamlRoot, Title = Texts.Get("FolderAlreadyIncluded"), Content = picked.Path, CloseButtonText = "OK" }.ShowAsync();
    }

    private async Task RemoveFolderAsync(LibraryFolder folder)
    {
        var name = Path.GetFileName(folder.Path) is { Length: > 0 } last ? last : folder.Path;
        if (await ConfirmAsync(Texts.Format("RemoveFolderTitle", name), Texts.Get("RemoveFolderBody"), Texts.Get("RemoveFolder"))) _library!.RemoveFolder(folder.Id);
    }

    private async Task<bool> ConfirmAsync(string title, string body, string action) => await new ContentDialog
    {
        XamlRoot = Root.XamlRoot, Title = title, Content = body, PrimaryButtonText = action,
        CloseButtonText = Texts.Get("Cancel"), DefaultButton = ContentDialogButton.Close,
    }.ShowAsync() == ContentDialogResult.Primary;

    /// <returns>Null se si annulla.</returns>
    private async Task<string?> AskNameAsync(string title, string current, string action)
    {
        var box = new TextBox { Text = current, MaxLength = 100, Header = Texts.Get("AlbumName"), MinWidth = 320 };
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

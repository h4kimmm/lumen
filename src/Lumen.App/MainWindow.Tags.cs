using Lumen.App.Services;
using Lumen.Core.Data;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App;

/// <summary>I tag sulle foto e le pagine di tag e album.</summary>
public sealed partial class MainWindow
{
    private void PreparePages()
    {
        Tags.Open += tag => Go(new(Place.Tag, tag.Id));
        Tags.Rename += tag => Run(() => RenameTagAsync(tag));
        Tags.Delete += tag => Run(async () =>
        {
            if (await ConfirmAsync(Texts.Format("DeleteTagTitle", tag.Name), Texts.Get("DeleteTagBody"), Texts.Get("DeleteTag"))) _library!.Data.DeleteTag(tag.Id);
        });
        Tags.Move += (tag, category) => Run(() => { _library!.Data.UpdateTag(tag with { CategoryId = category?.Id }); return Task.CompletedTask; });
        Tags.MoveToNew += tag => Run(async () =>
        {
            if (await AskNameAsync(Texts.Get("NewCategory"), Texts.Get("CategoryName"), "", Texts.Get("Create")) is { } name)
                _library!.Data.UpdateTag(tag with { CategoryId = _library.Data.CreateCategory(name) });
        });
        Tags.RenameCategory += category => Run(async () =>
        {
            if (await AskNameAsync(Texts.Get("RenameCategory"), Texts.Get("CategoryName"), category.Name, Texts.Get("Save")) is { } name
                && !_library!.Data.RenameCategory(category.Id, name)) await TellAsync(Texts.Format("NameTaken", name));
        });
        // I tag restano, senza categoria: non c'è nulla da confermare.
        Tags.DeleteCategory += category => Run(() => { _library!.Data.DeleteCategory(category.Id); return Task.CompletedTask; });

        Bin.SelectionChanged += ShowBinActions;
        SettingsPage.ThemeChanged += ApplyTheme;

        Albums.Open += album => Go(new(Place.Album, album.Id));
        Albums.Rename += album => Run(() => RenameAlbumAsync(album));
        Albums.Delete += album => Run(() => DeleteAlbumAsync(album));
    }

    private async Task RenameTagAsync(Tag tag)
    {
        if (await AskNameAsync(Texts.Get("RenameTag"), Texts.Get("TagName"), tag.Name, Texts.Get("Save")) is { } name
            && !_library!.Data.UpdateTag(tag with { Name = name })) await TellAsync(Texts.Format("NameTaken", name));
    }

    private void ShowTagMenu(PhotoItem photo, Microsoft.UI.Xaml.FrameworkElement at)
    {
        var menu = new MenuFlyout();
        var items = TagMenu(new[] { photo.Id }).Items;
        while (items.Count > 0)
        {
            var item = items[0];
            items.RemoveAt(0);
            menu.Items.Add(item);
        }
        menu.ShowAt(at);
    }

    /// <summary>Il menu "Tag": un segno di spunta su quelli che hanno già tutte le foto scelte.</summary>
    private MenuFlyoutSubItem TagMenu(long[] photos)
    {
        var menu = new MenuFlyoutSubItem { Text = Texts.Get("Tags") };
        var present = _library!.Data.TagsOf(photos);
        foreach (var tag in _library.Data.Tags())
        {
            var all = present.GetValueOrDefault(tag.Id) == photos.Length;
            var item = new ToggleMenuFlyoutItem { Text = tag.Name, IsChecked = all };
            item.Click += (_, _) => Run(() => { _library.Data.SetTag(tag.Id, photos, !all); return Task.CompletedTask; });
            menu.Items.Add(item);
        }
        if (menu.Items.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        var create = new MenuFlyoutItem { Text = Texts.Get("NewTagMenu") };
        create.Click += (_, _) => Run(async () =>
        {
            if (await AskNameAsync(Texts.Get("NewTag"), Texts.Get("TagName"), "", Texts.Get("Add")) is { } name)
                _library.Data.SetTag(_library.Data.CreateTag(name, 0), photos, true);
        });
        menu.Items.Add(create);
        return menu;
    }
}

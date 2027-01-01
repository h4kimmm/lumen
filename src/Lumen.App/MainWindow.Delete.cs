using Lumen.App.Services;
using Lumen.Core.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App;

/// <summary>Eliminare foto: sempre dopo una conferma, sempre nel Cestino di Windows.</summary>
public sealed partial class MainWindow
{
    private async Task DeletePhotosAsync(IReadOnlyList<PhotoItem> photos)
    {
        if (_library is null || photos.Count == 0) return;
        var files = photos.SelectMany(p => _library.Data.Copies(p.Id)).ToList();
        if (files.Count == 0) return;
        var chosen = photos.Count == 1 && files.Count > 1 ? await ChooseCopiesAsync(files) : await ConfirmDeleteAsync(photos, files);
        if (chosen.Count == 0) return;

        var window = WinRT.Interop.WindowNative.GetWindowHandle(this);
        // Una Live Photo è una foto e un breve video con lo stesso nome: vanno nel Cestino insieme.
        var all = chosen.Concat(_library.Data.Motions(chosen.Select(f => f.Id))).ToList();
        // Windows impiega un istante a chiudere il file che stava riproducendo.
        if (Viewer.IsOpen && Viewer.LetGo()) await Task.Delay(500);
        var left = (await RecycleBin.SendAsync(all.Select(f => f.FullPath).ToArray(), window)).ToHashSet();
        // Un disco scollegato proprio ora non deve far sembrare eliminate le foto.
        var gone = all.Where(f => !left.Contains(f.FullPath) && Directory.Exists(f.FolderPath)).ToList();
        _library.Data.MarkDeleted(gone.Select(f => f.Id), DateTime.UtcNow);
        var lost = photos.Where(p => _library.Data.Copies(p.Id).Count == 0).Select(p => p.Id).ToHashSet();
        if (Compare.IsOpen) Compare.Remove(lost);
        if (Viewer.IsOpen) Viewer.Remove(lost);
        if (Viewer.IsOpen && !photos.All(p => lost.Contains(p.Id))) Viewer.TakeBack();
        if (gone.Count < all.Count) await TellAsync(Texts.Format("NotDeleted", Texts.Number(all.Count - gone.Count)));
    }

    private async void OnRestore(object sender, RoutedEventArgs e) => await FromBinAsync(RecycleBin.Restore, "NotRestored", _library!.Data.MarkRestored);

    private async void OnDeleteForever(object sender, RoutedEventArgs e)
    {
        var count = Bin.Chosen.Count;
        var title = count == 1 ? Texts.Format("DeleteForeverOne", Path.GetFileName(Bin.Chosen[0].File.FullPath)) : Texts.Format("DeleteForeverMany", Texts.Photos(Bin.Chosen.Select(i => i.File.FullPath)));
        if (await ConfirmAsync(title, Texts.Get("DeleteForeverBody"), Texts.Get("DeleteForever"))) await FromBinAsync(RecycleBin.DeleteForever, "NotDeleted", _ => { });
    }

    private async Task FromBinAsync(Func<BinItem, bool> action, string failed, Action<IEnumerable<long>> done)
    {
        var chosen = Bin.Chosen;
        try
        {
            var results = await Task.Run(() => chosen.Select(item =>
            {
                var ids = new List<long>();
                if (action(item)) ids.Add(item.File.Id);
                if (ids.Count > 0 && item.Motion is { } motion && action(motion)) ids.Add(motion.File.Id);
                return (Ids: ids, Done: ids.Count > 0);
            }).ToList());
            done(results.SelectMany(r => r.Ids));
            Refresh();
            if (results.Count(r => !r.Done) is > 0 and var left) await TellAsync(Texts.Format(failed, Texts.Number(left)));
        }
        catch (Exception error) { Log.Write(error); }
    }

    private void ShowBinActions() => RestoreButton.IsEnabled = DeleteForeverButton.IsEnabled = Bin.Chosen.Count > 0;

    private async Task<IReadOnlyList<PhotoFile>> ConfirmDeleteAsync(IReadOnlyList<PhotoItem> photos, List<PhotoFile> files)
    {
        var body = Texts.Get("DeletePhotosBody");
        if (files.Count > photos.Count) body = Texts.Format("DeletePhotosCopies", Texts.Number(files.Count)) + "\n\n" + body;
        var title = photos.Count == 1 ? Texts.Format("DeletePhotoTitle", Path.GetFileName(files[0].RelativePath)) : Texts.Format("DeletePhotosTitle", Texts.Photos(photos));
        return await ConfirmAsync(title, body, Texts.Get("MoveToBin")) ? files : [];
    }

    /// <summary>La stessa foto sta in più file: si sceglie quali togliere, e all'inizio nessuno è scelto.</summary>
    private async Task<IReadOnlyList<PhotoFile>> ChooseCopiesAsync(List<PhotoFile> files)
    {
        var list = new StackPanel { Spacing = 6 };
        list.Children.Add(new TextBlock { Text = Texts.Format("ChooseCopiesBody", Texts.Number(files.Count)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot, Title = Texts.Get("ChooseCopiesTitle"), Content = new ScrollViewer { Content = list },
            PrimaryButtonText = Texts.Get("MoveToBin"), IsPrimaryButtonEnabled = false, CloseButtonText = Texts.Get("Cancel"), DefaultButton = ContentDialogButton.Close,
        };
        var boxes = new List<CheckBox>();
        foreach (var file in files)
        {
            var box = new CheckBox { Content = new TextBlock { Text = file.FullPath, TextWrapping = TextWrapping.Wrap } };
            AutomationProperties.SetName(box, file.FullPath);
            box.Checked += Update;
            box.Unchecked += Update;
            boxes.Add(box);
            list.Children.Add(box);
        }
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? files.Where((_, i) => boxes[i].IsChecked == true).ToList() : [];

        void Update(object sender, RoutedEventArgs e) => dialog.IsPrimaryButtonEnabled = boxes.Any(b => b.IsChecked == true);
    }
}

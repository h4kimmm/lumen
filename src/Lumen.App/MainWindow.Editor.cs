using Lumen.App.Controls;
using Lumen.App.Services;
using Lumen.Core.Data;
using Lumen.Core.Imaging;
using Lumen.Core.Writing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace Lumen.App;

/// <summary>Ritoccare, esportare e confrontare.</summary>
public sealed partial class MainWindow
{
    private void PrepareEditor()
    {
        Viewer.EditRequested += Edit;
        Viewer.CompareRequested += (photos, index) =>
        {
            var current = photos[index];
            photos = photos.Where(p => !p.IsVideo).ToList();
            index = 0;
            while (photos[index].Id != current.Id) index++;
            CompareWith(photos, index, index + 1 < photos.Count ? index + 1 : index - 1);
        };
        Editor.TitleBarChanged += LetClicksThrough;
        Editor.SaveRequested += () => Run(async () => { await SaveEditAsync(); CloseEditor(); });
        Editor.CloseRequested += () => Run(async () => { if (await LeaveEditorAsync()) CloseEditor(); });
        Editor.ExportRequested += () => Run(() => ExportAsync(new[] { Editor.Photo! with { Edit = Editor.State.Edit.Clean(), Rotation = Editor.State.Rotation } }));
        Compare.TitleBarChanged += LetClicksThrough;
        Compare.FavoriteToggled += ToggleFavorite;
        Compare.DeleteRequested += photo => Run(() => DeletePhotosAsync(new[] { photo }));
        Compare.CloseRequested += () =>
        {
            var active = Compare.Active;
            Compare.Close();
            ApplyTheme();
            LetClicksThrough();
            if (Viewer.IsOpen) { if (active is not null) Viewer.GoTo(active.Id); Viewer.Focus(Microsoft.UI.Xaml.FocusState.Programmatic); Viewer.Wake(); }
            else Gallery.Return(active?.Id);
        };
        AppWindow.Closing += async (_, e) =>
        {
            if (!Editor.IsOpen || !Editor.IsChanged) return;
            e.Cancel = true;
            try { if (await LeaveEditorAsync()) { Editor.Close(); Close(); } }
            catch (Exception error) { Log.Write(error); }
        };
    }

    private void Edit(PhotoItem photo)
    {
        if (IsFullScreen) SetFullScreen(false);
        Editor.Open(photo, PathOf(photo));
        ApplyTheme();
        LetClicksThrough();
    }

    private async Task SaveEditAsync()
    {
        if (Editor.Photo is not { } photo || _library is null) return;
        var (edit, rotation) = Editor.State;
        edit = edit.Clean();
        _library.Data.SetEdit(photo.Id, edit, rotation);
        // L'anteprima nuova è pronta quando si torna alla griglia; quella del ritocco precedente non serve più.
        var fresh = photo with { Edit = edit.IsNone ? null : edit };
        if (fresh.Picture == photo.Picture || fresh.Picture is not { } picture) return;
        await _library.Thumbnails.GetAsync(picture, PathOf(photo), fresh.Edit);
        if (photo.Edit is not null) _library.Thumbnails.Forget(photo.Picture!);
    }

    /// <returns>Falso se chi usa LUMEN vuole restare nell'editor.</returns>
    private async Task<bool> LeaveEditorAsync()
    {
        if (!Editor.IsChanged) return true;
        var answer = await new ContentDialog
        {
            XamlRoot = Root.XamlRoot, Title = Texts.Get("SaveEditsTitle"), Content = Texts.Get("SaveEditsBody"), PrimaryButtonText = Texts.Get("Save"),
            SecondaryButtonText = Texts.Get("DontSave"), CloseButtonText = Texts.Get("Cancel"), DefaultButton = ContentDialogButton.Primary,
        }.ShowAsync();
        if (answer == ContentDialogResult.Primary) await SaveEditAsync();
        return answer != ContentDialogResult.None;
    }

    private void CloseEditor()
    {
        Editor.Close();
        ApplyTheme();
        LetClicksThrough();
        if (Viewer.IsOpen) { Viewer.Focus(Microsoft.UI.Xaml.FocusState.Programmatic); Viewer.Wake(); }
        else Gallery.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
    }

    private void CompareWith(IReadOnlyList<PhotoItem> photos, int left, int right)
    {
        if (IsFullScreen) SetFullScreen(false);
        Compare.Open(photos, left, right, PathOf);
        ApplyTheme();
        LetClicksThrough();
    }

    private void PrepareDetails(InspectorView panel)
    {
        panel.EditRequested += (photo, shown) => Run(async () =>
        {
            if (await new DetailsDialog(Root.XamlRoot, shown, _library!.Data.Details(photo.Id)).AskAsync() is not { } details) return;
            // Il pannello si ridisegna con i dati nuovi: senza questo la tastiera finirebbe su un comando qualsiasi.
            _focusGallery = !Viewer.IsOpen;
            _library.Data.SetDetails(photo.Id, details);
        });
        panel.WriteRequested += photo => Run(() => WriteToFileAsync(photo));
    }

    /// <summary>L'unico comando che cambia gli originali: dice cosa scrive, dove, e tiene una copia.</summary>
    private async Task WriteToFileAsync(PhotoItem photo)
    {
        var details = _library!.Data.Details(photo.Id);
        var tags = _library.Data.TagNames(photo.Id);
        if (tags.Count > 0) details = details with { Tags = tags };
        var files = _library.Data.Copies(photo.Id).Select(f => f.FullPath).ToList();
        if (files.Any(f => !FileWriter.CanWrite(f))) { await TellAsync(Texts.Get("CannotWriteTitle"), Texts.Get("CannotWriteBody")); return; }
        if (details.IsEmpty) { await TellAsync(Texts.Get("NothingToWriteTitle"), Texts.Get("NothingToWriteBody")); return; }

        var lines = new List<string>();
        if (details.TakenAt is { } taken) lines.Add($"{Texts.Get("DateLabel")}: {Texts.Moment(taken)}");
        if (details is { Latitude: { } latitude, Longitude: { } longitude }) lines.Add($"{Texts.Get("PlaceShort")}: {Coordinates.Format(latitude, longitude)}");
        if (details.Description is { } description) lines.Add($"{Texts.Get("DescriptionLabel")}: {(description.Length == 0 ? Texts.Get("Removed") : description)}");
        if (details.Author is { } author) lines.Add($"{Texts.Get("AuthorLabel")}: {(author.Length == 0 ? Texts.Get("Removed") : author)}");
        if (details.Tags is not null) lines.Add($"{Texts.Get("Tags")}: {string.Join(", ", tags)}");
        var title = files.Count == 1 ? Texts.Format("WriteTitle", Path.GetFileName(files[0])) : Texts.Format("WriteCopiesTitle", Texts.Number(files.Count));
        if (!await ConfirmAsync(title, string.Join("\n", lines) + "\n\n" + Texts.Get("WriteBody"), Texts.Get("Write"))) return;

        var failed = await Task.Run(() =>
        {
            var left = new List<string>();
            foreach (var file in files)
            {
                try { FileWriter.Write(file, details, AppPaths.Originals, DateTime.Now); }
                // L'originale è rimasto com'era: si dice quale e si prosegue con le altre copie.
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { left.Add(Path.GetFileName(file)); }
            }
            if (left.Count == 0)
            {
                var written = files.Select(f => { using var stream = File.OpenRead(f); return Fingerprint.Compute(stream); }).Distinct().ToList();
                if (written.Count == 1) _library.Data.SetWritten(photo.Id, written[0]);
            }
            return left;
        });
        _library.RequestScan();
        if (failed.Count > 0) await TellAsync(Texts.Get("NotWrittenTitle"), Texts.Format("NotWrittenBody", string.Join(", ", failed)));
        else await TellAsync(Texts.Get("WrittenTitle"), Texts.Format("WrittenBody", AppPaths.Originals));
        // Solo dopo l'avviso: altrimenti Invio andrebbe alla foto che sta sotto.
        if (!Viewer.IsOpen) Gallery.Focus(FocusState.Programmatic);
    }

    private async Task ExportAsync(IReadOnlyList<PhotoItem> photos)
    {
        // I video sono già pronti da copiare così come sono: qui si esportano le foto.
        photos = photos.Where(p => !p.IsVideo).ToList();
        if (photos.Count == 0) return;
        // Una alla volta si scaricano da sole, all'apertura; tante insieme possono occupare molto spazio.
        var cloud = photos.Count(p => p.IsCloudOnly);
        if (cloud > 1 && !await ConfirmAsync(Texts.Format("DownloadTitle", Texts.Number(cloud)), Texts.Get("DownloadBody"), Texts.Get("Download"))) return;
        var items = photos.Select(p => new ExportItem(PathOf(p), Path.GetFileNameWithoutExtension(p.RelativePath), p.Edit, p.Rotation, p.TakenAt, _library!.Data.Details(p.Id))).ToList();
        await new ExportDialog(Root.XamlRoot, _settings, items, async () =>
            (await new FolderPicker(AppWindow.Id) { SuggestedStartLocation = PickerLocationId.PicturesLibrary }.PickSingleFolderAsync())?.Path).ShowAsync();
    }
}

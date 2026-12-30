using Lumen.App.Controls;
using Lumen.App.Services;
using Lumen.Core.Data;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace Lumen.App;

/// <summary>Ritoccare, esportare e confrontare.</summary>
public sealed partial class MainWindow
{
    private void PrepareEditor()
    {
        Viewer.EditRequested += Edit;
        Viewer.CompareRequested += (photos, index) => CompareWith(photos, index, index + 1 < photos.Count ? index + 1 : index - 1);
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

    private async Task ExportAsync(IReadOnlyList<PhotoItem> photos)
    {
        var items = photos.Select(p => new ExportItem(PathOf(p), Path.GetFileNameWithoutExtension(p.RelativePath), p.Edit, p.Rotation, p.TakenAt)).ToList();
        await new ExportDialog(Root.XamlRoot, _settings, items, async () =>
            (await new FolderPicker(AppWindow.Id) { SuggestedStartLocation = PickerLocationId.PicturesLibrary }.PickSingleFolderAsync())?.Path).ShowAsync();
    }
}

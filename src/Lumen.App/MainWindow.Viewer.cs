using Lumen.App.Services;
using Lumen.Core.Data;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;

namespace Lumen.App;

/// <summary>Il passaggio dalla griglia alla foto e ritorno.</summary>
public sealed partial class MainWindow
{
    private InputNonClientPointerSource? _titleBarPointer;

    private bool IsFullScreen => AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;

    private void PrepareViewer()
    {
        Gallery.OpenRequested += index =>
        {
            ShowViewer(Gallery.Photos, index);
        };
        Viewer.TitleBarChanged += LetClicksThrough;
        Viewer.FavoriteToggled += ToggleFavorite;
        Viewer.RotateRequested += photo => Rotate(new[] { photo });
        Viewer.DeleteRequested += photo => Run(() => DeletePhotosAsync(new[] { photo }));
        // Sulla barra del titolo il mouse lo segue Windows, non la foto.
        _titleBarPointer = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
        _titleBarPointer.PointerMoved += (_, _) => Viewer.Wake();
        Viewer.AlikeRequested += photo =>
        {
            if (IsFullScreen) SetFullScreen(false);
            Viewer.Close();
            ApplyTheme();
            LetClicksThrough();
            ShowAlike(photo);
        };
        Viewer.FullScreenRequested += () => SetFullScreen(!IsFullScreen);
        Viewer.CloseRequested += () =>
        {
            // Esc torna indietro di un passo alla volta: prima la finestra, poi la griglia.
            if (IsFullScreen)
            {
                SetFullScreen(false);
                if (Viewer.Photo is not null) return;
            }
            var last = Viewer.Photo;
            Viewer.Close();
            ApplyTheme();
            LetClicksThrough();
            Gallery.Return(last?.Id);
        };
    }

    /// <summary>Una foto chiesta da Esplora file. Se è nella libreria si apre con tutti i comandi, altrimenti si guarda e basta.</summary>
    public async void OpenFile(string file)
    {
        try
        {
            if (!Root.IsLoaded)
            {
                Root.Loaded += (_, _) => OpenFile(file);
                return;
            }
            if (_library is null) return;
            if (await Task.Run(() => _library.Data.PhotoAt(file)) is { } id)
            {
                var photos = await _library.LoadAsync(new());
                for (var i = 0; i < photos.Count; i++)
                {
                    if (photos[i].Id != id) continue;
                    _folders = _library.Folders().ToDictionary(f => f.Id, f => f.Path);
                    ShowViewer(photos, i);
                    return;
                }
            }
            var files = await Task.Run(() => Launch.Beside(file));
            // Numeri negativi: non possono coincidere con quelli di una foto della libreria.
            var outside = files.Select((path, i) => new PhotoItem(-1 - i, PhotoItem.Outside, path, null, default, 0, 0, false, false)).ToList();
            ShowViewer(outside, Math.Max(0, files.FindIndex(f => f.Equals(file, StringComparison.OrdinalIgnoreCase))));
        }
        catch (Exception e) { Log.Write(e); }
    }

    public void ComeForward()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } minimized) minimized.Restore();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);

    private void ShowViewer(IReadOnlyList<PhotoItem> photos, int index)
    {
        Viewer.Open(photos, index, _library!.Thumbnails, PathOf);
        ApplyTheme();
    }

    private void SetFullScreen(bool on)
    {
        AppWindow.SetPresenter(on ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
        Viewer.SetFullScreen(on);
        LetClicksThrough();
    }
}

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
            Viewer.Open(Gallery.Photos, index, _library!.Thumbnails, PathOf);
            ApplyTheme();
        };
        Viewer.TitleBarChanged += LetClicksThrough;
        Viewer.FavoriteToggled += ToggleFavorite;
        Viewer.RotateRequested += photo => Rotate(new[] { photo });
        Viewer.DeleteRequested += photo => Run(() => DeletePhotosAsync(new[] { photo }));
        // Sulla barra del titolo il mouse lo segue Windows, non la foto.
        _titleBarPointer = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
        _titleBarPointer.PointerMoved += (_, _) => Viewer.Wake();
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

    private void SetFullScreen(bool on)
    {
        AppWindow.SetPresenter(on ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
        Viewer.SetFullScreen(on);
        LetClicksThrough();
    }
}

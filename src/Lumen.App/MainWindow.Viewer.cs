using Microsoft.UI.Windowing;

namespace Lumen.App;

/// <summary>Il passaggio dalla griglia alla foto e ritorno.</summary>
public sealed partial class MainWindow
{
    private bool IsFullScreen => AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;

    private void PrepareViewer()
    {
        Gallery.OpenRequested += index =>
        {
            Viewer.Open(Gallery.Photos, index, _library!.Thumbnails, PathOf);
        };
        Viewer.TitleBarChanged += LetClicksThrough;
        Viewer.FavoriteToggled += ToggleFavorite;
        Viewer.FullScreenRequested += () => SetFullScreen(!IsFullScreen);
        Viewer.CloseRequested += () =>
        {
            // Esc torna indietro di un passo alla volta: prima la finestra, poi la griglia.
            if (IsFullScreen) { SetFullScreen(false); return; }
            var last = Viewer.Photo;
            Viewer.Close();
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

using Lumen.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace Lumen.App;

public partial class App : Application
{
    private MainWindow? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => Log.Write(e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            _window = new MainWindow();
            _window.Activate();
            if (Launch.File(Environment.GetCommandLineArgs().Skip(1)) is { } file) _window.OpenFile(file);
            AppInstance.GetCurrent().Activated += (_, e) =>
            {
                var asked = Launch.File(e);
                _window.DispatcherQueue.TryEnqueue(() => { _window.ComeForward(); if (asked is not null) _window.OpenFile(asked); });
            };
        }
        catch (Exception e)
        {
            // Senza questa riga Windows chiude l'app senza dire quale errore l'ha fermata.
            Log.Write(e);
            throw;
        }
    }
}

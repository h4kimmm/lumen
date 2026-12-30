using Lumen.App.Services;
using Microsoft.UI.Xaml;

namespace Lumen.App;

public partial class App : Application
{
    private Window? _window;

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
        }
        catch (Exception e)
        {
            // Senza questa riga Windows chiude l'app senza dire quale errore l'ha fermata.
            Log.Write(e);
            throw;
        }
    }
}

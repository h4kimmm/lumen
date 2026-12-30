using System.Runtime.InteropServices;
using Lumen.App.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace Lumen.App;

/// <summary>Una sola finestra: aprire una foto da Esplora file la mostra in LUMEN già aperto.</summary>
public static class Program
{
    [STAThread]
    private static void Main()
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        // La chiave comprende la libreria usata, così una prova automatica non finisce nella finestra vera.
        var main = AppInstance.FindOrRegisterForKey("LUMEN " + AppPaths.Root.ToUpperInvariant().Replace('\\', '/'));
        if (!main.IsCurrent)
        {
            AllowSetForegroundWindow(main.ProcessId);
            var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            // L'attesa va fatta fuori dal thread STA, che altrimenti si bloccherebbe da solo.
            Task.Run(() => main.RedirectActivationToAsync(activation).AsTask()).Wait(TimeSpan.FromSeconds(10));
            return;
        }
        Application.Start(start =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint process);
}

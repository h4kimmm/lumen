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

    private static void Try(string name, Action a) { try { a(); File.AppendAllText(AppPaths.LogFile, name + " ok\n"); } catch (Exception e) { File.AppendAllText(AppPaths.LogFile, name + " ERRORE " + e.GetType().Name + " " + e.Message + "\n" + e.StackTrace + "\n"); } }
    private void Diagnose()
    {
        Directory.CreateDirectory(AppPaths.Root);
        Try("gallery", () => new Controls.GalleryView());
        Try("rail", () => new Controls.TimelineRail());
        foreach (var k in new[] { "BodyText", "QuietText", "DayText", "MonthText", "HeartButton", "AccentButtonStyle", "DefaultListViewItemStyle", "SidebarIcon", "ActiveSidebarIcon" })
            Try(k, () => { var st = (Style)Resources[k]; });
        var x = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "MainWindow.txt"));
        x = System.Text.RegularExpressions.Regex.Replace(x, " (Click|SelectionChanged|x:Uid)=\"[^\"]*\"", "");
        x = System.Text.RegularExpressions.Regex.Replace(x, "<controls:[^>]*/>", "");
        var ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";
        var i = x.IndexOf("<Grid x:Name=\"Root\""); var j = x.LastIndexOf("</Window>");
        var body = x[i..j].Replace("<Grid x:Name=\"Root\"", "<Grid " + ns + " x:Name=\"Root\"");
        Try("finestra", () => Microsoft.UI.Xaml.Markup.XamlReader.Load(body));
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(x[i..j], @"^        <(\w+).*?(^        </\1>|/>\r?$)", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.Singleline))
            if (!m.Value.Contains("Definitions")) Try(m.Value[..Math.Min(60, m.Value.Length)].Trim(), () => Microsoft.UI.Xaml.Markup.XamlReader.Load("<Grid " + ns + ">" + m.Value + "</Grid>"));
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            Diagnose();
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

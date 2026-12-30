using Lumen.App.Services;
using Lumen.Core.Data;
using Lumen.Core.Search;
using Lumen.Core.Vision;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Lumen.App;

/// <summary>Ciò che LUMEN riconosce nelle foto: risultati per contenuto, foto simili, colori.</summary>
public sealed partial class MainWindow
{
    private PhotoList? _found;

    private void PrepareAnalysis()
    {
        var analysis = _library!.Analysis;
        analysis.Progressed += () =>
        {
            ShowAvailable();
            ShowStatus();
            SettingsPage.ShowAnalysis();
        };
        analysis.Finished += () => { if (UsesAnalysis) Refresh(); };
        ShowAvailable();

        void ShowAvailable()
        {
            Viewer.CanFindAlike = analysis.IsAvailable;
            if (analysis.IsAvailable) SearchBox.PlaceholderText = Texts.Get("DescribeHint");
        }
    }

    /// <summary>Se le foto mostrate dipendono da quante ne sono state analizzate.</summary>
    private bool UsesAnalysis => _search.Length > 0 || _destination.Place == Place.Alike || _also.Any(r => r.Kind == RuleKind.Color);

    private void ShowStatus()
    {
        if (_library is null || _destination.IsList && _search.Length == 0) return;
        var analysis = _library.Analysis;
        var partial = analysis.IsAvailable && UsesAnalysis && !analysis.Progress.IsComplete;
        Status.Text = partial ? Texts.Analysed(analysis) : _library.IsScanning ? Texts.Get("Scanning") : "";
        Progress.IsActive = _library.IsScanning || partial && !analysis.IsPaused;
    }

    private void ShowAlike(PhotoItem photo)
    {
        _focusGallery = true;
        Go(new(Place.Alike, photo.Id, Name: Path.GetFileName(photo.RelativePath)));
    }

    private string Recognized(PhotoList found)
    {
        if (_search.Length == 0) return found.Seen switch { 0 => Texts.Get("AlikeNone"), 1 => Texts.Get("AlikeOne"), var many => Texts.Format("AlikeMany", Texts.Number(many)) };
        var all = Texts.Photos(found.Photos.Count);
        return found.Seen == found.Photos.Count ? Texts.Format("SeenAll", all) : Texts.Format("SeenSome", all, Texts.Number(found.Seen));
    }

    /// <summary>Il colore uguale allo sfondo del menu si disegna come un cerchio vuoto: bianco sul chiaro, nero sullo scuro.</summary>
    private FontIcon Swatch(NamedColor color)
    {
        var icon = new FontIcon { Glyph = color == (Root.ActualTheme == ElementTheme.Dark ? NamedColor.Black : NamedColor.White) ? "\uEA3A" : "\uEA3B" };
        if (color is not (NamedColor.White or NamedColor.Black)) icon.Foreground = new SolidColorBrush(color switch
        {
            NamedColor.Red => Color.FromArgb(255, 214, 48, 49),
            NamedColor.Orange => Color.FromArgb(255, 240, 132, 30),
            NamedColor.Yellow => Color.FromArgb(255, 240, 200, 40),
            NamedColor.Green => Color.FromArgb(255, 62, 152, 70),
            NamedColor.Azure => Color.FromArgb(255, 98, 184, 232),
            NamedColor.Blue => Color.FromArgb(255, 38, 84, 184),
            NamedColor.Purple => Color.FromArgb(255, 132, 70, 180),
            NamedColor.Pink => Color.FromArgb(255, 240, 140, 176),
            NamedColor.Brown => Color.FromArgb(255, 128, 82, 48),
            _ => Color.FromArgb(255, 138, 138, 142),
        });
        return icon;
    }
}

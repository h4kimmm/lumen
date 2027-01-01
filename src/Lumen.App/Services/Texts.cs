using System.Globalization;
using Lumen.Core.Scanning;
using Microsoft.Windows.ApplicationModel.Resources;

namespace Lumen.App.Services;

public static class Texts
{
    private static readonly ResourceLoader Loader = new();
    // L'interfaccia è in italiano: anche date e numeri, qualunque sia la lingua di Windows.
    private static readonly CultureInfo Italian = CultureInfo.GetCultureInfo("it-IT");

    public static string Get(string key) => Loader.GetString(key);
    public static string Format(string key, params object[] args) => string.Format(Italian, Get(key), args);
    public static string Month(DateOnly date) => Capital(date.ToString("MMMM yyyy", Italian));
    public static string MonthName(DateTime time) => Capital(time.ToString("MMMM", Italian));
    public static string Day(DateOnly date) => Capital(date.ToString("dddd d", Italian));
    public static string Moment(DateTime time) => time.ToString("d MMM yyyy, HH:mm", Italian);
    public static string Decimal(double value) => value.ToString("0.#", Italian);
    public static string Exposure(double seconds) => seconds < 0.3 ? $"1/{Math.Round(1 / seconds).ToString("0", Italian)} s" : $"{Decimal(seconds)} s";
    public static string Chosen(int count) => count == 1 ? Get("ChosenOne") : Format("Chosen", Number(count));
    public static string Deleted(DateTime time) => (DateTime.Today - time.Date).Days switch
    {
        0 => Get("DeletedToday"),
        1 => Get("DeletedYesterday"),
        _ => Format("DeletedOn", time.ToString(time.Year == DateTime.Today.Year ? "d MMMM" : "d MMMM yyyy", Italian)),
    };
    public static string FileSize(long bytes) => bytes >= 1 << 20
        ? (bytes / 1048576.0).ToString("N1", Italian) + " MB"
        : Math.Max(1, bytes / 1024).ToString("N0", Italian) + " KB";
    public static string PhotoFormat(string path) => Path.GetExtension(path).TrimStart('.').ToUpperInvariant() switch
    {
        "JPG" or "JPEG" => "JPEG",
        "WEBP" => "WebP",
        "HEIF" or "HEIC" => "HEIC",
        var other => PhotoFormats.IsRaw(path) ? "RAW " + other : other,
    };
    public static string Number(int value) => value.ToString("N0", Italian);
    /// <summary>Se nella libreria ci sono video: allora un conteggio senza altri dettagli parla di elementi, non di foto.</summary>
    public static bool HasVideos { get; set; }
    public static string Photos(int count) => HasVideos ? One(count, "ItemCount") : One(count, "PhotoCount");
    /// <summary>"12 foto", "1 video" o "12 foto e 1 video".</summary>
    public static string Photos(int photos, int videos) => videos == 0 ? One(photos, "PhotoCount")
        : photos == 0 ? One(videos, "VideoCount") : Format("PhotosAndVideos", One(photos, "PhotoCount"), One(videos, "VideoCount"));
    public static string Photos(IEnumerable<string> names)
    {
        var (all, videos) = (0, 0);
        foreach (var name in names) { all++; if (PhotoFormats.IsVideo(name)) videos++; }
        return Photos(all - videos, videos);
    }
    public static string Photos(IEnumerable<Lumen.Core.Data.PhotoItem> photos) => Photos(photos.Select(p => p.RelativePath));
    private static string One(int count, string key) => count == 1 ? Get(key + "One") : Format(key + "Many", Number(count));

    /// <summary>La durata di un video: anche il più breve dura almeno un secondo.</summary>
    public static string Lasting(TimeSpan time) => Length(TimeSpan.FromSeconds(Math.Max(1, Math.Round(time.TotalSeconds))));
    /// <summary>"0:07", "12:30" o "1:02:30".</summary>
    public static string Length(TimeSpan time) => time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);

    public static string Analysed(PhotoAnalysis analysis) => Format(analysis.IsPaused ? "AnalysedPaused" : "Analysed", Number(analysis.Progress.Done), Number(analysis.Progress.Total));

    private static string Capital(string text) => char.ToUpper(text[0], Italian) + text[1..];
}

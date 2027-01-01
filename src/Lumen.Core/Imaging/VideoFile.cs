using System.Globalization;
using System.Text.RegularExpressions;
using MetadataExtractor;
using MetadataExtractor.Formats.Avi;
using MetadataExtractor.Formats.Mkv;
using MetadataExtractor.Formats.QuickTime;
using Directory = MetadataExtractor.Directory;

namespace Lumen.Core.Imaging;

/// <summary>Ciò che un video dice di sé. Larghezza e altezza sono quelle viste a schermo, 0 se sconosciute.</summary>
/// <param name="TakenAt">Nell'ora del posto in cui è stato girato, quando il telefono la registra; altrimenti nell'ora del PC.</param>
/// <param name="IsMotion">È la parte in movimento di una Live Photo dell'iPhone.</param>
public sealed record VideoDetails(
    DateTime? TakenAt = null, int Width = 0, int Height = 0, TimeSpan? Duration = null, string? Make = null, string? Model = null,
    double? Latitude = null, double? Longitude = null, bool IsMotion = false)
{
    public bool IsComplete => Width > 0 && Height > 0 && Duration is not null;

    /// <summary>Ciò che manca qui, preso dall'altro.</summary>
    public VideoDetails Or(VideoDetails? other) => other is null ? this : this with
    {
        TakenAt = TakenAt ?? other.TakenAt, Duration = Duration ?? other.Duration, Make = Make ?? other.Make, Model = Model ?? other.Model,
        Width = Width > 0 && Height > 0 ? Width : other.Width, Height = Width > 0 && Height > 0 ? Height : other.Height,
    };
}

public static partial class VideoFile
{
    // Prima non c'erano video digitali: il 1904 e il 1970 sono gli zeri dei formati, non date vere.
    private static readonly DateTime Earliest = new(1985, 1, 1);

    /// <summary>Legge solo le intestazioni, mai tutto il video. Ciò che il file non dice resta vuoto.</summary>
    public static VideoDetails Read(Stream stream)
    {
        IReadOnlyList<Directory> directories;
        try { directories = ImageMetadataReader.ReadMetadata(stream); }
        catch (Exception e) when (e is ImageProcessingException or MetadataException or IOException or ArgumentException
                                      or IndexOutOfRangeException or OverflowException or NotSupportedException) { return new(); }

        var found = new VideoDetails();
        foreach (var directory in directories)
            found = directory switch
            {
                QuickTimeMovieHeaderDirectory movie => found with
                {
                    TakenAt = found.TakenAt ?? Utc(movie, QuickTimeMovieHeaderDirectory.TagCreated),
                    Duration = movie.GetObject(QuickTimeMovieHeaderDirectory.TagDuration) is TimeSpan length ? Sane(length) : found.Duration,
                },
                QuickTimeTrackHeaderDirectory track => Sized(found, track, QuickTimeTrackHeaderDirectory.TagWidth, QuickTimeTrackHeaderDirectory.TagHeight,
                    track.TryGetInt32(QuickTimeTrackHeaderDirectory.TagRotation, out var turn) && turn % 180 != 0),
                AviDirectory avi => Sized(found, avi, AviDirectory.TagWidth, AviDirectory.TagHeight, false) with
                {
                    TakenAt = AviDate(avi.GetString(AviDirectory.TagDateTimeOriginal)),
                    Duration = TimeSpan.TryParse(avi.GetString(AviDirectory.TagDuration), CultureInfo.InvariantCulture, out var length) ? Sane(length) : null,
                },
                MkvVideoDirectory mkv => Sized(found, mkv, MkvVideoDirectory.TagPixelWidth, MkvVideoDirectory.TagPixelHeight, false),
                MkvSegmentDirectory segment => found with
                {
                    TakenAt = found.TakenAt ?? Utc(segment, MkvSegmentDirectory.TagDateUtc),
                    Duration = segment.TryGetDouble(MkvSegmentDirectory.TagDurationSeconds, out var seconds) && seconds is > 0 and < 1e6 ? Sane(TimeSpan.FromSeconds(seconds)) : null,
                },
                _ => found,
            };
        // I telefoni Apple scrivono qui anche l'ora del posto, che vale più di quella universale.
        foreach (var apple in directories.OfType<QuickTimeMetadataHeaderDirectory>())
        {
            string? Text(int tag) => MetadataReader.Clean(apple.GetString(tag));
            var place = Location().Match(Text(QuickTimeMetadataHeaderDirectory.TagGpsLocation) ?? "");
            // Zero e zero è un GPS senza segnale, non un punto nell'Atlantico.
            var known = place.Success && (Number(place.Groups[1]) != 0 || Number(place.Groups[2]) != 0);
            found = found with
            {
                TakenAt = AppleDate(apple) ?? found.TakenAt,
                Make = Text(QuickTimeMetadataHeaderDirectory.TagMake) ?? found.Make, Model = Text(QuickTimeMetadataHeaderDirectory.TagModel) ?? found.Model,
                Latitude = known ? Number(place.Groups[1]) : found.Latitude, Longitude = known ? Number(place.Groups[2]) : found.Longitude,
                IsMotion = found.IsMotion || Text(QuickTimeMetadataHeaderDirectory.TagContentIdentifier) is not null,
            };
        }
        return found;

        static double Number(Group group) => double.Parse(group.Value, CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"^([+-]\d+(?:\.\d+)?)([+-]\d+(?:\.\d+)?)")]
    private static partial Regex Location();

    private static VideoDetails Sized(VideoDetails found, Directory from, int widthTag, int heightTag, bool turned)
    {
        // Le tracce audio hanno misura zero.
        if (found.Width > 0 || !from.TryGetInt32(widthTag, out var width) || !from.TryGetInt32(heightTag, out var height) || width <= 0 || height <= 0) return found;
        return found with { Width = turned ? height : width, Height = turned ? width : height };
    }

    private static DateTime? Utc(Directory from, int tag) =>
        from.TryGetDateTime(tag, out var time) ? Sane(DateTime.SpecifyKind(time, DateTimeKind.Utc).ToLocalTime()) : null;

    private static DateTime? AppleDate(Directory from) => from.GetObject(QuickTimeMetadataHeaderDirectory.TagCreationDate) switch
    {
        DateTimeOffset time => Sane(time.DateTime),
        DateTime time => Sane(time),
        string text when DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var time) => Sane(time.DateTime),
        _ => null,
    };

    /// <summary>"MON SEP 10 20:52:00 2012", sempre nell'ora della fotocamera.</summary>
    private static DateTime? AviDate(string? text) => DateTime.TryParseExact(MetadataReader.Clean(text), ["ddd MMM dd HH:mm:ss yyyy", "ddd MMM d HH:mm:ss yyyy", "yyyy:MM:dd HH:mm:ss"],
        CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var time) ? Sane(time) : null;

    private static DateTime? Sane(DateTime time) => time > Earliest && time < DateTime.Now.AddDays(1) ? DateTime.SpecifyKind(time, DateTimeKind.Unspecified) : null;
    private static TimeSpan? Sane(TimeSpan length) => length > TimeSpan.Zero && length < TimeSpan.FromDays(7) ? length : null;
}

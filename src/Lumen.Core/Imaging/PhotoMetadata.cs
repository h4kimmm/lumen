using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Heif;
using MetadataExtractor.Formats.Jpeg;
using MetadataExtractor.Formats.Png;
using MetadataExtractor.Formats.WebP;
using Directory = MetadataExtractor.Directory;

namespace Lumen.Core.Imaging;

/// <summary>Larghezza e altezza sono quelle viste a schermo, dopo la rotazione. Valgono 0 se sconosciute.</summary>
/// <param name="Duration">Solo per i video.</param>
/// <param name="IsMotion">La parte in movimento di una Live Photo dell'iPhone.</param>
public sealed record PhotoMetadata(DateTime TakenAt, int Width, int Height, string? CameraMake = null, string? CameraModel = null,
    TimeSpan? Duration = null, bool IsMotion = false);

public static class MetadataReader
{
    // La fotografia più antica conosciuta è del 1826: date precedenti sono errori della fotocamera.
    private static readonly DateTime Earliest = new(1826, 1, 1);

    /// <summary>I dati di una foto o di un video, secondo il nome del file.</summary>
    /// <param name="videoFallback">Chiede a Windows ciò che l'intestazione di un video non dice.</param>
    public static PhotoMetadata Read(Stream stream, string name, DateTime fallbackDate, Func<VideoDetails?>? videoFallback = null)
    {
        if (!Scanning.PhotoFormats.IsVideo(name)) return Read(stream, fallbackDate, Scanning.PhotoFormats.IsRaw(name));
        var video = VideoFile.Read(stream);
        if (!video.IsComplete) video = video.Or(videoFallback?.Invoke());
        return new(video.TakenAt ?? fallbackDate, video.Width, video.Height, video.Make, video.Model, video.Duration, video.IsMotion);
    }

    /// <param name="isRaw">Per i RAW misure e ciò che manca arrivano da LibRaw: l'EXIF descrive spesso solo l'anteprima.</param>
    public static PhotoMetadata Read(Stream stream, DateTime fallbackDate, bool isRaw = false)
    {
        var (found, date) = Read(stream);
        var read = found with { TakenAt = date ?? fallbackDate };
        if (!isRaw) return read;
        stream.Position = 0;
        using var raw = RawPhoto.Open(stream);
        return raw is null ? read with { Width = 0, Height = 0 }
            : new(date ?? raw.TakenAt ?? fallbackDate, raw.Width, raw.Height, read.CameraMake ?? raw.Make, read.CameraModel ?? raw.Model);
    }

    private static (PhotoMetadata Found, DateTime? TakenAt) Read(Stream stream)
    {
        IReadOnlyList<Directory> directories;
        try
        {
            directories = ImageMetadataReader.ReadMetadata(stream);
        }
        catch (Exception e) when (e is ImageProcessingException or MetadataException or IOException or ArgumentException
                                      or IndexOutOfRangeException or OverflowException or NotSupportedException)
        {
            return (new(default, 0, 0), null);
        }

        var main = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
        var (width, height) = Size(directories, main);
        return (new(default, width, height, Clean(main?.GetString(ExifDirectoryBase.TagMake)), Clean(main?.GetString(ExifDirectoryBase.TagModel))), TakenAt(directories, main));
    }

    private static DateTime? TakenAt(IReadOnlyList<Directory> directories, ExifIfd0Directory? main)
    {
        var details = directories.OfType<ExifSubIfdDirectory>().ToList();
        var candidates = details.Select(d => Date(d, ExifDirectoryBase.TagDateTimeOriginal))
            .Concat(details.Select(d => Date(d, ExifDirectoryBase.TagDateTimeDigitized)))
            .Append(main is null ? null : Date(main, ExifDirectoryBase.TagDateTime));
        return candidates.FirstOrDefault(d => d > Earliest && d < DateTime.Now.AddDays(1));

        static DateTime? Date(Directory d, int tag) => d.TryGetDateTime(tag, out var value) ? value : null;
    }

    private static (int, int) Size(IReadOnlyList<Directory> directories, ExifIfd0Directory? main)
    {
        int w = 0, h = 0;
        var turned = main is not null && main.TryGetInt32(ExifDirectoryBase.TagOrientation, out var o) && o is >= 5 and <= 8;
        foreach (var directory in directories)
        {
            switch (directory)
            {
                case JpegDirectory jpeg: Take(jpeg, JpegDirectory.TagImageWidth, JpegDirectory.TagImageHeight); break;
                case PngDirectory png: Take(png, PngDirectory.TagImageWidth, PngDirectory.TagImageHeight); break;
                case WebPDirectory webp: Take(webp, WebPDirectory.TagImageWidth, WebPDirectory.TagImageHeight); break;
                case HeicImagePropertiesDirectory heic:
                    Take(heic, HeicImagePropertiesDirectory.TagImageWidth, HeicImagePropertiesDirectory.TagImageHeight);
                    // Nei file HEIC comanda la rotazione del contenitore, non quella EXIF.
                    turned = heic.TryGetInt32(HeicImagePropertiesDirectory.TagRotation, out var r) && r is 1 or 3 or 90 or 270;
                    break;
            }
            if (w > 0 && h > 0) break;
        }
        return turned ? (h, w) : (w, h);

        void Take(Directory d, int widthTag, int heightTag)
        {
            if (d.TryGetInt32(widthTag, out var dw) && d.TryGetInt32(heightTag, out var dh) && dw > 0 && dh > 0) (w, h) = (dw, dh);
        }
    }

    internal static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value?.Trim('\0', ' ')) ? null : value.Trim('\0', ' ');
}

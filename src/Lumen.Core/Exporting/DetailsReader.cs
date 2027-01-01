using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using Lumen.Core.Imaging;

namespace Lumen.Core.Exporting;

public static class DetailsReader
{
    /// <summary>I dati dell'originale che seguono la foto esportata.</summary>
    /// <param name="takenAt">La data che LUMEN mostra.</param>
    public static PhotoDetails Read(Stream stream, DateTime? takenAt, bool isRaw = false)
    {
        var details = Read(stream, takenAt);
        if (!isRaw) return details;
        var raw = RawPhoto.ShotIn(stream);
        var shot = new ShotDetails(null, details.Lens, details.FocalLength, details.Aperture, details.Exposure, details.Iso).Or(raw);
        return details with { Model = details.Model ?? raw?.Camera, Lens = shot.Lens, FocalLength = shot.FocalLength, Aperture = shot.Aperture, Exposure = shot.Exposure, Iso = shot.Iso };
    }

    private static PhotoDetails Read(Stream stream, DateTime? takenAt)
    {
        IReadOnlyList<MetadataExtractor.Directory> directories;
        try { directories = ImageMetadataReader.ReadMetadata(stream); }
        catch (Exception e) when (e is ImageProcessingException or MetadataException or IOException or ArgumentException
                                      or IndexOutOfRangeException or OverflowException or NotSupportedException) { return new(takenAt); }
        var shot = ShotDetails.From(directories);
        var main = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
        var place = directories.OfType<GpsDirectory>().Select(g => g.TryGetGeoLocation(out var at) && !at.IsZero ? at : (GeoLocation?)null).FirstOrDefault(g => g is not null);
        string? Text(int tag) => MetadataReader.Clean(main?.GetString(tag));
        return new(takenAt, Text(ExifDirectoryBase.TagMake), Text(ExifDirectoryBase.TagModel), shot.Lens, shot.FocalLength, shot.Aperture, shot.Exposure, shot.Iso,
            place?.Latitude, place?.Longitude, Text(ExifDirectoryBase.TagImageDescription), Text(ExifDirectoryBase.TagArtist));
    }
}

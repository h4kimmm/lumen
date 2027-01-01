using MetadataExtractor;
using MetadataExtractor.Formats.Exif;

namespace Lumen.Core.Imaging;

/// <summary>Come è stata scattata la foto, per quanto il file ne dice.</summary>
/// <param name="Exposure">In secondi.</param>
public sealed record ShotDetails(string? Camera, string? Lens, double? FocalLength, double? Aperture, double? Exposure, int? Iso)
{
    public bool IsEmpty => this == new ShotDetails(null, null, null, null, null, null);

    public static ShotDetails Read(Stream stream, bool isRaw = false)
    {
        var shot = Read(stream);
        return isRaw ? shot.Or(RawPhoto.ShotIn(stream)) : shot;
    }

    /// <summary>Ciò che manca qui, preso dall'altro.</summary>
    internal ShotDetails Or(ShotDetails? other) => other is null ? this
        : new(Camera ?? other.Camera, Lens ?? other.Lens, FocalLength ?? other.FocalLength, Aperture ?? other.Aperture, Exposure ?? other.Exposure, Iso ?? other.Iso);

    private static ShotDetails Read(Stream stream)
    {
        var empty = new ShotDetails(null, null, null, null, null, null);
        IReadOnlyList<MetadataExtractor.Directory> directories;
        try { directories = ImageMetadataReader.ReadMetadata(stream); }
        catch (Exception e) when (e is ImageProcessingException or MetadataException or IOException or ArgumentException
                                      or IndexOutOfRangeException or OverflowException or NotSupportedException) { return empty; }
        return From(directories);
    }

    internal static ShotDetails From(IReadOnlyList<MetadataExtractor.Directory> directories)
    {
        var main = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
        var details = directories.OfType<ExifSubIfdDirectory>().ToList();
        return new ShotDetails(
            Name(MetadataReader.Clean(main?.GetString(ExifDirectoryBase.TagMake)), MetadataReader.Clean(main?.GetString(ExifDirectoryBase.TagModel))),
            details.Select(d => MetadataReader.Clean(d.GetString(ExifDirectoryBase.TagLensModel))).FirstOrDefault(l => l is not null),
            Number(ExifDirectoryBase.TagFocalLength), Number(ExifDirectoryBase.TagFNumber), Number(ExifDirectoryBase.TagExposureTime),
            Number(ExifDirectoryBase.TagIsoEquivalent) is { } iso and < int.MaxValue ? (int)iso : null);

        // Zero o un valore impossibile vuol dire che la fotocamera non lo sapeva.
        double? Number(int tag)
        {
            foreach (var d in details)
                if (d.TryGetDouble(tag, out var value) && double.IsFinite(value) && value > 0) return Math.Round(value, 6);
            return null;
        }
    }

    /// <summary>Molte fotocamere ripetono la marca nel modello: "Canon" e "Canon EOS R6".</summary>
    internal static string? Name(string? make, string? model) =>
        model is null ? make : make is null || model.StartsWith(make.Split(' ')[0], StringComparison.OrdinalIgnoreCase) ? model : $"{make} {model}";
}

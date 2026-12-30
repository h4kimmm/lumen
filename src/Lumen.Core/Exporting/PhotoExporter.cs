using System.Runtime.InteropServices;
using Lumen.Core.Editing;
using Lumen.Core.Imaging;
using SkiaSharp;

namespace Lumen.Core.Exporting;

public enum ExportFormat { Jpeg, Png, WebP, Tiff }

/// <summary>Crea un file nuovo da una foto già ritoccata. Non sovrascrive mai nulla.</summary>
public static class PhotoExporter
{
    public const int WebPLimit = 16383;

    public static string Extension(ExportFormat format) => format switch { ExportFormat.Jpeg => ".jpg", ExportFormat.Png => ".png", ExportFormat.WebP => ".webp", _ => ".tif" };
    public static bool HasQuality(ExportFormat format) => format is ExportFormat.Jpeg or ExportFormat.WebP;

    /// <summary>Quanto ridurre la foto già in lettura, perché una volta ritagliata il lato lungo sia al massimo questo.</summary>
    public static double ScaleFor(int width, int height, PhotoEdit? edit, int? maxSide)
    {
        var (w, h) = (edit ?? PhotoEdit.None).OutputSize(width, height);
        return maxSide is { } max && Math.Max(w, h) > max ? (double)max / Math.Max(w, h) : 1;
    }

    /// <param name="quality">Da 1 a 100, per JPEG e WebP.</param>
    /// <param name="details">I dati da scrivere nel file, o null per non scriverne.</param>
    public static byte[] Encode(Pixels photo, ExportFormat format, int quality, PhotoDetails? details)
    {
        if (format == ExportFormat.WebP && Math.Max(photo.Width, photo.Height) > WebPLimit)
            throw new NotSupportedException($"WebP arriva a {WebPLimit} pixel per lato.");
        if (format is ExportFormat.Jpeg or ExportFormat.Tiff) photo = OnWhite(photo);
        if (format == ExportFormat.Tiff) return TiffWriter.Encode(photo, details);

        var opaque = format == ExportFormat.Jpeg || !HasTransparency(photo);
        var info = new SKImageInfo(photo.Width, photo.Height, SKColorType.Bgra8888, opaque ? SKAlphaType.Opaque : SKAlphaType.Unpremul, SKColorSpace.CreateSrgb());
        var pin = GCHandle.Alloc(photo.Bgra, GCHandleType.Pinned);
        try
        {
            using var pixels = new SKPixmap(info, pin.AddrOfPinnedObject(), photo.Width * 4);
            using var data = format switch
            {
                // Con qualità alta si tiene anche tutto il dettaglio del colore.
                ExportFormat.Jpeg => pixels.Encode(new SKJpegEncoderOptions(quality, quality >= 90 ? SKJpegEncoderDownsample.Downsample444 : SKJpegEncoderDownsample.Downsample420, SKJpegEncoderAlphaOption.Ignore)),
                ExportFormat.WebP => pixels.Encode(new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossy, quality)),
                _ => pixels.Encode(SKPngEncoderOptions.Default),
            } ?? throw new IOException("La foto non si può convertire in questo formato.");
            var bytes = data.ToArray();
            return details is null ? bytes : ExifBlock.Insert(bytes, format, ExifBlock.Build(details), photo.Width, photo.Height);
        }
        finally { pin.Free(); }
    }

    /// <summary>Scrive il file con un nome provvisorio e lo rinomina solo quando è completo.</summary>
    /// <param name="name">Senza estensione. Se è già usato diventa "nome (2)".</param>
    /// <returns>Il percorso del file creato.</returns>
    public static string Save(byte[] image, string directory, string name, ExportFormat format)
    {
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, $".{Guid.NewGuid():N}.lumen");
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                file.Write(image);
                file.Flush(flushToDisk: true);
            }
            for (var n = 1; ; n++)
            {
                var path = Path.Combine(directory, (n == 1 ? name : $"{name} ({n})") + Extension(format));
                if (File.Exists(path) || Directory.Exists(path)) continue;
                try
                {
                    File.Move(temp, path);
                    return path;
                }
                // Qualcun altro ha preso il nome un attimo prima.
                catch (IOException) when (File.Exists(path)) { }
            }
        }
        finally { File.Delete(temp); }
    }

    /// <summary>Toglie da un nome ciò che Windows non accetta. Null se non resta nulla.</summary>
    public static string? SafeName(string name)
    {
        var clean = new string([.. name.Where(c => c >= ' ' && !"<>:\"/\\|?*".Contains(c))]).Trim().TrimEnd('.', ' ');
        string[] reserved = ["CON", "PRN", "AUX", "NUL"];
        var stem = clean.Split('.')[0].ToUpperInvariant();
        if (reserved.Contains(stem) || stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3])) clean = "_" + clean;
        return clean.Length == 0 ? null : clean.Length > 180 ? clean[..180] : clean;
    }

    private static bool HasTransparency(Pixels photo)
    {
        for (var i = 3; i < photo.Bgra.Length; i += 4) if (photo.Bgra[i] != 255) return true;
        return false;
    }

    private static Pixels OnWhite(Pixels photo)
    {
        if (!HasTransparency(photo)) return photo;
        var result = (byte[])photo.Bgra.Clone();
        for (var i = 0; i < result.Length; i += 4)
        {
            var alpha = result[i + 3];
            for (var c = 0; c < 3; c++) result[i + c] = (byte)((result[i + c] * alpha + 255 * (255 - alpha) + 127) / 255);
            result[i + 3] = 255;
        }
        return photo with { Bgra = result };
    }
}

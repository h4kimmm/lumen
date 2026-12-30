using System.Security.Cryptography;
using Lumen.Core.Exporting;
using Lumen.Core.Imaging;

namespace Lumen.Core.Writing;

/// <summary>
/// L'unico punto di LUMEN che cambia un originale, e solo su comando: copia di sicurezza, file provvisorio
/// controllato, sostituzione in un passaggio. Se qualcosa non torna, l'originale resta com'era.
/// </summary>
public static class FileWriter
{
    /// <summary>In un file HEIC i dati sono intrecciati alla foto: scriverli in sicurezza richiede altro.</summary>
    public static bool CanWrite(string path) => Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp";

    /// <param name="backups">La cartella delle copie di sicurezza.</param>
    /// <returns>Il percorso della copia di sicurezza.</returns>
    /// <exception cref="InvalidDataException">Il file ha una struttura che LUMEN non sa cambiare senza rischi.</exception>
    public static string Write(string path, FileDetails details, string backups, DateTime now)
    {
        if (!CanWrite(path)) throw new InvalidDataException("Formato non adatto alla scrittura.");
        var before = new FileInfo(path);
        var original = File.ReadAllBytes(path);
        var changed = PhotoContainer.Write(original, details);
        Check(original, changed, details);

        var backup = Backup(path, original, backups, now);
        var temp = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.lumen");
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                file.Write(changed);
                file.Flush(flushToDisk: true);
            }
            if (!File.ReadAllBytes(temp).AsSpan().SequenceEqual(changed)) throw new IOException("Il disco non ha scritto il file correttamente.");
            File.SetCreationTimeUtc(temp, before.CreationTimeUtc);
            // Una foto senza data di scatto si ordina con quella del file: dev'essere la stessa, o salterebbe a oggi.
            // Il secondo in più fa capire a LUMEN e ai programmi di copia che il file è cambiato.
            File.SetLastWriteTimeUtc(temp, before.LastWriteTimeUtc.AddSeconds(1));
            // Un altro programma può averlo salvato mentre si lavorava: le sue modifiche contano di più.
            before.Refresh();
            if (before.Length != original.Length || !File.ReadAllBytes(path).AsSpan().SequenceEqual(original)) throw new IOException("Il file è cambiato nel frattempo.");
            Replace(temp, path);
        }
        finally { File.Delete(temp); }
        return backup;
    }

    /// <summary>Un antivirus o un'anteprima tengono spesso il file aperto per un attimo: si riprova per circa un secondo.</summary>
    private static void Replace(string temp, string path)
    {
        for (var left = 5; ; left--)
        {
            try { File.Replace(temp, path, null); return; }
            catch (Exception e) when (left > 0 && File.Exists(temp) && e is (IOException or UnauthorizedAccessException)) { Thread.Sleep(200); }
        }
    }

    /// <summary>La foto dev'essere la stessa byte per byte, e i dati nuovi devono potersi rileggere.</summary>
    private static void Check(byte[] original, byte[] changed, FileDetails details)
    {
        if (!PhotoContainer.Rest(original).AsSpan().SequenceEqual(PhotoContainer.Rest(changed))) throw new InvalidDataException("La foto sarebbe cambiata.");
        var (old, read) = (MetadataReader.Read(new MemoryStream(original), default), MetadataReader.Read(new MemoryStream(changed), default));
        var written = DetailsReader.Read(new MemoryStream(changed), null);
        if ((read.Width, read.Height, read.CameraMake, read.CameraModel) != (old.Width, old.Height, old.CameraMake, old.CameraModel)
            || details.TakenAt is { } date && Math.Abs((read.TakenAt - date).TotalSeconds) >= 1
            || details.Latitude is { } latitude && Math.Abs(written.Latitude.GetValueOrDefault() - latitude) > 0.0001
            || details.Longitude is { } longitude && Math.Abs(written.Longitude.GetValueOrDefault() - longitude) > 0.0001
            || details.Author is { Length: > 0 } author && written.Author != author.Trim()
            || details.Description is { Length: > 0 } text && written.Description != text.Trim())
            throw new InvalidDataException("I dati scritti non si rileggono correttamente.");
    }

    private static string Backup(string path, byte[] original, string backups, DateTime now)
    {
        var folder = Path.Combine(backups, now.ToString("yyyy-MM-dd"));
        Directory.CreateDirectory(folder);
        var (name, extension) = (Path.GetFileNameWithoutExtension(path), Path.GetExtension(path));
        for (var n = 1; ; n++)
        {
            var copy = Path.Combine(folder, (n == 1 ? name : $"{name} ({n})") + extension);
            if (File.Exists(copy)) continue;
            File.Copy(path, copy);
            if (!SHA256.HashData(File.ReadAllBytes(copy)).AsSpan().SequenceEqual(SHA256.HashData(original))) throw new IOException("La copia di sicurezza non è uguale all'originale.");
            return copy;
        }
    }
}

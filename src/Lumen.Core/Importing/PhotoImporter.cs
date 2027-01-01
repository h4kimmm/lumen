using System.Security.Cryptography;
using Lumen.Core.Imaging;
using Lumen.Core.Scanning;

namespace Lumen.Core.Importing;

/// <summary>Una foto che si può importare.</summary>
/// <param name="Key">Il percorso del file, o il nome con cui il telefono la riconosce.</param>
/// <param name="Known">È già in LUMEN.</param>
public sealed record ImportItem(string Key, string Name, long Size, DateTime TakenAt, string? Fingerprint, bool Known);

/// <param name="Kept">Copiate, ma rimaste anche all'origine benché si volesse spostarle.</param>
public sealed record ImportOutcome(int Imported, int Kept, int Failed, IReadOnlySet<string> Directories);

/// <summary>Copia le foto in una cartella del PC. Un originale si toglie solo dopo aver riletto e confrontato la copia.</summary>
public static class PhotoImporter
{
    private const string Unfinished = ".lumen-parziale";

    private enum Result { Done, Kept }

    /// <summary>Le foto sotto una cartella, dalla più recente. Ciò che non si riesce a leggere si salta.</summary>
    public static IReadOnlyList<ImportItem> List(IFileSource files, string root, IReadOnlySet<string> known, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var items = new List<ImportItem>();
        var pending = new Stack<string>([root]);
        while (pending.TryPop(out var directory))
        {
            ct.ThrowIfCancellationRequested();
            IReadOnlyList<FileEntry> entries;
            try { entries = files.List(directory); }
            catch (Exception e) when (directory != root && e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var entry in entries)
            {
                ct.ThrowIfCancellationRequested();
                var path = Path.Combine(directory, entry.Name);
                if (entry.IsDirectory) { pending.Push(path); continue; }
                if (!PhotoFormats.IsSupported(entry.Name) || entry.Size == 0 || entry.IsCloudOnly) continue;
                try
                {
                    using var stream = files.OpenRead(path);
                    var fingerprint = Fingerprint.Compute(stream);
                    stream.Position = 0;
                    var taken = MetadataReader.Read(stream, new DateTime(entry.ModifiedTicks, DateTimeKind.Utc).ToLocalTime(), PhotoFormats.IsRaw(entry.Name)).TakenAt;
                    items.Add(new ImportItem(path, entry.Name, entry.Size, taken, fingerprint, known.Contains(fingerprint)));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                progress?.Report(items.Count);
            }
        }
        return [.. items.OrderByDescending(i => i.TakenAt)];
    }

    /// <summary>Un errore su una foto non ferma le altre. Annullando, quelle già importate restano.</summary>
    public static ImportOutcome Import(IEnumerable<ImportItem> items, Func<ImportItem, string> directoryOf, bool move, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        int imported = 0, kept = 0, failed = 0;
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (ct.IsCancellationRequested) break;
            try
            {
                var directory = directoryOf(item);
                if (ImportFile(item.Key, directory, item.Name, move, ct) == Result.Kept) kept++;
                directories.Add(directory);
                imported++;
            }
            catch (OperationCanceledException) { break; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed++; }
            progress?.Report(imported + failed);
        }
        return new ImportOutcome(imported, kept, failed, directories);
    }

    private static Result ImportFile(string source, string directory, string name, bool move, CancellationToken ct)
    {
        Directory.CreateDirectory(directory);
        var partial = Path.Combine(directory, $"{Guid.NewGuid():N}{Unfinished}");
        try
        {
            var modified = File.GetLastWriteTimeUtc(source);
            var hash = Copy(source, partial, ct);
            if (!hash.AsSpan().SequenceEqual(HashOf(partial))) throw new IOException($"La copia di {name} non corrisponde all'originale.");
            File.SetLastWriteTimeUtc(partial, modified);

            for (var n = 1; ; n++)
            {
                var target = Path.Combine(directory, n == 1 ? name : $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}");
                if (File.Exists(target))
                {
                    if (new FileInfo(target).Length != new FileInfo(partial).Length || !hash.AsSpan().SequenceEqual(HashOf(target))) continue;
                    // La foto c'è già. Potrebbe essere proprio l'originale, visto da un altro percorso: non si elimina nulla.
                    return move ? Result.Kept : Result.Done;
                }
                try { File.Move(partial, target); }
                // Un altro programma ha appena creato un file con questo nome.
                catch (IOException) when (File.Exists(target)) { continue; }
                break;
            }
            if (!move) return Result.Done;
            try { File.Delete(source); }
            // Scheda protetta da scrittura: la foto è comunque importata.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Result.Kept; }
            return Result.Done;
        }
        finally { File.Delete(partial); }
    }

    private static byte[] Copy(string source, string target, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var from = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1);
        using var to = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1);
        var buffer = new byte[1 << 20];
        while (from.Read(buffer) is > 0 and var read)
        {
            ct.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, read);
            to.Write(buffer, 0, read);
        }
        to.Flush(flushToDisk: true);
        return hash.GetHashAndReset();
    }

    private static byte[] HashOf(string path)
    {
        using var stream = File.OpenRead(path);
        return SHA256.HashData(stream);
    }
}

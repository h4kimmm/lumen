using Lumen.Core.Data;
using Lumen.Core.Imaging;

namespace Lumen.Core.Scanning;

public sealed record ScanResult(IReadOnlyList<LibraryFolder> OfflineFolders, IReadOnlyList<string> Unreadable, int Seen);

/// <summary>
/// Confronta il disco con la libreria. Prima elenca tutte le cartelle, poi legge solo i file nuovi o cambiati:
/// conoscere subito ciò che manca permette di riconoscere una foto spostata anche tra cartelle diverse.
/// </summary>
/// <param name="videoDetails">Legge durata e misure di un video quando il file non le dichiara in modo semplice.</param>
public sealed class LibraryScanner(IFileSource files, int batchSize = 64, Func<string, VideoDetails?>? videoDetails = null)
{
    private sealed record Found(LibraryFolder Folder, string RelativePath, FileEntry Entry)
    {
        public string FullPath => Path.Combine(Folder.Path, RelativePath);
    }

    /// <param name="onChanges">Riceve le modifiche a blocchi, da salvare nel database.</param>
    public ScanResult Scan(IReadOnlyList<LibraryFolder> folders, IReadOnlyList<KnownFile> known,
        Action<ScanChanges> onChanges, CancellationToken ct = default)
    {
        var offline = new List<LibraryFolder>();
        var unreadable = new List<string>();
        var found = new List<Found>();
        // Zone che non è stato possibile leggere: lì l'assenza di un file non dimostra nulla.
        var unknownAreas = new List<(long FolderId, string Prefix)>();

        foreach (var folder in folders)
        {
            var before = found.Count;
            Walk(folder, "", found, unknownAreas, unreadable, ct);
            if (files.DirectoryExists(folder.Path)) continue;
            // Il disco può essere stato scollegato anche a metà lettura.
            found.RemoveRange(before, found.Count - before);
            unknownAreas.Add((folder.Id, ""));
            offline.Add(folder);
        }

        var byPath = known.ToDictionary(k => (k.FolderId, k.RelativePath), PathComparer.Instance);
        var fresh = new List<Found>();
        var changed = new List<(KnownFile Known, Found Found)>();
        var relocated = new List<(long, ScannedPhoto)>();

        foreach (var item in found)
        {
            if (!byPath.Remove((item.Folder.Id, item.RelativePath), out var old)) fresh.Add(item);
            else if (old.Size != item.Entry.Size || old.ModifiedTicks != item.Entry.ModifiedTicks || (old.Fingerprint is null && !item.Entry.IsCloudOnly))
                changed.Add((old, item));
            else if (old.IsMissing || old.IsCloudOnly != item.Entry.IsCloudOnly)
                relocated.Add((old.Id, Describe(item, old.Fingerprint, Undated(item))));
        }

        // Restano i file noti ma non trovati, escluse le zone non leggibili.
        var folderIds = folders.Select(f => f.Id).ToHashSet();
        var absent = byPath.Values.Where(k => folderIds.Contains(k.FolderId) && !unknownAreas.Any(a => a.FolderId == k.FolderId && IsUnder(k.RelativePath, a.Prefix))).ToList();
        var absentByFingerprint = absent.Where(k => k.Fingerprint is not null).ToLookup(k => k.Fingerprint!);
        var claimed = new HashSet<long>();

        var added = new List<ScannedPhoto>();
        var updated = new List<(long, ScannedPhoto)>();
        void Flush(bool force, IReadOnlyList<long>? missing = null)
        {
            if (!force && added.Count + updated.Count + relocated.Count < batchSize) return;
            var changes = new ScanChanges([.. added], [.. updated], [.. relocated], missing ?? []);
            added.Clear(); updated.Clear(); relocated.Clear();
            if (!changes.IsEmpty) onChanges(changes);
        }

        foreach (var (old, item) in changed)
        {
            ct.ThrowIfCancellationRequested();
            if (Read(item) is { } photo) updated.Add((old.Id, photo));
            else unreadable.Add(item.FullPath);
            Flush(false);
        }

        // Le più recenti per prime: sono quelle in cima alla griglia.
        foreach (var item in fresh.OrderByDescending(f => f.Entry.ModifiedTicks))
        {
            ct.ThrowIfCancellationRequested();
            if (Read(item) is not { } photo) unreadable.Add(item.FullPath);
            else if (Origin(photo, item) is { } origin)
            {
                claimed.Add(origin.Id);
                if (photo.Fingerprint is null) relocated.Add((origin.Id, photo));
                else updated.Add((origin.Id, photo));
            }
            else added.Add(photo);
            Flush(false);
        }

        Flush(true, [.. absent.Where(k => !k.IsMissing && !claimed.Contains(k.Id)).Select(k => k.Id)]);
        return new ScanResult(offline, unreadable, found.Count);

        KnownFile? Origin(ScannedPhoto photo, Found item)
        {
            var name = Path.GetFileName(item.RelativePath);
            var candidates = photo.Fingerprint is not null
                ? absentByFingerprint[photo.Fingerprint]
                // Senza contenuto da leggere bastano nome, dimensione e data identici.
                : absent.Where(k => k.Size == photo.Size && k.ModifiedTicks == photo.ModifiedTicks && SameName(k, name));
            return candidates.Where(k => !claimed.Contains(k.Id)).OrderByDescending(k => SameName(k, name)).ThenBy(k => k.IsMissing).FirstOrDefault();
        }

        static bool SameName(KnownFile k, string name) => Path.GetFileName(k.RelativePath).Equals(name, StringComparison.OrdinalIgnoreCase);
    }

    private void Walk(LibraryFolder folder, string relative, List<Found> found, List<(long, string)> unknownAreas, List<string> unreadable, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var directory = Path.Combine(folder.Path, relative);
        IReadOnlyList<FileEntry> entries;
        try
        {
            entries = files.List(directory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            unknownAreas.Add((folder.Id, relative));
            if (relative.Length > 0) unreadable.Add(directory);
            return;
        }
        foreach (var entry in entries)
        {
            var path = Path.Combine(relative, entry.Name);
            if (folder.Picked is { } picked && (entry.IsDirectory || !picked.Contains(entry.Name))) continue;
            if (entry.IsDirectory) Walk(folder, path, found, unknownAreas, unreadable, ct);
            else if (PhotoFormats.IsSupported(entry.Name)) found.Add(new Found(folder, path, entry));
        }
    }

    private ScannedPhoto? Read(Found item)
    {
        if (item.Entry.IsCloudOnly) return Describe(item, null, Undated(item));
        // Un file vuoto è quasi sempre una copia ancora in corso: lo si riprova alla scansione successiva.
        if (item.Entry.Size == 0) return null;
        try
        {
            using var stream = files.OpenRead(item.FullPath);
            var fingerprint = Fingerprint.Compute(stream);
            stream.Position = 0;
            return Describe(item, fingerprint, MetadataReader.Read(stream, item.Entry.Name, FileDate(item), () => videoDetails?.Invoke(item.FullPath)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static DateTime FileDate(Found item) => new DateTime(item.Entry.ModifiedTicks, DateTimeKind.Utc).ToLocalTime();
    private static PhotoMetadata Undated(Found item) => new(FileDate(item), 0, 0);

    private static ScannedPhoto Describe(Found item, string? fingerprint, PhotoMetadata metadata) =>
        new(item.Folder.Id, item.RelativePath, item.Entry.Size, item.Entry.ModifiedTicks, fingerprint, item.Entry.IsCloudOnly, metadata);

    private static bool IsUnder(string path, string prefix) =>
        prefix.Length == 0 || path.StartsWith(prefix + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private sealed class PathComparer : IEqualityComparer<(long Folder, string Path)>
    {
        public static readonly PathComparer Instance = new();
        public bool Equals((long Folder, string Path) a, (long Folder, string Path) b) =>
            a.Folder == b.Folder && a.Path.Equals(b.Path, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((long Folder, string Path) v) => HashCode.Combine(v.Folder, StringComparer.OrdinalIgnoreCase.GetHashCode(v.Path));
    }
}

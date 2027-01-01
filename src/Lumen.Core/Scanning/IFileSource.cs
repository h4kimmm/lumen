namespace Lumen.Core.Scanning;

public sealed record FileEntry(string Name, bool IsDirectory, long Size, long ModifiedTicks, bool IsCloudOnly);

/// <summary>Accesso in sola lettura al disco. L'interfaccia non offre alcun modo di scrivere.</summary>
public interface IFileSource
{
    bool DirectoryExists(string path);
    /// <exception cref="IOException">Cartella non leggibile.</exception>
    /// <exception cref="UnauthorizedAccessException">Permesso negato.</exception>
    IReadOnlyList<FileEntry> List(string directory);
    Stream OpenRead(string path);
}

public sealed class DiskFileSource : IFileSource
{
    // FILE_ATTRIBUTE_RECALL_ON_OPEN e FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS: il contenuto è solo nel cloud.
    private const FileAttributes Recall = (FileAttributes)0x40000 | (FileAttributes)0x400000 | FileAttributes.Offline;

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public IReadOnlyList<FileEntry> List(string directory)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        var entries = new List<FileEntry>();
        foreach (var info in new DirectoryInfo(directory).EnumerateFileSystemInfos("*", options))
        {
            // Le cartelle OneDrive sono reparse point ma non collegamenti: solo i secondi possono creare cicli.
            if (info is DirectoryInfo)
            {
                if (info.LinkTarget is null) entries.Add(new FileEntry(info.Name, true, 0, 0, false));
            }
            else if (info is FileInfo file && PhotoFormats.IsSupported(file.Name))
                entries.Add(new FileEntry(file.Name, false, file.Length, file.LastWriteTimeUtc.Ticks, (file.Attributes & Recall) != 0));
        }
        return entries;
    }

    public Stream OpenRead(string path) =>
        new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024);
}

public static class PhotoFormats
{
    private static readonly HashSet<string> Extensions =
        new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp", ".heic", ".heif" };

    /// <summary>I RAW delle fotocamere: li legge LibRaw, non Windows.</summary>
    public static readonly IReadOnlyList<string> Raw =
    [
        ".dng", ".cr2", ".cr3", ".crw", ".nef", ".nrw", ".arw", ".sr2", ".srf", ".raf", ".orf", ".rw2", ".rwl", ".pef", ".srw",
        ".x3f", ".3fr", ".fff", ".iiq", ".erf", ".mrw", ".kdc", ".dcr", ".mef", ".mos",
    ];
    private static readonly HashSet<string> RawExtensions = new(Raw, StringComparer.OrdinalIgnoreCase);

    /// <summary>I video che Windows sa riprodurre da solo.</summary>
    public static readonly IReadOnlyList<string> Video = [".mp4", ".m4v", ".mov", ".3gp", ".3g2", ".avi", ".wmv", ".mkv", ".mts", ".m2ts"];
    private static readonly HashSet<string> VideoExtensions = new(Video, StringComparer.OrdinalIgnoreCase);

    public static bool IsVideo(string fileName) => VideoExtensions.Contains(Path.GetExtension(fileName));
    public static bool IsRaw(string fileName) => RawExtensions.Contains(Path.GetExtension(fileName));
    public static bool IsSupported(string fileName) => Extensions.Contains(Path.GetExtension(fileName)) || IsRaw(fileName) || IsVideo(fileName);
}

using Lumen.Core.Imaging;

namespace Lumen.Core.Data;

public sealed record LibraryFolder(long Id, string Path);

/// <summary>Una foto così come la vede l'interfaccia.</summary>
public sealed record PhotoItem(
    long Id, long FolderId, string RelativePath, string? Fingerprint,
    DateTime TakenAt, int Width, int Height, bool IsFavorite, bool IsCloudOnly);

/// <summary>Lo stato di un file all'ultima scansione, per capire cosa è cambiato.</summary>
public sealed record KnownFile(
    long Id, long FolderId, string RelativePath, long Size, long ModifiedTicks,
    string? Fingerprint, bool IsCloudOnly, bool IsMissing);

public sealed record ScannedPhoto(
    long FolderId, string RelativePath, long Size, long ModifiedTicks,
    string? Fingerprint, bool IsCloudOnly, PhotoMetadata Metadata);

/// <param name="Updated">Foto già note con contenuto o posizione diversi: conservano id, preferiti e tag.</param>
/// <param name="Relocated">Foto spostate o cambiate solo nello stato cloud: i metadati già letti restano.</param>
/// <param name="Missing">Foto non più presenti su un disco che è collegato.</param>
public sealed record ScanChanges(
    IReadOnlyList<ScannedPhoto> Added,
    IReadOnlyList<(long Id, ScannedPhoto Photo)> Updated,
    IReadOnlyList<(long Id, ScannedPhoto Photo)> Relocated,
    IReadOnlyList<long> Missing)
{
    public bool IsEmpty => Added.Count + Updated.Count + Relocated.Count + Missing.Count == 0;
}

public enum FolderAddStatus { Added, AlreadyIncluded, AbsorbedExisting }

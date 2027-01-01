using Lumen.Core.Editing;
using Lumen.Core.Imaging;
using Lumen.Core.Scanning;
using Lumen.Core.Search;

namespace Lumen.Core.Data;

/// <param name="Picked">Nomi dei file scelti uno per uno; null se la cartella è seguita per intero, sottocartelle comprese.</param>
public sealed record LibraryFolder(long Id, string Path, IReadOnlySet<string>? Picked = null);

/// <summary>
/// Una foto così come la vede l'interfaccia. File identici sono una foto sola: cartella e percorso
/// indicano la copia mostrata, <paramref name="Copies"/> quante sono in tutto.
/// Larghezza e altezza sono quelle che si vedono: tengono già conto di <paramref name="Edit"/> e di
/// <paramref name="Rotation"/>, i gradi in senso orario scelti in LUMEN.
/// </summary>
public sealed record PhotoItem(
    long Id, long FolderId, string RelativePath, string? Fingerprint,
    DateTime TakenAt, int Width, int Height, bool IsFavorite, bool IsCloudOnly, int Copies = 1, int Rotation = 0, PhotoEdit? Edit = null,
    TimeSpan? Duration = null)
{
    /// <summary>La "cartella" di una foto aperta da Esplora file che non fa parte della libreria: il percorso è quello completo.</summary>
    public const long Outside = 0;

    public bool IsVideo => PhotoFormats.IsVideo(RelativePath);
    public bool IsOutside => FolderId == Outside;

    /// <summary>Il nome dell'anteprima: cambia con il contenuto del file e con i ritocchi.</summary>
    public string? Picture => PictureOf(Fingerprint, Edit);

    public static string? PictureOf(string? fingerprint, PhotoEdit? edit) => edit is null || fingerprint is null ? fingerprint : $"{fingerprint}-{edit.Key}";
}

/// <summary>Uno dei file che contengono la stessa foto.</summary>
public sealed record PhotoFile(long Id, long FolderId, string FolderPath, string RelativePath, bool IsCloudOnly)
{
    public string FullPath => Path.Combine(FolderPath, RelativePath);
}

/// <summary>Un file che LUMEN ha messo nel Cestino, con ciò che serve a mostrarlo.</summary>
/// <param name="MotionOf">La foto di cui è la parte in movimento, se sono finite nel Cestino insieme.</param>
public sealed record DeletedFile(long Id, string FullPath, string? Picture, int Rotation, int Width, int Height, long? MotionOf = null);

/// <param name="Cover">Anteprima della foto più recente.</param>
public sealed record Album(long Id, string Name, int Count, string? Cover = null, int CoverRotation = 0, AlbumRules? Rules = null);
public sealed record LibraryCounts(int All, int Favorites, int Recent, bool HasVideos = false);
public sealed record Category(long Id, string Name);

/// <param name="Color">Indice nella tavolozza dell'interfaccia, che cambia tra tema chiaro e scuro.</param>
public sealed record Tag(long Id, string Name, int Color, long? CategoryId, int Count = 0);

/// <summary>Quali foto mostrare. Le condizioni si sommano.</summary>
/// <param name="SubPath">Sottocartella di <paramref name="FolderId"/>; comprende quelle al suo interno.</param>
/// <param name="Also">Le condizioni del pulsante Filtra, in più rispetto a ciò che si sta guardando.</param>
/// <param name="Among">Solo queste foto.</param>
/// <param name="AddedSince">Aggiunte alla libreria da questo momento, in ora universale.</param>
public sealed record PhotoFilter(
    bool Favorites = false, DateTime? AddedSince = null, long? FolderId = null, string? SubPath = null,
    long? AlbumId = null, long? TagId = null, long? CategoryId = null, SearchQuery? Search = null, AlbumRules? Rules = null,
    AlbumRules? Also = null, PhotoSort Sort = PhotoSort.Newest, IReadOnlyList<long>? Among = null);

public enum PhotoSort { Newest, Oldest, Name, Added }

/// <summary>Lo stato di un file all'ultima scansione, per capire cosa è cambiato.</summary>
public sealed record KnownFile(
    long Id, long FolderId, string RelativePath, long Size, long ModifiedTicks,
    string? Fingerprint, bool IsCloudOnly, bool IsMissing);

public sealed record ScannedPhoto(
    long FolderId, string RelativePath, long Size, long ModifiedTicks,
    string? Fingerprint, bool IsCloudOnly, PhotoMetadata Metadata);

/// <param name="Updated">Foto già note con contenuto o posizione diversi: conservano preferiti, album e tag.</param>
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

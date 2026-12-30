using Lumen.Core.Data;

namespace Lumen.App;

public enum Place { Photos, Favorites, Recent, Album, Folder }

/// <summary>Una voce della barra laterale, cioè quali foto si stanno guardando.</summary>
/// <param name="Id">L'album o la cartella della libreria.</param>
public sealed record Destination(Place Place, long Id = 0, string SubPath = "")
{
    public const int RecentDays = 30;

    public PhotoFilter Filter => Place switch
    {
        Place.Favorites => new(Favorites: true),
        Place.Recent => new(AddedSince: DateTime.UtcNow.AddDays(-RecentDays)),
        Place.Album => new(AlbumId: Id),
        Place.Folder => new(FolderId: Id, SubPath: SubPath),
        _ => new(),
    };
}

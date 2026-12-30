using Lumen.Core.Data;

namespace Lumen.App;

public enum Place { Photos, Favorites, Recent, Tags, Tag, Albums, Album, Folder, Bin, Settings, Alike }

/// <summary>Una voce della barra laterale, cioè quali foto si stanno guardando.</summary>
/// <param name="Id">L'album, il tag, la cartella della libreria, o la foto di cui si cercano le simili.</param>
/// <param name="Name">Il nome del file di quella foto.</param>
public sealed record Destination(Place Place, long Id = 0, string SubPath = "", string Name = "")
{
    public const int RecentDays = 30;

    /// <summary>Le pagine che non mostrano la griglia delle foto.</summary>
    public bool IsList => Place is Place.Tags or Place.Albums or Place.Bin or Place.Settings;

    /// <summary>La voce della barra laterale da evidenziare: le foto di un tag stanno sotto "Tag".</summary>
    public Destination Entry => Place == Place.Tag ? new(Place.Tags) : this;

    public PhotoFilter Filter => Place switch
    {
        Place.Favorites => new(Favorites: true),
        Place.Recent => new(AddedSince: DateTime.UtcNow.AddDays(-RecentDays)),
        Place.Album => new(AlbumId: Id),
        Place.Tag => new(TagId: Id),
        Place.Folder => new(FolderId: Id, SubPath: SubPath),
        _ => new(),
    };
}

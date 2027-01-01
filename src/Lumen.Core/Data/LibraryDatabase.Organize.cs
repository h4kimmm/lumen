using System.Globalization;
using System.Text;
using Lumen.Core.Editing;
using Lumen.Core.Search;
using Lumen.Core.Writing;
using Microsoft.Data.Sqlite;

namespace Lumen.Core.Data;

/// <summary>Quali foto mostrare, e come l'utente le ordina: preferiti, album, tag e categorie.</summary>
public sealed partial class LibraryDatabase
{
    // Un file si vede se è sul disco e la sua cartella è ancora nella libreria.
    private const string Live = "f.missing=0 AND f.paired=0 AND f.folder_id IN (SELECT id FROM folders WHERE removed=0)";

    // Le misure come si vedono: dopo ritaglio e quarti di giro.
    internal const string EditedWidth = "iif(p.edit IS NULL, f.width, edited_width(p.edit, f.width, f.height))";
    internal const string EditedHeight = "iif(p.edit IS NULL, f.height, edited_height(p.edit, f.width, f.height))";
    /// <summary>La data scelta in LUMEN, o quella del file.</summary>
    internal const string Taken = "coalesce(p.taken_at, f.taken_at)";
    private const string Wide = $"iif(p.rotation % 180 = 0, {EditedWidth}, {EditedHeight})", Tall = $"iif(p.rotation % 180 = 0, {EditedHeight}, {EditedWidth})";

    private static readonly string IsVideo = string.Join(" OR ", Scanning.PhotoFormats.Video.Select(e => $"f.path LIKE '%{e}'"));

    private static PhotoEdit? Edit(SqliteDataReader r, int column) => PhotoEdit.FromJson(r.IsDBNull(column) ? null : r.GetString(column));
    private static string? Picture(SqliteDataReader r, int fingerprint, int edit) => PhotoItem.PictureOf(r.IsDBNull(fingerprint) ? null : r.GetString(fingerprint), Edit(r, edit));

    /// <summary>Le foto che soddisfano il filtro, nell'ordine chiesto.</summary>
    public IReadOnlyList<PhotoItem> Photos(PhotoFilter filter)
    {
        var where = new StringBuilder(Live);
        var args = new List<(string, object?)>();
        void And(string condition, params (string, object?)[] values) { where.Append(" AND ").Append(condition); args.AddRange(values); }

        if (filter.Among is { } among) And($"p.id IN ({string.Join(',', among)})");
        if (filter.Favorites) And("p.favorite=1");
        if (filter.AddedSince is { } since) And("p.added_at >= $since", ("$since", since.Ticks));
        if (filter.FolderId is { } folder) And("f.folder_id=$folder", ("$folder", folder));
        if (filter.SubPath is { Length: > 0 } sub) And(Under.Replace("path", "f.path"), ("$prefix", sub + Path.DirectorySeparatorChar));
        var rules = filter.Rules;
        if (filter.AlbumId is { } smart)
            lock (_gate) rules ??= AlbumRules.FromJson(Scalar("SELECT rules FROM albums WHERE id=$a", null, ("$a", smart)) as string);
        if (rules is not null)
        {
            var (condition, values) = rules.Condition();
            And($"({condition})", [.. values]);
        }
        else if (filter.AlbumId is { } album) And("p.id IN (SELECT photo_id FROM album_photos WHERE album_id=$album)", ("$album", album));
        if (filter.Also is { Rules.Count: > 0 } also)
        {
            var (condition, values) = also.Condition("$also");
            And($"({condition})", [.. values]);
        }
        if (filter.TagId is { } tag) And("p.id IN (SELECT photo_id FROM photo_tags WHERE tag_id=$tag)", ("$tag", tag));
        if (filter.CategoryId is { } category)
            And("p.id IN (SELECT photo_id FROM photo_tags JOIN tags t ON t.id=tag_id WHERE t.category_id=$category)", ("$category", category));
        if (filter.Search is { } search)
        {
            for (var i = 0; i < search.Words.Count; i++)
            {
                // Un album intelligente non ha un elenco di foto: se il suo nome corrisponde valgono le sue regole.
                var smartly = Smart(search.Words[i]).Select((r, k) => r.Condition($"$smart{i}_{k}_")).ToList();
                And($"({string.Join(" OR ", smartly.Select(s => $"({s.Sql})").Prepend(Mentions($"$word{i}")))})", [($"$word{i}", search.Words[i]), .. smartly.SelectMany(s => s.Args)]);
            }
            if (search.Date is { } date) DateCondition(date, And);
        }

        var order = filter.Sort switch
        {
            PhotoSort.Oldest => $"{Taken}, p.id",
            PhotoSort.Added => $"p.added_at DESC, {Taken} DESC, p.id DESC",
            _ => $"{Taken} DESC, p.id DESC",
        };
        lock (_gate)
        {
            // Con min() SQLite prende le altre colonne dalla stessa riga: la copia mostrata è la prima già scaricata.
            // Le copie si contano tutte, anche quelle fuori dalla cartella che si sta guardando.
            var photos = Query($"""
                SELECT p.id, f.folder_id, f.path, p.fingerprint, {Taken},
                    {Wide}, {Tall}, p.favorite, f.cloud_only,
                    (SELECT count(*) FROM files f WHERE f.photo_id=p.id AND {Live}), p.rotation, p.edit, f.duration,
                    min(f.cloud_only * 1000000000000 + f.id)
                FROM files f JOIN photos p ON p.id=f.photo_id
                WHERE {where}
                GROUP BY p.id
                ORDER BY {order}
                """,
                r => new PhotoItem(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
                    new DateTime(r.GetInt64(4)), r.GetInt32(5), r.GetInt32(6), r.GetBoolean(7), r.GetBoolean(8), r.GetInt32(9), r.GetInt32(10), Edit(r, 11),
                    r.IsDBNull(12) ? null : TimeSpan.FromMilliseconds(r.GetInt64(12))), [.. args]);
            // Come in Esplora file: IMG_9 viene prima di IMG_10.
            if (filter.Sort == PhotoSort.Name) return [.. photos.OrderBy(p => Path.GetFileName(p.RelativePath), NameOrder)];
            return photos;
        }
    }

    private static readonly StringComparer NameOrder = StringComparer.Create(CultureInfo.GetCultureInfo("it-IT"), CompareOptions.NumericOrdering | CompareOptions.IgnoreCase);

    private List<AlbumRules> Smart(string word)
    {
        lock (_gate)
            return [.. Query("SELECT rules FROM albums WHERE rules IS NOT NULL AND holds(name, $w)", r => AlbumRules.FromJson(r.GetString(0)), ("$w", word)).OfType<AlbumRules>()];
    }

    private static string Mentions(string word) => $"""
        (holds(f.path, {word}) OR holds(p.description, {word}) OR holds(p.author, {word}) OR holds(f.camera_make, {word}) OR holds(f.camera_model, {word})
         OR p.id IN (SELECT photo_id FROM album_photos JOIN albums a ON a.id=album_id WHERE holds(a.name, {word}))
         OR p.id IN (SELECT photo_id FROM photo_tags JOIN tags t ON t.id=tag_id LEFT JOIN categories c ON c.id=t.category_id
                     WHERE holds(t.name, {word}) OR holds(c.name, {word})))
        """;

    private static void DateCondition(SearchDate date, Action<string, (string, object?)[]> and)
    {
        if (date.Year is not { } year)
        {
            // Le date sono salvate in unità da 100 nanosecondi dall'anno 1: 621355968000000000 è il 1970.
            const string unix = $"({Taken} - 621355968000000000) / 10000000, 'unixepoch'";
            if (date.Month is { } m) and($"CAST(strftime('%m', {unix}) AS INTEGER)=$month", [("$month", m)]);
            if (date.Day is { } d) and($"CAST(strftime('%d', {unix}) AS INTEGER)=$day", [("$day", d)]);
            return;
        }
        var from = new DateTime(year, date.Month ?? 1, date.Day ?? 1);
        var to = date.Day is not null ? from.AddDays(1) : date.Month is not null ? from.AddMonths(1) : from.AddYears(1);
        var range = $"{Taken} >= $from AND {Taken} < $to";
        // Un anno da solo può essere anche parte di un nome, come "Vacanze 2025".
        if (date.Month is null) and($"(({range}) OR {Mentions("$year")})", [("$from", from.Ticks), ("$to", to.Ticks), ("$year", $"{year}")]);
        else and(range, [("$from", from.Ticks), ("$to", to.Ticks)]);
    }

    /// <summary>La foto che si trova in questo file, se fa parte della libreria.</summary>
    public long? PhotoAt(string fullPath)
    {
        fullPath = Path.GetFullPath(fullPath);
        lock (_gate)
            foreach (var folder in Folders().Where(f => Contains(f.Path, fullPath)))
                if (Scalar($"SELECT photo_id FROM files f WHERE folder_id=$d AND path=$p COLLATE NOCASE AND {Live}", null,
                        ("$d", folder.Id), ("$p", Path.GetRelativePath(folder.Path, fullPath))) is long photo) return photo;
        return null;
    }

    /// <summary>I file che contengono questa foto.</summary>
    public IReadOnlyList<PhotoFile> Copies(long photoId)
    {
        lock (_gate)
            return Query($"""
                SELECT f.id, f.folder_id, d.path, f.path, f.cloud_only FROM files f JOIN folders d ON d.id=f.folder_id
                WHERE f.photo_id=$p AND {Live} ORDER BY f.cloud_only, f.id
                """, r => new PhotoFile(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetBoolean(4)), ("$p", photoId));
    }

    /// <summary>I file messi nel Cestino da LUMEN escono subito dalla libreria. Se tornano ritrovano preferito, album e tag.</summary>
    public void MarkDeleted(IEnumerable<long> fileIds, DateTime now)
    {
        Each("UPDATE files SET missing=1, deleted_at=$t WHERE id=$x", fileIds, ("$t", now.Ticks));
        lock (_gate) Pair();
    }

    /// <summary>Le parti in movimento delle Live Photo che stanno accanto a questi file: nel Cestino ci vanno insieme.</summary>
    public IReadOnlyList<PhotoFile> Motions(IEnumerable<long> fileIds)
    {
        lock (_gate)
            return [.. fileIds.SelectMany(id => Query($"""
                SELECT f.id, f.folder_id, d.path, f.path, f.cloud_only FROM files s JOIN files f ON {Companion} JOIN folders d ON d.id=f.folder_id
                WHERE s.id=$id AND f.motion=1 AND f.missing=0
                """, r => new PhotoFile(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetBoolean(4)), ("$id", id)))];
    }

    /// <summary>File tornati al loro posto dal Cestino.</summary>
    public void MarkRestored(IEnumerable<long> fileIds)
    {
        Each("UPDATE files SET missing=0, deleted_at=NULL WHERE id=$x", fileIds);
        lock (_gate) Pair();
    }

    /// <summary>I file eliminati da LUMEN e non ancora tornati. Se sono ancora nel Cestino lo sa solo Windows.</summary>
    public IReadOnlyList<DeletedFile> Deleted()
    {
        lock (_gate)
            return Query($"""
                SELECT f.id, d.path, f.path, p.fingerprint, p.rotation, {Wide}, {Tall}, p.edit,
                    iif(f.motion=1, (SELECT s.id FROM files s WHERE {Companion} AND s.deleted_at=f.deleted_at), NULL)
                FROM files f JOIN photos p ON p.id=f.photo_id JOIN folders d ON d.id=f.folder_id
                WHERE f.missing=1 AND f.deleted_at IS NOT NULL ORDER BY f.deleted_at DESC, f.id
                """, r => new DeletedFile(r.GetInt64(0), Path.Combine(r.GetString(1), r.GetString(2)), Picture(r, 3, 7), r.GetInt32(4), r.GetInt32(5), r.GetInt32(6), r.IsDBNull(8) ? null : r.GetInt64(8)));
    }

    /// <summary>Per ogni file visibile, la cartella in cui si trova.</summary>
    public IReadOnlyList<PhotoPlace> Places()
    {
        List<PhotoPlace> files;
        lock (_gate) files = Query($"SELECT f.folder_id, f.path, f.photo_id FROM files f WHERE {Live}", r => new PhotoPlace(r.GetInt64(0), r.GetString(1), r.GetInt64(2)));
        return [.. files.Select(f => f with { Directory = Path.GetDirectoryName(f.Directory) ?? "" })];
    }

    public LibraryCounts Counts(DateTime recentSince)
    {
        lock (_gate)
            return Query($"""
                SELECT count(*), coalesce(sum(p.favorite), 0), coalesce(sum(p.added_at >= $since), 0),
                    EXISTS (SELECT 1 FROM files f WHERE {Live} AND ({IsVideo}))
                FROM photos p
                WHERE EXISTS (SELECT 1 FROM files f WHERE f.photo_id=p.id AND {Live})
                """, r => new LibraryCounts(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetBoolean(3)), ("$since", recentSince.Ticks))[0];
    }

    public void SetFavorite(long id, bool favorite) => SetFavorite([id], favorite);
    public void SetFavorite(IEnumerable<long> ids, bool favorite) => Each("UPDATE photos SET favorite=$v WHERE id=$x", ids, ("$v", favorite ? 1 : 0));

    /// <summary>Un quarto di giro in senso orario rispetto a com'è adesso.</summary>
    public void Rotate(IEnumerable<long> ids) => Each("UPDATE photos SET rotation=(rotation + 90) % 360 WHERE id=$x", ids);

    /// <summary>Salva il ritocco e i quarti di giro di una foto. Un ritocco vuoto la riporta com'era.</summary>
    public void SetEdit(long id, PhotoEdit edit, int rotation) =>
        Do("UPDATE photos SET edit=$e, rotation=$r WHERE id=$id", ("$e", edit.ToJson()), ("$r", (rotation % 360 + 360) % 360), ("$id", id));

    /// <summary>I dati cambiati in LUMEN. Quelli assenti sono come nel file.</summary>
    public FileDetails Details(long id)
    {
        lock (_gate)
            return Query("SELECT taken_at, latitude, longitude, description, author FROM photos WHERE id=$id", r => new FileDetails(
                r.IsDBNull(0) ? null : new DateTime(r.GetInt64(0)), r.IsDBNull(1) ? null : r.GetDouble(1), r.IsDBNull(2) ? null : r.GetDouble(2),
                r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4)), ("$id", id)).FirstOrDefault() ?? new();
    }

    /// <summary>LUMEN ha riscritto tutte le copie allo stesso modo: la foto resta la stessa, invece di dividersi alla prossima scansione.</summary>
    public void SetWritten(long id, string fingerprint) =>
        Do("UPDATE photos SET fingerprint=$fp WHERE id=$id AND NOT EXISTS (SELECT 1 FROM photos WHERE fingerprint=$fp)", ("$fp", fingerprint), ("$id", id));

    /// <summary>Cambia i dati di una foto solo in LUMEN: il file resta com'è.</summary>
    public void SetDetails(long id, FileDetails details) =>
        Do("UPDATE photos SET taken_at=$t, latitude=$a, longitude=$o, description=$d, author=$w WHERE id=$id",
            ("$t", details.TakenAt?.Ticks), ("$a", details.Latitude), ("$o", details.Longitude), ("$d", details.Description), ("$w", details.Author), ("$id", id));

    public IReadOnlyList<Album> Albums()
    {
        lock (_gate)
        {
            var albums = Query($"""
                SELECT a.id, a.name, (SELECT count(*) FROM album_photos ap WHERE ap.album_id=a.id
                    AND EXISTS (SELECT 1 FROM files f WHERE f.photo_id=ap.photo_id AND {Live})),
                    (SELECT p.rotation || ' ' || p.fingerprint || ' ' || coalesce(p.edit, '') FROM album_photos ap JOIN photos p ON p.id=ap.photo_id JOIN files f ON f.photo_id=p.id
                     WHERE ap.album_id=a.id AND p.fingerprint IS NOT NULL AND {Live} ORDER BY {Taken} DESC, p.id DESC LIMIT 1), a.rules
                FROM albums a ORDER BY a.name COLLATE NOCASE, a.id
                """, r =>
                {
                    var cover = r.IsDBNull(3) ? null : r.GetString(3).Split(' ', 3);
                    return new Album(r.GetInt64(0), r.GetString(1), r.GetInt32(2), cover is null ? null : PhotoItem.PictureOf(cover[1], PhotoEdit.FromJson(cover[2].Length == 0 ? null : cover[2])), cover is null ? 0 : int.Parse(cover[0], CultureInfo.InvariantCulture),
                        AlbumRules.FromJson(r.IsDBNull(4) ? null : r.GetString(4)));
                });
            return [.. albums.Select(a => a.Rules is { } rules ? Matching(a, rules) : a)];
        }
    }

    /// <summary>Numero di foto e copertina di un album intelligente, calcolati adesso.</summary>
    private Album Matching(Album album, AlbumRules rules)
    {
        var (condition, args) = rules.Condition();
        // Con max() SQLite prende impronta e rotazione dalla riga più recente.
        return Query($"""
            SELECT count(DISTINCT p.id), max(iif(p.fingerprint IS NULL, 0, {Taken})), p.fingerprint, p.rotation, p.edit
            FROM files f JOIN photos p ON p.id=f.photo_id WHERE {Live} AND ({condition})
            """, r => album with { Count = r.GetInt32(0), Cover = Picture(r, 2, 4), CoverRotation = r.IsDBNull(3) ? 0 : r.GetInt32(3) }, [.. args])[0];
    }

    /// <param name="rules">Solo per un album intelligente.</param>
    public long CreateAlbum(string name, AlbumRules? rules = null) =>
        Insert("INSERT INTO albums(name, rules) VALUES ($n, $r) RETURNING id", ("$n", Name(name)), ("$r", rules?.ToJson()));
    public void SetRules(long album, AlbumRules rules) => Do("UPDATE albums SET rules=$r WHERE id=$id AND rules IS NOT NULL", ("$r", rules.ToJson()), ("$id", album));
    public void RenameAlbum(long id, string name) => Do("UPDATE albums SET name=$n WHERE id=$id", ("$n", Name(name)), ("$id", id));
    public void DeleteAlbum(long id) => Do("DELETE FROM albums WHERE id=$id", ("$id", id));
    public void AddToAlbum(long album, IEnumerable<long> photos) => Each("INSERT OR IGNORE INTO album_photos(album_id, photo_id) VALUES ($a, $x)", photos, ("$a", album));
    public void RemoveFromAlbum(long album, IEnumerable<long> photos) => Each("DELETE FROM album_photos WHERE album_id=$a AND photo_id=$x", photos, ("$a", album));

    public IReadOnlyList<Tag> Tags()
    {
        lock (_gate)
            return Query($"""
                SELECT t.id, t.name, t.color, t.category_id, (SELECT count(*) FROM photo_tags pt WHERE pt.tag_id=t.id
                    AND EXISTS (SELECT 1 FROM files f WHERE f.photo_id=pt.photo_id AND {Live}))
                FROM tags t ORDER BY t.name COLLATE NOCASE
                """, r => new Tag(r.GetInt64(0), r.GetString(1), r.GetInt32(2), r.IsDBNull(3) ? null : r.GetInt64(3), r.GetInt32(4)));
    }

    /// <summary>Crea il tag, o restituisce quello che ha già questo nome.</summary>
    public long CreateTag(string name, int color) =>
        Insert("INSERT INTO tags(name, color) VALUES ($n, $c) ON CONFLICT(name) DO UPDATE SET name=name RETURNING id", ("$n", Name(name)), ("$c", color));

    /// <returns>False se un altro tag ha già questo nome.</returns>
    public bool UpdateTag(Tag tag) => Unique("UPDATE tags SET name=$n, color=$c, category_id=$cat WHERE id=$id",
        ("$n", Name(tag.Name)), ("$c", tag.Color), ("$cat", tag.CategoryId), ("$id", tag.Id));
    public void DeleteTag(long id) => Do("DELETE FROM tags WHERE id=$id", ("$id", id));
    public void SetTag(long tag, IEnumerable<long> photos, bool on) =>
        Each(on ? "INSERT OR IGNORE INTO photo_tags(tag_id, photo_id) VALUES ($t, $x)" : "DELETE FROM photo_tags WHERE tag_id=$t AND photo_id=$x", photos, ("$t", tag));

    /// <summary>I nomi dei tag di una foto.</summary>
    public IReadOnlyList<string> TagNames(long photo)
    {
        lock (_gate)
            return Query("SELECT t.name FROM photo_tags pt JOIN tags t ON t.id=pt.tag_id WHERE pt.photo_id=$p ORDER BY t.name COLLATE NOCASE", r => r.GetString(0), ("$p", photo));
    }

    /// <summary>Per ogni tag presente, su quante di queste foto si trova.</summary>
    public IReadOnlyDictionary<long, int> TagsOf(IEnumerable<long> photos)
    {
        var counts = new Dictionary<long, int>();
        lock (_gate)
            foreach (var photo in photos)
                foreach (var tag in Query("SELECT tag_id FROM photo_tags WHERE photo_id=$p", r => r.GetInt64(0), ("$p", photo)))
                    counts[tag] = counts.GetValueOrDefault(tag) + 1;
        return counts;
    }

    public IReadOnlyList<Category> Categories()
    {
        lock (_gate) return Query("SELECT id, name FROM categories ORDER BY name COLLATE NOCASE", r => new Category(r.GetInt64(0), r.GetString(1)));
    }

    public long CreateCategory(string name) =>
        Insert("INSERT INTO categories(name) VALUES ($n) ON CONFLICT(name) DO UPDATE SET name=name RETURNING id", ("$n", Name(name)));
    public bool RenameCategory(long id, string name) => Unique("UPDATE categories SET name=$n WHERE id=$id", ("$n", Name(name)), ("$id", id));

    /// <summary>I tag della categoria restano, senza categoria.</summary>
    public void DeleteCategory(long id) => Do("DELETE FROM categories WHERE id=$id", ("$id", id));

    private static string Name(string name) =>
        name.Trim() is { Length: > 0 } trimmed ? trimmed : throw new ArgumentException("Il nome è vuoto.", nameof(name));

    private void Do(string sql, params (string, object?)[] args) { lock (_gate) Run(sql, null, args); }
    private long Insert(string sql, params (string, object?)[] args) { lock (_gate) return (long)Scalar(sql, null, args)!; }

    private bool Unique(string sql, params (string, object?)[] args)
    {
        const int constraint = 19;
        try { Do(sql, args); return true; }
        catch (SqliteException e) when (e.SqliteErrorCode == constraint) { return false; }
    }

    private void Each(string sql, IEnumerable<long> ids, params (string, object?)[] args)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            foreach (var id in ids) Run(sql, tx, [.. args, ("$x", id)]);
            tx.Commit();
        }
    }
}

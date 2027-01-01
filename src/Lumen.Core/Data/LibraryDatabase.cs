using System.Globalization;
using Lumen.Core.Editing;
using Lumen.Core.Search;
using Microsoft.Data.Sqlite;

namespace Lumen.Core.Data;

/// <summary>Il database locale della libreria. I metodi sono sicuri tra thread diversi.</summary>
public sealed partial class LibraryDatabase : IDisposable
{
    private readonly SqliteConnection _db;
    private readonly Lock _gate = new();

    private LibraryDatabase(SqliteConnection db) => _db = db;

    public static LibraryDatabase Open(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        try
        {
            db.Open();
            var library = new LibraryDatabase(db);
            library.Run("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;");
            db.CreateFunction("holds", (string? text, string word) => text is not null && SearchQuery.Fold(text).Contains(word, StringComparison.Ordinal), isDeterministic: true);
            db.CreateFunction("edited_width", (string edit, int width, int height) => PhotoEdit.FromJson(edit)?.OutputSize(width, height).Width ?? width, isDeterministic: true);
            db.CreateFunction("edited_height", (string edit, int width, int height) => PhotoEdit.FromJson(edit)?.OutputSize(width, height).Height ?? height, isDeterministic: true);
            library.Migrate(path);
            return library;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    private void Migrate(string path)
    {
        var version = Convert.ToInt32(Scalar("PRAGMA user_version"), CultureInfo.InvariantCulture);
        if (version > Schema.Steps.Length)
            throw new InvalidOperationException("La libreria è stata creata con una versione più recente di LUMEN.");
        if (version == Schema.Steps.Length) return;
        if (version > 0)
        {
            // Una copia prima di trasformare la libreria: se qualcosa va storto si torna indietro.
            var copy = $"{path}.v{version}";
            var temp = copy + ".tmp";
            File.Delete(temp);
            Run("VACUUM INTO $t", null, ("$t", temp));
            File.Move(temp, copy, overwrite: true);
        }
        using var tx = _db.BeginTransaction();
        foreach (var step in Schema.Steps.Skip(version)) Run(step, tx);
        Run($"PRAGMA user_version = {Schema.Steps.Length}", tx);
        tx.Commit();
    }

    public IReadOnlyList<LibraryFolder> Folders()
    {
        lock (_gate)
        {
            var picked = Query("SELECT folder_id, name FROM picked", r => (Folder: r.GetInt64(0), Name: r.GetString(1))).ToLookup(p => p.Folder, p => p.Name);
            return Query("SELECT id, path, only_picked FROM folders WHERE removed=0 ORDER BY path", r =>
                new LibraryFolder(r.GetInt64(0), r.GetString(1), r.GetBoolean(2) ? picked[r.GetInt64(0)].ToHashSet(StringComparer.OrdinalIgnoreCase) : null));
        }
    }

    /// <summary>
    /// Aggiunge una cartella. Se è già compresa in un'altra non cambia nulla; se ne contiene altre,
    /// le loro foto passano alla nuova. Una cartella tolta in passato, o una sua parte, ritrova preferiti, album e tag.
    /// </summary>
    public (long Id, FolderAddStatus Status) AddFolder(string path)
    {
        path = Normalize(path);
        lock (_gate)
        {
            var folders = AllFolders();
            if (folders.FirstOrDefault(f => !f.Removed && !f.OnlyPicked && Contains(f.Path, path)) is { } parent)
                return (parent.Id, FolderAddStatus.AlreadyIncluded);

            using var tx = _db.BeginTransaction();
            var id = Activate(path, folders, onlyPicked: false, tx);
            Run("DELETE FROM picked WHERE folder_id=$id", tx, ("$id", id));

            var children = folders.Where(f => f.Id != id && Contains(path, f.Path)).ToList();
            foreach (var child in children)
            {
                var prefix = Path.GetRelativePath(path, child.Path) + Path.DirectorySeparatorChar;
                Run("UPDATE files SET folder_id=$new, path=$prefix || path WHERE folder_id=$old", tx,
                    ("$new", id), ("$prefix", prefix), ("$old", child.Id));
                Run("DELETE FROM folders WHERE id=$old", tx, ("$old", child.Id));
            }
            tx.Commit();
            return (id, children.Any(c => !c.Removed) ? FolderAddStatus.AbsorbedExisting : FolderAddStatus.Added);
        }
    }

    /// <summary>Aggiunge singole foto lasciandole dove sono, senza il resto della loro cartella.</summary>
    /// <returns>Quante non erano già nella libreria.</returns>
    public int AddPhotos(IEnumerable<string> files)
    {
        var added = 0;
        lock (_gate)
        {
            var folders = AllFolders();
            using var tx = _db.BeginTransaction();
            foreach (var group in files.Select(Path.GetFullPath).GroupBy(f => Normalize(Path.GetDirectoryName(f)!), StringComparer.OrdinalIgnoreCase))
            {
                if (folders.Any(f => !f.Removed && !f.OnlyPicked && Contains(f.Path, group.Key))) continue;
                var active = folders.Any(f => !f.Removed && f.Path.Equals(group.Key, StringComparison.OrdinalIgnoreCase));
                var id = Activate(group.Key, folders, onlyPicked: true, tx);
                // Chi aveva tolto la cartella e ora sceglie una foto vuole solo quella.
                if (!active) Run("DELETE FROM picked WHERE folder_id=$id", tx, ("$id", id));
                foreach (var file in group.Distinct(StringComparer.OrdinalIgnoreCase))
                    added += Scalar("INSERT OR IGNORE INTO picked(folder_id, name) VALUES ($id, $name) RETURNING 1", tx, ("$id", id), ("$name", Path.GetFileName(file))) is null ? 0 : 1;
                Run("UPDATE files SET missing=1 WHERE folder_id=$id AND path COLLATE NOCASE NOT IN (SELECT name FROM picked WHERE folder_id=$id)", tx, ("$id", id));
            }
            tx.Commit();
        }
        return added;
    }

    private sealed record StoredFolder(long Id, string Path, bool Removed, bool OnlyPicked);

    private List<StoredFolder> AllFolders() =>
        Query("SELECT id, path, removed, only_picked FROM folders", r => new StoredFolder(r.GetInt64(0), r.GetString(1), r.GetBoolean(2), r.GetBoolean(3)));

    /// <summary>Crea o riattiva la cartella. Se è una parte di una cartella tolta, ne eredita i file.</summary>
    private long Activate(string path, List<StoredFolder> folders, bool onlyPicked, SqliteTransaction tx)
    {
        var id = folders.FirstOrDefault(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase))?.Id
            ?? (long)Scalar("INSERT INTO folders(path) VALUES ($p) RETURNING id", tx, ("$p", path))!;
        Run("UPDATE folders SET removed=0, only_picked=$only WHERE id=$id", tx, ("$id", id), ("$only", onlyPicked ? 1 : 0));
        foreach (var old in folders.Where(f => f.Removed && f.Id != id && Contains(f.Path, path)))
        {
            var prefix = Path.GetRelativePath(old.Path, path) + Path.DirectorySeparatorChar;
            Run($"UPDATE files SET folder_id=$new, path=substr(path, length($prefix) + 1) WHERE folder_id=$old AND {Under}", tx,
                ("$new", id), ("$prefix", prefix), ("$old", old.Id));
        }
        return id;
    }

    private const string Under = "substr(path, 1, length($prefix)) = $prefix COLLATE NOCASE";

    /// <summary>
    /// Toglie la cartella dalla libreria. I file sul disco non vengono toccati, e LUMEN ricorda preferiti,
    /// album e tag nel caso la cartella torni.
    /// </summary>
    public void RemoveFolder(long id)
    {
        lock (_gate) Run("UPDATE folders SET removed=1 WHERE id=$id", null, ("$id", id));
    }

    public IReadOnlyList<KnownFile> KnownFiles()
    {
        lock (_gate)
            return Query("""
                SELECT f.id, f.folder_id, f.path, f.size, f.modified, p.fingerprint, f.cloud_only, f.missing
                FROM files f JOIN photos p ON p.id=f.photo_id JOIN folders d ON d.id=f.folder_id
                WHERE d.removed=0
                """,
                r => new KnownFile(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4),
                    r.IsDBNull(5) ? null : r.GetString(5), r.GetBoolean(6), r.GetBoolean(7)));
    }

    /// <summary>Le foto presenti ora nella libreria, per non importarle due volte. Dal telefono si hanno solo nome e dimensione.</summary>
    public (IReadOnlySet<string> Fingerprints, IReadOnlySet<(string Name, long Size)> Files) Present()
    {
        var files = KnownFiles().Where(f => !f.IsMissing).ToList();
        return (files.Where(f => f.Fingerprint is not null).Select(f => f.Fingerprint!).ToHashSet(),
            files.Select(f => (Path.GetFileName(f.RelativePath).ToUpperInvariant(), f.Size)).ToHashSet());
    }

    public void Apply(ScanChanges changes)
    {
        if (changes.IsEmpty) return;
        lock (_gate)
        {
            // La cartella può essere stata tolta mentre la scansione era in corso.
            var folders = Folders().Select(f => f.Id).ToHashSet();
            using var tx = _db.BeginTransaction();
            foreach (var p in changes.Added.Where(p => folders.Contains(p.FolderId)))
                Run("""
                    INSERT INTO files(photo_id, folder_id, path, size, modified, cloud_only, taken_at, width, height, camera_make, camera_model, duration, motion)
                    VALUES ($photo, $folder, $path, $size, $mod, $cloud, $taken, $w, $h, $make, $model, $duration, $motion)
                    """, tx, [.. Location(p), .. Details(p), ("$photo", PhotoWith(p.Fingerprint, tx) ?? CreatePhoto(p.Fingerprint, tx))]);
            foreach (var (id, p) in changes.Updated.Where(u => folders.Contains(u.Photo.FolderId)))
            {
                Run("""
                    UPDATE files SET folder_id=$folder, path=$path, size=$size, modified=$mod, cloud_only=$cloud, missing=0, deleted_at=NULL,
                        taken_at=$taken, width=$w, height=$h, camera_make=$make, camera_model=$model, duration=$duration, motion=$motion
                    WHERE id=$id
                    """, tx, [.. Location(p), .. Details(p), ("$id", id)]);
                SetContent(id, p.Fingerprint, tx);
            }
            foreach (var (id, p) in changes.Relocated.Where(u => folders.Contains(u.Photo.FolderId)))
                Run("""
                    UPDATE files SET folder_id=$folder, path=$path, size=$size, modified=$mod, cloud_only=$cloud, missing=0, deleted_at=NULL
                    WHERE id=$id
                    """, tx, [.. Location(p), ("$id", id)]);
            foreach (var id in changes.Missing)
                Run("UPDATE files SET missing=1 WHERE id=$id", tx, ("$id", id));
            Pair(tx);
            tx.Commit();
        }

        static (string, object?)[] Location(ScannedPhoto p) =>
            [("$folder", p.FolderId), ("$path", p.RelativePath), ("$size", p.Size), ("$mod", p.ModifiedTicks), ("$cloud", p.IsCloudOnly ? 1 : 0)];
        static (string, object?)[] Details(ScannedPhoto p) =>
            [("$taken", p.Metadata.TakenAt.Ticks), ("$w", p.Metadata.Width), ("$h", p.Metadata.Height),
             ("$make", p.Metadata.CameraMake), ("$model", p.Metadata.CameraModel),
             ("$duration", (long?)p.Metadata.Duration?.TotalMilliseconds), ("$motion", p.Metadata.IsMotion ? 1 : 0)];
    }

    /// <summary>"s" è la foto di cui "f" è la parte in movimento: stessa cartella e stesso nome, come li scrive l'iPhone.</summary>
    private const string Companion = """
        s.folder_id=f.folder_id AND s.path >= substr(f.path, 1, length(f.path) - 4) || '.' AND s.path < substr(f.path, 1, length(f.path) - 4) || '/'
            AND (s.path LIKE '%.heic' OR s.path LIKE '%.jpg' OR s.path LIKE '%.jpeg' OR s.path LIKE '%.heif')
        """;

    /// <summary>Una Live Photo è una foto sola: la sua parte in movimento si nasconde finché la foto le sta accanto.</summary>
    private void Pair(SqliteTransaction? tx = null)
    {
        const string paired = $"EXISTS (SELECT 1 FROM files s WHERE {Companion} AND s.missing=0)";
        Run($"UPDATE files AS f SET paired={paired} WHERE f.motion=1 AND f.path LIKE '%.mov' AND f.paired <> {paired}", tx);
    }

    private long? PhotoWith(string? fingerprint, SqliteTransaction tx) =>
        fingerprint is null ? null : (long?)Scalar("SELECT id FROM photos WHERE fingerprint=$fp", tx, ("$fp", fingerprint));

    private long CreatePhoto(string? fingerprint, SqliteTransaction tx) =>
        (long)Scalar("INSERT INTO photos(fingerprint, added_at) VALUES ($fp, $now) RETURNING id", tx, ("$fp", fingerprint), ("$now", DateTime.UtcNow.Ticks))!;

    /// <summary>
    /// Il contenuto di un file è cambiato. Se aveva copie identiche se ne separa, portando con sé preferito, album e tag;
    /// se è diventato uguale a un'altra foto si unisce a quella.
    /// </summary>
    private void SetContent(long file, string? fingerprint, SqliteTransaction tx)
    {
        var old = (long)Scalar("SELECT photo_id FROM files WHERE id=$f", tx, ("$f", file))!;
        var target = PhotoWith(fingerprint, tx);
        if (target == old) return;
        var alone = Scalar("SELECT 1 FROM files WHERE photo_id=$p AND id<>$f", tx, ("$p", old), ("$f", file)) is null;
        if (target is null && alone)
        {
            Run("UPDATE photos SET fingerprint=$fp WHERE id=$p", tx, ("$fp", fingerprint), ("$p", old));
            return;
        }
        var to = target ?? CreatePhoto(fingerprint, tx);
        Run("""
            UPDATE photos SET
                favorite=max(favorite, (SELECT favorite FROM photos WHERE id=$from)),
                added_at=min(added_at, (SELECT added_at FROM photos WHERE id=$from)),
                rotation=iif(rotation=0 AND edit IS NULL, (SELECT rotation FROM photos WHERE id=$from), rotation),
                edit=iif(rotation=0, coalesce(edit, (SELECT edit FROM photos WHERE id=$from)), edit),
                (taken_at, description, author, latitude, longitude) = (SELECT coalesce(photos.taken_at, o.taken_at), coalesce(photos.description, o.description), coalesce(photos.author, o.author),
                    iif(photos.latitude IS NULL, o.latitude, photos.latitude), iif(photos.latitude IS NULL, o.longitude, photos.longitude) FROM photos o WHERE o.id=$from)
            WHERE id=$to;
            INSERT OR IGNORE INTO album_photos(album_id, photo_id) SELECT album_id, $to FROM album_photos WHERE photo_id=$from;
            INSERT OR IGNORE INTO photo_tags(tag_id, photo_id) SELECT tag_id, $to FROM photo_tags WHERE photo_id=$from;
            UPDATE files SET photo_id=$to WHERE id=$file;
            """, tx, ("$from", old), ("$to", to), ("$file", file));
        if (alone) Run("DELETE FROM photos WHERE id=$p", tx, ("$p", old));
    }

    /// <summary>Crea al massimo una copia al giorno e conserva le ultime <paramref name="keep"/>.</summary>
    public void Backup(string directory, DateOnly today, int keep = 7)
    {
        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, $"lumen-{today:yyyy-MM-dd}.db");
        if (!File.Exists(target))
        {
            var temp = target + ".tmp";
            File.Delete(temp);
            lock (_gate) Run("VACUUM INTO $t", null, ("$t", temp));
            File.Move(temp, target);
        }
        foreach (var old in Directory.GetFiles(directory, "lumen-????-??-??.db").Order(StringComparer.Ordinal).Reverse().Skip(keep))
            File.Delete(old);
    }

    public void Dispose()
    {
        lock (_gate) _db.Dispose();
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool Contains(string parent, string path) =>
        path.Equals(parent, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(Path.EndsInDirectorySeparator(parent) ? parent : parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private SqliteCommand Command(string sql, SqliteTransaction? tx, (string, object?)[] args)
    {
        var command = _db.CreateCommand();
        command.CommandText = sql;
        command.Transaction = tx;
        foreach (var (name, value) in args) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    private void Run(string sql, SqliteTransaction? tx = null, params (string, object?)[] args)
    {
        using var command = Command(sql, tx, args);
        command.ExecuteNonQuery();
    }

    private object? Scalar(string sql, SqliteTransaction? tx = null, params (string, object?)[] args)
    {
        using var command = Command(sql, tx, args);
        return command.ExecuteScalar();
    }

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string, object?)[] args)
    {
        using var command = Command(sql, null, args);
        using var reader = command.ExecuteReader();
        var list = new List<T>();
        while (reader.Read()) list.Add(map(reader));
        return list;
    }
}

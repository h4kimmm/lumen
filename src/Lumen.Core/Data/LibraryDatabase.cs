using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Lumen.Core.Data;

/// <summary>Il database locale della libreria. I metodi sono sicuri tra thread diversi.</summary>
public sealed class LibraryDatabase : IDisposable
{
    private const int SchemaVersion = 1;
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
            library.Migrate();
            return library;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    private void Migrate()
    {
        var version = Convert.ToInt32(Scalar("PRAGMA user_version"), CultureInfo.InvariantCulture);
        if (version > SchemaVersion)
            throw new InvalidOperationException("La libreria è stata creata con una versione più recente di LUMEN.");
        if (version == SchemaVersion) return;
        using var tx = _db.BeginTransaction();
        Run("""
            CREATE TABLE folders (
                id INTEGER PRIMARY KEY,
                path TEXT NOT NULL UNIQUE COLLATE NOCASE);
            CREATE TABLE photos (
                id INTEGER PRIMARY KEY,
                folder_id INTEGER NOT NULL REFERENCES folders(id) ON DELETE CASCADE,
                path TEXT NOT NULL,
                size INTEGER NOT NULL,
                modified INTEGER NOT NULL,
                fingerprint TEXT,
                cloud_only INTEGER NOT NULL,
                missing INTEGER NOT NULL DEFAULT 0,
                taken_at INTEGER NOT NULL,
                width INTEGER NOT NULL,
                height INTEGER NOT NULL,
                camera_make TEXT,
                camera_model TEXT,
                favorite INTEGER NOT NULL DEFAULT 0,
                added_at INTEGER NOT NULL);
            CREATE INDEX photos_timeline ON photos(missing, taken_at DESC, id DESC);
            CREATE INDEX photos_folder ON photos(folder_id, path);
            PRAGMA user_version = 1;
            """, tx);
        tx.Commit();
    }

    public IReadOnlyList<LibraryFolder> Folders()
    {
        lock (_gate)
            return Query("SELECT id, path FROM folders ORDER BY path", r => new LibraryFolder(r.GetInt64(0), r.GetString(1)));
    }

    /// <summary>
    /// Aggiunge una cartella. Se è già compresa in un'altra non cambia nulla; se ne contiene altre,
    /// le loro foto passano alla nuova senza perdere preferiti e tag.
    /// </summary>
    public (long Id, FolderAddStatus Status) AddFolder(string path)
    {
        path = Normalize(path);
        lock (_gate)
        {
            var folders = Folders();
            if (folders.FirstOrDefault(f => Contains(f.Path, path)) is { } parent)
                return (parent.Id, FolderAddStatus.AlreadyIncluded);

            using var tx = _db.BeginTransaction();
            var id = (long)Scalar("INSERT INTO folders(path) VALUES ($p) RETURNING id", tx, ("$p", path))!;
            var children = folders.Where(f => Contains(path, f.Path)).ToList();
            foreach (var child in children)
            {
                var prefix = Path.GetRelativePath(path, child.Path) + Path.DirectorySeparatorChar;
                Run("UPDATE photos SET folder_id=$new, path=$prefix || path WHERE folder_id=$old", tx,
                    ("$new", id), ("$prefix", prefix), ("$old", child.Id));
                Run("DELETE FROM folders WHERE id=$old", tx, ("$old", child.Id));
            }
            tx.Commit();
            return (id, children.Count > 0 ? FolderAddStatus.AbsorbedExisting : FolderAddStatus.Added);
        }
    }

    /// <summary>Toglie la cartella dalla libreria. I file sul disco non vengono toccati.</summary>
    public void RemoveFolder(long id)
    {
        lock (_gate) Run("DELETE FROM folders WHERE id=$id", null, ("$id", id));
    }

    public IReadOnlyList<KnownFile> KnownFiles()
    {
        lock (_gate)
            return Query("SELECT id, folder_id, path, size, modified, fingerprint, cloud_only, missing FROM photos",
                r => new KnownFile(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4),
                    r.IsDBNull(5) ? null : r.GetString(5), r.GetBoolean(6), r.GetBoolean(7)));
    }

    public IReadOnlyList<PhotoItem> Timeline(bool favoritesOnly = false, long? folderId = null)
    {
        lock (_gate)
            return Query("""
                SELECT id, folder_id, path, fingerprint, taken_at, width, height, favorite, cloud_only
                FROM photos
                WHERE missing=0 AND ($fav=0 OR favorite=1) AND ($folder IS NULL OR folder_id=$folder)
                ORDER BY taken_at DESC, id DESC
                """,
                r => new PhotoItem(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
                    new DateTime(r.GetInt64(4)), r.GetInt32(5), r.GetInt32(6), r.GetBoolean(7), r.GetBoolean(8)),
                ("$fav", favoritesOnly ? 1 : 0), ("$folder", folderId));
    }

    public void SetFavorite(long id, bool favorite)
    {
        lock (_gate) Run("UPDATE photos SET favorite=$f WHERE id=$id", null, ("$f", favorite ? 1 : 0), ("$id", id));
    }

    public void Apply(ScanChanges changes)
    {
        if (changes.IsEmpty) return;
        lock (_gate)
        {
            // La cartella può essere stata tolta mentre la scansione era in corso.
            var folders = Folders().Select(f => f.Id).ToHashSet();
            using var tx = _db.BeginTransaction();
            var now = DateTime.UtcNow.Ticks;
            foreach (var p in changes.Added.Where(p => folders.Contains(p.FolderId)))
                Run("""
                    INSERT INTO photos(folder_id, path, size, modified, fingerprint, cloud_only, taken_at, width, height, camera_make, camera_model, added_at)
                    VALUES ($folder, $path, $size, $mod, $fp, $cloud, $taken, $w, $h, $make, $model, $now)
                    """, tx, [.. Location(p), .. Details(p), ("$now", now)]);
            foreach (var (id, p) in changes.Updated.Where(u => folders.Contains(u.Photo.FolderId)))
                Run("""
                    UPDATE photos SET folder_id=$folder, path=$path, size=$size, modified=$mod, cloud_only=$cloud, missing=0,
                        fingerprint=$fp, taken_at=$taken, width=$w, height=$h, camera_make=$make, camera_model=$model
                    WHERE id=$id
                    """, tx, [.. Location(p), .. Details(p), ("$id", id)]);
            foreach (var (id, p) in changes.Relocated.Where(u => folders.Contains(u.Photo.FolderId)))
                Run("""
                    UPDATE photos SET folder_id=$folder, path=$path, size=$size, modified=$mod, cloud_only=$cloud, missing=0
                    WHERE id=$id
                    """, tx, [.. Location(p), ("$id", id)]);
            foreach (var id in changes.Missing)
                Run("UPDATE photos SET missing=1 WHERE id=$id", tx, ("$id", id));
            tx.Commit();
        }

        static (string, object?)[] Location(ScannedPhoto p) =>
            [("$folder", p.FolderId), ("$path", p.RelativePath), ("$size", p.Size), ("$mod", p.ModifiedTicks), ("$cloud", p.IsCloudOnly ? 1 : 0)];
        static (string, object?)[] Details(ScannedPhoto p) =>
            [("$fp", p.Fingerprint), ("$taken", p.Metadata.TakenAt.Ticks), ("$w", p.Metadata.Width), ("$h", p.Metadata.Height),
             ("$make", p.Metadata.CameraMake), ("$model", p.Metadata.CameraModel)];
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

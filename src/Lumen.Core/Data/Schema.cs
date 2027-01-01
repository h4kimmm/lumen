namespace Lumen.Core.Data;

/// <summary>Un passo per ogni versione del database. I passi già usciti non si modificano.</summary>
internal static class Schema
{
    public static readonly string[] Steps =
    [
        """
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
        """,
        // La foto (preferito, album, tag) si separa dai file che la contengono: le copie identiche la condividono.
        """
        DROP INDEX photos_timeline;
        DROP INDEX photos_folder;
        ALTER TABLE photos RENAME TO old;
        ALTER TABLE folders ADD COLUMN removed INTEGER NOT NULL DEFAULT 0;
        CREATE TABLE photos (
            id INTEGER PRIMARY KEY,
            fingerprint TEXT UNIQUE,
            favorite INTEGER NOT NULL DEFAULT 0,
            added_at INTEGER NOT NULL);
        CREATE TABLE files (
            id INTEGER PRIMARY KEY,
            photo_id INTEGER NOT NULL REFERENCES photos(id),
            folder_id INTEGER NOT NULL REFERENCES folders(id) ON DELETE CASCADE,
            path TEXT NOT NULL,
            size INTEGER NOT NULL,
            modified INTEGER NOT NULL,
            cloud_only INTEGER NOT NULL,
            missing INTEGER NOT NULL DEFAULT 0,
            taken_at INTEGER NOT NULL,
            width INTEGER NOT NULL,
            height INTEGER NOT NULL,
            camera_make TEXT,
            camera_model TEXT);
        INSERT INTO photos(id, fingerprint, favorite, added_at)
            SELECT min(id), fingerprint, max(favorite), min(added_at) FROM old GROUP BY coalesce(fingerprint, '#' || id);
        INSERT INTO files(id, photo_id, folder_id, path, size, modified, cloud_only, missing, taken_at, width, height, camera_make, camera_model)
            SELECT o.id, coalesce((SELECT p.id FROM photos p WHERE p.fingerprint = o.fingerprint), o.id),
                o.folder_id, o.path, o.size, o.modified, o.cloud_only, o.missing, o.taken_at, o.width, o.height, o.camera_make, o.camera_model
            FROM old o;
        DROP TABLE old;
        CREATE INDEX files_photo ON files(photo_id);
        CREATE INDEX files_folder ON files(folder_id, path);
        CREATE TABLE albums (
            id INTEGER PRIMARY KEY,
            name TEXT NOT NULL);
        CREATE TABLE album_photos (
            album_id INTEGER NOT NULL REFERENCES albums(id) ON DELETE CASCADE,
            photo_id INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
            PRIMARY KEY (album_id, photo_id)) WITHOUT ROWID;
        CREATE INDEX album_photos_photo ON album_photos(photo_id);
        CREATE TABLE categories (
            id INTEGER PRIMARY KEY,
            name TEXT NOT NULL UNIQUE COLLATE NOCASE);
        CREATE TABLE tags (
            id INTEGER PRIMARY KEY,
            name TEXT NOT NULL UNIQUE COLLATE NOCASE,
            color INTEGER NOT NULL,
            category_id INTEGER REFERENCES categories(id) ON DELETE SET NULL);
        CREATE TABLE photo_tags (
            tag_id INTEGER NOT NULL REFERENCES tags(id) ON DELETE CASCADE,
            photo_id INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
            PRIMARY KEY (tag_id, photo_id)) WITHOUT ROWID;
        CREATE INDEX photo_tags_photo ON photo_tags(photo_id);
        """,
        // Rotazione: gradi in senso orario, il file originale non viene toccato. Eliminato: quando LUMEN lo ha messo nel Cestino.
        // Regole: solo per gli album intelligenti.
        """
        ALTER TABLE photos ADD COLUMN rotation INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE files ADD COLUMN deleted_at INTEGER;
        ALTER TABLE albums ADD COLUMN rules TEXT;
        """,
        // Foto aggiunte una per una: la loro cartella è nella libreria, ma contano solo i nomi scelti.
        """
        ALTER TABLE folders ADD COLUMN only_picked INTEGER NOT NULL DEFAULT 0;
        CREATE TABLE picked (
            folder_id INTEGER NOT NULL REFERENCES folders(id) ON DELETE CASCADE,
            name TEXT NOT NULL COLLATE NOCASE,
            PRIMARY KEY (folder_id, name)) WITHOUT ROWID;
        """,
        // Ritocchi: un elenco di valori, il file originale non viene toccato.
        "ALTER TABLE photos ADD COLUMN edit TEXT;",
        // Dati cambiati in LUMEN. Null vuol dire: come nel file.
        """
        ALTER TABLE photos ADD COLUMN taken_at INTEGER;
        ALTER TABLE photos ADD COLUMN latitude REAL;
        ALTER TABLE photos ADD COLUMN longitude REAL;
        ALTER TABLE photos ADD COLUMN description TEXT;
        ALTER TABLE photos ADD COLUMN author TEXT;
        """,
        // Ciò che il PC ha visto in una foto. Impronta, ritocco e giri dicono di quale versione della foto si parla.
        """
        CREATE TABLE insights (
            photo_id INTEGER PRIMARY KEY REFERENCES photos(id) ON DELETE CASCADE,
            model INTEGER NOT NULL,
            fingerprint TEXT NOT NULL,
            edit TEXT,
            rotation INTEGER NOT NULL,
            vector BLOB,
            colors INTEGER NOT NULL);
        """,
        // Video: la durata in millesimi di secondo. Motion: la parte in movimento di una Live Photo;
        // paired: la sua foto le sta accanto, quindi nella libreria si vede solo quella.
        """
        ALTER TABLE files ADD COLUMN duration INTEGER;
        ALTER TABLE files ADD COLUMN motion INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE files ADD COLUMN paired INTEGER NOT NULL DEFAULT 0;
        CREATE INDEX files_motion ON files(motion) WHERE motion=1;
        """,
    ];
}

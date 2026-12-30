using Lumen.Core.Data;

namespace Lumen.Core.Tests;

public sealed class LibraryDatabaseTests : IDisposable
{
    private readonly TempDirectory _dir = new();
    private LibraryDatabase _db;

    public LibraryDatabaseTests() => _db = LibraryDatabase.Open(_dir.File("lumen.db"));
    public void Dispose() { _db.Dispose(); _dir.Dispose(); }

    [Fact]
    public void Reopening_keeps_folders_photos_and_favorites()
    {
        var (folder, _) = _db.AddFolder("/foto");
        _db.Apply(Sample.Adding(Sample.Scanned(folder, "a.jpg")));
        _db.SetFavorite(_db.Photos(new())[0].Id, true);
        _db.Dispose();
        _db = LibraryDatabase.Open(_dir.File("lumen.db"));
        var photo = Assert.Single(_db.Photos(new()));
        Assert.True(photo.IsFavorite);
        Assert.Equal(Sample.Day, photo.TakenAt);
    }

    [Fact]
    public void Timeline_is_newest_first_and_filters_favorites()
    {
        var (folder, _) = _db.AddFolder("/foto");
        _db.Apply(Sample.Adding(Sample.Scanned(folder, "old.jpg", "1", Sample.Day.AddYears(-1)), Sample.Scanned(folder, "new.jpg", "2")));
        Assert.Equal(["new.jpg", "old.jpg"], _db.Photos(new()).Select(p => p.RelativePath));
        _db.SetFavorite(_db.Photos(new())[1].Id, true);
        Assert.Equal("old.jpg", Assert.Single(_db.Photos(new(Favorites: true))).RelativePath);
    }

    [Fact]
    public void Missing_photo_is_hidden_and_returns_with_its_favorite()
    {
        var (folder, _) = _db.AddFolder("/foto");
        _db.Apply(Sample.Adding(Sample.Scanned(folder, "a.jpg")));
        var id = _db.Photos(new())[0].Id;
        _db.SetFavorite(id, true);
        _db.Apply(new ScanChanges([], [], [], [id]));
        Assert.Empty(_db.Photos(new()));
        _db.Apply(new ScanChanges([], [(id, Sample.Scanned(folder, "b/a.jpg"))], [], []));
        var photo = Assert.Single(_db.Photos(new()));
        Assert.Equal((id, "b/a.jpg", true), (photo.Id, photo.RelativePath, photo.IsFavorite));
    }

    [Fact]
    public void Nested_folder_is_already_included_and_parent_absorbs_children()
    {
        var (child, _) = _db.AddFolder("/foto/mare");
        Assert.Equal((child, FolderAddStatus.AlreadyIncluded), _db.AddFolder("/foto/mare/2026"));
        Assert.Equal(FolderAddStatus.Added, _db.AddFolder("/foto/mare-altro").Status);
        _db.Apply(Sample.Adding(Sample.Scanned(child, "a.jpg")));
        _db.SetFavorite(_db.Photos(new())[0].Id, true);

        var (parent, status) = _db.AddFolder("/foto");
        Assert.Equal(FolderAddStatus.AbsorbedExisting, status);
        Assert.Single(_db.Folders());
        var photo = Assert.Single(_db.Photos(new()));
        Assert.Equal((parent, Path.Combine("mare", "a.jpg"), true), (photo.FolderId, photo.RelativePath, photo.IsFavorite));
    }

    [Fact]
    public void Changes_for_a_removed_folder_are_ignored()
    {
        var (folder, _) = _db.AddFolder("/foto");
        _db.RemoveFolder(folder);
        _db.Apply(Sample.Adding(Sample.Scanned(folder, "a.jpg")));
        Assert.Empty(_db.KnownFiles());
    }

    [Fact]
    public void Backup_once_a_day_keeps_the_last_seven_and_opens()
    {
        _db.AddFolder("/foto");
        var backups = _dir.File("backup");
        for (var i = 0; i < 9; i++) { _db.Backup(backups, new DateOnly(2026, 12, 1).AddDays(i)); _db.Backup(backups, new DateOnly(2026, 12, 1).AddDays(i)); }
        var files = Directory.GetFiles(backups).Select(Path.GetFileName).Order().ToList();
        Assert.Equal(7, files.Count);
        Assert.Equal("lumen-2026-12-03.db", files[0]);
        using var restored = LibraryDatabase.Open(Path.Combine(backups, files[^1]!));
        Assert.Single(restored.Folders());
    }
}

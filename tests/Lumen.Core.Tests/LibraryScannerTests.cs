using Lumen.Core.Data;
using Lumen.Core.Scanning;

namespace Lumen.Core.Tests;

public sealed class LibraryScannerTests : IDisposable
{
    private readonly TempDirectory _dir = new();
    private readonly LibraryDatabase _db;
    private readonly FakeDisk _disk = new();
    private int _batches;

    public LibraryScannerTests()
    {
        _db = LibraryDatabase.Open(_dir.File("lumen.db"));
        _db.AddFolder("/foto");
    }

    public void Dispose() { _db.Dispose(); _dir.Dispose(); }

    private ScanResult Scan(int batch = 64)
    {
        _disk.Opened.Clear();
        _batches = 0;
        return new LibraryScanner(_disk, batch).Scan(_db.Folders(), _db.KnownFiles(), c => { _batches++; _db.Apply(c); });
    }

    private PhotoItem Photo(string path) => Assert.Single(_db.Photos(new()), p => Slashes(p.RelativePath) == path);
    private static string Slashes(string path) => path.Replace('\\', '/');
    private long Favorite(string path) { var id = Photo(path).Id; _db.SetFavorite(id, true); return id; }
    private void AssertKept(long id, string path) { var p = Photo(path); Assert.Equal((id, true), (p.Id, p.IsFavorite)); }

    [Fact]
    public void First_scan_adds_supported_files_only_and_second_reads_nothing()
    {
        _disk.Put("/foto/a.jpg", "a"); _disk.Put("/foto/mare/b.HEIC", "b"); _disk.Put("/foto/note.txt", "x");
        Assert.Equal(2, Scan().Seen);
        Assert.Equal(["a.jpg", "mare/b.HEIC"], _db.Photos(new()).Select(p => Slashes(p.RelativePath)).Order());
        Scan();
        Assert.Empty(_disk.Opened);
        Assert.Equal(0, _batches);
    }

    [Fact]
    public void Large_scans_arrive_in_batches()
    {
        for (var i = 0; i < 10; i++) _disk.Put($"/foto/{i}.jpg", $"{i}");
        Scan(batch: 4);
        Assert.Equal(3, _batches);
        Assert.Equal(10, _db.Photos(new()).Count);
    }

    [Theory, InlineData("/foto/mare/a.jpg", "mare/a.jpg"), InlineData("/foto/tramonto.jpg", "tramonto.jpg")]
    public void Moved_or_renamed_photo_keeps_identity(string target, string relative)
    {
        _disk.Put("/foto/a.jpg", "a"); Scan();
        var id = Favorite("a.jpg");
        _disk.Move("/foto/a.jpg", target);
        Scan();
        AssertKept(id, relative);
        Assert.Single(_db.KnownFiles());
    }

    [Fact]
    public void Photo_moved_between_library_folders_keeps_identity()
    {
        var (other, _) = _db.AddFolder("/archivio");
        _disk.Put("/foto/a.jpg", "a"); Scan();
        var id = Favorite("a.jpg");
        _disk.Move("/foto/a.jpg", "/archivio/a.jpg");
        Scan();
        AssertKept(id, "a.jpg");
        Assert.Equal(other, Photo("a.jpg").FolderId);
    }

    [Fact]
    public void Edited_photo_keeps_identity_and_gets_a_new_fingerprint()
    {
        _disk.Put("/foto/a.jpg", "a"); Scan();
        var id = Favorite("a.jpg");
        var before = Photo("a.jpg").Fingerprint;
        _disk.Put("/foto/a.jpg", "a2", modified: 2); Scan();
        AssertKept(id, "a.jpg");
        Assert.NotEqual(before, Photo("a.jpg").Fingerprint);
    }

    [Fact]
    public void Identical_files_are_one_photo_that_survives_until_the_last_copy()
    {
        _disk.Put("/foto/a.jpg", "a"); Scan();
        var id = Favorite("a.jpg");
        _disk.Put("/foto/copia.jpg", "a"); Scan();
        AssertKept(id, "a.jpg");
        Assert.Equal(2, Photo("a.jpg").Copies);
        _disk.Files.Remove("/foto/a.jpg"); Scan();
        AssertKept(id, "copia.jpg");
        Assert.Equal(1, Photo("copia.jpg").Copies);
    }

    [Fact]
    public void Two_identical_photos_moved_together_stay_one_photo()
    {
        _disk.Put("/foto/a.jpg", "x"); _disk.Put("/foto/b.jpg", "x"); Scan();
        var id = Favorite("a.jpg");
        _disk.Move("/foto/b.jpg", "/foto/n/b.jpg"); _disk.Move("/foto/a.jpg", "/foto/n/a.jpg");
        Scan();
        AssertKept(id, "n/a.jpg");
        Assert.Equal(["n/a.jpg", "n/b.jpg"], _db.Copies(id).Select(c => Slashes(c.RelativePath)).Order());
    }

    [Fact]
    public void Editing_one_copy_splits_it_and_both_keep_what_the_user_did()
    {
        _disk.Put("/foto/a.jpg", "x"); _disk.Put("/foto/b.jpg", "x"); Scan();
        var id = Favorite("a.jpg");
        var album = _db.CreateAlbum("Mare"); _db.AddToAlbum(album, [id]);
        _disk.Put("/foto/b.jpg", "y", modified: 2); Scan();
        Assert.Equal(["a.jpg", "b.jpg"], _db.Photos(new(Favorites: true, AlbumId: album)).Select(p => p.RelativePath).Order());
        // Riportata uguale all'altra, torna a essere la stessa foto.
        _disk.Put("/foto/b.jpg", "x", modified: 3); Scan();
        Assert.Equal((id, 2), (Assert.Single(_db.Photos(new())).Id, Photo("a.jpg").Copies));
    }

    [Theory, InlineData("/foto"), InlineData("/foto/mare"), InlineData("/")]
    public void Removed_folder_remembers_everything_when_it_returns(string again)
    {
        _disk.Put("/foto/mare/a.jpg", "a"); _disk.Put("/foto/mare/nuvola.jpg", "b").Cloud = true; Scan();
        var tag = _db.CreateTag("Estate", 0);
        foreach (var photo in _db.Photos(new())) { _db.SetFavorite(photo.Id, true); _db.SetTag(tag, [photo.Id], true); }
        _db.RemoveFolder(_db.Folders()[0].Id);
        Assert.Empty(_db.Folders()); Assert.Empty(_db.Photos(new())); Assert.Equal(0, Assert.Single(_db.Tags()).Count);
        Scan();
        _db.AddFolder(again); Scan();
        Assert.Equal(2, _db.Photos(new(Favorites: true, TagId: tag)).Count);
        Assert.Equal(2, _db.KnownFiles().Count);
    }

    [Fact]
    public void Cloud_only_files_are_never_merged_until_their_content_is_known()
    {
        var a = _disk.Put("/foto/a.jpg", "x"); var b = _disk.Put("/foto/b.jpg", "x"); a.Cloud = b.Cloud = true;
        Scan();
        Assert.Equal(2, _db.Photos(new()).Count);
        Favorite("b.jpg");
        a.Cloud = b.Cloud = false; Scan();
        Assert.Equal((2, true), (Assert.Single(_db.Photos(new())).Copies, _db.Photos(new())[0].IsFavorite));
    }

    [Fact]
    public void Deleted_photo_disappears_and_returns_with_its_favorite()
    {
        _disk.Put("/foto/a.jpg", "a"); Scan();
        var id = Favorite("a.jpg");
        _disk.Files.Clear(); Scan();
        Assert.Empty(_db.Photos(new()));
        Scan();
        Assert.Equal(0, _batches);
        _disk.Put("/foto/ripristinata.jpg", "a", modified: 5); Scan();
        AssertKept(id, "ripristinata.jpg");
        _disk.Files.Clear(); Scan();
        _disk.Put("/foto/ripristinata.jpg", "a", modified: 5); Scan();
        AssertKept(id, "ripristinata.jpg");
    }

    [Fact]
    public void Unplugged_disk_keeps_every_photo()
    {
        _disk.Put("/foto/a.jpg", "a"); Scan();
        _disk.Offline.Add("/foto");
        Assert.Equal("/foto", FakeDisk.Key(Assert.Single(Scan().OfflineFolders).Path));
        Assert.Single(_db.Photos(new()));
    }

    [Fact]
    public void Disk_unplugged_during_the_scan_keeps_every_photo()
    {
        _disk.Put("/foto/a.jpg", "a"); _disk.Put("/foto/mare/b.jpg", "b"); Scan();
        _disk.UnplugWhenListing = "/foto/mare";
        Assert.Single(Scan().OfflineFolders);
        Assert.Equal(2, _db.Photos(new()).Count);
    }

    [Fact]
    public void Denied_subfolder_keeps_its_photos_and_the_rest_is_scanned()
    {
        _disk.Put("/foto/privata/a.jpg", "a"); _disk.Put("/foto/b.jpg", "b"); Scan();
        _disk.Denied.Add("/foto/privata"); _disk.Files.Remove("/foto/b.jpg");
        Assert.Contains("/foto/privata", Scan().Unreadable.Select(FakeDisk.Key));
        Assert.Equal("privata/a.jpg", Slashes(Assert.Single(_db.Photos(new())).RelativePath));
    }

    [Fact]
    public void Locked_or_empty_file_is_reported_and_picked_up_later()
    {
        _disk.Put("/foto/a.jpg", "a").Locked = true; _disk.Put("/foto/vuota.jpg", ""); _disk.Put("/foto/c.jpg", "c");
        Assert.Equal(2, Scan().Unreadable.Count);
        Assert.Single(_db.Photos(new()));
        _disk.Files["/foto/a.jpg"].Locked = false;
        Scan();
        Assert.Equal(2, _db.Photos(new()).Count);
    }

    [Fact]
    public void Cloud_only_photo_is_listed_but_never_opened()
    {
        var file = _disk.Put("/foto/a.jpg", "a"); file.Cloud = true;
        Scan(); Scan();
        Assert.Empty(_disk.Opened);
        Assert.True(Photo("a.jpg").IsCloudOnly);
        var id = Favorite("a.jpg");

        _disk.Move("/foto/a.jpg", "/foto/mare/a.jpg"); Scan();
        Assert.Empty(_disk.Opened);
        AssertKept(id, "mare/a.jpg");

        file.Cloud = false; Scan();
        AssertKept(id, "mare/a.jpg");
        var fingerprint = Photo("mare/a.jpg").Fingerprint;
        Assert.NotNull(fingerprint);

        file.Cloud = true; Scan();
        Assert.Empty(_disk.Opened);
        Assert.Equal(fingerprint, Photo("mare/a.jpg").Fingerprint);
    }

    [Fact]
    public void Real_disk_is_read_without_changing_the_files()
    {
        var photos = Directory.CreateDirectory(_dir.File("vere")).FullName;
        var path = Path.Combine(photos, "a.jpg");
        File.WriteAllBytes(path, Sample.Jpeg(400, 300, 6));
        var (bytes, time) = (File.ReadAllBytes(path), File.GetLastWriteTimeUtc(path));
        var folder = new LibraryFolder(9, photos);
        ScanChanges? changes = null;
        new LibraryScanner(new DiskFileSource()).Scan([folder], [], c => changes = c);
        Assert.Equal((300, 400), (changes!.Added[0].Metadata.Width, changes.Added[0].Metadata.Height));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(time, File.GetLastWriteTimeUtc(path));
        Assert.Single(Directory.GetFiles(photos));
    }

    private IEnumerable<string> Paths() => _db.Photos(new()).Select(p => Slashes(p.RelativePath)).Order();

    [Fact]
    public void Picked_photos_come_without_the_rest_of_their_folder()
    {
        _disk.Put("/altro/a.jpg", "a"); _disk.Put("/altro/b.jpg", "b"); _disk.Put("/altro/sub/c.jpg", "c"); _disk.Put("/foto/d.jpg", "d");
        Assert.Equal(1, _db.AddPhotos(["/altro/a.jpg", "/foto/d.jpg"]));
        Scan();
        Assert.Equal(["a.jpg", "d.jpg"], Paths());
        Assert.Equal(0, _db.AddPhotos(["/altro/a.jpg"]));

        // Seguire poi tutta la cartella tiene ciò che si era scelto.
        var id = Favorite("a.jpg");
        _db.AddFolder("/altro");
        Scan();
        Assert.Equal(["a.jpg", "b.jpg", "d.jpg", "sub/c.jpg"], Paths());
        AssertKept(id, "a.jpg");
    }

    [Fact]
    public void Picking_from_a_removed_folder_brings_back_only_that_photo()
    {
        _disk.Put("/foto/mare/a.jpg", "a"); _disk.Put("/foto/mare/b.jpg", "b");
        Scan();
        var id = Favorite("mare/a.jpg");
        _db.RemoveFolder(Assert.Single(_db.Folders()).Id);
        Assert.Equal(1, _db.AddPhotos(["/foto/mare/a.jpg"]));
        Scan();
        AssertKept(id, "a.jpg");
        Assert.Equal(["a.jpg"], Paths());

        _db.RemoveFolder(Assert.Single(_db.Folders()).Id);
        _db.AddPhotos(["/foto/mare/b.jpg"]);
        Scan();
        Assert.Equal(["b.jpg"], Paths());
        _db.AddFolder("/foto");
        Scan();
        Assert.Equal(["mare/a.jpg", "mare/b.jpg"], Paths());
        AssertKept(id, "mare/a.jpg");
    }

    [Fact]
    public void Followed_folder_inside_a_picked_one_is_added_whole()
    {
        _disk.Put("/altro/a.jpg", "a"); _disk.Put("/altro/sub/c.jpg", "c");
        _db.AddPhotos(["/altro/a.jpg"]);
        Assert.Equal(FolderAddStatus.Added, _db.AddFolder("/altro/sub").Status);
        Scan();
        Assert.Equal(["a.jpg", "c.jpg"], Paths());
    }
}

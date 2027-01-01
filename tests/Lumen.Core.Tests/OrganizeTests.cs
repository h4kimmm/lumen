using System.Diagnostics;
using Lumen.Core.Data;
using Lumen.Core.Editing;
using Lumen.Core.Writing;
using Lumen.Core.Search;
using Microsoft.Data.Sqlite;

namespace Lumen.Core.Tests;

public sealed class OrganizeTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 30);
    private readonly TempDirectory _dir = new();
    private readonly LibraryDatabase _db;
    private readonly long _folder;

    public OrganizeTests()
    {
        _db = LibraryDatabase.Open(_dir.File("lumen.db"));
        _folder = _db.AddFolder("/foto").Id;
    }

    public void Dispose() { _db.Dispose(); _dir.Dispose(); }

    private long Add(string path, DateTime? taken = null, string? model = null)
    {
        var photo = Sample.Scanned(_folder, path, "f" + path, taken);
        _db.Apply(Sample.Adding(photo with { Metadata = photo.Metadata with { CameraModel = model } }));
        return _db.Photos(new()).Single(p => p.RelativePath == path).Id;
    }

    private string[] Find(string text) => [.. _db.Photos(new(Search: SearchQuery.Parse(text, Today))).Select(p => p.RelativePath).Order(StringComparer.Ordinal)];

    [Fact]
    public void Library_of_the_first_version_is_upgraded_and_copied()
    {
        var path = _dir.File("vecchia.db");
        using (var old = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            old.Open();
            using var c = old.CreateCommand();
            c.CommandText = Schema.Steps[0] + """
                PRAGMA user_version=1;
                INSERT INTO folders VALUES (1, '/foto');
                INSERT INTO photos VALUES (1,1,'a.jpg',1,1,'x',0,0,9,4,3,NULL,NULL,0,50), (2,1,'copia.jpg',1,1,'x',0,0,9,4,3,NULL,NULL,1,40),
                    (3,1,'n1.jpg',1,1,NULL,1,0,8,4,3,NULL,NULL,1,30), (4,1,'n2.jpg',1,1,NULL,1,0,7,4,3,NULL,NULL,0,30);
                """;
            c.ExecuteNonQuery();
        }
        using (var db = LibraryDatabase.Open(path))
        {
            Assert.Equal([("a.jpg", true, 2), ("n1.jpg", true, 1), ("n2.jpg", false, 1)], db.Photos(new()).Select(p => (p.RelativePath, p.IsFavorite, p.Copies)));
            Assert.Equal(4, db.KnownFiles().Count);
        }
        using var copy = new SqliteConnection($"Data Source={path}.v1;Pooling=False");
        copy.Open();
        using var count = copy.CreateCommand();
        count.CommandText = "SELECT count(*) FROM photos";
        Assert.Equal(4L, count.ExecuteScalar());
    }

    [Fact]
    public void Photo_can_be_in_many_albums_and_deleting_an_album_keeps_it()
    {
        var (a, b) = (Add("a.jpg"), Add("b.jpg"));
        var (sea, best) = (_db.CreateAlbum("Mare"), _db.CreateAlbum(" Belle "));
        _db.AddToAlbum(sea, [a, b, a]); _db.AddToAlbum(best, [a]);
        Assert.Equal([("Belle", 1), ("Mare", 2)], _db.Albums().Select(x => (x.Name, x.Count)));
        Assert.Equal("fb.jpg", _db.Albums()[1].Cover);
        _db.RemoveFromAlbum(sea, [b]);
        Assert.Equal(a, Assert.Single(_db.Photos(new(AlbumId: sea))).Id);
        _db.DeleteAlbum(sea);
        Assert.Equal(2, _db.Photos(new()).Count);
        Assert.Throws<ArgumentException>(() => _db.CreateAlbum("  "));
    }

    [Fact]
    public void Tags_have_unique_names_and_survive_their_category()
    {
        var (a, b) = (Add("a.jpg"), Add("b.jpg"));
        var lisbon = _db.CreateTag("Lisbona", 2);
        Assert.Equal(lisbon, _db.CreateTag("lisbona", 5));
        var alps = _db.CreateTag("Alpi", 1);
        var travel = _db.CreateCategory("Viaggi");
        Assert.True(_db.UpdateTag(new(lisbon, "Lisbona", 2, travel)));
        Assert.False(_db.UpdateTag(new(alps, "LISBONA", 1, null)));
        _db.SetTag(lisbon, [a, b], true); _db.SetTag(alps, [b], true);
        Assert.Equal(2, _db.Photos(new(CategoryId: travel)).Count);
        Assert.Equal((2, 1), (_db.TagsOf([a, b])[lisbon], _db.TagsOf([a, b])[alps]));
        _db.SetTag(lisbon, [a], false);
        Assert.Equal(b, Assert.Single(_db.Photos(new(TagId: lisbon))).Id);
        _db.DeleteCategory(travel);
        Assert.Null(_db.Tags().Single(t => t.Id == lisbon).CategoryId);
    }

    [Fact]
    public void Subfolder_shows_its_photos_and_those_below()
    {
        string P(params string[] parts) => Path.Combine(parts);
        Add("a.jpg"); Add(P("Mare", "b.jpg")); Add(P("Mare", "Sera", "c.jpg")); Add(P("Mare nero", "d.jpg"));
        Assert.Equal(2, _db.Photos(new(FolderId: _folder, SubPath: "mare")).Count);
        var root = Assert.Single(FolderTree.Build(_db.Folders(), _db.Places()));
        Assert.Equal([("Mare", 2), ("Mare nero", 1)], root.Children.Select(c => (c.Name, c.Count)));
        Assert.Equal(4, root.Count);
        Assert.Equal(P("Mare", "Sera"), Assert.Single(root.Children[0].Children).SubPath);
    }

    [Fact]
    public void Recent_shows_only_photos_added_after_the_given_time()
    {
        Add("a.jpg");
        Assert.Single(_db.Photos(new(AddedSince: DateTime.UtcNow.AddDays(-30))));
        Assert.Equal(new(1, 0, 1), _db.Counts(DateTime.UtcNow.AddDays(-30)));
        Assert.Empty(_db.Photos(new(AddedSince: DateTime.UtcNow.AddMinutes(1))));
    }

    [Fact]
    public void Missing_copies_disappear_at_once()
    {
        var id = Add("a.jpg");
        _db.MarkDeleted(_db.Copies(id).Select(c => c.Id), DateTime.UtcNow);
        Assert.Empty(_db.Photos(new()));
    }

    [Fact]
    public void Search_finds_the_photos_of_a_smart_album_by_its_name()
    {
        _db.Apply(Sample.Adding(Sample.Scanned(_folder, "a.jpg", "sa"), Sample.Scanned(_folder, "b.png", "sb")));
        _db.CreateAlbum("Ritagli", new(true, [new(RuleKind.Format, "png")]));
        Assert.Equal("b.png", Assert.Single(_db.Photos(new(Search: SearchQuery.Parse("ritagli", new(2026, 8, 30))))).RelativePath);
        Assert.Empty(_db.Photos(new(Search: SearchQuery.Parse("ritagli mare", new(2026, 8, 30)))));
    }

    [Fact]
    public void Search_reads_names_albums_tags_camera_and_dates()
    {
        var sea = Add("IMG_1.jpg", new(2025, 8, 22, 9, 0, 0), "Pixel 9");
        Add("Città.jpg", new(2025, 9, 1)); Add("vacanze 2025.jpg", new(2024, 8, 1));
        _db.AddToAlbum(_db.CreateAlbum("Mare d'estate"), [sea]);
        var tag = _db.CreateTag("Lisbona", 0); _db.SetTag(tag, [sea], true);
        _db.UpdateTag(new(tag, "Lisbona", 0, _db.CreateCategory("Viaggi")));

        foreach (var text in new[] { "mare", "LISBONA", "viaggi", "pixel", "mare agosto 2025", "foto al mare di agosto", "22 agosto 2025", "22/8/2025", "2025-08", "22 agosto", "mare lisbona" })
            Assert.Equal(["IMG_1.jpg"], Find(text));
        Assert.Equal(["Città.jpg"], Find("citta"));
        Assert.Equal(["IMG_1.jpg", "vacanze 2025.jpg"], Find("agosto"));
        Assert.Equal(3, Find("2025").Length);
        Assert.Empty(Find("mare settembre"));
        Assert.Empty(Find("mare montagna"));
        Assert.Empty(Find("oggi"));
    }

    [Theory]
    [InlineData("31/02/2025", null, null, null, 1)]
    [InlineData("ieri", 2026, 12, 29, 0)]
    [InlineData("img_2044 2044", null, null, null, 2)]
    [InlineData("maggio", null, 5, null, 0)]
    [InlineData("40 maggio 2020", 2020, 5, null, 1)]
    [InlineData("  ", null, null, null, 0)]
    public void Dates_are_recognised_only_when_they_make_sense(string text, int? year, int? month, int? day, int words)
    {
        var query = SearchQuery.Parse(text, Today);
        Assert.Equal((year, month, day), (query.Date?.Year, query.Date?.Month, query.Date?.Day));
        Assert.Equal(words, query.Words.Count);
    }

    [Fact]
    public void Fifty_thousand_photos_are_listed_and_searched_quickly()
    {
        _db.Apply(Sample.Adding([.. Enumerable.Range(0, 50_000).Select(i => Sample.Scanned(_folder, Path.Combine($"Cartella {i / 200}", $"IMG_{i}.jpg"), $"f{i}", Sample.Day.AddHours(-i)))]));
        _db.Photos(new());
        var clock = Stopwatch.StartNew();
        Assert.Equal(50_000, _db.Photos(new()).Count);
        var list = clock.ElapsedMilliseconds; clock.Restart();
        Assert.NotEmpty(Find("img_4999 cartella"));
        var search = clock.ElapsedMilliseconds; clock.Restart();
        FolderTree.Build(_db.Folders(), _db.Places()); _db.Counts(DateTime.UtcNow); _db.Albums();
        // Larghi rispetto agli obiettivi: le macchine di prova sono lente. I valori veri si misurano sul PC.
        Assert.True(list < 1500 && search < 1500 && clock.ElapsedMilliseconds < 1500, $"elenco {list} ms, ricerca {search} ms, cartelle {clock.ElapsedMilliseconds} ms");
        Console.WriteLine($"MISURA elenco {list} ms, ricerca {search} ms, barra laterale {clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Changed_details_win_over_the_file_everywhere_and_can_go_back()
    {
        var (a, b) = (Add("a.jpg"), Add("b.jpg"));
        var file = _db.Photos(new()).Single(p => p.Id == a).TakenAt;
        Assert.Equal(new FileDetails(), _db.Details(a));

        var details = new FileDetails(new DateTime(1987, 3, 4, 5, 6, 7), 38.5, -9.25, "Nonna in giardino", "Zia Pia");
        _db.SetDetails(a, details);

        Assert.Equal(details, _db.Details(a));
        Assert.Equal((b, a), (_db.Photos(new())[0].Id, _db.Photos(new())[1].Id));
        Assert.Equal(a, _db.Photos(new(Sort: PhotoSort.Oldest))[0].Id);
        foreach (var search in new[] { "marzo 1987", "4 marzo", "1987", "nonna", "pia" }) Assert.EndsWith("a.jpg", Assert.Single(Find(search)));
        Assert.Equal(a, Assert.Single(_db.Photos(new(Rules: new(true, [new(RuleKind.Date, "1987-03")])))).Id);

        _db.SetDetails(a, new());
        Assert.Equal(file, _db.Photos(new()).Single(p => p.Id == a).TakenAt);
    }

    [Fact]
    public void Copies_written_one_after_the_other_keep_their_details_and_meet_again()
    {
        var first = Sample.Scanned(_folder, "a.jpg", "prima");
        var second = Sample.Scanned(_folder, "b.jpg", "prima");
        _db.Apply(Sample.Adding(first, second));
        var photo = Assert.Single(_db.Photos(new()));
        var details = new FileDetails(new DateTime(2001, 2, 3), 45, 9, "Molo", "Pia");
        _db.SetDetails(photo.Id, details);
        var files = _db.Copies(photo.Id);
        var changed = new[] { first with { Fingerprint = "dopo" }, second with { Fingerprint = "dopo" } };

        foreach (var file in files)
        {
            _db.Apply(new ScanChanges([], [(file.Id, changed.Single(c => file.FullPath.EndsWith(c.RelativePath)))], [], []));
            Assert.All(_db.Photos(new()), p => Assert.Equal(details, _db.Details(p.Id)));
        }

        Assert.Equal(2, _db.Copies(Assert.Single(_db.Photos(new())).Id).Count);
    }

    [Fact]
    public void Copies_written_together_remain_the_same_photo()
    {
        var first = Sample.Scanned(_folder, "a.jpg", "prima");
        var second = Sample.Scanned(_folder, "b.jpg", "prima");
        _db.Apply(Sample.Adding(first, second, Sample.Scanned(_folder, "c.jpg", "altra")));
        var id = _db.Photos(new()).Single(p => p.Copies == 2).Id;

        _db.SetWritten(id, "altra");
        Assert.Equal("prima", _db.Photos(new()).Single(p => p.Id == id).Fingerprint);
        _db.SetWritten(id, "dopo");
        foreach (var file in _db.Copies(id))
            _db.Apply(new ScanChanges([], [(file.Id, (file.FullPath.EndsWith("a.jpg") ? first : second) with { Fingerprint = "dopo" })], [], []));

        Assert.Equal(2, _db.Photos(new()).Single(p => p.Id == id).Copies);
    }

    [Fact]
    public void An_edit_changes_shown_size_and_picture_and_an_empty_one_brings_the_photo_back()
    {
        var id = Add("a.jpg");
        var before = _db.Photos(new())[0];
        _db.AddToAlbum(_db.CreateAlbum("Mare"), [id]);
        var edit = new PhotoEdit(Contrast: 20, Crop: new(0, 0, 0.5, 1));

        _db.SetEdit(id, edit, 90);

        var after = _db.Photos(new())[0];
        Assert.Equal((before.Height, before.Width / 2, edit), (after.Width, after.Height, after.Edit));
        Assert.StartsWith(before.Fingerprint + "-", after.Picture);
        Assert.Equal((after.Picture, 90), (_db.Albums()[0].Cover, _db.Albums()[0].CoverRotation));

        _db.SetEdit(id, PhotoEdit.None, 0);
        Assert.Equal(before, _db.Photos(new())[0]);
    }

    [Fact]
    public void Rotating_a_photo_swaps_its_shown_size_and_comes_back_after_four_turns()
    {
        var id = Add("a.jpg");
        var before = _db.Photos(new())[0];
        _db.AddToAlbum(_db.CreateAlbum("Mare"), [id]);

        _db.Rotate([id]);

        var turned = _db.Photos(new())[0];
        Assert.Equal((before.Height, before.Width, 90), (turned.Width, turned.Height, turned.Rotation));
        Assert.Equal((before.Fingerprint, 90), (_db.Albums()[0].Cover, _db.Albums()[0].CoverRotation));
        _db.Rotate([id]);
        Assert.Equal((before.Width, before.Height, 180), (_db.Photos(new())[0].Width, _db.Photos(new())[0].Height, _db.Photos(new())[0].Rotation));
        _db.Rotate([id]);
        _db.Rotate([id]);
        Assert.Equal(before, _db.Photos(new())[0]);
    }

    [Fact]
    public void Photo_back_from_the_bin_finds_its_favorite_album_and_tags()
    {
        var id = Add("a.jpg");
        var (album, tag) = (_db.CreateAlbum("Mare"), _db.CreateTag("Sole", 0));
        _db.SetFavorite(id, true); _db.AddToAlbum(album, [id]); _db.SetTag(tag, [id], true);
        var file = _db.Copies(id).Single();

        _db.MarkDeleted([file.Id], DateTime.UtcNow);
        Assert.Empty(_db.Photos(new()));
        Assert.Equal((file.Id, file.FullPath), (_db.Deleted().Single().Id, _db.Deleted().Single().FullPath));

        _db.MarkRestored([file.Id]);
        Assert.Empty(_db.Deleted());
        Assert.True(_db.Photos(new(AlbumId: album, TagId: tag)).Single().IsFavorite);
    }

    [Fact]
    public void A_file_opened_from_Explorer_is_recognized_only_if_it_is_in_the_library()
    {
        var id = Add(Path.Combine("mare", "a.jpg"));
        Assert.Equal(id, _db.PhotoAt("/foto/mare/A.JPG"));
        Assert.Null(_db.PhotoAt("/foto/mare/b.jpg"));
        Assert.Null(_db.PhotoAt("/fotografie/mare/a.jpg"));
        _db.MarkDeleted(_db.Copies(id).Select(c => c.Id), DateTime.UtcNow);
        Assert.Null(_db.PhotoAt("/foto/mare/a.jpg"));
    }
}

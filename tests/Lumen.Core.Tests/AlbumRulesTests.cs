using Lumen.Core.Data;

namespace Lumen.Core.Tests;

public sealed class AlbumRulesTests : IDisposable
{
    private static readonly string Heif = Path.Combine("mare", "c.heif");
    private readonly TempDirectory _dir = new();
    private readonly LibraryDatabase _db;
    private readonly long _folder;

    public AlbumRulesTests()
    {
        _db = LibraryDatabase.Open(_dir.File("lumen.db"));
        _folder = _db.AddFolder("/foto").Id;
    }

    public void Dispose() { _db.Dispose(); _dir.Dispose(); }

    private long Add(string path, DateTime taken, int width = 400, int height = 300)
    {
        var photo = Sample.Scanned(_folder, path, "f" + path, taken);
        _db.Apply(Sample.Adding(photo with { Metadata = photo.Metadata with { Width = width, Height = height } }));
        return _db.Photos(new()).Single(p => p.RelativePath == path).Id;
    }

    private string[] Match(bool all, params AlbumRule[] rules) =>
        [.. _db.Photos(new(Rules: new(all, rules))).Select(p => p.RelativePath).Order(StringComparer.Ordinal)];

    [Fact]
    public void Each_kind_of_rule_finds_its_photos()
    {
        var a = Add("a.jpg", new(2026, 8, 22));
        var b = Add("b.PNG", new(2026, 7, 31, 23, 59, 0), 300, 400);
        Add(Heif, new(2025, 8, 1), 200, 200);
        _db.SetFavorite(b, true);
        var tag = _db.CreateTag("Natura", 0);
        _db.SetTag(tag, [a], true);

        Assert.Equal(["a.jpg"], Match(true, new AlbumRule(RuleKind.Tag, $"{tag}")));
        Assert.Equal(["a.jpg", "b.PNG"], Match(true, new AlbumRule(RuleKind.Date, "2026")));
        Assert.Equal(["a.jpg"], Match(true, new AlbumRule(RuleKind.Date, "2026-08")));
        Assert.Equal(["b.PNG"], Match(true, new AlbumRule(RuleKind.Date, "2026-07-31")));
        Assert.Equal(["a.jpg"], Match(true, new AlbumRule(RuleKind.Shape, "landscape")));
        Assert.Equal(["b.PNG"], Match(true, new AlbumRule(RuleKind.Shape, "portrait")));
        Assert.Equal([Heif], Match(true, new AlbumRule(RuleKind.Shape, "square")));
        Assert.Equal([Heif], Match(true, new AlbumRule(RuleKind.Folder, $"{_folder}|mare")));
        Assert.Equal(3, Match(true, new AlbumRule(RuleKind.Folder, $"{_folder}|")).Length);
        Assert.Equal(["b.PNG"], Match(true, new AlbumRule(RuleKind.Favorite, "")));
        Assert.Equal(["b.PNG"], Match(true, new AlbumRule(RuleKind.Format, "png")));
        Assert.Equal([Heif], Match(true, new AlbumRule(RuleKind.Format, "heic")));

        _db.Rotate([a]);
        Assert.Equal(["a.jpg", "b.PNG"], Match(true, new AlbumRule(RuleKind.Shape, "portrait")));
    }

    [Fact]
    public void Rules_can_all_be_needed_or_just_one()
    {
        Add("a.jpg", new(2026, 8, 22));
        Add("b.png", new(2026, 8, 1));
        Add("c.jpg", new(2020, 1, 1));
        var (jpeg, august) = (new AlbumRule(RuleKind.Format, "jpeg"), new AlbumRule(RuleKind.Date, "2026-08"));
        Assert.Equal(["a.jpg"], Match(true, jpeg, august));
        Assert.Equal(["a.jpg", "b.png", "c.jpg"], Match(false, jpeg, august));
        Assert.Empty(Match(true));
        Assert.Empty(Match(true, jpeg, new AlbumRule(RuleKind.Date, "chissà"), new AlbumRule(RuleKind.Tag, "")));
    }

    [Fact]
    public void New_photos_enter_a_smart_album_by_themselves()
    {
        Add("a.jpg", new(2026, 8, 1));
        var rules = new AlbumRules(true, [new(RuleKind.Date, "2026-08")]);
        var album = _db.CreateAlbum("Agosto", rules);
        Assert.Equal((1, "fa.jpg"), (_db.Albums()[0].Count, _db.Albums()[0].Cover));

        Add("b.jpg", new(2026, 8, 2));
        Assert.Equal((2, "fb.jpg"), (_db.Albums()[0].Count, _db.Albums()[0].Cover));
        Assert.Equal(2, _db.Photos(new(AlbumId: album)).Count);
        Assert.Equal(rules, _db.Albums()[0].Rules);

        _db.SetRules(album, new(true, [new(RuleKind.Date, "2025")]));
        Assert.Equal((0, null), (_db.Albums()[0].Count, _db.Albums()[0].Cover));
    }

    [Fact]
    public void Filter_adds_to_the_album_and_photos_come_in_the_chosen_order()
    {
        Add("IMG_10.jpg", new(2026, 8, 1)); Add("IMG_9.jpg", new(2026, 8, 3)); Add("altra.png", new(2026, 8, 2)); Add("vecchia.jpg", new(2020, 1, 1));
        var album = _db.CreateAlbum("Agosto", new AlbumRules(true, [new(RuleKind.Date, "2026-08")]));
        string[] Names(PhotoSort sort, params AlbumRule[] also) => [.. _db.Photos(new(AlbumId: album, Also: new(true, also), Sort: sort)).Select(p => p.RelativePath)];

        Assert.Equal(["IMG_9.jpg", "altra.png", "IMG_10.jpg"], Names(PhotoSort.Newest));
        Assert.Equal(["IMG_10.jpg", "altra.png", "IMG_9.jpg"], Names(PhotoSort.Oldest));
        Assert.Equal(["altra.png", "IMG_9.jpg", "IMG_10.jpg"], Names(PhotoSort.Name));
        Assert.Equal(["altra.png", "IMG_9.jpg", "IMG_10.jpg"], Names(PhotoSort.Added));
        Assert.Equal(["IMG_9.jpg", "IMG_10.jpg"], Names(PhotoSort.Newest, new AlbumRule(RuleKind.Format, "jpeg")));
    }
}

using Lumen.Core.Importing;
using Lumen.Core.Scanning;

namespace Lumen.Core.Tests;

public sealed class PhotoImporterTests : IDisposable
{
    private readonly TempDirectory _dir = new();
    private readonly string _card, _pc;

    public PhotoImporterTests()
    {
        _card = Directory.CreateDirectory(_dir.File("scheda")).FullName;
        _pc = _dir.File("pc");
    }

    public void Dispose() => _dir.Dispose();

    private string Put(string path, string content)
    {
        var full = Path.Combine(_card, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        File.SetLastWriteTimeUtc(full, new DateTime(2026, 8, 1, 10, 0, 0, DateTimeKind.Utc));
        return full;
    }

    private IReadOnlyList<ImportItem> List(params string[] known) => PhotoImporter.List(new DiskFileSource(), _card, known.ToHashSet());
    private ImportOutcome Import(bool move) => PhotoImporter.Import(List(), _ => _pc, move);
    private IEnumerable<string> OnPc() => Directory.GetFiles(_pc).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal);

    [Fact]
    public void Lists_photos_in_every_folder_and_marks_known_ones()
    {
        Put("DCIM/a.jpg", "a"); Put("DCIM/100/b.jpg", "b"); Put("DCIM/video.mp4", "v"); Put("vuota.jpg", "");
        var known = List().Single(i => i.Name == "a.jpg").Fingerprint!;
        Assert.Equal([("a.jpg", true), ("b.jpg", false)], List(known).Select(i => (i.Name, i.Known)).Order());
    }

    [Fact]
    public void Copy_keeps_the_original_and_its_date()
    {
        var source = Put("a.jpg", "a");
        var outcome = Import(move: false);
        Assert.Equal((1, 0, 0), (outcome.Imported, outcome.Kept, outcome.Failed));
        Assert.Equal([_pc], outcome.Directories);
        Assert.True(File.Exists(source));
        Assert.Equal(File.GetLastWriteTimeUtc(source), File.GetLastWriteTimeUtc(Path.Combine(_pc, "a.jpg")));
        Import(move: false);
        Assert.Equal(["a.jpg"], OnPc());
    }

    [Fact]
    public void Move_removes_the_original_and_never_overwrites()
    {
        Put("uno/a.jpg", "a"); Put("due/a.jpg", "altra");
        Directory.CreateDirectory(_pc); File.WriteAllText(Path.Combine(_pc, "a.jpg"), "prima");
        Assert.Equal(2, Import(move: true).Imported);
        Assert.Equal(["a (2).jpg", "a (3).jpg", "a.jpg"], OnPc());
        Assert.Equal("prima", File.ReadAllText(Path.Combine(_pc, "a.jpg")));
        Assert.Empty(List());
    }

    [Fact]
    public void Moving_photos_onto_themselves_loses_nothing()
    {
        var source = Put("a.jpg", "a");
        var outcome = PhotoImporter.Import(List(), _ => _card, move: true);
        Assert.Equal((1, 1), (outcome.Imported, outcome.Kept));
        Assert.Equal([source], Directory.GetFiles(_card));
    }

    [Fact]
    public void One_unreadable_photo_does_not_stop_the_others()
    {
        Put("a.jpg", "a"); var gone = Put("b.jpg", "b"); Put("c.jpg", "c");
        var items = List();
        File.Delete(gone);
        var outcome = PhotoImporter.Import(items, _ => _pc, move: true);
        Assert.Equal((2, 1), (outcome.Imported, outcome.Failed));
        Assert.Equal(["a.jpg", "c.jpg"], OnPc());
    }

    [Fact]
    public void Cancelling_leaves_no_partial_files()
    {
        Put("a.jpg", "a"); Put("b.jpg", "b");
        using var cancel = new CancellationTokenSource();
        var outcome = PhotoImporter.Import(List(), _ => _pc, move: true, new Now(_ => cancel.Cancel()), cancel.Token);
        Assert.Equal(1, outcome.Imported);
        Assert.Single(OnPc());
        Assert.Single(List());
    }

    private sealed class Now(Action<int> action) : IProgress<int> { public void Report(int value) => action(value); }
}

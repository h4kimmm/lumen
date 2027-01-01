using System.Runtime.CompilerServices;
using Lumen.Core.Data;
using Lumen.Core.Imaging;
using Lumen.Core.Scanning;

namespace Lumen.Core.Tests;

public sealed class VideoTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly LibraryDatabase _db;

    public VideoTests() => _db = LibraryDatabase.Open(_temp.File("lumen.db"));

    public void Dispose()
    {
        _db.Dispose();
        _temp.Dispose();
    }

    private static string Videos([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "..", "video");
    private static VideoDetails Read(string name) { using var stream = File.OpenRead(Path.Combine(Videos(), name)); return VideoFile.Read(stream); }

    [Theory]
    [InlineData("spiaggia.mp4", 640, 360, 8)]
    [InlineData("verticale.mp4", 360, 640, 8)]
    [InlineData("iphone.mov", 640, 360, 2)]
    [InlineData("vecchio.avi", 320, 180, 3)]
    [InlineData("schermo.mkv", 320, 180, 3)]
    public void Size_and_length_come_from_the_file(string name, int width, int height, double seconds)
    {
        var video = Read(name);
        Assert.Equal((width, height), (video.Width, video.Height));
        Assert.Equal(seconds, video.Duration!.Value.TotalSeconds, 0.2);
    }

    [Fact]
    public void Universal_time_becomes_the_time_of_this_pc() =>
        Assert.Equal(new DateTime(2026, 8, 10, 10, 0, 0, DateTimeKind.Utc).ToLocalTime(), Read("spiaggia.mp4").TakenAt);

    [Fact]
    public void An_iphone_keeps_the_time_and_place_where_it_was()
    {
        var video = Read("iphone.mov");
        Assert.Equal(new DateTime(2026, 8, 11, 21, 15, 0), video.TakenAt);
        Assert.Equal(("Apple", "iPhone 15 Pro"), (video.Make, video.Model));
        Assert.Equal((45.4642, 9.19), (video.Latitude!.Value, video.Longitude!.Value));
        Assert.False(video.IsMotion);
        Assert.True(Read("IMG_0042.MOV").IsMotion);
    }

    [Fact]
    public void A_zero_date_is_no_date() => Assert.Null(Read("vecchio.avi").TakenAt);

    [Fact]
    public void Windows_fills_in_what_the_file_does_not_say()
    {
        using var stream = File.OpenRead(Path.Combine(Videos(), "vecchio.wmv"));
        var read = MetadataReader.Read(stream, "vecchio.wmv", Sample.Day, () => new(null, 320, 180, TimeSpan.FromSeconds(3)));
        Assert.Equal((320, 180, 3d, Sample.Day), (read.Width, read.Height, read.Duration!.Value.TotalSeconds, read.TakenAt));
    }

    [Fact]
    public void Broken_videos_are_read_without_details() => Assert.Equal(new VideoDetails(), VideoFile.Read(new MemoryStream([1, 2, 3, 4, 5, 6, 7, 8])));

    /// <summary>La cartella vera, con una Live Photo: la foto e la sua parte in movimento.</summary>
    private string Library()
    {
        var folder = Directory.CreateDirectory(_temp.File("foto")).FullName;
        foreach (var file in Directory.GetFiles(Videos())) File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        File.WriteAllBytes(Path.Combine(folder, "IMG_0042.JPG"), Sample.Jpeg(400, 300));
        _db.AddFolder(folder);
        Scan();
        return folder;
    }

    private void Scan() => new LibraryScanner(new DiskFileSource()).Scan(_db.Folders(), _db.KnownFiles(), _db.Apply);
    private List<string> Names(PhotoFilter? filter = null) => [.. _db.Photos(filter ?? new()).Select(p => p.RelativePath).Order(StringComparer.Ordinal)];
    private static readonly string[] Everything = ["IMG_0042.JPG", "iphone.mov", "schermo.mkv", "spiaggia.mp4", "vecchio.avi", "vecchio.wmv", "verticale.mp4"];

    [Fact]
    public void Videos_join_the_library_with_their_length()
    {
        Library();
        Assert.Equal(Everything, Names());
        var beach = _db.Photos(new()).Single(p => p.RelativePath == "spiaggia.mp4");
        Assert.True(beach.IsVideo);
        Assert.Equal(8, beach.Duration!.Value.TotalSeconds, 0.2);
        Assert.Equal(Everything.Skip(1), Names(new(Rules: new(true, [new(RuleKind.Format, "video")]))));
        Assert.Equal(new LibraryCounts(7, 0, 7, true), _db.Counts(DateTime.MinValue));
    }

    [Fact]
    public void The_moving_half_of_a_live_photo_shows_only_when_it_is_alone()
    {
        var folder = Library();
        File.Delete(Path.Combine(folder, "IMG_0042.JPG"));
        Scan();
        Assert.Contains("IMG_0042.MOV", Names());
        Assert.DoesNotContain("IMG_0042.JPG", Names());

        File.WriteAllBytes(Path.Combine(folder, "IMG_0042.JPG"), Sample.Jpeg(400, 300));
        Scan();
        Assert.Equal(Everything, Names());
    }

    [Fact]
    public void A_live_photo_goes_to_the_bin_and_back_as_one()
    {
        Library();
        var photo = _db.Copies(_db.Photos(new()).Single(p => p.RelativePath == "IMG_0042.JPG").Id).Single();
        var motion = Assert.Single(_db.Motions([photo.Id]));
        Assert.Equal("IMG_0042.MOV", motion.RelativePath);
        _db.MarkDeleted([photo.Id, motion.Id], DateTime.UtcNow);
        Assert.Equal(Everything.Skip(1), Names());
        Assert.Equal(photo.Id, _db.Deleted().Single(d => d.Id == motion.Id).MotionOf);
        Assert.Null(_db.Deleted().Single(d => d.Id == photo.Id).MotionOf);
        _db.MarkRestored([photo.Id, motion.Id]);
        Assert.Equal(Everything, Names());
    }

    [Fact]
    public void A_live_photo_in_a_subfolder_is_recognised_too()
    {
        var folder = Library();
        var sub = Directory.CreateDirectory(Path.Combine(folder, "2026", "agosto")).FullName;
        File.Move(Path.Combine(folder, "IMG_0042.JPG"), Path.Combine(sub, "IMG_0042.JPG"));
        File.Move(Path.Combine(folder, "IMG_0042.MOV"), Path.Combine(sub, "IMG_0042.MOV"));
        Scan();
        Assert.Equal(7, _db.Photos(new()).Count);
    }
}

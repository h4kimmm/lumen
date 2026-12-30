using Lumen.Core.Editing;
using Lumen.Core.Exporting;
using Lumen.Core.Imaging;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using SkiaSharp;
using Directory = System.IO.Directory;

namespace Lumen.Core.Tests;

public sealed class ExportTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("lumen").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static readonly PhotoDetails Details = new(new DateTime(2026, 8, 22, 18, 30, 5), "FUJIFILM", "X-T5", "XF 23mm", 23, 5.6, 1 / 250.0, 400, 38.7139, -9.1394, "Tramonto già visto", "Hakim");

    private static Pixels Photo(int width = 121, int height = 83, byte alpha = 255)
    {
        var photo = new Pixels(width, height);
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                new[] { (byte)(x * 2), (byte)(y * 3), (byte)(255 - x), x == 0 && y == 0 ? alpha : (byte)255 }.CopyTo(photo.Bgra, (y * width + x) * 4);
        return photo;
    }

    [Theory]
    [InlineData(ExportFormat.Jpeg)]
    [InlineData(ExportFormat.Png)]
    [InlineData(ExportFormat.WebP)]
    [InlineData(ExportFormat.Tiff)]
    public void Every_format_carries_date_place_and_shot(ExportFormat format)
    {
        var bytes = PhotoExporter.Encode(Photo(), format, 92, Details);

        var back = DetailsReader.Read(new MemoryStream(bytes), null);
        Assert.Equal(Details with { TakenAt = null, Latitude = null, Longitude = null }, back with { Latitude = null, Longitude = null });
        Assert.Equal(38.7139, back.Latitude!.Value, 5);
        Assert.Equal(-9.1394, back.Longitude!.Value, 5);
        var read = MetadataReader.Read(new MemoryStream(bytes), default);
        Assert.Equal(Details.TakenAt, read.TakenAt);
        if (format != ExportFormat.Tiff) Assert.Equal((121, 83), (read.Width, read.Height));
        Assert.Equal(1, ImageMetadataReader.ReadMetadata(new MemoryStream(bytes)).OfType<ExifIfd0Directory>().Single().GetInt32(ExifDirectoryBase.TagOrientation));
    }

    [Theory]
    [InlineData(ExportFormat.Jpeg)]
    [InlineData(ExportFormat.Png)]
    [InlineData(ExportFormat.WebP)]
    [InlineData(ExportFormat.Tiff)]
    public void Without_details_the_file_says_nothing(ExportFormat format)
    {
        var back = DetailsReader.Read(new MemoryStream(PhotoExporter.Encode(Photo(), format, 80, null)), null);
        Assert.Equal(new PhotoDetails(), back);
    }

    [Theory]
    [InlineData(ExportFormat.Jpeg, 6)]
    [InlineData(ExportFormat.WebP, 12)]
    [InlineData(ExportFormat.Png, 0)]
    public void The_picture_comes_out_right(ExportFormat format, int tolerance)
    {
        var photo = Photo();
        foreach (var details in new[] { Details, null })
        {
            using var bitmap = SKBitmap.Decode(PhotoExporter.Encode(photo, format, 100, details));
            Assert.Equal((121, 83), (bitmap.Width, bitmap.Height));
            foreach (var (x, y) in new[] { (5, 5), (60, 40), (110, 70) })
            {
                var c = bitmap.GetPixel(x, y);
                Assert.InRange(c.Blue - x * 2, -tolerance, tolerance);
                Assert.InRange(c.Green - y * 3, -tolerance, tolerance);
                Assert.InRange(c.Red - (255 - x), -tolerance, tolerance);
            }
        }
    }

    [Fact]
    public void What_was_changed_in_lumen_wins_over_the_file()
    {
        Assert.Equal(Details, Details.With(new()));
        var changed = Details.With(new(new DateTime(2000, 1, 2), 45, 9, "", "Pia"));
        Assert.Equal(Details with { TakenAt = new DateTime(2000, 1, 2), Latitude = 45, Longitude = 9, Description = null, Author = "Pia" }, changed);
    }

    [Fact]
    public void Transparency_stays_in_png_and_webp_and_becomes_white_in_jpeg()
    {
        var photo = new Pixels(20, 20);
        using var png = SKBitmap.Decode(PhotoExporter.Encode(photo, ExportFormat.Png, 0, Details));
        using var webp = SKBitmap.Decode(PhotoExporter.Encode(photo, ExportFormat.WebP, 90, Details));
        using var jpeg = SKBitmap.Decode(PhotoExporter.Encode(photo, ExportFormat.Jpeg, 90, Details));
        Assert.Equal((0, 0, 255), (png.GetPixel(5, 5).Alpha, webp.GetPixel(5, 5).Alpha, jpeg.GetPixel(5, 5).Green));
    }

    [Fact]
    public void Tiff_has_many_strips_and_the_right_pixels()
    {
        var photo = Photo(900, 1000);
        var path = Path.Combine(_folder, "a.tif");
        File.WriteAllBytes(path, PhotoExporter.Encode(photo, ExportFormat.Tiff, 0, Details));
        var bytes = File.ReadAllBytes(path);
        // Riletto con regole scritte qui, non con il codice che lo ha creato.
        var tags = new Dictionary<int, (int Type, int Count, int Value)>();
        var ifd = BitConverter.ToInt32(bytes, 4);
        for (var i = 0; i < BitConverter.ToUInt16(bytes, ifd); i++)
        {
            var at = ifd + 2 + i * 12;
            tags[BitConverter.ToUInt16(bytes, at)] = (BitConverter.ToUInt16(bytes, at + 2), BitConverter.ToInt32(bytes, at + 4), BitConverter.ToInt32(bytes, at + 8));
        }
        Assert.Equal(tags.Keys.Order(), tags.Keys);
        var (offsets, counts, rows) = (tags[0x111], tags[0x117], tags[0x116].Value);
        Assert.True(offsets.Count > 1);
        var raw = new MemoryStream();
        for (var i = 0; i < offsets.Count; i++)
        {
            using var strip = new System.IO.Compression.ZLibStream(new MemoryStream(bytes, BitConverter.ToInt32(bytes, offsets.Value + i * 4), BitConverter.ToInt32(bytes, counts.Value + i * 4)), System.IO.Compression.CompressionMode.Decompress);
            strip.CopyTo(raw);
        }
        var data = raw.ToArray();
        Assert.Equal(900 * 1000 * 3, data.Length);
        for (var y = 0; y < 1000; y += 333)
            for (int x = 0, red = 0; x < 900; x++)
            {
                red = (byte)(red + data[(y * 900 + x) * 3]);
                Assert.Equal(photo.Bgra[(y * 900 + x) * 4 + 2], red);
            }
    }

    [Fact]
    public void Nothing_is_ever_overwritten_and_no_half_file_remains()
    {
        File.WriteAllText(Path.Combine(_folder, "mare.jpg"), "originale");
        var first = PhotoExporter.Save([1], _folder, "mare", ExportFormat.Jpeg);
        var second = PhotoExporter.Save([2], _folder, "mare", ExportFormat.Jpeg);
        Assert.Equal(("mare (2).jpg", "mare (3).jpg"), (Path.GetFileName(first), Path.GetFileName(second)));
        Assert.Equal("originale", File.ReadAllText(Path.Combine(_folder, "mare.jpg")));
        Assert.ThrowsAny<Exception>(() => PhotoExporter.Save([1], _folder, "non/esiste", ExportFormat.Png));
        Assert.Equal(3, Directory.GetFiles(_folder).Length);
    }

    [Theory]
    [InlineData("Mare: \"sera\"?", "Mare sera")]
    [InlineData("con", "_con")]
    [InlineData("fine. ", "fine")]
    [InlineData(" ?*", null)]
    [InlineData("COM1", "_COM1")]
    [InlineData("concerto", "concerto")]
    public void Names_that_windows_refuses_are_fixed(string name, string? expected) => Assert.Equal(expected, PhotoExporter.SafeName(name));

    [Fact]
    public void The_longest_side_is_measured_after_the_crop()
    {
        Assert.Equal(1, PhotoExporter.ScaleFor(4000, 3000, null, null));
        Assert.Equal(0.5, PhotoExporter.ScaleFor(4000, 3000, null, 2000));
        Assert.Equal(1, PhotoExporter.ScaleFor(4000, 3000, new(Crop: new(0, 0, 0.25, 0.25)), 2000));
        Assert.Throws<NotSupportedException>(() => PhotoExporter.Encode(new Pixels(16384, 1), ExportFormat.WebP, 80, null));
    }
}

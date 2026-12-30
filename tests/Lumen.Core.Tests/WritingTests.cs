using System.Text;
using Lumen.Core.Editing;
using Lumen.Core.Exporting;
using Lumen.Core.Imaging;
using Lumen.Core.Writing;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Xmp;
using SkiaSharp;
using Directory = System.IO.Directory;

namespace Lumen.Core.Tests;

public sealed class WritingTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("lumen").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private static readonly DateTime Now = new(2026, 12, 30, 10, 0, 0);
    private static readonly FileDetails All = new(new DateTime(2020, 5, 6, 7, 8, 9), -33.8568, 151.2153, "Già l'alba", "Hakim", ["mare", "Città & sole"]);

    private static byte[] Image(ExportFormat format, PhotoDetails? details = null)
    {
        var photo = new Pixels(64, 48);
        new Random(1).NextBytes(photo.Bgra);
        for (var i = 3; i < photo.Bgra.Length; i += 4) photo.Bgra[i] = 255;
        return PhotoExporter.Encode(photo, format, 90, details);
    }

    private string Save(byte[] bytes, string name) { var path = Path.Combine(_folder, name); File.WriteAllBytes(path, bytes); return path; }
    private string Write(string path, FileDetails details) => FileWriter.Write(path, details, Path.Combine(_folder, "copie"), Now);
    private static IReadOnlyList<MetadataExtractor.Directory> Read(string path) => ImageMetadataReader.ReadMetadata(new MemoryStream(File.ReadAllBytes(path)));
    private static string[] Subjects(string path) => [.. Read(path).OfType<XmpDirectory>().Single().XmpMeta!.Properties.Where(p => p.Path?.StartsWith("dc:subject[") == true).Select(p => p.Value!)];

    [Theory]
    [InlineData(ExportFormat.Jpeg, false)]
    [InlineData(ExportFormat.Jpeg, true)]
    [InlineData(ExportFormat.Png, false)]
    [InlineData(ExportFormat.Png, true)]
    [InlineData(ExportFormat.WebP, false)]
    [InlineData(ExportFormat.WebP, true)]
    public void Everything_is_written_the_picture_is_identical_and_a_copy_is_kept(ExportFormat format, bool hadDetails)
    {
        var original = Image(format, hadDetails ? new(new DateTime(2026, 1, 1), "FUJIFILM", "X-T5", "XF 23mm", 23, 5.6, 1 / 250.0, 400, 1, 1, "vecchia", "altro") : null);
        var path = Save(original, "a" + PhotoExporter.Extension(format));

        var backup = Write(path, All);

        Assert.Equal(original, File.ReadAllBytes(backup));
        var bytes = File.ReadAllBytes(path);
        var details = DetailsReader.Read(new MemoryStream(bytes), null);
        Assert.Equal(("Già l'alba", "Hakim"), (details.Description, details.Author));
        Assert.Equal(-33.8568, details.Latitude!.Value, 5); Assert.Equal(151.2153, details.Longitude!.Value, 5);
        Assert.Equal(All.TakenAt, MetadataReader.Read(new MemoryStream(bytes), default).TakenAt);
        Assert.Equal(["mare", "Città & sole"], Subjects(path));
        Assert.Equal("mare;Città & sole", Read(path).OfType<ExifIfd0Directory>().Single().GetDescription(ExifDirectoryBase.TagWinKeywords)?.TrimEnd('\0'));
        if (hadDetails) Assert.Equal(("FUJIFILM", "XF 23mm", 1 / 250.0, 400), (details.Make, details.Lens, details.Exposure!.Value, details.Iso!.Value));
        using var before = SKBitmap.Decode(original);
        using var after = SKBitmap.Decode(bytes);
        Assert.Equal(before.Bytes, after.Bytes);
        Assert.Equal(2, Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public void Writing_again_replaces_and_an_empty_tag_list_clears_the_tags()
    {
        var path = Save(Image(ExportFormat.Jpeg), "a.jpg");
        Write(path, All);
        var first = Write(path, new(Tags: ["neve"]));
        Assert.Equal("a (2).jpg", Path.GetFileName(first));
        Assert.Equal(["neve"], Subjects(path));
        // Ciò che non si è chiesto di cambiare resta.
        Assert.Equal("Hakim", DetailsReader.Read(new MemoryStream(File.ReadAllBytes(path)), null).Author);
        Write(path, new(Tags: []));
        Assert.Empty(Subjects(path));
    }

    /// <summary>Un blocco in ordine Motorola, con dati della fotocamera che puntano a posizioni assolute.</summary>
    private static byte[] CameraBlock()
    {
        var b = new List<byte>(Encoding.ASCII.GetBytes("MM")) { 0, 42, 0, 0, 0, 8 };
        void Entry(int tag, int type, int count, int value) => b.AddRange([(byte)(tag >> 8), (byte)tag, 0, (byte)type, .. new[] { count, value }.SelectMany(v => BitConverter.GetBytes(v).Reverse())]);
        b.AddRange([0, 3]);
        Entry(0x010F, 2, 6, 50); Entry(0x0112, 3, 1, 6 << 16); Entry(0x8769, 4, 1, 56);
        b.AddRange(new byte[4]);                                   // 8 + 2 + 36 + 4 = 50
        b.AddRange(Encoding.ASCII.GetBytes("Canon\0"));             // 50..56
        b.AddRange([0, 2]);
        Entry(0x9003, 2, 20, 86); Entry(0x927C, 7, 8, 106);
        b.AddRange(new byte[4]);                                   // 56 + 2 + 24 + 4 = 86
        b.AddRange(Encoding.ASCII.GetBytes("2019:01:02 03:04:05\0")); // 86..106
        b.AddRange(Encoding.ASCII.GetBytes("MAKERNOT"));            // 106..114
        return [.. b];
    }

    [Fact]
    public void Camera_data_stays_at_its_place_and_orientation_is_untouched()
    {
        var block = CameraBlock();
        var path = Save(ExifBlock.Insert(Image(ExportFormat.Jpeg), ExportFormat.Jpeg, block, 64, 48), "a.jpg");
        Assert.Equal(new DateTime(2019, 1, 2, 3, 4, 5), MetadataReader.Read(new MemoryStream(File.ReadAllBytes(path)), default).TakenAt);

        Write(path, All);

        var patched = ExifPatch.Apply(block, All);
        Assert.Equal(block.AsSpan(8).ToArray(), patched.AsSpan(8, block.Length - 8).ToArray());
        var read = MetadataReader.Read(new MemoryStream(File.ReadAllBytes(path)), default);
        Assert.Equal(("Canon", All.TakenAt), (read.CameraMake, read.TakenAt));
        Assert.Equal(6, Read(path).OfType<ExifIfd0Directory>().Single().GetInt32(ExifDirectoryBase.TagOrientation));
        // La voce della fotocamera punta ancora alla posizione 106 del blocco.
        Assert.Equal(2, patched.AsSpan().Count((ReadOnlySpan<byte>)[0x92, 0x7C, 0, 7, 0, 0, 0, 8, 0, 0, 0, 106]));
    }

    [Fact]
    public void Existing_xmp_keeps_its_own_fields_and_loses_the_old_date()
    {
        var xmp = """<x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"><rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/" xmp:Rating="4" xmp:CreateDate="1999-01-01"/></rdf:RDF></x:xmpmeta>""";
        var jpeg = Image(ExportFormat.Jpeg);
        byte[] segment = [.. "http://ns.adobe.com/xap/1.0/\0"u8, .. Encoding.UTF8.GetBytes(xmp)];
        var path = Save([.. jpeg.AsSpan(0, 2), 0xFF, 0xE1, (byte)((segment.Length + 2) >> 8), (byte)(segment.Length + 2), .. segment, .. jpeg.AsSpan(2)], "a.jpg");
        Write(path, All);
        var properties = Read(path).OfType<XmpDirectory>().Single().XmpMeta!.Properties.Where(p => p.Path is not null).ToDictionary(p => p.Path!, p => p.Value);
        Assert.Equal("4", properties["xmp:Rating"]);
        Assert.False(properties.ContainsKey("xmp:CreateDate"));
    }

    [Theory]
    [InlineData("a.heic")]
    [InlineData("a.jpg")]
    [InlineData("a.png")]
    [InlineData("a.webp")]
    public void A_file_that_is_not_what_it_seems_is_left_alone(string name)
    {
        var valid = Image(name.EndsWith("png") ? ExportFormat.Png : name.EndsWith("webp") ? ExportFormat.WebP : ExportFormat.Jpeg);
        foreach (var bytes in new[] { valid[..40], valid[..20], Encoding.ASCII.GetBytes("non sono una foto, davvero, sono solo testo") })
        {
            var path = Save(bytes, name);
            Assert.ThrowsAny<InvalidDataException>(() => Write(path, All));
            Assert.Equal(bytes, File.ReadAllBytes(path));
            Assert.Single(Directory.GetFiles(_folder, "*", SearchOption.AllDirectories));
        }
    }

    [Fact]
    public void A_broken_camera_block_stops_the_writing()
    {
        var block = CameraBlock();
        block[7] = 200;
        var path = Save(ExifBlock.Insert(Image(ExportFormat.Jpeg), ExportFormat.Jpeg, block, 64, 48), "a.jpg");
        Assert.Throws<InvalidDataException>(() => Write(path, All));
    }

    [Fact]
    public void A_photo_without_a_date_does_not_jump_to_today()
    {
        var path = Save(Image(ExportFormat.Jpeg), "a.jpg");
        var date = new DateTime(2019, 5, 6, 7, 8, 9, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, date);
        Write(path, new FileDetails { Author = "Pia" });
        Assert.Equal(date.AddSeconds(1), File.GetLastWriteTimeUtc(path));
    }

    [Theory]
    [InlineData("38.7139, -9.1394", 38.7139, -9.1394)]
    [InlineData("38,7139 -9,1394", 38.7139, -9.1394)]
    [InlineData("38,7139; -9,1394", 38.7139, -9.1394)]
    [InlineData(" 38.7139,-9.1394 ", 38.7139, -9.1394)]
    [InlineData("45, 9", 45, 9)]
    [InlineData("38°42'50.0\"N 9°08'22.0\"W", 38.713889, -9.139444)]
    [InlineData("33°51′24″S, 151°12′55″E", -33.856667, 151.215278)]
    [InlineData("38°42'50,0\"N 9°08'22,0\"O", 38.713889, -9.139444)]
    public void Places_copied_from_a_map_are_understood(string text, double latitude, double longitude)
    {
        var place = Coordinates.Parse(text)!.Value;
        Assert.Equal(latitude, place.Latitude, 5);
        Assert.Equal(longitude, place.Longitude, 5);
        Assert.Equal(place.Latitude, Coordinates.Parse(Coordinates.Format(place.Latitude, place.Longitude))!.Value.Latitude, 5);
    }

    [Theory]
    [InlineData("Lisbona")]
    [InlineData("")]
    [InlineData("91, 10")]
    [InlineData("0, 0")]
    [InlineData("38.7139")]
    [InlineData("9°08'22.0\"W 38°42'50.0\"N")]
    public void Anything_else_is_not_a_place(string text) => Assert.Null(Coordinates.Parse(text));
}

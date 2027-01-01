using Lumen.Core.Data;
using Lumen.Core.Editing;
using Lumen.Core.Exporting;
using Lumen.Core.Imaging;
using Lumen.Core.Scanning;
using Lumen.Core.Writing;

namespace Lumen.Core.Tests;

/// <summary>Le prove dei RAW girano dove "raw" contiene la libreria costruita da build/prepara-raw.ps1 o native/lumen-raw/costruisci.sh.</summary>
public sealed class RawFactAttribute : FactAttribute
{
    public RawFactAttribute()
    {
        if (!Directory.EnumerateFiles(AppContext.BaseDirectory, "*lumen-raw.*").Any()) Skip = "Manca lumen-raw: native/lumen-raw/costruisci.sh";
    }
}

public sealed class RawTests
{
    /// <summary>Un DNG senza anteprima: metà sinistra rossa, metà destra blu, la fascia in alto più chiara.</summary>
    private static MemoryStream Dng(int width = 640, int height = 480, ushort orientation = 1, PhotoDetails? details = null)
    {
        var sensor = new byte[width * height * 2];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var color = y % 2 + x % 2; // rosso, verde, blu
                var strong = color == (x < width / 2 ? 0 : 2);
                BitConverter.TryWriteBytes(sensor.AsSpan((y * width + x) * 2), (ushort)((strong ? 24000 : 3000) * (y < height / 4 ? 2 : 1)));
            }
        var (main, exif, gps) = ExifBlock.Fields(details ?? new(Sample.Day, "Prova", "Modello R", "35mm F2", 35, 2, 0.01, 400));
        main.RemoveAll(f => f.Tag == 0x0112);
        main.AddRange([
            TiffField.Long(0x00FE, 0), TiffField.Long(0x0100, (uint)width), TiffField.Long(0x0101, (uint)height), TiffField.Short(0x0102, 16), TiffField.Short(0x0103, 1),
            TiffField.Short(0x0106, 32803), TiffField.Short(0x0112, orientation), TiffField.Short(0x0115, 1), TiffField.Long(0x0116, (uint)height), TiffField.Long(0x0117, (uint)sensor.Length),
            TiffField.Short(0x828D, 2, 2), new(0x828E, 1, 4, [0, 1, 1, 2]), new(0xC612, 1, 4, [1, 4, 0, 0]), TiffField.Text(0xC614, "Prova Modello R"), TiffField.Long(0xC61D, 65535),
            new(0xC621, 10, 9, [.. new[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }.SelectMany(v => BitConverter.GetBytes(v).Concat(BitConverter.GetBytes(1)))]),
            TiffField.Rational(0xC628, (1, 1), (1, 1), (1, 1)), TiffField.Short(0xC65A, 21),
        ]);
        var size = ExifBlock.Tables([.. main, TiffField.Long(0x0111, 0)], [.. exif], [.. gps]).Length;
        return new([.. ExifBlock.Tables([.. main, TiffField.Long(0x0111, (uint)size)], [.. exif], [.. gps]), .. sensor]);
    }

    private static (byte R, byte G, byte B) At(Pixels photo, double x, double y)
    {
        var i = ((int)(y * photo.Height) * photo.Width + (int)(x * photo.Width)) * 4;
        return (photo.Bgra[i + 2], photo.Bgra[i + 1], photo.Bgra[i]);
    }

    [Theory]
    [InlineData("IMG_1.CR3", true), InlineData("a.dng", true), InlineData("a.jpg", false), InlineData("a.txt", false)]
    public void Raw_files_are_photos(string name, bool raw)
    {
        Assert.Equal(raw, PhotoFormats.IsRaw(name));
        Assert.Equal(name != "a.txt", PhotoFormats.IsSupported(name));
        if (raw) Assert.False(FileWriter.CanWrite(name));
    }

    [RawFact]
    public void Size_date_and_camera_come_from_the_file()
    {
        var found = MetadataReader.Read(Dng(), default, isRaw: true);
        Assert.Equal((Sample.Day, 640, 480, "Prova", "Modello R"), (found.TakenAt, found.Width, found.Height, found.CameraMake, found.CameraModel));
        var shot = ShotDetails.Read(Dng(), isRaw: true);
        Assert.Equal((35, 2, 0.01, 400), (shot.FocalLength, shot.Aperture, shot.Exposure, shot.Iso));
    }

    [RawFact]
    public void A_raw_without_preview_is_developed()
    {
        using var raw = RawPhoto.Open(Dng())!;
        var (photo, width, height) = raw.Read((_, _) => 1);
        Assert.Equal((640, 480, 640, 480), (photo.Width, photo.Height, width, height));
        var (left, right) = (At(photo, 0.25, 0.7), At(photo, 0.75, 0.7));
        Assert.True(left.R > left.B + 60 && right.B > right.R + 60, $"{left} {right}");
    }

    [RawFact]
    public void A_smaller_size_shows_the_same_photo()
    {
        using var raw = RawPhoto.Open(Dng())!;
        var (photo, width, _) = raw.Read((w, _) => 200.0 / w);
        Assert.Equal((200, 150, 640), (photo.Width, photo.Height, width));
        Assert.True(At(photo, 0.25, 0.7).R > At(photo, 0.25, 0.7).B + 60);
        Assert.Throws<InvalidOperationException>(() => raw.Read((_, _) => 1));
    }

    [RawFact]
    public void A_camera_held_upright_gives_an_upright_photo()
    {
        // 6: il lato alto del sensore sta a destra.
        using var raw = RawPhoto.Open(Dng(orientation: 6))!;
        var (photo, width, height) = raw.Read((_, _) => 1);
        Assert.Equal((480, 640, 480, 640), (photo.Width, photo.Height, width, height));
        Assert.True(At(photo, 0.5, 0.25).R > At(photo, 0.5, 0.75).R + 60);
        Assert.True(At(photo, 0.95, 0.25).B > At(photo, 0.3, 0.25).B + 10);
        Assert.Equal((480, 640), MetadataReader.Read(Dng(orientation: 6), default, isRaw: true) is var m ? (m.Width, m.Height) : default);
    }

    [RawFact]
    public void A_broken_file_is_refused_without_harm()
    {
        Assert.Null(RawPhoto.Open(new MemoryStream([1, 2, 3])));
        Assert.Null(RawPhoto.Open(new MemoryStream(new byte[100_000])));
        var whole = Dng().ToArray();
        var random = new Random(5);
        for (var i = 0; i < 300; i++)
        {
            // Byte cambiati a caso nelle tabelle, o un file interrotto a metà.
            var bytes = i % 3 == 0 ? whole[..random.Next(8, whole.Length)] : (byte[])whole.Clone();
            for (var n = 0; n < 6 && i % 3 != 0; n++) bytes[random.Next(8, 700)] = (byte)random.Next(256);
            try
            {
                using var raw = RawPhoto.Open(new MemoryStream(bytes));
                raw?.Read((w, h) => 100.0 / Math.Max(1, Math.Max(w, h)));
            }
            catch (Exception e) when (e is InvalidDataException or IOException) { }
            Assert.Equal(Sample.Day, MetadataReader.Read(new MemoryStream(whole), default, isRaw: true).TakenAt);
        }
    }

    [RawFact]
    public void A_disk_that_stops_answering_is_not_a_broken_file()
    {
        Assert.Throws<IOException>(() => RawPhoto.Open(new Unplugged()));
    }

    private sealed class Unplugged : MemoryStream
    {
        public Unplugged() : base(new byte[5000]) { }
        public override int Read(Span<byte> buffer) => throw new IOException("scollegato");
        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("scollegato");
    }

    [Fact]
    public void Developed_tones_follow_the_camera_preview()
    {
        // Un gradiente scuro sviluppato, e la stessa foto come la mostra la fotocamera: più chiara e più calda.
        const int width = 400, height = 100;
        var developed = new ushort[width * height * 3];
        var preview = new Pixels(200, 50);
        for (var i = 0; i < width * height; i++) for (var c = 0; c < 3; c++) developed[i * 3 + c] = (ushort)(i % width * 65535 / width / 2);
        for (var i = 0; i < 200 * 50; i++)
        {
            var tone = i % 200 / 200.0;
            (preview.Bgra[i * 4 + 2], preview.Bgra[i * 4 + 1], preview.Bgra[i * 4], preview.Bgra[i * 4 + 3]) = ((byte)(tone * 240), (byte)(tone * 210), (byte)(tone * 160), 255);
        }
        var result = RawTones.Apply(developed, width, height, 3, preview);
        foreach (var x in new[] { 0.1, 0.35, 0.6, 0.9 })
        {
            var (got, wanted) = (At(result, x, 0.5), At(preview, x, 0.5));
            Assert.InRange(got.R, wanted.R - 4, wanted.R + 4);
            Assert.InRange(got.G, wanted.G - 4, wanted.G + 4);
            Assert.InRange(got.B, wanted.B - 4, wanted.B + 4);
        }
    }

    [RawFact]
    public void The_library_keeps_raw_files_and_finds_them_by_format()
    {
        using var dir = new TempDirectory();
        File.WriteAllBytes(dir.File("a.dng"), Dng().ToArray());
        File.WriteAllBytes(dir.File("b.jpg"), PhotoExporter.Encode(new Pixels(40, 30), ExportFormat.Jpeg, 80, null));
        using var data = new TempDirectory();
        using var db = LibraryDatabase.Open(data.File("lumen.db"));
        db.AddFolder(dir.Path);
        new LibraryScanner(new DiskFileSource()).Scan(db.Folders(), db.KnownFiles(), db.Apply);
        var found = db.Photos(new PhotoFilter(Also: new AlbumRules(true, [new AlbumRule(RuleKind.Format, "raw")])));
        Assert.Equal(("a.dng", 640, 480), (Assert.Single(found).RelativePath, found[0].Width, found[0].Height));
    }

    /// <summary>Con RAW veri in LUMEN_FOTO_RAW: anteprima e sviluppo devono sembrare la stessa foto.</summary>
    [RawFact]
    public void Real_cameras_look_the_same_at_every_size()
    {
        if (Environment.GetEnvironmentVariable("LUMEN_FOTO_RAW") is not { } folder) return;
        var files = Directory.GetFiles(folder).Where(PhotoFormats.IsRaw).ToList();
        Assert.NotEmpty(files);
        foreach (var path in files)
        {
            Pixels[] sizes = [.. new[] { 600.0, 1e9 }.Select(side =>
            {
                using var file = File.OpenRead(path);
                using var raw = RawPhoto.Open(file)!;
                var (photo, width, height) = raw.Read((w, h) => side / Math.Max(w, h));
                if (side > 1e6) Assert.True(photo.Width >= width * 0.97 && photo.Height >= height * 0.97, path);
                return RawPhoto.Resize(Renderer.Shrink(photo, 600), 24, 24);
            })];
            var difference = sizes[0].Bgra.Zip(sizes[1].Bgra, (a, b) => Math.Abs(a - b)).Average();
            Assert.True(difference < 9, $"{Path.GetFileName(path)}: {difference:F1}");
        }
    }
}

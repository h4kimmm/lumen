using Lumen.Core.Imaging;

namespace Lumen.Core.Tests;

public class ImagingTests
{
    private static readonly DateTime Fallback = new(2020, 1, 2);
    private static PhotoMetadata Read(byte[] bytes) => MetadataReader.Read(new MemoryStream(bytes), Fallback);

    [Fact]
    public void Reads_date_and_size() =>
        Assert.Equal(new PhotoMetadata(new DateTime(2026, 8, 22, 10, 30, 0), 400, 300), Read(Sample.Jpeg(400, 300)));

    [Theory, InlineData(3, 400, 300), InlineData(6, 300, 400), InlineData(8, 300, 400)]
    public void Orientation_swaps_sides_when_turned(int orientation, int width, int height)
    {
        var m = Read(Sample.Jpeg(400, 300, orientation));
        Assert.Equal((width, height), (m.Width, m.Height));
    }

    [Theory, InlineData(null), InlineData("0000:00:00 00:00:00"), InlineData("1800:01:01 00:00:00"), InlineData("2199:01:01 00:00:00")]
    public void Absent_or_absurd_date_uses_the_file_date(string? date) => Assert.Equal(Fallback, Read(Sample.Jpeg(4, 3, 1, date)).TakenAt);

    [Fact]
    public void Broken_files_do_not_throw()
    {
        var good = Sample.Jpeg(400, 300);
        for (var length = 0; length < good.Length; length++) Read(good[..length]);
        Assert.Equal(new PhotoMetadata(Fallback, 0, 0), Read("non è una foto"u8.ToArray()));
        var random = new Random(1);
        for (var i = 0; i < 3000; i++)
        {
            var bytes = (byte[])good.Clone();
            for (var k = 0; k < 4; k++) bytes[random.Next(4, bytes.Length)] = (byte)random.Next(256);
            Read(bytes);
        }
    }

    [Theory, InlineData(0), InlineData(10), InlineData(65536), InlineData(196608), InlineData(196609), InlineData(1_000_000)]
    public void Fingerprint_is_stable_and_sees_start_middle_end_and_length(int size)
    {
        var bytes = new byte[size];
        new Random(3).NextBytes(bytes);
        var original = Fingerprint.Compute(new MemoryStream(bytes));
        Assert.Equal(original, Fingerprint.Compute(new MemoryStream(bytes)));
        Assert.NotEqual(original, Fingerprint.Compute(new MemoryStream([.. bytes, 0])));
        foreach (var at in new[] { 0, size / 2, size - 1 }.Where(i => i >= 0 && i < size))
        {
            bytes[at] ^= 1;
            Assert.NotEqual(original, Fingerprint.Compute(new MemoryStream(bytes)));
            bytes[at] ^= 1;
        }
    }

    [Fact]
    public void Files_without_shot_details_give_none()
    {
        Assert.True(Lumen.Core.Imaging.ShotDetails.Read(new MemoryStream(Sample.Jpeg(400, 300))).IsEmpty);
        Assert.True(Lumen.Core.Imaging.ShotDetails.Read(new MemoryStream("non è una foto"u8.ToArray())).IsEmpty);
    }

    [Fact]
    public void Reads_how_the_photo_was_taken()
    {
        // Una foto di 8 x 6 punti con i dati EXIF di una fotocamera.
        const string photo = "/9j/4AAQSkZJRgABAQAAAQABAAD/4QC4RXhpZgAATU0AKgAAAAgAAwEPAAIAAAAGAAAAMgEQAAIAAAANAAAAOIdpAAQAAAABAAAARgAAAABDYW5vbgBDYW5vbiBFT1MgUjYAAAAFgpoABQAAAAEAAACIgp0ABQAAAAEAAACQiCcAAwAAAAEAyAAAkgoABQAAAAEAAACYpDQAAgAAAA8AAACgAAAAAAAAAAEAAAD6AAAAHAAAAAUAAAAjAAAAAVJGMjQtNzBtbSBGMi44AAD/2wBDAFA3PEY8MlBGQUZaVVBfeMiCeG5uePWvuZHI////////////////////////////////////////////////////2wBDAVVaWnhpeOuCguv/////////////////////////////////////////////////////////////////////////wAARCAAGAAgDASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwClRRRQB//Z";
        Assert.Equal(new Lumen.Core.Imaging.ShotDetails("Canon EOS R6", "RF24-70mm F2.8", 35, 5.6, 0.004, 200), Lumen.Core.Imaging.ShotDetails.Read(new MemoryStream(Convert.FromBase64String(photo))));
    }
}

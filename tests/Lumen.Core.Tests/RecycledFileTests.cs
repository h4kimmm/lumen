using System.Text;
using Lumen.Core.Scanning;

namespace Lumen.Core.Tests;

public class RecycledFileTests
{
    private static readonly DateTime When = new(2026, 12, 30, 9, 15, 0, DateTimeKind.Utc);
    private const string Info = "/cestino/$IA1B2C3.jpg", Original = @"C:\Foto\mare è blu.jpg";

    private static byte[] Data(long version, bool length)
    {
        using var memory = new MemoryStream();
        using var writer = new BinaryWriter(memory);
        writer.Write(version); writer.Write(1234L); writer.Write(When.ToFileTimeUtc());
        if (length) writer.Write(Original.Length + 1);
        writer.Write(Encoding.Unicode.GetBytes(Original + "\0"));
        if (!length) writer.Write(new byte[40]);
        writer.Flush();
        return memory.ToArray();
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void Reads_original_place_and_time_in_both_formats(long version, bool length)
    {
        var file = RecycledFile.Parse(Info, Data(version, length));
        Assert.Equal(new RecycledFile(Info, Original, When), file);
        Assert.Equal("$RA1B2C3.jpg", Path.GetFileName(file!.ContentPath));
    }

    [Fact]
    public void Damaged_or_unknown_files_are_ignored()
    {
        Assert.Null(RecycledFile.Parse(Info, []));
        Assert.Null(RecycledFile.Parse(Info, Data(2, true).AsSpan(0, 27)));
        Assert.Null(RecycledFile.Parse(Info, Data(9, true)));
        Assert.Null(RecycledFile.Parse(Info, Enumerable.Repeat((byte)255, 60).ToArray()));
    }
}

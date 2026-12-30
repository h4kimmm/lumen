using Lumen.Core.Data;
using Lumen.Core.Imaging;
using Lumen.Core.Scanning;

namespace Lumen.Core.Tests;

public sealed class TempDirectory : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("lumen-").FullName;
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() => Directory.Delete(Path, true);
}

public static class Sample
{
    public static readonly DateTime Day = new(2026, 8, 22, 10, 0, 0);

    public static ScannedPhoto Scanned(long folder, string path, string fingerprint = "aa11", DateTime? taken = null) =>
        new(folder, path, 100, 1, fingerprint, false, new PhotoMetadata(taken ?? Day, 400, 300));

    public static PhotoItem Item(long id, DateTime taken, int width = 400, int height = 300) =>
        new(id, 1, $"{id}.jpg", $"f{id}", taken, width, height, false, false);

    public static ScanChanges Adding(params ScannedPhoto[] photos) => new(photos, [], [], []);

    /// <summary>JPEG minimo con dimensioni, orientamento e data EXIF.</summary>
    public static byte[] Jpeg(int width, int height, int orientation = 1, string? date = "2026:08:22 10:30:00")
    {
        var tiff = new List<byte>();
        void U16(int v) => tiff.AddRange(BitConverter.GetBytes((ushort)v));
        void U32(int v) => tiff.AddRange(BitConverter.GetBytes((uint)v));
        tiff.AddRange("II"u8.ToArray()); U16(42); U32(8);
        U16(2);
        U16(0x112); U16(3); U32(1); U32(orientation);
        U16(0x8769); U16(4); U32(1); U32(38);
        U32(0);
        U16(date is null ? 0 : 1);
        if (date is not null) { U16(0x9003); U16(2); U32(20); U32(56); }
        U32(0);
        if (date is not null) tiff.AddRange(System.Text.Encoding.ASCII.GetBytes(date + "\0"));

        var jpeg = new List<byte> { 0xFF, 0xD8, 0xFF, 0xE1 };
        void Big(int v) { jpeg.Add((byte)(v >> 8)); jpeg.Add((byte)v); }
        Big(tiff.Count + 8); jpeg.AddRange("Exif\0\0"u8.ToArray()); jpeg.AddRange(tiff);
        jpeg.AddRange([0xFF, 0xC0]); Big(11); jpeg.Add(8); Big(height); Big(width); jpeg.AddRange([1, 1, 0x11, 0]);
        jpeg.AddRange([0xFF, 0xD9]);
        return [.. jpeg];
    }
}

/// <summary>Disco finto: permette di simulare cloud, dischi scollegati e file occupati.</summary>
public sealed class FakeDisk : IFileSource
{
    public sealed class FakeFile { public byte[] Content = []; public long Modified = 1; public bool Cloud, Locked; }

    public Dictionary<string, FakeFile> Files { get; } = [];
    public HashSet<string> Offline { get; } = [];
    public HashSet<string> Denied { get; } = [];
    public List<string> Opened { get; } = [];
    public string? UnplugWhenListing { get; set; }

    /// <summary>Su Windows "/foto" diventa "D:\foto": i test usano sempre la forma breve con le barre.</summary>
    public static string Key(string path) => "/" + path[Path.GetPathRoot(path)!.Length..].Replace('\\', '/').TrimEnd('/');

    public FakeFile Put(string path, string content, long modified = 1) =>
        Files[path] = new FakeFile { Content = System.Text.Encoding.UTF8.GetBytes(content), Modified = modified };

    public void Move(string from, string to) { Files[to] = Files[from]; Files.Remove(from); }

    public bool DirectoryExists(string path) => !Offline.Any(o => Key(path).StartsWith(o));

    public IReadOnlyList<FileEntry> List(string directory)
    {
        directory = Key(directory);
        if (directory == UnplugWhenListing) Offline.Add("/foto");
        if (!DirectoryExists(directory)) throw new DirectoryNotFoundException(directory);
        if (Denied.Contains(directory)) throw new UnauthorizedAccessException(directory);
        var prefix = directory.TrimEnd('/') + "/";
        var below = Files.Where(f => f.Key.StartsWith(prefix)).Select(f => (Tail: f.Key[prefix.Length..], f.Value)).ToList();
        return [
            .. below.Where(f => f.Tail.Contains('/')).Select(f => f.Tail.Split('/')[0]).Distinct().Select(d => new FileEntry(d, true, 0, 0, false)),
            .. below.Where(f => !f.Tail.Contains('/')).Select(f => new FileEntry(f.Tail, false, f.Value.Content.Length, f.Value.Modified, f.Value.Cloud))];
    }

    public Stream OpenRead(string path)
    {
        path = Key(path);
        Opened.Add(path);
        if (Files[path].Locked) throw new IOException("occupato");
        return new MemoryStream(Files[path].Content, writable: false);
    }
}

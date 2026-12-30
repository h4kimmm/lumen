using System.Buffers.Binary;
using System.Text;

namespace Lumen.Core.Scanning;

/// <summary>
/// Un file nel Cestino di Windows. Windows lo conserva in due parti: "$R…" è il file, "$I…" ricorda
/// dove stava e quando è stato eliminato.
/// </summary>
/// <param name="DeletedAt">Ora universale.</param>
public sealed record RecycledFile(string InfoPath, string OriginalPath, DateTime DeletedAt)
{
    public string ContentPath => Path.Combine(Path.GetDirectoryName(InfoPath)!, "$R" + Path.GetFileName(InfoPath)[2..]);

    /// <returns>Null se il contenuto non è quello di un file "$I".</returns>
    public static RecycledFile? Parse(string infoPath, ReadOnlySpan<byte> data)
    {
        const int header = 24;
        if (data.Length < header) return null;
        var version = BinaryPrimitives.ReadInt64LittleEndian(data);
        var deleted = BinaryPrimitives.ReadInt64LittleEndian(data[16..]);
        // Da Windows 10 il percorso è preceduto dalla sua lunghezza.
        var name = version switch { 1 => data[header..], 2 when data.Length > header + 4 => data[(header + 4)..], _ => default };
        if (name.IsEmpty || deleted < 0 || deleted > DateTime.MaxValue.ToFileTimeUtc()) return null;
        var path = Encoding.Unicode.GetString(name);
        if (path.IndexOf('\0') is >= 0 and var end) path = path[..end];
        return path.Length == 0 ? null : new RecycledFile(infoPath, path, DateTime.FromFileTimeUtc(deleted));
    }
}

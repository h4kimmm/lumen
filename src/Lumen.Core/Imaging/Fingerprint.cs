using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Lumen.Core.Imaging;

/// <summary>
/// Riconosce una foto spostata o rinominata. Usa la lunghezza e tre campioni da 64 KB (inizio, centro, fine):
/// leggere per intero una grande libreria richiederebbe ore su un disco meccanico.
/// </summary>
public static class Fingerprint
{
    private const int Sample = 64 * 1024;

    public static string Compute(Stream stream)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var length = stream.Length;
        Span<byte> size = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(size, length);
        hash.AppendData(size);

        var buffer = new byte[Sample];
        long[] offsets = length <= Sample * 3 ? [0, Sample, Sample * 2] : [0, (length - Sample) / 2, length - Sample];
        foreach (var offset in offsets.Where(o => o < length))
        {
            stream.Position = offset;
            hash.AppendData(buffer, 0, stream.ReadAtLeast(buffer, Sample, throwOnEndOfStream: false));
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}

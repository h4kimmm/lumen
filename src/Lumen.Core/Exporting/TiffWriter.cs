using System.IO.Compression;
using Lumen.Core.Editing;

namespace Lumen.Core.Exporting;

/// <summary>TIFF compresso senza perdita (Deflate), a strisce, senza trasparenza.</summary>
internal static class TiffWriter
{
    public static byte[] Encode(Pixels photo, PhotoDetails? details)
    {
        var rows = Math.Max(1, Math.Min(photo.Height, (1 << 20) / Math.Max(1, photo.Width * 3)));
        var strips = Enumerable.Range(0, (photo.Height + rows - 1) / rows).AsParallel().AsOrdered()
            .Select(i => Strip(photo, i * rows, Math.Min(rows, photo.Height - i * rows))).ToList();

        var (main, exif, gps) = ExifBlock.Fields(details ?? new());
        main.AddRange([
            TiffField.Long(0x0100, (uint)photo.Width), TiffField.Long(0x0101, (uint)photo.Height), TiffField.Short(0x0102, 8, 8, 8),
            TiffField.Short(0x0103, 8), TiffField.Short(0x0106, 2), TiffField.Short(0x0115, 3), TiffField.Long(0x0116, (uint)rows),
            TiffField.Rational(0x011A, (300, 1)), TiffField.Rational(0x011B, (300, 1)), TiffField.Short(0x011C, 1), TiffField.Short(0x0128, 2),
            // Ogni pixel come differenza dal precedente: nelle foto comprime molto meglio.
            TiffField.Short(0x013D, 2),
            TiffField.Long(0x0117, [.. strips.Select(s => (uint)s.Length)]),
        ]);
        // La lunghezza delle tabelle non dipende dai valori: una prima stesura serve solo a misurarle.
        var size = ExifBlock.Tables([.. main, Offsets(0)], [.. exif], [.. gps]).Length;
        var output = new MemoryStream();
        output.Write(ExifBlock.Tables([.. main, Offsets(size)], [.. exif], [.. gps]));
        foreach (var strip in strips) output.Write(strip);
        return output.ToArray();

        TiffField Offsets(int at)
        {
            var offsets = new uint[strips.Count];
            for (var i = 0; i < offsets.Length; i++) { offsets[i] = (uint)at; at += strips[i].Length; }
            return TiffField.Long(0x0111, offsets);
        }
    }

    private static byte[] Strip(Pixels photo, int top, int count)
    {
        var output = new MemoryStream();
        using (var deflate = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            var row = new byte[photo.Width * 3];
            for (var y = top; y < top + count; y++)
            {
                var from = photo.Bgra.AsSpan(y * photo.Width * 4, photo.Width * 4);
                for (int x = 0, r = 0, g = 0, b = 0; x < photo.Width; x++)
                {
                    int nextB = from[x * 4], nextG = from[x * 4 + 1], nextR = from[x * 4 + 2];
                    (row[x * 3], row[x * 3 + 1], row[x * 3 + 2]) = ((byte)(nextR - r), (byte)(nextG - g), (byte)(nextB - b));
                    (r, g, b) = (nextR, nextG, nextB);
                }
                deflate.Write(row);
            }
        }
        if (output.Length % 2 == 1) output.WriteByte(0);
        return output.ToArray();
    }
}

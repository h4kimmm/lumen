using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Lumen.Core.Exporting;

/// <summary>Ciò che un file esportato racconta della foto. Null dove non si sa.</summary>
/// <param name="Exposure">In secondi.</param>
public sealed record PhotoDetails(
    DateTime? TakenAt = null, string? Make = null, string? Model = null, string? Lens = null,
    double? FocalLength = null, double? Aperture = null, double? Exposure = null, int? Iso = null,
    double? Latitude = null, double? Longitude = null, string? Description = null, string? Author = null)
{
    /// <summary>I dati del file con sopra quelli cambiati in LUMEN. Un testo vuoto toglie quello del file.</summary>
    public PhotoDetails With(Writing.FileDetails changed) => this with
    {
        TakenAt = changed.TakenAt ?? TakenAt,
        Latitude = changed.Latitude ?? Latitude, Longitude = changed.Latitude is null ? Longitude : changed.Longitude,
        Description = changed.Description is { } d ? (d.Length == 0 ? null : d) : Description,
        Author = changed.Author is { } a ? (a.Length == 0 ? null : a) : Author,
    };
}

/// <summary>Una voce di una tabella TIFF, la stessa struttura usata dai dati EXIF.</summary>
internal sealed record TiffField(ushort Tag, ushort Type, int Count, byte[] Value)
{
    public static TiffField Short(ushort tag, params ushort[] values) => new(tag, 3, values.Length, [.. values.SelectMany(BitConverter.GetBytes)]);
    public static TiffField Long(ushort tag, params uint[] values) => new(tag, 4, values.Length, [.. values.SelectMany(BitConverter.GetBytes)]);
    public static TiffField Rational(ushort tag, params (uint Top, uint Bottom)[] values) =>
        new(tag, 5, values.Length, [.. values.SelectMany(v => BitConverter.GetBytes(v.Top).Concat(BitConverter.GetBytes(v.Bottom)))]);
    public static TiffField Text(ushort tag, string text)
    {
        byte[] bytes = [.. Encoding.UTF8.GetBytes(text), 0];
        return new(tag, 2, bytes.Length, bytes);
    }
}

/// <summary>
/// Scrive da capo i dati EXIF di una foto esportata. Non si copiano quelli originali: possono contenere
/// un'anteprima della foto intera, con dentro ciò che il ritaglio ha tolto.
/// </summary>
internal static class ExifBlock
{
    private const ushort ExifTable = 0x8769, GpsTable = 0x8825;

    public static byte[] Build(PhotoDetails details)
    {
        var (main, exif, gps) = Fields(details);
        return Tables(main, exif, gps);
    }

    /// <returns>Intestazione TIFF e tabelle, in quest'ordine.</returns>
    public static byte[] Tables(List<TiffField> main, List<TiffField> exif, List<TiffField> gps)
    {
        var output = new MemoryStream();
        output.Write("II*\0"u8);
        // Le tabelle secondarie vengono dopo la principale, che ne deve conoscere la posizione.
        var links = (exif.Count > 0 ? 1 : 0) + (gps.Count > 0 ? 1 : 0);
        var next = 8 + Size(main) + links * 12;
        if (exif.Count > 0) { main.Add(TiffField.Long(ExifTable, (uint)next)); next += Size(exif); }
        if (gps.Count > 0) main.Add(TiffField.Long(GpsTable, (uint)next));
        output.Write(BitConverter.GetBytes(8u));
        foreach (var table in new[] { main, exif, gps })
            if (table.Count > 0) Write(output, table);
        return output.ToArray();
    }

    private static int Size(List<TiffField> fields) => 2 + fields.Count * 12 + 4 + fields.Where(f => f.Value.Length > 4).Sum(f => f.Value.Length + f.Value.Length % 2);

    private static void Write(MemoryStream output, List<TiffField> fields)
    {
        var values = (int)output.Position + 2 + fields.Count * 12 + 4;
        output.Write(BitConverter.GetBytes((ushort)fields.Count));
        var after = new MemoryStream();
        foreach (var field in fields.OrderBy(f => f.Tag))
        {
            output.Write(BitConverter.GetBytes(field.Tag));
            output.Write(BitConverter.GetBytes(field.Type));
            output.Write(BitConverter.GetBytes(field.Count));
            if (field.Value.Length <= 4)
            {
                output.Write(field.Value);
                output.Write(new byte[4 - field.Value.Length]);
                continue;
            }
            output.Write(BitConverter.GetBytes((uint)(values + after.Position)));
            after.Write(field.Value);
            if (field.Value.Length % 2 == 1) after.WriteByte(0);
        }
        output.Write(new byte[4]);
        after.WriteTo(output);
    }

    public static (List<TiffField> Main, List<TiffField> Exif, List<TiffField> Gps) Fields(PhotoDetails d)
    {
        List<TiffField> main = [TiffField.Short(0x0112, 1)], exif = [], gps = [];
        void Text(List<TiffField> table, ushort tag, string? value) { if (!string.IsNullOrWhiteSpace(value)) table.Add(TiffField.Text(tag, value)); }
        void Number(ushort tag, double? value) { if (value is > 0 and < 1e6) exif.Add(TiffField.Rational(tag, Fraction(value.Value))); }

        Text(main, 0x010E, d.Description);
        Text(main, 0x010F, d.Make);
        Text(main, 0x0110, d.Model);
        Text(main, 0x013B, d.Author);
        Text(exif, 0xA434, d.Lens);
        if (d.TakenAt is { } taken)
        {
            var date = taken.ToString("yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture);
            Text(main, 0x0132, date);
            Text(exif, 0x9003, date);
            Text(exif, 0x9004, date);
        }
        Number(0x829A, d.Exposure);
        Number(0x829D, d.Aperture);
        Number(0x920A, d.FocalLength);
        if (d.Iso is > 0 and <= ushort.MaxValue) exif.Add(TiffField.Short(0x8827, (ushort)d.Iso));
        if (exif.Count > 0) exif.Add(new(0x9000, 7, 4, "0232"u8.ToArray()));
        if (d is { Latitude: >= -90 and <= 90, Longitude: >= -180 and <= 180 })
        {
            gps.Add(new(0, 1, 4, [2, 3, 0, 0]));
            gps.Add(TiffField.Text(1, d.Latitude < 0 ? "S" : "N"));
            gps.Add(TiffField.Rational(2, Degrees(d.Latitude.Value)));
            gps.Add(TiffField.Text(3, d.Longitude < 0 ? "W" : "E"));
            gps.Add(TiffField.Rational(4, Degrees(d.Longitude.Value)));
        }
        return (main, exif, gps);
    }

    /// <summary>1/250 di secondo resta 1/250, non 0,004.</summary>
    private static (uint, uint) Fraction(double value) =>
        value < 1 && Math.Abs(1 / value - Math.Round(1 / value)) < 0.01 / value ? (1, (uint)Math.Round(1 / value)) : ((uint)Math.Round(value * 1000), 1000);

    private static (uint, uint)[] Degrees(double value)
    {
        // Un decimillesimo di secondo d'arco: pochi millimetri.
        var total = (long)Math.Round(Math.Abs(value) * 3600 * 10000);
        return [((uint)(total / 36_000_000), 1), ((uint)(total % 36_000_000 / 600_000), 1), ((uint)(total % 600_000), 10000)];
    }

    /// <summary>Aggiunge il blocco a un JPEG, PNG o WebP già codificato.</summary>
    public static byte[] Insert(byte[] image, ExportFormat format, byte[] block, int width, int height) => format switch
    {
        ExportFormat.Jpeg => InJpeg(image, block),
        ExportFormat.Png => InPng(image, block),
        ExportFormat.WebP => InWebP(image, block, width, height),
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    private static byte[] InJpeg(byte[] image, byte[] block)
    {
        // Un segmento JPEG non supera i 64 KB: solo una descrizione smisurata ci arriva.
        if (block.Length + 8 > ushort.MaxValue) return image;
        var at = 2;
        if (image[2] == 0xFF && image[3] == 0xE0) at += 2 + BinaryPrimitives.ReadUInt16BigEndian(image.AsSpan(4));
        var length = block.Length + 8;
        return [.. image.AsSpan(0, at), 0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. "Exif\0\0"u8, .. block, .. image.AsSpan(at)];
    }

    private static byte[] InPng(byte[] image, byte[] block)
    {
        const int afterHeader = 8 + 25;
        byte[] body = [.. "eXIf"u8, .. block];
        var (length, crc) = (new byte[4], new byte[4]);
        BinaryPrimitives.WriteInt32BigEndian(length, block.Length);
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc(body));
        return [.. image.AsSpan(0, afterHeader), .. length, .. body, .. crc, .. image.AsSpan(afterHeader)];
    }

    internal static uint Crc(byte[] data)
    {
        var crc = uint.MaxValue;
        foreach (var value in data)
        {
            crc ^= value;
            for (var i = 0; i < 8; i++) crc = (crc >> 1) ^ (0xEDB88320 & (0 - (crc & 1)));
        }
        return ~crc;
    }

    private static byte[] InWebP(byte[] image, byte[] block, int width, int height)
    {
        const byte hasExif = 0x08, hasAlpha = 0x10;
        var content = image.AsSpan(12).ToArray();
        if (!content.AsSpan(0, 4).SequenceEqual("VP8X"u8))
        {
            // Nel formato senza perdita la trasparenza è dichiarata nel quinto byte dei dati.
            var alpha = content.AsSpan(0, 4).SequenceEqual("VP8L"u8) && (content[12] & 0x10) != 0;
            var (w, h) = (width - 1, height - 1);
            content = [.. "VP8X"u8, 10, 0, 0, 0, alpha ? hasAlpha : (byte)0, 0, 0, 0, (byte)w, (byte)(w >> 8), (byte)(w >> 16), (byte)h, (byte)(h >> 8), (byte)(h >> 16), .. content];
        }
        content[8] |= hasExif;
        byte[] all = [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBP"u8, .. content, .. "EXIF"u8, .. BitConverter.GetBytes(block.Length), .. block, .. new byte[block.Length % 2]];
        BitConverter.TryWriteBytes(all.AsSpan(4), all.Length - 8);
        return all;
    }
}

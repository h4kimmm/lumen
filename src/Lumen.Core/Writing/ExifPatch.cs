using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Lumen.Core.Exporting;

namespace Lumen.Core.Writing;

/// <summary>Ciò che "Scrivi nel file" mette nella foto. Null dove il file resta com'è.</summary>
/// <param name="Tags">Tutti i tag della foto; null per non toccare quelli già nel file.</param>
public sealed record FileDetails(DateTime? TakenAt = null, double? Latitude = null, double? Longitude = null,
    string? Description = null, string? Author = null, IReadOnlyList<string>? Tags = null)
{
    public bool IsEmpty => TakenAt is null && Latitude is null && Description is null && Author is null && Tags is null;
}

/// <summary>
/// Cambia alcune voci di un blocco EXIF. Le tabelle nuove si aggiungono in fondo e tutto il resto resta dov'era:
/// i dati propri di ogni fotocamera usano posizioni assolute e si romperebbero se venissero spostati.
/// </summary>
internal static class ExifPatch
{
    private const ushort ExifTable = 0x8769, GpsTable = 0x8825;
    private sealed record Entry(ushort Tag, byte[] Raw);

    /// <param name="block">Il blocco già nel file, o null se non ce n'è uno.</param>
    /// <exception cref="InvalidDataException">Il blocco esistente non si capisce: meglio non toccarlo.</exception>
    public static byte[] Apply(byte[]? block, FileDetails details)
    {
        block ??= [.. "II*\0"u8, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        if (block.Length < 14) throw new InvalidDataException("Dati EXIF troppo corti.");
        var little = block[0] == 'I' && block[1] == 'I';
        if (!little && !(block[0] == 'M' && block[1] == 'M') || U16(2) != 42) throw new InvalidDataException("Dati EXIF non riconosciuti.");

        var output = new MemoryStream();
        output.Write(block);
        if (output.Length % 2 == 1) output.WriteByte(0);

        var (main, exif, gps) = ExifBlock.Fields(new(details.TakenAt, Description: details.Description, Author: details.Author, Latitude: details.Latitude, Longitude: details.Longitude));
        main.RemoveAll(f => f.Tag == 0x0112);
        exif.RemoveAll(f => f.Tag == 0x9000);
        // Esplora file legge i tag da qui, separati da un punto e virgola.
        if (details.Tags is { } tags) main.Add(new(0x9C9E, 1, 0, [.. Encoding.Unicode.GetBytes(string.Join(';', tags)), 0, 0]));

        var first = (int)U32(4);
        var (entries, next) = Read(first);
        if (exif.Count > 0) entries = Link(entries, ExifTable, exif, [new(0x9000, 7, 4, "0232"u8.ToArray())]);
        // Le coordinate vecchie si tolgono tutte: quota e direzione di un altro posto non valgono più.
        if (gps.Count > 0) entries = Link([.. entries.Where(e => e.Tag != GpsTable)], GpsTable, gps, []);
        var at = Write(Merge(entries, main), next);

        var result = output.ToArray();
        Put32(result.AsSpan(4), at);
        return result;

        ushort U16(int p) => p < 0 || p + 2 > block.Length ? throw new InvalidDataException("Dati EXIF incompleti.") : little ? BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(p)) : BinaryPrimitives.ReadUInt16BigEndian(block.AsSpan(p));
        uint U32(int p) => p < 0 || p + 4 > block.Length ? throw new InvalidDataException("Dati EXIF incompleti.") : little ? BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(p)) : BinaryPrimitives.ReadUInt32BigEndian(block.AsSpan(p));
        void Put16(Span<byte> to, ushort value) { if (little) BinaryPrimitives.WriteUInt16LittleEndian(to, value); else BinaryPrimitives.WriteUInt16BigEndian(to, value); }
        void Put32(Span<byte> to, uint value) { if (little) BinaryPrimitives.WriteUInt32LittleEndian(to, value); else BinaryPrimitives.WriteUInt32BigEndian(to, value); }

        (List<Entry>, uint Next) Read(int table)
        {
            var count = U16(table);
            var list = new List<Entry>();
            for (var i = 0; i < count; i++)
            {
                var p = table + 2 + i * 12;
                list.Add(new(U16(p), block.AsSpan(p, p + 12 <= block.Length ? 12 : throw new InvalidDataException("Dati EXIF incompleti.")).ToArray()));
            }
            // Alcuni programmi dimenticano il collegamento finale.
            var end = table + 2 + count * 12;
            return (list, end + 4 <= block.Length ? U32(end) : 0);
        }

        List<Entry> Link(List<Entry> parent, ushort tag, List<TiffField> fields, List<TiffField> whenNew)
        {
            var old = parent.FirstOrDefault(e => e.Tag == tag);
            var table = old is null ? Merge([], [.. fields, .. whenNew]) : Merge(Read((int)U32At(old.Raw, 8)).Item1, fields);
            return Merge(parent, [TiffField.Long(tag, Write(table, 0))]);
        }

        uint U32At(byte[] raw, int p) => little ? BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(p)) : BinaryPrimitives.ReadUInt32BigEndian(raw.AsSpan(p));

        List<Entry> Merge(List<Entry> entries, List<TiffField> fields) =>
            [.. entries.Where(e => fields.All(f => f.Tag != e.Tag)).Concat(fields.Select(Encode)).OrderBy(e => e.Tag)];

        Entry Encode(TiffField field)
        {
            var value = (byte[])field.Value.Clone();
            // I campi nascono con il byte meno importante per primo.
            var unit = field.Type switch { 3 => 2, 4 or 5 => 4, _ => 1 };
            if (!little && unit > 1) for (var i = 0; i < value.Length; i += unit) Array.Reverse(value, i, unit);
            var raw = new byte[12];
            Put16(raw, field.Tag);
            Put16(raw.AsSpan(2), field.Type);
            Put32(raw.AsSpan(4), (uint)(field.Tag == 0x9C9E ? value.Length : field.Count));
            if (value.Length <= 4) value.CopyTo(raw, 8);
            else
            {
                Put32(raw.AsSpan(8), (uint)output.Position);
                output.Write(value);
                if (output.Length % 2 == 1) output.WriteByte(0);
            }
            return new(field.Tag, raw);
        }

        uint Write(List<Entry> entries, uint next)
        {
            var at = (uint)output.Position;
            var number = new byte[4];
            Put16(number, (ushort)entries.Count);
            output.Write(number, 0, 2);
            foreach (var entry in entries) output.Write(entry.Raw);
            Put32(number, next);
            output.Write(number);
            return at;
        }
    }
}

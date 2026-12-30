using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Lumen.Core.Writing;

/// <summary>Sostituisce i dati EXIF e XMP dentro un file, copiando byte per byte tutto il resto.</summary>
internal static class PhotoContainer
{
    private static readonly byte[] ExifMark = [.. "Exif\0\0"u8], XmpMark = [.. "http://ns.adobe.com/xap/1.0/\0"u8], XmpKeyword = [.. "XML:com.adobe.xmp\0"u8];

    private readonly record struct Piece(int Start, int Length, string Kind, int DataStart, int DataLength);

    /// <summary>Riscrive i dati. Due pezzi uguali dello stesso tipo o una struttura incompleta fermano tutto.</summary>
    /// <exception cref="InvalidDataException">Il file non è come ce lo si aspetta.</exception>
    public static byte[] Write(byte[] file, FileDetails details)
    {
        var (kind, pieces) = Split(file);
        var (exif, xmp) = (Single("exif"), Single("xmp"));
        var newExif = ExifPatch.Apply(exif is { } e ? Data(e) : null, details);
        var newXmp = XmpPatch.Apply(xmp is { } x ? XmpData(kind, x) : null, details);
        // Dove il dato c'era già resta al suo posto; altrimenti va dove il formato lo vuole.
        var output = new MemoryStream(file.Length + newExif.Length + (newXmp?.Length ?? 0) + 64);
        if (kind == "webp")
        {
            WriteWebP(output, file, pieces, newExif, newXmp);
            return output.ToArray();
        }
        var lead = pieces.TakeWhile(p => p.Kind == "head").Sum(p => p.Length);
        output.Write(file, 0, lead);
        Put("exif", newExif);
        if (newXmp is not null) Put("xmp", newXmp);
        foreach (var piece in pieces.Where(p => p.Kind == "other")) output.Write(file, piece.Start, piece.Length);
        return output.ToArray();

        Piece? Single(string name)
        {
            var found = pieces.Where(p => p.Kind == name).ToList();
            return found.Count > 1 ? throw new InvalidDataException("Il file ha due blocchi di dati dello stesso tipo.") : found.Count == 1 ? found[0] : null;
        }
        byte[] Data(Piece p) => file.AsSpan(p.DataStart, p.DataLength).ToArray();
        byte[] XmpData(string container, Piece p) => container == "png" ? PngText(Data(p)) : Data(p);

        void Put(string name, byte[] data)
        {
            if (kind == "jpeg")
            {
                var mark = name == "exif" ? ExifMark : XmpMark;
                var length = 2 + mark.Length + data.Length;
                if (length > ushort.MaxValue) throw new InvalidDataException("I dati non stanno in un JPEG.");
                output.Write([0xFF, 0xE1, (byte)(length >> 8), (byte)length]);
                output.Write(mark);
                output.Write(data);
            }
            // Testo non compresso, senza lingua né nome tradotto.
            else WriteChunk(output, name == "exif" ? "eXIf" : "iTXt", name == "exif" ? data : [.. XmpKeyword, 0, 0, 0, 0, .. data]);
        }
    }

    /// <summary>Tutto ciò che non è EXIF né XMP, per controllare che la foto non sia cambiata.</summary>
    public static byte[] Rest(byte[] file)
    {
        var (kind, pieces) = Split(file);
        var output = new MemoryStream();
        // In WebP l'intestazione dice quali dati ci sono, quindi cambia: si confrontano solo i pezzi della foto.
        foreach (var piece in pieces.Where(p => p.Kind == "other" || p.Kind == "head" && kind != "webp")) output.Write(file, piece.Start, piece.Length);
        return output.ToArray();
    }

    private static (string Kind, List<Piece> Pieces) Split(byte[] file)
    {
        if (file.Length > 12 && file[0] == 0xFF && file[1] == 0xD8) return ("jpeg", Jpeg(file));
        if (file.Length > 33 && file.AsSpan(0, 8).SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return ("png", Png(file));
        if (file.Length > 20 && file.AsSpan(0, 4).SequenceEqual("RIFF"u8) && file.AsSpan(8, 4).SequenceEqual("WEBP"u8)) return ("webp", WebP(file));
        throw new InvalidDataException("Formato non adatto alla scrittura.");
    }

    private static List<Piece> Jpeg(byte[] file)
    {
        var pieces = new List<Piece> { new(0, 2, "head", 0, 0) };
        var at = 2;
        while (at + 4 <= file.Length)
        {
            if (file[at] != 0xFF) throw new InvalidDataException("JPEG non regolare.");
            var marker = file[at + 1];
            // Da qui cominciano i dati dell'immagine: si copia tutto fino in fondo.
            if (marker == 0xDA) { pieces.Add(new(at, file.Length - at, "other", 0, 0)); return pieces; }
            var length = 2 + BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(at + 2));
            if (length < 4 || at + length > file.Length) break;
            var data = file.AsSpan(at + 4, length - 4);
            var name = marker == 0xE0 && pieces.All(p => p.Kind == "head") ? "head"
                : marker == 0xE1 && data.StartsWith(ExifMark) ? "exif" : marker == 0xE1 && data.StartsWith(XmpMark) ? "xmp" : "other";
            var skip = name == "exif" ? ExifMark.Length : name == "xmp" ? XmpMark.Length : 0;
            pieces.Add(new(at, length, name, at + 4 + skip, length - 4 - skip));
            at += length;
        }
        throw new InvalidDataException("JPEG incompleto.");
    }

    private static List<Piece> Png(byte[] file)
    {
        var pieces = new List<Piece> { new(0, 8, "head", 0, 0) };
        for (var at = 8; at + 12 <= file.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
            if (length < 0 || length > file.Length - at - 12) break;
            var type = Encoding.ASCII.GetString(file, at + 4, 4);
            var name = type == "IHDR" ? "head" : type == "eXIf" ? "exif" : type == "iTXt" && file.AsSpan(at + 8, length).StartsWith(XmpKeyword) ? "xmp" : "other";
            pieces.Add(new(at, length + 12, name, at + 8, length));
            at += length + 12;
            if (type != "IEND") continue;
            // Alcuni programmi aggiungono dati dopo la fine: restano.
            if (at < file.Length) pieces.Add(new(at, file.Length - at, "other", 0, 0));
            return pieces;
        }
        throw new InvalidDataException("PNG incompleto.");
    }

    private static List<Piece> WebP(byte[] file)
    {
        var pieces = new List<Piece>();
        var end = Math.Min((long)file.Length, 8 + (long)BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(4)));
        for (var at = 12; at + 8 <= end;)
        {
            var length = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at + 4));
            if (length > end - at - 8) throw new InvalidDataException("WebP incompleto.");
            var name = Encoding.ASCII.GetString(file, at, 4) switch { "VP8X" => "head", "EXIF" => "exif", "XMP " => "xmp", _ => "other" };
            var total = (int)Math.Min(8 + length + length % 2, end - at);
            pieces.Add(new(at, total, name, at + 8, (int)length));
            at += total;
        }
        return pieces.Any(p => p.Kind == "other") ? pieces : throw new InvalidDataException("WebP vuoto.");
    }

    private static void WriteWebP(MemoryStream output, byte[] file, List<Piece> pieces, byte[] exif, byte[]? xmp)
    {
        const byte hasExif = 0x08, hasXmp = 0x04, hasAlpha = 0x10;
        byte[] head;
        if (pieces.FirstOrDefault(p => p.Kind == "head") is { Length: >= 18 } extended) head = file.AsSpan(extended.Start, 18).ToArray();
        else
        {
            var image = pieces.First(p => p.Kind == "other");
            var data = file.AsSpan(image.DataStart, image.DataLength);
            var lossless = file.AsSpan(image.Start, 4).SequenceEqual("VP8L"u8);
            if (data.Length < 10) throw new InvalidDataException("WebP incompleto.");
            var bits = BinaryPrimitives.ReadUInt32LittleEndian(data[1..]);
            var (w, h) = lossless ? ((int)(bits & 0x3FFF), (int)((bits >> 14) & 0x3FFF))
                : ((BinaryPrimitives.ReadUInt16LittleEndian(data[6..]) & 0x3FFF) - 1, (BinaryPrimitives.ReadUInt16LittleEndian(data[8..]) & 0x3FFF) - 1);
            head = [.. "VP8X"u8, 10, 0, 0, 0, lossless && (bits & (1 << 28)) != 0 ? hasAlpha : (byte)0, 0, 0, 0, (byte)w, (byte)(w >> 8), 0, (byte)h, (byte)(h >> 8), 0];
        }
        head[8] |= hasExif;
        if (xmp is not null) head[8] |= hasXmp;
        output.Write("RIFF\0\0\0\0WEBP"u8);
        output.Write(head);
        foreach (var piece in pieces.Where(p => p.Kind == "other")) output.Write(file, piece.Start, piece.Length);
        Chunk("EXIF"u8, exif);
        if (xmp is not null) Chunk("XMP "u8, xmp);
        var size = (int)output.Length - 8;
        output.Position = 4;
        output.Write(BitConverter.GetBytes(size));

        void Chunk(ReadOnlySpan<byte> name, byte[] data)
        {
            output.Write(name);
            output.Write(BitConverter.GetBytes(data.Length));
            output.Write(data);
            if (data.Length % 2 == 1) output.WriteByte(0);
        }
    }

    private static void WriteChunk(MemoryStream output, string type, byte[] data)
    {
        byte[] body = [.. Encoding.ASCII.GetBytes(type), .. data];
        var number = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        output.Write(number);
        output.Write(body);
        BinaryPrimitives.WriteUInt32BigEndian(number, Exporting.ExifBlock.Crc(body));
        output.Write(number);
    }

    /// <summary>Il testo di un blocco iTXt, che può essere compresso.</summary>
    private static byte[] PngText(byte[] data)
    {
        var at = XmpKeyword.Length;
        var compressed = data[at] != 0;
        at += 2;
        for (var i = 0; i < 2; i++) at = Array.IndexOf(data, (byte)0, at) is >= 0 and var zero ? zero + 1 : throw new InvalidDataException("Testo PNG incompleto.");
        if (!compressed) return data[at..];
        using var inflate = new ZLibStream(new MemoryStream(data, at, data.Length - at), CompressionMode.Decompress);
        var text = new MemoryStream();
        inflate.CopyTo(text);
        return text.ToArray();
    }
}

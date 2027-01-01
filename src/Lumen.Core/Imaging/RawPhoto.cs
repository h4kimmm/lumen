using System.Runtime.InteropServices;
using Lumen.Core.Editing;
using SkiaSharp;

namespace Lumen.Core.Imaging;

/// <summary>
/// Un RAW aperto in sola lettura. Per guardarlo basta quasi sempre l'anteprima che la fotocamera mette nel file;
/// quando non è abbastanza grande la foto si sviluppa, con toni e colori portati su quelli dell'anteprima.
/// </summary>
public sealed unsafe class RawPhoto : IDisposable
{
    private const string Library = "lumen-raw";

    [StructLayout(LayoutKind.Sequential)]
    private struct Info
    {
        public int Width, Height, Flip, Year, Month, Day, Hour, Minute, Second;
        public float Iso, Exposure, Aperture, Focal;
        public fixed byte Make[64], Model[64], Lens[128];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Image
    {
        public nint Data;
        public long Length;
        public int Width, Height, Channels, Bits, IsJpeg;
    }

    [DllImport(Library)] private static extern nint lumen_raw_open(delegate* unmanaged[Cdecl]<nint, long, byte*, int, int> read, nint context, long length, out int error);
    [DllImport(Library)] private static extern void lumen_raw_info(nint photo, out Info info);
    [DllImport(Library)] private static extern int lumen_raw_preview(nint photo, out Image image);
    [DllImport(Library)] private static extern int lumen_raw_develop(nint photo, int half, int brighten, out Image image);
    [DllImport(Library)] private static extern void lumen_raw_close(nint photo);

    /// <summary>Lo sviluppo di una foto da 45 megapixel occupa quasi un GB: se ne fa uno alla volta.</summary>
    private static readonly Lock Developing = new();

    private readonly GCHandle _source;
    private readonly Source _input;
    private readonly nint _photo;
    private readonly Info _info;
    private bool _closed, _read;

    private sealed class Source(Stream stream)
    {
        public Stream Stream => stream;
        public Exception? Error { get; set; }
    }

    private RawPhoto(Source input, GCHandle source, nint photo)
    {
        (_input, _source, _photo) = (input, source, photo);
        lumen_raw_info(photo, out _info);
    }

    /// <summary>Null se il file non è un RAW che LibRaw conosce. Lo stream deve restare aperto finché si usa la foto.</summary>
    public static RawPhoto? Open(Stream stream)
    {
        var input = new Source(stream);
        var source = GCHandle.Alloc(input);
        var photo = lumen_raw_open(&ReadAt, GCHandle.ToIntPtr(source), stream.Length, out _);
        if (photo != 0) return new RawPhoto(input, source, photo);
        source.Free();
        // Un disco scollegato non vuol dire che il file sia guasto.
        if (input.Error is { } error) throw error;
        return null;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int ReadAt(nint context, long offset, byte* buffer, int count)
    {
        var source = (Source)GCHandle.FromIntPtr(context).Target!;
        try
        {
            source.Stream.Position = offset;
            return source.Stream.ReadAtLeast(new Span<byte>(buffer, count), count, throwOnEndOfStream: false);
        }
        // Un'eccezione non può attraversare il codice C++: la si conserva e la si rilancia dopo.
        catch (Exception e)
        {
            source.Error ??= e as IOException ?? new IOException(e.Message, e);
            return -1;
        }
    }

    /// <summary>Quarti di giro in senso orario per vedere la foto dritta. I ribaltamenti, rarissimi, si ignorano.</summary>
    private int Turn => _info.Flip switch { 3 => 180, 5 => 270, 6 => 90, _ => 0 };

    /// <summary>Misure della foto dritta.</summary>
    public int Width => Turn % 180 == 0 ? _info.Width : _info.Height;
    public int Height => Turn % 180 == 0 ? _info.Height : _info.Width;
    public string? Make { get { fixed (byte* text = _info.Make) return Text(text); } }
    public string? Model { get { fixed (byte* text = _info.Model) return Text(text); } }
    public DateTime? TakenAt => _info.Year > 0 ? new DateTime(_info.Year, _info.Month, _info.Day, _info.Hour, _info.Minute, Math.Min(_info.Second, 59)) : null;

    public ShotDetails Shot
    {
        get
        {
            string? lens;
            fixed (byte* text = _info.Lens) lens = Text(text);
            return new(ShotDetails.Name(Make, Model), lens, Number(_info.Focal), Number(_info.Aperture), Number(_info.Exposure), _info.Iso is > 0 and < 1e7f ? (int)Math.Round(_info.Iso) : null);
            static double? Number(float value) => float.IsFinite(value) && value > 0 ? Math.Round(value, 6) : null;
        }
    }

    /// <summary>Come è stata scattata la foto, o null se il RAW non si riconosce.</summary>
    internal static ShotDetails? ShotIn(Stream stream)
    {
        stream.Position = 0;
        using var raw = Open(stream);
        return raw?.Shot;
    }

    private static string? Text(byte* text) => MetadataReader.Clean(Marshal.PtrToStringUTF8((nint)text));

    /// <summary>La foto dritta, nei colori dello schermo. Una volta sola per ogni apertura: LibRaw consuma ciò che legge.</summary>
    /// <param name="scaleFor">Date le misure, quanto ridurre la foto. Non si ingrandisce mai.</param>
    /// <returns>I pixel e le misure della foto intera.</returns>
    public (Pixels Pixels, int Width, int Height) Read(Func<int, int, double> scaleFor, CancellationToken ct = default)
    {
        if (_read) throw new InvalidOperationException("Il RAW va riaperto prima di leggerlo ancora.");
        _read = true;
        var scale = Math.Clamp(scaleFor(Width, Height), 0, 1);
        int width = Math.Max(1, (int)Math.Round(_info.Width * scale)), height = Math.Max(1, (int)Math.Round(_info.Height * scale));
        using var preview = Preview.From(_photo);
        ct.ThrowIfCancellationRequested();

        var faithful = preview is not null && preview.Shows(_info.Width, _info.Height);
        // L'anteprima "intera" spesso ha qualche pixel in meno del sensore: va bene lo stesso.
        if (faithful && preview!.Width >= width * 0.97) return Done(preview.Decode(Math.Min(width, preview.Width), Math.Min(height, preview.Height)));

        lock (Developing)
        {
            ct.ThrowIfCancellationRequested();
            var half = width <= _info.Width / 2 && height <= _info.Height / 2;
            if (lumen_raw_develop(_photo, half ? 1 : 0, faithful ? 0 : 1, out var image) == 0 && image is { Channels: 1 or 3, Bits: 16 })
            {
                var rgb = new ReadOnlySpan<ushort>((void*)image.Data, checked(image.Width * image.Height * image.Channels));
                var developed = RawTones.Apply(rgb, image.Width, image.Height, image.Channels, faithful ? preview!.Decode(RawTones.Side(_info.Width, _info.Height)) : null);
                return Done(Resize(developed, Math.Min(width, developed.Width), Math.Min(height, developed.Height)));
            }
        }
        if (_input.Error is { } error) throw error;
        // Una compressione che LibRaw non conosce ancora: l'anteprima è tutto ciò che si può vedere.
        if (preview is null) throw new InvalidDataException("Questo RAW non si può sviluppare.");
        var (w, h) = Turn % 180 == 0 ? (preview.Width, preview.Height) : (preview.Height, preview.Width);
        var less = Math.Clamp(scaleFor(w, h), 0, 1);
        return (Renderer.Turn(preview.Decode(Math.Max(1, (int)(preview.Width * less)), Math.Max(1, (int)(preview.Height * less))), Turn), w, h);

        (Pixels, int, int) Done(Pixels pixels) => (Renderer.Turn(pixels, Turn), Width, Height);
    }

    internal static Pixels Resize(Pixels source, int width, int height)
    {
        if (source.Width == width && source.Height == height) return source;
        var result = new Pixels(width, height);
        fixed (byte* from = source.Bgra, to = result.Bgra)
        {
            using var input = new SKPixmap(Format(source.Width, source.Height), (nint)from, source.Width * 4);
            using var output = new SKPixmap(Format(width, height), (nint)to, width * 4);
            if (!input.ScalePixels(output, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))) throw new InvalidDataException("La foto non si può ridurre.");
        }
        return result;
    }

    private static SKImageInfo Format(int width, int height) => new(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque, SKColorSpace.CreateSrgb());

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        lumen_raw_close(_photo);
        _source.Free();
    }

    /// <summary>L'anteprima nel file, prima della rotazione.</summary>
    private sealed class Preview : IDisposable
    {
        private readonly SKCodec? _codec;
        private readonly Pixels? _pixels;

        public int Width => _codec?.Info.Width ?? _pixels!.Width;
        public int Height => _codec?.Info.Height ?? _pixels!.Height;

        private Preview(SKCodec? codec, Pixels? pixels) => (_codec, _pixels) = (codec, pixels);

        public static Preview? From(nint photo)
        {
            if (lumen_raw_preview(photo, out var image) != 0 || image.Length <= 0) return null;
            if (image.IsJpeg != 0)
            {
                var codec = SKCodec.Create(SKData.CreateCopy(image.Data, (ulong)image.Length));
                return codec is null ? null : new(codec, null);
            }
            if (image.Channels != 3 || image.Width <= 0 || image.Height <= 0 || image.Length < (long)image.Width * image.Height * 3) return null;
            var pixels = new Pixels(image.Width, image.Height);
            var rgb = new ReadOnlySpan<byte>((void*)image.Data, image.Width * image.Height * 3);
            for (int i = 0, o = 0; i < rgb.Length; i += 3, o += 4)
                (pixels.Bgra[o], pixels.Bgra[o + 1], pixels.Bgra[o + 2], pixels.Bgra[o + 3]) = (rgb[i + 2], rgb[i + 1], rgb[i], 255);
            return new(null, pixels);
        }

        /// <summary>Vero se mostra la stessa inquadratura, senza bande nere né tagli.</summary>
        public bool Shows(int width, int height) => Width >= 320 && Math.Abs((double)Width / Height / ((double)width / height) - 1) < 0.03;

        public Pixels Decode(int side) => Width >= Height ? Decode(side, Math.Max(1, side * Height / Width)) : Decode(Math.Max(1, side * Width / Height), side);

        public Pixels Decode(int width, int height)
        {
            if (_pixels is not null) return Resize(_pixels, width, height);
            // Il JPEG si riduce già in lettura, a passi di un ottavo: il resto lo fa il ridimensionamento.
            var size = _codec!.GetScaledDimensions(Math.Min(1f, Math.Max((float)width / Width, (float)height / Height)));
            if (size.Width < width || size.Height < height) size = new SKSizeI(Width, Height);
            var result = new Pixels(size.Width, size.Height);
            fixed (byte* to = result.Bgra)
            {
                var outcome = _codec.GetPixels(Format(size.Width, size.Height), (nint)to);
                if (outcome is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) throw new InvalidDataException("L'anteprima del RAW non si legge.");
            }
            return Resize(result, width, height);
        }

        public void Dispose() => _codec?.Dispose();
    }
}

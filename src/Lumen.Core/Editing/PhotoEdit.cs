using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lumen.Core.Editing;

[JsonConverter(typeof(JsonStringEnumConverter<PhotoFilterLook>))]
public enum PhotoFilterLook { None, Vivid, Warm, Cool, Soft, Intense, Film, Mono, Silver }

/// <summary>Un riquadro in parti della foto: (0, 0, 1, 1) è la foto intera.</summary>
public readonly record struct CropRect(double X, double Y, double Width, double Height)
{
    public static readonly CropRect Full = new(0, 0, 1, 1);

    /// <summary>Lo stesso riquadro dopo aver girato la foto in senso orario.</summary>
    public CropRect Turn(int degrees) => (((degrees % 360) + 360) % 360) switch
    {
        90 => new(1 - Y - Height, X, Height, Width),
        180 => new(1 - X - Width, 1 - Y - Height, Width, Height),
        270 => new(Y, 1 - X - Width, Height, Width),
        _ => this,
    };
}

/// <summary>
/// Un ritocco: solo valori, l'originale non cambia. Le regolazioni vanno da -100 a 100.
/// Ritaglio e raddrizzamento valgono sulla foto dritta secondo il suo file, prima dei quarti di giro scelti in LUMEN.
/// </summary>
/// <param name="Straighten">Gradi in senso orario, da -10 a 10.</param>
/// <param name="Strength">Intensità del filtro, da 0 a 100.</param>
public sealed record PhotoEdit(
    int Brightness = 0, int Exposure = 0, int Contrast = 0, int Shadows = 0, int Highlights = 0,
    int Saturation = 0, int Temperature = 0, int Tint = 0,
    PhotoFilterLook Filter = PhotoFilterLook.None, int Strength = 100, double Straighten = 0, CropRect? Crop = null)
{
    public const double MaxStraighten = 10;
    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    public static readonly PhotoEdit None = new();

    /// <summary>Tolto ciò che non si vede, due ritocchi uguali a schermo sono uguali anche qui.</summary>
    public PhotoEdit Clean()
    {
        var filter = Strength == 0 ? PhotoFilterLook.None : Filter;
        return this with { Filter = filter, Strength = filter == PhotoFilterLook.None ? 100 : Strength, Crop = Crop == CropRect.Full ? null : Crop };
    }

    [JsonIgnore] public bool IsNone => Clean() == None;
    [JsonIgnore] public bool ChangesColor => Clean() with { Straighten = 0, Crop = null } != None;
    [JsonIgnore] public bool ChangesFrame => Straighten != 0 || Crop is { } c && c != CropRect.Full;
    [JsonIgnore] public CropRect Frame => Crop ?? CropRect.Full;

    /// <summary>Null se non c'è nulla da ricordare.</summary>
    public string? ToJson() => IsNone ? null : JsonSerializer.Serialize(Stored.From(Clean()), Json);

    /// <summary>Un testo illeggibile vale come nessun ritocco: la foto si vede com'è.</summary>
    public static PhotoEdit? FromJson(string? json)
    {
        if (json is null) return null;
        try { return JsonSerializer.Deserialize<Stored>(json, Json)?.ToEdit() is { IsNone: false } edit ? edit : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>Un nome breve per questo ritocco, da aggiungere a quello dell'anteprima.</summary>
    [JsonIgnore] public string Key => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ToJson() ?? "")))[..12];

    /// <summary>Quanto si ingrandisce la foto raddrizzata perché non restino angoli vuoti.</summary>
    public double Zoom(double width, double height)
    {
        var angle = Math.Abs(Straighten) * Math.PI / 180;
        return width <= 0 || height <= 0 ? 1 : Math.Cos(angle) + Math.Max(width / height, height / width) * Math.Sin(angle);
    }

    /// <summary>Le misure finali, senza inventare pixel: raddrizzando se ne perdono un po' ai bordi.</summary>
    public (int Width, int Height) OutputSize(int width, int height)
    {
        if (width <= 0 || height <= 0) return (width, height);
        var zoom = Zoom(width, height);
        return (Math.Max(1, (int)Math.Round(width * Frame.Width / zoom)), Math.Max(1, (int)Math.Round(height * Frame.Height / zoom)));
    }

    // In JSON un'intensità assente deve valere 100, non 0.
    private sealed record Stored(int Brightness, int Exposure, int Contrast, int Shadows, int Highlights, int Saturation, int Temperature, int Tint,
        PhotoFilterLook Filter, int? Strength, double Straighten, double[]? Crop)
    {
        public static Stored From(PhotoEdit e) => new(e.Brightness, e.Exposure, e.Contrast, e.Shadows, e.Highlights, e.Saturation, e.Temperature, e.Tint,
            e.Filter, e.Strength == 100 ? null : e.Strength, e.Straighten, e.Crop is { } c ? [c.X, c.Y, c.Width, c.Height] : null);

        public PhotoEdit ToEdit() => new(Level(Brightness), Level(Exposure), Level(Contrast), Level(Shadows), Level(Highlights), Level(Saturation), Level(Temperature), Level(Tint),
            Filter, Math.Clamp(Strength ?? 100, 0, 100), Math.Clamp(Straighten, -MaxStraighten, MaxStraighten),
            Crop is [var x, var y, var w, var h] && x >= 0 && y >= 0 && w > 0 && h > 0 && x + w <= 1.0001 && y + h <= 1.0001 ? new CropRect(x, y, w, h) : null);

        private static int Level(int value) => Math.Clamp(value, -100, 100);
    }
}

using Lumen.Core.Editing;
using Lumen.Core.Search;

namespace Lumen.Core.Vision;

/// <summary>I colori con un nome. L'ordine è salvato nel database: i nuovi si aggiungono in fondo.</summary>
public enum NamedColor { Red, Orange, Yellow, Green, Azure, Blue, Purple, Pink, Brown, White, Gray, Black }

/// <summary>Riconosce i colori evidenti di una foto.</summary>
public static class Palette
{
    private const int Side = 64;
    // Un colore vivo si nota anche se è poco; bianco, grigio e nero sono quasi ovunque e contano solo se dominano.
    private const double Vivid = 0.12, Neutral = 0.4;

    private static readonly Dictionary<string, NamedColor> Words = new()
    {
        ["rosso"] = NamedColor.Red, ["rossa"] = NamedColor.Red, ["rossi"] = NamedColor.Red, ["rosse"] = NamedColor.Red,
        ["arancione"] = NamedColor.Orange, ["arancioni"] = NamedColor.Orange, ["arancio"] = NamedColor.Orange,
        ["giallo"] = NamedColor.Yellow, ["gialla"] = NamedColor.Yellow, ["gialli"] = NamedColor.Yellow, ["gialle"] = NamedColor.Yellow,
        ["verde"] = NamedColor.Green, ["verdi"] = NamedColor.Green,
        ["azzurro"] = NamedColor.Azure, ["azzurra"] = NamedColor.Azure, ["azzurri"] = NamedColor.Azure, ["azzurre"] = NamedColor.Azure, ["celeste"] = NamedColor.Azure, ["celesti"] = NamedColor.Azure,
        ["blu"] = NamedColor.Blue, ["viola"] = NamedColor.Purple, ["rosa"] = NamedColor.Pink, ["marrone"] = NamedColor.Brown, ["marroni"] = NamedColor.Brown,
        ["bianco"] = NamedColor.White, ["bianca"] = NamedColor.White, ["bianchi"] = NamedColor.White, ["bianche"] = NamedColor.White,
        ["grigio"] = NamedColor.Gray, ["grigia"] = NamedColor.Gray, ["grigi"] = NamedColor.Gray, ["grigie"] = NamedColor.Gray,
        ["nero"] = NamedColor.Black, ["nera"] = NamedColor.Black, ["neri"] = NamedColor.Black, ["nere"] = NamedColor.Black,
    };

    /// <summary>Il colore di una parola italiana, o null.</summary>
    public static NamedColor? Named(string word) => Words.TryGetValue(SearchQuery.Fold(word.Trim()), out var color) ? color : null;

    public static int Mask(NamedColor color) => 1 << (int)color;

    /// <summary>I colori presenti, un bit ciascuno.</summary>
    public static int Of(Pixels photo)
    {
        var small = Renderer.Shrink(photo, Side);
        Span<int> counts = stackalloc int[Enum.GetValues<NamedColor>().Length];
        var seen = 0;
        for (var i = 0; i < small.Bgra.Length; i += 4)
        {
            if (small.Bgra[i + 3] < 128) continue;
            seen++;
            counts[(int)Name(small.Bgra[i + 2], small.Bgra[i + 1], small.Bgra[i])]++;
        }
        var mask = 0;
        foreach (var color in Enum.GetValues<NamedColor>())
            if (seen > 0 && counts[(int)color] >= seen * (color >= NamedColor.White ? Neutral : Vivid)) mask |= Mask(color);
        return mask;
    }

    /// <summary>Il nome che una persona darebbe a questo colore. Si ragiona in OKLab, dove le distanze somigliano a quelle percepite.</summary>
    internal static NamedColor Name(byte red, byte green, byte blue)
    {
        var (r, g, b) = (Linear(red), Linear(green), Linear(blue));
        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        var light = 0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s;
        var u = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s;
        var v = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s;
        var chroma = Math.Sqrt(u * u + v * v);
        var hue = (Math.Atan2(v, u) * 180 / Math.PI + 360) % 360;

        // Nel buio e nella luce forte serve più colore perché si noti.
        if (light < 0.2 || chroma < (light < 0.4 ? 0.045 : 0.05)) return light < 0.32 ? NamedColor.Black : light > 0.88 ? NamedColor.White : NamedColor.Gray;
        return hue switch
        {
            < 12 or >= 340 => light > 0.62 ? NamedColor.Pink : NamedColor.Red,
            < 45 => light > 0.74 ? NamedColor.Pink : light < 0.45 && chroma < 0.11 || chroma < 0.09 ? NamedColor.Brown : NamedColor.Red,
            < 78 => light < 0.62 || chroma < 0.1 ? NamedColor.Brown : NamedColor.Orange,
            < 112 => chroma < 0.09 ? NamedColor.Brown : light < 0.6 ? (hue < 95 ? NamedColor.Brown : NamedColor.Green) : NamedColor.Yellow,
            < 175 => NamedColor.Green,
            < 245 => light < 0.5 ? NamedColor.Blue : NamedColor.Azure,
            < 290 => light > 0.72 ? NamedColor.Azure : NamedColor.Blue,
            < 325 => NamedColor.Purple,
            _ => light > 0.6 ? NamedColor.Pink : NamedColor.Purple,
        };
    }

    private static double Linear(byte value)
    {
        var c = value / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }
}

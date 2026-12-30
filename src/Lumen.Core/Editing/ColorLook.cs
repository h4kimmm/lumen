using System.Numerics;

namespace Lumen.Core.Editing;

/// <summary>
/// Come cambia ogni colore. Il risultato dipende solo dal colore di partenza, quindi si calcola una volta
/// per una griglia di 33 x 33 x 33 colori e si interpola: tutte le regolazioni insieme costano quanto una.
/// </summary>
public sealed class ColorLook
{
    private const int Side = 33;
    private readonly Vector4[] _table = new Vector4[Side * Side * Side];

    private ColorLook(PhotoEdit edit)
    {
        Parallel.For(0, Side, r =>
        {
            for (var g = 0; g < Side; g++)
                for (var b = 0; b < Side; b++)
                {
                    var color = Compute(new Rgb(r, g, b) / (Side - 1), edit);
                    _table[(r * Side + g) * Side + b] = new((float)color.B * 255, (float)color.G * 255, (float)color.R * 255, 0);
                }
        });
    }

    /// <summary>Null se i colori restano com'erano.</summary>
    public static ColorLook? For(PhotoEdit edit) => edit.ChangesColor ? new(edit) : null;

    internal void Apply(ReadOnlySpan<byte> from, Span<byte> to)
    {
        const float scale = (Side - 1) / 255f;
        var table = _table;
        for (var i = 0; i + 3 < from.Length; i += 4)
        {
            float b = from[i] * scale, g = from[i + 1] * scale, r = from[i + 2] * scale;
            int b0 = Math.Min((int)b, Side - 2), g0 = Math.Min((int)g, Side - 2), r0 = Math.Min((int)r, Side - 2);
            b -= b0; g -= g0; r -= r0;
            var at = (r0 * Side + g0) * Side + b0;
            const int up = Side, far = Side * Side;
            var near = Vector4.Lerp(Vector4.Lerp(table[at], table[at + 1], b), Vector4.Lerp(table[at + up], table[at + up + 1], b), g);
            at += far;
            var color = Vector4.Lerp(near, Vector4.Lerp(Vector4.Lerp(table[at], table[at + 1], b), Vector4.Lerp(table[at + up], table[at + up + 1], b), g), r);
            to[i] = (byte)(color.X + 0.5f);
            to[i + 1] = (byte)(color.Y + 0.5f);
            to[i + 2] = (byte)(color.Z + 0.5f);
            to[i + 3] = from[i + 3];
        }
    }

    private readonly record struct Rgb(double R, double G, double B)
    {
        public static Rgb operator *(Rgb c, double k) => new(c.R * k, c.G * k, c.B * k);
        public static Rgb operator /(Rgb c, double k) => new(c.R / k, c.G / k, c.B / k);
        public Rgb Each(Func<double, double> f) => new(f(R), f(G), f(B));
        public double Luma => 0.2126 * R + 0.7152 * G + 0.0722 * B;
        public Rgb Toward(Rgb other, double t) => new(R + (other.R - R) * t, G + (other.G - G) * t, B + (other.B - B) * t);
    }

    private static Rgb Compute(Rgb color, PhotoEdit e)
    {
        color = Adjust(color, e);
        if (e.Filter == PhotoFilterLook.None || e.Strength == 0) return color;
        return color.Toward(Filtered(color, e.Filter), e.Strength / 100.0);
    }

    private static Rgb Adjust(Rgb c, PhotoEdit e)
    {
        if (e.Exposure != 0 || e.Temperature != 0 || e.Tint != 0)
        {
            // Esposizione e bianco si regolano sulla luce, non sui valori già compressi per lo schermo.
            var (t, v) = (e.Temperature / 100.0, e.Tint / 100.0);
            var gain = new Rgb(Math.Pow(2, 0.42 * t + 0.14 * v), Math.Pow(2, -0.28 * v), Math.Pow(2, -0.6 * t + 0.14 * v));
            gain /= gain.Luma;
            var light = Math.Pow(2, e.Exposure / 50.0);
            c = new Rgb(Gamma(Linear(c.R) * gain.R * light), Gamma(Linear(c.G) * gain.G * light), Gamma(Linear(c.B) * gain.B * light));
        }
        if (e.Shadows != 0 || e.Highlights != 0)
        {
            var luma = c.Luma;
            var within = Math.Min(luma, 1);
            var (s, h) = (e.Shadows / 100.0, e.Highlights / 100.0);
            var wanted = within + s * (s > 0 ? 1.5 : 0.9) * within * (1 - within) * (1 - within)
                + h * (h > 0 ? 0.9 : 1.2) * within * within * (1 - within) + Math.Min(0, h) * 0.08 * within * within * within;
            // Ciò che l'esposizione ha bruciato torna in parte abbassando le alte luci.
            wanted += Math.Max(0, luma - 1) * (1 + Math.Min(0, h) * 0.8);
            if (luma > 0) c *= wanted / luma;
        }
        c = c.Each(x => Math.Clamp(x, 0, 1));
        if (e.Brightness != 0)
        {
            var k = Math.Pow(2, e.Brightness / 100.0);
            c = c.Each(x => x * k / (1 + x * (k - 1)));
        }
        if (e.Contrast != 0)
        {
            var k = e.Contrast / 100.0;
            c = c.Each(x => k > 0 ? x + (Curve(x) - x) * k * 0.85 : 0.5 + (x - 0.5) * (1 + 0.55 * k));
        }
        if (e.Saturation != 0) c = Saturate(c, 1 + e.Saturation / 100.0);
        return c;
    }

    private static Rgb Saturate(Rgb c, double k)
    {
        var luma = c.Luma;
        // I colori già pieni salgono meno degli altri: i rossi non diventano macchie piatte.
        var (max, min) = (Math.Max(c.R, Math.Max(c.G, c.B)), Math.Min(c.R, Math.Min(c.G, c.B)));
        if (k > 1 && max > 0) k = 1 + (k - 1) * (1 - 0.65 * (max - min) / max);
        return new Rgb(luma, luma, luma).Toward(c, k).Each(x => Math.Clamp(x, 0, 1));
    }

    private static Rgb Grey(double value) => new(value, value, value);

    private static Rgb Filtered(Rgb c, PhotoFilterLook filter) => filter switch
    {
        PhotoFilterLook.Vivid => Adjust(c, new(Contrast: 18, Saturation: 50, Shadows: 8)),
        PhotoFilterLook.Warm => Adjust(c, new(Temperature: 38, Brightness: 6, Saturation: 6)),
        PhotoFilterLook.Cool => Adjust(c, new(Temperature: -38, Brightness: 4, Saturation: -8)),
        PhotoFilterLook.Soft => Adjust(c, new(Contrast: -28, Shadows: 26, Brightness: 8, Saturation: -14)),
        PhotoFilterLook.Intense => Adjust(c, new(Contrast: 55, Shadows: -14, Saturation: -6)),
        PhotoFilterLook.Film => Film(Adjust(c, new(Contrast: 14, Saturation: -22))),
        PhotoFilterLook.Mono => Grey(c.Luma),
        // Il rosso pesa di più, come con un filtro arancione davanti all'obiettivo: cieli scuri, pelle chiara.
        PhotoFilterLook.Silver => Adjust(Grey(Math.Clamp(0.42 * c.R + 0.5 * c.G + 0.08 * c.B, 0, 1)), new(Contrast: 48)),
        _ => c,
    };

    /// <summary>Neri sollevati, ombre verso il verde azzurro, luci verso il giallo.</summary>
    private static Rgb Film(Rgb c)
    {
        var luma = c.Luma;
        var (dark, light) = ((1 - luma) * (1 - luma), luma * luma);
        return new Rgb(
            0.055 + c.R * 0.915 + light * 0.02 - dark * 0.012,
            0.06 + c.G * 0.9 + light * 0.008 + dark * 0.004,
            0.07 + c.B * 0.85 - light * 0.015 + dark * 0.012).Each(x => Math.Clamp(x, 0, 1));
    }

    private static double Curve(double x) => x < 0.5 ? 2 * x * x : 1 - 2 * (1 - x) * (1 - x);
    private static double Linear(double x) => x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
    private static double Gamma(double x) => x <= 0.0031308 ? x * 12.92 : 1.055 * Math.Pow(x, 1 / 2.4) - 0.055;
}

using Lumen.Core.Editing;

namespace Lumen.Core.Imaging;

/// <summary>
/// Porta una foto sviluppata dal RAW sui toni e sui colori dell'anteprima della fotocamera, così la foto non cambia
/// aspetto quando si ingrandisce, si ritocca o si esporta.
/// </summary>
internal static class RawTones
{
    private const int Longest = 360, Steps = 96;

    /// <summary>Il lato lungo a cui serve l'anteprima per il confronto.</summary>
    public static int Side(int width, int height) => Math.Min(Longest, Math.Max(width, height));

    /// <param name="like">L'anteprima ridotta, o null per tenere i colori dello sviluppo.</param>
    public static Pixels Apply(ReadOnlySpan<ushort> image, int width, int height, int channels, Pixels? like)
    {
        var curves = new byte[channels][];
        var gray = false;
        if (like is null)
        {
            var plain = new byte[65536];
            for (var i = 0; i < plain.Length; i++) plain[i] = (byte)((i + 128) / 257);
            Array.Fill(curves, plain);
        }
        else
        {
            for (var c = 0; c < channels; c++) curves[c] = Curve(Averages(image, width, height, channels, c, like.Width, like.Height), Channel(like, c));
            gray = IsGray(like);
        }

        var result = new Pixels(width, height);
        var to = result.Bgra;
        for (int i = 0, o = 0; o < to.Length; i += channels, o += 4)
        {
            byte r = curves[0][image[i]], g = r, b = r;
            if (channels == 3) (g, b) = (curves[1][image[i + 1]], curves[2][image[i + 2]]);
            // Scattata in bianco e nero: il RAW conserva i colori, ma la foto che si è vista no.
            if (gray) r = g = b = (byte)((r * 54 + g * 183 + b * 19) >> 8);
            (to[o], to[o + 1], to[o + 2], to[o + 3]) = (b, g, r, 255);
        }
        return result;
    }

    /// <summary>La curva che dà allo sviluppo la stessa distribuzione di toni dell'anteprima.</summary>
    private static byte[] Curve(ushort[] from, byte[] to)
    {
        Array.Sort(from);
        Array.Sort(to);
        var curve = new byte[65536];
        double x0 = 0, y0 = 0;
        var at = 0;
        for (var step = 0; step <= Steps + 1; step++)
        {
            double x = 65535, y = 255;
            if (step <= Steps)
            {
                // La media attorno a ogni passo: un singolo punto lascerebbe gradini nei toni.
                var middle = (int)((long)step * (from.Length - 1) / Steps);
                int first = Math.Max(0, middle - from.Length / Steps / 2), last = Math.Min(from.Length - 1, middle + from.Length / Steps / 2);
                double sumX = 0, sumY = 0;
                for (var i = first; i <= last; i++) (sumX, sumY) = (sumX + from[i], sumY + to[i]);
                (x, y) = (sumX / (last - first + 1), sumY / (last - first + 1));
            }
            if (x <= x0) { y0 = Math.Max(y0, y); continue; }
            for (; at <= x && at < curve.Length; at++) curve[at] = (byte)Math.Clamp(Math.Round(y0 + (y - y0) * (at - x0) / (x - x0)), 0, 255);
            (x0, y0) = (x, y);
        }
        for (; at < curve.Length; at++) curve[at] = 255;
        return curve;
    }

    /// <summary>La media di ogni riquadro, su una griglia grande quanto l'anteprima.</summary>
    private static ushort[] Averages(ReadOnlySpan<ushort> image, int width, int height, int channels, int channel, int columns, int rows)
    {
        var result = new ushort[columns * rows];
        for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
            {
                int top = (int)((long)row * height / rows), bottom = Math.Max(top + 1, (int)((long)(row + 1) * height / rows));
                int left = (int)((long)column * width / columns), right = Math.Max(left + 1, (int)((long)(column + 1) * width / columns));
                long sum = 0;
                for (var y = top; y < bottom; y++)
                    for (var x = left; x < right; x++) sum += image[(y * width + x) * channels + channel];
                result[row * columns + column] = (ushort)(sum / ((bottom - top) * (right - left)));
            }
        return result;
    }

    private static byte[] Channel(Pixels photo, int channel)
    {
        var result = new byte[photo.Width * photo.Height];
        for (var i = 0; i < result.Length; i++) result[i] = photo.Bgra[i * 4 + 2 - channel];
        return result;
    }

    private static bool IsGray(Pixels photo)
    {
        for (var i = 0; i < photo.Bgra.Length; i += 4)
            if (Math.Abs(photo.Bgra[i] - photo.Bgra[i + 2]) > 6 || Math.Abs(photo.Bgra[i] - photo.Bgra[i + 1]) > 6) return false;
        return true;
    }
}

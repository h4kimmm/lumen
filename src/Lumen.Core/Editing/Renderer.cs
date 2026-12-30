namespace Lumen.Core.Editing;

/// <summary>Applica i ritocchi ai pixel. Editor, visualizzatore, anteprime ed esportazione passano tutti da qui.</summary>
public static class Renderer
{
    /// <summary>La foto finita: raddrizzata, ritagliata, colorata e girata.</summary>
    public static Pixels Render(Pixels source, PhotoEdit? edit, int rotation = 0, CancellationToken ct = default)
    {
        if (edit is not null)
        {
            source = Frame(source, edit.Straighten, edit.Frame, ct);
            source = Recolor(source, ColorLook.For(edit), ct: ct);
        }
        return Turn(source, rotation);
    }

    /// <summary>Raddrizza e ritaglia.</summary>
    public static Pixels Frame(Pixels source, double straighten, CropRect crop, CancellationToken ct = default)
    {
        if (straighten == 0 && crop == CropRect.Full) return source;
        var edit = new PhotoEdit(Straighten: straighten, Crop: crop);
        var (width, height) = edit.OutputSize(source.Width, source.Height);
        var result = new Pixels(width, height);
        if (straighten == 0)
        {
            var left = Math.Clamp((int)Math.Round(crop.X * source.Width), 0, source.Width - width);
            var top = Math.Clamp((int)Math.Round(crop.Y * source.Height), 0, source.Height - height);
            for (var y = 0; y < height; y++)
                source.Bgra.AsSpan(((top + y) * source.Width + left) * 4, width * 4).CopyTo(result.Bgra.AsSpan(y * width * 4));
            return result;
        }

        var zoom = edit.Zoom(source.Width, source.Height);
        var (sin, cos) = Math.SinCos(straighten * Math.PI / 180);
        Parallel.For(0, height, new ParallelOptions { CancellationToken = ct }, y =>
        {
            var py = (crop.Y + (y + 0.5) / height * crop.Height - 0.5) * source.Height / zoom;
            var row = result.Bgra.AsSpan(y * width * 4, width * 4);
            for (var x = 0; x < width; x++)
            {
                var px = (crop.X + (x + 0.5) / width * crop.Width - 0.5) * source.Width / zoom;
                Sample(source, px * cos + py * sin + source.Width / 2.0 - 0.5, -px * sin + py * cos + source.Height / 2.0 - 0.5, row.Slice(x * 4, 4));
            }
        });
        return result;
    }

    /// <summary>Interpolazione cubica di Catmull-Rom: quella lineare ammorbidirebbe tutta la foto raddrizzata.</summary>
    private static void Sample(Pixels source, double x, double y, Span<byte> to)
    {
        var (x0, y0) = ((int)Math.Floor(x), (int)Math.Floor(y));
        Span<float> wx = stackalloc float[4], wy = stackalloc float[4], sum = stackalloc float[4];
        Weights((float)(x - x0), wx);
        Weights((float)(y - y0), wy);
        sum.Clear();
        var data = source.Bgra;
        for (var j = 0; j < 4; j++)
        {
            var row = Math.Clamp(y0 - 1 + j, 0, source.Height - 1) * source.Width;
            for (var i = 0; i < 4; i++)
            {
                var weight = wx[i] * wy[j];
                var at = (row + Math.Clamp(x0 - 1 + i, 0, source.Width - 1)) * 4;
                sum[0] += data[at] * weight;
                sum[1] += data[at + 1] * weight;
                sum[2] += data[at + 2] * weight;
                sum[3] += data[at + 3] * weight;
            }
        }
        for (var c = 0; c < 4; c++) to[c] = (byte)Math.Clamp(sum[c] + 0.5f, 0, 255);

        static void Weights(float t, Span<float> w)
        {
            w[0] = ((-0.5f * t + 1) * t - 0.5f) * t;
            w[1] = (1.5f * t - 2.5f) * t * t + 1;
            w[2] = ((-1.5f * t + 2) * t + 0.5f) * t;
            w[3] = (0.5f * t - 0.5f) * t * t;
        }
    }

    /// <param name="into">Dove scrivere, per non creare un'immagine nuova a ogni movimento di un cursore.</param>
    public static Pixels Recolor(Pixels source, ColorLook? look, Pixels? into = null, CancellationToken ct = default)
    {
        if (look is null)
        {
            if (into is null) return source;
            source.Bgra.CopyTo(into.Bgra, 0);
            return into;
        }
        var result = into ?? new Pixels(source.Width, source.Height);
        var stride = source.Width * 4;
        Parallel.For(0, source.Height, new ParallelOptions { CancellationToken = ct }, y =>
            look.Apply(source.Bgra.AsSpan(y * stride, stride), result.Bgra.AsSpan(y * stride, stride)));
        return result;
    }

    /// <summary>Una copia piccola, facendo la media dei pixel che si uniscono.</summary>
    public static Pixels Shrink(Pixels source, int maxSide)
    {
        var scale = (double)maxSide / Math.Max(source.Width, source.Height);
        if (scale >= 1) return source;
        var result = new Pixels(Math.Max(1, (int)Math.Round(source.Width * scale)), Math.Max(1, (int)Math.Round(source.Height * scale)));
        Parallel.For(0, result.Height, y =>
        {
            var (top, bottom) = Span(y, result.Height, source.Height);
            Span<int> sum = stackalloc int[4];
            for (var x = 0; x < result.Width; x++)
            {
                var (left, right) = Span(x, result.Width, source.Width);
                sum.Clear();
                for (var j = top; j < bottom; j++)
                    for (var i = left; i < right; i++)
                        for (var c = 0; c < 4; c++) sum[c] += source.Bgra[(j * source.Width + i) * 4 + c];
                var count = (bottom - top) * (right - left);
                for (var c = 0; c < 4; c++) result.Bgra[(y * result.Width + x) * 4 + c] = (byte)((sum[c] + count / 2) / count);
            }
        });
        return result;

        static (int, int) Span(int at, int of, int total)
        {
            var from = (int)((long)at * total / of);
            return (from, Math.Max(from + 1, (int)((long)(at + 1) * total / of)));
        }
    }

    /// <summary>Quarti di giro in senso orario.</summary>
    public static Pixels Turn(Pixels source, int degrees)
    {
        degrees = (degrees % 360 + 360) % 360;
        if (degrees == 0) return source;
        var (w, h) = (source.Width, source.Height);
        var result = degrees == 180 ? new Pixels(w, h) : new Pixels(h, w);
        Parallel.For(0, h, y =>
        {
            var from = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(source.Bgra.AsSpan(y * w * 4, w * 4));
            var to = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(result.Bgra.AsSpan());
            for (var x = 0; x < w; x++)
                to[degrees switch { 90 => x * h + h - 1 - y, 180 => (h - 1 - y) * w + w - 1 - x, _ => (w - 1 - x) * h + y }] = from[x];
        });
        return result;
    }
}

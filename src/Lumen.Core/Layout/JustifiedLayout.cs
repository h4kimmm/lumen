using Lumen.Core.Data;

namespace Lumen.Core.Layout;

public enum BlockKind { Month, Day, Row }

/// <summary>Una fascia orizzontale della galleria: intestazione oppure riga di foto.</summary>
/// <param name="First">Indice della prima foto.</param>
/// <param name="Count">Foto della riga, o foto del giorno per un'intestazione.</param>
public sealed record GalleryBlock(BlockKind Kind, double Top, double Height, DateOnly Date, int First, int Count);

public sealed record GalleryLayout(IReadOnlyList<GalleryBlock> Blocks, double[] CellX, double[] CellWidth, double TotalHeight)
{
    public static readonly GalleryLayout Empty = new([], [], [], 0);

    /// <summary>I blocchi che toccano la fascia indicata, trovati con ricerca binaria.</summary>
    public Range Visible(double top, double bottom)
    {
        var start = FirstWhere(b => b.Top + b.Height > top);
        var end = FirstWhere(b => b.Top >= bottom);
        return start..Math.Max(start, end);
    }

    private int FirstWhere(Func<GalleryBlock, bool> condition)
    {
        int low = 0, high = Blocks.Count;
        while (low < high)
        {
            var mid = (low + high) / 2;
            if (condition(Blocks[mid])) high = mid; else low = mid + 1;
        }
        return low;
    }
}

/// <summary>Righe a larghezza piena che rispettano le proporzioni di ogni foto, divise per mese e giorno.</summary>
public static class JustifiedLayout
{
    public const double MonthHeight = 60, DayHeight = 32, DayGap = 26;
    // Panorami e strisce estreme vengono ritagliati nell'anteprima, altrimenti renderebbero illeggibile la riga.
    private const double MinRatio = 0.4, MaxRatio = 3.2, UnknownRatio = 4.0 / 3;

    /// <param name="photos">Ordinate dalla più recente.</param>
    public static GalleryLayout Build(IReadOnlyList<PhotoItem> photos, double width, double targetHeight, double gap)
    {
        if (photos.Count == 0 || width <= 0) return GalleryLayout.Empty;
        var blocks = new List<GalleryBlock>();
        var x = new double[photos.Count];
        var w = new double[photos.Count];
        double y = 0;
        var index = 0;
        (int, int) month = default;

        while (index < photos.Count)
        {
            var day = DateOnly.FromDateTime(photos[index].TakenAt);
            var end = index;
            while (end < photos.Count && DateOnly.FromDateTime(photos[end].TakenAt) == day) end++;

            if (month != (day.Year, day.Month))
            {
                month = (day.Year, day.Month);
                Add(BlockKind.Month, MonthHeight, day, index, 0);
            }
            Add(BlockKind.Day, DayHeight, day, index, end - index);
            while (index < end) index = Row(index, end, day);
            y += DayGap - gap;
        }
        return new GalleryLayout(blocks, x, w, y);

        void Add(BlockKind kind, double height, DateOnly date, int first, int count)
        {
            blocks.Add(new GalleryBlock(kind, y, height, date, first, count));
            y += height;
        }

        int Row(int first, int end, DateOnly day)
        {
            double sum = 0, height = double.PositiveInfinity;
            var last = first;
            while (last < end && height > targetHeight)
            {
                var ratio = Ratio(photos[last]);
                var next = (width - gap * (last - first)) / (sum + ratio);
                // Meglio una riga un po' più alta che una troppo bassa, se è più vicina all'altezza voluta.
                if (last > first && targetHeight - next > height - targetHeight) break;
                sum += ratio;
                height = next;
                last++;
            }
            var full = last < end || height <= targetHeight * 1.25;
            if (!full) height = targetHeight;

            double left = 0;
            for (var i = first; i < last; i++)
            {
                x[i] = left;
                w[i] = full && i == last - 1 ? width - left : Ratio(photos[i]) * height;
                left += w[i] + gap;
            }
            Add(BlockKind.Row, height, day, first, last - first);
            y += gap;
            return last;
        }
    }

    private static double Ratio(PhotoItem p) =>
        p.Width > 0 && p.Height > 0 ? Math.Clamp((double)p.Width / p.Height, MinRatio, MaxRatio) : UnknownRatio;
}

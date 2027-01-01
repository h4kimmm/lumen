using Lumen.Core.Data;

namespace Lumen.Core.Layout;

public enum BlockKind { Month, Day, Row }

/// <summary>Una fascia della galleria: intestazione di mese, di giorno, oppure riga di foto.</summary>
/// <param name="X">Più giorni piccoli stanno sulla stessa riga: ognuno ha la sua intestazione, alla stessa altezza.</param>
/// <param name="First">Indice della prima foto.</param>
/// <param name="Count">Foto della riga, o foto del giorno per un'intestazione.</param>
public sealed record GalleryBlock(BlockKind Kind, double Top, double Height, DateOnly Date, int First, int Count, double X = 0, double Width = 0);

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

    /// <summary>L'intestazione del mese che copre la posizione indicata e, se c'è, quella del mese dopo.</summary>
    public (GalleryBlock? Current, GalleryBlock? Next) MonthAt(double offset)
    {
        var after = FirstWhere(b => b.Top > offset);
        GalleryBlock? current = null, next = null;
        for (var i = after - 1; i >= 0 && current is null; i--) if (Blocks[i].Kind == BlockKind.Month) current = Blocks[i];
        for (var i = after; i < Blocks.Count && next is null; i++) if (Blocks[i].Kind == BlockKind.Month) next = Blocks[i];
        return (current, next);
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

/// <summary>
/// Righe che rispettano le proporzioni di ogni foto, divise per mese e giorno. I giorni con poche foto
/// si affiancano sulla stessa riga, altrimenti la galleria sarebbe quasi tutta vuota.
/// </summary>
public static class JustifiedLayout
{
    public const double MonthHeight = 60, DayHeight = 32, BandGap = 26, DaySpacing = 24;
    /// <summary>Altezza delle intestazioni con il testo ingrandito da Windows, che ingrandisce meno le scritte già grandi.</summary>
    public static double MonthHeightAt(double textScale) => MonthHeight + 20 * (textScale - 1);
    public static double DayHeightAt(double textScale) => DayHeight + 18 * (textScale - 1);

    // Sotto questa larghezza "Mercoledì 30, 12 foto" non si legge più.
    public const double MinDayWidth = 180;
    // Panorami e strisce estreme vengono ritagliati nell'anteprima, altrimenti renderebbero illeggibile la riga.
    private const double MinRatio = 0.4, MaxRatio = 3.2, UnknownRatio = 4.0 / 3;
    private const double MinScale = 0.85, MaxScale = 1.25;

    private readonly record struct Day(DateOnly Date, int First, int Count, double Ratios);

    /// <param name="grouped">Falso quando l'ordine non è per data: le righe si susseguono senza intestazioni.</param>
    public static GalleryLayout Build(IReadOnlyList<PhotoItem> photos, double width, double targetHeight, double gap, bool grouped = true, double textScale = 1)
    {
        if (photos.Count == 0 || width <= 0) return GalleryLayout.Empty;
        var blocks = new List<GalleryBlock>();
        var x = new double[photos.Count];
        var w = new double[photos.Count];
        double y = 0, monthHeight = MonthHeightAt(textScale), dayHeight = DayHeightAt(textScale), minDayWidth = MinDayWidth * textScale;

        if (!grouped)
        {
            for (var i = 0; i < photos.Count;) i = Row(i, photos.Count, default);
            return new GalleryLayout(blocks, x, w, y);
        }

        var days = Days(photos);
        for (var d = 0; d < days.Count;)
        {
            var day = days[d];
            if (d == 0 || !SameMonth(days[d - 1].Date, day.Date)) Add(BlockKind.Month, monthHeight, day.Date, day.First, 0, 0, width);

            var together = 1;
            while (d + together < days.Count && SameMonth(day.Date, days[d + together].Date) && BandWidth(d, together + 1, MinScale) <= width) together++;

            if (together == 1 && BandWidth(d, 1, MinScale) > width)
            {
                Add(BlockKind.Day, dayHeight, day.Date, day.First, day.Count, 0, width);
                for (var i = day.First; i < day.First + day.Count;) i = Row(i, day.First + day.Count, day.Date);
                y -= gap;
            }
            else Band(d, together);
            y += BandGap;
            d += together;
        }
        return new GalleryLayout(blocks, x, w, y);

        void Add(BlockKind kind, double height, DateOnly date, int first, int count, double left, double span)
        {
            blocks.Add(new GalleryBlock(kind, y, height, date, first, count, left, span));
            y += height;
        }

        double PhotosWidth(Day day, double scale) => day.Ratios * targetHeight * scale + gap * (day.Count - 1);

        double BandWidth(int from, int count, double scale)
        {
            var total = DaySpacing * (count - 1);
            for (var i = from; i < from + count; i++) total += Math.Max(minDayWidth, PhotosWidth(days[i], scale));
            return total;
        }

        // Uno o più giorni interi sulla stessa riga.
        void Band(int from, int count)
        {
            // La riga arriva al bordo solo se basta un ritocco dell'altezza: una foto sola non va ingigantita.
            double scale = 1;
            if (BandWidth(from, count, MaxScale) >= width)
            {
                double low = MinScale, high = MaxScale;
                for (var i = 0; i < 40; i++)
                {
                    scale = (low + high) / 2;
                    if (BandWidth(from, count, scale) > width) high = scale; else low = scale;
                }
                scale = low;
            }
            double left = 0;
            var top = y;
            for (var i = from; i < from + count; i++)
            {
                var day = days[i];
                var span = Math.Max(minDayWidth, PhotosWidth(day, scale));
                y = top;
                Add(BlockKind.Day, dayHeight, day.Date, day.First, day.Count, left, span);
                var at = left;
                for (var p = day.First; p < day.First + day.Count; p++)
                {
                    x[p] = at;
                    w[p] = Ratio(photos[p]) * targetHeight * scale;
                    at += w[p] + gap;
                }
                left += span + DaySpacing;
            }
            var last = days[from + count - 1];
            Add(BlockKind.Row, targetHeight * scale, days[from].Date, days[from].First, last.First + last.Count - days[from].First, 0, width);
        }

        // Una riga di un giorno che ne occupa più di una.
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
            var full = last < end || height <= targetHeight * MaxScale;
            if (!full) height = targetHeight;

            double left = 0;
            for (var i = first; i < last; i++)
            {
                x[i] = left;
                w[i] = full && i == last - 1 ? width - left : Ratio(photos[i]) * height;
                left += w[i] + gap;
            }
            Add(BlockKind.Row, height, day, first, last - first, 0, width);
            y += gap;
            return last;
        }
    }

    private static List<Day> Days(IReadOnlyList<PhotoItem> photos)
    {
        var days = new List<Day>();
        for (var i = 0; i < photos.Count;)
        {
            var first = i;
            var date = DateOnly.FromDateTime(photos[i].TakenAt);
            double ratios = 0;
            for (; i < photos.Count && DateOnly.FromDateTime(photos[i].TakenAt) == date; i++) ratios += Ratio(photos[i]);
            days.Add(new Day(date, first, i - first, ratios));
        }
        return days;
    }

    private static bool SameMonth(DateOnly a, DateOnly b) => a.Year == b.Year && a.Month == b.Month;

    private static double Ratio(PhotoItem p) =>
        p.Width > 0 && p.Height > 0 ? Math.Clamp((double)p.Width / p.Height, MinRatio, MaxRatio) : UnknownRatio;
}

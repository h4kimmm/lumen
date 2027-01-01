using Lumen.Core.Data;

namespace Lumen.Core.Layout;

/// <summary>La vista a elenco: una foto per riga, divise per mese quando l'ordine è per data.</summary>
public static class ListLayout
{
    public const double RowHeight = 56;

    public static GalleryLayout Build(IReadOnlyList<PhotoItem> photos, double width, bool grouped, double textScale = 1)
    {
        if (photos.Count == 0 || width <= 0) return GalleryLayout.Empty;
        var blocks = new List<GalleryBlock>();
        double y = 0, monthHeight = JustifiedLayout.MonthHeightAt(textScale);
        for (var i = 0; i < photos.Count; i++)
        {
            var date = DateOnly.FromDateTime(photos[i].TakenAt);
            if (grouped && (i == 0 || !SameMonth(photos[i - 1].TakenAt, photos[i].TakenAt)))
            {
                if (i > 0) y += JustifiedLayout.BandGap;
                var end = i;
                while (end < photos.Count && SameMonth(photos[end].TakenAt, photos[i].TakenAt)) end++;
                blocks.Add(new GalleryBlock(BlockKind.Month, y, monthHeight, date, i, end - i, 0, width));
                y += monthHeight;
            }
            blocks.Add(new GalleryBlock(BlockKind.Row, y, RowHeight, date, i, 1, 0, width));
            y += RowHeight;
        }
        var widths = new double[photos.Count];
        Array.Fill(widths, width);
        return new GalleryLayout(blocks, new double[photos.Count], widths, y);
    }

    private static bool SameMonth(DateTime a, DateTime b) => a.Year == b.Year && a.Month == b.Month;
}

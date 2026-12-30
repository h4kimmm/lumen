namespace Lumen.Core.Layout;

/// <param name="Weight">Da 0 a 1: quanto è lungo il tratto. Usa la radice, così un mese enorme non schiaccia gli altri.</param>
/// <param name="Top">Posizione del mese nella galleria.</param>
public sealed record TimelineMonth(int Year, int Month, int Count, double Weight, double Top);

public static class TimelineScale
{
    public static IReadOnlyList<TimelineMonth> Build(GalleryLayout layout)
    {
        var months = new List<(int Year, int Month, int Count, double Top)>();
        foreach (var block in layout.Blocks)
        {
            if (block.Kind == BlockKind.Month) months.Add((block.Date.Year, block.Date.Month, block.Count, block.Top));
            else if (block.Kind == BlockKind.Day) months[^1] = months[^1] with { Count = months[^1].Count + block.Count };
        }
        var max = months.Count == 0 ? 1 : months.Max(m => m.Count);
        return [.. months.Select(m => new TimelineMonth(m.Year, m.Month, m.Count, Math.Sqrt((double)m.Count / max), m.Top))];
    }

    /// <summary>Il mese che occupa la parte alta della finestra.</summary>
    public static int IndexAt(IReadOnlyList<TimelineMonth> months, double offset)
    {
        var index = 0;
        for (var i = 0; i < months.Count && months[i].Top <= offset + 1; i++) index = i;
        return index;
    }
}

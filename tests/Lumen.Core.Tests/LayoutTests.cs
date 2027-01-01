using System.Diagnostics;
using Lumen.Core.Data;
using Lumen.Core.Layout;

namespace Lumen.Core.Tests;

public class LayoutTests
{
    /// <summary>Controlla le regole valide per qualunque galleria e restituisce quanta parte è coperta da foto.</summary>
    private static double Check(IReadOnlyList<PhotoItem> photos, GalleryLayout layout, double width)
    {
        double y = 0, bottom = 0, covered = 0;
        var next = 0;
        foreach (var block in layout.Blocks)
        {
            Assert.True(block.Top >= y - 0.001 && block.Top + block.Height >= bottom - 0.001, "blocchi fuori ordine");
            (y, bottom) = (block.Top, block.Top + block.Height);
            Assert.InRange(block.X + block.Width, 0, width + 0.001);
            if (block.Kind == BlockKind.Day)
            {
                // Ogni intestazione sta sopra la prima foto del suo giorno e porta la data giusta.
                Assert.Equal(block.X, layout.CellX[block.First], 3);
                Assert.Equal(block.Date, DateOnly.FromDateTime(photos[block.First].TakenAt));
            }
            if (block.Kind != BlockKind.Row) continue;
            Assert.Equal(next, block.First);
            next += block.Count;
            for (var i = block.First; i < next; i++)
            {
                Assert.True(layout.CellWidth[i] > 0);
                Assert.True(layout.CellX[i] + layout.CellWidth[i] <= width + 0.001);
                if (i > block.First) Assert.True(layout.CellX[i] >= layout.CellX[i - 1] + layout.CellWidth[i - 1], "foto sovrapposte");
                covered += layout.CellWidth[i] * block.Height;
            }
        }
        Assert.Equal(photos.Count, next);
        Assert.True(layout.TotalHeight >= bottom);
        return covered / (width * layout.TotalHeight);
    }

    [Theory, InlineData(1, 0.55), InlineData(2, 0.6), InlineData(3, 0.55), InlineData(5, 0.6)]
    public void Days_with_few_photos_share_rows(int perDay, double atLeast)
    {
        var photos = Enumerable.Range(0, 400).Select(i => Sample.Item(i, Sample.Day.AddDays(-(i / perDay)), i % 3 == 0 ? 300 : 400, i % 3 == 0 ? 400 : 300)).ToList();
        var layout = JustifiedLayout.Build(photos, 1104, 230, 4);
        var filled = Check(photos, layout, 1104);
        Assert.True(filled >= atLeast, $"coperto {filled:P0}");
        Assert.Equal((400 + perDay - 1) / perDay, layout.Blocks.Count(b => b.Kind == BlockKind.Day));
    }

    [Fact]
    public void Headers_of_days_on_the_same_row_never_overlap()
    {
        var photos = Enumerable.Range(0, 200).Select(i => Sample.Item(i, Sample.Day.AddDays(-i), 300, 900)).ToList();
        var layout = JustifiedLayout.Build(photos, 1104, 230, 4);
        Check(photos, layout, 1104);
        foreach (var row in layout.Blocks.Where(b => b.Kind == BlockKind.Day).GroupBy(b => b.Top))
        {
            Assert.All(row, h => Assert.True(h.Width >= JustifiedLayout.MinDayWidth));
            var ordered = row.ToList();
            for (var i = 1; i < ordered.Count; i++) Assert.True(ordered[i].X >= ordered[i - 1].X + ordered[i - 1].Width);
        }
    }

    [Fact]
    public void Month_at_follows_the_scroll()
    {
        var layout = JustifiedLayout.Build(Photos(400, 3), 900, 200, 4);
        var months = layout.Blocks.Where(b => b.Kind == BlockKind.Month).ToList();
        Assert.Equal((months[0], months[1]), layout.MonthAt(0));
        Assert.Equal((months[0], months[1]), layout.MonthAt(months[1].Top - 1));
        Assert.Equal((months[1], months[2]), layout.MonthAt(months[1].Top));
        Assert.Equal((months[^1], null), layout.MonthAt(layout.TotalHeight));
        Assert.Equal((null, null), GalleryLayout.Empty.MonthAt(0));
    }

    private static List<PhotoItem> Photos(int count, int perDay = 9)
    {
        var random = new Random(5);
        (int, int)[] sizes = [(4000, 3000), (3000, 4000), (4000, 2250), (1000, 1000), (0, 0), (12000, 1500), (500, 9000)];
        return [.. Enumerable.Range(0, count).Select(i =>
        {
            var (w, h) = sizes[random.Next(sizes.Length)];
            return Sample.Item(i, Sample.Day.AddDays(-(i / perDay)), w, h);
        })];
    }

    [Theory, InlineData(1104), InlineData(420), InlineData(2400.5)]
    public void Rows_fill_the_width_and_cover_every_photo_once(double width)
    {
        foreach (var perDay in new[] { 1, 4, 9, 60 })
        {
            var photos = Photos(500, perDay);
            var layout = JustifiedLayout.Build(photos, width, 220, 4);
            Check(photos, layout, width);
            Assert.All(layout.Blocks.Where(b => b.Kind == BlockKind.Row), b => Assert.True(b.Height <= 220 * 2.6, $"riga alta {b.Height}"));
        }
    }

    [Fact]
    public void Single_photo_is_not_stretched()
    {
        var layout = JustifiedLayout.Build([Sample.Item(1, Sample.Day)], 1104, 220, 4);
        Assert.Equal(220, layout.Blocks[^1].Height);
        Assert.Equal(220 * 4 / 3.0, layout.CellWidth[0], 3);
    }

    [Fact]
    public void Headers_follow_months_and_days()
    {
        var layout = JustifiedLayout.Build([Sample.Item(1, Sample.Day), Sample.Item(2, Sample.Day.AddDays(-7)), Sample.Item(3, Sample.Day.AddMonths(-1))], 800, 200, 4);
        Assert.Equal([BlockKind.Month, BlockKind.Day, BlockKind.Day, BlockKind.Row, BlockKind.Month, BlockKind.Day, BlockKind.Row],
            layout.Blocks.Select(b => b.Kind));
    }

    [Fact]
    public void Visible_matches_a_linear_search()
    {
        var layout = JustifiedLayout.Build(Photos(300), 900, 200, 4);
        for (double top = -300; top < layout.TotalHeight + 300; top += 37)
        {
            var expected = layout.Blocks.Where(b => b.Top + b.Height > top && b.Top < top + 600);
            Assert.Equal(expected, layout.Blocks.Take(layout.Visible(top, top + 600)));
        }
    }

    [Fact]
    public void Empty_or_zero_width_is_empty()
    {
        Assert.Empty(JustifiedLayout.Build([], 900, 200, 4).Blocks);
        Assert.Empty(JustifiedLayout.Build(Photos(3), 0, 200, 4).Blocks);
    }

    [Fact]
    public void Fifty_thousand_photos_are_laid_out_quickly()
    {
        var photos = Photos(50_000);
        JustifiedLayout.Build(photos, 1104, 220, 4);
        // Il migliore di più giri: su una macchina condivisa uno solo può capitare in un momento di carico.
        var best = Enumerable.Range(1105, 8).Min(width =>
        {
            var watch = Stopwatch.StartNew();
            JustifiedLayout.Build(photos, width, 220, 4);
            return watch.ElapsedMilliseconds;
        });
        Assert.True(best < 100, $"{best} ms");
    }

    [Fact]
    public void Timeline_counts_months_and_finds_the_current_one()
    {
        var layout = JustifiedLayout.Build(Photos(400), 900, 200, 4);
        var months = TimelineScale.Build(layout);
        Assert.Equal(400, months.Sum(m => m.Count));
        Assert.Equal(1, months.Max(m => m.Weight));
        Assert.Equal(0, TimelineScale.IndexAt(months, 0));
        Assert.Equal(1, TimelineScale.IndexAt(months, months[1].Top));
        Assert.Equal(0, TimelineScale.IndexAt(months, months[1].Top - 5));
        Assert.Empty(TimelineScale.Build(GalleryLayout.Empty));
    }

    [Fact]
    public void List_gives_each_photo_a_row_under_its_month()
    {
        PhotoItem[] photos = [Sample.Item(1, new(2026, 8, 22)), Sample.Item(2, new(2026, 8, 1)), Sample.Item(3, new(2026, 7, 9))];
        var layout = ListLayout.Build(photos, 600, grouped: true);
        Assert.Equal([BlockKind.Month, BlockKind.Row, BlockKind.Row, BlockKind.Month, BlockKind.Row], layout.Blocks.Select(b => b.Kind));
        Assert.Equal([2, 1], TimelineScale.Build(layout).Select(m => m.Count));
        Assert.Equal(layout.Blocks[^1].Top + ListLayout.RowHeight, layout.TotalHeight);
        Assert.All(ListLayout.Build(photos, 600, grouped: false).Blocks, b => Assert.Equal(BlockKind.Row, b.Kind));
    }

    [Fact]
    public void Without_groups_the_grid_has_only_photo_rows()
    {
        var photos = Enumerable.Range(1, 30).Select(i => Sample.Item(i, Sample.Day.AddDays(-i * 20))).ToList();
        var layout = JustifiedLayout.Build(photos, 1104, 230, 4, grouped: false);
        Assert.All(layout.Blocks, b => Assert.Equal(BlockKind.Row, b.Kind));
        Assert.Equal(30, layout.Blocks.Sum(b => b.Count));
        Assert.Empty(TimelineScale.Build(layout));
    }

    [Fact]
    public void Larger_text_gets_taller_headings_and_wider_days()
    {
        var photos = new[] { Sample.Item(1, Sample.Day), Sample.Item(2, Sample.Day.AddDays(-1)) };
        var layout = JustifiedLayout.Build(photos, 1104, 130, 4, textScale: 2);
        Assert.Equal(JustifiedLayout.MonthHeightAt(2), layout.Blocks.First(b => b.Kind == BlockKind.Month).Height);
        Assert.All(layout.Blocks.Where(b => b.Kind == BlockKind.Day), b =>
        {
            Assert.Equal(50, b.Height);
            Assert.True(b.Width >= JustifiedLayout.MinDayWidth * 2);
        });
        Assert.Equal(80, ListLayout.Build(photos, 600, grouped: true, textScale: 2).Blocks[0].Height);
    }
}

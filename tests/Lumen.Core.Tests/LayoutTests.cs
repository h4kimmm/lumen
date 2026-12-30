using System.Diagnostics;
using Lumen.Core.Data;
using Lumen.Core.Layout;

namespace Lumen.Core.Tests;

public class LayoutTests
{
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
        var layout = JustifiedLayout.Build(Photos(500), width, 220, 4);
        var next = 0;
        var y = 0.0;
        foreach (var block in layout.Blocks)
        {
            Assert.True(block.Top >= y - 0.001);
            y = block.Top + block.Height;
            if (block.Kind != BlockKind.Row) continue;
            Assert.Equal(next, block.First);
            next += block.Count;
            var last = next - 1;
            var right = layout.CellX[last] + layout.CellWidth[last];
            Assert.True(right <= width + 0.001);
            Assert.True(Math.Abs(right - width) < 0.001 || Math.Abs(block.Height - 220) < 0.001);
            Assert.All(Enumerable.Range(block.First, block.Count), i => Assert.True(layout.CellWidth[i] > 0));
            Assert.True(block.Height <= 220 * 2.6, $"riga alta {block.Height}");
        }
        Assert.Equal(500, next);
        Assert.True(layout.TotalHeight >= y);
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
        Assert.Equal([BlockKind.Month, BlockKind.Day, BlockKind.Row, BlockKind.Day, BlockKind.Row, BlockKind.Month, BlockKind.Day, BlockKind.Row],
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
        var watch = Stopwatch.StartNew();
        JustifiedLayout.Build(photos, 1105, 220, 4);
        Assert.True(watch.ElapsedMilliseconds < 100, $"{watch.ElapsedMilliseconds} ms");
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
}

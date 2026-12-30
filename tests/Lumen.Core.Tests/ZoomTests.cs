using Lumen.Core.Layout;

namespace Lumen.Core.Tests;

public sealed class ZoomTests
{
    private static readonly ZoomMath Large = new(4000, 3000, 1000, 600);

    [Fact]
    public void Large_photo_fits_and_small_photo_is_not_enlarged()
    {
        Assert.Equal(new(0.2, 100, 0), Large.Fit());
        Assert.Equal(new(1, 450, 250), new ZoomMath(100, 100, 1000, 600).Fit());
        Assert.Equal(1, new ZoomMath(0, 0, 1000, 600).FitZoom);
    }

    [Fact]
    public void Point_under_the_pointer_stays_still()
    {
        var before = Large.ZoomAt(Large.Fit(), 0.6, 500, 300);
        var after = Large.ZoomAt(before, 1.5, 420, 250);
        Assert.Equal((420 - before.X) / before.Zoom, (420 - after.X) / after.Zoom, 6);
        Assert.Equal((250 - before.Y) / before.Zoom, (250 - after.Y) / after.Zoom, 6);
    }

    [Fact]
    public void Moving_never_shows_empty_borders()
    {
        var close = Large.ZoomAt(Large.Fit(), 1, 0, 0);
        Assert.Equal((0, 0), (Large.Move(close, 9999, 9999).X, Large.Move(close, 9999, 9999).Y));
        Assert.Equal((-3000, -2400), (Large.Move(close, -9999, -9999).X, Large.Move(close, -9999, -9999).Y));
        Assert.Equal(Large.Fit(), Large.Move(Large.Fit(), 50, 50));
    }

    [Fact]
    public void Zoom_has_limits_and_double_click_goes_back_to_the_whole_photo()
    {
        Assert.Equal(8, Large.ZoomAt(Large.Fit(), 100, 0, 0).Zoom);
        Assert.Equal(Large.Fit(), Large.ZoomAt(Large.Fit(), 0.01, 0, 0));
        var real = Large.Toggle(Large.Fit(), 500, 300);
        Assert.Equal(1, real.Zoom);
        Assert.Equal(Large.Fit(), Large.Toggle(real, 10, 10));
    }

    [Fact]
    public void Slider_goes_from_the_whole_photo_to_the_largest_zoom_and_back()
    {
        var math = new ZoomMath(4000, 3000, 1000, 750);
        Assert.Equal(0.25, math.ZoomFor(0), 6);
        Assert.Equal(8, math.ZoomFor(1), 6);
        Assert.Equal(0.4, math.PartOf(new(math.ZoomFor(0.4), 0, 0)), 6);
    }

    [Fact]
    public void Two_photos_of_different_size_show_the_same_part()
    {
        var small = new ZoomMath(2000, 1500, 1000, 600);
        var state = Large.ZoomAt(Large.Fit(), 1, 700, 200);
        Assert.Equal(state.X, Large.From(Large.Look(state)).X, 6);
        var other = small.From(Large.Look(state));
        Assert.Equal(Large.Look(state).X, small.Look(other).X, 6);
        Assert.Equal(Large.Look(state).Scale, small.Look(other).Scale, 6);
        Assert.Equal(small.Fit(), small.From(Large.Look(Large.Fit())));
    }
}

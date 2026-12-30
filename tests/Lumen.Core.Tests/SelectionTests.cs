using Lumen.Core.Data;
using Lumen.Core.Layout;

namespace Lumen.Core.Tests;

public class SelectionTests
{
    private static readonly PhotoItem[] Photos = [.. Enumerable.Range(1, 6).Select(i => new PhotoItem(i, 1, $"{i}.jpg", null, default, 4, 3, false, false))];
    private readonly Selection _selection = new();

    private long[] Chosen => [.. Photos.Select(p => p.Id).Where(_selection.Contains)];

    [Fact]
    public void Extending_starts_from_the_same_photo_in_both_directions()
    {
        _selection.Only(3);
        _selection.Extend(4, Photos);
        Assert.Equal([3, 4, 5], Chosen);
        _selection.Extend(0, Photos);
        Assert.Equal([1, 2, 3], Chosen);
        Assert.Equal(1, _selection.Current);
    }

    [Fact]
    public void Extending_with_nothing_chosen_takes_only_that_photo()
    {
        _selection.Extend(2, Photos);
        Assert.Equal([3], Chosen);
    }

    [Fact]
    public void Toggling_adds_and_removes_and_the_current_photo_is_always_a_chosen_one()
    {
        _selection.Only(2);
        _selection.Toggle(5);
        Assert.Equal([2, 5], Chosen);
        Assert.Equal(5, _selection.Current);
        _selection.Toggle(5);
        Assert.Equal([2], Chosen);
        Assert.Equal(2, _selection.Current);
        _selection.Toggle(2);
        Assert.Equal((0, null), (_selection.Count, _selection.Current));
    }

    [Fact]
    public void Photos_no_longer_shown_are_dropped()
    {
        _selection.All(Photos);
        Assert.Equal(6, _selection.Count);
        _selection.Keep(Photos[3..]);
        Assert.Equal([4, 5, 6], Chosen);
        Assert.Equal(4, _selection.Current);
        _selection.Keep([]);
        Assert.Null(_selection.Current);
    }
}

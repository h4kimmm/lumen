using Lumen.Core.Thumbnails;

namespace Lumen.Core.Tests;

public sealed class ThumbnailStoreTests : IDisposable
{
    private sealed class Decoder : IImageDecoder
    {
        public int Calls;
        public TaskCompletionSource Release = new();
        public Exception? Error;
        public bool Cancelled;

        public async Task WriteThumbnailAsync(string source, string target, int maxSide, Lumen.Core.Editing.PhotoEdit? edit, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            await File.WriteAllTextAsync(target, "metà", CancellationToken.None);
            try { await Release.Task.WaitAsync(ct); } catch (OperationCanceledException) { Cancelled = true; throw; }
            if (Error is not null) throw Error;
            await File.WriteAllTextAsync(target, "completa", CancellationToken.None);
        }
    }

    private readonly TempDirectory _dir = new();
    private readonly Decoder _decoder = new();
    private readonly ThumbnailStore _store;
    public ThumbnailStoreTests() => _store = new ThumbnailStore(_dir.Path, _decoder);
    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task Concurrent_requests_decode_once_and_never_expose_a_partial_file()
    {
        var requests = Enumerable.Range(0, 20).Select(_ => _store.GetAsync("abcd", "x")).ToList();
        while (_decoder.Calls == 0) await Task.Delay(5);
        Assert.False(File.Exists(_store.PathFor("abcd")));
        _decoder.Release.SetResult();
        Assert.All(await Task.WhenAll(requests), p => Assert.Equal("completa", File.ReadAllText(p!)));
        await _store.GetAsync("abcd", "x");
        Assert.Equal(1, _decoder.Calls);
        Assert.Single(Directory.GetFiles(_dir.Path, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Undecodable_photo_returns_null_until_retried()
    {
        _decoder.Error = new InvalidOperationException(); _decoder.Release.SetResult();
        Assert.Null(await _store.GetAsync("abcd", "x"));
        Assert.Null(await _store.GetAsync("abcd", "x"));
        Assert.Equal(1, _decoder.Calls);
        _decoder.Error = null; _store.RetryFailed();
        Assert.NotNull(await _store.GetAsync("abcd", "x"));
    }

    [Fact]
    public async Task Busy_file_is_retried_next_time()
    {
        _decoder.Error = new IOException(); _decoder.Release.SetResult();
        Assert.Null(await _store.GetAsync("abcd", "x"));
        _decoder.Error = null;
        Assert.NotNull(await _store.GetAsync("abcd", "x"));
    }

    [Fact]
    public async Task Work_stops_only_when_nobody_waits_and_can_restart()
    {
        using var first = new CancellationTokenSource(); using var second = new CancellationTokenSource();
        var a = _store.GetAsync("abcd", "x", null, first.Token); var b = _store.GetAsync("abcd", "x", null, second.Token);
        while (_decoder.Calls == 0) await Task.Delay(5);
        first.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => a);
        await Task.Delay(50);
        Assert.False(_decoder.Cancelled);
        second.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => b);
        _decoder.Release.SetResult();
        Assert.NotNull(await _store.GetAsync("abcd", "x"));
    }
}

using System.Collections.Concurrent;
using Lumen.Core.Data;
using Lumen.Core.Scanning;
using Lumen.Core.Thumbnails;
using Microsoft.UI.Dispatching;

namespace Lumen.App.Services;

/// <summary>Ciò che la barra laterale mostra, letto in una volta sola.</summary>
public sealed record SidebarData(LibraryCounts Counts, IReadOnlyList<Album> Albums, IReadOnlyList<FolderNode> Folders,
    IReadOnlyList<LibraryFolder> Roots, IReadOnlySet<long> Offline);

/// <summary>Tiene la libreria allineata al disco e avvisa l'interfaccia. Gli eventi arrivano sul thread della finestra.</summary>
public sealed class LibraryService : IDisposable
{
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(2), Refresh = TimeSpan.FromSeconds(1);

    private readonly LibraryDatabase _db;
    private readonly DispatcherQueue _ui;
    private readonly ConcurrentDictionary<long, FileSystemWatcher> _watchers = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly SemaphoreSlim _scanRequested = new(0, 1);
    private readonly Task _loop;
    private long _lastRefresh;

    public event Action? Changed;

    public ThumbnailStore Thumbnails { get; } = new(AppPaths.Thumbnails, new WicImageDecoder(), Math.Clamp(Environment.ProcessorCount / 2, 2, 6));
    public bool IsScanning { get; private set; }
    public IReadOnlySet<long> OfflineFolders { get; private set; } = new HashSet<long>();

    public LibraryService(DispatcherQueue ui)
    {
        _ui = ui;
        _db = LibraryDatabase.Open(AppPaths.Database);
        _loop = Task.Run(LoopAsync);
        RequestScan();
    }

    public IReadOnlyList<LibraryFolder> Folders() => _db.Folders();
    public Task<IReadOnlyList<PhotoItem>> LoadAsync(PhotoFilter filter) => Task.Run(() => _db.Photos(filter));
    public Task<SidebarData> LoadSidebarAsync() => Task.Run(() =>
    {
        var roots = _db.Folders();
        return new SidebarData(_db.Counts(DateTime.UtcNow.AddDays(-Destination.RecentDays)), _db.Albums(), FolderTree.Build(roots, _db.Places()), roots, OfflineFolders);
    });

    public IReadOnlyList<Album> Albums() => _db.Albums();
    public long CreateAlbum(string name) => _db.CreateAlbum(name);
    public void RenameAlbum(long id, string name) => _db.RenameAlbum(id, name);
    public void DeleteAlbum(long id) => _db.DeleteAlbum(id);
    public void AddToAlbum(long album, IEnumerable<long> photos) => _db.AddToAlbum(album, photos);
    public void RemoveFromAlbum(long album, IEnumerable<long> photos) => _db.RemoveFromAlbum(album, photos);
    public void SetFavorite(long id, bool favorite) => _db.SetFavorite(id, favorite);

    public void Rotate(IEnumerable<long> photos) => _db.Rotate(photos);

    public FolderAddStatus AddFolder(string path)
    {
        var status = _db.AddFolder(path).Status;
        RequestScan();
        return status;
    }

    public void RemoveFolder(long id)
    {
        _db.RemoveFolder(id);
        RequestScan();
    }

    public void RequestScan()
    {
        try { _scanRequested.Release(); } catch (SemaphoreFullException) { }
    }

    private async Task LoopAsync()
    {
        try
        {
            _db.Backup(AppPaths.Backups, DateOnly.FromDateTime(DateTime.Now));
        }
        catch (Exception e) { Log.Write(e); }

        while (!_closing.IsCancellationRequested)
        {
            try
            {
                // Il controllo ogni minuto si accorge di un disco ricollegato, che Windows non segnala qui.
                var requested = await _scanRequested.WaitAsync(TimeSpan.FromMinutes(1), _closing.Token);
                if (!requested && !OfflineChanged()) continue;
                IsScanning = true;
                Notify();
                Watch();
                var result = new LibraryScanner(new DiskFileSource()).Scan(_db.Folders(), _db.KnownFiles(), changes =>
                {
                    _db.Apply(changes);
                    if (Environment.TickCount64 - _lastRefresh > Refresh.TotalMilliseconds) Notify();
                }, _closing.Token);
                OfflineFolders = result.OfflineFolders.Select(f => f.Id).ToHashSet();
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e)
            {
                Log.Write(e);
            }
            IsScanning = false;
            Notify();
        }
    }

    private bool OfflineChanged() => _db.Folders().Any(f => Directory.Exists(f.Path) == OfflineFolders.Contains(f.Id));

    private void Notify()
    {
        _lastRefresh = Environment.TickCount64;
        _ui.TryEnqueue(() => Changed?.Invoke());
    }

    private void Watch()
    {
        var folders = _db.Folders();
        foreach (var (id, watcher) in _watchers)
            if (folders.All(f => f.Id != id) || !Directory.Exists(watcher.Path))
                if (_watchers.TryRemove(id, out var old)) old.Dispose();

        foreach (var folder in folders.Where(f => !_watchers.ContainsKey(f.Id) && Directory.Exists(f.Path)))
        {
            try
            {
                var watcher = new FileSystemWatcher(folder.Path)
                {
                    IncludeSubdirectories = true,
                    InternalBufferSize = 64 * 1024,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.Attributes,
                };
                watcher.Created += (_, _) => ScanSoon();
                watcher.Deleted += (_, _) => ScanSoon();
                watcher.Renamed += (_, _) => ScanSoon();
                watcher.Changed += (_, e) => { if (PhotoFormats.IsSupported(e.FullPath)) ScanSoon(); };
                watcher.Error += (_, _) => ScanSoon();
                watcher.EnableRaisingEvents = true;
                _watchers[folder.Id] = watcher;
            }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
            {
                Log.Write(e);
            }
        }
    }

    private int _pending;

    // Una copia di mille foto genera migliaia di avvisi: si aspetta che il disco si calmi un momento.
    private async void ScanSoon()
    {
        var mine = Interlocked.Increment(ref _pending);
        await Task.Delay(Settle).ConfigureAwait(false);
        if (mine == Volatile.Read(ref _pending) && !_closing.IsCancellationRequested) RequestScan();
    }

    public void Dispose()
    {
        _closing.Cancel();
        try { _loop.Wait(TimeSpan.FromSeconds(3)); } catch (AggregateException) { }
        foreach (var watcher in _watchers.Values) watcher.Dispose();
        _db.Dispose();
    }
}

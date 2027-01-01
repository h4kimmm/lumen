using Lumen.Core.Importing;
using Lumen.Core.Scanning;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Media.Import;
using Windows.Storage;

namespace Lumen.App.Services;

/// <summary>Da dove si importano le foto: una scheda, un telefono o una cartella.</summary>
public abstract class ImportSource : IDisposable
{
    public abstract string Name { get; }
    public abstract Task<IReadOnlyList<ImportItem>> ListAsync(LibraryService library, IProgress<int> progress, CancellationToken ct);
    public abstract Task<BitmapImage?> PictureAsync(ImportItem item, LibraryService library, CancellationToken ct);
    public abstract Task<ImportOutcome> ImportAsync(IReadOnlyList<ImportItem> items, Func<ImportItem, string> directoryOf, bool move, IProgress<int> progress, CancellationToken ct);
    public virtual void Dispose() { }

    /// <summary>Le schede e i telefoni collegati adesso.</summary>
    public static async Task<IReadOnlyList<ImportSource>> FindAsync()
    {
        var found = await Task.Run(() => DriveInfo.GetDrives().Where(IsCard).Select(d => (ImportSource)new FolderSource(d.RootDirectory.FullName, Label(d))).ToList());
        try
        {
            // Le schede hanno già una lettera di unità: da qui servono telefoni e fotocamere collegati col cavo.
            foreach (var source in await PhotoImportManager.FindAllSourcesAsync())
                if (!source.IsMassStorage) found.Add(new DeviceSource(source));
        }
        catch (Exception e) { Log.Write(e); }
        return found;
    }

    private static bool IsCard(DriveInfo drive)
    {
        try { return drive.IsReady && (drive.DriveType == DriveType.Removable || (drive.DriveType == DriveType.Fixed && Directory.Exists(Path.Combine(drive.Name, "DCIM")))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string Label(DriveInfo drive)
    {
        var letter = drive.Name.TrimEnd('\\');
        try { return drive.VolumeLabel is { Length: > 0 } label ? $"{label} ({letter})" : Texts.Format("CardName", letter); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Texts.Format("CardName", letter); }
    }
}

public sealed class FolderSource(string root, string name) : ImportSource
{
    public override string Name => name;

    public override Task<IReadOnlyList<ImportItem>> ListAsync(LibraryService library, IProgress<int> progress, CancellationToken ct) => Task.Run(() =>
    {
        // Le fotocamere e i telefoni tengono le foto in DCIM: il resto della scheda non serve.
        var photos = Path.Combine(root, "DCIM");
        return PhotoImporter.List(new DiskFileSource(), Directory.Exists(photos) ? photos : root, library.Data.Present().Fingerprints, progress, ct);
    }, ct);

    public override async Task<BitmapImage?> PictureAsync(ImportItem item, LibraryService library, CancellationToken ct) =>
        await library.Thumbnails.GetAsync(item.Fingerprint!, item.Key, null, ct) is { } path
            ? new BitmapImage(new Uri(path)) { DecodePixelType = DecodePixelType.Logical, DecodePixelHeight = 150 }
            : null;

    public override Task<ImportOutcome> ImportAsync(IReadOnlyList<ImportItem> items, Func<ImportItem, string> directoryOf, bool move, IProgress<int> progress, CancellationToken ct) =>
        Task.Run(() => PhotoImporter.Import(items, directoryOf, move, progress, ct));
}

/// <summary>Un telefono o una fotocamera col cavo: i file non hanno un percorso, li consegna Windows.</summary>
public sealed class DeviceSource(PhotoImportSource source) : ImportSource
{
    private readonly Dictionary<string, PhotoImportItem> _items = new();
    private PhotoImportSession? _session;
    private PhotoImportFindItemsResult? _found;

    public override string Name => source.DisplayName;

    public override async Task<IReadOnlyList<ImportItem>> ListAsync(LibraryService library, IProgress<int> progress, CancellationToken ct)
    {
        _items.Clear();
        _session?.Dispose();
        _session = source.CreateImportSession();
        _found = await _session.FindItemsAsync(PhotoImportContentTypeFilter.ImagesAndVideos, PhotoImportItemSelectionMode.SelectNone).AsTask(ct, new Progress<uint>(n => progress.Report((int)n)));
        if (!_found.HasSucceeded) throw new IOException($"{Name} non risponde.");
        var known = await Task.Run(() => library.Data.Present().Files, ct);
        var list = new List<ImportItem>();
        foreach (var item in _found.FoundItems)
        {
            // Il nome può arrivare senza estensione: il percorso, quando c'è, la contiene.
            var name = PhotoFormats.IsSupported(item.Name) ? item.Name : Path.GetFileName(item.Path ?? "");
            if (!PhotoFormats.IsSupported(name)) continue;
            var key = $"{item.ItemKey}|{item.Path}|{name}";
            if (!_items.TryAdd(key, item)) continue;
            list.Add(new ImportItem(key, name, (long)item.SizeInBytes, item.Date.LocalDateTime, null, known.Contains((name.ToUpperInvariant(), (long)item.SizeInBytes))));
        }
        return list.OrderByDescending(i => i.TakenAt).ToList();
    }

    public override async Task<BitmapImage?> PictureAsync(ImportItem item, LibraryService library, CancellationToken ct)
    {
        if (_items[item.Key].Thumbnail is not { } reference) return null;
        using var stream = await reference.OpenReadAsync().AsTask(ct);
        var picture = new BitmapImage { DecodePixelType = DecodePixelType.Logical, DecodePixelHeight = 150 };
        await picture.SetSourceAsync(stream);
        return picture;
    }

    public override async Task<ImportOutcome> ImportAsync(IReadOnlyList<ImportItem> items, Func<ImportItem, string> directoryOf, bool move, IProgress<int> progress, CancellationToken ct)
    {
        // Windows consegna le foto in una cartella provvisoria sullo stesso disco, da cui vanno al loro posto con copia verificata.
        var staging = Path.Combine(directoryOf(items[0]), $".lumen-{Guid.NewGuid():N}");
        // Nascosta, così la libreria non la scandisce mentre si riempie.
        Directory.CreateDirectory(staging).Attributes |= System.IO.FileAttributes.Hidden;
        try
        {
            var chosen = items.Select(i => i.Key).ToHashSet();
            foreach (var (key, item) in _items) item.IsSelected = chosen.Contains(key);
            _session!.DestinationFolder = await StorageFolder.GetFolderFromPathAsync(staging);
            _session.AppendSessionDateToDestinationFolder = false;
            _session.SubfolderCreationMode = PhotoImportSubfolderCreationMode.DoNotCreateSubfolders;
            var result = await _found!.ImportItemsAsync().AsTask(ct, new Progress<PhotoImportProgress>(p => progress.Report((int)p.ItemsImported)));

            var arrived = new List<(ImportItem Item, ImportItem File)>();
            foreach (var item in items)
                if (_items[item.Key].ImportedFileNames is { } names && names.Select(n => Path.Combine(staging, n))
                    // Con una Live Photo arriva anche il suo video: il file chiesto è quello della misura giusta.
                    .FirstOrDefault(f => PhotoFormats.IsSupported(f) && File.Exists(f) && new FileInfo(f).Length == item.Size) is { } file)
                    arrived.Add((item, item with { Key = file }));
            var outcome = await Task.Run(() => PhotoImporter.Import(arrived.Select(a => a.File), directoryOf, move: true, null, ct));
            var failed = items.Count - outcome.Imported;
            if (!move) return outcome with { Kept = 0, Failed = failed };

            // Windows toglie dal telefono tutto ciò che ha consegnato, senza eccezioni: se manca qualcosa, o se con le foto
            // sono arrivati file collegati che non erano nell'elenco, gli originali restano dove sono.
            var complete = result.HasSucceeded && failed == 0 && result.TotalCount == (uint)items.Count;
            var removed = complete && (await result.DeleteImportedItemsFromSourceAsync().AsTask(CancellationToken.None)) is { HasSucceeded: true };
            return outcome with { Kept = removed ? 0 : outcome.Imported, Failed = failed };
        }
        finally
        {
            try { Directory.Delete(staging, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); }
        }
    }

    public override void Dispose() => _session?.Dispose();
}

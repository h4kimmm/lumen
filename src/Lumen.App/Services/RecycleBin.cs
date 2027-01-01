using System.Runtime.InteropServices;
using System.Security.Principal;
using Lumen.Core.Data;
using Lumen.Core.Scanning;

namespace Lumen.App.Services;

/// <summary>
/// L'unico punto di LUMEN che toglie file originali. Li manda nel Cestino di Windows; da lì si possono rimettere
/// al loro posto o eliminare per sempre, ma solo quelli messi nel Cestino da LUMEN.
/// </summary>
public static class RecycleBin
{
    private const uint Delete = 3;
    // Con "undo" i file vanno nel Cestino; dove il Cestino non c'è (chiavette, rete) Windows avvisa prima di eliminarli per sempre.
    private const ushort AllowUndo = 0x40, NoConfirmation = 0x10, WarnIfPermanent = 0x4000;

    /// <summary>Restituisce i file che ci sono ancora: annullati da chi usa LUMEN, bloccati o protetti.</summary>
    public static Task<IReadOnlyList<string>> SendAsync(IReadOnlyList<string> paths, nint window)
    {
        var done = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        // La shell vuole un thread STA, e la finestra non deve bloccarsi durante lo spostamento.
        var thread = new Thread(() =>
        {
            try
            {
                var operation = new Operation
                {
                    Window = window, Function = Delete, From = string.Join('\0', paths) + "\0\0",
                    Flags = AllowUndo | NoConfirmation | WarnIfPermanent,
                };
                var result = SHFileOperation(ref operation);
                if (result != 0) Log.Write(new IOException($"Il Cestino ha risposto 0x{result:X}."));
                done.SetResult(paths.Where(File.Exists).ToList());
            }
            catch (Exception e) { done.SetException(e); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    /// <summary>Tra i file eliminati da LUMEN, quelli che sono ancora nel Cestino.</summary>
    public static IReadOnlyList<BinItem> Find(IReadOnlyList<DeletedFile> deleted)
    {
        if (deleted.Count == 0 || WindowsIdentity.GetCurrent().User?.Value is not { } user) return [];
        var found = new Dictionary<string, RecycledFile>(StringComparer.OrdinalIgnoreCase);
        var everything = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true };
        foreach (var drive in deleted.Select(d => Path.GetPathRoot(d.FullPath)!).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var bin = Path.Combine(drive, "$Recycle.Bin", user);
            if (!Directory.Exists(bin)) continue;
            foreach (var info in Directory.EnumerateFiles(bin, "$I*", everything))
            {
                try
                {
                    // Dello stesso percorso conta l'eliminazione più recente.
                    if (RecycledFile.Parse(info, File.ReadAllBytes(info)) is { } file && File.Exists(file.ContentPath)
                        && (!found.TryGetValue(file.OriginalPath, out var other) || other.DeletedAt < file.DeletedAt)) found[file.OriginalPath] = file;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); }
            }
        }
        var items = deleted.Where(d => found.ContainsKey(d.FullPath)).DistinctBy(d => d.FullPath, StringComparer.OrdinalIgnoreCase)
            .Select(d => new BinItem(d, found[d.FullPath])).OrderByDescending(b => b.Place.DeletedAt).ToList();
        // La parte in movimento di una Live Photo segue la sua foto: nel Cestino si vede un elemento solo.
        var motions = items.Where(i => i.File.MotionOf is { } photo && items.Any(p => p.File.Id == photo)).ToLookup(i => i.File.MotionOf!.Value);
        return items.Except(motions.SelectMany(m => m)).Select(i => i with { Motion = motions[i.File.Id].FirstOrDefault() }).ToList();
    }

    /// <summary>Rimette il file dov'era. False se al suo posto ce n'è già un altro o il disco lo impedisce.</summary>
    public static bool Restore(BinItem item) => Try(() =>
    {
        Directory.CreateDirectory(Path.GetDirectoryName(item.Place.OriginalPath)!);
        File.Move(item.Place.ContentPath, item.Place.OriginalPath, overwrite: false);
        File.Delete(item.Place.InfoPath);
    }, () => !File.Exists(item.Place.ContentPath));

    public static bool DeleteForever(BinItem item) => Try(() =>
    {
        File.Delete(item.Place.ContentPath);
        File.Delete(item.Place.InfoPath);
    }, () => !File.Exists(item.Place.ContentPath));

    private static bool Try(Action action, Func<bool> done)
    {
        try { action(); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); return done(); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Operation
    {
        public nint Window;
        public uint Function;
        public string From;
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public nint Mappings;
        public string? Title;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperation(ref Operation operation);
}

/// <summary>Una foto eliminata da LUMEN e ancora recuperabile.</summary>
/// <param name="Motion">La parte in movimento, per una Live Photo.</param>
public sealed record BinItem(DeletedFile File, RecycledFile Place, BinItem? Motion = null);

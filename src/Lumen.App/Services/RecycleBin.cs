using System.Runtime.InteropServices;

namespace Lumen.App.Services;

/// <summary>L'unico punto di LUMEN che toglie file originali, e lo fa solo verso il Cestino di Windows.</summary>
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
                done.SetResult([.. paths.Where(File.Exists)]);
            }
            catch (Exception e) { done.SetException(e); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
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

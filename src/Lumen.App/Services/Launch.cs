using System.Runtime.InteropServices;
using Lumen.Core.Scanning;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Activation;

namespace Lumen.App.Services;

/// <summary>Quale foto è stato chiesto di aprire a LUMEN.</summary>
public static class Launch
{
    public static string? File(AppActivationArguments activation) =>
        activation.Data is ILaunchActivatedEventArgs { Arguments: { Length: > 0 } line } ? Photo(Split(line)) : null;

    public static string? File(IEnumerable<string> arguments) => Photo(arguments);

    /// <summary>A seconda dei casi Windows mette o no il nome del programma davanti: conta solo la foto.</summary>
    private static string? Photo(IEnumerable<string> arguments) =>
        arguments.LastOrDefault(a => PhotoFormats.IsSupported(a) && Path.IsPathFullyQualified(a) && System.IO.File.Exists(a));

    /// <summary>Le foto della stessa cartella, nell'ordine di Esplora file.</summary>
    public static List<string> Beside(string file)
    {
        try
        {
            var files = Directory.EnumerateFiles(Path.GetDirectoryName(file)!).Where(PhotoFormats.IsSupported).ToList();
            files.Sort(StrCmpLogicalW);
            return files;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new List<string> { file }; }
    }

    private static string[] Split(string line)
    {
        var list = CommandLineToArgvW(line, out var count);
        if (list == 0) return Array.Empty<string>();
        try { return Enumerable.Range(0, count).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(list, i * nint.Size))!).ToArray(); }
        finally { LocalFree(list); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern nint CommandLineToArgvW(string line, out int count);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] private static extern int StrCmpLogicalW(string a, string b);
}

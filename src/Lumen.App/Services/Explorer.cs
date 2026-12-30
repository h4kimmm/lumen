using System.Diagnostics;

namespace Lumen.App.Services;

/// <summary>Apre Esplora file. Non cambia nulla sul disco.</summary>
public static class Explorer
{
    public static void Open(string folder) => Start($"\"{folder}\"");
    public static void Select(string file) => Start($"/select,\"{file}\"");

    private static void Start(string arguments)
    {
        try { using var _ = Process.Start(new ProcessStartInfo("explorer.exe", arguments)); }
        catch (System.ComponentModel.Win32Exception e) { Log.Write(e); }
    }
}

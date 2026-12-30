using System.Text.Json;
using Microsoft.UI.Xaml;

namespace Lumen.App.Services;

/// <summary>Le scelte di chi usa LUMEN. Un file rovinato riporta ai valori iniziali.</summary>
public sealed class Settings
{
    private static string Location => Path.Combine(AppPaths.Root, "impostazioni.json");

    public ElementTheme Theme { get; set; } = ElementTheme.Default;

    public static Settings Load()
    {
        try { return File.Exists(Location) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(Location)) ?? new() : new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { Log.Write(e); return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Root);
            File.WriteAllText(Location + ".tmp", JsonSerializer.Serialize(this));
            File.Move(Location + ".tmp", Location, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); }
    }
}

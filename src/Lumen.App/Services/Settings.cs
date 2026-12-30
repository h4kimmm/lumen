using System.Text.Json;
using Microsoft.UI.Xaml;

namespace Lumen.App.Services;

/// <summary>Le scelte di chi usa LUMEN. Un file rovinato riporta ai valori iniziali.</summary>
public sealed class Settings
{
    private static string Location => Path.Combine(AppPaths.Root, "impostazioni.json");

    public ElementTheme Theme { get; set; } = ElementTheme.Default;

    /// <summary>Grandezza delle foto nella griglia, da 0 a 3.</summary>
    public int PhotoSize { get; set; } = 2;

    public bool List { get; set; }
    public Lumen.Core.Data.PhotoSort Sort { get; set; }

    public Lumen.Core.Exporting.ExportFormat ExportFormat { get; set; }
    public int ExportQuality { get; set; } = 90;
    /// <summary>Lato lungo in pixel, o null per la dimensione originale.</summary>
    public int? ExportSize { get; set; }
    public bool ExportDetails { get; set; } = true;
    public string? ExportFolder { get; set; }

    public bool AnalysisPaused { get; set; }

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

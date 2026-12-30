namespace Lumen.App.Services;

/// <summary>Tutto ciò che LUMEN scrive sta qui, lontano dalle cartelle delle foto.</summary>
public static class AppPaths
{
    // LUMEN_DATA serve alle prove automatiche, per non toccare la libreria vera.
    public static string Root { get; } = Environment.GetEnvironmentVariable("LUMEN_DATA")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lumen");

    public static string Database => Path.Combine(Root, "lumen.db");
    public static string Backups => Path.Combine(Root, "Backup");
    /// <summary>Le copie fatte prima di scrivere in un originale.</summary>
    public static string Originals => Path.Combine(Root, "Originali");
    public static string Thumbnails => Path.Combine(Root, "Anteprime");
    public static string LogFile => Path.Combine(Root, "lumen.log");
}

public static class Log
{
    private static readonly Lock Gate = new();

    public static void Write(Exception exception)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppPaths.Root);
                var file = new FileInfo(AppPaths.LogFile);
                if (file.Exists && file.Length > 1_000_000) file.Delete();
                File.AppendAllText(AppPaths.LogFile, $"{DateTime.Now:s} {exception}\n\n");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

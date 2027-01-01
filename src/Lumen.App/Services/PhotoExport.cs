using Lumen.Core.Editing;
using Lumen.Core.Exporting;
using Lumen.Core.Scanning;

namespace Lumen.App.Services;

/// <param name="Name">Nome del file nuovo, senza estensione.</param>
/// <param name="TakenAt">La data mostrata da LUMEN.</param>
public sealed record ExportItem(string Path, string Name, PhotoEdit? Edit, int Rotation, DateTime TakenAt, Lumen.Core.Writing.FileDetails Changed);

/// <param name="MaxSide">Lato lungo in pixel, o null per la dimensione originale.</param>
public sealed record ExportOptions(ExportFormat Format, int Quality, int? MaxSide, bool Details, string Folder);

/// <param name="Failed">I nomi delle foto che non si sono potute esportare.</param>
public sealed record ExportOutcome(IReadOnlyList<string> Created, IReadOnlyList<string> Failed);

public static class PhotoExport
{
    /// <summary>Crea un file nuovo per ogni foto. Quelle che non si leggono si saltano, le altre proseguono.</summary>
    public static async Task<ExportOutcome> RunAsync(IReadOnlyList<ExportItem> items, ExportOptions options, IProgress<int> progress, CancellationToken ct)
    {
        List<string> created = [], failed = [];
        // Una alla volta: una foto grande occupa già centinaia di MB, e il lavoro su ciascuna usa tutti i processori.
        for (var i = 0; i < items.Count && !ct.IsCancellationRequested; i++)
        {
            var item = items[i];
            try
            {
                var read = await PhotoPixels.ReadAsync(item.Path, (w, h) => PhotoExporter.ScaleFor(w, h, item.Edit, options.MaxSide), ct).ConfigureAwait(false);
                PhotoDetails? details = null;
                if (options.Details)
                {
                    using var original = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    details = DetailsReader.Read(original, item.TakenAt, PhotoFormats.IsRaw(item.Path)).With(item.Changed);
                }
                var image = PhotoExporter.Encode(Renderer.Render(read.Pixels, item.Edit, item.Rotation, ct), options.Format, options.Quality, details);
                ct.ThrowIfCancellationRequested();
                created.Add(PhotoExporter.Save(image, options.Folder, item.Name, options.Format));
            }
            catch (OperationCanceledException) { break; }
            // Un file illeggibile, un disco pieno o una foto troppo grande per il formato riguardano solo questa foto.
            catch (Exception e)
            {
                if (e is not (IOException or UnauthorizedAccessException or NotSupportedException)) Log.Write(e);
                failed.Add(System.IO.Path.GetFileName(item.Path));
            }
            progress.Report(i + 1);
        }
        return new(created, failed);
    }
}

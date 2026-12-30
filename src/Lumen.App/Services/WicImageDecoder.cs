using Lumen.Core.Editing;
using Lumen.Core.Exporting;
using Lumen.Core.Thumbnails;

namespace Lumen.App.Services;

public sealed class WicImageDecoder : IImageDecoder
{
    public async Task WriteThumbnailAsync(string source, string target, int maxSide, PhotoEdit? edit, CancellationToken ct)
    {
        var photo = (await PhotoPixels.ReadAsync(source, (w, h) => PhotoExporter.ScaleFor(w, h, edit, maxSide), ct)).Pixels;
        await File.WriteAllBytesAsync(target, PhotoExporter.Encode(Renderer.Render(photo, edit, ct: ct), ExportFormat.Jpeg, 85, null), ct);
    }
}

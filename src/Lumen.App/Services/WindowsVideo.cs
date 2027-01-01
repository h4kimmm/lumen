using System.Runtime.InteropServices.WindowsRuntime;
using Lumen.Core.Editing;
using Lumen.Core.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace Lumen.App.Services;

/// <summary>Ciò che Windows sa di un video: i dati che l'intestazione non dichiara e un fotogramma per l'anteprima.</summary>
public static class WindowsVideo
{
    private const string Encoded = "System.Media.DateEncoded";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <returns>Null se Windows non conosce questo formato. Da chiamare fuori dal thread della finestra.</returns>
    public static VideoDetails? Details(string path)
    {
        try { return Task.Run(() => DetailsAsync(path)).WaitAsync(Patience).GetAwaiter().GetResult(); }
        // Mancano solo durata e misure: il video entra comunque nella libreria.
        catch (Exception e) { Log.Write(e); return null; }
    }

    private static async Task<VideoDetails> DetailsAsync(string path)
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        var video = await file.Properties.GetVideoPropertiesAsync();
        var more = await file.Properties.RetrievePropertiesAsync(new[] { Encoded });
        var turned = video.Orientation is VideoOrientation.Rotate90 or VideoOrientation.Rotate270;
        var (width, height) = turned ? (video.Height, video.Width) : (video.Width, video.Height);
        return new VideoDetails(more.TryGetValue(Encoded, out var date) && date is DateTimeOffset taken && taken.Year > 1985 ? taken.LocalDateTime : null,
            (int)width, (int)height, video.Duration > TimeSpan.Zero ? video.Duration : null);
    }

    /// <summary>Un fotogramma, lo stesso che mostra Esplora file. Un video senza il suo codec non ne ha.</summary>
    public static async Task<Pixels> FrameAsync(string path, uint side, CancellationToken ct)
    {
        var file = await StorageFile.GetFileFromPathAsync(path).AsTask().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        using var picture = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, side, ThumbnailOptions.ResizeThumbnail).AsTask().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        // Quando non ci riesce Windows dà l'icona del programma che apre i video: non è un'anteprima.
        if (picture is null || picture.Type != ThumbnailType.Image) throw new InvalidDataException("Windows non ha un fotogramma di questo video.");
        var decoder = await BitmapDecoder.CreateAsync(picture).AsTask().ConfigureAwait(false);
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new BitmapTransform(),
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var bgra = data.DetachPixelData();
        for (var i = 3; i < bgra.Length; i += 4) bgra[i] = 255;
        return new Pixels(bgra, (int)decoder.OrientedPixelWidth, (int)decoder.OrientedPixelHeight);
    }
}

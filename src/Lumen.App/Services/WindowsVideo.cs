using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using Lumen.Core.Editing;
using Lumen.Core.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Editing;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;

namespace Lumen.App.Services;

/// <summary>Ciò che Windows sa di un video: i dati che l'intestazione non dichiara e un fotogramma per l'anteprima.</summary>
public static class WindowsVideo
{
    private const string Encoded = "System.Media.DateEncoded";
    // Ogni fotogramma preso dal video apre un lettore intero: tanti insieme rallenterebbero il PC.
    private static readonly SemaphoreSlim OneAtATime = new(1);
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

    /// <summary>Un fotogramma, se possibile lo stesso che mostra Esplora file. Un video senza il suo codec non ne ha.</summary>
    public static async Task<Pixels> FrameAsync(string path, uint side, CancellationToken ct)
    {
        var file = await StorageFile.GetFileFromPathAsync(path).AsTask().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        try { return await ShellFrameAsync(file, side).ConfigureAwait(false); }
        // Chi ha scelto "Mostra sempre le icone, mai le anteprime" in Esplora file non ne riceve: il fotogramma si prende dal video.
        catch (Exception e) when (e is not OperationCanceledException) { ct.ThrowIfCancellationRequested(); }
        await OneAtATime.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var from = Stopwatch.GetTimestamp();
            try { return await OwnFrameAsync(file, side).WaitAsync(Patience, ct).ConfigureAwait(false); }
            catch (TimeoutException e) { throw new InvalidDataException("Windows non riesce a leggere questo video in tempo.", e); }
            finally { Measures.Took($"fotogramma di {Path.GetFileName(path)}", from); }
        }
        finally { OneAtATime.Release(); }
    }

    private static async Task<Pixels> OwnFrameAsync(StorageFile file, uint side)
    {
        var clip = await MediaClip.CreateFromFileAsync(file).AsTask().ConfigureAwait(false);
        var size = clip.GetVideoEncodingProperties();
        var video = new MediaComposition();
        video.Clips.Add(clip);
        // All'inizio molti video sono neri o mossi: si guarda un poco più avanti.
        var when = TimeSpan.FromTicks(Math.Min(clip.OriginalDuration.Ticks / 4, TimeSpan.TicksPerSecond));
        var scale = Math.Min(1, side / (double)Math.Max(size.Width, size.Height));
        using var picture = await video.GetThumbnailAsync(when, (int)Math.Round(size.Width * scale), (int)Math.Round(size.Height * scale), VideoFramePrecision.NearestKeyFrame).AsTask().ConfigureAwait(false);
        return await PixelsAsync(picture).ConfigureAwait(false);
    }

    private static async Task<Pixels> ShellFrameAsync(StorageFile file, uint side)
    {
        using var picture = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, side, ThumbnailOptions.ResizeThumbnail).AsTask().ConfigureAwait(false);
        // Quando non ci riesce Windows dà l'icona del programma che apre i video: non è un'anteprima.
        if (picture is null || picture.Type != ThumbnailType.Image) throw new InvalidDataException("Windows non ha un fotogramma di questo video.");
        return await PixelsAsync(picture).ConfigureAwait(false);
    }

    private static async Task<Pixels> PixelsAsync(IRandomAccessStream picture)
    {
        var decoder = await BitmapDecoder.CreateAsync(picture).AsTask().ConfigureAwait(false);
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new BitmapTransform(),
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask().ConfigureAwait(false);
        var bgra = data.DetachPixelData();
        for (var i = 3; i < bgra.Length; i += 4) bgra[i] = 255;
        return new Pixels(bgra, (int)decoder.OrientedPixelWidth, (int)decoder.OrientedPixelHeight);
    }
}

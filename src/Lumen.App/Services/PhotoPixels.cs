using System.Runtime.InteropServices.WindowsRuntime;
using Lumen.Core.Data;
using Lumen.Core.Editing;
using Lumen.Core.Imaging;
using Lumen.Core.Layout;
using Lumen.Core.Scanning;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;

namespace Lumen.App.Services;

/// <summary>Legge i pixel di una foto: i RAW con LibRaw, i fotogrammi dei video e il resto con i decodificatori di Windows, compresi quelli HEIC quando le estensioni sono installate.</summary>
public static class PhotoPixels
{
    /// <param name="Width">Larghezza della foto intera, anche quando i pixel letti sono meno.</param>
    public sealed record Loaded(Pixels Pixels, int Width, int Height);

    /// <summary>La foto dritta secondo il suo file, nei colori dello schermo. Il file si apre in sola lettura.</summary>
    /// <param name="scaleFor">Date le misure, quanto ridurre la foto già in lettura. Non si ingrandisce mai.</param>
    public static async Task<Loaded> ReadAsync(string path, Func<int, int, double> scaleFor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (PhotoFormats.IsRaw(path)) return await Task.Run(() => ReadRaw(path, scaleFor, ct), ct).ConfigureAwait(false);
        if (PhotoFormats.IsVideo(path))
        {
            // Di un video basta un fotogramma, alla misura delle anteprime: ruotato è già, e per vederlo bene si riproduce.
            var frame = await WindowsVideo.FrameAsync(path, 640, ct).ConfigureAwait(false);
            return new(frame, frame.Width, frame.Height);
        }
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        // Mai passare "ct" a queste due chiamate: GetPixelDataAsync, se annullata mentre finisce, fa cadere tutto il programma
        // (accesso non valido in Windows.Graphics.dll). Si lasciano finire e si scarta il risultato.
        var decoder = await BitmapDecoder.CreateAsync(input.AsRandomAccessStream()).AsTask().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var (fullWidth, fullHeight) = ((int)decoder.OrientedPixelWidth, (int)decoder.OrientedPixelHeight);
        var scale = Math.Min(1, scaleFor(fullWidth, fullHeight));
        // Le misure ridotte sono quelle prima della rotazione EXIF.
        var transform = new BitmapTransform
        {
            ScaledWidth = Math.Max(1, (uint)Math.Round(decoder.PixelWidth * scale)),
            ScaledHeight = Math.Max(1, (uint)Math.Round(decoder.PixelHeight * scale)),
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var turned = decoder.OrientedPixelWidth != decoder.PixelWidth;
        var (width, height) = turned ? (transform.ScaledHeight, transform.ScaledWidth) : (transform.ScaledWidth, transform.ScaledHeight);
        return new(new Pixels(data.DetachPixelData(), (int)width, (int)height), fullWidth, fullHeight);
    }

    private static Loaded ReadRaw(string path, Func<int, int, double> scaleFor, CancellationToken ct)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var raw = RawPhoto.Open(input) ?? throw new InvalidDataException("Questo RAW non si riconosce.");
        var (pixels, width, height) = raw.Read(scaleFor, ct);
        return new(pixels, width, height);
    }

    /// <summary>Prepara i pixel per lo schermo, che vuole i colori già moltiplicati per la trasparenza. Da chiamare fuori dal thread della finestra.</summary>
    public static Pixels ForScreen(Pixels photo)
    {
        byte[]? result = null;
        for (var i = 0; i < photo.Bgra.Length; i += 4)
        {
            var alpha = photo.Bgra[i + 3];
            if (alpha == 255) continue;
            result ??= (byte[])photo.Bgra.Clone();
            for (var c = 0; c < 3; c++) result[i + c] = (byte)((photo.Bgra[i + c] * alpha + 127) / 255);
        }
        return result is null ? photo : photo with { Bgra = result };
    }

    /// <summary>Scrive nell'immagine a schermo, riusandola se ha le stesse misure.</summary>
    public static WriteableBitmap Show(Pixels photo, WriteableBitmap? into = null)
    {
        if (into is null || into.PixelWidth != photo.Width || into.PixelHeight != photo.Height) into = new WriteableBitmap(photo.Width, photo.Height);
        photo.Bgra.CopyTo(0, into.PixelBuffer, 0, photo.Bgra.Length);
        into.Invalidate();
        return into;
    }

    /// <summary>La foto come si vede in LUMEN, ritoccata ma non girata. Null se il file non si può leggere. Da chiamare sul thread della finestra.</summary>
    /// <param name="viewWidth">Lo spazio a disposizione, in pixel.</param>
    /// <param name="whole">Falso per leggere la foto alla misura dello schermo, vero per averla tutta.</param>
    public static async Task<BitmapSource?> OpenAsync(string path, PhotoItem photo, double viewWidth, double viewHeight, bool whole = false)
    {
        const int unreadable = unchecked((int)0x88982F50);
        try
        {
            if (photo.Edit is not null || PhotoFormats.IsRaw(path))
            {
                var edit = photo.Edit ?? PhotoEdit.None;
                // Di una foto fuori dalla libreria non si conoscono le misure: le dà la foto intera.
                whole |= photo.Width <= 0;
                var room = photo.Rotation % 180 == 0 ? (Width: viewWidth, Height: viewHeight) : (Width: viewHeight, Height: viewWidth);
                return Show(await Task.Run(async () =>
                {
                    var read = await ReadAsync(path, (w, h) =>
                    {
                        var (width, height) = edit.OutputSize(w, h);
                        return whole ? 1 : new ZoomMath(width, height, room.Width, room.Height).FitZoom;
                    });
                    return ForScreen(Renderer.Render(read.Pixels, edit));
                }));
            }
            // Lettura fuori dal thread della finestra: un disco lento o OneDrive non devono bloccarla.
            var bytes = await Task.Run(() =>
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var memory = new MemoryStream((int)file.Length);
                file.CopyTo(memory);
                memory.Position = 0;
                return memory;
            });
            var bitmap = new BitmapImage();
            if (!whole && photo is { Width: > 0, Height: > 0 })
            {
                var size = new ZoomMath(photo.Width, photo.Height, viewWidth, viewHeight);
                // Si fissa il lato lungo: così basta anche per le foto ruotate dall'orientamento EXIF.
                var (width, height) = photo.Rotation % 180 == 0 ? (photo.Width, photo.Height) : (photo.Height, photo.Width);
                if (size.FitZoom < 1 && width >= height) bitmap.DecodePixelWidth = (int)Math.Ceiling(width * size.FitZoom);
                else if (size.FitZoom < 1) bitmap.DecodePixelHeight = (int)Math.Ceiling(height * size.FitZoom);
            }
            await bitmap.SetSourceAsync(bytes.AsRandomAccessStream());
            return bitmap;
        }
        catch (Exception e)
        {
            // Un file illeggibile riguarda solo questa foto: la finestra lo dice e resta usabile.
            if (e is not (IOException or UnauthorizedAccessException or InvalidDataException) && e.HResult != unreadable) Log.Write(e);
            return null;
        }
    }
}

using System.Runtime.InteropServices.WindowsRuntime;
using Lumen.Core.Thumbnails;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Lumen.App.Services;

/// <summary>Usa i decodificatori di Windows, compresi quelli HEIC quando le estensioni sono installate.</summary>
public sealed class WicImageDecoder : IImageDecoder
{
    public async Task WriteThumbnailAsync(string source, string target, int maxSide, CancellationToken ct)
    {
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var decoder = await BitmapDecoder.CreateAsync(input.AsRandomAccessStream()).AsTask(ct);
        var scale = Math.Min(1.0, (double)maxSide / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
        var transform = new BitmapTransform
        {
            ScaledWidth = Math.Max(1, (uint)Math.Round(decoder.PixelWidth * scale)),
            ScaledHeight = Math.Max(1, (uint)Math.Round(decoder.PixelHeight * scale)),
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask(ct);
        var data = pixels.DetachPixelData();
        FlattenOnWhite(data);

        // Le misure ridotte sono quelle prima della rotazione EXIF.
        var turned = decoder.OrientedPixelWidth != decoder.PixelWidth;
        var (width, height) = turned ? (transform.ScaledHeight, transform.ScaledWidth) : (transform.ScaledWidth, transform.ScaledHeight);

        using var output = new InMemoryRandomAccessStream();
        var options = new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue(0.85f, Windows.Foundation.PropertyType.Single) };
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, options).AsTask(ct);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, width, height, 96, 96, data);
        await encoder.FlushAsync().AsTask(ct);

        output.Seek(0);
        await using var file = File.Create(target);
        await output.AsStreamForRead().CopyToAsync(file, ct);
    }

    private static void FlattenOnWhite(byte[] bgra)
    {
        for (var i = 0; i < bgra.Length; i += 4)
        {
            var rest = 255 - bgra[i + 3];
            if (rest == 0) continue;
            bgra[i] = (byte)Math.Min(255, bgra[i] + rest);
            bgra[i + 1] = (byte)Math.Min(255, bgra[i + 1] + rest);
            bgra[i + 2] = (byte)Math.Min(255, bgra[i + 2] + rest);
            bgra[i + 3] = 255;
        }
    }
}

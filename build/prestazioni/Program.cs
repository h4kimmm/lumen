using System.Diagnostics;
using Lumen.Core.Data;
using Lumen.Core.Scanning;
using Lumen.Core.Vision;
using SkiaSharp;

// Prepara una libreria grande come quella di riferimento: Prestazioni <cartella foto> <cartella dati> <quante>
var (photos, data, many) = (args[0], args[1], int.Parse(args[2]));
var random = new Random(5);
var clock = Stopwatch.StartNew();

var samples = Enumerable.Range(0, 40).Select(i => Picture(i % 3 == 0 ? 1200 : 1600, i % 3 == 0 ? 1600 : 1200, 0, 80)).ToList();
var large = Enumerable.Range(0, 3).Select(_ => Picture(4000, 3000, 24, 92)).ToList();
Parallel.For(0, many + 12, i =>
{
    var day = new DateTime(2026, 12, 1, 12, 0, 0).AddMinutes(-i * 100.0);
    var directory = Path.Combine(photos, $"{day:yyyy}", $"{day:MM}");
    Directory.CreateDirectory(directory);
    var path = Path.Combine(directory, i < many ? $"IMG_{i:00000}.jpg" : $"grande{i - many}.jpg");
    using (var file = File.Create(path))
    {
        file.Write(i < many ? samples[i % samples.Count] : large[i % large.Count]);
        // Dopo la fine dell'immagine: cambia il file, non la foto.
        file.Write(BitConverter.GetBytes(i));
    }
    File.SetLastWriteTime(path, day);
});
Console.WriteLine($"preparate {many} foto in {clock.Elapsed.TotalSeconds:0} s");

Directory.CreateDirectory(data);
using var library = LibraryDatabase.Open(Path.Combine(data, "lumen.db"));
library.AddFolder(photos);
clock.Restart();
new LibraryScanner(new DiskFileSource()).Scan(library.Folders(), library.KnownFiles(), library.Apply, default);
Console.WriteLine($"prima lettura: {clock.Elapsed.TotalSeconds:0} s");
clock.Restart();
new LibraryScanner(new DiskFileSource()).Scan(library.Folders(), library.KnownFiles(), library.Apply, default);
Console.WriteLine($"controllo all'avvio: {clock.Elapsed.TotalMilliseconds:0} ms");

var all = library.Photos(new());
for (var i = 0; i < 20; i++)
{
    var smart = i % 4 == 0;
    var album = library.CreateAlbum($"Album {i + 1}", smart ? new(true, [new(RuleKind.Date, $"{2017 + i / 4}")]) : null);
    if (!smart) library.AddToAlbum(album, all.Skip(i * 700).Take(500).Select(p => p.Id));
}
// Vettori a caso: la ricerca costa come con quelli veri.
foreach (var photo in library.Pending(VisualModel.Version, int.MaxValue, new HashSet<long>(), new HashSet<long>()))
    library.SetInsight(photo, VisualModel.Version, VisualIndex.Pack([.. Enumerable.Range(0, VisualIndex.Size).Select(_ => (float)random.NextDouble() - 0.5f)]), 1 << random.Next(12));
Console.WriteLine($"libreria pronta: {all.Count} foto, analizzate {library.Progress(VisualModel.Version).Done}");

byte[] Picture(int width, int height, int grain, int quality)
{
    using var bitmap = new SKBitmap(width, height);
    using (var canvas = new SKCanvas(bitmap))
    {
        SKColor Any() => new((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
        using var paint = new SKPaint { Shader = SKShader.CreateLinearGradient(new(0, 0), new(width, height), [Any(), Any()], SKShaderTileMode.Clamp) };
        canvas.DrawRect(0, 0, width, height, paint);
        paint.Shader = null;
        for (var i = 0; i < 6; i++) { paint.Color = Any(); canvas.DrawCircle(random.Next(width), random.Next(height), random.Next(height / 4), paint); }
    }
    if (grain > 0)
    {
        // La grana dà alla foto il peso di una vera: una sfumatura si aprirebbe troppo in fretta.
        var pixels = bitmap.GetPixelSpan().ToArray();
        for (var i = 0; i < pixels.Length; i++) pixels[i] = (byte)Math.Clamp(pixels[i] + random.Next(-grain, grain), 0, 255);
        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
    }
    return bitmap.Encode(SKEncodedImageFormat.Jpeg, quality).ToArray();
}

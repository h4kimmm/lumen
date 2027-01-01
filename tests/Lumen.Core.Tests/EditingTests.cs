using System.Diagnostics;
using Lumen.Core.Editing;

namespace Lumen.Core.Tests;

/// <summary>Qui si misura anche il tempo: queste prove girano da sole, non accanto allo sviluppo dei RAW.</summary>
[CollectionDefinition("Tempi", DisableParallelization = true)]
public sealed class TimedTests;

[Collection("Tempi")]
public class EditingTests
{
    private static Pixels Greys() => new([.. Enumerable.Range(0, 256).SelectMany(v => new[] { (byte)v, (byte)v, (byte)v, (byte)255 })], 256, 1);

    private static Pixels Noise(int width, int height)
    {
        var bytes = new byte[width * height * 4];
        new Random(3).NextBytes(bytes);
        for (var i = 3; i < bytes.Length; i += 4) bytes[i] = 255;
        return new(bytes, width, height);
    }

    private static int[] Lumas(PhotoEdit edit) =>
        [.. Renderer.Render(Greys(), edit).Bgra.Chunk(4).Select(p => (int)Math.Round(0.0722 * p[0] + 0.7152 * p[1] + 0.2126 * p[2]))];

    [Fact]
    public void An_empty_edit_leaves_every_pixel_alone()
    {
        var photo = Noise(40, 30);
        Assert.Same(photo, Renderer.Render(photo, PhotoEdit.None));
        Assert.Same(photo, Renderer.Render(photo, new(Filter: PhotoFilterLook.Vivid, Strength: 0)));
        Assert.Null(new PhotoEdit(Filter: PhotoFilterLook.Vivid, Strength: 0).ToJson());
    }

    public static TheoryData<string> Sliders => ["Brightness", "Exposure", "Contrast", "Shadows", "Highlights", "Saturation", "Temperature", "Tint"];

    private static PhotoEdit With(string slider, int value) => PhotoEdit.FromJson($"{{\"{slider}\":{value}}}")!;

    [Theory, MemberData(nameof(Sliders))]
    public void Lighter_greys_stay_lighter_at_every_slider_position(string slider)
    {
        foreach (var value in new[] { -100, -50, -1, 1, 50, 100 })
        {
            var lumas = Lumas(With(slider, value));
            // Solo un contrasto più basso schiarisce il nero.
            if (slider != "Contrast") Assert.Equal(0, lumas[0]);
            for (var i = 1; i < 256; i++) Assert.True(lumas[i] >= lumas[i - 1], $"{slider} {value}: {i - 1} diventa {lumas[i - 1]}, {i} diventa {lumas[i]}");
        }
    }

    [Theory]
    [InlineData("Brightness", 128)]
    [InlineData("Exposure", 100)]
    [InlineData("Shadows", 60)]
    [InlineData("Highlights", 190)]
    public void Light_sliders_go_the_way_their_name_says(string slider, int grey)
    {
        Assert.True(Lumas(With(slider, 60))[grey] > grey + 8);
        Assert.True(Lumas(With(slider, -60))[grey] < grey - 8);
    }

    [Fact]
    public void Shadows_barely_touch_the_lights_and_the_other_way_round()
    {
        Assert.InRange(Lumas(new(Shadows: 100))[240], 240, 242);
        Assert.InRange(Lumas(new(Highlights: 100))[30], 30, 34);
        Assert.Equal(255, Lumas(new(Brightness: 100))[255]);
        Assert.Equal(255, Lumas(new(Contrast: 100))[255]);
    }

    [Fact]
    public void Temperature_warms_and_tint_moves_from_green_to_magenta()
    {
        static (int B, int G, int R) Mid(PhotoEdit e) { var p = Renderer.Render(Greys(), e).Bgra; return (p[128 * 4], p[128 * 4 + 1], p[128 * 4 + 2]); }
        var warm = Mid(new(Temperature: 60)); Assert.True(warm.R > 135 && warm.B < 120);
        var cool = Mid(new(Temperature: -60)); Assert.True(cool.B > 135 && cool.R < 125);
        var magenta = Mid(new(Tint: 60)); Assert.True(magenta.G < magenta.R && magenta.G < magenta.B);
        var green = Mid(new(Tint: -60)); Assert.True(green.G > green.R && green.G > green.B);
    }

    [Theory]
    [InlineData(PhotoFilterLook.Mono)]
    [InlineData(PhotoFilterLook.Silver)]
    public void Black_and_white_filters_leave_no_colour(PhotoFilterLook filter)
    {
        foreach (var p in Renderer.Render(Noise(50, 50), new(Filter: filter)).Bgra.Chunk(4)) Assert.True(p[0] == p[1] && p[1] == p[2]);
    }

    [Fact]
    public void Every_filter_is_different_and_keeps_the_order_of_greys()
    {
        var all = Enum.GetValues<PhotoFilterLook>().Select(f => Renderer.Render(Noise(8, 8), new(Filter: f)).Bgra).ToList();
        Assert.Equal(9, all.Select(Convert.ToHexString).Distinct().Count());
        foreach (var filter in Enum.GetValues<PhotoFilterLook>().Skip(1))
        {
            var lumas = Lumas(new(Filter: filter));
            Assert.True(lumas.Zip(lumas.Skip(1)).All(p => p.Second >= p.First), $"{filter}");
        }
    }

    [Fact]
    public void Cropping_copies_exactly_the_chosen_part()
    {
        var photo = Noise(40, 20);
        var part = Renderer.Render(photo, new(Crop: new(0.25, 0.5, 0.5, 0.25)));
        Assert.Equal((20, 5), (part.Width, part.Height));
        Assert.Equal(photo.Bgra.AsSpan((10 * 40 + 10) * 4, 80).ToArray(), part.Bgra.AsSpan(0, 80).ToArray());
    }

    [Theory]
    [InlineData(400, 300, 10)]
    [InlineData(300, 400, -10)]
    [InlineData(500, 100, 7.5)]
    public void Straightening_leaves_no_empty_corner(int width, int height, double angle)
    {
        // Il bordo si ripete quando si legge fuori: una cornice di un altro colore svelerebbe chi esce.
        var photo = new Pixels(width, height);
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                photo.Bgra.AsSpan((y * width + x) * 4, 4).Fill(x == 0 || y == 0 || x == width - 1 || y == height - 1 ? (byte)0 : (byte)200);
        var edit = new PhotoEdit(Straighten: angle);
        var straight = Renderer.Render(photo, edit);
        Assert.Equal(edit.OutputSize(width, height), (straight.Width, straight.Height));
        Assert.Equal((double)width / height, (double)straight.Width / straight.Height, 0.03);
        var dark = straight.Bgra.Chunk(4).Count(p => p[0] < 100);
        Assert.True(dark < 16, $"{dark} pixel fuori dalla foto");
    }

    [Fact]
    public void Straightening_clockwise_turns_a_level_line_down_to_the_right()
    {
        var photo = new Pixels(200, 200);
        for (var y = 0; y < 200; y++) photo.Bgra.AsSpan(y * 800, 800).Fill(y < 100 ? (byte)0 : (byte)255);
        var turned = Renderer.Render(photo, new(Straighten: 5));
        int Edge(int x) => Enumerable.Range(0, turned.Height).First(y => turned.Bgra[(y * turned.Width + x) * 4] > 127);
        Assert.True(Edge(turned.Width - 5) > Edge(5) + 8);
    }

    [Theory]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void Cropping_before_or_after_a_quarter_turn_gives_the_same_photo(int degrees)
    {
        var photo = Noise(40, 20);
        var crop = new CropRect(0.1, 0.2, 0.5, 0.3);
        var before = Renderer.Turn(Renderer.Frame(photo, 0, crop), degrees);
        var after = Renderer.Frame(Renderer.Turn(photo, degrees), 0, crop.Turn(degrees));
        Assert.Equal((before.Width, before.Height), (after.Width, after.Height));
        Assert.Equal(before.Bgra, after.Bgra);
        var back = crop.Turn(degrees).Turn(-degrees);
        Assert.Equal(crop.X, back.X, 9); Assert.Equal(crop.Height, back.Height, 9);
    }

    [Fact]
    public void A_small_copy_averages_and_keeps_the_shape()
    {
        var photo = new Pixels(100, 50);
        for (var i = 0; i < photo.Bgra.Length; i++) photo.Bgra[i] = (byte)(i / 4 % 2 * 200);
        var small = Renderer.Shrink(photo, 50);
        Assert.Equal((50, 25), (small.Width, small.Height));
        Assert.All(small.Bgra, v => Assert.Equal(100, v));
        Assert.Same(small, Renderer.Shrink(small, 80));
    }

    [Fact]
    public void Edits_survive_being_saved_and_bad_text_means_no_edit()
    {
        var edit = new PhotoEdit(Brightness: 3, Tint: -7, Filter: PhotoFilterLook.Film, Strength: 40, Straighten: -2.5, Crop: new(0.1, 0.2, 0.3, 0.4));
        Assert.Equal(edit, PhotoEdit.FromJson(edit.ToJson()));
        Assert.Equal(edit.Key, PhotoEdit.FromJson(edit.ToJson())!.Key);
        Assert.NotEqual(edit.Key, (edit with { Tint = -8 }).Key);
        Assert.Null(PhotoEdit.FromJson("{"));
        Assert.Null(PhotoEdit.FromJson("""{"Crop":[0.5,0,0.9,1]}"""));
        Assert.Equal(100, PhotoEdit.FromJson("""{"Contrast":9000}""")!.Contrast);
    }

    [Fact]
    public void Moving_one_slider_is_one_step_back()
    {
        var history = new EditHistory(new(PhotoEdit.None, 0));
        EditState Light(int v) => new(history.Now.Edit with { Brightness = v }, history.Now.Rotation);
        for (var v = 1; v <= 30; v++) history.Set(Light(v), "Brightness");
        history.Set(history.Now with { Rotation = 90 });
        history.Set(history.Now with { Rotation = 180 });
        history.Undo();
        Assert.Equal((30, 90), (history.Now.Edit.Brightness, history.Now.Rotation));
        history.Undo(); history.Undo();
        Assert.False(history.CanUndo || history.IsChanged);
        history.Redo();
        Assert.Equal(30, history.Now.Edit.Brightness);
        // Ripristina è un passo come gli altri.
        history.Set(new(PhotoEdit.None, 0));
        Assert.False(history.IsChanged || history.CanRedo);
        history.Undo();
        Assert.Equal(30, history.Now.Edit.Brightness);
    }

    [Fact]
    public void Crop_keeps_its_ratio_and_stays_inside()
    {
        var square = CropMath.Fit(CropRect.Full, 1, 1.5);
        Assert.Equal(1 / 1.5, square.Width, 9); Assert.Equal(1, square.Height); Assert.Equal(1 / 6.0, square.X, 9);
        var wide = CropMath.Fit(CropRect.Full, 16 / 9.0, 1.5);
        Assert.Equal((1, 1.5 * 9 / 16), (wide.Width, wide.Height));

        var random = new Random(5);
        CropSide[] sides = [CropSide.All, CropSide.Left, CropSide.Top, CropSide.Right, CropSide.Bottom, CropSide.Left | CropSide.Top, CropSide.Right | CropSide.Top, CropSide.Left | CropSide.Bottom, CropSide.Right | CropSide.Bottom];
        foreach (var part in new double?[] { null, 1 / 1.5, 1.2 })
        {
            var crop = part is null ? new CropRect(0.2, 0.2, 0.5, 0.5) : new CropRect(0.2, 0.2, 0.4, 0.4 / part.Value);
            for (var i = 0; i < 2000; i++)
            {
                crop = CropMath.Drag(crop, sides[random.Next(9)], random.NextDouble() * 2 - 1, random.NextDouble() * 2 - 1, 0.05, 0.05, part);
                Assert.True(crop is { X: >= 0, Y: >= 0, Width: >= 0.0499, Height: >= 0.0499 } && crop.X + crop.Width <= 1 + 1e-9 && crop.Y + crop.Height <= 1 + 1e-9, $"{crop}");
                if (part is { } p) Assert.Equal(p, crop.Width / crop.Height, 6);
            }
        }
    }

    [Fact]
    public void A_screen_sized_photo_is_recoloured_quickly()
    {
        var photo = Noise(1920, 1280);
        var look = ColorLook.For(new(Exposure: 10, Contrast: 10))!;
        var into = new Pixels(1920, 1280);
        Renderer.Recolor(photo, look, into);
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < 5; i++) Renderer.Recolor(photo, ColorLook.For(new(Exposure: i, Contrast: 10)), into);
        Console.WriteLine($"MISURA colore 2,5 MP: {clock.ElapsedMilliseconds / 5} ms con {Environment.ProcessorCount} processori");
        Assert.True(clock.ElapsedMilliseconds < 5 * 400);
        Renderer.Frame(photo, 3, CropRect.Full);
        clock.Restart();
        Renderer.Frame(photo, 4, CropRect.Full);
        Console.WriteLine($"MISURA raddrizza 2,5 MP: {clock.ElapsedMilliseconds} ms");
    }
}

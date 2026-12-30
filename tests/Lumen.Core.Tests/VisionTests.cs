using Lumen.Core.Data;
using Lumen.Core.Editing;
using Lumen.Core.Search;
using Lumen.Core.Vision;

namespace Lumen.Core.Tests;

/// <summary>Le prove con il modello vero girano dove LUMEN_MODELLO indica la sua cartella; altrove risultano saltate.</summary>
public sealed class ModelFactAttribute : FactAttribute
{
    public static string? Directory { get; } = Environment.GetEnvironmentVariable("LUMEN_MODELLO");
    public ModelFactAttribute() { if (Directory is null) Skip = "Manca LUMEN_MODELLO: python build/prepara-modello.py <cartella>"; }
}

public sealed class VisionTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 30);
    private readonly TempDirectory _dir = new();
    private readonly LibraryDatabase _db;
    private readonly VisualIndex _index = new();
    private readonly long _folder;
    private static readonly HashSet<long> None = [];

    public VisionTests()
    {
        _db = LibraryDatabase.Open(_dir.File("lumen.db"));
        _folder = _db.AddFolder("/foto").Id;
    }

    public void Dispose() { _db.Dispose(); _dir.Dispose(); }

    private long Add(string path, DateTime? taken = null)
    {
        _db.Apply(Sample.Adding(Sample.Scanned(_folder, path, "f" + path, taken)));
        return _db.Photos(new()).Single(p => p.RelativePath == path).Id;
    }

    private IReadOnlyList<PendingPhoto> Pending(int most = 10) => _db.Pending(1, most, None, None);

    private void See(long id, float[] vector, params NamedColor[] colors)
    {
        _db.SetInsight(Pending().Single(p => p.Id == id), 1, VisualIndex.Pack(vector), colors.Sum(Palette.Mask));
        _index.Set(id, VisualIndex.Pack(vector));
    }

    /// <summary>Un vettore che punta soprattutto lungo una direzione: due uguali si somigliano, due diversi no.</summary>
    private static float[] Toward(int axis, float also = 0, int other = 1) { var v = new float[VisualIndex.Size]; v[axis] = 1; v[other] += also; return v; }

    [Fact]
    public void A_photo_is_analysed_once_and_again_only_when_it_looks_different()
    {
        var a = Add("a.jpg", new DateTime(2020, 1, 1));
        var b = Add("b.jpg", new DateTime(2021, 1, 1));
        Assert.Equal([b, a], Pending().Select(p => p.Id));
        Assert.Equal(b, Assert.Single(Pending(1)).Id);
        Assert.Equal(a, Assert.Single(_db.Pending(1, 1, None, None, only: a)).Id);
        Assert.Equal(new AnalysisProgress(0, 2), _db.Progress(1));

        See(a, Toward(0));
        _db.SetInsight(Pending().Single(), 1, null, 0);
        Assert.Empty(Pending());
        Assert.True(_db.Progress(1).IsComplete);
        _db.ForgetUnreadable();
        Assert.Equal(b, Assert.Single(Pending()).Id);
        _db.SetInsight(Pending().Single(), 1, null, 0);
        Assert.Equal(a, Assert.Single(_db.Vectors(1)).Photo);

        _db.Rotate([a]);
        Assert.Equal(90, Assert.Single(Pending()).Rotation);
        See(a, Toward(0));
        _db.SetEdit(b, new PhotoEdit { Exposure = 10 }, 0);
        Assert.NotNull(Assert.Single(Pending()).Edit);
        Assert.Equal(2, _db.Pending(2, 10, None, None).Count);
    }

    [Fact]
    public void Cloud_only_offline_and_busy_photos_are_left_alone()
    {
        var cloud = Sample.Scanned(_folder, "nuvola.jpg", "n") with { IsCloudOnly = true };
        _db.Apply(Sample.Adding(cloud));
        var a = Add("a.jpg");
        Assert.Equal(a, Assert.Single(Pending()).Id);
        Assert.Equal(1, _db.Progress(1).Total);
        Assert.Empty(_db.Pending(1, 10, new HashSet<long> { _folder }, None));
        Assert.Empty(_db.Pending(1, 10, None, new HashSet<long> { a }));
    }

    [Fact]
    public void Written_words_come_first_then_content_by_likeness_and_the_date_counts_for_both()
    {
        var named = Add("tramonto.jpg", new DateTime(2025, 8, 1));
        var near = Add("1.jpg", new DateTime(2025, 8, 2));
        var nearest = Add("2.jpg", new DateTime(2025, 8, 3));
        var otherYear = Add("3.jpg", new DateTime(2024, 8, 3));
        var unrelated = Add("4.jpg", new DateTime(2025, 8, 4));
        foreach (var (id, vector) in new[] { (named, Toward(5)), (near, Toward(0, 1, 2)), (nearest, Toward(0)), (otherYear, Toward(0)), (unrelated, Toward(9)) }) See(id, vector);
        string? asked = null;
        var search = new PhotoSearch(_db, _index, phrase => { asked = phrase; return Toward(0); });

        var found = search.Find(new(Search: SearchQuery.Parse("Tramonto agosto 2025", Today)));

        Assert.Equal("tramonto", asked);
        Assert.Equal([named, nearest, near], found.Photos.Select(p => p.Id));
        Assert.Equal(2, found.Seen);
        Assert.True(found.IsRanked);
    }

    [Fact]
    public void Without_a_model_or_with_a_file_name_the_search_works_as_before()
    {
        var a = Add("IMG_1.jpg");
        See(a, Toward(0));
        See(Add("b.jpg"), Toward(0));
        Assert.Equal(new long[] { a }, new PhotoSearch(_db, _index, _ => null).Find(new(Search: SearchQuery.Parse("img", Today))).Photos.Select(p => p.Id));
        var byName = new PhotoSearch(_db, _index, _ => throw new InvalidOperationException()).Find(new(Search: SearchQuery.Parse("img_1", Today)));
        Assert.Equal(a, Assert.Single(byName.Photos).Id);
        Assert.False(byName.IsRanked);
    }

    [Fact]
    public void A_color_can_be_written_filtered_and_used_in_an_album()
    {
        var red = Add("a.jpg");
        var blue = Add("b.jpg");
        See(red, Toward(0), NamedColor.Red, NamedColor.White);
        See(blue, Toward(0), NamedColor.Blue);
        var rule = new AlbumRules(true, [new(RuleKind.Color, "Red")]);
        Assert.Equal(red, Assert.Single(_db.Photos(new(Also: rule))).Id);
        _db.CreateAlbum("Rosse", rule);
        Assert.Equal(1, Assert.Single(_db.Albums()).Count);
        Assert.Equal(red, Assert.Single(new PhotoSearch(_db, _index, _ => null).Find(new(Search: SearchQuery.Parse("rossa", Today))).Photos).Id);
        Assert.Empty(_db.Photos(new(Also: new(true, [new(RuleKind.Color, "Boh")]))));
    }

    [Fact]
    public void Alike_photos_start_with_the_photo_itself()
    {
        var a = Add("a.jpg");
        var twin = Add("b.jpg");
        var far = Add("c.jpg");
        var search = new PhotoSearch(_db, _index, _ => null);
        Assert.Null(search.Alike(a, new()));
        See(a, Toward(0));
        See(far, Toward(9));
        See(twin, Toward(0, 0.3f));
        Assert.Equal([a, twin], search.Alike(a, new())!.Photos.Select(p => p.Id));
    }

    [Fact]
    public void Packing_keeps_the_direction()
    {
        var random = new Random(3);
        var vectors = Enumerable.Range(0, 300).Select(_ => Enumerable.Range(0, VisualIndex.Size).Select(_ => (float)(random.NextDouble() - 0.5)).ToArray()).ToList();
        for (var i = 0; i < vectors.Count; i++) _index.Set(i, VisualIndex.Pack(vectors[i]));
        Assert.Equal(7, _index.Sorted(vectors[7], Enumerable.Range(0, 300).Select(i => (long)i))[0]);
        var exact = Enumerable.Range(0, 300).OrderByDescending(i => Cosine(vectors[7], vectors[i])).Take(5).Select(i => (long)i);
        Assert.Equal(exact, _index.Sorted(vectors[7], Enumerable.Range(0, 300).Select(i => (long)i)).Take(5));
        Assert.Equal(-1, _index.Sorted(vectors[7], [-1, 3])[1]);

        static double Cosine(float[] a, float[] b) => a.Zip(b, (x, y) => (double)x * y).Sum() / Math.Sqrt(a.Sum(x => (double)x * x) * b.Sum(x => (double)x * x));
    }

    [Theory]
    [InlineData("foto di cani al mare ad agosto 2025", "cani al mare")]
    [InlineData("Caffè  dell’alba", "caffè dell’alba")]
    [InlineData("agosto 2025", "")]
    [InlineData("IMG_2034.jpg", "")]
    [InlineData("iphone 15", "")]
    [InlineData("tre cani", "tre cani")]
    public void Phrase_describes_the_content_without_the_date(string text, string phrase) => Assert.Equal(phrase, SearchQuery.Parse(text, Today).Phrase);

    [Theory]
    [InlineData(200, 20, 20, NamedColor.Red)]
    [InlineData(255, 140, 0, NamedColor.Orange)]
    [InlineData(250, 215, 30, NamedColor.Yellow)]
    [InlineData(40, 140, 50, NamedColor.Green)]
    [InlineData(135, 200, 235, NamedColor.Azure)]
    [InlineData(20, 50, 160, NamedColor.Blue)]
    [InlineData(130, 50, 180, NamedColor.Purple)]
    [InlineData(250, 160, 190, NamedColor.Pink)]
    [InlineData(110, 65, 30, NamedColor.Brown)]
    [InlineData(250, 250, 248, NamedColor.White)]
    [InlineData(128, 128, 128, NamedColor.Gray)]
    [InlineData(12, 12, 16, NamedColor.Black)]
    public void Colors_have_the_name_people_give_them(byte r, byte g, byte b, NamedColor name)
    {
        Assert.Equal(name, Palette.Name(r, g, b));
        var photo = new Pixels(100, 80);
        for (var i = 0; i < photo.Bgra.Length; i += 4) (photo.Bgra[i], photo.Bgra[i + 1], photo.Bgra[i + 2], photo.Bgra[i + 3]) = (b, g, r, 255);
        Assert.Equal(Palette.Mask(name), Palette.Of(photo));
        Assert.Equal(0, Palette.Of(new Pixels(10, 10)));
    }

    // I numeri vengono dal lettore di riferimento di Hugging Face, sullo stesso modello.
    [ModelFact]
    public void Words_become_the_same_numbers_as_in_the_reference()
    {
        using var file = File.OpenRead(Path.Combine(ModelFactAttribute.Directory!, "parole.model"));
        var tokens = new TextTokens(file);
        foreach (var line in File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "parole-di-riferimento.txt")))
        {
            var (text, ids) = (line.Split('\t')[0], line.Split('\t')[1].Split(' ').Select(long.Parse).Append(1).ToList());
            Assert.Equal(ids, tokens.Read(text).Take(ids.Count));
        }
        Assert.Equal(TextTokens.Length, tokens.Read(string.Concat(Enumerable.Repeat("molto lungo ", 5000))).Length);
        Assert.Equal(1, tokens.Read("")[0]);
    }

    [ModelFact]
    public void The_model_tells_colors_and_shapes_apart()
    {
        using var model = new VisualModel(ModelFactAttribute.Directory!);
        Assert.True(model.IsPresent);
        var photo = new Pixels(300, 200);
        for (var i = 0; i < photo.Bgra.Length; i += 4) (photo.Bgra[i], photo.Bgra[i + 1], photo.Bgra[i + 2], photo.Bgra[i + 3]) = (20, 20, 220, 255);
        _index.Set(1, VisualIndex.Pack(model.Phrase("sfondo rosso")));
        _index.Set(2, VisualIndex.Pack(model.Phrase("un gatto nel prato")));
        _index.Set(3, VisualIndex.Pack(model.Phrase("sfondo blu")));
        Assert.Equal(1, _index.Sorted(model.Image(photo), [1, 2, 3])[0]);
    }

    [Fact]
    public void Missing_model_is_noticed() { using var model = new VisualModel(_dir.File("vuota")); Assert.False(model.IsPresent); }
}

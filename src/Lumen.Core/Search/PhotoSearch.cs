using Lumen.Core.Data;
using Lumen.Core.Vision;

namespace Lumen.Core.Search;

/// <param name="Seen">Quante, in fondo all'elenco, ci sono per il loro contenuto e non per una parola scritta.</param>
public sealed record PhotoList(IReadOnlyList<PhotoItem> Photos, int Seen = 0)
{
    /// <summary>Vero se l'ordine è quello di somiglianza, e i giorni non contano.</summary>
    public bool IsRanked { get; init; }
}

/// <summary>Unisce la ricerca per parole e quella per contenuto.</summary>
/// <param name="understand">Il vettore di una frase, o null se il modello non è disponibile.</param>
public sealed class PhotoSearch(LibraryDatabase library, VisualIndex index, Func<string, float[]?> understand)
{
    private const int MostAlike = 200;

    public PhotoList Find(PhotoFilter filter)
    {
        if (filter.Search is not { Phrase.Length: > 0 } query) return new(library.Photos(filter));

        // Leggere la frase e cercare le parole sono lavori separati: insieme fanno aspettare meno.
        var color = Palette.Named(query.Phrase);
        var reading = Task.Run(() => understand(query.Phrase) is { } p ? (Phrase: p, Order: color is null ? index.Matching(p) : null) : default);
        var written = library.Photos(filter);
        var (phrase, order) = reading.GetAwaiter().GetResult();
        var others = filter with { Search = query.Date is null ? null : new SearchQuery([], query.Date) };
        if (color is not null)
            // Con il nome di un colore contano i colori misurati; il modello serve solo a metterle in ordine.
            others = others with { Also = new(true, [.. others.Also is { Rules: var rules } ? rules : [], new(RuleKind.Color, color.ToString()!)]) };
        else if (order is not { Count: > 0 }) return new(written);
        else others = others with { Among = order };

        var known = written.Select(p => p.Id).ToHashSet();
        var rest = library.Photos(others).Where(p => !known.Contains(p.Id)).ToDictionary(p => p.Id);
        if (rest.Count == 0) return new(written);
        order ??= phrase is null ? [.. rest.Keys] : index.Sorted(phrase, rest.Keys);
        return new([.. written, .. order.Where(rest.ContainsKey).Select(id => rest[id])], rest.Count) { IsRanked = true };
    }

    /// <summary>La foto e quelle che le somigliano. Null se la foto non è ancora stata analizzata.</summary>
    public PhotoList? Alike(long photo, PhotoFilter filter)
    {
        if (index.Alike(photo) is not { } alike) return null;
        var all = library.Photos(filter with { Among = [photo, .. alike] }).ToDictionary(p => p.Id);
        var found = alike.Where(all.ContainsKey).Take(MostAlike).Select(id => all[id]).ToList();
        return new(all.TryGetValue(photo, out var first) ? [first, .. found] : found, found.Count) { IsRanked = true };
    }
}

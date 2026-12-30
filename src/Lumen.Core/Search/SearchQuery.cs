using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Lumen.Core.Search;

/// <summary>Una data anche incompleta: "agosto" vale per ogni anno, "2025" per tutto l'anno.</summary>
public sealed record SearchDate(int? Year, int? Month, int? Day);

/// <summary>Il testo scritto nel campo di ricerca, diviso in parole e data. Le parole devono esserci tutte.</summary>
public sealed partial record SearchQuery(IReadOnlyList<string> Words, SearchDate? Date)
{
    private static readonly string[] Months =
        ["gennaio", "febbraio", "marzo", "aprile", "maggio", "giugno", "luglio", "agosto", "settembre", "ottobre", "novembre", "dicembre"];

    // Parole che legano la frase: "mare ad agosto" cerca mare e la data.
    private static readonly HashSet<string> Joining =
        ["a", "ad", "al", "alla", "allo", "ai", "alle", "con", "da", "dal", "dalla", "di", "del", "della", "dello", "dei", "delle", "e", "ed", "il", "la", "lo", "le", "i", "gli", "in", "nel", "nella", "foto"];

    public bool IsEmpty => Words.Count == 0 && Date is null;

    public static SearchQuery Parse(string text, DateOnly today)
    {
        var tokens = Fold(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim(',', ';', '"', '“', '”')).Where(t => t.Length > 0).ToList();
        var words = new List<string>();
        SearchDate? date = null;
        for (var i = 0; i < tokens.Count; i++)
        {
            // Una sola data per ricerca: una seconda resta testo.
            if (date is null && ReadDate(tokens, i, today) is { } read)
            {
                date = read.Date;
                i += read.Length - 1;
            }
            else words.Add(tokens[i]);
        }
        var meaningful = words.Where(w => !Joining.Contains(w)).ToList();
        // Se la frase è fatta solo di parole di legame, si cercano quelle.
        return new(meaningful.Count > 0 || date is not null ? meaningful : words, date);
    }

    private static (SearchDate Date, int Length)? ReadDate(List<string> tokens, int at, DateOnly today)
    {
        var token = tokens[at];
        if (token == "oggi") return (Exact(today), 1);
        if (token == "ieri") return (Exact(today.AddDays(-1)), 1);
        if (Numeric().Match(token) is { Success: true } m)
        {
            int year = Part("y"), month = Part("m"), day = Part("d");
            if (year == 0) (year, month, day) = (Part("y2"), Part("m2"), Part("d2"));
            if (month is >= 1 and <= 12 && day <= (year is >= 1 and <= 9999 ? DateTime.DaysInMonth(year, month) : 31))
                return (new(year, month, day == 0 ? null : day), 1);
            int Part(string name) => m.Groups[name].Success ? int.Parse(m.Groups[name].Value, CultureInfo.InvariantCulture) : 0;
        }
        if (Month(at) is { } alone) return Year(at + 1) is { } y1 ? (new(y1, alone, null), 2) : (new(null, alone, null), 1);
        if (int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            if (number is >= 1 and <= 31 && Month(at + 1) is { } after)
                return Year(at + 2) is { } y2 ? (new(y2, after, number), 3) : (new(null, after, number), 2);
            if (Year(at) is { } year) return (new(year, null, null), 1);
        }
        return null;

        int? Month(int i) => i < tokens.Count && Array.IndexOf(Months, tokens[i]) is >= 0 and var found ? found + 1 : null;
        int? Year(int i) => i < tokens.Count && tokens[i].Length == 4 && int.TryParse(tokens[i], NumberStyles.None, CultureInfo.InvariantCulture, out var y)
            && y >= 1826 && y <= today.Year + 1 ? y : null;
        static SearchDate Exact(DateOnly d) => new(d.Year, d.Month, d.Day);
    }

    /// <summary>Minuscole e senza accenti, così "Citta" trova "Città".</summary>
    public static string Fold(string text)
    {
        if (System.Text.Ascii.IsValid(text)) return text.ToLowerInvariant();
        var folded = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) folded.Append(char.ToLowerInvariant(c));
        return folded.ToString();
    }

    [GeneratedRegex(@"^(?:(?<d>\d{1,2})[/.-](?<m>\d{1,2})[/.-](?<y>\d{4})|(?<y2>\d{4})[/.-](?<m2>\d{1,2})(?:[/.-](?<d2>\d{1,2}))?)$", RegexOptions.CultureInvariant)]
    private static partial Regex Numeric();
}

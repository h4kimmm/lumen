using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lumen.Core.Scanning;
using Lumen.Core.Vision;

namespace Lumen.Core.Data;

[JsonConverter(typeof(JsonStringEnumConverter<RuleKind>))]
public enum RuleKind { Tag, Date, Shape, Folder, Favorite, Format, Color }

/// <param name="Value">
/// Tag: il suo numero. Date: "2026", "2026-08" o "2026-08-22". Shape: "landscape", "portrait" o "square".
/// Folder: numero della cartella e sottocartella separati da "|". Format: "jpeg", "png", "webp", "heic", "raw" o "video". Favorite: vuoto. Color: un nome di <see cref="Vision.NamedColor"/>.
/// </param>
public sealed record AlbumRule(RuleKind Kind, string Value);

/// <summary>Le regole di un album intelligente: le foto che le rispettano ci sono, le altre no.</summary>
/// <param name="All">Vero se servono tutte le regole, falso se ne basta una.</param>
public sealed record AlbumRules(bool All, IReadOnlyList<AlbumRule> Rules)
{
    public string ToJson() => JsonSerializer.Serialize(this);
    public static AlbumRules? FromJson(string? json) => json is null ? null : JsonSerializer.Deserialize<AlbumRules>(json);

    // Un record confronterebbe le liste per riferimento.
    public bool Equals(AlbumRules? other) => other is not null && All == other.All && Rules.SequenceEqual(other.Rules);
    public override int GetHashCode() => HashCode.Combine(All, Rules.Count);

    /// <summary>La condizione SQL su un file "f" e la sua foto "p". Una regola che non ha più senso non trova nulla.</summary>
    internal (string Sql, List<(string, object?)> Args) Condition(string prefix = "$r")
    {
        var args = new List<(string, object?)>();
        var parts = Rules.Select((rule, i) => $"({One(rule, $"{prefix}{i}", args)})").ToList();
        return (parts.Count == 0 ? "0" : string.Join(All ? " AND " : " OR ", parts), args);
    }

    private static string One(AlbumRule rule, string name, List<(string, object?)> args)
    {
        const string width = LibraryDatabase.EditedWidth, height = LibraryDatabase.EditedHeight;
        const string turned = "p.rotation % 180 <> 0", wide = $"{width} > {height}", tall = $"{width} < {height}";
        switch (rule.Kind)
        {
            case RuleKind.Favorite: return "p.favorite=1";
            case RuleKind.Tag when long.TryParse(rule.Value, CultureInfo.InvariantCulture, out var tag):
                args.Add((name, tag));
                return $"p.id IN (SELECT photo_id FROM photo_tags WHERE tag_id={name})";
            case RuleKind.Color when Enum.TryParse<NamedColor>(rule.Value, out var color) && Enum.IsDefined(color):
                return $"p.id IN (SELECT photo_id FROM insights WHERE colors & {Palette.Mask(color)} <> 0)";
            case RuleKind.Shape:
                return rule.Value switch
                {
                    "landscape" => $"iif({turned}, {tall}, {wide})",
                    "portrait" => $"iif({turned}, {wide}, {tall})",
                    "square" => $"{width} = {height} AND f.width > 0",
                    _ => "0",
                };
            case RuleKind.Format:
                IReadOnlyList<string> extensions = rule.Value switch { "jpeg" => [".jpg", ".jpeg"], "png" => [".png"], "webp" => [".webp"], "heic" => [".heic", ".heif"], "raw" => PhotoFormats.Raw, "video" => PhotoFormats.Video, _ => [] };
                return extensions.Count == 0 ? "0" : string.Join(" OR ", extensions.Select(e => $"f.path LIKE '%{e}'"));
            case RuleKind.Folder when rule.Value.Split('|', 2) is [var id, var sub] && long.TryParse(id, CultureInfo.InvariantCulture, out var folder):
                args.Add((name, folder));
                if (sub.Length == 0) return $"f.folder_id={name}";
                args.Add((name + "s", sub + Path.DirectorySeparatorChar));
                return $"f.folder_id={name} AND substr(f.path, 1, length({name}s)) = {name}s COLLATE NOCASE";
            case RuleKind.Date when Range(rule.Value) is var (from, to):
                args.Add((name, from.Ticks));
                args.Add((name + "t", to.Ticks));
                return $"{LibraryDatabase.Taken} >= {name} AND {LibraryDatabase.Taken} < {name}t";
            default: return "0";
        }
    }

    private static (DateTime From, DateTime To)? Range(string value)
    {
        foreach (var (format, next) in new (string, Func<DateTime, DateTime>)[]
                 { ("yyyy", d => d.AddYears(1)), ("yyyy-MM", d => d.AddMonths(1)), ("yyyy-MM-dd", d => d.AddDays(1)) })
            if (DateTime.TryParseExact(value, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)) return (from, next(from));
        return null;
    }
}

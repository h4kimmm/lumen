using System.Globalization;
using System.Text.RegularExpressions;

namespace Lumen.Core.Writing;

/// <summary>Le coordinate di un luogo, come si copiano da una mappa.</summary>
public static partial class Coordinates
{
    /// <summary>Accetta "38.7139, -9.1394", "38,7139 -9,1394" e "38°42'50.0"N 9°08'22.0"W". Null se il testo non è un luogo.</summary>
    public static (double Latitude, double Longitude)? Parse(string text)
    {
        text = text.Trim();
        if (Degrees().Matches(text) is { Count: 2 } parts && parts[0].Length + parts[1].Length >= text.Replace(" ", "").Replace(",", "").Length - 2)
        {
            var (a, b) = (Value(parts[0]), Value(parts[1]));
            if (!"NS".Contains(char.ToUpperInvariant(parts[0].Groups[4].Value[0])) || "NS".Contains(char.ToUpperInvariant(parts[1].Groups[4].Value[0]))) return null;
            return Valid(a, b);
        }
        if (Decimals().Match(text) is not { Success: true } match) return null;
        return Valid(Number(match.Groups[1].Value), Number(match.Groups[2].Value));
    }

    public static string Format(double latitude, double longitude) =>
        string.Create(CultureInfo.InvariantCulture, $"{Math.Round(latitude, 6):0.######}, {Math.Round(longitude, 6):0.######}");

    private static (double, double)? Valid(double latitude, double longitude) =>
        Math.Abs(latitude) <= 90 && Math.Abs(longitude) <= 180 && (latitude, longitude) != (0, 0) ? (latitude, longitude) : null;

    private static double Number(string text) => double.Parse(text.Replace(',', '.'), CultureInfo.InvariantCulture);

    private static double Value(Match part)
    {
        var value = Number(part.Groups[1].Value) + (part.Groups[2].Success ? Number(part.Groups[2].Value) / 60 : 0) + (part.Groups[3].Success ? Number(part.Groups[3].Value) / 3600 : 0);
        // O sta per Ovest, come scrivono le mappe in italiano.
        return "SWO".Contains(char.ToUpperInvariant(part.Groups[4].Value[0])) ? -value : value;
    }

    [GeneratedRegex(@"^([+-]?\d{1,3}(?:[.,]\d+)?)\s*(?:[;,]\s*|\s+)([+-]?\d{1,3}(?:[.,]\d+)?)$")]
    private static partial Regex Decimals();

    [GeneratedRegex(@"(\d{1,3}(?:[.,]\d+)?)\s*°\s*(?:(\d{1,2}(?:[.,]\d+)?)\s*['′’]\s*)?(?:(\d{1,2}(?:[.,]\d+)?)\s*(?:[""″”]|'')\s*)?([NSEWOnsewo])")]
    private static partial Regex Degrees();
}

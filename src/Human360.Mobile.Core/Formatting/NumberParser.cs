using System.Globalization;
using System.Text.RegularExpressions;

namespace Human360.Mobile.Core.Formatting;

public enum NumberProblem
{
    None,
    Empty,
    NotNumber,
    NotInteger,
    TooManyDecimals,
}

public readonly record struct NumberParseResult(decimal Value, NumberProblem Problem)
{
    public bool IsValid => Problem == NumberProblem.None;
}

/// <summary>
/// Parses typed numbers. Accepts "36,8" (Turkish) and "36.8" (invariant) alike. The separator is normalised
/// before parsing, because parsing "36.8" with tr-TR would read the dot as a thousands separator.
/// </summary>
public static class NumberParser
{
    private static readonly Regex Shape = new(@"^[0-9]+([.,][0-9]+)?$", RegexOptions.CultureInvariant);

    public static NumberParseResult Parse(string? text, int decimals)
    {
        // Only the ends are trimmed: "1 18" must stay invalid.
        var cleaned = (text ?? string.Empty).Trim();
        if (cleaned.Length == 0) return new(0, NumberProblem.Empty);
        if (!Shape.IsMatch(cleaned)) return new(0, NumberProblem.NotNumber);

        var parts = cleaned.Split(',', '.');
        if (parts.Length == 2)
        {
            // Trailing zeros beyond the limit ("36,80") are harmless; any non-zero digit beyond it is not.
            var fraction = parts[1];
            if (decimals == 0 && fraction.Any(c => c != '0')) return new(0, NumberProblem.NotInteger);
            if (decimals > 0 && fraction.Length > decimals && fraction[decimals..].Any(c => c != '0'))
                return new(0, NumberProblem.TooManyDecimals);
        }

        var normalised = cleaned.Replace(',', '.');
        return decimal.TryParse(normalised, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? new(value, NumberProblem.None)
            : new(0, NumberProblem.NotNumber); // too many digits for decimal
    }
}

namespace Human360.Domain.Auth;

/// <summary>
/// Turkish mobile numbers in E.164 form ("+905550000000"). Accepts the ways people write them:
/// "+90 555 000 00 00", "0555 000 00 00", "555 000 00 00", "90 555 ...", "0090 555 ...", with spaces, dashes,
/// dots and brackets. Only mobile numbers (national part starts with 5) are valid.
/// </summary>
public static class PhoneNumber
{
    /// <summary>Normalised number of the demo user (seeded in demo mode).</summary>
    public const string Demo = "+905550000000";

    public static string? Normalise(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;

        var trimmed = input.Trim();
        var hasPlus = trimmed.StartsWith('+');
        var digits = new System.Text.StringBuilder(trimmed.Length);
        for (var i = 0; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            if (c is >= '0' and <= '9') digits.Append(c);
            else if (c == '+' && i == 0) continue;
            else if (c is ' ' or '-' or '.' or '(' or ')') continue; // formatting only
            else return null;
        }

        var d = digits.ToString();
        if (hasPlus || d.StartsWith("00", StringComparison.Ordinal))
        {
            if (d.StartsWith("00", StringComparison.Ordinal)) d = d[2..];
            if (!d.StartsWith("90", StringComparison.Ordinal)) return null;
            d = d[2..];
        }
        else if (d.StartsWith('0')) d = d[1..];
        else if (d.Length == 12 && d.StartsWith("90", StringComparison.Ordinal)) d = d[2..];

        if (d.Length != 10 || d[0] != '5') return null;
        return "+90" + d;
    }

    /// <summary>"+90 555 000 00 00" for display.</summary>
    public static string Format(string e164) =>
        e164.Length == 13 && e164.StartsWith("+90", StringComparison.Ordinal)
            ? $"+90 {e164[3..6]} {e164[6..9]} {e164[9..11]} {e164[11..13]}"
            : e164;
}

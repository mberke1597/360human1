namespace Human360.Mobile.Core.Formatting;

/// <summary>Turkish mobile numbers: "5XXXXXXXXX" with optional +90 / 90 / 0 in front and spaces, dashes or brackets.</summary>
public static class TurkishPhone
{
    /// <summary>Returns the ten national digits ("5321234567"), or null when it is not a Turkish mobile number.</summary>
    public static string? TryNational(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var digits = new string(input.Where(char.IsAsciiDigit).ToArray());
        if (digits.StartsWith("90", StringComparison.Ordinal) && digits.Length == 12) digits = digits[2..];
        else if (digits.StartsWith('0') && digits.Length == 11) digits = digits[1..];
        return digits.Length == 10 && digits[0] == '5' ? digits : null;
    }

    /// <summary>"+905321234567" or null.</summary>
    public static string? TryNormalize(string? input) => TryNational(input) is { } n ? "+90" + n : null;
}

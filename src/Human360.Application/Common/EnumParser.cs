namespace Human360.Application.Common;

public static class EnumParser
{
    /// <summary>Case-insensitive parse by name only (numeric strings are rejected).</summary>
    public static bool TryParseName<TEnum>(string? text, out TEnum value) where TEnum : struct, Enum
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var name = Enum.GetNames<TEnum>()
            .FirstOrDefault(n => string.Equals(n, text.Trim(), StringComparison.OrdinalIgnoreCase));
        return name is not null && Enum.TryParse(name, out value);
    }
}

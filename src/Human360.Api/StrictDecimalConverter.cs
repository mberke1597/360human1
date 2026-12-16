using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Human360.Api;

/// <summary>
/// Reads JSON numbers as <see cref="decimal"/> but rejects tokens with more than <see cref="MaxFractionDigits"/>
/// significant fractional digits, and exponent notation (1e2), instead of letting the decimal parser round them silently (F12).
/// No health value needs more than a few decimals; the domain rule on the type's own decimals still applies.
/// </summary>
public sealed class StrictDecimalConverter : JsonConverter<decimal>
{
    public const int MaxFractionDigits = 10;

    public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.Number) throw new JsonException("A JSON number is required.");

        var raw = reader.HasValueSequence ? reader.ValueSequence.ToArray() : reader.ValueSpan.ToArray();
        var text = Encoding.UTF8.GetString(raw);
        if (text.Contains('e') || text.Contains('E'))
            throw new JsonException("Exponent notation is not accepted.");
        var dot = text.IndexOf('.');
        if (dot >= 0 && text[(dot + 1)..].TrimEnd('0').Length > MaxFractionDigits)
            throw new JsonException("Too many decimal places.");

        if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            throw new JsonException("The number is out of range.");
        return value;
    }

    public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value);
}

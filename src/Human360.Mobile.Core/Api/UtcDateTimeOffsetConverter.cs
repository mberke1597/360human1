using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Human360.Mobile.Core.Api;

/// <summary>
/// Writes DateTimeOffset as UTC in the contract's form ("2026-11-23T09:42:00Z"), not "+00:00".
/// Sub-second precision is dropped; the UI works to the minute.
/// </summary>
public sealed class UtcDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    private const string Format = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.GetDateTimeOffset();

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToUniversalTime().ToString(Format, CultureInfo.InvariantCulture));
}

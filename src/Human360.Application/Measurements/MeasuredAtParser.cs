using System.Globalization;
using System.Text.RegularExpressions;

namespace Human360.Application.Measurements;

/// <summary>
/// Parses the request's <c>measuredAt</c>. Only an ISO 8601 date-time with an explicit offset is accepted
/// (<c>2026-11-23T09:42:00Z</c>, <c>...+03:00</c>). A value without offset would be read as server-local time
/// and a date-only value as midnight, both silently shifting the reading (F7).
/// </summary>
public static partial class MeasuredAtParser
{
    public const string InvalidMessage =
        "Ölçüm zamanı saat dilimiyle birlikte ISO 8601 biçiminde olmalı (ör. 2026-11-23T09:42:00Z).";

    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}(:[0-9]{2}(\.[0-9]{1,7})?)?(Z|[+-][0-9]{2}:[0-9]{2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    public static bool TryParse(string? text, out DateTimeOffset value)
    {
        value = default;
        return text is not null
            && Shape().IsMatch(text)
            && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }
}

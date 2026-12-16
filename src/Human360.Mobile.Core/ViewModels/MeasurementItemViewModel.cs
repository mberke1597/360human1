using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Formatting;

namespace Human360.Mobile.Core.ViewModels;

/// <summary>One row of the history list, already formatted for display. The UI picks the colours.</summary>
public sealed class MeasurementItemViewModel
{
    public int Id { get; private init; }

    public MeasurementType Type { get; private init; }

    public string DisplayName { get; private init; } = string.Empty;

    /// <summary>"118 bpm", "138/92 mmHg", "37,8 °C".</summary>
    public string ValueText { get; private init; } = string.Empty;

    public HealthStatus? HealthStatus { get; private init; }

    /// <summary>İyi / Orta / Kötü, or "belirtilmedi" when it was not given (D51).</summary>
    public string HealthLabel { get; private init; } = string.Empty;

    public string? Note { get; private init; }

    /// <summary>"Bugün 09:42", "Dün 18:10", "21 Kas 08:05".</summary>
    public string MeasuredAtText { get; private init; } = string.Empty;

    /// <summary>"21 Kas 2026 08:05", for tooltips or detail text.</summary>
    public string MeasuredAtFullText { get; private init; } = string.Empty;

    /// <summary>Taken from the server's isOutOfRange flag.</summary>
    public bool IsOutOfRange { get; private init; }

    /// <summary>
    /// Shown on out-of-range rows: "▲ Yüksek", "▼ Düşük", "Büyük ▲ Yüksek" (blood pressure) or "Aralık dışı"
    /// when the type rules are not loaded. Null when the row is in range. Position against the range, not health.
    /// </summary>
    public string? OutOfRangeText { get; private init; }

    /// <summary>
    /// The whole row as one sentence for screen readers (the child labels are hidden from them):
    /// type, value with unit, direction, overall status, note and time.
    /// </summary>
    public string AccessibleDescription { get; private init; } = string.Empty;

    public static MeasurementItemViewModel Create(
        Measurement measurement, MeasurementTypeInfo? info, DateTimeOffset now, TimeZoneInfo zone)
    {
        // Same fallback as the web client when the type list is not loaded yet.
        var decimals = info?.Decimals ?? (measurement.Value % 1 == 0 ? 0 : 1);
        var value = TurkishFormat.Value(measurement.Value, measurement.SecondaryValue, decimals);

        var displayName = info?.DisplayName ?? measurement.Type.ToString();
        var valueText = $"{value} {measurement.Unit}";
        var healthLabel = TurkishFormat.HealthLabel(measurement.HealthStatus);
        var measuredAtText = TurkishFormat.When(measurement.MeasuredAt, now, zone);
        var note = string.IsNullOrWhiteSpace(measurement.Note) ? null : measurement.Note;

        string? outOfRangeText = null;
        string? spokenRange = null;
        if (measurement.IsOutOfRange)
        {
            outOfRangeText = RangeCheck.DirectionText(info, measurement.Value, measurement.SecondaryValue, true);
            var spoken = RangeCheck.SpokenDirectionText(info, measurement.Value, measurement.SecondaryValue, true);
            spokenRange = spoken is null or "Aralık dışı" ? "Aralık dışı" : $"Aralık dışı: {spoken}";
        }

        var parts = new List<string?>
        {
            displayName,
            valueText.Replace("/", " bölü ", StringComparison.Ordinal),
            spokenRange,
            $"Genel durum: {healthLabel}",
            note is null ? null : $"Not: {note}",
            measuredAtText,
        };

        return new MeasurementItemViewModel
        {
            Id = measurement.Id,
            Type = measurement.Type,
            DisplayName = displayName,
            ValueText = valueText,
            HealthStatus = measurement.HealthStatus,
            HealthLabel = healthLabel,
            Note = note,
            MeasuredAtText = measuredAtText,
            MeasuredAtFullText = TurkishFormat.Full(measurement.MeasuredAt, zone),
            IsOutOfRange = measurement.IsOutOfRange,
            OutOfRangeText = outOfRangeText,
            AccessibleDescription = string.Join(", ", parts.Where(p => p is not null)),
        };
    }
}

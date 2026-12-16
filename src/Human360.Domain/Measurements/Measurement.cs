using System.Globalization;

namespace Human360.Domain.Measurements;

/// <summary>A rule violation keyed by the camelCase input field name, with a Turkish message.</summary>
public sealed record MeasurementValidationError(string Field, string Message);

public sealed class MeasurementValidationException(IReadOnlyList<MeasurementValidationError> errors)
    : Exception("Measurement is invalid: " + string.Join(" ", errors.Select(e => e.Message)))
{
    public IReadOnlyList<MeasurementValidationError> Errors { get; } = errors;
}

public sealed class Measurement
{
    public const int NoteMaxLength = 500;

    /// <summary>Clock skew tolerance for "measuredAt must not be in the future".</summary>
    public static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);

    /// <summary>Readings older than this are rejected (wrong device clock or a hostile client, F7).</summary>
    public static readonly DateTime EarliestMeasuredAt = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static class Fields
    {
        public const string Value = "value";
        public const string SecondaryValue = "secondaryValue";
        public const string Note = "note";
        public const string MeasuredAt = "measuredAt";
    }

    // Turkish decimal separator without depending on ICU culture data.

    private Measurement() { } // EF Core

    public int Id { get; private set; }
    public int ElderId { get; private set; }
    public MeasurementType Type { get; private set; }
    public decimal Value { get; private set; }
    public decimal? SecondaryValue { get; private set; }
    /// <summary>Optional (D51): null = not given.</summary>
    public HealthStatus? HealthStatus { get; private set; }
    public string? Note { get; private set; }
    public DateTime MeasuredAt { get; private set; }

    /// <summary>Optional client-generated idempotency key; unique per elder when present.</summary>
    public Guid? ClientId { get; private set; }

    public MeasurementRule Rule => MeasurementRules.For(Type);
    public string Unit => Rule.Unit;
    public bool IsOutOfRange => Rule.IsOutOfRange(Value, SecondaryValue);

    /// <summary>Checks all domain rules; returns an empty list when the input is valid.</summary>
    public static IReadOnlyList<MeasurementValidationError> Validate(
        MeasurementType type, decimal value, decimal? secondaryValue, string? note,
        DateTime measuredAtUtc, DateTime nowUtc)
    {
        var rule = MeasurementRules.For(type);
        var errors = new List<MeasurementValidationError>();

        if (!rule.Input.Contains(value))
            errors.Add(new(Fields.Value, RangeMessage(rule.DisplayName, rule.Input, rule.Unit)));
        else if (DecimalPlaces(value) > rule.Decimals)
            errors.Add(new(Fields.Value, DecimalsMessage(rule.DisplayName, rule.Decimals)));

        if (rule.Secondary is { } secondary)
        {
            if (secondaryValue is not { } s)
                errors.Add(new(Fields.SecondaryValue, $"{secondary.Label} zorunludur."));
            else if (!secondary.Input.Contains(s))
                errors.Add(new(Fields.SecondaryValue, RangeMessage(secondary.Label, secondary.Input, rule.Unit)));
            else if (DecimalPlaces(s) > rule.Decimals)
                errors.Add(new(Fields.SecondaryValue, DecimalsMessage(secondary.Label, rule.Decimals)));
            else if (value <= s)
                // Input sanity only (systolic must exceed diastolic), not a health interpretation.
                errors.Add(new(Fields.SecondaryValue, "Küçük tansiyon, büyük tansiyondan küçük olmalı."));
        }
        else if (secondaryValue is not null)
        {
            errors.Add(new(Fields.SecondaryValue, $"{rule.DisplayName} için ikinci değer girilemez."));
        }

        errors.AddRange(ValidateNoteAndTime(note, measuredAtUtc, nowUtc));

        return errors;
    }

    /// <summary>The type-independent rules (note and measuredAt), also used when the type or value is missing.</summary>
    public static IReadOnlyList<MeasurementValidationError> ValidateNoteAndTime(string? note, DateTime measuredAtUtc, DateTime nowUtc)
    {
        var errors = new List<MeasurementValidationError>();

        if (note is not null && note.Trim().Length > NoteMaxLength)
            errors.Add(new(Fields.Note, $"Not en fazla {NoteMaxLength} karakter olabilir."));
        else if (note is not null && note.Any(IsForbiddenNoteChar))
            errors.Add(new(Fields.Note, "Not geçersiz kontrol karakterleri içeriyor."));

        if (measuredAtUtc > nowUtc + FutureTolerance)
            errors.Add(new(Fields.MeasuredAt, "Ölçüm zamanı gelecekte olamaz."));
        else if (measuredAtUtc < EarliestMeasuredAt)
            errors.Add(new(Fields.MeasuredAt, "Ölçüm zamanı 1 Ocak 2000 tarihinden önce olamaz."));

        return errors;
    }

    /// <summary>C0/C1 controls (except tab, LF, CR), bidi marks and overrides/isolates, line/paragraph separators and the BOM (F9).
    /// Zero-width joiners U+200B-U+200D stay allowed: some scripts need them.</summary>
    private static bool IsForbiddenNoteChar(char c) =>
        c is not ('\n' or '\r' or '\t')
        && (char.IsControl(c)
            || c is '\u200E' or '\u200F' or '\u061C' or '\u2028' or '\u2029' or '\uFEFF'
            || c is >= '\u202A' and <= '\u202E'
            || c is >= '\u2066' and <= '\u2069');

    /// <summary>Creates a measurement; throws <see cref="MeasurementValidationException"/> if any rule is violated.</summary>
    public static Measurement Create(
        int elderId, MeasurementType type, decimal value, decimal? secondaryValue,
        HealthStatus? healthStatus, string? note, DateTime measuredAtUtc, DateTime nowUtc,
        Guid? clientId = null)
    {
        if (measuredAtUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("measuredAt must be UTC.", nameof(measuredAtUtc));

        var errors = Validate(type, value, secondaryValue, note, measuredAtUtc, nowUtc);
        if (errors.Count > 0) throw new MeasurementValidationException(errors);

        var trimmedNote = note?.Trim();
        return new Measurement
        {
            ElderId = elderId,
            Type = type,
            Value = value,
            SecondaryValue = secondaryValue,
            HealthStatus = healthStatus,
            Note = string.IsNullOrEmpty(trimmedNote) ? null : trimmedNote,
            MeasuredAt = measuredAtUtc,
            ClientId = clientId,
        };
    }

    private static string RangeMessage(string name, ValueRange range, string unit) =>
        $"{name} {Format(range.Min)} ile {Format(range.Max)} {unit} arasında olmalı.";

    private static string DecimalsMessage(string name, int decimals) =>
        decimals == 0 ? $"{name} tam sayı olmalı." : $"{name} en fazla {decimals} ondalık basamak içermeli.";

    private static string Format(decimal d) => d.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',');

    private static int DecimalPlaces(decimal d)
    {
        d = Math.Abs(d);
        var places = 0;
        while (d != decimal.Truncate(d)) { d *= 10; places++; }
        return places;
    }
}

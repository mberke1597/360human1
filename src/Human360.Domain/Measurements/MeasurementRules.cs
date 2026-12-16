namespace Human360.Domain.Measurements;

/// <summary>Inclusive numeric range.</summary>
public readonly record struct ValueRange(decimal Min, decimal Max)
{
    public bool Contains(decimal value) => value >= Min && value <= Max;
}

/// <summary>Secondary value rule (diastolic / "küçük tansiyon" for blood pressure).</summary>
public sealed record SecondaryValueRule(string Label, ValueRange Normal, ValueRange Input);

/// <summary>Unit, decimals, normal range and accepted input range for one measurement type.</summary>
public sealed record MeasurementRule(
    MeasurementType Type,
    string DisplayName,
    string Unit,
    int Decimals,
    ValueRange Normal,
    ValueRange Input,
    SecondaryValueRule? Secondary)
{
    public bool HasSecondary => Secondary is not null;

    public bool IsOutOfRange(decimal value, decimal? secondaryValue) =>
        !Normal.Contains(value)
        || (Secondary is not null && secondaryValue is { } s && !Secondary.Normal.Contains(s));
}

/// <summary>
/// Range rules from plan §7. PoC placeholders, not medical advice;
/// must be reviewed by a physician before real use.
/// </summary>
public static class MeasurementRules
{
    public static readonly MeasurementRule Pulse = new(
        MeasurementType.Pulse, "Nabız", "bpm", 0,
        Normal: new(60, 100), Input: new(20, 250), Secondary: null);

    public static readonly MeasurementRule BloodPressure = new(
        MeasurementType.BloodPressure, "Tansiyon", "mmHg", 0,
        Normal: new(90, 140), Input: new(50, 300),
        Secondary: new SecondaryValueRule("Küçük tansiyon", Normal: new(60, 90), Input: new(30, 200)));

    public static readonly MeasurementRule BloodSugar = new(
        MeasurementType.BloodSugar, "Kan şekeri", "mg/dL", 0,
        Normal: new(70, 140), Input: new(20, 600), Secondary: null);

    public static readonly MeasurementRule Temperature = new(
        MeasurementType.Temperature, "Ateş", "°C", 1,
        Normal: new(36.0m, 37.5m), Input: new(30, 45), Secondary: null);

    /// <summary>All rules in display order.</summary>
    public static IReadOnlyList<MeasurementRule> All { get; } = [Pulse, BloodPressure, BloodSugar, Temperature];

    public static MeasurementRule For(MeasurementType type) =>
        All.FirstOrDefault(r => r.Type == type)
        ?? throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown measurement type.");
}

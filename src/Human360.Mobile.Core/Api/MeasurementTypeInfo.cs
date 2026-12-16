namespace Human360.Mobile.Core.Api;

/// <summary>Secondary value rule, e.g. diastolic ("Küçük tansiyon") for blood pressure.</summary>
public sealed record SecondaryRange(
    string Label,
    decimal NormalMin,
    decimal NormalMax,
    decimal InputMin,
    decimal InputMax);

/// <summary>One entry of GET /api/measurement-types. Min/max refer to the primary value.</summary>
public sealed record MeasurementTypeInfo(
    MeasurementType Type,
    string DisplayName,
    string Unit,
    int Decimals,
    decimal NormalMin,
    decimal NormalMax,
    decimal InputMin,
    decimal InputMax,
    bool HasSecondary,
    SecondaryRange? Secondary);

namespace Human360.Mobile.Core.Api;

/// <summary>One stored measurement (list item and POST response).</summary>
public sealed record Measurement(
    int Id,
    int ElderId,
    MeasurementType Type,
    decimal Value,
    decimal? SecondaryValue,
    string Unit,
    HealthStatus? HealthStatus,
    string? Note,
    DateTimeOffset MeasuredAt,
    bool IsOutOfRange,
    Guid? ClientId = null);

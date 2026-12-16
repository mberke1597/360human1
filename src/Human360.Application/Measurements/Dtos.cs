using Human360.Domain.Measurements;

namespace Human360.Application.Measurements;

public sealed record SecondaryRangeDto(string Label, decimal NormalMin, decimal NormalMax, decimal InputMin, decimal InputMax);

public sealed record MeasurementTypeDto(
    MeasurementType Type,
    string DisplayName,
    string Unit,
    int Decimals,
    decimal NormalMin,
    decimal NormalMax,
    decimal InputMin,
    decimal InputMax,
    bool HasSecondary,
    SecondaryRangeDto? Secondary);

public sealed record MeasurementDto(
    int Id,
    int ElderId,
    MeasurementType Type,
    decimal Value,
    decimal? SecondaryValue,
    string Unit,
    HealthStatus? HealthStatus,
    string? Note,
    DateTime MeasuredAt,
    bool IsOutOfRange,
    Guid? ClientId = null)
{
    public static MeasurementDto From(Measurement m) => new(
        m.Id, m.ElderId, m.Type, Normalize(m.Value), m.SecondaryValue is { } s ? Normalize(s) : null,
        m.Unit, m.HealthStatus, m.Note, DateTime.SpecifyKind(m.MeasuredAt, DateTimeKind.Utc), m.IsOutOfRange, m.ClientId);

    /// <summary>Drops trailing zeros (e.g. 118.0 from numeric(6,1) → 118) so JSON matches the contract.</summary>
    private static decimal Normalize(decimal d) => d / 1.0000000000000000000000000000m;
}

/// <summary>
/// POST body. Type, HealthStatus and MeasuredAt are strings (HealthStatus is optional, D51) so that unknown values produce
/// field-keyed Turkish validation errors instead of a JSON binding failure. MeasuredAt must be an
/// ISO 8601 date-time with an explicit offset (see <see cref="MeasuredAtParser"/>).
/// </summary>
public sealed record AddMeasurementRequest(
    string? Type,
    decimal? Value,
    decimal? SecondaryValue,
    string? HealthStatus,
    string? Note,
    string? MeasuredAt,
    Guid? ClientId = null);

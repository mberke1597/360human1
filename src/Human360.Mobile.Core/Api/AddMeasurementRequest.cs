namespace Human360.Mobile.Core.Api;

/// <summary>
/// Body of POST /api/elders/{id}/measurements. Null <see cref="MeasuredAt"/> means "now" on the server.
/// Pass UTC values. <see cref="ClientId"/> is the idempotency key (api-contract.md): create it once per reading
/// and reuse it on every retry of that reading; null means no deduplication.
/// </summary>
public sealed record AddMeasurementRequest(
    MeasurementType Type,
    decimal Value,
    decimal? SecondaryValue,
    HealthStatus? HealthStatus,
    string? Note,
    DateTimeOffset? MeasuredAt,
    Guid? ClientId = null);

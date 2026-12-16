using Human360.Domain.Elders;
using Human360.Domain.Measurements;

namespace Human360.Application.Abstractions;

public interface IElderRepository
{
    Task<Elder?> GetByIdAsync(int id, CancellationToken ct = default);
    Task<bool> ExistsAsync(int id, CancellationToken ct = default);
}

public interface IMeasurementRepository
{
    /// <summary>
    /// Measurements of an elder, newest <c>MeasuredAt</c> first (ties: newest Id first), optionally filtered by type
    /// and by <c>MeasuredAt</c> (<paramref name="fromUtc"/> inclusive, <paramref name="toUtc"/> exclusive), at most
    /// <paramref name="limit"/> rows. Filtering and limiting happen in the database query.
    /// </summary>
    Task<IReadOnlyList<Measurement>> ListByElderAsync(
        int elderId, MeasurementType? type, DateTime? fromUtc, DateTime? toUtc, int limit, CancellationToken ct = default);

    Task<Measurement?> GetByIdAsync(int elderId, int id, CancellationToken ct = default);

    /// <summary>The elder's measurement saved with this client-generated key, or null.</summary>
    Task<Measurement?> GetByClientIdAsync(int elderId, Guid clientId, CancellationToken ct = default);

    /// <summary>
    /// Persists the measurement (assigns its Id). Returns false, saving nothing, when its
    /// (ElderId, ClientId) is already taken (a concurrent duplicate); true otherwise.
    /// </summary>
    Task<bool> AddAsync(Measurement measurement, CancellationToken ct = default);
}

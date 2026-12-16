using Human360.Domain.Auth;
using Human360.Domain.Consents;
using Human360.Domain.Elders;
using Human360.Domain.Measurements;

namespace Human360.Application.Abstractions;

public interface IElderRepository
{
    Task<Elder?> GetByIdAsync(int id, CancellationToken ct = default);
    Task<bool> ExistsAsync(int id, CancellationToken ct = default);

    /// <summary>Creates the elder (assigns its Id) and the owner's access row. Nothing is left behind when the second step fails.</summary>
    Task AddWithOwnerAsync(Elder elder, ElderAccess ownerAccess, CancellationToken ct = default);

    /// <summary>Changes the name. False when the elder does not exist.</summary>
    Task<bool> RenameAsync(int id, string fullName, CancellationToken ct = default);
}

public interface IConsentRepository
{
    Task AddAsync(Consent consent, CancellationToken ct = default);

    /// <summary>All consents of the elder (any status), newest first. Not tracked.</summary>
    Task<IReadOnlyList<Consent>> ListByElderAsync(int elderId, CancellationToken ct = default);

    /// <summary>All consents of the given elders (any status), not tracked.</summary>
    Task<IReadOnlyList<Consent>> ListByEldersAsync(IReadOnlyCollection<int> elderIds, CancellationToken ct = default);

    /// <summary>A tracked consent of this elder, or null.</summary>
    Task<Consent?> GetForUpdateAsync(int elderId, int consentId, CancellationToken ct = default);

    Task SaveAsync(Consent consent, CancellationToken ct = default);

    /// <summary>The tracked active consents of this elder (normally at most one; more only in legacy data).</summary>
    Task<IReadOnlyList<Consent>> ListActiveForUpdateAsync(int elderId, CancellationToken ct = default);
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

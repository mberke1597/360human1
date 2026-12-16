using Human360.Application.Abstractions;
using Human360.Domain.Auth;
using Human360.Domain.Consents;
using Human360.Domain.Elders;
using Human360.Domain.Measurements;
using Microsoft.EntityFrameworkCore;

namespace Human360.Infrastructure.Persistence;

public sealed class ElderRepository(Human360DbContext db) : IElderRepository
{
    public Task<Elder?> GetByIdAsync(int id, CancellationToken ct = default) =>
        db.Elders.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, ct);

    public Task<bool> ExistsAsync(int id, CancellationToken ct = default) =>
        db.Elders.AnyAsync(e => e.Id == id, ct);

    public async Task AddWithOwnerAsync(Elder elder, ElderAccess ownerAccess, CancellationToken ct = default)
    {
        db.Elders.Add(elder);
        await db.SaveChangesAsync(ct);
        try
        {
            db.ElderAccesses.Add(new ElderAccess(ownerAccess.UserId, elder.Id, ownerAccess.Role, ownerAccess.CreatedAt));
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            // Never leave an elder nobody can reach.
            db.ChangeTracker.Clear();
            await db.Elders.Where(e => e.Id == elder.Id).ExecuteDeleteAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<bool> RenameAsync(int id, string fullName, CancellationToken ct = default)
    {
        var elder = await db.Elders.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (elder is null) return false;
        elder.Rename(fullName);
        await db.SaveChangesAsync(ct);
        return true;
    }
}

public sealed class ConsentRepository(Human360DbContext db) : IConsentRepository
{
    public async Task AddAsync(Consent consent, CancellationToken ct = default)
    {
        db.Consents.Add(consent);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<Consent>> ListByElderAsync(int elderId, CancellationToken ct = default) =>
        await db.Consents.AsNoTracking().Where(c => c.ElderId == elderId)
            .OrderByDescending(c => c.GivenAt).ThenByDescending(c => c.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<Consent>> ListByEldersAsync(IReadOnlyCollection<int> elderIds, CancellationToken ct = default) =>
        await db.Consents.AsNoTracking().Where(c => elderIds.Contains(c.ElderId)).ToListAsync(ct);

    public Task<Consent?> GetForUpdateAsync(int elderId, int consentId, CancellationToken ct = default) =>
        db.Consents.FirstOrDefaultAsync(c => c.ElderId == elderId && c.Id == consentId, ct);

    public async Task SaveAsync(Consent consent, CancellationToken ct = default) => await db.SaveChangesAsync(ct);

    public async Task<IReadOnlyList<Consent>> ListActiveForUpdateAsync(int elderId, CancellationToken ct = default) =>
        await db.Consents.Where(c => c.ElderId == elderId && c.Status == ConsentStatus.Active).ToListAsync(ct);
}

public sealed class MeasurementRepository(Human360DbContext db) : IMeasurementRepository
{
    public async Task<IReadOnlyList<Measurement>> ListByElderAsync(
        int elderId, MeasurementType? type, DateTime? fromUtc, DateTime? toUtc, int limit, CancellationToken ct = default)
    {
        var query = db.Measurements.AsNoTracking().Where(m => m.ElderId == elderId);
        if (type is { } t) query = query.Where(m => m.Type == t);
        if (fromUtc is { } from) query = query.Where(m => m.MeasuredAt >= from);
        if (toUtc is { } to) query = query.Where(m => m.MeasuredAt < to);
        return await query.OrderByDescending(m => m.MeasuredAt).ThenByDescending(m => m.Id).Take(limit).ToListAsync(ct);
    }

    public Task<Measurement?> GetByIdAsync(int elderId, int id, CancellationToken ct = default) =>
        db.Measurements.AsNoTracking().FirstOrDefaultAsync(m => m.ElderId == elderId && m.Id == id, ct);

    public Task<Measurement?> GetByClientIdAsync(int elderId, Guid clientId, CancellationToken ct = default) =>
        db.Measurements.AsNoTracking().FirstOrDefaultAsync(m => m.ElderId == elderId && m.ClientId == clientId, ct);

    public async Task<bool> AddAsync(Measurement measurement, CancellationToken ct = default)
    {
        db.Measurements.Add(measurement);
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException ex) when (measurement.ClientId is not null && IsUniqueViolation(ex))
        {
            db.Entry(measurement).State = EntityState.Detached;
            return false;
        }
    }

    /// <summary>PostgreSQL SQLSTATE 23505 (unique_violation) on the ClientId index only; other violations propagate.</summary>
    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is Npgsql.PostgresException { SqlState: "23505", ConstraintName: Human360DbContext.ClientIdIndexName };
}

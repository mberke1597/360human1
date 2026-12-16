using Human360.Application.Abstractions;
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

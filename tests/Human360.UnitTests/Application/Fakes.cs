using System.Reflection;
using Human360.Application.Abstractions;
using Human360.Domain.Elders;
using Human360.Domain.Measurements;

namespace Human360.UnitTests.Application;

internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

internal sealed class FakeElderRepository(params Elder[] elders) : IElderRepository
{
    public Task<Elder?> GetByIdAsync(int id, CancellationToken ct = default) =>
        Task.FromResult(elders.FirstOrDefault(e => e.Id == id));

    public Task<bool> ExistsAsync(int id, CancellationToken ct = default) =>
        Task.FromResult(elders.Any(e => e.Id == id));
}

internal sealed class FakeMeasurementRepository : IMeasurementRepository
{
    private static readonly PropertyInfo IdProperty = typeof(Measurement).GetProperty(nameof(Measurement.Id))!;
    public List<Measurement> Items { get; } = [];

    public Task<IReadOnlyList<Measurement>> ListByElderAsync(
        int elderId, MeasurementType? type, DateTime? fromUtc, DateTime? toUtc, int limit, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Measurement>>(Items
            .Where(m => m.ElderId == elderId && (type is null || m.Type == type)
                && (fromUtc is null || m.MeasuredAt >= fromUtc) && (toUtc is null || m.MeasuredAt < toUtc))
            .OrderByDescending(m => m.MeasuredAt).ThenByDescending(m => m.Id)
            .Take(limit)
            .ToList());

    public Task<Measurement?> GetByIdAsync(int elderId, int id, CancellationToken ct = default) =>
        Task.FromResult(Items.FirstOrDefault(m => m.ElderId == elderId && m.Id == id));

    /// <summary>Set to simulate a concurrent POST that inserts the same key between the lookup and the insert.</summary>
    public Func<Measurement>? RaceWinner { get; set; }

    /// <summary>Number of next inserts that report a duplicate although no row exists.</summary>
    public int DuplicateWithoutWinner { get; set; }

    public Task<Measurement?> GetByClientIdAsync(int elderId, Guid clientId, CancellationToken ct = default) =>
        Task.FromResult(Items.FirstOrDefault(m => m.ElderId == elderId && m.ClientId == clientId));

    public Task<bool> AddAsync(Measurement measurement, CancellationToken ct = default)
    {
        if (RaceWinner is { } win)
        {
            RaceWinner = null;
            Insert(win());
            return Task.FromResult(false);
        }
        if (DuplicateWithoutWinner > 0)
        {
            DuplicateWithoutWinner--;
            return Task.FromResult(false);
        }
        if (measurement.ClientId is { } id && Items.Any(m => m.ElderId == measurement.ElderId && m.ClientId == id))
            return Task.FromResult(false);
        Insert(measurement);
        return Task.FromResult(true);
    }

    private void Insert(Measurement measurement)
    {
        IdProperty.SetValue(measurement, Items.Count + 1); // simulate DB-generated id
        Items.Add(measurement);
    }
}

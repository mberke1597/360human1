using System.Reflection;
using Human360.Application.Abstractions;
using Human360.Domain.Auth;
using Human360.Domain.Consents;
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

    public Task AddWithOwnerAsync(Elder elder, ElderAccess ownerAccess, CancellationToken ct = default) => Task.CompletedTask;

    public Task<bool> RenameAsync(int id, string fullName, CancellationToken ct = default) => Task.FromResult(false);
}

internal sealed class FakeConsentRepository : IConsentRepository
{
    public List<Consent> Items { get; } = [];

    /// <summary>A repository holding one active consent for elder <paramref name="elderId"/> covering all purposes.</summary>
    public static FakeConsentRepository WithConsent(params int[] elderIds)
    {
        var repo = new FakeConsentRepository();
        foreach (var id in elderIds)
            repo.Items.Add(new Consent(id, ConsentSubject.Elder, null, null, false, "v", "h", ConsentPurposes.All, 1, DateTime.UtcNow));
        return repo;
    }

    public Task AddAsync(Consent consent, CancellationToken ct = default)
    {
        typeof(Consent).GetProperty(nameof(Consent.Id))!.SetValue(consent, Items.Count + 1);
        Items.Add(consent);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Consent>> ListByElderAsync(int elderId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Consent>>(Items.Where(c => c.ElderId == elderId).OrderByDescending(c => c.Id).ToList());

    public Task<IReadOnlyList<Consent>> ListByEldersAsync(IReadOnlyCollection<int> elderIds, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Consent>>(Items.Where(c => elderIds.Contains(c.ElderId)).ToList());

    public Task<Consent?> GetForUpdateAsync(int elderId, int consentId, CancellationToken ct = default) =>
        Task.FromResult(Items.FirstOrDefault(c => c.ElderId == elderId && c.Id == consentId));

    public Task SaveAsync(Consent consent, CancellationToken ct = default) => Task.CompletedTask;

    public Task<IReadOnlyList<Consent>> ListActiveForUpdateAsync(int elderId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Consent>>(Items.Where(c => c.ElderId == elderId && c.Status == ConsentStatus.Active).ToList());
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

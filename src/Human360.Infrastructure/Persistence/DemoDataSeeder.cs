using Human360.Domain.Auth;
using Human360.Application.Consents;
using Human360.Domain.Consents;
using Human360.Domain.Elders;
using Human360.Domain.Measurements;
using Microsoft.EntityFrameworkCore;

namespace Human360.Infrastructure.Persistence;

/// <summary>Seeds elder #1 and ~14 sample measurements over the last 7 days, only when the elders table is empty.</summary>
public static class DemoDataSeeder
{
    public const int ElderId = 1;

    public static async Task SeedAsync(Human360DbContext db, DateTime nowUtc, CancellationToken ct = default)
    {
        await SeedDemoUserAsync(db, nowUtc, ct);
        if (await db.Elders.AnyAsync(ct)) return;

        db.Elders.Add(new Elder(ElderId, "Ayşe Demir", new DateOnly(1948, 3, 12)));
        await db.SaveChangesAsync(ct);
        await SeedDemoUserAsync(db, nowUtc, ct);

        var now = new DateTime(nowUtc.Ticks - nowUtc.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc);
        Measurement M(double hoursAgo, MeasurementType type, decimal value, decimal? secondary,
            HealthStatus status, string? note) =>
            Measurement.Create(ElderId, type, value, secondary, status, note, now.AddHours(-hoursAgo), nowUtc);

        var samples = new[]
        {
            M(160,  MeasurementType.BloodPressure, 128,   82,   HealthStatus.Good, "Sabah, kahvaltıdan önce"),
            M(159,  MeasurementType.BloodSugar,    96,    null, HealthStatus.Good, "Açlık"),
            M(134,  MeasurementType.Pulse,         72,    null, HealthStatus.Good, null),
            M(126,  MeasurementType.Temperature,   36.6m, null, HealthStatus.Good, null),
            M(110,  MeasurementType.BloodPressure, 152,   95,   HealthStatus.Fair, "Baş ağrısı var"),
            M(104,  MeasurementType.BloodSugar,    182,   null, HealthStatus.Fair, "Yemekten 1 saat sonra"),
            M(86,   MeasurementType.Pulse,         84,    null, HealthStatus.Good, null),
            M(75,   MeasurementType.Temperature,   37.9m, null, HealthStatus.Poor, "Halsizlik, üşüme"),
            M(62,   MeasurementType.BloodPressure, 135,   85,   HealthStatus.Good, null),
            M(61,   MeasurementType.Temperature,   37.2m, null, HealthStatus.Fair, "Ateş düşüyor"),
            M(38,   MeasurementType.BloodSugar,    104,   null, HealthStatus.Good, "Açlık"),
            M(30,   MeasurementType.Pulse,         58,    null, HealthStatus.Fair, "Öğle uykusundan sonra"),
            M(5,    MeasurementType.BloodPressure, 124,   78,   HealthStatus.Good, null),
            M(1.5,  MeasurementType.Pulse,         118,   null, HealthStatus.Fair, "Merdiven sonrası"),
        };

        db.Measurements.AddRange(samples);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The demo user (<see cref="PhoneNumber.Demo"/>) owns the demo elder. Idempotent: also adds it to a database
    /// that already had the demo elder before sign-in existed. Does nothing until the demo elder exists.
    /// </summary>
    private static async Task SeedDemoUserAsync(Human360DbContext db, DateTime nowUtc, CancellationToken ct)
    {
        if (!await db.Elders.AnyAsync(e => e.Id == ElderId, ct)) return;

        var user = await db.Users.FirstOrDefaultAsync(u => u.PhoneNumber == PhoneNumber.Demo, ct);
        if (user is null)
        {
            user = new User(PhoneNumber.Demo, nowUtc);
            db.Users.Add(user);
            await db.SaveChangesAsync(ct);
        }
        if (!await db.ElderAccesses.AnyAsync(a => a.UserId == user.Id && a.ElderId == ElderId, ct))
        {
            db.ElderAccesses.Add(new ElderAccess(user.Id, ElderId, ElderRole.Owner, nowUtc));
            await db.SaveChangesAsync(ct);
        }

        // The demo elder has a seeded consent (demo data only, no real person) so writing keeps working.
        // Added only when the elder has none at all: a consent withdrawn on purpose is not re-created.
        if (!await db.Consents.AnyAsync(c => c.ElderId == ElderId, ct))
        {
            db.Consents.Add(new Consent(ElderId, ConsentSubject.Elder, null, null, false, Notice.CurrentVersion, Notice.Hash,
                ConsentPurposes.All, user.Id, nowUtc));
            await db.SaveChangesAsync(ct);
        }

        // Elder #1 was inserted with an explicit id: move the PostgreSQL identity sequence past it, or the next
        // POST /api/elders would try id 1 again.
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlRawAsync(
                "SELECT setval(pg_get_serial_sequence('elders', 'Id'), GREATEST((SELECT COALESCE(MAX(\"Id\"), 1) FROM elders), 1))", ct);
    }
}

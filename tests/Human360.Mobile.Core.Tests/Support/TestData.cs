using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Auth;

namespace Human360.Mobile.Core.Tests.Support;

/// <summary>Seed values from api-contract.md, shared by the tests.</summary>
internal static class TestData
{
    /// <summary>12:00 on 1 Dec 2026 in Turkey (UTC+3).</summary>
    public static readonly DateTimeOffset UtcNow = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    public static readonly TimeZoneInfo Zone =
        TimeZoneInfo.CreateCustomTimeZone("UTC+3", TimeSpan.FromHours(3), "UTC+3", "UTC+3");

    public static readonly Elder Elder = new(1, "Ayşe Demir", new DateOnly(1948, 3, 12), 78);

    public static readonly IReadOnlyList<MeasurementTypeInfo> Types =
    [
        new MeasurementTypeInfo(MeasurementType.Pulse, "Nabız", "bpm", 0, 60, 100, 20, 250, false, null),
        new MeasurementTypeInfo(
            MeasurementType.BloodPressure, "Tansiyon", "mmHg", 0, 90, 140, 50, 300, true,
            new SecondaryRange("Küçük tansiyon", 60, 90, 30, 200)),
        new MeasurementTypeInfo(MeasurementType.BloodSugar, "Kan şekeri", "mg/dL", 0, 70, 140, 20, 600, false, null),
        new MeasurementTypeInfo(MeasurementType.Temperature, "Ateş", "°C", 1, 36.0m, 37.5m, 30, 45, false, null),
    ];

    public static MeasurementTypeInfo Info(MeasurementType type) => Types.Single(t => t.Type == type);

    public static readonly AuthTokens Tokens = new(
        "h360_access1", UtcNow.AddMinutes(15), "h360_refresh1", UtcNow.AddDays(30), AuthUser.ForPhone(7, "+905550000000"));

    public static readonly Me MeWithDemoElder = Me.From(AuthUser.ForPhone(7, "+905550000000"), [new ElderSummary(1, "Ayşe Demir", "Owner")]);

    public static StoredSession Stored(string access = "h360_access1", string refresh = "h360_refresh1", int? elderId = 1) =>
        new(access, UtcNow.AddMinutes(15), refresh, UtcNow.AddDays(30), "+905550000000", elderId);

    public static FixedTimeProvider Time() => new(UtcNow, Zone);
}

/// <summary>A clock frozen at one instant, in a fixed zone.</summary>
internal sealed class FixedTimeProvider(DateTimeOffset utcNow, TimeZoneInfo zone) : TimeProvider
{
    private DateTimeOffset _now = utcNow;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;

    public override TimeZoneInfo LocalTimeZone => zone;
}

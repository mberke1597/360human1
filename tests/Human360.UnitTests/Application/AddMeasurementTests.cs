using Human360.Application.Common;
using Human360.Application.Measurements;
using Human360.Domain.Elders;
using Human360.Domain.Measurements;

namespace Human360.UnitTests.Application;

public class AddMeasurementTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 10, 0, 0, TimeSpan.Zero);
    private readonly FakeMeasurementRepository _measurements = new();
    private readonly AddMeasurement _sut;

    public AddMeasurementTests()
    {
        var elders = new FakeElderRepository(new Elder(1, "Ayşe Demir", new DateOnly(1948, 3, 12)));
        _sut = new AddMeasurement(elders, _measurements, FakeConsentRepository.WithConsent(1), new FixedClock(Now));
    }

    private static AddMeasurementRequest Pulse(decimal? value = 118, string? note = "Merdiven sonrası",
        DateTimeOffset? measuredAt = null) =>
        new("Pulse", value, null, "Fair", note, measuredAt?.ToString("o"));

    [Fact]
    public async Task Valid_request_is_saved_and_flagged()
    {
        var result = await _sut.ExecuteAsync(1, Pulse());

        Assert.Equal(ResultStatus.Ok, result.Status);
        var dto = result.Value!;
        Assert.Equal(1, dto.Id);
        Assert.Equal("bpm", dto.Unit);
        Assert.True(dto.IsOutOfRange);
        Assert.Equal(Now.UtcDateTime, dto.MeasuredAt); // defaults to now
        Assert.Single(_measurements.Items);
    }

    [Fact]
    public async Task Future_date_is_rejected()
    {
        var result = await _sut.ExecuteAsync(1, Pulse(measuredAt: Now.AddMinutes(10)));

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Equal(["Ölçüm zamanı gelecekte olamaz."], result.Errors["measuredAt"]);
        Assert.Empty(_measurements.Items);
    }

    [Fact]
    public async Task Small_clock_skew_within_five_minutes_is_allowed()
    {
        var result = await _sut.ExecuteAsync(1, Pulse(measuredAt: Now.AddMinutes(4)));
        Assert.Equal(ResultStatus.Ok, result.Status);
    }

    [Fact]
    public async Task Missing_blood_pressure_secondary_is_rejected()
    {
        var result = await _sut.ExecuteAsync(1, new AddMeasurementRequest("BloodPressure", 130, null, "Good", null, null));

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Equal(["Küçük tansiyon zorunludur."], result.Errors["secondaryValue"]);
    }

    [Fact]
    public async Task Note_longer_than_500_chars_is_rejected()
    {
        var result = await _sut.ExecuteAsync(1, Pulse(note: new string('a', 501)));

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Equal(["Not en fazla 500 karakter olabilir."], result.Errors["note"]);
    }

    [Fact]
    public async Task Note_of_exactly_500_chars_is_accepted()
    {
        var result = await _sut.ExecuteAsync(1, Pulse(note: new string('a', 500)));
        Assert.Equal(ResultStatus.Ok, result.Status);
    }

    [Fact]
    public async Task Value_outside_input_range_gives_turkish_message()
    {
        var result = await _sut.ExecuteAsync(1, Pulse(value: 300));
        Assert.Equal(["Nabız 20 ile 250 bpm arasında olmalı."], result.Errors["value"]);
    }

    [Fact]
    public async Task Missing_and_invalid_fields_are_all_reported()
    {
        var result = await _sut.ExecuteAsync(1, new AddMeasurementRequest("Weight", null, null, "Great", null, null));

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Contains("type", result.Errors.Keys);
        Assert.Contains("value", result.Errors.Keys);
        Assert.Contains("healthStatus", result.Errors.Keys);
    }

    [Fact]
    public async Task Unknown_elder_returns_not_found()
    {
        var result = await _sut.ExecuteAsync(99, Pulse());
        Assert.Equal(ResultStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task GetMeasurements_filters_by_type_and_rejects_unknown_type()
    {
        await _sut.ExecuteAsync(1, Pulse(measuredAt: Now.AddHours(-2)));
        await _sut.ExecuteAsync(1, new AddMeasurementRequest("Temperature", 37.8m, null, "Poor", null, Now.AddHours(-1).ToString("o")));
        var query = new GetMeasurements(new FakeElderRepository(new Elder(1, "Ayşe Demir", new DateOnly(1948, 3, 12))), _measurements);

        var all = await query.ExecuteAsync(1, null);
        Assert.Equal([MeasurementType.Temperature, MeasurementType.Pulse], all.Value!.Select(m => m.Type)); // newest first

        var pulses = await query.ExecuteAsync(1, "pulse");
        Assert.Single(pulses.Value!);

        var invalid = await query.ExecuteAsync(1, "Weight");
        Assert.Equal(ResultStatus.Invalid, invalid.Status);
    }

    // --- optional healthStatus (D51) ---

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Missing_healthStatus_is_saved_as_null(string? status)
    {
        var result = await _sut.ExecuteAsync(1, new AddMeasurementRequest("Pulse", 72, null, status, null, null));

        Assert.Equal(ResultStatus.Ok, result.Status);
        Assert.Null(result.Value!.HealthStatus);
        Assert.Null(_measurements.Items.Single().HealthStatus);
    }

    [Fact]
    public async Task Unknown_healthStatus_is_still_rejected()
    {
        var result = await _sut.ExecuteAsync(1, new AddMeasurementRequest("Pulse", 72, null, "Great", null, null));

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Equal(["Geçersiz genel durum."], result.Errors["healthStatus"]);
    }

    [Fact]
    public async Task Replay_with_null_healthStatus_returns_the_existing_record()
    {
        var request = new AddMeasurementRequest("Pulse", 72, null, null, null, null, Key);
        await _sut.ExecuteAsync(1, request);

        var replay = await _sut.ExecuteAsync(1, request);

        Assert.Equal(ResultStatus.Ok, replay.Status);
        Assert.Null(replay.Value!.HealthStatus);
        Assert.Single(_measurements.Items);
    }

    [Fact]
    public async Task Replay_that_adds_or_drops_healthStatus_is_a_conflict()
    {
        await _sut.ExecuteAsync(1, new AddMeasurementRequest("Pulse", 72, null, null, null, null, Key));
        var withStatus = await _sut.ExecuteAsync(1, new AddMeasurementRequest("Pulse", 72, null, "Good", null, null, Key));
        Assert.Equal(ResultStatus.Conflict, withStatus.Status);

        var other = Guid.NewGuid();
        await _sut.ExecuteAsync(1, new AddMeasurementRequest("Pulse", 72, null, "Good", null, null, other));
        var withoutStatus = await _sut.ExecuteAsync(1, new AddMeasurementRequest("Pulse", 72, null, null, null, null, other));
        Assert.Equal(ResultStatus.Conflict, withoutStatus.Status);
    }

    // --- GET from / to / limit (A1) ---

    private GetMeasurements Query() =>
        new(new FakeElderRepository(new Elder(1, "Ayşe Demir", new DateOnly(1948, 3, 12))), _measurements);

    private async Task SeedPulses(int count)
    {
        for (var i = 1; i <= count; i++)
            await _sut.ExecuteAsync(1, Pulse(value: 60 + i, measuredAt: Now.AddHours(-i)));
    }

    [Fact]
    public async Task From_is_inclusive_and_to_is_exclusive()
    {
        await SeedPulses(5); // at -1h .. -5h
        var from = Now.AddHours(-4).ToString("o");
        var to = Now.AddHours(-2).ToString("o");

        var result = await Query().ExecuteAsync(1, null, from, to, null);

        Assert.Equal(ResultStatus.Ok, result.Status);
        Assert.Equal([Now.AddHours(-3).UtcDateTime, Now.AddHours(-4).UtcDateTime], result.Value!.Select(m => m.MeasuredAt));
    }

    [Fact]
    public async Task From_and_to_accept_offsets_and_combine_with_type()
    {
        await SeedPulses(3);
        await _sut.ExecuteAsync(1, new AddMeasurementRequest("Temperature", 37.1m, null, null, null, Now.AddHours(-2).ToString("o")));
        var from = Now.AddHours(-2).ToOffset(TimeSpan.FromHours(3)).ToString("o"); // same instant, +03:00

        var result = await Query().ExecuteAsync(1, "Pulse", from, null, null);

        Assert.Equal(2, result.Value!.Count);
        Assert.All(result.Value, m => Assert.Equal(MeasurementType.Pulse, m.Type));
    }

    [Fact]
    public async Task Limit_keeps_the_newest_rows()
    {
        await SeedPulses(5);

        var result = await Query().ExecuteAsync(1, null, null, null, "2");

        Assert.Equal([Now.AddHours(-1).UtcDateTime, Now.AddHours(-2).UtcDateTime], result.Value!.Select(m => m.MeasuredAt));
    }

    [Fact]
    public async Task Without_limit_the_default_cap_applies()
    {
        await SeedPulses(3);
        var capped = new GetMeasurements(
            new FakeElderRepository(new Elder(1, "x", new DateOnly(1948, 3, 12))), new LimitSpy(_measurements));

        await capped.ExecuteAsync(1, null);

        Assert.Equal(GetMeasurements.DefaultLimit, LimitSpy.LastLimit);
        Assert.Equal(500, GetMeasurements.DefaultLimit);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("501")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("99999999999")]
    public async Task Invalid_limit_is_rejected_on_limit(string limit)
    {
        var result = await Query().ExecuteAsync(1, null, null, null, limit);

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Equal(["Sınır 1 ile 500 arasında bir tam sayı olmalı."], result.Errors["limit"]);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("500")]
    public async Task Limit_bounds_are_accepted(string limit)
    {
        var result = await Query().ExecuteAsync(1, null, null, null, limit);
        Assert.Equal(ResultStatus.Ok, result.Status);
    }

    [Theory]
    [InlineData("2026-11-23T09:42:00")]  // no offset
    [InlineData("2026-11-23")]           // date only
    [InlineData("yesterday")]
    public async Task Invalid_from_and_to_are_rejected_on_their_keys(string value)
    {
        var result = await Query().ExecuteAsync(1, null, value, value, null);

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Contains("from", result.Errors.Keys);
        Assert.Contains("to", result.Errors.Keys);
    }

    [Fact]
    public async Task From_not_before_to_is_rejected()
    {
        var t = Now.ToString("o");

        var equal = await Query().ExecuteAsync(1, null, t, t, null);
        var reversed = await Query().ExecuteAsync(1, null, Now.ToString("o"), Now.AddHours(-1).ToString("o"), null);

        Assert.Equal(ResultStatus.Invalid, equal.Status);
        Assert.Equal(["Başlangıç zamanı bitiş zamanından önce olmalı."], equal.Errors["from"]);
        Assert.Equal(ResultStatus.Invalid, reversed.Status);
    }

    [Fact]
    public async Task All_problems_are_reported_together_and_unknown_elder_is_404_when_input_is_valid()
    {
        var bad = await Query().ExecuteAsync(1, "Weight", "x", null, "0");
        Assert.Equal(["type", "from", "limit"], bad.Errors.Keys.OrderBy(k => k == "type" ? 0 : k == "from" ? 1 : 2));

        var missing = await Query().ExecuteAsync(99, null, null, null, null);
        Assert.Equal(ResultStatus.NotFound, missing.Status);
    }

    private sealed class LimitSpy(Human360.Application.Abstractions.IMeasurementRepository inner) : Human360.Application.Abstractions.IMeasurementRepository
    {
        public static int LastLimit;
        public Task<IReadOnlyList<Measurement>> ListByElderAsync(int elderId, MeasurementType? type, DateTime? fromUtc, DateTime? toUtc, int limit, CancellationToken ct = default)
        {
            LastLimit = limit;
            return inner.ListByElderAsync(elderId, type, fromUtc, toUtc, limit, ct);
        }
        public Task<Measurement?> GetByIdAsync(int elderId, int id, CancellationToken ct = default) => inner.GetByIdAsync(elderId, id, ct);
        public Task<Measurement?> GetByClientIdAsync(int elderId, Guid clientId, CancellationToken ct = default) => inner.GetByClientIdAsync(elderId, clientId, ct);
        public Task<bool> AddAsync(Measurement measurement, CancellationToken ct = default) => inner.AddAsync(measurement, ct);
    }

    // --- idempotent save (clientId) ---

    private static readonly Guid Key = Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7");

    private static AddMeasurementRequest WithKey(decimal? value = 118, string? note = "Merdiven sonrası",
        DateTimeOffset? measuredAt = null, Guid? key = null) =>
        new("Pulse", value, null, "Fair", note, measuredAt?.ToString("o"), key ?? Key);

    [Fact]
    public async Task ClientId_new_insert_stores_and_returns_the_key()
    {
        var result = await _sut.ExecuteAsync(1, WithKey());

        Assert.Equal(ResultStatus.Ok, result.Status);
        Assert.Equal(Key, result.Value!.ClientId);
        Assert.Equal(Key, Assert.Single(_measurements.Items).ClientId);
    }

    [Fact]
    public async Task Request_without_clientId_is_never_deduplicated()
    {
        await _sut.ExecuteAsync(1, Pulse());
        await _sut.ExecuteAsync(1, Pulse());

        Assert.Equal(2, _measurements.Items.Count);
    }

    [Fact]
    public async Task ClientId_replay_with_same_payload_returns_existing_without_a_new_row()
    {
        var first = await _sut.ExecuteAsync(1, WithKey());
        var replay = await _sut.ExecuteAsync(1, WithKey(note: "  Merdiven sonrası "));

        Assert.Equal(ResultStatus.Ok, replay.Status);
        Assert.Equal(first.Value!.Id, replay.Value!.Id);
        Assert.Single(_measurements.Items);
    }

    [Fact]
    public async Task ClientId_replay_ignores_measuredAt_when_omitted()
    {
        var first = await _sut.ExecuteAsync(1, WithKey(measuredAt: Now.AddHours(-2)));
        var replay = await _sut.ExecuteAsync(1, WithKey()); // no measuredAt, would default to "now"

        Assert.Equal(ResultStatus.Ok, replay.Status);
        Assert.Equal(first.Value!.Id, replay.Value!.Id);
        Assert.Equal(first.Value.MeasuredAt, replay.Value.MeasuredAt);
    }

    [Fact]
    public async Task ClientId_replay_with_different_measuredAt_is_a_conflict()
    {
        await _sut.ExecuteAsync(1, WithKey(measuredAt: Now.AddHours(-2)));
        var replay = await _sut.ExecuteAsync(1, WithKey(measuredAt: Now.AddHours(-3)));

        Assert.Equal(ResultStatus.Conflict, replay.Status);
    }

    [Theory]
    [InlineData(119, "Merdiven sonrası")]
    [InlineData(118, "Başka not")]
    [InlineData(118, null)]
    public async Task ClientId_replay_with_different_payload_is_a_conflict(decimal value, string? note)
    {
        await _sut.ExecuteAsync(1, WithKey());
        var replay = await _sut.ExecuteAsync(1, WithKey(value, note));

        Assert.Equal(ResultStatus.Conflict, replay.Status);
        Assert.Equal("Bu kayıt kimliği farklı bir ölçüm için kullanılmış.", replay.Message);
        Assert.Single(_measurements.Items);
    }

    [Fact]
    public async Task ClientId_replay_with_different_type_is_a_conflict()
    {
        await _sut.ExecuteAsync(1, WithKey());
        var replay = await _sut.ExecuteAsync(1, new AddMeasurementRequest("BloodSugar", 118, null, "Fair", "Merdiven sonrası", null, Key));

        Assert.Equal(ResultStatus.Conflict, replay.Status);
    }

    [Fact]
    public async Task Concurrent_duplicate_with_same_payload_returns_the_winner()
    {
        _measurements.RaceWinner = () => Measurement.Create(
            1, MeasurementType.Pulse, 118, null, HealthStatus.Fair, "Merdiven sonrası", Now.UtcDateTime, Now.UtcDateTime, Key);

        var result = await _sut.ExecuteAsync(1, WithKey());

        Assert.Equal(ResultStatus.Ok, result.Status);
        Assert.Equal(1, result.Value!.Id);
        Assert.Single(_measurements.Items);
    }

    [Fact]
    public async Task Concurrent_duplicate_with_different_payload_is_a_conflict()
    {
        _measurements.RaceWinner = () => Measurement.Create(
            1, MeasurementType.Pulse, 90, null, HealthStatus.Good, null, Now.UtcDateTime, Now.UtcDateTime, Key);

        var result = await _sut.ExecuteAsync(1, WithKey());

        Assert.Equal(ResultStatus.Conflict, result.Status);
        Assert.Single(_measurements.Items);
    }

    [Fact]
    public async Task Duplicate_without_a_visible_winner_is_retried_once()
    {
        _measurements.DuplicateWithoutWinner = 1;

        var result = await _sut.ExecuteAsync(1, WithKey());

        Assert.Equal(ResultStatus.Ok, result.Status);
        Assert.Single(_measurements.Items);
    }

    [Fact]
    public async Task Duplicate_without_a_visible_winner_twice_is_unavailable_not_a_conflict()
    {
        _measurements.DuplicateWithoutWinner = 2;

        var result = await _sut.ExecuteAsync(1, WithKey());

        Assert.Equal(ResultStatus.Unavailable, result.Status);
        Assert.Equal("Kayıt şu anda kaydedilemedi, tekrar deneyin.", result.Message);
        Assert.Empty(_measurements.Items);
    }

    [Fact]
    public async Task ClientId_replay_with_sub_second_measuredAt_is_idempotent()
    {
        var precise = new DateTimeOffset(Now.Ticks - TimeSpan.TicksPerHour + 1234567, TimeSpan.Zero); // 7 fractional digits
        var first = await _sut.ExecuteAsync(1, WithKey(measuredAt: precise));
        var replay = await _sut.ExecuteAsync(1, WithKey(measuredAt: precise));

        Assert.Equal(ResultStatus.Ok, replay.Status);
        Assert.Equal(first.Value!.Id, replay.Value!.Id);
        Assert.Equal(0, first.Value.MeasuredAt.Ticks % TimeSpan.TicksPerSecond);
    }

    [Fact]
    public async Task Same_clientId_on_a_different_elder_creates_a_new_row()
    {
        var elders = new FakeElderRepository(
            new Elder(1, "Ayşe Demir", new DateOnly(1948, 3, 12)), new Elder(2, "Mehmet Demir", new DateOnly(1945, 1, 1)));
        var sut = new AddMeasurement(elders, _measurements, FakeConsentRepository.WithConsent(1, 2), new FixedClock(Now));

        var a = await sut.ExecuteAsync(1, WithKey());
        var b = await sut.ExecuteAsync(2, WithKey());

        Assert.Equal(ResultStatus.Ok, b.Status);
        Assert.NotEqual(a.Value!.Id, b.Value!.Id);
        Assert.Equal(2, _measurements.Items.Count);
    }

    [Fact]
    public async Task Empty_guid_clientId_is_rejected()
    {
        var result = await _sut.ExecuteAsync(1, WithKey(key: Guid.Empty));

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Contains("clientId", result.Errors.Keys);
    }

    [Fact]
    public async Task Blood_pressure_with_systolic_not_above_diastolic_is_rejected()
    {
        var result = await _sut.ExecuteAsync(1, new AddMeasurementRequest("BloodPressure", 90, 150, "Good", null, null));

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Equal(["Küçük tansiyon, büyük tansiyondan küçük olmalı."], result.Errors["secondaryValue"]);
    }

    private static AddMeasurementRequest At(string? measuredAt, string? note = null) =>
        new("Pulse", 72, null, "Good", note, measuredAt);

    [Theory]
    [InlineData("2026-11-23T09:42:00")]        // no offset: would be read as server-local time
    [InlineData("2026-11-23")]                 // date only
    [InlineData("2026-11-23T09:42")]
    [InlineData("23.11.2026 09:42")]
    [InlineData("")]
    [InlineData("garbage")]
    public async Task MeasuredAt_without_explicit_offset_or_in_other_formats_is_rejected(string value)
    {
        var result = await _sut.ExecuteAsync(1, At(value));

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Equal([MeasuredAtParser.InvalidMessage], result.Errors["measuredAt"]);
    }

    [Theory]
    [InlineData("2026-11-23T09:42:00Z", "2026-11-23T09:42:00Z")]
    [InlineData("2026-11-23T12:42:00+03:00", "2026-11-23T09:42:00Z")]
    [InlineData("2026-11-23T09:42:00.123Z", "2026-11-23T09:42:00Z")]
    [InlineData("2026-11-23T09:42Z", "2026-11-23T09:42:00Z")]
    public async Task MeasuredAt_with_explicit_offset_is_accepted_and_normalised_to_utc(string value, string expectedUtc)
    {
        var result = await _sut.ExecuteAsync(1, At(value));

        Assert.Equal(ResultStatus.Ok, result.Status);
        Assert.Equal(DateTime.Parse(expectedUtc, null, System.Globalization.DateTimeStyles.RoundtripKind), result.Value!.MeasuredAt);
    }

    [Theory]
    [InlineData("0001-01-01T00:00:00Z")]
    [InlineData("1900-01-01T00:00:00Z")]
    [InlineData("1999-12-31T23:59:59Z")]
    public async Task MeasuredAt_before_2000_is_rejected(string value)
    {
        var result = await _sut.ExecuteAsync(1, At(value));

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Equal(["Ölçüm zamanı 1 Ocak 2000 tarihinden önce olamaz."], result.Errors["measuredAt"]);
    }

    [Fact]
    public async Task MeasuredAt_on_2000_01_01_is_accepted()
    {
        var result = await _sut.ExecuteAsync(1, At("2000-01-01T00:00:00Z"));
        Assert.Equal(ResultStatus.Ok, result.Status);
    }

    [Theory]
    [InlineData("a\0b")]
    [InlineData("a\u0001b")]
    [InlineData("\u001b[31mred")]
    [InlineData("a\u007fb")]
    [InlineData("a\u0085b")]
    [InlineData("evil\u202Etxt")]
    [InlineData("a\u2066b")]
    [InlineData("a\u2069b")]
    public async Task Note_with_control_or_bidi_characters_is_rejected(string note)
    {
        var result = await _sut.ExecuteAsync(1, At(null, note));

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Equal(["Not geçersiz kontrol karakterleri içeriyor."], result.Errors["note"]);
    }

    [Fact]
    public async Task Note_with_newline_carriage_return_and_tab_is_accepted()
    {
        var result = await _sut.ExecuteAsync(1, At(null, "satır 1\r\nsatır\t2"));
        Assert.Equal(ResultStatus.Ok, result.Status);
    }

    [Fact]
    public async Task Note_control_characters_are_reported_even_when_type_is_invalid()
    {
        var result = await _sut.ExecuteAsync(1, new AddMeasurementRequest("Nope", 1, null, "Good", "a\0b", null));
        Assert.Contains("note", result.Errors.Keys);
        Assert.Contains("type", result.Errors.Keys);
    }

    [Theory]
    [InlineData("a\u200Eb")]   // left-to-right mark
    [InlineData("a\u200Fb")]   // right-to-left mark
    [InlineData("a\u061Cb")]   // Arabic letter mark
    [InlineData("a\u2028b")]   // line separator
    [InlineData("a\u2029b")]   // paragraph separator
    [InlineData("\uFEFFabc")]  // BOM
    public async Task Note_with_bidi_marks_separators_or_bom_is_rejected(string note)
    {
        var result = await _sut.ExecuteAsync(1, At(null, note));

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Equal(["Not geçersiz kontrol karakterleri içeriyor."], result.Errors["note"]);
    }

    [Theory]
    [InlineData("a\u200Bb")]   // zero-width space
    [InlineData("a\u200Cb")]   // zero-width non-joiner (needed in Persian)
    [InlineData("a\u200Db")]   // zero-width joiner
    public async Task Note_with_zero_width_joiners_is_accepted(string note)
    {
        var result = await _sut.ExecuteAsync(1, At(null, note));
        Assert.Equal(ResultStatus.Ok, result.Status);
    }

    [Fact]
    public async Task MeasuredAt_with_trailing_newline_is_rejected()
    {
        var result = await _sut.ExecuteAsync(1, At("2026-11-23T09:42:00Z\n"));

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Contains("measuredAt", result.Errors.Keys);
    }

    [Fact]
    public async Task MeasuredAt_with_non_ascii_digits_is_rejected()
    {
        // Arabic-Indic digits for 2026
        var result = await _sut.ExecuteAsync(1, At("\u0662\u0660\u0662\u0666-11-23T09:42:00Z"));

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Contains("measuredAt", result.Errors.Keys);
    }

    [Fact]
    public void MeasuredAt_minus_zero_offset_is_pinned_as_utc()
    {
        // RFC 3339 "-00:00" means "offset unknown"; we accept it and read it as UTC (pinned behaviour).
        Assert.True(MeasuredAtParser.TryParse("2026-11-23T09:42:00-00:00", out var value));
        Assert.Equal(TimeSpan.Zero, value.Offset);
        Assert.Equal(new DateTime(2026, 11, 23, 9, 42, 0, DateTimeKind.Utc), value.UtcDateTime);
    }
}

public class AddMeasurementConsentGateTests
{
    [Fact]
    public async Task Without_consent_nothing_is_saved_and_the_result_is_ConsentRequired()
    {
        var repo = new FakeMeasurementRepository();
        var sut = new AddMeasurement(new FakeElderRepository(new Elder(1, "A", new DateOnly(1948, 3, 12))), repo,
            new FakeConsentRepository(), new FixedClock(new DateTimeOffset(2026, 11, 23, 10, 0, 0, TimeSpan.Zero)));

        var result = await sut.ExecuteAsync(1, new AddMeasurementRequest("Pulse", 72, null, null, null, null));

        Assert.Equal(ResultStatus.ConsentRequired, result.Status);
        Assert.Equal(Messages.ConsentRequired, result.Message);
        Assert.Empty(repo.Items);
    }
}

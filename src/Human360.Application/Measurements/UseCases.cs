using Human360.Application.Abstractions;
using Human360.Application.Common;
using Human360.Domain.Measurements;

namespace Human360.Application.Measurements;

public sealed class GetMeasurementTypes
{
    public IReadOnlyList<MeasurementTypeDto> Execute() =>
        MeasurementRules.All.Select(r => new MeasurementTypeDto(
            r.Type, r.DisplayName, r.Unit, r.Decimals,
            r.Normal.Min, r.Normal.Max, r.Input.Min, r.Input.Max,
            r.HasSecondary,
            r.Secondary is { } s
                ? new SecondaryRangeDto(s.Label, s.Normal.Min, s.Normal.Max, s.Input.Min, s.Input.Max)
                : null))
        .ToList();
}

public sealed class GetMeasurements(IElderRepository elders, IMeasurementRepository measurements)
{
    public const int DefaultLimit = 500;
    public const int MaxLimit = 500;

    /// <param name="type">Optional type name (e.g. "Pulse"); null/empty = all types.</param>
    /// <param name="from">Optional ISO 8601 date-time with offset; inclusive lower bound of measuredAt.</param>
    /// <param name="to">Optional ISO 8601 date-time with offset; exclusive upper bound of measuredAt.</param>
    /// <param name="limit">Optional 1-500; null/empty = <see cref="DefaultLimit"/>.</param>
    public async Task<Result<IReadOnlyList<MeasurementDto>>> ExecuteAsync(
        int elderId, string? type, string? from = null, string? to = null, string? limit = null, CancellationToken ct = default)
    {
        var errors = new ValidationErrors();

        MeasurementType? filter = null;
        if (!string.IsNullOrWhiteSpace(type))
        {
            if (!EnumParser.TryParseName<MeasurementType>(type, out var parsed))
                errors.Add("type", "Geçersiz ölçüm türü.");
            else
                filter = parsed;
        }

        DateTime? fromUtc = null, toUtc = null;
        if (!string.IsNullOrWhiteSpace(from))
        {
            if (MeasuredAtParser.TryParse(from, out var f)) fromUtc = f.UtcDateTime;
            else errors.Add("from", "Başlangıç zamanı saat dilimiyle birlikte ISO 8601 biçiminde olmalı (ör. 2026-11-23T09:42:00Z).");
        }
        if (!string.IsNullOrWhiteSpace(to))
        {
            if (MeasuredAtParser.TryParse(to, out var t)) toUtc = t.UtcDateTime;
            else errors.Add("to", "Bitiş zamanı saat dilimiyle birlikte ISO 8601 biçiminde olmalı (ör. 2026-11-23T09:42:00Z).");
        }
        if (fromUtc is { } fu && toUtc is { } tu && fu >= tu)
            errors.Add("from", "Başlangıç zamanı bitiş zamanından önce olmalı.");

        var effectiveLimit = DefaultLimit;
        if (!string.IsNullOrWhiteSpace(limit))
        {
            if (int.TryParse(limit, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var l)
                && l is >= 1 and <= MaxLimit)
                effectiveLimit = l;
            else
                errors.Add("limit", $"Sınır 1 ile {MaxLimit} arasında bir tam sayı olmalı.");
        }

        if (errors.Any) return Result<IReadOnlyList<MeasurementDto>>.Invalid(errors.ToDictionary());

        if (!await elders.ExistsAsync(elderId, ct))
            return Result<IReadOnlyList<MeasurementDto>>.NotFound(Messages.ElderNotFound(elderId));

        var list = await measurements.ListByElderAsync(elderId, filter, fromUtc, toUtc, effectiveLimit, ct);
        return Result<IReadOnlyList<MeasurementDto>>.Ok(list.Select(MeasurementDto.From).ToList());
    }
}

public sealed class GetMeasurement(IMeasurementRepository measurements)
{
    public async Task<Result<MeasurementDto>> ExecuteAsync(int elderId, int id, CancellationToken ct = default)
    {
        var m = await measurements.GetByIdAsync(elderId, id, ct);
        return m is null
            ? Result<MeasurementDto>.NotFound($"{id} numaralı ölçüm bulunamadı.")
            : Result<MeasurementDto>.Ok(MeasurementDto.From(m));
    }
}

public sealed class AddMeasurement(IElderRepository elders, IMeasurementRepository measurements, IConsentRepository consents, TimeProvider clock)
{
    public async Task<Result<MeasurementDto>> ExecuteAsync(int elderId, AddMeasurementRequest? request, CancellationToken ct = default)
    {
        if (!await elders.ExistsAsync(elderId, ct))
            return Result<MeasurementDto>.NotFound(Messages.ElderNotFound(elderId));

        // KVKK: no new health data without the elder's active explicit consent. Withdrawal applies on the next write.
        if (!Human360.Domain.Consents.Consent.CoversRequired(
                await consents.ListByElderAsync(elderId, ct), Human360.Domain.Consents.ConsentPurposes.RequiredForWriting))
            return Result<MeasurementDto>.ConsentRequired(Messages.ConsentRequired);

        var errors = new ValidationErrors();
        if (request is null)
        {
            errors.Add("body", "İstek gövdesi boş olamaz.");
            return Result<MeasurementDto>.Invalid(errors.ToDictionary());
        }

        var typeOk = EnumParser.TryParseName<MeasurementType>(request.Type, out var type);
        if (!typeOk)
            errors.Add("type", string.IsNullOrWhiteSpace(request.Type) ? "Ölçüm türü seçilmelidir." : "Geçersiz ölçüm türü.");

        // Optional (D51): absent or blank = not given; a present value must still be valid.
        HealthStatus? status = null;
        if (!string.IsNullOrWhiteSpace(request.HealthStatus))
        {
            if (EnumParser.TryParseName<HealthStatus>(request.HealthStatus, out var parsedStatus)) status = parsedStatus;
            else errors.Add("healthStatus", "Geçersiz genel durum.");
        }

        if (request.Value is null)
            errors.Add("value", "Değer zorunludur.");

        var now = TruncateToSeconds(clock.GetUtcNow().UtcDateTime);
        // Whole seconds, like `now`: PostgreSQL keeps microseconds, so finer client precision would break replay comparison.
        var measuredAt = now;
        if (request.MeasuredAt is { } rawAt)
        {
            if (MeasuredAtParser.TryParse(rawAt, out var at)) measuredAt = TruncateToSeconds(at.UtcDateTime);
            else errors.Add("measuredAt", MeasuredAtParser.InvalidMessage);
        }

        if (typeOk && request.Value is { } value)
        {
            foreach (var e in Measurement.Validate(type, value, request.SecondaryValue, request.Note, measuredAt, now))
                errors.Add(e.Field, e.Message);
        }
        else
        {
            // Type-independent checks still run so the user sees every problem at once.
            foreach (var e in Measurement.ValidateNoteAndTime(request.Note, measuredAt, now))
                errors.Add(e.Field, e.Message);
        }

        if (request.ClientId == Guid.Empty)
            errors.Add("clientId", "Kayıt kimliği geçersiz.");

        if (errors.Any) return Result<MeasurementDto>.Invalid(errors.ToDictionary());

        var measurement = Measurement.Create(
            elderId, type, request.Value!.Value, request.SecondaryValue, status, request.Note, measuredAt, now,
            request.ClientId);

        if (request.ClientId is { } clientId)
        {
            var existing = await measurements.GetByClientIdAsync(elderId, clientId, ct);
            if (existing is not null) return Replay(existing, measurement, request.MeasuredAt is not null);
        }

        if (!await measurements.AddAsync(measurement, ct))
        {
            // Lost a race with a concurrent POST using the same key: apply the replay rules to the winner.
            var winner = await measurements.GetByClientIdAsync(elderId, request.ClientId!.Value, ct);
            if (winner is not null) return Replay(winner, measurement, request.MeasuredAt is not null);

            // Duplicate reported but no winner visible (e.g. it was deleted meanwhile): insert once more.
            if (!await measurements.AddAsync(measurement, ct))
            {
                winner = await measurements.GetByClientIdAsync(elderId, request.ClientId!.Value, ct);
                return winner is not null
                    ? Replay(winner, measurement, request.MeasuredAt is not null)
                    : Result<MeasurementDto>.Unavailable(Messages.SaveUnavailable);
            }
        }
        return Result<MeasurementDto>.Ok(MeasurementDto.From(measurement));
    }

    /// <summary>Same payload (measuredAt compared only when the caller sent it) = the existing record; else conflict.</summary>
    private static Result<MeasurementDto> Replay(Measurement existing, Measurement incoming, bool compareMeasuredAt) =>
        existing.Type == incoming.Type
        && existing.Value == incoming.Value
        && existing.SecondaryValue == incoming.SecondaryValue
        && existing.HealthStatus == incoming.HealthStatus
        && existing.Note == incoming.Note
        && (!compareMeasuredAt || existing.MeasuredAt == incoming.MeasuredAt)
            ? Result<MeasurementDto>.Ok(MeasurementDto.From(existing))
            : Result<MeasurementDto>.Conflict(Messages.ClientIdReused);

    private static DateTime TruncateToSeconds(DateTime utc) =>
        new(utc.Ticks - utc.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
}

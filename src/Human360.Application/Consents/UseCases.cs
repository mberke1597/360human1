using Human360.Application.Abstractions;
using Human360.Application.Common;
using Human360.Domain.Consents;

namespace Human360.Application.Consents;

public sealed class GetNotice
{
    public NoticeDto Execute() => Notice.Current;
}

public sealed class RecordConsent(IElderRepository elders, IConsentRepository consents, TimeProvider clock)
{
    public const int NameMax = 100;
    public const int RelationMax = 50;

    public async Task<Result<ConsentDto>> ExecuteAsync(int elderId, int userId, RecordConsentRequest? request, CancellationToken ct = default)
    {
        if (!await elders.ExistsAsync(elderId, ct)) return Result<ConsentDto>.NotFound(Messages.ElderNotFound(elderId));

        var errors = new ValidationErrors();
        if (request is null)
        {
            errors.Add("body", "İstek gövdesi boş olamaz.");
            return Result<ConsentDto>.Invalid(errors.ToDictionary());
        }

        var subjectOk = EnumParser.TryParseName<ConsentSubject>(request.Subject, out var subject);
        if (!subjectOk) errors.Add("subject", "Rızayı kimin verdiği seçilmelidir.");

        if (request.NoticeVersion != Notice.CurrentVersion || request.NoticeHash != Notice.Hash)
            errors.Add("noticeVersion", "Aydınlatma metni güncel değil; metin yeniden gösterilmelidir.");
        if (request.NoticeAcknowledged != true)
            errors.Add("noticeAcknowledged", "Aydınlatma metninin okunduğu onaylanmalıdır.");
        // S2: the consent statement is versioned. Validated here; no column stores it yet (needs a migration later).
        if (request.ConsentTextVersion != ConsentText.CurrentVersion || request.ConsentTextHash != ConsentText.Hash)
            errors.Add("consentTextVersion", "Rıza metni güncel değil; metin yeniden gösterilmelidir.");

        var purposes = (request.Purposes ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).Distinct().ToList();
        if (purposes.Count == 0) errors.Add("purposes", "En az bir amaç seçilmelidir.");
        else if (purposes.Any(p => !ConsentPurposes.All.Contains(p))) errors.Add("purposes", "Geçersiz rıza amacı.");
        else if (!ConsentPurposes.RequiredForWriting.All(purposes.Contains))
            errors.Add("purposes", "Sağlık verisinin işlenmesi ve yurt dışına aktarım için rıza birlikte verilmelidir.");

        string? repName = null, repRelation = null;
        var attested = false;
        if (subjectOk && subject == ConsentSubject.LegalRepresentative)
        {
            repName = request.RepresentativeName?.Trim();
            repRelation = request.RepresentativeRelation?.Trim();
            if (string.IsNullOrEmpty(repName)) errors.Add("representativeName", "Yasal temsilcinin adı yazılmalıdır.");
            else if (repName.Length > NameMax) errors.Add("representativeName", $"Ad en fazla {NameMax} karakter olabilir.");
            if (string.IsNullOrEmpty(repRelation)) errors.Add("representativeRelation", "Yakınlık/yetki ilişkisi yazılmalıdır.");
            else if (repRelation.Length > RelationMax) errors.Add("representativeRelation", $"Bu alan en fazla {RelationMax} karakter olabilir.");
            attested = request.AttestationConfirmed == true;
            if (!attested) errors.Add("attestationConfirmed", "Yasal temsilci olduğunuz beyan edilmelidir.");
        }

        if (errors.Any) return Result<ConsentDto>.Invalid(errors.ToDictionary());

        var consent = new Consent(elderId, subject, repName, repRelation, attested, Notice.CurrentVersion, Notice.Hash,
            purposes, userId, clock.GetUtcNow().UtcDateTime);
        // At most one active consent per elder: earlier active rows are marked withdrawn (kept) with the same timestamp,
        // and the new row is added in the same save.
        var now = consent.GivenAt;
        foreach (var old in await consents.ListActiveForUpdateAsync(elderId, ct)) old.Withdraw(userId, now);
        await consents.AddAsync(consent, ct);
        return Result<ConsentDto>.Ok(ConsentDto.From(consent));
    }
}

public sealed class ListConsents(IConsentRepository consents)
{
    public async Task<Result<IReadOnlyList<ConsentDto>>> ExecuteAsync(int elderId, CancellationToken ct = default) =>
        Result<IReadOnlyList<ConsentDto>>.Ok((await consents.ListByElderAsync(elderId, ct)).Select(ConsentDto.From).ToList());
}

public sealed class WithdrawConsent(IConsentRepository consents, TimeProvider clock)
{
    /// <summary>
    /// Withdrawal is elder-level: it withdraws ALL active consents of the elder (rows are kept). The consent id only
    /// identifies the record returned (and must belong to this elder). Idempotent.
    /// </summary>
    public async Task<Result<ConsentDto>> ExecuteAsync(int elderId, int consentId, int userId, CancellationToken ct = default)
    {
        var consent = await consents.GetForUpdateAsync(elderId, consentId, ct);
        if (consent is null) return Result<ConsentDto>.NotFound($"{consentId} numaralı rıza kaydı bulunamadı.");
        await WithdrawAllAsync(consents, clock, elderId, userId, ct);
        return Result<ConsentDto>.Ok(ConsentDto.From(consent));
    }

    internal static async Task WithdrawAllAsync(IConsentRepository consents, TimeProvider clock, int elderId, int userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var active = await consents.ListActiveForUpdateAsync(elderId, ct);
        foreach (var c in active) c.Withdraw(userId, now);
        if (active.Count > 0) await consents.SaveAsync(active[0], ct); // saves the whole unit of work

    }
}

/// <summary>POST /api/elders/{id}/consents/withdraw: withdraws every active consent of the elder; returns all records.</summary>
public sealed class WithdrawAllConsents(IConsentRepository consents, TimeProvider clock)
{
    public async Task<Result<IReadOnlyList<ConsentDto>>> ExecuteAsync(int elderId, int userId, CancellationToken ct = default)
    {
        await WithdrawConsent.WithdrawAllAsync(consents, clock, elderId, userId, ct);
        return Result<IReadOnlyList<ConsentDto>>.Ok((await consents.ListByElderAsync(elderId, ct)).Select(ConsentDto.From).ToList());
    }
}

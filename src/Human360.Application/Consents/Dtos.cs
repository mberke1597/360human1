using System.Text.Json.Serialization;
using Human360.Domain.Consents;

namespace Human360.Application.Consents;

public sealed record RecordConsentRequest(
    string? Subject,
    string? NoticeVersion,
    string? NoticeHash,
    bool? NoticeAcknowledged,
    IReadOnlyList<string>? Purposes,
    string? RepresentativeName,
    string? RepresentativeRelation,
    bool? AttestationConfirmed,
    string? ConsentTextVersion = null,
    string? ConsentTextHash = null);

public sealed record ConsentDto(
    int Id,
    int ElderId,
    ConsentSubject Subject,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RepresentativeName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RepresentativeRelation,
    bool AttestationConfirmed,
    string NoticeVersion,
    string NoticeHash,
    IReadOnlyList<string> Purposes,
    ConsentStatus Status,
    DateTime GivenAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTime? WithdrawnAt)
{
    public static ConsentDto From(Consent c) => new(c.Id, c.ElderId, c.Subject, c.RepresentativeName, c.RepresentativeRelation,
        c.AttestationConfirmed, c.NoticeVersion, c.NoticeHash, c.Purposes, c.Status, c.GivenAt, c.WithdrawnAt);
}

/// <summary>"None" (no consent yet), "Active" (all required purposes covered), "Withdrawn" (had consent, none covers writing now).</summary>
public static class ConsentState
{
    public const string None = "None";
    public const string Active = "Active";
    public const string Withdrawn = "Withdrawn";

    public static string Of(IEnumerable<Consent> consentsOfOneElder)
    {
        var list = consentsOfOneElder.ToList();
        if (Consent.CoversRequired(list, ConsentPurposes.RequiredForWriting)) return Active;
        // Withdrawn only when the person had consent and none is left; a partial legacy row is "not consented yet".
        return list.Any(c => c.Status == ConsentStatus.Active) || list.Count == 0 ? None : Withdrawn;
    }
}

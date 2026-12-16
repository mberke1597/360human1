namespace Human360.Mobile.Core.Api;

/// <summary>Consent state of one elder in GET /api/elders (api-contract.md, P3).</summary>
public enum ElderConsentStatus
{
    None,
    Active,
    Withdrawn,
}

/// <summary>One elder in GET /api/elders and the answer of POST /api/elders.</summary>
public sealed record ElderListItem(int Id, string DisplayName, int? BirthYear, string Role, ElderConsentStatus ConsentStatus);

/// <summary>GET /api/notices/current. A consent must send back <see cref="Version"/> and <see cref="Hash"/>.</summary>
public sealed record Notice(string Version, string Hash, string Text, bool IsDraft, NoticeConsentText? ConsentText = null);

/// <summary>The versioned consent statement inside the notice. A consent must send back its version and hash.</summary>
public sealed record NoticeConsentText(string Version, string Hash);

public enum ConsentSubject
{
    Elder,
    LegalRepresentative,
}

public enum ConsentRecordStatus
{
    Active,
    Withdrawn,
}

/// <summary>The two purposes the server knows. Writing readings needs both.</summary>
public static class ConsentPurposes
{
    public const string HealthDataProcessing = "health-data-processing";
    public const string TransferAbroad = "transfer-abroad";

    public static IReadOnlyList<string> Both { get; } = [HealthDataProcessing, TransferAbroad];
}

/// <summary>Body of POST /api/elders/{id}/consents.</summary>
public sealed record RecordConsentRequest(
    ConsentSubject Subject,
    string NoticeVersion,
    string NoticeHash,
    bool NoticeAcknowledged,
    IReadOnlyList<string> Purposes,
    string? RepresentativeName,
    string? RepresentativeRelation,
    bool? AttestationConfirmed,
    string? ConsentTextVersion = null,
    string? ConsentTextHash = null);

/// <summary>One consent record (append-only on the server).</summary>
public sealed record ConsentRecord(
    int Id,
    int ElderId,
    ConsentSubject Subject,
    string? RepresentativeName,
    string? RepresentativeRelation,
    bool AttestationConfirmed,
    string NoticeVersion,
    string NoticeHash,
    IReadOnlyList<string> Purposes,
    ConsentRecordStatus Status,
    DateTimeOffset GivenAt,
    DateTimeOffset? WithdrawnAt);

/// <summary>Body of POST /api/elders.</summary>
public sealed record CreateElderRequest(string DisplayName, int? BirthYear);

internal sealed record RenameElderBody(string DisplayName);

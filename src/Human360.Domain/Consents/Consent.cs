namespace Human360.Domain.Consents;

public enum ConsentSubject
{
    /// <summary>The elder confirmed on the same phone (handover flow).</summary>
    Elder,
    /// <summary>A legal representative (guardian, attorney) gave consent for the elder.</summary>
    LegalRepresentative,
}

public enum ConsentStatus { Active, Withdrawn }

public static class ConsentPurposes
{
    public const string HealthDataProcessing = "health-data-processing";
    public const string TransferAbroad = "transfer-abroad";

    public static readonly IReadOnlyList<string> All = [HealthDataProcessing, TransferAbroad];

    /// <summary>Writing measurements needs active consent for all of these.</summary>
    public static readonly IReadOnlyList<string> RequiredForWriting = All;
}

/// <summary>
/// Evidence that the elder (the KVKK data subject) or a legal representative gave explicit consent.
/// Append-only: rows are never edited or deleted; the only change is <see cref="Withdraw"/>, which keeps the row.
/// Holds no IP address.
/// </summary>
public sealed class Consent
{
    private Consent() { NoticeVersion = NoticeHash = PurposesCsv = string.Empty; } // EF Core

    public Consent(int elderId, ConsentSubject subject, string? representativeName, string? representativeRelation,
        bool attestationConfirmed, string noticeVersion, string noticeHash, IEnumerable<string> purposes,
        int givenByUserId, DateTime nowUtc)
    {
        ElderId = elderId;
        Subject = subject;
        RepresentativeName = representativeName;
        RepresentativeRelation = representativeRelation;
        AttestationConfirmed = attestationConfirmed;
        NoticeVersion = noticeVersion;
        NoticeHash = noticeHash;
        PurposesCsv = string.Join(',', purposes.Distinct().OrderBy(p => p, StringComparer.Ordinal));
        GivenByUserId = givenByUserId;
        GivenAt = nowUtc;
        Status = ConsentStatus.Active;
    }

    public int Id { get; private set; }
    public int ElderId { get; private set; }
    public ConsentSubject Subject { get; private set; }
    public string? RepresentativeName { get; private set; }
    public string? RepresentativeRelation { get; private set; }
    public bool AttestationConfirmed { get; private set; }
    public string NoticeVersion { get; private set; }
    public string NoticeHash { get; private set; }
    public string PurposesCsv { get; private set; }
    public int GivenByUserId { get; private set; }
    public DateTime GivenAt { get; private set; }
    public ConsentStatus Status { get; private set; }
    public DateTime? WithdrawnAt { get; private set; }
    public int? WithdrawnByUserId { get; private set; }

    public IReadOnlyList<string> Purposes => PurposesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Withdraws the consent (the record stays). False when it was already withdrawn.</summary>
    public bool Withdraw(int userId, DateTime nowUtc)
    {
        if (Status == ConsentStatus.Withdrawn) return false;
        Status = ConsentStatus.Withdrawn;
        WithdrawnAt = nowUtc;
        WithdrawnByUserId = userId;
        return true;
    }

    /// <summary>True when every required purpose is covered by an active consent in <paramref name="consents"/>.</summary>
    public static bool CoversRequired(IEnumerable<Consent> consents, IEnumerable<string> required)
    {
        var active = consents.Where(c => c.Status == ConsentStatus.Active).SelectMany(c => c.Purposes).ToHashSet();
        return required.All(active.Contains);
    }
}

namespace Human360.Mobile.Core.Api;

/// <summary>Typed view of the 360human HTTP API (api-contract.md). Throws the exceptions in ApiExceptions.cs.</summary>
public interface IHumanApi
{
    Task<Elder> GetElderAsync(int id, CancellationToken ct);

    Task<IReadOnlyList<MeasurementTypeInfo>> GetMeasurementTypesAsync(CancellationToken ct);

    /// <summary>
    /// Newest first. <paramref name="type"/> null returns all types. <paramref name="from"/> (inclusive) and
    /// <paramref name="to"/> (exclusive) bound <c>measuredAt</c>; <paramref name="limit"/> (1-500) caps the count
    /// (the server applies 500 when omitted). See api-contract.md.
    /// </summary>
    Task<IReadOnlyList<Measurement>> GetMeasurementsAsync(
        int elderId, MeasurementType? type, CancellationToken ct,
        DateTimeOffset? from = null, DateTimeOffset? to = null, int? limit = null);

    Task<Measurement> AddMeasurementAsync(int elderId, AddMeasurementRequest request, CancellationToken ct);

    /// <summary>Database provider name reported by GET /api/health ("PostgreSQL" or "InMemory").</summary>
    Task<string?> GetHealthAsync(CancellationToken ct);

    /// <summary>POST /api/auth/request-code: the server creates a one-time code for the phone number. Throws <see cref="ApiValidationException"/> (field "phone") for a bad number.</summary>
    Task<CodeRequestInfo> RequestCodeAsync(string phone, CancellationToken ct);

    /// <summary>POST /api/auth/verify-code. A wrong, expired or locked code is an <see cref="ApiValidationException"/> (field "code").</summary>
    Task<AuthTokens> VerifyCodeAsync(string phone, string code, CancellationToken ct);

    /// <summary>GET /api/me: the signed-in user and the elders they may open.</summary>
    Task<Me> GetMeAsync(CancellationToken ct);

    /// <summary>POST /api/auth/sign-out: revokes this device's session on the server.</summary>
    Task SignOutAsync(CancellationToken ct);

    /// <summary>GET /api/elders: only the elders the signed-in user may open, with their consent status.</summary>
    Task<IReadOnlyList<ElderListItem>> GetEldersAsync(CancellationToken ct);

    /// <summary>POST /api/elders. A bad name or birth year is an <see cref="ApiValidationException"/>.</summary>
    Task<ElderListItem> CreateElderAsync(CreateElderRequest request, CancellationToken ct);

    /// <summary>PATCH /api/elders/{id}: renames the elder.</summary>
    Task<Elder> RenameElderAsync(int elderId, string displayName, CancellationToken ct);

    /// <summary>GET /api/notices/current (public): the notice text to show before a consent.</summary>
    Task<Notice> GetCurrentNoticeAsync(CancellationToken ct);

    /// <summary>POST /api/elders/{id}/consents.</summary>
    Task<ConsentRecord> RecordConsentAsync(int elderId, RecordConsentRequest request, CancellationToken ct);

    /// <summary>GET /api/elders/{id}/consents, newest first.</summary>
    Task<IReadOnlyList<ConsentRecord>> GetConsentsAsync(int elderId, CancellationToken ct);

    /// <summary>POST /api/elders/{id}/consents/{consentId}/withdraw. Idempotent.</summary>
    Task<ConsentRecord> WithdrawConsentAsync(int elderId, int consentId, CancellationToken ct);

    /// <summary>POST /api/auth/google. 401/503 come back as <see cref="ApiSignInException"/> with the server's Turkish text.</summary>
    Task<AuthTokens> SignInWithGoogleAsync(string idToken, CancellationToken ct);

    /// <summary>POST /api/auth/email/request-code. A bad address is an <see cref="ApiValidationException"/> (field "email").</summary>
    Task<CodeRequestInfo> RequestEmailCodeAsync(string email, CancellationToken ct);

    /// <summary>POST /api/auth/email/verify-code. A wrong code is an <see cref="ApiValidationException"/> (field "code").</summary>
    Task<AuthTokens> VerifyEmailCodeAsync(string email, string code, CancellationToken ct);

    /// <summary>PUT /api/me/profile. Field errors on "fullName" and "phone".</summary>
    Task<AuthUser> UpdateProfileAsync(string fullName, string phone, CancellationToken ct);
}

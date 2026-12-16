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
}

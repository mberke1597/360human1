namespace Human360.Mobile.Core.Api;

/// <summary>The signed-in person, as the API reports them.</summary>
public sealed record AuthUser(int Id, string PhoneNumber);

/// <summary>POST /api/auth/verify-code and /api/auth/refresh. The tokens are shown once; keep them in <see cref="Auth.ITokenStore"/> only.</summary>
public sealed record AuthTokens(
    string AccessToken, DateTimeOffset AccessExpiresAt, string RefreshToken, DateTimeOffset RefreshExpiresAt, AuthUser User)
{
    /// <summary>The compiler-made record text would print both tokens into logs and exception messages; this never does.</summary>
    public override string ToString() => $"AuthTokens {{ User = {User.Id}, AccessExpiresAt = {AccessExpiresAt:O}, RefreshExpiresAt = {RefreshExpiresAt:O}, tokens hidden }}";
}

/// <summary>POST /api/auth/request-code.</summary>
public sealed record CodeRequestInfo(int ExpiresInSeconds, int ResendAfterSeconds);

/// <summary>One elder the user may open (<c>role</c> is "Owner" for now).</summary>
public sealed record ElderSummary(int Id, string FullName, string Role);

/// <summary>GET /api/me.</summary>
public sealed record Me(AuthUser User, IReadOnlyList<ElderSummary> Elders);

internal sealed record RequestCodeBody(string Phone);

internal sealed record VerifyCodeBody(string Phone, string Code);

internal sealed record RefreshBody(string RefreshToken);

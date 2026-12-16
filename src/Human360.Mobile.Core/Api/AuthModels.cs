namespace Human360.Mobile.Core.Api;

/// <summary>The signed-in person, as the API reports them.</summary>
public sealed record AuthUser(
    int Id, string? FullName = null, string? Email = null, string? Phone = null, bool PhoneVerified = false, bool ProfileComplete = false)
{
    /// <summary>A phone-code user (development sign-in), for tests and fakes.</summary>
    public static AuthUser ForPhone(int id, string phone) => new(Id: id, Phone: phone, PhoneVerified: true);
}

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
public sealed record Me(
    int Id, string? FullName, string? Email, string? Phone, bool PhoneVerified, bool ProfileComplete, IReadOnlyList<ElderSummary> Elders)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public AuthUser User => new(Id, FullName, Email, Phone, PhoneVerified, ProfileComplete);

    public static Me From(AuthUser user, IReadOnlyList<ElderSummary> elders) =>
        new(user.Id, user.FullName, user.Email, user.Phone, user.PhoneVerified, user.ProfileComplete, elders);
}

internal sealed record RequestCodeBody(string Phone);

internal sealed record VerifyCodeBody(string Phone, string Code);

internal sealed record RefreshBody(string RefreshToken);

internal sealed record GoogleSignInBody(string IdToken);

internal sealed record EmailRegisterBody(string Email, string Password, string FullName);

internal sealed record EmailSignInBody(string Email, string Password);

internal sealed record ProfileBody(string FullName, string Phone);

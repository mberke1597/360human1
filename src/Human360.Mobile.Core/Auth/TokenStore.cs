using Human360.Mobile.Core.Api;

namespace Human360.Mobile.Core.Auth;

/// <summary>What is kept on the device between runs. Only <see cref="Auth.ITokenStore"/> implementations may persist it.</summary>
public sealed record StoredSession(
    string AccessToken, DateTimeOffset AccessExpiresAt, string RefreshToken, DateTimeOffset RefreshExpiresAt,
    string PhoneNumber, int? ElderId)
{
    public static StoredSession From(AuthTokens tokens, int? elderId) => new(
        tokens.AccessToken, tokens.AccessExpiresAt, tokens.RefreshToken, tokens.RefreshExpiresAt, tokens.User.PhoneNumber, elderId);

    /// <summary>The same session with fresh tokens (after a refresh); the selected elder is kept.</summary>
    public StoredSession WithTokens(AuthTokens tokens) => From(tokens, ElderId);

    public override string ToString() => "StoredSession { tokens hidden }"; // never let a token reach a log line
}

/// <summary>
/// Secure persistence of the session (Android: SecureStorage). Implementations must never log values, and must
/// treat an unreadable store as empty (<c>GetAsync</c> returns null and the broken data is wiped).
/// </summary>
public interface ITokenStore
{
    Task<StoredSession?> GetAsync();

    Task SetAsync(StoredSession session);

    Task ClearAsync();
}

/// <summary>JSON form of <see cref="StoredSession"/> for <see cref="ITokenStore"/> implementations (source-generated, trim safe).</summary>
public static class StoredSessionJson
{
    public static string Serialize(StoredSession session) =>
        System.Text.Json.JsonSerializer.Serialize(session, Api.HumanApiJsonContext.Default.StoredSession);

    public static StoredSession? Deserialize(string json) =>
        System.Text.Json.JsonSerializer.Deserialize(json, Api.HumanApiJsonContext.Default.StoredSession);
}

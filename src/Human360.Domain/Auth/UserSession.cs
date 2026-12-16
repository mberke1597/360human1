namespace Human360.Domain.Auth;

/// <summary>
/// A signed-in device. Holds hashes of an opaque short-lived access token and a rotating refresh token, never the tokens.
/// Every refresh replaces both tokens; the previous refresh token is remembered so that its reuse (a stolen copy) revokes the session.
/// </summary>
public sealed class UserSession
{
    public static readonly TimeSpan AccessLifetime = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan RefreshLifetime = TimeSpan.FromDays(30);

    /// <summary>A session never lives longer than this from sign-in, however often it is refreshed.</summary>
    public static readonly TimeSpan AbsoluteLifetime = TimeSpan.FromDays(120);

    /// <summary>After a rotation the previous refresh token is answered with a plain 401 for this long (a retry after a lost response); later reuse revokes the session.</summary>
    public static readonly TimeSpan RotationGrace = TimeSpan.FromSeconds(30);

    private UserSession() { AccessTokenHash = string.Empty; RefreshTokenHash = string.Empty; } // EF Core

    public UserSession(int userId, string accessTokenHash, string refreshTokenHash, DateTime nowUtc,
        TimeSpan? accessLifetime = null, TimeSpan? refreshLifetime = null)
    {
        AccessTokenHash = accessTokenHash;
        RefreshTokenHash = refreshTokenHash;
        Id = Guid.NewGuid();
        UserId = userId;
        CreatedAt = nowUtc;
        Rotate(accessTokenHash, refreshTokenHash, nowUtc, accessLifetime, refreshLifetime, keepPrevious: false);
    }

    public Guid Id { get; private set; }
    public int UserId { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public string AccessTokenHash { get; private set; }
    public DateTime AccessExpiresAt { get; private set; }
    public string RefreshTokenHash { get; private set; }
    public DateTime RefreshExpiresAt { get; private set; }
    public string? PreviousRefreshTokenHash { get; private set; }
    public DateTime? RevokedAt { get; private set; }

    /// <summary>When the tokens were last rotated (null before the first refresh).</summary>
    public DateTime? RotatedAt { get; private set; }

    /// <summary>Optimistic concurrency token, bumped on every change: two parallel refreshes cannot both rotate.</summary>
    public int Version { get; private set; }

    public bool IsRevoked => RevokedAt is not null;
    public DateTime AbsoluteExpiresAt => CreatedAt + AbsoluteLifetime;
    public bool AccessIsValid(DateTime nowUtc) => !IsRevoked && nowUtc < AccessExpiresAt && nowUtc < RefreshExpiresAt;
    public bool RefreshIsValid(DateTime nowUtc) => !IsRevoked && nowUtc < RefreshExpiresAt;

    /// <summary>True while a just-replaced refresh token may still be presented without it counting as theft.</summary>
    public bool IsInRotationGrace(DateTime nowUtc) => RotatedAt is { } r && nowUtc - r < RotationGrace;

    /// <summary>Replaces both tokens (rotation). The refresh lifetime restarts, so an active device stays signed in.</summary>
    public void Rotate(string accessTokenHash, string refreshTokenHash, DateTime nowUtc,
        TimeSpan? accessLifetime = null, TimeSpan? refreshLifetime = null, bool keepPrevious = true)
    {
        PreviousRefreshTokenHash = keepPrevious ? RefreshTokenHash : null;
        RotatedAt = keepPrevious ? nowUtc : null;
        AccessTokenHash = accessTokenHash;
        RefreshTokenHash = refreshTokenHash;
        // Neither token outlives the absolute cap, so a stolen-but-refreshed session still ends.
        var cap = AbsoluteExpiresAt;
        var access = nowUtc + (accessLifetime ?? AccessLifetime);
        var refresh = nowUtc + (refreshLifetime ?? RefreshLifetime);
        AccessExpiresAt = access < cap ? access : cap;
        RefreshExpiresAt = refresh < cap ? refresh : cap;
        Version++;
    }

    public void Revoke(DateTime nowUtc)
    {
        if (RevokedAt is not null) return;
        RevokedAt = nowUtc;
        Version++;
    }
}

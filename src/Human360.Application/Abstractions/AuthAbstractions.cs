using Human360.Domain.Auth;

namespace Human360.Application.Abstractions;

public interface IUserRepository
{
    Task<User?> GetByIdAsync(int id, CancellationToken ct = default);
    Task<User?> GetByPhoneAsync(string phoneNumber, CancellationToken ct = default);

    /// <summary>Returns the user with this phone number, creating it when it does not exist (also under a concurrent call).</summary>
    Task<User> GetOrCreateAsync(string phoneNumber, DateTime nowUtc, CancellationToken ct = default);

    Task<User?> GetByEmailAsync(string email, CancellationToken ct = default);

    /// <summary>Creates a password account. Null when a user with this (normalised) e-mail already exists (also under a concurrent call).</summary>
    Task<User?> CreatePasswordUserAsync(string email, string fullName, string passwordHash, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>
    /// The user of this Google account. Order: by <paramref name="sub"/>; else the user whose e-mail equals the (verified) Google e-mail,
    /// which gets the sub linked; else a new user. Null when the e-mail belongs to a user that is already linked to another Google account
    /// (nothing is linked or created: never sign into someone else's user because an address was handed over).
    /// When that user is a password-only account (unverified e-mail) the password is removed and every session of it is revoked:
    /// the verified Google owner wins.
    /// </summary>
    Task<User?> GetOrCreateByGoogleAsync(string sub, string email, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>Saves name and contact phone. False when the user no longer exists.</summary>
    Task<bool> UpdateProfileAsync(int id, string fullName, string contactPhone, CancellationToken ct = default);
}

public interface ISignInCodeRepository
{
    Task AddAsync(SignInCode code, CancellationToken ct = default);

    /// <summary>The newest code for the phone that was not consumed, or null.</summary>
    Task<SignInCode?> GetLatestOpenAsync(string phoneNumber, CancellationToken ct = default);

    /// <summary>When the newest code for the phone (consumed or not) was created, or null.</summary>
    Task<DateTime?> GetLatestCreatedAtAsync(string phoneNumber, CancellationToken ct = default);

    /// <summary>Marks every open code of the phone consumed, so only the newest code can sign in.</summary>
    Task SupersedeOpenAsync(string phoneNumber, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>
    /// Saves the code. False when another request changed the row first (optimistic concurrency): nothing was written
    /// and the caller must read the row again and decide again.
    /// </summary>
    Task<bool> SaveAsync(SignInCode code, CancellationToken ct = default);

    /// <summary>Codes created for the phone since <paramref name="sinceUtc"/> (any state), their failed attempts in total, and the oldest creation time. Read from the table so it survives restarts.</summary>
    Task<PhoneCodeActivity> GetActivitySinceAsync(string phoneNumber, DateTime sinceUtc, CancellationToken ct = default);

    /// <summary>Deletes codes that expired before <paramref name="olderThanUtc"/> (retention). Returns the number removed.</summary>
    Task<int> DeleteExpiredAsync(DateTime olderThanUtc, CancellationToken ct = default);
}

public sealed record PhoneCodeActivity(int CodesCreated, int FailedAttempts, DateTime? OldestCreatedAt);

public interface ISessionRepository
{
    Task AddAsync(UserSession session, CancellationToken ct = default);
    Task<UserSession?> GetByAccessHashAsync(string accessTokenHash, CancellationToken ct = default);

    /// <summary>The session whose current refresh token has this hash, or whose previous one has (see <see cref="UserSession.PreviousRefreshTokenHash"/>).</summary>
    Task<UserSession?> GetByRefreshHashAsync(string refreshTokenHash, CancellationToken ct = default);

    Task<UserSession?> GetByIdAsync(Guid id, CancellationToken ct = default);

    /// <summary>Saves the session. False when another request changed it first (optimistic concurrency); nothing was written.</summary>
    Task<bool> SaveAsync(UserSession session, CancellationToken ct = default);

    /// <summary>Deletes sessions that ended (revoked, or refresh/absolute expiry) before <paramref name="olderThanUtc"/>. Returns the number removed.</summary>
    Task<int> DeleteEndedAsync(DateTime olderThanUtc, CancellationToken ct = default);
}

public interface IElderAccessRepository
{
    Task<bool> HasAccessAsync(int userId, int elderId, CancellationToken ct = default);
    Task<IReadOnlyList<ElderAccessInfo>> ListForUserAsync(int userId, CancellationToken ct = default);
    Task AddAsync(ElderAccess access, CancellationToken ct = default);
}

public sealed record ElderAccessInfo(int ElderId, string ElderName, ElderRole Role);

/// <summary>Slow, salted password hashing (PBKDF2). The implementation lives in Infrastructure.</summary>
public interface IPasswordHasher
{
    /// <summary>"pbkdf2-sha256$iterations$salt$hash" with a fresh random salt.</summary>
    string Hash(string password);

    /// <summary>
    /// Constant-time check. A null or malformed <paramref name="storedHash"/> still does the full amount of work (against a dummy hash)
    /// and returns false, so "no such user" and "wrong password" take the same time.
    /// </summary>
    bool Verify(string password, string? storedHash);
}

/// <summary>Verifies a Google ID token (signature, issuer, audience, expiry). Null when it is not valid.</summary>
public interface IGoogleTokenVerifier
{
    Task<GoogleIdentity?> VerifyAsync(string idToken, CancellationToken ct = default);
}

public sealed record GoogleIdentity(string Subject, string? Email, bool EmailVerified);

/// <summary>Delivers a sign-in code. No SMS provider yet: Development logs it, other environments refuse (see Infrastructure).</summary>
public interface ICodeSender
{
    /// <summary>False when the code could not be delivered (nothing configured).</summary>
    Task<bool> SendAsync(string phoneNumber, string code, CancellationToken ct = default);
}

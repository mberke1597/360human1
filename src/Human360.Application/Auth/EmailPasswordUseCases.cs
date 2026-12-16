using System.Globalization;
using Human360.Application.Abstractions;
using Human360.Application.Common;
using Human360.Domain.Auth;

namespace Human360.Application.Auth;

/// <summary>Display-name rules shared by registration and the profile: 2-100 characters, no control, format or private-use characters; registration also rejects lone surrogates.</summary>
public static class PersonName
{
    public static bool IsValid(string name) =>
        name.Length >= User.NameMinLength && name.Length <= User.NameMaxLength && !name.Any(IsForbidden);

    private static bool IsForbidden(char c) =>
        char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.PrivateUse;

    /// <summary>Collapses runs of white space and trims.</summary>
    public static string? Clean(string? name) =>
        name is null ? null : string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>Creates a password account and signs it in. The e-mail is stored as typed-normalised and is NOT verified.</summary>
public sealed class RegisterWithEmail(
    IUserRepository users, ISessionRepository sessions, IPasswordHasher hasher,
    AuthCrypto crypto, RequestThrottle throttle, AuthOptions options, TimeProvider clock)
{
    public const int PasswordMinLength = 8;
    public const int PasswordMaxLength = 128;

    public async Task<Result<SessionTokens>> ExecuteAsync(string? email, string? password, string? fullName, string clientKey, CancellationToken ct = default)
    {
        var errors = new ValidationErrors();
        var normalised = EmailAddress.Normalise(email);
        if (normalised is null) errors.Add("email", AuthMessages.EmailInvalid);

        var name = PersonName.Clean(fullName);
        if (string.IsNullOrEmpty(name)) errors.Add("fullName", AuthMessages.NameMissing);
        else if (!PersonName.IsValid(name) || HasLoneSurrogate(name)) errors.Add("fullName", AuthMessages.NameInvalid);

        if (string.IsNullOrEmpty(password) || password.Length < PasswordMinLength) errors.Add("password", AuthMessages.PasswordTooShort);
        else if (password.Length > PasswordMaxLength) errors.Add("password", AuthMessages.PasswordTooLong);
        else if (string.IsNullOrWhiteSpace(password)) errors.Add("password", AuthMessages.PasswordBlank);
        else if (string.Equals(password.Trim(), email?.Trim(), StringComparison.OrdinalIgnoreCase)) errors.Add("password", AuthMessages.PasswordIsEmail);
        if (errors.Any) return Result<SessionTokens>.Invalid(errors.ToDictionary());

        if (!throttle.TryHit($"register-ip:{clientKey}", options.CodeRequestsPerIpPerHour, TimeSpan.FromHours(1), out var wait))
            return Result<SessionTokens>.RateLimited(AuthMessages.TooManyRequests, (int)Math.Ceiling(wait.TotalSeconds));

        var now = clock.GetUtcNow().UtcDateTime;
        var hash = hasher.Hash(password!);
        var user = await users.CreatePasswordUserAsync(normalised!, name!, hash, now, ct);
        if (user is null) return Result<SessionTokens>.AlreadyExists(AuthMessages.AccountExists);

        var tokens = SessionFactory.Start(user, crypto, options, now, out var session);
        await sessions.AddAsync(session, ct);
        return Result<SessionTokens>.Ok(tokens);
    }

    private static bool HasLoneSurrogate(string s)
    {
        for (var i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { i++; continue; }
            if (char.IsSurrogate(s[i])) return true;
        }
        return false;
    }
}

/// <summary>
/// Signs in with e-mail and password. Every failure (no such user, no password set, wrong password, malformed input) is the same
/// 401 after the same amount of hashing work. Failures are counted per e-mail address (cumulative per hour) and per IP.
/// </summary>
public sealed class SignInWithEmail(
    IUserRepository users, ISessionRepository sessions, IPasswordHasher hasher,
    AuthCrypto crypto, RequestThrottle throttle, AuthOptions options, TimeProvider clock)
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    public async Task<Result<SessionTokens>> ExecuteAsync(string? email, string? password, string clientKey, CancellationToken ct = default)
    {
        if (!throttle.TryHit($"pw-ip:{clientKey}", options.VerifyAttemptsPerIpPerHour, Hour, out var ipWait))
            return Result<SessionTokens>.RateLimited(AuthMessages.TooManyRequests, (int)Math.Ceiling(ipWait.TotalSeconds));

        var normalised = EmailAddress.Normalise(email);
        var failKey = $"pw-fail:{normalised ?? "?"}";

        // The cap counts failures only; it is checked before any hashing. In memory, so per process.
        if (normalised is not null && throttle.IsFull(failKey, options.FailedVerifiesPerPhonePerHour, Hour, out var wait))
            return Result<SessionTokens>.RateLimited(AuthMessages.TooManyRequests, (int)Math.Ceiling(wait.TotalSeconds));

        var user = normalised is null ? null : await users.GetByEmailAsync(normalised, ct);
        var tooLong = password is null || password.Length > RegisterWithEmail.PasswordMaxLength;
        // Always hash: against the stored hash, or a dummy when there is none (Verify does the same work for null).
        var ok = hasher.Verify(tooLong ? string.Empty : password!, user?.PasswordHash);

        if (!ok || user is null || tooLong)
        {
            if (normalised is not null) throttle.TryHit(failKey, options.FailedVerifiesPerPhonePerHour, Hour, out _);
            return Result<SessionTokens>.Unauthorized(AuthMessages.SignInFailed);
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var tokens = SessionFactory.Start(user, crypto, options, now, out var session);
        await sessions.AddAsync(session, ct);
        return Result<SessionTokens>.Ok(tokens);
    }
}

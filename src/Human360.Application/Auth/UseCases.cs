using Human360.Application.Abstractions;
using Human360.Application.Common;
using Human360.Domain.Auth;

namespace Human360.Application.Auth;

public sealed record CodeRequested(int ExpiresInSeconds, int ResendAfterSeconds);

public sealed record UserDto(int Id, string PhoneNumber);

/// <summary>Tokens are shown to the client exactly once, here; the server keeps only hashes.</summary>
public sealed record SessionTokens(
    string AccessToken, DateTime AccessExpiresAt, string RefreshToken, DateTime RefreshExpiresAt, UserDto User);

public sealed record ElderSummary(int Id, string FullName, string Role);

public sealed record MeDto(UserDto User, IReadOnlyList<ElderSummary> Elders);

/// <summary>The identity behind a valid access token.</summary>
public sealed record AuthenticatedSession(Guid SessionId, int UserId);

public static class AuthMessages
{
    public const string PhoneInvalid = "Geçerli bir cep telefonu numarası girin (ör. 0555 000 00 00).";
    public const string CodeMissing = "Kodu yazın.";
    public const string CodeWrong = "Kod hatalı.";
    public const string CodeExpired = "Kodun süresi doldu, yeni kod isteyin.";
    public const string CodeLocked = "Çok fazla hatalı deneme. Yeni kod isteyin.";
    public const string TooManyRequests = "Çok fazla deneme yapıldı. Lütfen biraz bekleyip tekrar deneyin.";
    public const string SendUnavailable = "Kod şu anda gönderilemiyor.";
    public const string SessionInvalid = "Oturumunuzun süresi doldu, lütfen tekrar giriş yapın.";
    public const string ElderForbidden = "Bu kişinin kayıtlarına erişim izniniz yok.";
}

/// <summary>Step 1: create a one-time code for a phone number and hand it to <see cref="ICodeSender"/>.</summary>
public sealed class RequestSignInCode(
    ISignInCodeRepository codes, ICodeSender sender, AuthCrypto crypto, RequestThrottle throttle, AuthOptions options, TimeProvider clock)
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    public async Task<Result<CodeRequested>> ExecuteAsync(string? phone, string clientKey, CancellationToken ct = default)
    {
        var normalised = PhoneNumber.Normalise(phone);
        if (normalised is null)
            return Result<CodeRequested>.Invalid(new Dictionary<string, string[]> { ["phone"] = [AuthMessages.PhoneInvalid] });

        // The same answer for every number: nothing here says whether the number has an account.
        if (!throttle.TryHit($"code-ip:{clientKey}", options.CodeRequestsPerIpPerHour, Hour, out var ipWait))
            return Result<CodeRequested>.RateLimited(AuthMessages.TooManyRequests, (int)Math.Ceiling(ipWait.TotalSeconds));

        var now = clock.GetUtcNow().UtcDateTime;
        var last = await codes.GetLatestCreatedAtAsync(normalised, ct);
        if (last is { } l && now - l < options.ResendCooldown)
            return Result<CodeRequested>.RateLimited(AuthMessages.TooManyRequests,
                (int)Math.Ceiling((options.ResendCooldown - (now - l)).TotalSeconds));

        // Per-phone limits come from the table, not from memory: they survive a restart and hold across instances.
        var activity = await codes.GetActivitySinceAsync(normalised, now - Hour, ct);
        if (activity.CodesCreated >= options.CodesPerPhonePerHour || activity.FailedAttempts >= options.FailedVerifiesPerPhonePerHour)
            return Result<CodeRequested>.RateLimited(AuthMessages.TooManyRequests, WaitUntilWindowFrees(activity, now));

        var code = crypto.NewCode();
        if (!await sender.SendAsync(normalised, code, ct))
            return Result<CodeRequested>.Unavailable(AuthMessages.SendUnavailable);

        await codes.SupersedeOpenAsync(normalised, now, ct);
        await codes.AddAsync(new SignInCode(normalised, crypto.HashCode(normalised, code), now), ct);
        return Result<CodeRequested>.Ok(new CodeRequested((int)SignInCode.Lifetime.TotalSeconds, (int)options.ResendCooldown.TotalSeconds));
    }

    internal static int WaitUntilWindowFrees(PhoneCodeActivity activity, DateTime now) =>
        activity.OldestCreatedAt is { } oldest ? (int)Math.Ceiling((oldest + Hour - now).TotalSeconds) : (int)Hour.TotalSeconds;
}

/// <summary>Step 2: check the code; on success create the user (first sign-in) and a session.</summary>
public sealed class VerifySignInCode(
    ISignInCodeRepository codes, IUserRepository users, ISessionRepository sessions,
    AuthCrypto crypto, RequestThrottle throttle, AuthOptions options, TimeProvider clock)
{
    public async Task<Result<SessionTokens>> ExecuteAsync(string? phone, string? code, string clientKey, CancellationToken ct = default)
    {
        var errors = new ValidationErrors();
        var normalised = PhoneNumber.Normalise(phone);
        if (normalised is null) errors.Add("phone", AuthMessages.PhoneInvalid);
        var digits = code?.Trim();
        if (string.IsNullOrEmpty(digits)) errors.Add("code", AuthMessages.CodeMissing);
        else if (digits.Length != SignInCode.Length || !digits.All(char.IsAsciiDigit)) errors.Add("code", AuthMessages.CodeWrong);
        if (errors.Any) return Result<SessionTokens>.Invalid(errors.ToDictionary());

        if (!throttle.TryHit($"verify-ip:{clientKey}", options.VerifyAttemptsPerIpPerHour, TimeSpan.FromHours(1), out var wait))
            return Result<SessionTokens>.RateLimited(AuthMessages.TooManyRequests, (int)Math.Ceiling(wait.TotalSeconds));

        var now = clock.GetUtcNow().UtcDateTime;

        // Cumulative cap across codes: asking for a fresh code does not reset the guesses already spent on this number.
        var activity = await codes.GetActivitySinceAsync(normalised!, now - TimeSpan.FromHours(1), ct);
        if (activity.FailedAttempts >= options.FailedVerifiesPerPhonePerHour)
            return Result<SessionTokens>.RateLimited(AuthMessages.TooManyRequests, RequestSignInCode.WaitUntilWindowFrees(activity, now));

        // Every change to the code row is a compare-and-swap (concurrency token). Parallel requests that read the same
        // row cannot both count or both consume: the loser re-reads and decides again.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var open = await codes.GetLatestOpenAsync(normalised!, ct);
            if (open is null) return Invalid(AuthMessages.CodeWrong); // same answer as a wrong code: no oracle for "a code was requested"
            if (open.IsExpired(now)) return Invalid(AuthMessages.CodeExpired);
            if (open.IsLocked) return Invalid(AuthMessages.CodeLocked);

            if (!crypto.CodeMatches(normalised!, digits!, open.CodeHash))
            {
                open.RegisterFailure();
                if (!await codes.SaveAsync(open, ct)) continue;
                return Invalid(open.IsLocked ? AuthMessages.CodeLocked : AuthMessages.CodeWrong);
            }

            open.Consume(now);
            if (!await codes.SaveAsync(open, ct)) continue; // another request consumed or counted first

            var user = await users.GetOrCreateAsync(normalised!, now, ct);
            var tokens = SessionFactory.Start(user, crypto, options, now, out var session);
            await sessions.AddAsync(session, ct);
            return Result<SessionTokens>.Ok(tokens);
        }
        return Invalid(AuthMessages.CodeWrong); // sustained contention: fail closed

    }

    private static Result<SessionTokens> Invalid(string message) =>
        Result<SessionTokens>.Invalid(new Dictionary<string, string[]> { ["code"] = [message] });
}

internal static class SessionFactory
{
    public static SessionTokens Start(User user, AuthCrypto crypto, AuthOptions options, DateTime now, out UserSession session)
    {
        var access = crypto.NewToken();
        var refresh = crypto.NewToken();
        session = new UserSession(user.Id, AuthCrypto.HashToken(access), AuthCrypto.HashToken(refresh), now,
            options.AccessLifetime, options.RefreshLifetime);
        return new SessionTokens(access, session.AccessExpiresAt, refresh, session.RefreshExpiresAt,
            new UserDto(user.Id, user.PhoneNumber));
    }
}

/// <summary>Swaps a refresh token for a new access and refresh token. The old refresh token stops working; presenting it again after a 30 s grace window revokes the session.</summary>
public sealed class RefreshSession(
    ISessionRepository sessions, IUserRepository users, AuthCrypto crypto, AuthOptions options, TimeProvider clock)
{
    public async Task<Result<SessionTokens>> ExecuteAsync(string? refreshToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken) || refreshToken.Length > 200)
            return Result<SessionTokens>.Unauthorized(AuthMessages.SessionInvalid);

        var now = clock.GetUtcNow().UtcDateTime;
        var hash = AuthCrypto.HashToken(refreshToken);
        var session = await sessions.GetByRefreshHashAsync(hash, ct);
        if (session is null) return Result<SessionTokens>.Unauthorized(AuthMessages.SessionInvalid);

        if (session.RefreshTokenHash != hash)
        {
            if (session.IsRevoked) return Result<SessionTokens>.Unauthorized(AuthMessages.SessionInvalid);
            // Just after a rotation the old token is most likely a retry whose response was lost (or a parallel refresh):
            // refuse it but keep the session. Later, an old token coming back means the pair was copied: kill the session.
            if (session.IsInRotationGrace(now)) return Result<SessionTokens>.Unauthorized(AuthMessages.SessionInvalid);
            session.Revoke(now);
            await sessions.SaveAsync(session, ct);
            return Result<SessionTokens>.Unauthorized(AuthMessages.SessionInvalid);
        }
        if (!session.RefreshIsValid(now)) return Result<SessionTokens>.Unauthorized(AuthMessages.SessionInvalid);

        var user = await users.GetByIdAsync(session.UserId, ct);
        if (user is null) return Result<SessionTokens>.Unauthorized(AuthMessages.SessionInvalid);

        var access = crypto.NewToken();
        var refresh = crypto.NewToken();
        session.Rotate(AuthCrypto.HashToken(access), AuthCrypto.HashToken(refresh), now, options.AccessLifetime, options.RefreshLifetime);
        // Lost a race with a parallel refresh (or sign-out): only one request may rotate. Answer 401 without revoking.
        if (!await sessions.SaveAsync(session, ct)) return Result<SessionTokens>.Unauthorized(AuthMessages.SessionInvalid);
        return Result<SessionTokens>.Ok(new SessionTokens(access, session.AccessExpiresAt, refresh, session.RefreshExpiresAt,
            new UserDto(user.Id, user.PhoneNumber)));
    }
}

/// <summary>Resolves a bearer token to a session. Null when unknown, expired or revoked.</summary>
public sealed class ValidateAccessToken(ISessionRepository sessions, TimeProvider clock)
{
    public async Task<AuthenticatedSession?> ExecuteAsync(string? token, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 200) return null;
        var session = await sessions.GetByAccessHashAsync(AuthCrypto.HashToken(token), ct);
        return session is not null && session.AccessIsValid(clock.GetUtcNow().UtcDateTime)
            ? new AuthenticatedSession(session.Id, session.UserId)
            : null;
    }
}

public sealed class SignOutSession(ISessionRepository sessions, TimeProvider clock)
{
    /// <summary>Revokes the session (idempotent). Both its tokens stop working at once.</summary>
    public async Task ExecuteAsync(Guid sessionId, CancellationToken ct = default)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var session = await sessions.GetByIdAsync(sessionId, ct);
            if (session is null || session.IsRevoked) return;
            session.Revoke(clock.GetUtcNow().UtcDateTime);
            if (await sessions.SaveAsync(session, ct)) return;
        }
    }
}

public sealed class GetMe(IUserRepository users, IElderAccessRepository access)
{
    public async Task<Result<MeDto>> ExecuteAsync(int userId, CancellationToken ct = default)
    {
        var user = await users.GetByIdAsync(userId, ct);
        if (user is null) return Result<MeDto>.Unauthorized(AuthMessages.SessionInvalid);
        var elders = (await access.ListForUserAsync(userId, ct))
            .Select(a => new ElderSummary(a.ElderId, a.ElderName, a.Role.ToString())).ToList();
        return Result<MeDto>.Ok(new MeDto(new UserDto(user.Id, user.PhoneNumber), elders));
    }
}

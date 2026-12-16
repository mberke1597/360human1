using Human360.Application.Abstractions;
using Human360.Application.Common;
using Human360.Domain.Auth;

namespace Human360.Application.Auth;

public sealed record CodeRequested(int ExpiresInSeconds, int ResendAfterSeconds);

/// <summary>The signed-in person. <c>Phone</c> is the profile phone (unverified, <c>PhoneVerified=false</c>), or a verified sign-in phone (development).</summary>
public sealed record UserDto(int Id, string? FullName, string? Email, string? Phone, bool PhoneVerified, bool ProfileComplete)
{
    public static UserDto From(User u) => new(u.Id, u.FullName, u.Email, u.ContactPhone ?? u.PhoneNumber,
        u.ContactPhone is null && u.PhoneNumber is not null, u.ProfileComplete);
}

/// <summary>Tokens are shown to the client exactly once, here; the server keeps only hashes.</summary>
public sealed record SessionTokens(
    string AccessToken, DateTime AccessExpiresAt, string RefreshToken, DateTime RefreshExpiresAt, UserDto User);

public sealed record ElderSummary(int Id, string FullName, string Role);

public sealed record MeDto(int Id, string? FullName, string? Email, string? Phone, bool PhoneVerified, bool ProfileComplete, IReadOnlyList<ElderSummary> Elders);

/// <summary>The identity behind a valid access token.</summary>
public sealed record AuthenticatedSession(Guid SessionId, int UserId);

public static class AuthMessages
{
    public const string PhoneInvalid = "Geçerli bir cep telefonu numarası girin (ör. 0555 000 00 00).";
    public const string EmailInvalid = "Geçerli bir e-posta adresi girin.";
    public const string EmailNotConfigured = "E-posta ile giriş henüz yapılandırılmadı.";
    public const string GoogleNotConfigured = "Google ile giriş henüz yapılandırılmadı.";
    public const string GoogleTokenMissing = "Google kimlik belirteci gerekli.";
    public const string GoogleFailed = "Google ile giriş doğrulanamadı.";
    public const string NameMissing = "Ad soyad gerekli.";
    public const string NameInvalid = "Ad soyad 2 ile 100 karakter arasında olmalı.";
    public const string PhoneMissing = "Telefon numarası gerekli.";
    public const string CodeMissing = "Kodu yazın.";
    public const string CodeWrong = "Kod hatalı.";
    public const string CodeExpired = "Kodun süresi doldu, yeni kod isteyin.";
    public const string CodeLocked = "Çok fazla hatalı deneme. Yeni kod isteyin.";
    public const string TooManyRequests = "Çok fazla deneme yapıldı. Lütfen biraz bekleyip tekrar deneyin.";
    public const string SendUnavailable = "Kod şu anda gönderilemiyor.";
    public const string SessionInvalid = "Oturumunuzun süresi doldu, lütfen tekrar giriş yapın.";
    public const string ElderForbidden = "Bu kişinin kayıtlarına erişim izniniz yok.";
}

/// <summary>Step 1 (phone, development only): create a one-time code for a phone number and hand it to <see cref="ICodeSender"/>.</summary>
public sealed class RequestSignInCode(
    ISignInCodeRepository codes, ICodeSender sender, AuthCrypto crypto, RequestThrottle throttle, AuthOptions options, TimeProvider clock)
{
    public async Task<Result<CodeRequested>> ExecuteAsync(string? phone, string clientKey, CancellationToken ct = default)
    {
        var normalised = PhoneNumber.Normalise(phone);
        if (normalised is null)
            return Result<CodeRequested>.Invalid(new Dictionary<string, string[]> { ["phone"] = [AuthMessages.PhoneInvalid] });

        return await CodeFlow.RequestAsync(SignInIdentifierKind.Phone, normalised, "code-ip", clientKey,
            (id, code, token) => sender.SendAsync(id, code, token), codes, crypto, throttle, options, clock, ct);
    }
}

/// <summary>Step 2 (phone, development only): check the code; on success create the user (first sign-in) and a session.</summary>
public sealed class VerifySignInCode(
    ISignInCodeRepository codes, IUserRepository users, ISessionRepository sessions,
    AuthCrypto crypto, RequestThrottle throttle, AuthOptions options, TimeProvider clock)
{
    public async Task<Result<SessionTokens>> ExecuteAsync(string? phone, string? code, string clientKey, CancellationToken ct = default)
    {
        var errors = new ValidationErrors();
        var normalised = PhoneNumber.Normalise(phone);
        if (normalised is null) errors.Add("phone", AuthMessages.PhoneInvalid);
        var digits = CodeFlow.ValidateCode(code, errors);
        if (errors.Any) return Result<SessionTokens>.Invalid(errors.ToDictionary());

        var now = clock.GetUtcNow().UtcDateTime;
        var failure = await CodeFlow.CheckAsync(normalised!, digits!, "verify-ip", clientKey, codes, crypto, throttle, options, clock, ct);
        if (failure is not null) return failure;

        var user = await users.GetOrCreateAsync(normalised!, now, ct);
        var tokens = SessionFactory.Start(user, crypto, options, now, out var session);
        await sessions.AddAsync(session, ct);
        return Result<SessionTokens>.Ok(tokens);
    }
}

/// <summary>Step 1 (e-mail): create a one-time code for an e-mail address and hand it to <see cref="IEmailCodeSender"/>.</summary>
public sealed class RequestEmailSignInCode(
    ISignInCodeRepository codes, IEmailCodeSender sender, AuthCrypto crypto, RequestThrottle throttle, AuthOptions options, TimeProvider clock)
{
    public async Task<Result<CodeRequested>> ExecuteAsync(string? email, string clientKey, CancellationToken ct = default)
    {
        var normalised = EmailAddress.Normalise(email);
        if (normalised is null)
            return Result<CodeRequested>.Invalid(new Dictionary<string, string[]> { ["email"] = [AuthMessages.EmailInvalid] });
        if (!sender.IsConfigured) return Result<CodeRequested>.Unavailable(AuthMessages.EmailNotConfigured);

        return await CodeFlow.RequestAsync(SignInIdentifierKind.Email, normalised, "email-code-ip", clientKey,
            (id, code, token) => sender.SendAsync(id, code, token), codes, crypto, throttle, options, clock, ct);
    }
}

/// <summary>Step 2 (e-mail): check the code; on success find or create the user by e-mail and start a session.</summary>
public sealed class VerifyEmailSignInCode(
    ISignInCodeRepository codes, IUserRepository users, ISessionRepository sessions,
    AuthCrypto crypto, RequestThrottle throttle, AuthOptions options, TimeProvider clock)
{
    public async Task<Result<SessionTokens>> ExecuteAsync(string? email, string? code, string clientKey, CancellationToken ct = default)
    {
        var errors = new ValidationErrors();
        var normalised = EmailAddress.Normalise(email);
        if (normalised is null) errors.Add("email", AuthMessages.EmailInvalid);
        var digits = CodeFlow.ValidateCode(code, errors);
        if (errors.Any) return Result<SessionTokens>.Invalid(errors.ToDictionary());

        var now = clock.GetUtcNow().UtcDateTime;
        var failure = await CodeFlow.CheckAsync(normalised!, digits!, "email-verify-ip", clientKey, codes, crypto, throttle, options, clock, ct);
        if (failure is not null) return failure;

        var user = await users.GetOrCreateByEmailAsync(normalised!, now, ct);
        var tokens = SessionFactory.Start(user, crypto, options, now, out var session);
        await sessions.AddAsync(session, ct);
        return Result<SessionTokens>.Ok(tokens);
    }
}

/// <summary>Sign in with a Google ID token (obtained by the app with the WEB client id as serverClientId).</summary>
public sealed class SignInWithGoogle(
    IGoogleTokenVerifier verifier, IUserRepository users, ISessionRepository sessions,
    AuthCrypto crypto, RequestThrottle throttle, AuthOptions options, TimeProvider clock)
{
    public const int MaxTokenLength = 4096;

    public async Task<Result<SessionTokens>> ExecuteAsync(string? idToken, string clientKey, CancellationToken ct = default)
    {
        if (options.GoogleClientIds.Count == 0) return Result<SessionTokens>.Unavailable(AuthMessages.GoogleNotConfigured);
        if (string.IsNullOrWhiteSpace(idToken) || idToken.Length > MaxTokenLength)
            return Result<SessionTokens>.Invalid(new Dictionary<string, string[]> { ["idToken"] = [AuthMessages.GoogleTokenMissing] });

        if (!throttle.TryHit($"google-ip:{clientKey}", options.VerifyAttemptsPerIpPerHour, TimeSpan.FromHours(1), out var wait))
            return Result<SessionTokens>.RateLimited(AuthMessages.TooManyRequests, (int)Math.Ceiling(wait.TotalSeconds));

        var identity = await verifier.VerifyAsync(idToken.Trim(), ct);
        var email = EmailAddress.Normalise(identity?.Email);
        // One answer for every failure (bad signature, audience, issuer, expiry, unverified or missing e-mail).
        if (identity is null || !identity.EmailVerified || email is null || string.IsNullOrWhiteSpace(identity.Subject) || identity.Subject.Length > 255)
            return Result<SessionTokens>.Unauthorized(AuthMessages.GoogleFailed);

        var now = clock.GetUtcNow().UtcDateTime;
        var user = await users.GetOrCreateByGoogleAsync(identity.Subject, email, now, ct);
        if (user is null) return Result<SessionTokens>.Unauthorized(AuthMessages.GoogleFailed);

        var tokens = SessionFactory.Start(user, crypto, options, now, out var session);
        await sessions.AddAsync(session, ct);
        return Result<SessionTokens>.Ok(tokens);
    }
}

/// <summary>Sets full name and phone number. The phone is unverified contact data: it is never used to sign in.</summary>
public sealed class UpdateProfile(IUserRepository users)
{
    public async Task<Result<UserDto>> ExecuteAsync(int userId, string? fullName, string? phone, CancellationToken ct = default)
    {
        var errors = new ValidationErrors();
        var name = fullName is null ? null : string.Join(' ', fullName.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (string.IsNullOrEmpty(name)) errors.Add("fullName", AuthMessages.NameMissing);
        else if (name.Length < User.NameMinLength || name.Length > User.NameMaxLength || name.Any(char.IsControl))
            errors.Add("fullName", AuthMessages.NameInvalid);
        var normalised = PhoneNumber.Normalise(phone);
        if (string.IsNullOrWhiteSpace(phone)) errors.Add("phone", AuthMessages.PhoneMissing);
        else if (normalised is null) errors.Add("phone", AuthMessages.PhoneInvalid);
        if (errors.Any) return Result<UserDto>.Invalid(errors.ToDictionary());

        if (!await users.UpdateProfileAsync(userId, name!, normalised!, ct)) return Result<UserDto>.Unauthorized(AuthMessages.SessionInvalid);
        var user = await users.GetByIdAsync(userId, ct);
        return user is null ? Result<UserDto>.Unauthorized(AuthMessages.SessionInvalid) : Result<UserDto>.Ok(UserDto.From(user));
    }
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
            UserDto.From(user));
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
            UserDto.From(user)));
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
        return Result<MeDto>.Ok(new MeDto(user.Id, user.FullName, user.Email, user.ContactPhone ?? user.PhoneNumber,
            user.ContactPhone is null && user.PhoneNumber is not null, user.ProfileComplete, elders));
    }
}

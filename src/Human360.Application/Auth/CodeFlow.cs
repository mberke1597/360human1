using Human360.Application.Abstractions;
using Human360.Application.Common;
using Human360.Domain.Auth;

namespace Human360.Application.Auth;

/// <summary>
/// The rules shared by phone and e-mail code sign-in: 6-digit HMAC code, 5 minutes, 5 attempts, compare-and-swap on the code row,
/// per-identifier limits read from the table, per-IP limits, a cumulative failure cap, and the same answer whether or not an account exists.
/// </summary>
internal static class CodeFlow
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    public static string? ValidateCode(string? code, ValidationErrors errors)
    {
        var digits = code?.Trim();
        if (string.IsNullOrEmpty(digits)) errors.Add("code", AuthMessages.CodeMissing);
        else if (digits.Length != SignInCode.Length || !digits.All(char.IsAsciiDigit)) errors.Add("code", AuthMessages.CodeWrong);
        return digits;
    }

    public static async Task<Result<CodeRequested>> RequestAsync(
        SignInIdentifierKind kind, string identifier, string ipBucket, string clientKey,
        Func<string, string, CancellationToken, Task<bool>> send,
        ISignInCodeRepository codes, AuthCrypto crypto, RequestThrottle throttle, AuthOptions options, TimeProvider clock, CancellationToken ct)
    {
        if (!throttle.TryHit($"{ipBucket}:{clientKey}", options.CodeRequestsPerIpPerHour, Hour, out var ipWait))
            return Result<CodeRequested>.RateLimited(AuthMessages.TooManyRequests, (int)Math.Ceiling(ipWait.TotalSeconds));

        var now = clock.GetUtcNow().UtcDateTime;
        var last = await codes.GetLatestCreatedAtAsync(identifier, ct);
        if (last is { } l && now - l < options.ResendCooldown)
            return Result<CodeRequested>.RateLimited(AuthMessages.TooManyRequests,
                (int)Math.Ceiling((options.ResendCooldown - (now - l)).TotalSeconds));

        // Per-identifier limits come from the table, not from memory: they survive a restart and hold across instances.
        var activity = await codes.GetActivitySinceAsync(identifier, now - Hour, ct);
        if (activity.CodesCreated >= options.CodesPerPhonePerHour || activity.FailedAttempts >= options.FailedVerifiesPerPhonePerHour)
            return Result<CodeRequested>.RateLimited(AuthMessages.TooManyRequests, WaitUntilWindowFrees(activity, now));

        var code = crypto.NewCode();
        if (!await send(identifier, code, ct))
            return Result<CodeRequested>.Unavailable(AuthMessages.SendUnavailable);

        await codes.SupersedeOpenAsync(identifier, now, ct);
        await codes.AddAsync(new SignInCode(kind, identifier, crypto.HashCode(identifier, code), now), ct);
        return Result<CodeRequested>.Ok(new CodeRequested((int)SignInCode.Lifetime.TotalSeconds, (int)options.ResendCooldown.TotalSeconds));
    }

    /// <summary>Null when the code was right (and is now consumed); otherwise the failure to return.</summary>
    public static async Task<Result<SessionTokens>?> CheckAsync(
        string identifier, string digits, string ipBucket, string clientKey,
        ISignInCodeRepository codes, AuthCrypto crypto, RequestThrottle throttle, AuthOptions options, TimeProvider clock, CancellationToken ct)
    {
        if (!throttle.TryHit($"{ipBucket}:{clientKey}", options.VerifyAttemptsPerIpPerHour, Hour, out var wait))
            return Result<SessionTokens>.RateLimited(AuthMessages.TooManyRequests, (int)Math.Ceiling(wait.TotalSeconds));

        var now = clock.GetUtcNow().UtcDateTime;

        // Cumulative cap across codes: asking for a fresh code does not reset the guesses already spent on this identifier.
        var activity = await codes.GetActivitySinceAsync(identifier, now - Hour, ct);
        if (activity.FailedAttempts >= options.FailedVerifiesPerPhonePerHour)
            return Result<SessionTokens>.RateLimited(AuthMessages.TooManyRequests, WaitUntilWindowFrees(activity, now));

        // Every change to the code row is a compare-and-swap (concurrency token). Parallel requests that read the same
        // row cannot both count or both consume: the loser re-reads and decides again.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var open = await codes.GetLatestOpenAsync(identifier, ct);
            if (open is null) return Invalid(AuthMessages.CodeWrong); // same answer as a wrong code: no oracle for "a code was requested"
            if (open.IsExpired(now)) return Invalid(AuthMessages.CodeExpired);
            if (open.IsLocked) return Invalid(AuthMessages.CodeLocked);

            if (!crypto.CodeMatches(identifier, digits, open.CodeHash))
            {
                open.RegisterFailure();
                if (!await codes.SaveAsync(open, ct)) continue;
                return Invalid(open.IsLocked ? AuthMessages.CodeLocked : AuthMessages.CodeWrong);
            }

            open.Consume(now);
            if (!await codes.SaveAsync(open, ct)) continue; // another request consumed or counted first
            return null;
        }
        return Invalid(AuthMessages.CodeWrong); // sustained contention: fail closed
    }

    internal static int WaitUntilWindowFrees(PhoneCodeActivity activity, DateTime now) =>
        activity.OldestCreatedAt is { } oldest ? (int)Math.Ceiling((oldest + Hour - now).TotalSeconds) : (int)Hour.TotalSeconds;

    private static Result<SessionTokens> Invalid(string message) =>
        Result<SessionTokens>.Invalid(new Dictionary<string, string[]> { ["code"] = [message] });
}

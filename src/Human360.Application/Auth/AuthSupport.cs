using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Human360.Application.Abstractions;

namespace Human360.Application.Auth;

/// <summary>Tunable limits of sign-in. Defaults follow the plan (6-digit code, 5 minutes, 5 attempts).</summary>
public sealed record AuthOptions
{
    /// <summary>Secret mixed into the hash of sign-in codes (6 digits are otherwise brute-forceable from a leaked table).</summary>
    public required string CodePepper { get; init; }
    /// <summary>Accepted audiences of Google ID tokens (the WEB client id the app uses as serverClientId). Empty = Google sign-in is not configured (503).</summary>
    public IReadOnlyList<string> GoogleClientIds { get; init; } = [];
    /// <summary>Phone+code sign-in (development only). When false the endpoints answer 404. Read by the API.</summary>
    public bool PhoneSignInEnabled { get; init; } = true;
    public TimeSpan ResendCooldown { get; init; } = TimeSpan.FromSeconds(30);
    public int CodesPerPhonePerHour { get; init; } = 5;

    /// <summary>Failed verifies per phone number per hour, summed over all its codes. Reaching it blocks verify and new codes until the oldest of those codes is an hour old.</summary>
    public int FailedVerifiesPerPhonePerHour { get; init; } = 10;
    public int CodeRequestsPerIpPerHour { get; init; } = 20;
    public int VerifyAttemptsPerIpPerHour { get; init; } = 60;
    /// <summary>How long expired sign-in codes are kept before the cleanup deletes them.</summary>
    public TimeSpan CodeRetention { get; init; } = TimeSpan.FromDays(7);
    /// <summary>How long ended (revoked or expired) sessions are kept before the cleanup deletes them.</summary>
    public TimeSpan SessionRetention { get; init; } = TimeSpan.FromDays(30);
    public TimeSpan AccessLifetime { get; init; } = Human360.Domain.Auth.UserSession.AccessLifetime;
    public TimeSpan RefreshLifetime { get; init; } = Human360.Domain.Auth.UserSession.RefreshLifetime;
}

/// <summary>Hashing and random tokens. Tokens and codes are never stored, only these hashes.</summary>
public sealed class AuthCrypto(AuthOptions options)
{
    public const string TokenPrefix = "h360_";

    /// <summary>A random 6-digit code (uniform, leading zeros kept).</summary>
    public string NewCode() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A random opaque token: 256 bits, base64url.</summary>
    public string NewToken() =>
        TokenPrefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>SHA-256 of a high-entropy token (no salt needed), as hex.</summary>
    public static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Keyed hash of a code, bound to the phone number.</summary>
    public string HashCode(string phoneNumber, string code) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.CodePepper), Encoding.UTF8.GetBytes($"{phoneNumber}:{code}")));

    public bool CodeMatches(string phoneNumber, string code, string storedHash) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(HashCode(phoneNumber, code)), Encoding.ASCII.GetBytes(storedHash));
}

/// <summary>Sliding-window counter per key (phone, IP). In memory, so it is per process: a second instance needs a shared store.</summary>
public sealed class RequestThrottle(TimeProvider clock)
{
    private const int PurgeEveryCalls = 1_000;
    private int _calls;

    /// <summary>Number of keys currently held (tests, diagnostics).</summary>
    public int KeyCount => _hits.Count;
    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _hits = new();

    /// <summary>Counts one hit. Returns false (and counts nothing) when the key already has <paramref name="limit"/> hits in the window.</summary>
    public bool TryHit(string key, int limit, TimeSpan window, out TimeSpan retryAfter)
    {
        var now = clock.GetUtcNow();
        // A periodic sweep (every N calls, whatever the key count) so idle keys do not pile up between sweeps.
        if (Interlocked.Increment(ref _calls) % PurgeEveryCalls == 0) Purge(now, window);

        var queue = _hits.GetOrAdd(key, _ => new Queue<DateTimeOffset>());
        lock (queue)
        {
            while (queue.Count > 0 && now - queue.Peek() >= window) queue.Dequeue();
            if (queue.Count >= limit)
            {
                retryAfter = window - (now - queue.Peek());
                return false;
            }
            queue.Enqueue(now);
            retryAfter = TimeSpan.Zero;
            return true;
        }
    }

    /// <summary>True (with the wait) when the key already has <paramref name="limit"/> hits in the window. Counts nothing.</summary>
    public bool IsFull(string key, int limit, TimeSpan window, out TimeSpan retryAfter)
    {
        retryAfter = TimeSpan.Zero;
        if (!_hits.TryGetValue(key, out var queue)) return false;
        var now = clock.GetUtcNow();
        lock (queue)
        {
            while (queue.Count > 0 && now - queue.Peek() >= window) queue.Dequeue();
            if (queue.Count < limit) return false;
            retryAfter = window - (now - queue.Peek());
            return true;
        }
    }

    /// <summary>Drops keys with no hit inside <paramref name="window"/>. Runs on its own every N calls; public so a test or timer can run it.</summary>
    public void Purge(DateTimeOffset now, TimeSpan window)
    {
        foreach (var (key, queue) in _hits)
        {
            lock (queue)
            {
                while (queue.Count > 0 && now - queue.Peek() >= window) queue.Dequeue();
                if (queue.Count == 0) _hits.TryRemove(new KeyValuePair<string, Queue<DateTimeOffset>>(key, queue));
            }
        }
    }
}

/// <summary>Deletes expired sign-in codes and ended sessions once they are older than the retention period.</summary>
public sealed class PurgeAuthData(ISignInCodeRepository codes, ISessionRepository sessions, AuthOptions options, TimeProvider clock)
{
    public async Task<(int Codes, int Sessions)> ExecuteAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        int removedCodes = 0, removedSessions = 0, n;
        while ((n = await codes.DeleteExpiredAsync(now - options.CodeRetention, ct)) > 0) removedCodes += n;
        while ((n = await sessions.DeleteEndedAsync(now - options.SessionRetention, ct)) > 0) removedSessions += n;
        return (removedCodes, removedSessions);
    }
}

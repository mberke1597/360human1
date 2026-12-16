using System.Net;
using System.Net.Http.Json;
using Human360.Application.Abstractions;
using Human360.Application.Auth;
using Human360.Application.Common;
using Human360.Domain.Auth;
using Human360.Infrastructure;
using Human360.Infrastructure.Persistence;
using Human360.UnitTests.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Human360.UnitTests.Auth;

/// <summary>Releases everybody once <c>count</c> callers have arrived: forces parallel requests to read the same row before any saves.</summary>
internal sealed class Rendezvous(int count)
{
    private readonly TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _arrived;

    public Task ArriveAsync()
    {
        if (Interlocked.Increment(ref _arrived) >= count) _open.TrySetResult();
        return _open.Task;
    }
}

internal sealed class GatedCodes(ISignInCodeRepository inner, Rendezvous gate) : ISignInCodeRepository
{
    public Task AddAsync(SignInCode code, CancellationToken ct = default) => inner.AddAsync(code, ct);
    public async Task<SignInCode?> GetLatestOpenAsync(string phoneNumber, CancellationToken ct = default)
    {
        var c = await inner.GetLatestOpenAsync(phoneNumber, ct);
        await gate.ArriveAsync();
        return c;
    }
    public Task<DateTime?> GetLatestCreatedAtAsync(string phoneNumber, CancellationToken ct = default) => inner.GetLatestCreatedAtAsync(phoneNumber, ct);
    public Task SupersedeOpenAsync(string phoneNumber, DateTime nowUtc, CancellationToken ct = default) => inner.SupersedeOpenAsync(phoneNumber, nowUtc, ct);
    public Task<bool> SaveAsync(SignInCode code, CancellationToken ct = default) => inner.SaveAsync(code, ct);
    public Task<PhoneCodeActivity> GetActivitySinceAsync(string phoneNumber, DateTime sinceUtc, CancellationToken ct = default) => inner.GetActivitySinceAsync(phoneNumber, sinceUtc, ct);
    public Task<int> DeleteExpiredAsync(DateTime olderThanUtc, CancellationToken ct = default) => inner.DeleteExpiredAsync(olderThanUtc, ct);
}

internal sealed class GatedSessions(ISessionRepository inner, Rendezvous gate) : ISessionRepository
{
    public Task AddAsync(UserSession session, CancellationToken ct = default) => inner.AddAsync(session, ct);
    public Task<UserSession?> GetByAccessHashAsync(string h, CancellationToken ct = default) => inner.GetByAccessHashAsync(h, ct);
    public async Task<UserSession?> GetByRefreshHashAsync(string h, CancellationToken ct = default)
    {
        var s = await inner.GetByRefreshHashAsync(h, ct);
        await gate.ArriveAsync();
        return s;
    }
    public Task<UserSession?> GetByIdAsync(Guid id, CancellationToken ct = default) => inner.GetByIdAsync(id, ct);
    public Task<bool> SaveAsync(UserSession session, CancellationToken ct = default) => inner.SaveAsync(session, ct);
    public Task<int> DeleteEndedAsync(DateTime olderThanUtc, CancellationToken ct = default) => inner.DeleteEndedAsync(olderThanUtc, ct);
}

/// <summary>One InMemory store, many contexts: each parallel request gets its own context, as in the API (one per HTTP request).</summary>
internal sealed class SharedStore
{
    private readonly DbContextOptions<Human360DbContext> _options =
        new DbContextOptionsBuilder<Human360DbContext>().UseInMemoryDatabase($"shared-{Guid.NewGuid():N}").Options;

    public MutableClock Clock { get; } = new(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));
    public RecordingSender Sender { get; } = new();
    public AuthOptions Options { get; init; } = new() { CodePepper = "pepper", ResendCooldown = TimeSpan.Zero, CodesPerPhonePerHour = 50 };
    public AuthCrypto Crypto => new(Options);

    public Human360DbContext NewContext() => new(_options);

    public RequestSignInCode Request(Human360DbContext db) =>
        new(new SignInCodeRepository(db), Sender, Crypto, new RequestThrottle(Clock), Options, Clock);

    public VerifySignInCode Verify(Human360DbContext db, Rendezvous? gate = null) =>
        new(gate is null ? new SignInCodeRepository(db) : new GatedCodes(new SignInCodeRepository(db), gate),
            new UserRepository(db), new SessionRepository(db), Crypto, new RequestThrottle(Clock), Options, Clock);

    public RefreshSession Refresh(Human360DbContext db, Rendezvous? gate = null) =>
        new(gate is null ? new SessionRepository(db) : new GatedSessions(new SessionRepository(db), gate),
            new UserRepository(db), Crypto, Options, Clock);

    public async Task<SessionTokens> SignInAsync(string ip = "1.1.1.1")
    {
        using var db = NewContext();
        Assert.Equal(ResultStatus.Ok, (await Request(db).ExecuteAsync(PhoneNumber.Demo, ip)).Status);
        var verified = await Verify(db).ExecuteAsync(PhoneNumber.Demo, Sender.Last[PhoneNumber.Demo], ip);
        Assert.Equal(ResultStatus.Ok, verified.Status);
        return verified.Value!;
    }

    public static string Wrong(string right) => right == "000000" ? "111111" : "000000";
}

public class ParallelVerifyTests
{
    [Fact]
    public async Task Parallel_wrong_guesses_are_all_counted()
    {
        var store = new SharedStore();
        using (var db = store.NewContext()) await store.Request(db).ExecuteAsync(PhoneNumber.Demo, "ip");
        var wrong = SharedStore.Wrong(store.Sender.Last[PhoneNumber.Demo]);

        // Both requests read the row with 0 failures before either saves: the old code saved 1 failure for 2 guesses.
        var gate = new Rendezvous(2);
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(async i =>
        {
            using var db = store.NewContext();
            return await store.Verify(db, gate).ExecuteAsync(PhoneNumber.Demo, wrong, $"ip{i}");
        }));

        Assert.All(results, r => Assert.Equal(ResultStatus.Invalid, r.Status));
        using var check = store.NewContext();
        Assert.Equal(2, (await check.SignInCodes.SingleAsync()).FailedAttempts);
    }

    [Fact]
    public async Task Parallel_guesses_at_the_limit_cannot_exceed_five_or_sign_in_after_the_lock()
    {
        var store = new SharedStore();
        using (var db = store.NewContext()) await store.Request(db).ExecuteAsync(PhoneNumber.Demo, "ip");
        var right = store.Sender.Last[PhoneNumber.Demo];
        var wrong = SharedStore.Wrong(right);

        using (var db = store.NewContext())
            for (var i = 0; i < 4; i++) await store.Verify(db).ExecuteAsync(PhoneNumber.Demo, wrong, "ipx");

        // Two wrong guesses race from 4 failures: the 5th locks the code, the 6th must not be counted past the limit.
        var gate = new Rendezvous(2);
        await Task.WhenAll(Enumerable.Range(0, 2).Select(async i =>
        {
            using var db = store.NewContext();
            return await store.Verify(db, gate).ExecuteAsync(PhoneNumber.Demo, wrong, $"ip{i}");
        }));

        using var check = store.NewContext();
        Assert.Equal(SignInCode.MaxAttempts, (await check.SignInCodes.SingleAsync()).FailedAttempts);
        using var db2 = store.NewContext();
        var late = await store.Verify(db2).ExecuteAsync(PhoneNumber.Demo, right, "ip9");
        Assert.Equal(ResultStatus.Invalid, late.Status);
        Assert.Equal(0, await check.Sessions.CountAsync());
    }

    [Fact]
    public async Task Two_parallel_correct_submissions_create_one_session()
    {
        var store = new SharedStore();
        using (var db = store.NewContext()) await store.Request(db).ExecuteAsync(PhoneNumber.Demo, "ip");
        var right = store.Sender.Last[PhoneNumber.Demo];

        var gate = new Rendezvous(2);
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(async i =>
        {
            using var db = store.NewContext();
            return await store.Verify(db, gate).ExecuteAsync(PhoneNumber.Demo, right, $"ip{i}");
        }));

        Assert.Single(results, r => r.IsOk);
        Assert.Single(results, r => !r.IsOk);
        using var check = store.NewContext();
        Assert.Equal(1, await check.Sessions.CountAsync());
    }

    [Fact]
    public async Task Repository_save_reports_a_lost_race_instead_of_overwriting()
    {
        var store = new SharedStore();
        using (var db = store.NewContext()) await store.Request(db).ExecuteAsync(PhoneNumber.Demo, "ip");
        using var a = store.NewContext();
        using var b = store.NewContext();
        var ra = new SignInCodeRepository(a);
        var rb = new SignInCodeRepository(b);
        var ca = (await ra.GetLatestOpenAsync(PhoneNumber.Demo))!;
        var cb = (await rb.GetLatestOpenAsync(PhoneNumber.Demo))!;
        ca.RegisterFailure();
        cb.RegisterFailure();

        Assert.True(await ra.SaveAsync(ca));
        Assert.False(await rb.SaveAsync(cb));
    }

    [Fact]
    public async Task Verify_without_any_code_gives_the_same_message_as_a_wrong_code()
    {
        var store = new SharedStore();
        using var db = store.NewContext();
        var none = await store.Verify(db).ExecuteAsync(PhoneNumber.Demo, "123456", "ip");
        await store.Request(db).ExecuteAsync("0532 000 00 01", "ip");
        var wrong = await store.Verify(db).ExecuteAsync("0532 000 00 01", SharedStore.Wrong(store.Sender.Last["+905320000001"]), "ip");

        Assert.Equal(wrong.Errors["code"], none.Errors["code"]);
    }
}

public class CumulativePhoneLimitTests
{
    private static async Task BurnCodeAsync(SharedStore store, string ip)
    {
        using var db = store.NewContext();
        await store.Request(db).ExecuteAsync(PhoneNumber.Demo, ip);
        var wrong = SharedStore.Wrong(store.Sender.Last[PhoneNumber.Demo]);
        for (var i = 0; i < SignInCode.MaxAttempts; i++) await store.Verify(db).ExecuteAsync(PhoneNumber.Demo, wrong, ip);
    }

    [Fact]
    public async Task Ten_failures_across_two_codes_block_verify_and_new_codes_for_an_hour()
    {
        var store = new SharedStore();
        await BurnCodeAsync(store, "a");
        await BurnCodeAsync(store, "b"); // a fresh code does not reset the count

        using var db = store.NewContext();
        var request = await store.Request(db).ExecuteAsync(PhoneNumber.Demo, "c");
        Assert.Equal(ResultStatus.RateLimited, request.Status);
        Assert.InRange(request.RetryAfterSeconds!.Value, 1, 3600);
        var right = store.Sender.Last[PhoneNumber.Demo];
        Assert.Equal(ResultStatus.RateLimited, (await store.Verify(db).ExecuteAsync(PhoneNumber.Demo, right, "c")).Status);

        store.Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
        Assert.Equal(ResultStatus.Ok, (await store.Request(db).ExecuteAsync(PhoneNumber.Demo, "c")).Status);
    }

    [Fact]
    public async Task The_cap_is_read_from_the_table_so_a_restart_does_not_reset_it()
    {
        var store = new SharedStore();
        await BurnCodeAsync(store, "a");
        await BurnCodeAsync(store, "b");

        // New context, new in-memory throttle: what a restarted process has.
        using var fresh = store.NewContext();
        Assert.Equal(ResultStatus.RateLimited, (await store.Request(fresh).ExecuteAsync(PhoneNumber.Demo, "z")).Status);
    }

    [Fact]
    public async Task Per_phone_code_request_limit_is_counted_from_the_table()
    {
        var store = new SharedStore { Options = new AuthOptions { CodePepper = "p", ResendCooldown = TimeSpan.Zero, CodesPerPhonePerHour = 2 } };
        for (var i = 0; i < 2; i++)
        {
            using var db = store.NewContext(); // a new throttle every time: only the table can remember
            Assert.Equal(ResultStatus.Ok, (await store.Request(db).ExecuteAsync(PhoneNumber.Demo, $"ip{i}")).Status);
        }
        using var last = store.NewContext();
        Assert.Equal(ResultStatus.RateLimited, (await store.Request(last).ExecuteAsync(PhoneNumber.Demo, "ip9")).Status);
    }

    [Fact]
    public async Task A_single_locked_code_alone_does_not_trip_the_cap()
    {
        var store = new SharedStore();
        await BurnCodeAsync(store, "a");
        using var db = store.NewContext();
        Assert.Equal(ResultStatus.Ok, (await store.Request(db).ExecuteAsync(PhoneNumber.Demo, "a")).Status);
    }
}

public class RefreshRaceAndGraceTests
{
    [Fact]
    public async Task Two_parallel_refreshes_cannot_both_succeed_and_the_session_survives()
    {
        var store = new SharedStore();
        var first = await store.SignInAsync();

        var gate = new Rendezvous(2);
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            using var db = store.NewContext();
            return await store.Refresh(db, gate).ExecuteAsync(first.RefreshToken);
        }));

        var winner = Assert.Single(results, r => r.IsOk);
        Assert.Single(results, r => r.Status == ResultStatus.Unauthorized);
        using var check = store.NewContext();
        var session = await check.Sessions.SingleAsync();
        Assert.False(session.IsRevoked); // a lost race is not theft
        Assert.Equal(AuthCrypto.HashToken(winner.Value!.RefreshToken), session.RefreshTokenHash);
        Assert.NotNull(await new ValidateAccessToken(new SessionRepository(check), store.Clock).ExecuteAsync(winner.Value.AccessToken));
    }

    [Fact]
    public async Task Old_refresh_token_within_the_grace_window_is_401_and_keeps_the_session()
    {
        var store = new SharedStore();
        var first = await store.SignInAsync();
        using var db = store.NewContext();
        var second = (await store.Refresh(db).ExecuteAsync(first.RefreshToken)).Value!;

        store.Clock.Advance(TimeSpan.FromSeconds(29));
        using var db2 = store.NewContext();
        Assert.Equal(ResultStatus.Unauthorized, (await store.Refresh(db2).ExecuteAsync(first.RefreshToken)).Status);

        using var db3 = store.NewContext();
        Assert.False((await db3.Sessions.SingleAsync()).IsRevoked);
        Assert.Equal(ResultStatus.Ok, (await store.Refresh(db3).ExecuteAsync(second.RefreshToken)).Status);
    }

    [Fact]
    public async Task Old_refresh_token_after_the_grace_window_revokes_the_session()
    {
        var store = new SharedStore();
        var first = await store.SignInAsync();
        using var db = store.NewContext();
        var second = (await store.Refresh(db).ExecuteAsync(first.RefreshToken)).Value!;

        store.Clock.Advance(TimeSpan.FromSeconds(30));
        using var db2 = store.NewContext();
        Assert.Equal(ResultStatus.Unauthorized, (await store.Refresh(db2).ExecuteAsync(first.RefreshToken)).Status);

        using var db3 = store.NewContext();
        Assert.True((await db3.Sessions.SingleAsync()).IsRevoked);
        Assert.Equal(ResultStatus.Unauthorized, (await store.Refresh(db3).ExecuteAsync(second.RefreshToken)).Status);
    }

    [Fact]
    public async Task Session_ends_at_the_absolute_cap_even_when_refreshed_often()
    {
        var store = new SharedStore();
        var tokens = await store.SignInAsync();
        var signedIn = store.Clock.GetUtcNow().UtcDateTime;

        for (var day = 25; day <= 100; day += 25)
        {
            store.Clock.Advance(TimeSpan.FromDays(25));
            using var db = store.NewContext();
            tokens = (await store.Refresh(db).ExecuteAsync(tokens.RefreshToken)).Value!;
            Assert.True(tokens.RefreshExpiresAt <= signedIn + UserSession.AbsoluteLifetime);
        }
        store.Clock.Advance(TimeSpan.FromDays(19)); // day 119: still inside the cap
        using (var db = store.NewContext())
            tokens = (await store.Refresh(db).ExecuteAsync(tokens.RefreshToken)).Value!;
        Assert.Equal(signedIn + UserSession.AbsoluteLifetime, tokens.RefreshExpiresAt); // clamped

        store.Clock.Advance(TimeSpan.FromDays(2)); // day 121
        using var late = store.NewContext();
        Assert.Equal(ResultStatus.Unauthorized, (await store.Refresh(late).ExecuteAsync(tokens.RefreshToken)).Status);
        Assert.Null(await new ValidateAccessToken(new SessionRepository(late), store.Clock).ExecuteAsync(tokens.AccessToken));
    }

    [Fact]
    public async Task Refresh_token_is_rejected_after_30_days_without_use()
    {
        var store = new SharedStore();
        var tokens = await store.SignInAsync();
        store.Clock.Advance(TimeSpan.FromDays(30) - TimeSpan.FromSeconds(1));
        using (var db = store.NewContext())
            Assert.Equal(ResultStatus.Ok, (await store.Refresh(db).ExecuteAsync(tokens.RefreshToken)).Status);

        var again = await store.SignInAsync("2.2.2.2");
        store.Clock.Advance(TimeSpan.FromDays(30));
        using var late = store.NewContext();
        Assert.Equal(ResultStatus.Unauthorized, (await store.Refresh(late).ExecuteAsync(again.RefreshToken)).Status);
    }
}

public class SingleUseAndExpiryTests
{
    [Fact]
    public async Task A_superseded_code_is_rejected_after_a_second_code_is_requested()
    {
        var store = new SharedStore();
        using var db = store.NewContext();
        string first, second;
        do
        {
            await store.Request(db).ExecuteAsync(PhoneNumber.Demo, "ip");
            first = store.Sender.Last[PhoneNumber.Demo];
            await store.Request(db).ExecuteAsync(PhoneNumber.Demo, "ip");
            second = store.Sender.Last[PhoneNumber.Demo];
        } while (first == second); // 1 in a million

        Assert.Equal(ResultStatus.Invalid, (await store.Verify(db).ExecuteAsync(PhoneNumber.Demo, first, "ip")).Status);
        Assert.Equal(ResultStatus.Ok, (await store.Verify(db).ExecuteAsync(PhoneNumber.Demo, second, "ip")).Status);
    }

    [Fact]
    public async Task The_same_correct_code_twice_signs_in_once()
    {
        var store = new SharedStore();
        using var db = store.NewContext();
        await store.Request(db).ExecuteAsync(PhoneNumber.Demo, "ip");
        var code = store.Sender.Last[PhoneNumber.Demo];

        Assert.Equal(ResultStatus.Ok, (await store.Verify(db).ExecuteAsync(PhoneNumber.Demo, code, "ip")).Status);
        Assert.Equal(ResultStatus.Invalid, (await store.Verify(db).ExecuteAsync(PhoneNumber.Demo, code, "ip")).Status);
        Assert.Equal(1, await db.Sessions.CountAsync());
    }

    [Fact]
    public async Task Code_is_rejected_after_300_seconds()
    {
        var store = new SharedStore();
        using var db = store.NewContext();
        await store.Request(db).ExecuteAsync(PhoneNumber.Demo, "ip");
        var code = store.Sender.Last[PhoneNumber.Demo];
        store.Clock.Advance(TimeSpan.FromSeconds(300));

        var r = await store.Verify(db).ExecuteAsync(PhoneNumber.Demo, code, "ip");
        Assert.Equal(AuthMessages.CodeExpired, r.Errors["code"][0]);
    }
}

public class RetentionTests
{
    [Fact]
    public async Task Cleanup_deletes_old_expired_codes_and_ended_sessions_and_keeps_the_rest()
    {
        var store = new SharedStore();
        var old = await store.SignInAsync();
        using (var db = store.NewContext())
        {
            var s = await db.Sessions.SingleAsync();
            s.Revoke(store.Clock.GetUtcNow().UtcDateTime);
            await db.SaveChangesAsync();
        }
        store.Clock.Advance(TimeSpan.FromDays(40));
        var live = await store.SignInAsync("9.9.9.9");

        using var run = store.NewContext();
        var purge = new PurgeAuthData(new SignInCodeRepository(run), new SessionRepository(run), store.Options, store.Clock);
        var (codes, sessions) = await purge.ExecuteAsync();

        Assert.Equal(1, codes);
        Assert.Equal(1, sessions);
        Assert.Equal(1, await run.SignInCodes.CountAsync());
        var left = await run.Sessions.SingleAsync();
        Assert.Equal(AuthCrypto.HashToken(live.RefreshToken), left.RefreshTokenHash);
        Assert.NotEqual(AuthCrypto.HashToken(old.RefreshToken), left.RefreshTokenHash);
    }

    [Fact]
    public async Task Cleanup_keeps_everything_inside_the_retention_period()
    {
        var store = new SharedStore();
        await store.SignInAsync();
        store.Clock.Advance(TimeSpan.FromDays(6));
        using var run = store.NewContext();
        var (codes, sessions) = await new PurgeAuthData(new SignInCodeRepository(run), new SessionRepository(run), store.Options, store.Clock).ExecuteAsync();
        Assert.Equal((0, 0), (codes, sessions));
    }
}

public class DomainConcurrencyTests
{
    private static readonly DateTime Now = new(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Every_change_bumps_the_code_version()
    {
        var c = new SignInCode(PhoneNumber.Demo, "h", Now);
        var v0 = c.Version;
        c.RegisterFailure();
        c.Consume(Now);
        Assert.Equal(v0 + 2, c.Version);
    }

    [Fact]
    public void Rotation_records_time_and_grace_lasts_30_seconds()
    {
        var s = new UserSession(1, "a1", "r1", Now);
        Assert.False(s.IsInRotationGrace(Now));
        s.Rotate("a2", "r2", Now.AddMinutes(1));
        Assert.True(s.IsInRotationGrace(Now.AddMinutes(1).AddSeconds(29)));
        Assert.False(s.IsInRotationGrace(Now.AddMinutes(1).AddSeconds(30)));
    }

    [Fact]
    public void Rotation_never_extends_past_the_absolute_cap()
    {
        var s = new UserSession(1, "a1", "r1", Now);
        s.Rotate("a2", "r2", Now.AddDays(119));
        Assert.Equal(Now.AddDays(120), s.RefreshExpiresAt);
        Assert.Equal(Now.AddDays(119).AddMinutes(15), s.AccessExpiresAt);
        Assert.False(s.RefreshIsValid(Now.AddDays(120)));
    }

    [Fact]
    public void Revoking_twice_bumps_the_version_once()
    {
        var s = new UserSession(1, "a1", "r1", Now);
        var v = s.Version;
        s.Revoke(Now);
        s.Revoke(Now.AddSeconds(5));
        Assert.Equal(v + 1, s.Version);
    }
}

public class ThrottleHousekeepingTests
{
    [Fact]
    public void Idle_keys_are_swept_every_thousand_calls_whatever_the_key_count()
    {
        var clock = new MutableClock(DateTimeOffset.UnixEpoch);
        var t = new RequestThrottle(clock);
        for (var i = 0; i < 500; i++) t.TryHit($"old{i}", 5, TimeSpan.FromMinutes(1), out _);
        clock.Advance(TimeSpan.FromMinutes(2));
        for (var i = 0; i < 500; i++) t.TryHit("busy", 100_000, TimeSpan.FromMinutes(1), out _); // the 1000th call sweeps

        Assert.Equal(1, t.KeyCount);
    }
}

public class StartupConfigurationTests
{
    private static IConfiguration Config(params (string, string)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(v => v.Item1, v => (string?)v.Item2)).Build();

    private const string GoodPepper = "0123456789abcdef0123456789abcdef"; // 32 bytes

    [Fact]
    public void Production_with_code_logging_needs_the_explicit_opt_in()
    {
        var e = Assert.Throws<InvalidOperationException>(() =>
            Human360.Infrastructure.DependencyInjection.CreateAuthOptions(Config(("Auth:LogCodes", "true"), ("Auth:CodePepper", GoodPepper)), isDevelopment: false));
        Assert.Contains("AllowLogCodesInProduction", e.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("too-short")]
    public void Production_with_codes_enabled_needs_a_pepper_of_32_bytes(string? pepper)
    {
        var settings = new List<(string, string)> { ("Auth:LogCodes", "true"), ("Auth:AllowLogCodesInProduction", "true") };
        if (pepper is not null) settings.Add(("Auth:CodePepper", pepper));
        Assert.Throws<InvalidOperationException>(() =>
            Human360.Infrastructure.DependencyInjection.CreateAuthOptions(Config([.. settings]), isDevelopment: false));
    }

    [Fact]
    public void Production_with_opt_in_and_a_long_pepper_starts()
    {
        var o = Human360.Infrastructure.DependencyInjection.CreateAuthOptions(
            Config(("Auth:LogCodes", "true"), ("Auth:AllowLogCodesInProduction", "true"), ("Auth:CodePepper", GoodPepper)), isDevelopment: false);
        Assert.Equal(GoodPepper, o.CodePepper);
    }

    [Fact]
    public void Production_with_codes_off_starts_without_a_pepper()
    {
        var o = Human360.Infrastructure.DependencyInjection.CreateAuthOptions(Config(), isDevelopment: false);
        Assert.False(string.IsNullOrWhiteSpace(o.CodePepper));
    }

    [Fact]
    public void Development_needs_nothing()
    {
        var o = Human360.Infrastructure.DependencyInjection.CreateAuthOptions(Config(), isDevelopment: true);
        Assert.False(string.IsNullOrWhiteSpace(o.CodePepper));
    }

    [Fact]
    public async Task The_logged_code_line_masks_the_phone_to_its_last_two_digits()
    {
        var sink = new List<string>();
        await new LoggingCodeSender(new TestLogger<LoggingCodeSender>(sink)).SendAsync("+905551234567", "424242");

        var line = Assert.Single(sink);
        Assert.DoesNotContain("905551234567", line);
        Assert.Contains("67", line);
        Assert.Contains("424242", line);
        Assert.Equal("***********67", LoggingCodeSender.MaskPhone("+905551234567"));
    }

    [Fact]
    public void Production_app_refuses_to_start_with_LogCodes_and_no_opt_in()
    {
        using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            foreach (var (k, v) in BaseSettings().Append(("Auth:LogCodes", "true")).Append(("Auth:CodePepper", GoodPepper))) b.UseSetting(k, v);
        });
        Assert.ThrowsAny<Exception>(() => f.CreateClient());
    }

    [Fact]
    public async Task Production_without_LogCodes_returns_503_and_never_logs_a_code()
    {
        var logs = new List<string>();
        using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            foreach (var (k, v) in BaseSettings()) b.UseSetting(k, v);
            b.ConfigureTestServices(s => s.AddLogging(l => l.AddProvider(new ListLoggerProvider(logs))));
        });
        using var client = f.CreateClient();
        var r = await client.PostAsJsonAsync("/api/auth/request-code", new { phone = AuthTestSupport.DemoPhone });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        Assert.DoesNotContain(logs, l => l.Contains("Sign-in code for") || System.Text.RegularExpressions.Regex.IsMatch(l, @"\b\d{6}\b"));
    }

    private static IEnumerable<(string, string)> BaseSettings() =>
    [
        ("ConnectionStrings:Human360", "Host=localhost;Database=human360_test;Username=test"),
        ("Auth:PhoneSignIn:Enabled", "true"),
        ("ConnectionStrings:Human360Password", ""),
        ("Database:AllowInMemory", "true"),
        ("Database:StartupTimeoutSeconds", "0"),
        ("Database:StartupRetryDelaySeconds", "0"),
        ("Security:RequireHttps", "false"),
    ];
}

public sealed class TestLogger<T>(List<string> sink) : ILogger<T>
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        sink.Add(formatter(state, exception));
}

public sealed class ElderWriteAuthorizationTests
{
    [Fact]
    public async Task Posting_to_another_elders_measurements_is_403_with_a_token_and_401_without()
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient(); // the demo user owns elder 1 only

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/elders/2/measurements", TestApi.Json(TestApi.ValidPulse))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/elders/999/measurements", TestApi.Json(TestApi.ValidPulse))).StatusCode);

        using var anonymous = f.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync("/api/elders/2/measurements", TestApi.Json(TestApi.ValidPulse))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync(TestApi.Url, TestApi.Json(TestApi.ValidPulse))).StatusCode);
    }

    [Fact]
    public async Task After_five_wrong_codes_the_right_one_does_not_sign_in_and_the_body_says_so()
    {
        using var f = TestApi.Create();
        using var client = f.CreateClient();
        await client.PostAsJsonAsync("/api/auth/request-code", new { phone = AuthTestSupport.DemoPhone });
        var right = f.Sender().LastCode(PhoneNumber.Demo);
        var wrong = SharedStore.Wrong(right);
        for (var i = 0; i < 5; i++) await client.PostAsJsonAsync("/api/auth/verify-code", new { phone = AuthTestSupport.DemoPhone, code = wrong });

        var late = await client.PostAsJsonAsync("/api/auth/verify-code", new { phone = AuthTestSupport.DemoPhone, code = right });
        var text = await late.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.BadRequest, late.StatusCode);
        Assert.Contains(AuthMessages.CodeLocked, text);
        Assert.DoesNotContain("accessToken", text);
    }
}

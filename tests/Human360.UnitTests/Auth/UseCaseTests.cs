using Human360.Application.Abstractions;
using Human360.Application.Auth;
using Human360.Application.Common;
using Human360.Domain.Auth;
using Human360.Domain.Elders;
using Human360.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Human360.UnitTests.Auth;

internal sealed class MutableClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

internal sealed class RecordingSender : ICodeSender
{
    public Dictionary<string, string> Last { get; } = [];
    public bool Available { get; set; } = true;

    public Task<bool> SendAsync(string phoneNumber, string code, CancellationToken ct = default)
    {
        if (!Available) return Task.FromResult(false);
        Last[phoneNumber] = code;
        return Task.FromResult(true);
    }
}

internal sealed class RecordingEmailSender : IEmailCodeSender
{
    public Dictionary<string, string> Last { get; } = [];
    public bool Available { get; set; } = true;
    public bool Configured { get; set; } = true;
    public int Count { get; private set; }
    public bool IsConfigured => Configured;

    public Task<bool> SendAsync(string email, string code, CancellationToken ct = default)
    {
        if (!Available) return Task.FromResult(false);
        Last[email] = code;
        Count++;
        return Task.FromResult(true);
    }
}

/// <summary>The sign-in use cases on the real repositories over the EF InMemory provider, with a controllable clock.</summary>
internal sealed class AuthHarness : IDisposable
{
    public const string Phone = PhoneNumber.Demo;
    public MutableClock Clock { get; } = new(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));
    public RecordingSender Sender { get; } = new();
    public RecordingEmailSender EmailSender { get; } = new();
    public AuthOptions Options { get; }
    public Human360DbContext Db { get; }
    private readonly RequestThrottle _throttle;
    private readonly AuthCrypto _crypto;

    public AuthHarness(Func<AuthOptions, AuthOptions>? configure = null)
    {
        var baseOptions = new AuthOptions { CodePepper = "test-pepper", ResendCooldown = TimeSpan.Zero };
        Options = configure?.Invoke(baseOptions) ?? baseOptions;
        Db = new Human360DbContext(new DbContextOptionsBuilder<Human360DbContext>()
            .UseInMemoryDatabase($"auth-{Guid.NewGuid():N}").Options);
        _crypto = new AuthCrypto(Options);
        _throttle = new RequestThrottle(Clock);
    }

    public RequestSignInCode Request => new(new SignInCodeRepository(Db), Sender, _crypto, _throttle, Options, Clock);
    public VerifySignInCode Verify => new(new SignInCodeRepository(Db), new UserRepository(Db), new SessionRepository(Db), _crypto, _throttle, Options, Clock);
    public RequestEmailSignInCode EmailRequest => new(new SignInCodeRepository(Db), EmailSender, _crypto, _throttle, Options, Clock);
    public VerifyEmailSignInCode EmailVerify => new(new SignInCodeRepository(Db), new UserRepository(Db), new SessionRepository(Db), _crypto, _throttle, Options, Clock);
    public UpdateProfile Profile => new(new UserRepository(Db));
    public SignInWithGoogle Google(IGoogleTokenVerifier verifier) =>
        new(verifier, new UserRepository(Db), new SessionRepository(Db), _crypto, _throttle, Options, Clock);
    public RefreshSession Refresh => new(new SessionRepository(Db), new UserRepository(Db), _crypto, Options, Clock);
    public ValidateAccessToken Validate => new(new SessionRepository(Db), Clock);
    public SignOutSession SignOut => new(new SessionRepository(Db), Clock);
    public GetMe Me => new(new UserRepository(Db), new ElderAccessRepository(Db));

    public async Task<SessionTokens> SignInAsync(string phone = Phone, string ip = "1.1.1.1")
    {
        var requested = await Request.ExecuteAsync(phone, ip);
        Assert.Equal(ResultStatus.Ok, requested.Status);
        var verified = await Verify.ExecuteAsync(phone, Sender.Last[PhoneNumber.Normalise(phone)!], ip);
        Assert.Equal(ResultStatus.Ok, verified.Status);
        return verified.Value!;
    }

    public void Dispose() => Db.Dispose();
}

public class RequestCodeTests
{
    [Fact]
    public async Task Sends_a_six_digit_code_and_reports_expiry()
    {
        using var h = new AuthHarness();
        var result = await h.Request.ExecuteAsync("0555 000 00 00", "ip");

        Assert.Equal(ResultStatus.Ok, result.Status);
        Assert.Equal(300, result.Value!.ExpiresInSeconds);
        Assert.Matches(@"^\d{6}$", h.Sender.Last[PhoneNumber.Demo]);
    }

    [Fact]
    public async Task Code_is_stored_hashed_not_in_clear()
    {
        using var h = new AuthHarness();
        await h.Request.ExecuteAsync(AuthHarness.Phone, "ip");

        var stored = await h.Db.SignInCodes.SingleAsync();
        var code = h.Sender.Last[PhoneNumber.Demo];
        Assert.DoesNotContain(code, stored.CodeHash);
        Assert.Equal(64, stored.CodeHash.Length);
        Assert.Equal(stored.CreatedAt.AddMinutes(5), stored.ExpiresAt);
    }

    [Fact]
    public async Task Hash_depends_on_the_pepper()
    {
        using var a = new AuthHarness();
        using var b = new AuthHarness(o => o with { CodePepper = "another" });
        Assert.NotEqual(new AuthCrypto(a.Options).HashCode(AuthHarness.Phone, "123456"), new AuthCrypto(b.Options).HashCode(AuthHarness.Phone, "123456"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("0212 555 00 00")]
    public async Task Invalid_phone_is_a_validation_error_and_sends_nothing(string? phone)
    {
        using var h = new AuthHarness();
        var result = await h.Request.ExecuteAsync(phone, "ip");

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.True(result.Errors.ContainsKey("phone"));
        Assert.Empty(h.Sender.Last);
    }

    [Fact]
    public async Task A_new_code_supersedes_the_old_one()
    {
        using var h = new AuthHarness();
        await h.Request.ExecuteAsync(AuthHarness.Phone, "ip");
        var first = h.Sender.Last[PhoneNumber.Demo];
        h.Clock.Advance(TimeSpan.FromMinutes(1));
        await h.Request.ExecuteAsync(AuthHarness.Phone, "ip");
        var second = h.Sender.Last[PhoneNumber.Demo];

        if (first != second)
        {
            var old = await h.Verify.ExecuteAsync(AuthHarness.Phone, first, "ip");
            Assert.Equal(ResultStatus.Invalid, old.Status);
        }
        Assert.Equal(ResultStatus.Ok, (await h.Verify.ExecuteAsync(AuthHarness.Phone, second, "ip")).Status);
    }

    [Fact]
    public async Task Resend_cooldown_blocks_a_second_request_and_reports_wait()
    {
        using var h = new AuthHarness(o => o with { ResendCooldown = TimeSpan.FromSeconds(30) });
        Assert.Equal(ResultStatus.Ok, (await h.Request.ExecuteAsync(AuthHarness.Phone, "ip")).Status);

        h.Clock.Advance(TimeSpan.FromSeconds(10));
        var blocked = await h.Request.ExecuteAsync(AuthHarness.Phone, "ip");
        Assert.Equal(ResultStatus.RateLimited, blocked.Status);
        Assert.Equal(20, blocked.RetryAfterSeconds);

        h.Clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal(ResultStatus.Ok, (await h.Request.ExecuteAsync(AuthHarness.Phone, "ip")).Status);
    }

    [Fact]
    public async Task Per_phone_limit_is_enforced_per_hour_and_resets()
    {
        using var h = new AuthHarness(o => o with { CodesPerPhonePerHour = 3 });
        for (var i = 0; i < 3; i++) Assert.Equal(ResultStatus.Ok, (await h.Request.ExecuteAsync(AuthHarness.Phone, $"ip{i}")).Status);
        Assert.Equal(ResultStatus.RateLimited, (await h.Request.ExecuteAsync(AuthHarness.Phone, "ip9")).Status);

        // Another number is not affected.
        Assert.Equal(ResultStatus.Ok, (await h.Request.ExecuteAsync("0532 123 45 67", "ip9")).Status);

        h.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(ResultStatus.Ok, (await h.Request.ExecuteAsync(AuthHarness.Phone, "ip9")).Status);
    }

    [Fact]
    public async Task Per_ip_limit_is_enforced_across_phone_numbers()
    {
        using var h = new AuthHarness(o => o with { CodeRequestsPerIpPerHour = 2 });
        Assert.Equal(ResultStatus.Ok, (await h.Request.ExecuteAsync("0532 000 00 01", "same")).Status);
        Assert.Equal(ResultStatus.Ok, (await h.Request.ExecuteAsync("0532 000 00 02", "same")).Status);
        var blocked = await h.Request.ExecuteAsync("0532 000 00 03", "same");
        Assert.Equal(ResultStatus.RateLimited, blocked.Status);
        Assert.True(blocked.RetryAfterSeconds > 0);
        Assert.Equal(ResultStatus.Ok, (await h.Request.ExecuteAsync("0532 000 00 03", "other")).Status);
    }

    [Fact]
    public async Task No_sender_means_unavailable_and_no_code_is_stored()
    {
        using var h = new AuthHarness();
        h.Sender.Available = false;
        var result = await h.Request.ExecuteAsync(AuthHarness.Phone, "ip");

        Assert.Equal(ResultStatus.Unavailable, result.Status);
        Assert.Empty(h.Db.SignInCodes);
    }

    [Fact]
    public async Task Answer_is_the_same_for_known_and_unknown_numbers()
    {
        using var h = new AuthHarness();
        await h.SignInAsync(); // the demo number now has an account
        var known = await h.Request.ExecuteAsync(AuthHarness.Phone, "ip2");
        var unknown = await h.Request.ExecuteAsync("0532 999 99 99", "ip2");
        Assert.Equal(known.Status, unknown.Status);
        Assert.Equal(known.Value, unknown.Value);
    }
}

public class VerifyCodeTests
{
    [Fact]
    public async Task Correct_code_creates_the_user_and_a_session()
    {
        using var h = new AuthHarness();
        var tokens = await h.SignInAsync();

        Assert.Equal(PhoneNumber.Demo, tokens.User.Phone);
        Assert.StartsWith("h360_", tokens.AccessToken);
        Assert.NotEqual(tokens.AccessToken, tokens.RefreshToken);
        Assert.Equal(h.Clock.GetUtcNow().UtcDateTime.AddMinutes(15), tokens.AccessExpiresAt);
        Assert.Equal(1, await h.Db.Users.CountAsync());
    }

    [Fact]
    public async Task Second_sign_in_reuses_the_user_and_opens_a_second_session()
    {
        using var h = new AuthHarness();
        var first = await h.SignInAsync();
        var second = await h.SignInAsync();

        Assert.Equal(first.User.Id, second.User.Id);
        Assert.Equal(1, await h.Db.Users.CountAsync());
        Assert.Equal(2, await h.Db.Sessions.CountAsync());
    }

    [Fact]
    public async Task Tokens_are_stored_hashed_only()
    {
        using var h = new AuthHarness();
        var tokens = await h.SignInAsync();

        var s = await h.Db.Sessions.SingleAsync();
        Assert.NotEqual(tokens.AccessToken, s.AccessTokenHash);
        Assert.NotEqual(tokens.RefreshToken, s.RefreshTokenHash);
        Assert.Equal(AuthCrypto.HashToken(tokens.AccessToken), s.AccessTokenHash);
        Assert.Equal(AuthCrypto.HashToken(tokens.RefreshToken), s.RefreshTokenHash);
    }

    [Fact]
    public async Task Code_works_once_only()
    {
        using var h = new AuthHarness();
        await h.Request.ExecuteAsync(AuthHarness.Phone, "ip");
        var code = h.Sender.Last[PhoneNumber.Demo];

        Assert.Equal(ResultStatus.Ok, (await h.Verify.ExecuteAsync(AuthHarness.Phone, code, "ip")).Status);
        var again = await h.Verify.ExecuteAsync(AuthHarness.Phone, code, "ip");
        Assert.Equal(ResultStatus.Invalid, again.Status);
        Assert.Equal(AuthMessages.CodeWrong, again.Errors["code"][0]);
    }

    [Fact]
    public async Task Code_expires_after_five_minutes()
    {
        using var h = new AuthHarness();
        await h.Request.ExecuteAsync(AuthHarness.Phone, "ip");
        var code = h.Sender.Last[PhoneNumber.Demo];

        h.Clock.Advance(TimeSpan.FromMinutes(5));
        var result = await h.Verify.ExecuteAsync(AuthHarness.Phone, code, "ip");

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Equal(AuthMessages.CodeExpired, result.Errors["code"][0]);
        Assert.Empty(h.Db.Sessions);
    }

    [Fact]
    public async Task Code_still_works_just_before_expiry()
    {
        using var h = new AuthHarness();
        await h.Request.ExecuteAsync(AuthHarness.Phone, "ip");
        h.Clock.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        Assert.Equal(ResultStatus.Ok, (await h.Verify.ExecuteAsync(AuthHarness.Phone, h.Sender.Last[PhoneNumber.Demo], "ip")).Status);
    }

    [Fact]
    public async Task Five_wrong_guesses_lock_the_code_even_for_the_right_code()
    {
        using var h = new AuthHarness();
        await h.Request.ExecuteAsync(AuthHarness.Phone, "ip");
        var right = h.Sender.Last[PhoneNumber.Demo];
        var wrong = right == "000000" ? "111111" : "000000";

        for (var i = 0; i < 4; i++)
        {
            var r = await h.Verify.ExecuteAsync(AuthHarness.Phone, wrong, "ip");
            Assert.Equal(AuthMessages.CodeWrong, r.Errors["code"][0]);
        }
        var fifth = await h.Verify.ExecuteAsync(AuthHarness.Phone, wrong, "ip");
        Assert.Equal(AuthMessages.CodeLocked, fifth.Errors["code"][0]);

        var late = await h.Verify.ExecuteAsync(AuthHarness.Phone, right, "ip");
        Assert.Equal(ResultStatus.Invalid, late.Status);
        Assert.Equal(AuthMessages.CodeLocked, late.Errors["code"][0]);
        Assert.Empty(h.Db.Sessions);
        Assert.Equal(5, (await h.Db.SignInCodes.SingleAsync()).FailedAttempts);
    }

    [Fact]
    public async Task A_locked_code_is_replaced_by_requesting_a_new_one()
    {
        using var h = new AuthHarness();
        await h.Request.ExecuteAsync(AuthHarness.Phone, "ip");
        var wrong = h.Sender.Last[PhoneNumber.Demo] == "000000" ? "111111" : "000000";
        for (var i = 0; i < 5; i++) await h.Verify.ExecuteAsync(AuthHarness.Phone, wrong, "ip");

        await h.Request.ExecuteAsync(AuthHarness.Phone, "ip");
        Assert.Equal(ResultStatus.Ok, (await h.Verify.ExecuteAsync(AuthHarness.Phone, h.Sender.Last[PhoneNumber.Demo], "ip")).Status);
    }

    [Fact]
    public async Task Without_a_requested_code_verify_fails()
    {
        using var h = new AuthHarness();
        var result = await h.Verify.ExecuteAsync(AuthHarness.Phone, "123456", "ip");
        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.Equal(AuthMessages.CodeWrong, result.Errors["code"][0]);
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12 456")]
    [InlineData("abcdef")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Malformed_code_is_a_validation_error_and_not_counted_as_an_attempt(string? code)
    {
        using var h = new AuthHarness();
        await h.Request.ExecuteAsync(AuthHarness.Phone, "ip");
        var result = await h.Verify.ExecuteAsync(AuthHarness.Phone, code, "ip");

        Assert.Equal(ResultStatus.Invalid, result.Status);
        Assert.True(result.Errors.ContainsKey("code"));
        Assert.Equal(0, (await h.Db.SignInCodes.SingleAsync()).FailedAttempts);
    }

    [Fact]
    public async Task Code_for_another_phone_does_not_work()
    {
        using var h = new AuthHarness();
        await h.Request.ExecuteAsync(AuthHarness.Phone, "ip");
        var result = await h.Verify.ExecuteAsync("0532 123 45 67", h.Sender.Last[PhoneNumber.Demo], "ip");
        Assert.Equal(ResultStatus.Invalid, result.Status);
    }

    [Fact]
    public async Task Verify_attempts_per_ip_are_limited()
    {
        using var h = new AuthHarness(o => o with { VerifyAttemptsPerIpPerHour = 3 });
        for (var i = 0; i < 3; i++) await h.Verify.ExecuteAsync(AuthHarness.Phone, "123456", "ip");
        Assert.Equal(ResultStatus.RateLimited, (await h.Verify.ExecuteAsync(AuthHarness.Phone, "123456", "ip")).Status);
    }
}

public class SessionTests
{
    [Fact]
    public async Task Access_token_is_valid_then_expires_after_15_minutes()
    {
        using var h = new AuthHarness();
        var tokens = await h.SignInAsync();

        var ok = await h.Validate.ExecuteAsync(tokens.AccessToken);
        Assert.Equal(tokens.User.Id, ok!.UserId);

        h.Clock.Advance(TimeSpan.FromMinutes(15));
        Assert.Null(await h.Validate.ExecuteAsync(tokens.AccessToken));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("h360_not-a-real-token")]
    public async Task Unknown_access_token_is_not_valid(string? token)
    {
        using var h = new AuthHarness();
        await h.SignInAsync();
        Assert.Null(await h.Validate.ExecuteAsync(token));
    }

    [Fact]
    public async Task Refresh_rotates_both_tokens_and_the_old_ones_stop_working()
    {
        using var h = new AuthHarness();
        var first = await h.SignInAsync();

        h.Clock.Advance(TimeSpan.FromMinutes(20)); // access token already expired
        var refreshed = await h.Refresh.ExecuteAsync(first.RefreshToken);

        Assert.Equal(ResultStatus.Ok, refreshed.Status);
        var second = refreshed.Value!;
        Assert.NotEqual(first.AccessToken, second.AccessToken);
        Assert.NotEqual(first.RefreshToken, second.RefreshToken);
        Assert.Equal(first.User.Id, second.User.Id);
        Assert.Null(await h.Validate.ExecuteAsync(first.AccessToken));
        Assert.NotNull(await h.Validate.ExecuteAsync(second.AccessToken));
        Assert.Equal(1, await h.Db.Sessions.CountAsync()); // same session, rotated
    }

    [Fact]
    public async Task Reusing_an_old_refresh_token_revokes_the_whole_session()
    {
        using var h = new AuthHarness();
        var first = await h.SignInAsync();
        var second = (await h.Refresh.ExecuteAsync(first.RefreshToken)).Value!;
        h.Clock.Advance(UserSession.RotationGrace + TimeSpan.FromSeconds(1)); // outside the grace window a replay is theft

        var replay = await h.Refresh.ExecuteAsync(first.RefreshToken);
        Assert.Equal(ResultStatus.Unauthorized, replay.Status);

        // The thief's replay also killed the legitimate holder's newer tokens.
        Assert.Equal(ResultStatus.Unauthorized, (await h.Refresh.ExecuteAsync(second.RefreshToken)).Status);
        Assert.Null(await h.Validate.ExecuteAsync(second.AccessToken));
        Assert.NotNull((await h.Db.Sessions.SingleAsync()).RevokedAt);
    }

    [Fact]
    public async Task Refresh_token_expires_after_30_days()
    {
        using var h = new AuthHarness();
        var tokens = await h.SignInAsync();
        h.Clock.Advance(TimeSpan.FromDays(30));
        Assert.Equal(ResultStatus.Unauthorized, (await h.Refresh.ExecuteAsync(tokens.RefreshToken)).Status);
    }

    [Fact]
    public async Task Refresh_extends_the_refresh_lifetime_for_an_active_device()
    {
        using var h = new AuthHarness();
        var tokens = await h.SignInAsync();
        h.Clock.Advance(TimeSpan.FromDays(20));
        var again = (await h.Refresh.ExecuteAsync(tokens.RefreshToken)).Value!;
        h.Clock.Advance(TimeSpan.FromDays(20));
        Assert.Equal(ResultStatus.Ok, (await h.Refresh.ExecuteAsync(again.RefreshToken)).Status);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("h360_unknown")]
    public async Task Unknown_refresh_token_is_unauthorized(string? token)
    {
        using var h = new AuthHarness();
        await h.SignInAsync();
        Assert.Equal(ResultStatus.Unauthorized, (await h.Refresh.ExecuteAsync(token)).Status);
    }

    [Fact]
    public async Task An_access_token_is_not_accepted_as_a_refresh_token()
    {
        using var h = new AuthHarness();
        var tokens = await h.SignInAsync();
        Assert.Equal(ResultStatus.Unauthorized, (await h.Refresh.ExecuteAsync(tokens.AccessToken)).Status);
    }

    [Fact]
    public async Task Sign_out_revokes_both_tokens_and_is_idempotent()
    {
        using var h = new AuthHarness();
        var tokens = await h.SignInAsync();
        var session = await h.Validate.ExecuteAsync(tokens.AccessToken);

        await h.SignOut.ExecuteAsync(session!.SessionId);
        await h.SignOut.ExecuteAsync(session.SessionId);
        await h.SignOut.ExecuteAsync(Guid.NewGuid()); // unknown id: nothing happens

        Assert.Null(await h.Validate.ExecuteAsync(tokens.AccessToken));
        Assert.Equal(ResultStatus.Unauthorized, (await h.Refresh.ExecuteAsync(tokens.RefreshToken)).Status);
    }

    [Fact]
    public async Task Sign_out_ends_only_that_session()
    {
        using var h = new AuthHarness();
        var phone1 = await h.SignInAsync();
        var phone2 = await h.SignInAsync();
        await h.SignOut.ExecuteAsync((await h.Validate.ExecuteAsync(phone1.AccessToken))!.SessionId);

        Assert.Null(await h.Validate.ExecuteAsync(phone1.AccessToken));
        Assert.NotNull(await h.Validate.ExecuteAsync(phone2.AccessToken));
    }

    [Fact]
    public async Task Me_lists_only_the_users_own_elders()
    {
        using var h = new AuthHarness();
        h.Db.Elders.AddRange(new Elder(1, "Ayşe Demir", new DateOnly(1948, 3, 12)), new Elder(2, "Mehmet Kaya", new DateOnly(1945, 1, 1)));
        await h.Db.SaveChangesAsync();
        var mine = await h.SignInAsync();
        var other = await h.SignInAsync("0532 123 45 67");
        h.Db.ElderAccesses.Add(new ElderAccess(mine.User.Id, 1, ElderRole.Owner, h.Clock.GetUtcNow().UtcDateTime));
        h.Db.ElderAccesses.Add(new ElderAccess(other.User.Id, 2, ElderRole.Owner, h.Clock.GetUtcNow().UtcDateTime));
        await h.Db.SaveChangesAsync();

        var me = (await h.Me.ExecuteAsync(mine.User.Id)).Value!;
        var elder = Assert.Single(me.Elders);
        Assert.Equal(new ElderSummary(1, "Ayşe Demir", "Owner"), elder);
        Assert.Equal(PhoneNumber.Demo, me.Phone);
    }
}

public class RequestThrottleTests
{
    [Fact]
    public void Window_slides_and_reports_retry_after()
    {
        var clock = new MutableClock(DateTimeOffset.UnixEpoch);
        var t = new RequestThrottle(clock);
        Assert.True(t.TryHit("k", 2, TimeSpan.FromMinutes(1), out _));
        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.True(t.TryHit("k", 2, TimeSpan.FromMinutes(1), out _));
        Assert.False(t.TryHit("k", 2, TimeSpan.FromMinutes(1), out var wait));
        Assert.Equal(TimeSpan.FromSeconds(40), wait);
        clock.Advance(TimeSpan.FromSeconds(40));
        Assert.True(t.TryHit("k", 2, TimeSpan.FromMinutes(1), out _));
    }
}

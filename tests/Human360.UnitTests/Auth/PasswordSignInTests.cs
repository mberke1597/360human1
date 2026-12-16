using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Human360.Application.Abstractions;
using Human360.Application.Auth;
using Human360.Application.Common;
using Human360.Infrastructure.Persistence;
using Human360.UnitTests.Api;
using Microsoft.EntityFrameworkCore;

namespace Human360.UnitTests.Auth;

public class PasswordHasherTests
{
    [Fact]
    public void Hash_has_the_documented_format_and_round_trips()
    {
        var hasher = new Pbkdf2PasswordHasher();
        var hash = hasher.Hash("correct horse 42");
        var parts = hash.Split('$');
        Assert.Equal(4, parts.Length);
        Assert.Equal("pbkdf2-sha256", parts[0]);
        Assert.Equal("600000", parts[1]);
        Assert.Equal(16, Convert.FromBase64String(parts[2]).Length);
        Assert.Equal(32, Convert.FromBase64String(parts[3]).Length);
        Assert.DoesNotContain("correct horse", hash);
        Assert.True(hasher.Verify("correct horse 42", hash));
        Assert.False(hasher.Verify("correct horse 43", hash));
    }

    [Fact]
    public void Salt_is_random_so_equal_passwords_hash_differently()
    {
        var hasher = new Pbkdf2PasswordHasher(1_000);
        Assert.NotEqual(hasher.Hash("same-password"), hasher.Hash("same-password"));
    }

    [Fact]
    public void Iterations_are_read_from_the_stored_string()
    {
        var old = new Pbkdf2PasswordHasher(1_000).Hash("pw-one-two");
        Assert.True(new Pbkdf2PasswordHasher(5_000).Verify("pw-one-two", old)); // a hasher with a higher setting still checks an older hash
        Assert.StartsWith("pbkdf2-sha256$1000$", old);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("plaintext")]
    [InlineData("pbkdf2-sha256$abc$AAAA$AAAA")]
    [InlineData("pbkdf2-sha256$1000$not base64$AAAA")]
    [InlineData("pbkdf2-sha256$99999999999$AAAA$AAAA")]
    [InlineData("other$1000$AAAA$AAAA")]
    public void Missing_or_malformed_hash_never_verifies(string? stored) =>
        Assert.False(new Pbkdf2PasswordHasher(1_000).Verify("anything", stored));
}

public class EmailPasswordUseCaseTests
{
    private const string Pw = EmailHelpers.Password;

    private sealed class FixedVerifier(GoogleIdentity? identity) : IGoogleTokenVerifier
    {
        public Task<GoogleIdentity?> VerifyAsync(string idToken, CancellationToken ct = default) => Task.FromResult(identity);
    }

    [Fact]
    public async Task Register_creates_the_user_with_name_and_a_hashed_password_and_a_working_session()
    {
        using var h = new AuthHarness();
        var r = await h.Register.ExecuteAsync("  Ayse@Example.com ", Pw, "  Ayşe   Demir ", "ip");

        Assert.Equal(ResultStatus.Ok, r.Status);
        Assert.Equal("ayse@example.com", r.Value!.User.Email);
        Assert.Equal("Ayşe Demir", r.Value.User.FullName);
        Assert.False(r.Value.User.ProfileComplete); // phone still missing
        var row = await h.Db.Users.SingleAsync();
        Assert.StartsWith("pbkdf2-sha256$", row.PasswordHash);
        Assert.DoesNotContain(Pw, row.PasswordHash);
        Assert.NotNull(row.PasswordUpdatedAt);
        Assert.NotNull(await h.Validate.ExecuteAsync(r.Value.AccessToken)); // the token works
        Assert.Equal(ResultStatus.Ok, (await h.Me.ExecuteAsync(r.Value.User.Id)).Status);
    }

    [Fact]
    public async Task Register_twice_with_the_same_address_is_already_exists_whatever_the_case()
    {
        using var h = new AuthHarness();
        await EmailHelpers.SignIn(h, "a@example.com");
        var r = await h.Register.ExecuteAsync("A@Example.com", Pw, "Başka Kişi", "ip");
        Assert.Equal(ResultStatus.AlreadyExists, r.Status);
        Assert.Equal("Bu e-posta ile zaten bir hesap var. Giriş yapın.", r.Message);
        Assert.Equal(1, await h.Db.Users.CountAsync());
    }

    [Theory]
    [InlineData("short", "Şifre en az 8 karakter olmalı.")]
    [InlineData("", "Şifre en az 8 karakter olmalı.")]
    [InlineData(null, "Şifre en az 8 karakter olmalı.")]
    [InlineData("        ", "Şifre boşluklardan oluşamaz.")]
    [InlineData("a@example.com", "Şifre e-posta adresiniz olamaz.")]
    [InlineData("A@Example.COM", "Şifre e-posta adresiniz olamaz.")]
    public async Task Weak_passwords_are_rejected_under_errors_password(string? password, string message)
    {
        using var h = new AuthHarness();
        var r = await h.Register.ExecuteAsync("a@example.com", password, "Ayşe Demir", "ip");
        Assert.Equal(ResultStatus.Invalid, r.Status);
        Assert.Equal(message, r.Errors["password"][0]);
        Assert.Empty(h.Db.Users);
    }

    [Fact]
    public async Task Password_over_128_characters_is_rejected_128_is_fine()
    {
        using var h = new AuthHarness();
        Assert.Equal(ResultStatus.Invalid, (await h.Register.ExecuteAsync("a@example.com", new string('x', 129), "Ayşe Demir", "ip")).Status);
        Assert.Equal(ResultStatus.Ok, (await h.Register.ExecuteAsync("a@example.com", new string('x', 128), "Ayşe Demir", "ip")).Status);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nope")]
    [InlineData("a@b")]
    public async Task Bad_email_is_rejected_under_errors_email(string? email)
    {
        using var h = new AuthHarness();
        var r = await h.Register.ExecuteAsync(email, Pw, "Ayşe Demir", "ip");
        Assert.Equal(ResultStatus.Invalid, r.Status);
        Assert.Equal("Geçerli bir e-posta adresi girin.", r.Errors["email"][0]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("A")]
    [InlineData("Ayşe\u0007 Demir")]      // control
    [InlineData("Ayşe‮ Demir")]      // format (bidi override)
    [InlineData("Ayşe Demir")]      // private use
    public async Task Bad_name_is_rejected_under_errors_fullName(string? name)
    {
        using var h = new AuthHarness();
        var r = await h.Register.ExecuteAsync("a@example.com", Pw, name, "ip");
        Assert.Equal(ResultStatus.Invalid, r.Status);
        Assert.True(r.Errors.ContainsKey("fullName"));
    }

    [Fact]
    public async Task A_lone_surrogate_in_the_name_is_rejected()
    {
        using var h = new AuthHarness();
        var r = await h.Register.ExecuteAsync("a@example.com", Pw, "Ay" + (char)0xD800 + "e Demir", "ip");
        Assert.Equal(ResultStatus.Invalid, r.Status);
        Assert.True(r.Errors.ContainsKey("fullName"));
        Assert.Equal(ResultStatus.Ok, (await h.Register.ExecuteAsync("b@example.com", Pw, "Ayşe 😀 Demir", "ip")).Status); // a paired emoji is fine
    }

    [Fact]
    public async Task Sign_in_with_the_right_password_works_and_normalises_the_address()
    {
        using var h = new AuthHarness();
        var registered = await EmailHelpers.SignIn(h, "ayse@example.com");
        var r = await h.EmailSignIn.ExecuteAsync(" Ayse@Example.com ", Pw, "ip2");
        Assert.Equal(ResultStatus.Ok, r.Status);
        Assert.Equal(registered.User.Id, r.Value!.User.Id);
        Assert.NotEqual(registered.AccessToken, r.Value.AccessToken);
        Assert.NotNull(await h.Validate.ExecuteAsync(r.Value.AccessToken));
    }

    [Theory]
    [InlineData("ayse@example.com", "wrong password 1")]   // wrong password
    [InlineData("nobody@example.com", "correct horse 42")] // unknown user
    [InlineData("nope", "correct horse 42")]               // malformed e-mail
    [InlineData("ayse@example.com", null)]                 // missing password
    public async Task Every_failure_is_the_same_401_message(string email, string? password)
    {
        using var h = new AuthHarness();
        await EmailHelpers.SignIn(h, "ayse@example.com");
        var r = await h.EmailSignIn.ExecuteAsync(email, password, "ip");
        Assert.Equal(ResultStatus.Unauthorized, r.Status);
        Assert.Equal("E-posta veya şifre hatalı.", r.Message);
    }

    [Fact]
    public async Task A_user_without_a_password_cannot_sign_in_with_one()
    {
        using var h = new AuthHarness(o => o with { GoogleClientIds = [TestGoogle.ClientId] });
        await h.Google(new FixedVerifier(new GoogleIdentity("sub-1", "g@example.com", true))).ExecuteAsync("tok", "ip");
        var r = await h.EmailSignIn.ExecuteAsync("g@example.com", "anything-at-all", "ip");
        Assert.Equal(ResultStatus.Unauthorized, r.Status);
        Assert.Equal("E-posta veya şifre hatalı.", r.Message);
    }

    [Fact]
    public async Task Ten_failures_for_one_address_lock_it_for_the_hour_even_with_the_right_password()
    {
        using var h = new AuthHarness();
        await EmailHelpers.SignIn(h, "ayse@example.com");
        for (var i = 0; i < 10; i++)
            Assert.Equal(ResultStatus.Unauthorized, (await h.EmailSignIn.ExecuteAsync("ayse@example.com", "bad password", $"ip{i}")).Status);

        var locked = await h.EmailSignIn.ExecuteAsync("ayse@example.com", Pw, "other-ip");
        Assert.Equal(ResultStatus.RateLimited, locked.Status);
        Assert.InRange(locked.RetryAfterSeconds!.Value, 1, 3600);

        h.Clock.Advance(TimeSpan.FromMinutes(61));
        Assert.Equal(ResultStatus.Ok, (await h.EmailSignIn.ExecuteAsync("ayse@example.com", Pw, "other-ip")).Status);
    }

    [Fact]
    public async Task Successful_sign_ins_do_not_count_towards_the_failure_cap()
    {
        using var h = new AuthHarness();
        await EmailHelpers.SignIn(h, "ayse@example.com");
        for (var i = 0; i < 15; i++)
            Assert.Equal(ResultStatus.Ok, (await h.EmailSignIn.ExecuteAsync("ayse@example.com", Pw, "ip")).Status);
    }

    [Fact]
    public async Task Per_ip_limit_applies_to_password_sign_in()
    {
        using var h = new AuthHarness(o => o with { VerifyAttemptsPerIpPerHour = 3 });
        for (var i = 0; i < 3; i++) await h.EmailSignIn.ExecuteAsync($"u{i}@example.com", "bad password", "ip");
        Assert.Equal(ResultStatus.RateLimited, (await h.EmailSignIn.ExecuteAsync("u9@example.com", "bad password", "ip")).Status);
    }

    [Fact]
    public async Task Google_sign_in_with_the_same_verified_address_takes_over_a_password_account()
    {
        using var h = new AuthHarness(o => o with { GoogleClientIds = [TestGoogle.ClientId] });
        // An attacker registers someone else's address with their own password.
        var attacker = await EmailHelpers.SignIn(h, "victim@example.com");
        var attackerSecond = (await h.EmailSignIn.ExecuteAsync("victim@example.com", Pw, "ip")).Value!;

        // The real owner signs in with Google.
        var owner = await h.Google(new FixedVerifier(new GoogleIdentity("owner-sub", "victim@example.com", true))).ExecuteAsync("tok", "ip");
        Assert.Equal(ResultStatus.Ok, owner.Status);
        Assert.Equal(attacker.User.Id, owner.Value!.User.Id); // same user row, now linked to Google

        var row = await h.Db.Users.SingleAsync();
        Assert.Equal("owner-sub", row.GoogleSub);
        Assert.Null(row.PasswordHash);
        Assert.Null(row.PasswordUpdatedAt);
        // The attacker's sessions and refresh tokens are dead, the password no longer works.
        Assert.Null(await h.Validate.ExecuteAsync(attacker.AccessToken));
        Assert.Null(await h.Validate.ExecuteAsync(attackerSecond.AccessToken));
        Assert.Equal(ResultStatus.Unauthorized, (await h.Refresh.ExecuteAsync(attacker.RefreshToken)).Status);
        Assert.Equal(ResultStatus.Unauthorized, (await h.EmailSignIn.ExecuteAsync("victim@example.com", Pw, "ip")).Status);
        // The owner's own session works.
        Assert.NotNull(await h.Validate.ExecuteAsync(owner.Value.AccessToken));
    }
}

public class EmailPasswordApiTests
{
    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task Register_then_sign_in_then_me_end_to_end_and_the_code_endpoints_are_gone()
    {
        using var f = TestApi.Create();
        var client = f.CreateClient();

        var register = await client.PostAsJsonAsync("/api/auth/email/register",
            new { email = "Ayse@Example.com", password = "correct horse 42", fullName = "Ayşe Demir" });
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);
        var reg = await Json(register);
        Assert.Equal("ayse@example.com", reg.GetProperty("user").GetProperty("email").GetString());
        Assert.False(reg.GetProperty("user").GetProperty("profileComplete").GetBoolean());
        Assert.DoesNotContain("passwordHash", await register.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var signIn = await client.PostAsJsonAsync("/api/auth/email/sign-in", new { email = "ayse@example.com", password = "correct horse 42" });
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        var token = (await Json(signIn)).GetProperty("accessToken").GetString()!;

        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var me = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal("Ayşe Demir", (await Json(me)).GetProperty("fullName").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/auth/email/request-code", new { email = "a@example.com" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/auth/email/verify-code", new { email = "a@example.com", code = "123456" })).StatusCode);
    }

    [Fact]
    public async Task Register_errors_duplicate_409_weak_password_400()
    {
        using var f = TestApi.Create();
        var client = f.CreateClient();
        var body = new { email = "a@example.com", password = "correct horse 42", fullName = "Ayşe Demir" };
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/email/register", body)).StatusCode);

        var dup = await client.PostAsJsonAsync("/api/auth/email/register", body);
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
        Assert.Equal("Bu e-posta ile zaten bir hesap var. Giriş yapın.", (await Json(dup)).GetProperty("detail").GetString());

        var weak = await client.PostAsJsonAsync("/api/auth/email/register", new { email = "b@example.com", password = "short", fullName = "Ayşe Demir" });
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        Assert.Equal("Şifre en az 8 karakter olmalı.", (await Json(weak)).GetProperty("errors").GetProperty("password")[0].GetString());

        var empty = await client.PostAsJsonAsync("/api/auth/email/register", new { });
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
    }

    [Fact]
    public async Task Sign_in_failure_is_401_and_the_lockout_is_429_with_retry_after()
    {
        using var f = TestApi.Create();
        var client = f.CreateClient();
        await client.PostAsJsonAsync("/api/auth/email/register", new { email = "a@example.com", password = "correct horse 42", fullName = "Ayşe Demir" });

        var bad = await client.PostAsJsonAsync("/api/auth/email/sign-in", new { email = "a@example.com", password = "wrong password" });
        Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
        Assert.Equal("E-posta veya şifre hatalı.", (await Json(bad)).GetProperty("detail").GetString());

        for (var i = 0; i < 9; i++) await client.PostAsJsonAsync("/api/auth/email/sign-in", new { email = "a@example.com", password = "wrong password" });
        var locked = await client.PostAsJsonAsync("/api/auth/email/sign-in", new { email = "a@example.com", password = "correct horse 42" });
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
        Assert.True(locked.Headers.Contains("Retry-After"));
    }
}

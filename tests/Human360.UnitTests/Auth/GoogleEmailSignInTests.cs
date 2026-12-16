using Microsoft.Extensions.Configuration;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Human360.Application.Abstractions;
using Human360.Application.Auth;
using Human360.Application.Common;
using Human360.Domain.Auth;
using Human360.Infrastructure.Persistence;
using Human360.UnitTests.Api;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Human360.UnitTests.Auth;

/// <summary>A locally generated RSA key stands in for Google's: no test calls Google.</summary>
internal static class TestGoogle
{
    public const string ClientId = "web-client-123.apps.googleusercontent.com";
    private static readonly RSA Rsa = RSA.Create(2048);
    private static readonly RSA OtherRsa = RSA.Create(2048);
    public static readonly RsaSecurityKey PublicKey = new(Rsa.ExportParameters(false)) { KeyId = "k1" };

    public sealed class KeyProvider : IGoogleSigningKeyProvider
    {
        public Task<IReadOnlyCollection<SecurityKey>> GetKeysAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyCollection<SecurityKey>>([PublicKey]);
        public void RequestRefresh() { }
    }

    public static string Token(string sub = "g-sub-1", string? email = "ayse@example.com", object? emailVerified = null,
        string aud = ClientId, string iss = "https://accounts.google.com", TimeSpan? expiresIn = null, bool wrongKey = false)
    {
        var now = DateTime.UtcNow;
        var exp = now + (expiresIn ?? TimeSpan.FromMinutes(30));
        var claims = new Dictionary<string, object> { ["sub"] = sub, ["email_verified"] = emailVerified ?? true };
        if (email is not null) claims["email"] = email;
        var key = new RsaSecurityKey(wrongKey ? OtherRsa : Rsa) { KeyId = "k1" };
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = iss,
            Audience = aud,
            Claims = claims,
            NotBefore = exp < now ? exp - TimeSpan.FromHours(1) : now,
            IssuedAt = exp < now ? exp - TimeSpan.FromHours(1) : now,
            Expires = exp,
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
        });
    }
}

public class GoogleTokenVerifierTests
{
    private static GoogleTokenVerifier Verifier(params string[] clientIds) =>
        new(new TestGoogle.KeyProvider(), new AuthOptions { CodePepper = "p", GoogleClientIds = clientIds });

    private static GoogleTokenVerifier Default() => Verifier(TestGoogle.ClientId);

    [Fact]
    public async Task A_valid_token_gives_the_identity()
    {
        var id = await Default().VerifyAsync(TestGoogle.Token());
        Assert.Equal(new GoogleIdentity("g-sub-1", "ayse@example.com", true), id);
    }

    [Fact]
    public async Task Both_issuer_spellings_and_string_email_verified_are_accepted()
    {
        Assert.NotNull(await Default().VerifyAsync(TestGoogle.Token(iss: "accounts.google.com")));
        var id = await Default().VerifyAsync(TestGoogle.Token(emailVerified: "true"));
        Assert.True(id!.EmailVerified);
    }

    [Fact]
    public async Task Any_of_the_configured_client_ids_is_an_accepted_audience() =>
        Assert.NotNull(await Verifier("other-client", TestGoogle.ClientId).VerifyAsync(TestGoogle.Token()));

    [Fact]
    public async Task Wrong_audience_is_rejected() => Assert.Null(await Default().VerifyAsync(TestGoogle.Token(aud: "someone-elses-client")));

    [Theory]
    [InlineData("https://evil.example.com")]
    [InlineData("accounts.google.com.evil.com")]
    public async Task Wrong_issuer_is_rejected(string iss) => Assert.Null(await Default().VerifyAsync(TestGoogle.Token(iss: iss)));

    [Fact]
    public async Task Expired_token_is_rejected() =>
        Assert.Null(await Default().VerifyAsync(TestGoogle.Token(expiresIn: TimeSpan.FromMinutes(-10))));

    [Fact]
    public async Task Token_signed_with_another_key_is_rejected() =>
        Assert.Null(await Default().VerifyAsync(TestGoogle.Token(wrongKey: true)));

    [Fact]
    public async Task Garbage_is_rejected()
    {
        Assert.Null(await Default().VerifyAsync("not-a-jwt"));
        Assert.Null(await Default().VerifyAsync("a.b.c"));
    }

    [Fact]
    public async Task Nothing_is_accepted_when_no_client_id_is_configured() =>
        Assert.Null(await Verifier().VerifyAsync(TestGoogle.Token()));

    [Fact]
    public async Task Unverified_email_is_reported_as_such() =>
        Assert.False((await Default().VerifyAsync(TestGoogle.Token(emailVerified: false)))!.EmailVerified);
}

public class GoogleSignInUseCaseTests
{
    private sealed class FixedVerifier(GoogleIdentity? identity) : IGoogleTokenVerifier
    {
        public Task<GoogleIdentity?> VerifyAsync(string idToken, CancellationToken ct = default) => Task.FromResult(identity);
    }

    private static AuthHarness Configured() => new(o => o with { GoogleClientIds = [TestGoogle.ClientId] });

    [Fact]
    public async Task Not_configured_is_503_with_the_turkish_message()
    {
        using var h = new AuthHarness();
        var r = await h.Google(new FixedVerifier(new GoogleIdentity("s", "a@b.co", true))).ExecuteAsync("tok", "ip");
        Assert.Equal(ResultStatus.Unavailable, r.Status);
        Assert.Equal("Google ile giriş henüz yapılandırılmadı.", r.Message);
    }

    [Fact]
    public async Task Creates_the_user_once_and_signs_in_again_by_sub()
    {
        using var h = Configured();
        var verifier = new FixedVerifier(new GoogleIdentity("s-1", "Ayse@Example.com", true));
        var first = await h.Google(verifier).ExecuteAsync("tok", "ip");
        var second = await h.Google(verifier).ExecuteAsync("tok", "ip");

        Assert.Equal(ResultStatus.Ok, first.Status);
        Assert.Equal(first.Value!.User.Id, second.Value!.User.Id);
        Assert.Equal("ayse@example.com", first.Value.User.Email);
        Assert.False(first.Value.User.ProfileComplete);
        Assert.Equal("s-1", Assert.Single(h.Db.Users).GoogleSub);
    }

    [Fact]
    public async Task Unverified_or_missing_email_and_bad_tokens_are_401()
    {
        using var h = Configured();
        foreach (var identity in new GoogleIdentity?[] { null, new("s", "a@b.co", false), new("s", null, true), new("s", "not-an-email", true), new(" ", "a@b.co", true) })
            Assert.Equal(ResultStatus.Unauthorized, (await h.Google(new FixedVerifier(identity)).ExecuteAsync("tok", "ip")).Status);
        Assert.Empty(h.Db.Users);
    }

    [Fact]
    public async Task Empty_or_oversized_token_is_400()
    {
        using var h = Configured();
        var v = new FixedVerifier(new GoogleIdentity("s", "a@b.co", true));
        Assert.Equal(ResultStatus.Invalid, (await h.Google(v).ExecuteAsync(null, "ip")).Status);
        Assert.Equal(ResultStatus.Invalid, (await h.Google(v).ExecuteAsync(new string('a', 5000), "ip")).Status);
    }

    [Fact]
    public async Task Google_email_equal_to_an_email_code_users_email_signs_into_the_same_user()
    {
        using var h = Configured();
        var viaEmail = await EmailHelpers.SignIn(h, "ayse@example.com");
        var viaGoogle = await h.Google(new FixedVerifier(new GoogleIdentity("s-1", "ayse@example.com", true))).ExecuteAsync("tok", "ip");

        Assert.Equal(viaEmail.User.Id, viaGoogle.Value!.User.Id);
        Assert.Equal("s-1", Assert.Single(h.Db.Users).GoogleSub);
    }

    [Fact]
    public async Task An_address_that_belongs_to_a_user_linked_to_another_google_account_is_not_taken_over()
    {
        using var h = Configured();
        await h.Google(new FixedVerifier(new GoogleIdentity("s-1", "ayse@example.com", true))).ExecuteAsync("tok", "ip");
        var other = await h.Google(new FixedVerifier(new GoogleIdentity("s-2", "ayse@example.com", true))).ExecuteAsync("tok", "ip");

        Assert.Equal(ResultStatus.Unauthorized, other.Status);
        Assert.Single(h.Db.Users);
    }

    [Fact]
    public async Task Per_ip_limit_applies()
    {
        using var h = new AuthHarness(o => o with { GoogleClientIds = [TestGoogle.ClientId], VerifyAttemptsPerIpPerHour = 3 });
        var v = new FixedVerifier(null);
        for (var i = 0; i < 3; i++) Assert.Equal(ResultStatus.Unauthorized, (await h.Google(v).ExecuteAsync("tok", "ip")).Status);
        Assert.Equal(ResultStatus.RateLimited, (await h.Google(v).ExecuteAsync("tok", "ip")).Status);
    }
}

internal static class EmailHelpers
{
    public const string Password = "correct horse 42";

    public static async Task<SessionTokens> SignIn(AuthHarness h, string email, string ip = "1.1.1.1")
    {
        var r = await h.Register.ExecuteAsync(email, Password, "Test Kişi", ip);
        Assert.Equal(ResultStatus.Ok, r.Status);
        return r.Value!;
    }
}

public class EmailAddressTests
{
    [Theory]
    [InlineData("ayse@example.com", "ayse@example.com")]
    [InlineData("  Ayse.Demir+x@Example.COM ", "ayse.demir+x@example.com")]
    public void Normalises(string input, string expected) => Assert.Equal(expected, EmailAddress.Normalise(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no-at-sign")]
    [InlineData("a@b")]
    [InlineData("a@@b.com")]
    [InlineData("a b@example.com")]
    [InlineData("a@exa mple.com")]
    [InlineData("@example.com")]
    [InlineData("a@.com")]
    [InlineData("a..b@example.com")]
    [InlineData("a@example..com")]
    [InlineData("a@-example.com")]
    [InlineData("a@example.com\r\nBcc: x@y.z")]
    [InlineData("<a@example.com>")]
    public void Rejects(string? input) => Assert.Null(EmailAddress.Normalise(input));

    [Fact]
    public void Rejects_too_long() => Assert.Null(EmailAddress.Normalise(new string('a', 250) + "@b.co"));

    [Fact]
    public void Mask_hides_the_local_part() => Assert.Equal("a***@example.com", EmailAddress.Mask("ayse@example.com"));
}

public class ProfileUseCaseTests
{
    [Fact]
    public async Task Saves_name_and_phone_and_completes_the_profile_with_an_unverified_phone()
    {
        using var h = new AuthHarness();
        var user = (await EmailHelpers.SignIn(h, "a@example.com")).User;
        var r = await h.Profile.ExecuteAsync(user.Id, "  Ayşe   Demir ", "0532 123 45 67");

        Assert.Equal(ResultStatus.Ok, r.Status);
        Assert.Equal("Ayşe Demir", r.Value!.FullName);
        Assert.Equal("+905321234567", r.Value.Phone);
        Assert.False(r.Value.PhoneVerified);
        Assert.True(r.Value.ProfileComplete);
        var me = (await h.Me.ExecuteAsync(user.Id)).Value!;
        Assert.True(me.ProfileComplete);
        Assert.Equal("a@example.com", me.Email);
    }

    [Fact]
    public async Task The_profile_phone_is_not_a_sign_in_identity()
    {
        using var h = new AuthHarness();
        var user = (await EmailHelpers.SignIn(h, "a@example.com")).User;
        await h.Profile.ExecuteAsync(user.Id, "Ayşe Demir", "0532 123 45 67");
        Assert.Null(await new UserRepository(h.Db).GetByPhoneAsync("+905321234567"));
        Assert.Null(h.Db.Users.Single().PhoneNumber);
    }

    [Theory]
    [InlineData(null, "0532 123 45 67", "fullName")]
    [InlineData("  ", "0532 123 45 67", "fullName")]
    [InlineData("A", "0532 123 45 67", "fullName")]
    [InlineData("Ayşe\u0007Demir", "0532 123 45 67", "fullName")]
    [InlineData("Ayşe Demir", null, "phone")]
    [InlineData("Ayşe Demir", "", "phone")]
    [InlineData("Ayşe Demir", "0212 123 45 67", "phone")]
    [InlineData("Ayşe Demir", "abc", "phone")]
    public async Task Invalid_input_is_400_on_the_field(string? name, string? phone, string field)
    {
        using var h = new AuthHarness();
        var user = (await EmailHelpers.SignIn(h, "a@example.com")).User;
        var r = await h.Profile.ExecuteAsync(user.Id, name, phone);
        Assert.Equal(ResultStatus.Invalid, r.Status);
        Assert.Contains(field, r.Errors.Keys);
        Assert.False((await h.Me.ExecuteAsync(user.Id)).Value!.ProfileComplete);
    }

    [Fact]
    public async Task Name_over_100_characters_is_rejected()
    {
        using var h = new AuthHarness();
        var user = (await EmailHelpers.SignIn(h, "a@example.com")).User;
        Assert.Equal(ResultStatus.Invalid, (await h.Profile.ExecuteAsync(user.Id, new string('a', 101), "0532 123 45 67")).Status);
    }

    [Fact]
    public async Task Unknown_user_is_401()
    {
        using var h = new AuthHarness();
        Assert.Equal(ResultStatus.Unauthorized, (await h.Profile.ExecuteAsync(999, "Ayşe Demir", "0532 123 45 67")).Status);
    }

    [Fact]
    public async Task A_phone_sign_in_user_shows_a_verified_phone_until_a_contact_phone_is_set()
    {
        using var h = new AuthHarness();
        var user = (await h.SignInAsync()).User;
        Assert.True(user.PhoneVerified);
        Assert.Equal(PhoneNumber.Demo, user.Phone);
    }
}

public class AuthConfigurationTests
{
    private static Microsoft.Extensions.Configuration.IConfiguration Config(params (string, string)[] kv) =>
        new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(kv.ToDictionary(x => x.Item1, x => (string?)x.Item2)).Build();

    [Theory]
    [InlineData(true, null, true)]
    [InlineData(false, null, false)]
    [InlineData(false, "true", true)]
    [InlineData(true, "false", false)]
    public void Phone_sign_in_is_development_only_unless_enabled(bool development, string? flag, bool expected)
    {
        var settings = flag is null ? Config() : Config(("Auth:PhoneSignIn:Enabled", flag));
        Assert.Equal(expected, Human360.Infrastructure.DependencyInjection.PhoneSignInEnabled(settings, development));
        Assert.Equal(expected, Human360.Infrastructure.DependencyInjection.CreateAuthOptions(settings, development).PhoneSignInEnabled);
    }

    [Fact]
    public void Google_client_ids_come_from_the_list_or_a_comma_separated_value()
    {
        var list = Human360.Infrastructure.DependencyInjection.CreateAuthOptions(
            Config(("Auth:Google:ClientIds:0", "a.apps"), ("Auth:Google:ClientIds:1", " b.apps ")), isDevelopment: true);
        Assert.Equal(["a.apps", "b.apps"], list.GoogleClientIds);
        var csv = Human360.Infrastructure.DependencyInjection.CreateAuthOptions(Config(("Auth:Google:ClientIds", "a.apps, b.apps")), isDevelopment: true);
        Assert.Equal(["a.apps", "b.apps"], csv.GoogleClientIds);
        Assert.Empty(Human360.Infrastructure.DependencyInjection.CreateAuthOptions(Config(), isDevelopment: true).GoogleClientIds);
    }
}

public class GoogleEmailApiTests
{
    private static readonly Dictionary<string, string> GoogleOn = new() { ["Auth:Google:ClientIds:0"] = TestGoogle.ClientId };

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static HttpClient Authed(WebApplicationFactory<Program> f, JsonElement tokens)
    {
        var c = f.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.GetProperty("accessToken").GetString());
        return c;
    }

    [Fact]
    public async Task Google_is_503_until_a_client_id_is_configured()
    {
        using var f = TestApi.Create();
        var r = await f.CreateClient().PostAsJsonAsync("/api/auth/google", new { idToken = TestGoogle.Token() });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        Assert.Equal("Google ile giriş henüz yapılandırılmadı.", (await Json(r)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Google_sign_in_returns_tokens_and_the_user_and_works_on_protected_routes()
    {
        using var f = TestApi.Create(settings: GoogleOn);
        var r = await f.CreateClient().PostAsJsonAsync("/api/auth/google", new { idToken = TestGoogle.Token() });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var json = await Json(r);
        Assert.StartsWith("h360_", json.GetProperty("accessToken").GetString());
        Assert.StartsWith("h360_", json.GetProperty("refreshToken").GetString());
        var user = json.GetProperty("user");
        Assert.Equal("ayse@example.com", user.GetProperty("email").GetString());
        Assert.Equal(JsonValueKind.Null, user.GetProperty("fullName").ValueKind);
        Assert.False(user.GetProperty("profileComplete").GetBoolean());

        var me = await Json(await Authed(f, json).GetAsync("/api/me"));
        Assert.Equal(user.GetProperty("id").GetInt32(), me.GetProperty("id").GetInt32());
        Assert.Equal("ayse@example.com", me.GetProperty("email").GetString());
        Assert.Equal(0, me.GetProperty("elders").GetArrayLength());

        var refreshed = await f.CreateClient().PostAsJsonAsync("/api/auth/refresh", new { refreshToken = json.GetProperty("refreshToken").GetString() });
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
    }

    [Theory]
    [InlineData("aud")]
    [InlineData("iss")]
    [InlineData("expired")]
    [InlineData("unverified")]
    [InlineData("signature")]
    [InlineData("garbage")]
    public async Task Bad_google_tokens_are_401_and_create_nobody(string kind)
    {
        using var f = TestApi.Create(settings: GoogleOn);
        var token = kind switch
        {
            "aud" => TestGoogle.Token(aud: "another-app"),
            "iss" => TestGoogle.Token(iss: "https://evil.example.com"),
            "expired" => TestGoogle.Token(expiresIn: TimeSpan.FromMinutes(-10)),
            "unverified" => TestGoogle.Token(emailVerified: false),
            "signature" => TestGoogle.Token(wrongKey: true),
            _ => "not.a.jwt",
        };
        var r = await f.CreateClient().PostAsJsonAsync("/api/auth/google", new { idToken = token });
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        using var scope = f.Services.CreateScope();
        Assert.Empty(scope.ServiceProvider.GetRequiredService<Human360DbContext>().Users.Where(u => u.GoogleSub != null));
    }

    [Fact]
    public async Task Missing_id_token_is_400()
    {
        using var f = TestApi.Create(settings: GoogleOn);
        var r = await f.CreateClient().PostAsJsonAsync("/api/auth/google", new { });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.True((await Json(r)).GetProperty("errors").TryGetProperty("idToken", out _));
    }

    [Fact]
    public async Task Profile_endpoint_needs_a_token_validates_and_completes_the_profile()
    {
        using var f = TestApi.Create(settings: GoogleOn);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await f.CreateClient().PutAsJsonAsync("/api/me/profile", new { fullName = "Ayşe Demir", phone = "0532 123 45 67" })).StatusCode);

        var tokens = await Json(await f.CreateClient().PostAsJsonAsync("/api/auth/google", new { idToken = TestGoogle.Token() }));
        var client = Authed(f, tokens);

        var bad = await client.PutAsJsonAsync("/api/me/profile", new { fullName = "", phone = "123" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var errors = (await Json(bad)).GetProperty("errors");
        Assert.True(errors.TryGetProperty("fullName", out _));
        Assert.True(errors.TryGetProperty("phone", out _));

        var ok = await client.PutAsJsonAsync("/api/me/profile", new { fullName = "Ayşe Demir", phone = "0532 123 45 67" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var me = await Json(await client.GetAsync("/api/me"));
        Assert.Equal("Ayşe Demir", me.GetProperty("fullName").GetString());
        Assert.Equal("+905321234567", me.GetProperty("phone").GetString());
        Assert.False(me.GetProperty("phoneVerified").GetBoolean());
        Assert.True(me.GetProperty("profileComplete").GetBoolean());
        Assert.Equal("ayse@example.com", me.GetProperty("email").GetString());
    }

    [Fact]
    public async Task Profile_phone_cannot_be_used_to_sign_in_by_phone()
    {
        using var f = TestApi.Create(settings: GoogleOn);
        var tokens = await Json(await f.CreateClient().PostAsJsonAsync("/api/auth/google", new { idToken = TestGoogle.Token() }));
        await Authed(f, tokens).PutAsJsonAsync("/api/me/profile", new { fullName = "Ayşe Demir", phone = "0532 123 45 67" });

        var other = await f.SignInAsync(f.CreateClient(), "0532 123 45 67");
        Assert.NotEqual(tokens.GetProperty("user").GetProperty("id").GetInt32(), other.UserId);
    }

    [Theory]
    [InlineData("/api/auth/request-code", """{"phone":"0555 000 00 00"}""")]
    [InlineData("/api/auth/verify-code", """{"phone":"0555 000 00 00","code":"123456"}""")]
    public async Task Phone_sign_in_is_404_in_production_unless_enabled(string url, string body)
    {
        using var off = TestApi.Create(settings: new Dictionary<string, string> { ["Auth:PhoneSignIn:Enabled"] = "false" });
        Assert.Equal(HttpStatusCode.NotFound, (await off.CreateClient().PostAsync(url, TestApi.Json(body))).StatusCode);
        Assert.Equal(0, off.Services.GetRequiredService<CapturingCodeSender>().SentCount);

        using var on = TestApi.Create();
        Assert.NotEqual(HttpStatusCode.NotFound, (await on.CreateClient().PostAsync(url, TestApi.Json(body))).StatusCode);
    }

    [Fact]
    public async Task Phone_sign_in_is_on_in_development_without_any_flag()
    {
        using var f = TestApi.Create(environment: "Development", settings: new Dictionary<string, string> { ["Auth:PhoneSignIn:Enabled"] = "" });
        Assert.Equal(HttpStatusCode.OK, (await f.CreateClient().PostAsJsonAsync("/api/auth/request-code", new { phone = "0555 000 00 00" })).StatusCode);
    }
}

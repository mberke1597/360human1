using System.Net;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Tests.Support;

namespace Human360.Mobile.Core.Tests.Auth;

public sealed class AuthClientTests
{
    private const string TokensJson = """
        { "accessToken": "h360_a", "accessExpiresAt": "2026-12-16T10:15:00.1234567Z",
          "refreshToken": "h360_r", "refreshExpiresAt": "2027-01-15T10:00:00Z",
          "user": { "id": 7, "fullName": null, "email": null, "phone": "+905550000000", "phoneVerified": true, "profileComplete": false } }
        """;

    private static (HumanApiClient Client, FakeHttpMessageHandler Handler) Create(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new FakeHttpMessageHandler(respond);
        return (new HumanApiClient(new HttpClient(handler) { BaseAddress = new Uri(ApiOptions.EmulatorBaseUrl) }), handler);
    }

    [Fact]
    public async Task Register_posts_email_password_and_name_to_the_register_route()
    {
        var (client, handler) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.OK, TokensJson));
        var tokens = await client.RegisterWithEmailAsync("Ayşe Demir", "ayse@example.com", "correct horse 42", CancellationToken.None);

        Assert.Equal("POST", handler.Last.Method);
        Assert.Equal("/api/auth/email/register", handler.Last.PathAndQuery);
        Assert.Contains("\"email\":\"ayse@example.com\"", handler.Last.Body);
        Assert.Contains("\"password\":\"correct horse 42\"", handler.Last.Body);
        Assert.Contains("\"fullName\":", handler.Last.Body);
        Assert.Equal("h360_a", tokens.AccessToken);
    }

    [Fact]
    public async Task EmailSignIn_posts_to_the_sign_in_route()
    {
        var (client, handler) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.OK, TokensJson));
        await client.SignInWithEmailAsync("ayse@example.com", "correct horse 42", CancellationToken.None);
        Assert.Equal("/api/auth/email/sign-in", handler.Last.PathAndQuery);
        Assert.Equal("""{"email":"ayse@example.com","password":"correct horse 42"}""", handler.Last.Body);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "E-posta veya şifre hatalı.")]
    [InlineData(HttpStatusCode.Conflict, "Bu e-posta ile zaten bir hesap var. Giriş yapın.")]
    public async Task Email_401_and_409_keep_the_server_text(HttpStatusCode status, string detail)
    {
        var (client, _) = Create(_ => FakeHttpMessageHandler.Json(status, $$"""{"title":"x","status":{{(int)status}},"detail":"{{detail}}"}"""));
        var ex = await Assert.ThrowsAsync<ApiSignInException>(() => client.SignInWithEmailAsync("a@example.com", "pw-pw-pw-pw", CancellationToken.None));
        Assert.Equal(detail, ex.Message);
        ex = await Assert.ThrowsAsync<ApiSignInException>(() => client.RegisterWithEmailAsync("Ayşe Demir", "a@example.com", "pw-pw-pw-pw", CancellationToken.None));
        Assert.Equal(detail, ex.Message);
    }

    [Fact]
    public async Task Email_429_is_the_rate_limit_exception_and_400_a_validation_exception()
    {
        var (limited, _) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.TooManyRequests, "{}"));
        await Assert.ThrowsAsync<ApiRateLimitedException>(() => limited.SignInWithEmailAsync("a@example.com", "pw-pw-pw-pw", CancellationToken.None));

        var (invalid, _) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.BadRequest,
            """{"title":"Doğrulama hatası","status":400,"errors":{"password":["Şifre en az 8 karakter olmalı."]}}"""));
        var ex = await Assert.ThrowsAsync<ApiValidationException>(() => invalid.RegisterWithEmailAsync("Ayşe Demir", "a@example.com", "short", CancellationToken.None));
        Assert.Equal("Şifre en az 8 karakter olmalı.", ex.Errors["password"][0]);
    }

    [Fact]
    public async Task RequestCode_posts_the_phone_and_reads_the_wait()
    {
        var (client, handler) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.OK, """{"expiresInSeconds":300,"resendAfterSeconds":30}"""));
        var info = await client.RequestCodeAsync("0555 000 00 00", CancellationToken.None);

        Assert.Equal(new CodeRequestInfo(300, 30), info);
        Assert.Equal("POST", handler.Last.Method);
        Assert.Equal("/api/auth/request-code", handler.Last.PathAndQuery);
        Assert.Equal("""{"phone":"0555 000 00 00"}""", handler.Last.Body);
    }

    [Fact]
    public async Task VerifyCode_posts_phone_and_code_and_reads_the_tokens()
    {
        var (client, handler) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.OK, TokensJson));
        var tokens = await client.VerifyCodeAsync("0555 000 00 00", "123456", CancellationToken.None);

        Assert.Equal("""{"phone":"0555 000 00 00","code":"123456"}""", handler.Last.Body);
        Assert.Equal("h360_a", tokens.AccessToken);
        Assert.Equal("h360_r", tokens.RefreshToken);
        Assert.Equal(AuthUser.ForPhone(7, "+905550000000"), tokens.User);
        Assert.Equal(new DateTimeOffset(2027, 1, 15, 10, 0, 0, TimeSpan.Zero), tokens.RefreshExpiresAt);
    }

    [Fact]
    public async Task Wrong_code_is_a_validation_exception_with_the_server_message()
    {
        var (client, _) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.BadRequest,
            """{"title":"Doğrulama hatası","status":400,"errors":{"code":["Kod hatalı."]}}"""));
        var ex = await Assert.ThrowsAsync<ApiValidationException>(() => client.VerifyCodeAsync("0555 000 00 00", "000000", CancellationToken.None));
        Assert.Equal("Kod hatalı.", ex.Errors["code"][0]);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, typeof(ApiRateLimitedException))]
    [InlineData(HttpStatusCode.ServiceUnavailable, typeof(ApiUnavailableException))]
    [InlineData(HttpStatusCode.Unauthorized, typeof(ApiUnauthorizedException))]
    public async Task RequestCode_maps_other_statuses(HttpStatusCode status, Type expected)
    {
        var (client, _) = Create(_ => FakeHttpMessageHandler.Json(status, "{}"));
        var ex = await Assert.ThrowsAnyAsync<HumanApiException>(() => client.RequestCodeAsync("0555 000 00 00", CancellationToken.None));
        Assert.IsType(expected, ex);
    }

    [Fact]
    public async Task GetMe_reads_the_user_and_elders()
    {
        var (client, handler) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.OK,
            """{"id":7,"fullName":null,"email":null,"phone":"+905550000000","phoneVerified":true,"profileComplete":false,"elders":[{"id":1,"fullName":"Ayşe Demir","role":"Owner"}]}"""));
        var me = await client.GetMeAsync(CancellationToken.None);

        Assert.Equal("/api/me", handler.Last.PathAndQuery);
        Assert.Equal(new ElderSummary(1, "Ayşe Demir", "Owner"), Assert.Single(me.Elders));
    }

    [Fact]
    public async Task SignOut_posts_and_accepts_204_and_surfaces_401_and_network_errors()
    {
        var (ok, handler) = Create(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
        await ok.SignOutAsync(CancellationToken.None);
        Assert.Equal("/api/auth/sign-out", handler.Last.PathAndQuery);

        var (unauthorized, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        await Assert.ThrowsAsync<ApiUnauthorizedException>(() => unauthorized.SignOutAsync(CancellationToken.None));

        var (down, _) = Create(_ => throw new HttpRequestException("offline"));
        await Assert.ThrowsAsync<ApiUnavailableException>(() => down.SignOutAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Forbidden_on_an_elder_is_a_forbidden_exception()
    {
        var (client, _) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.Forbidden, "{}"));
        await Assert.ThrowsAsync<ApiForbiddenException>(() => client.GetElderAsync(2, CancellationToken.None));
    }
}

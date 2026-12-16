using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Human360.Domain.Auth;
using Human360.Infrastructure.Persistence;
using Human360.UnitTests.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Human360.UnitTests.Api;

public sealed class AuthApiTests
{
    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static HttpClient WithToken(WebApplicationFactory<Program> f, string token)
    {
        var c = f.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    // ---- 401 vs 403 --------------------------------------------------------------------------

    [Theory]
    [InlineData("/api/elders/1")]
    [InlineData("/api/elders/1/measurements")]
    [InlineData("/api/elders/1/measurements/1")]
    [InlineData("/api/me")]
    public async Task Protected_get_without_a_token_is_401(string path)
    {
        using var f = TestApi.Create();
        using var client = f.CreateClient();
        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("Bearer", response.Headers.WwwAuthenticate.ToString());
    }

    [Fact]
    public async Task Post_measurement_without_a_token_is_401_and_stores_nothing()
    {
        using var f = TestApi.Create();
        using var client = f.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync(TestApi.Url,
            TestApi.Json("""{"type":"Pulse","value":72,"healthStatus":"Good","note":"anonymous"}"""))).StatusCode);

        using var signed = f.CreateSignedInClient();
        var list = await signed.GetFromJsonAsync<JsonElement>("/api/elders/1/measurements?type=Pulse");
        Assert.DoesNotContain(list.EnumerateArray(), m => m.GetProperty("note").GetString() == "anonymous");
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("h360_notarealtoken")]
    public async Task Bad_token_is_401(string token)
    {
        using var f = TestApi.Create();
        using var client = WithToken(f, token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/elders/1")).StatusCode);
    }

    [Fact]
    public async Task Non_bearer_scheme_is_401()
    {
        using var f = TestApi.Create();
        using var client = f.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", "ZGVtbzpkZW1v");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/elders/1")).StatusCode);
    }

    [Fact]
    public async Task Expired_access_token_is_401_but_refresh_still_works()
    {
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        using var f = TestApi.Create().WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock)));
        using var client = f.CreateClient();
        var session = await f.SignInAsync(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/elders/1")).StatusCode);

        clock.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/elders/1")).StatusCode);

        var refreshed = await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = session.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await Json(refreshed)).GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/elders/1")).StatusCode);
    }

    [Fact]
    public async Task Signed_in_user_without_access_to_an_elder_gets_403_for_every_elder_route()
    {
        using var f = TestApi.Create();
        using var other = f.CreateSignedInClient("0532 123 45 67"); // a different user, no ElderAccess row

        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync("/api/elders/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync("/api/elders/1/measurements")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync("/api/elders/1/measurements/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsync(TestApi.Url, TestApi.Json(TestApi.ValidPulse))).StatusCode);
    }

    [Fact]
    public async Task Forbidden_response_is_the_same_for_an_elder_that_exists_and_one_that_does_not()
    {
        using var f = TestApi.Create();
        using var other = f.CreateSignedInClient("0532 123 45 67");

        var existing = await other.GetAsync("/api/elders/1");
        var missing = await other.GetAsync("/api/elders/424242");
        Assert.Equal(HttpStatusCode.Forbidden, existing.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
        var a = await Json(existing);
        var b = await Json(missing);
        Assert.Equal(a.GetProperty("title").GetString(), b.GetProperty("title").GetString());
        Assert.Equal(a.GetProperty("detail").GetString(), b.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Forbidden_post_does_not_write_into_the_other_elders_history()
    {
        using var f = TestApi.Create();
        using var other = f.CreateSignedInClient("0532 123 45 67");
        await other.PostAsync(TestApi.Url, TestApi.Json("""{"type":"Pulse","value":99,"healthStatus":"Good","note":"intruder"}"""));

        using var owner = f.CreateSignedInClient();
        var list = await owner.GetFromJsonAsync<JsonElement>("/api/elders/1/measurements");
        Assert.DoesNotContain(list.EnumerateArray(), m => m.GetProperty("note").GetString() == "intruder");
    }

    [Fact]
    public async Task Cross_elder_access_is_denied_in_both_directions_and_each_user_reaches_their_own()
    {
        using var f = TestApi.Create();
        using var alice = f.CreateSignedInClient();
        using var bob = f.CreateSignedInClient("0532 123 45 67");

        // A second elder owned by bob only.
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Human360DbContext>();
            db.Elders.Add(new Human360.Domain.Elders.Elder(2, "Mehmet Kaya", new DateOnly(1945, 1, 1)));
            await db.SaveChangesAsync();
            var bobId = db.Users.Single(u => u.PhoneNumber == "+905321234567").Id;
            db.ElderAccesses.Add(new ElderAccess(bobId, 2, ElderRole.Owner, DateTime.UtcNow));
            db.Consents.Add(new Human360.Domain.Consents.Consent(2, Human360.Domain.Consents.ConsentSubject.Elder, null, null, false,
                "v", "h", Human360.Domain.Consents.ConsentPurposes.All, bobId, DateTime.UtcNow));
            await db.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.OK, (await alice.GetAsync("/api/elders/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.GetAsync("/api/elders/2")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.GetAsync("/api/elders/2/measurements")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await bob.GetAsync("/api/elders/2")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.GetAsync("/api/elders/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await bob.PostAsync("/api/elders/2/measurements", TestApi.Json(TestApi.ValidPulse))).StatusCode);

        var me = await bob.GetFromJsonAsync<JsonElement>("/api/me");
        Assert.Equal(new[] { 2 }, me.GetProperty("elders").EnumerateArray().Select(e => e.GetProperty("id").GetInt32()));
    }

    [Fact]
    public async Task Owner_of_the_demo_elder_can_read_and_write()
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/elders/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsync(TestApi.Url, TestApi.Json(TestApi.ValidPulse))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/elders/1/measurements/999999")).StatusCode);
    }

    [Fact]
    public async Task Public_endpoints_need_no_token()
    {
        using var f = TestApi.Create();
        using var client = f.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/measurement-types")).StatusCode);
    }

    [Fact]
    public void Every_elder_route_requires_authorization_so_a_future_route_cannot_be_left_open()
    {
        using var f = TestApi.Create();
        var endpoints = f.Services.GetRequiredService<Microsoft.AspNetCore.Routing.EndpointDataSource>().Endpoints
            .OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/elders", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(endpoints);
        Assert.All(endpoints, e => Assert.NotEmpty(e.Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>()));
    }

    // ---- sign-in flow ------------------------------------------------------------------------

    [Fact]
    public async Task Full_flow_request_verify_use_refresh_sign_out()
    {
        using var f = TestApi.Create();
        using var client = f.CreateClient();

        var request = await client.PostAsJsonAsync("/api/auth/request-code", new { phone = "0555 000 00 00" });
        Assert.Equal(HttpStatusCode.OK, request.StatusCode);
        var requested = await Json(request);
        Assert.Equal(300, requested.GetProperty("expiresInSeconds").GetInt32());

        var verify = await client.PostAsJsonAsync("/api/auth/verify-code", new { phone = "0555 000 00 00", code = f.Sender().LastCode(AuthTestSupport.DemoPhone) });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);
        var tokens = await Json(verify);
        var access = tokens.GetProperty("accessToken").GetString()!;
        var refresh = tokens.GetProperty("refreshToken").GetString()!;
        Assert.Equal("+905550000000", tokens.GetProperty("user").GetProperty("phone").GetString());
        Assert.False(tokens.GetProperty("user").GetProperty("profileComplete").GetBoolean());
        Assert.True(tokens.TryGetProperty("accessExpiresAt", out _));
        Assert.True(tokens.TryGetProperty("refreshExpiresAt", out _));

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", access);
        var me = await Json(await client.GetAsync("/api/me"));
        Assert.Equal(1, me.GetProperty("elders")[0].GetProperty("id").GetInt32());
        Assert.Equal("Ayşe Demir", me.GetProperty("elders")[0].GetProperty("fullName").GetString());
        Assert.Equal("Owner", me.GetProperty("elders")[0].GetProperty("role").GetString());

        var refreshed = await Json(await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = refresh }));
        var access2 = refreshed.GetProperty("accessToken").GetString()!;
        Assert.NotEqual(access, access2);
        Assert.NotEqual(refresh, refreshed.GetProperty("refreshToken").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode); // old access token is gone

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", access2);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/auth/sign-out", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/elders/1")).StatusCode);
        var afterSignOut = await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = refreshed.GetProperty("refreshToken").GetString() });
        Assert.Equal(HttpStatusCode.Unauthorized, afterSignOut.StatusCode);
    }

    [Fact]
    public async Task The_code_is_never_in_the_http_response()
    {
        using var f = TestApi.Create();
        using var client = f.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/request-code", new { phone = "0555 000 00 00" });
        var body = await response.Content.ReadAsStringAsync();
        var code = f.Sender().LastCode(AuthTestSupport.DemoPhone);

        Assert.DoesNotContain(code, body);
        Assert.DoesNotContain("code", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(code, string.Join(";", response.Headers.SelectMany(h => h.Value)));
    }

    [Fact]
    public async Task Invalid_phone_is_400_with_a_Turkish_message()
    {
        using var f = TestApi.Create();
        using var client = f.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/request-code", new { phone = "12" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var msg = (await Json(response)).GetProperty("errors").GetProperty("phone")[0].GetString();
        Assert.Contains("cep telefonu", msg);
    }

    [Fact]
    public async Task Missing_or_empty_body_is_400_not_500()
    {
        using var f = TestApi.Create();
        using var client = f.CreateClient();
        var response = await client.PostAsync("/api/auth/request-code", new StringContent("", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/verify-code", new { })).StatusCode);
    }

    [Fact]
    public async Task Wrong_code_is_400_and_five_wrong_codes_lock_it()
    {
        using var f = TestApi.Create();
        using var client = f.CreateClient();
        await client.PostAsJsonAsync("/api/auth/request-code", new { phone = AuthTestSupport.DemoPhone });
        var right = f.Sender().LastCode(AuthTestSupport.DemoPhone);
        var wrong = right == "000000" ? "111111" : "000000";

        for (var i = 0; i < 5; i++)
        {
            var r = await client.PostAsJsonAsync("/api/auth/verify-code", new { phone = AuthTestSupport.DemoPhone, code = wrong });
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        }
        var late = await client.PostAsJsonAsync("/api/auth/verify-code", new { phone = AuthTestSupport.DemoPhone, code = right });
        Assert.Equal(HttpStatusCode.BadRequest, late.StatusCode);
        Assert.Contains("hatalı deneme", (await Json(late)).GetProperty("errors").GetProperty("code")[0].GetString());
    }

    [Fact]
    public async Task Expired_code_is_400()
    {
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        using var f = TestApi.Create().WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock)));
        using var client = f.CreateClient();
        await client.PostAsJsonAsync("/api/auth/request-code", new { phone = AuthTestSupport.DemoPhone });
        clock.Advance(TimeSpan.FromMinutes(6));
        var r = await client.PostAsJsonAsync("/api/auth/verify-code", new { phone = AuthTestSupport.DemoPhone, code = f.Sender().LastCode(AuthTestSupport.DemoPhone) });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("süresi doldu", (await Json(r)).GetProperty("errors").GetProperty("code")[0].GetString());
    }

    [Fact]
    public async Task Refresh_with_an_unknown_token_is_401_and_reuse_of_an_old_one_kills_the_session()
    {
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        using var f = TestApi.Create().WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock)));
        using var client = f.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = "h360_nope" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/refresh", new { })).StatusCode);

        var session = await f.SignInAsync(client);
        var rotated = await Json(await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = session.RefreshToken }));
        // Inside the 30 s grace window the old token is only refused (a retry after a lost response); later it is theft.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = session.RefreshToken })).StatusCode);
        using var stillFine = WithToken(f, rotated.GetProperty("accessToken").GetString()!);
        Assert.Equal(HttpStatusCode.OK, (await stillFine.GetAsync("/api/me")).StatusCode);
        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = session.RefreshToken })).StatusCode);

        using var withNew = WithToken(f, rotated.GetProperty("accessToken").GetString()!);
        Assert.Equal(HttpStatusCode.Unauthorized, (await withNew.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task Sign_out_requires_a_token()
    {
        using var f = TestApi.Create();
        using var client = f.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/auth/sign-out", null)).StatusCode);
    }

    [Fact]
    public async Task Two_devices_have_separate_sessions()
    {
        using var f = TestApi.Create();
        using var one = f.CreateSignedInClient();
        using var two = f.CreateSignedInClient();
        await one.PostAsync("/api/auth/sign-out", null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await one.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await two.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task Resend_cooldown_gives_429_with_retry_after()
    {
        using var f = TestApi.Create(settings: new Dictionary<string, string> { ["Auth:ResendCooldownSeconds"] = "30" });
        using var client = f.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/request-code", new { phone = AuthTestSupport.DemoPhone })).StatusCode);
        var again = await client.PostAsJsonAsync("/api/auth/request-code", new { phone = AuthTestSupport.DemoPhone });
        Assert.Equal(HttpStatusCode.TooManyRequests, again.StatusCode);
        Assert.True(again.Headers.Contains("Retry-After"));
    }

    [Fact]
    public async Task Per_phone_hourly_limit_gives_429()
    {
        using var f = TestApi.Create(settings: new Dictionary<string, string> { ["Auth:CodesPerPhonePerHour"] = "2" });
        using var client = f.CreateClient();
        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/request-code", new { phone = AuthTestSupport.DemoPhone })).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync("/api/auth/request-code", new { phone = AuthTestSupport.DemoPhone })).StatusCode);
    }

    [Fact]
    public async Task Per_ip_hourly_limit_gives_429_across_phone_numbers()
    {
        using var f = TestApi.Create(settings: new Dictionary<string, string> { ["Auth:CodeRequestsPerIpPerHour"] = "2" });
        using var client = f.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/request-code", new { phone = "0532 000 00 01" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/request-code", new { phone = "0532 000 00 02" })).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync("/api/auth/request-code", new { phone = "0532 000 00 03" })).StatusCode);
    }

    [Fact]
    public async Task Auth_posts_have_their_own_stricter_http_limit()
    {
        using var f = TestApi.Create(settings: new Dictionary<string, string> { ["RateLimiting:AuthPostPermitLimit"] = "3" });
        using var client = f.CreateClient();
        for (var i = 0; i < 3; i++) await client.PostAsJsonAsync("/api/auth/request-code", new { phone = "12" });
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync("/api/auth/request-code", new { phone = "12" })).StatusCode);
    }

    [Fact]
    public async Task Without_a_code_sender_request_code_is_503_and_creates_no_code()
    {
        using var f = TestApi.Create();
        f.Sender().Available = false;
        using var client = f.CreateClient();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync("/api/auth/request-code", new { phone = AuthTestSupport.DemoPhone })).StatusCode);
    }

    [Fact]
    public async Task Outside_development_the_code_sender_is_off_unless_configured()
    {
        // No test sender override here: the real registration decides.
        using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            foreach (var (k, v) in new Dictionary<string, string>
            {
                ["ConnectionStrings:Human360"] = "Host=localhost;Database=human360_test;Username=test",
                ["ConnectionStrings:Human360Password"] = "",
                ["Database:AllowInMemory"] = "true",
                ["Database:StartupTimeoutSeconds"] = "0",
                ["Database:StartupRetryDelaySeconds"] = "0",
                ["Security:RequireHttps"] = "false",
                ["Auth:PhoneSignIn:Enabled"] = "true",
            }) b.UseSetting(k, v);
        });
        using var client = f.CreateClient();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync("/api/auth/request-code", new { phone = AuthTestSupport.DemoPhone })).StatusCode);
    }

    [Fact]
    public async Task In_development_the_code_is_logged_by_the_API_and_not_returned()
    {
        var logs = new List<string>();
        using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            foreach (var (k, v) in new Dictionary<string, string>
            {
                ["ConnectionStrings:Human360"] = "Host=localhost;Database=human360_test;Username=test",
                ["ConnectionStrings:Human360Password"] = "",
                ["Database:AllowInMemory"] = "true",
                ["Database:StartupTimeoutSeconds"] = "0",
                ["Database:StartupRetryDelaySeconds"] = "0",
                ["Auth:ResendCooldownSeconds"] = "0",
            }) b.UseSetting(k, v);
            b.ConfigureTestServices(s => s.AddLogging(l => l.AddProvider(new ListLoggerProvider(logs))));
        });
        using var client = f.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/request-code", new { phone = AuthTestSupport.DemoPhone });

        var line = Assert.Single(logs, l => l.Contains("Sign-in code for"));
        var code = System.Text.RegularExpressions.Regex.Match(line, @"\b\d{6}\b").Value;
        Assert.Equal(6, code.Length);
        Assert.DoesNotContain(code, await response.Content.ReadAsStringAsync());

        var verify = await client.PostAsJsonAsync("/api/auth/verify-code", new { phone = AuthTestSupport.DemoPhone, code });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);
    }

    [Fact]
    public async Task Tokens_are_not_logged()
    {
        var logs = new List<string>();
        using var f = TestApi.Create().WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddLogging(l => l.AddProvider(new ListLoggerProvider(logs)))));
        using var client = f.CreateClient();
        var session = await f.SignInAsync(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        await client.GetAsync("/api/elders/1");
        await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = session.RefreshToken });

        Assert.DoesNotContain(logs, l => l.Contains(session.AccessToken) || l.Contains(session.RefreshToken));
    }

    [Fact]
    public async Task Demo_seed_creates_the_demo_user_with_owner_access_and_is_idempotent()
    {
        using var f = TestApi.Create();
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Human360DbContext>();
        await DemoDataSeeder.SeedAsync(db, DateTime.UtcNow); // second run

        var user = Assert.Single(db.Users);
        Assert.Equal("+905550000000", user.PhoneNumber);
        var access = Assert.Single(db.ElderAccesses);
        Assert.Equal((user.Id, 1, ElderRole.Owner), (access.UserId, access.ElderId, access.Role));
    }

    [Fact]
    public async Task Seeding_an_existing_demo_elder_adds_the_demo_user_afterwards()
    {
        using var f = TestApi.Create(seed: false);
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Human360DbContext>();
        db.Elders.Add(new Human360.Domain.Elders.Elder(1, "Ayşe Demir", new DateOnly(1948, 3, 12)));
        await db.SaveChangesAsync();
        await DemoDataSeeder.SeedAsync(db, DateTime.UtcNow);
        Assert.Single(db.ElderAccesses);
        Assert.Equal(1, db.Elders.Count()); // no second elder
    }
}

internal sealed class ListLoggerProvider(List<string> sink) : Microsoft.Extensions.Logging.ILoggerProvider
{
    public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => new L(sink);
    public void Dispose() { }

    private sealed class L(List<string> sink) : Microsoft.Extensions.Logging.ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (sink) sink.Add(formatter(state, exception));
        }
    }
}

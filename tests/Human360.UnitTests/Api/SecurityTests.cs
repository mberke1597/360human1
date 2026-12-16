using Human360.UnitTests.Auth;
using Microsoft.Extensions.Configuration;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Human360.UnitTests.Api;

/// <summary>Builds the API on InMemory data in the given environment, with overridable settings.</summary>
internal static class TestApi
{
    public static WebApplicationFactory<Program> Create(string environment = "Production",
        IDictionary<string, string>? settings = null, bool seed = true, bool requireHttps = false, bool captureEmail = true)
    {
        var all = new Dictionary<string, string>
        {
            ["ConnectionStrings:Human360"] = "Host=localhost;Database=human360_test;Username=test",
            ["ConnectionStrings:Human360Password"] = "",
            ["Database:StartupTimeoutSeconds"] = "0",
            ["Database:StartupRetryDelaySeconds"] = "0",
            ["Database:AllowInMemory"] = "true",
            ["Demo:Seed"] = seed ? "true" : "false",
            ["Security:RequireHttps"] = requireHttps ? "true" : "false",
            ["Auth:ResendCooldownSeconds"] = "0",
            ["Auth:CodesPerPhonePerHour"] = "1000",
            ["Auth:CodeRequestsPerIpPerHour"] = "1000",
            ["Auth:VerifyAttemptsPerIpPerHour"] = "1000",
            ["Auth:LogCodes"] = "true",
            ["Auth:PhoneSignIn:Enabled"] = "true",
            // Outside Development, logging codes needs an explicit opt-in and a real pepper (startup refuses otherwise).
            ["Auth:AllowLogCodesInProduction"] = "true",
            ["Auth:CodePepper"] = "test-pepper-test-pepper-test-pepper-0123456789",
        };
        foreach (var kv in settings ?? new Dictionary<string, string>()) all[kv.Key] = kv.Value;
        return new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment(environment);
            foreach (var (k, v) in all) b.UseSetting(k, v);
            b.ConfigureTestServices(services =>
            {
                services.AddSingleton<CapturingCodeSender>();
                services.AddSingleton<Human360.Infrastructure.Persistence.IGoogleSigningKeyProvider>(new TestGoogle.KeyProvider());
                if (captureEmail)
                {
                    services.AddSingleton<RecordingEmailSender>();
                    services.AddSingleton<Human360.Application.Abstractions.IEmailCodeSender>(sp => sp.GetRequiredService<RecordingEmailSender>());
                }
                services.AddSingleton<Human360.Application.Abstractions.ICodeSender>(sp => sp.GetRequiredService<CapturingCodeSender>());
            });
        });
    }

    public static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    public const string ValidPulse = """{"type":"Pulse","value":72,"healthStatus":"Good"}""";
    public const string Url = "/api/elders/1/measurements";
}

public sealed class RequestLimitTests
{
    [Fact]
    public async Task Body_over_the_limit_gets_413_with_turkish_problem_details()
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient();
        var big = $$"""{"type":"Pulse","value":72,"healthStatus":"Good","note":"{{new string('a', 70_000)}}"}""";

        var response = await client.PostAsync(TestApi.Url, TestApi.Json(big));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("İstek çok büyük", json.GetProperty("title").GetString());
        Assert.Equal(413, json.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task Limit_is_configurable_and_a_body_below_it_is_still_validated_normally()
    {
        using var f = TestApi.Create(settings: new Dictionary<string, string> { ["Limits:MaxApiBodyBytes"] = "200" });
        using var client = f.CreateSignedInClient();

        Assert.Equal(HttpStatusCode.Created, (await client.PostAsync(TestApi.Url, TestApi.Json(TestApi.ValidPulse))).StatusCode);
        var big = $$"""{"type":"Pulse","value":72,"healthStatus":"Good","note":"{{new string('a', 300)}}"}""";
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.PostAsync(TestApi.Url, TestApi.Json(big))).StatusCode);
    }

    [Fact]
    public async Task Body_of_600_chars_note_is_a_normal_400_not_413()
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient();
        var body = $$"""{"type":"Pulse","value":72,"healthStatus":"Good","note":"{{new string('a', 600)}}"}""";

        var response = await client.PostAsync(TestApi.Url, TestApi.Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Posts_over_the_rate_limit_get_429_with_turkish_problem_details_and_retry_after()
    {
        using var f = TestApi.Create(settings: new Dictionary<string, string> { ["RateLimiting:PostPermitLimit"] = "2" });
        using var client = f.CreateSignedInClient();

        Assert.Equal(HttpStatusCode.Created, (await client.PostAsync(TestApi.Url, TestApi.Json(TestApi.ValidPulse))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsync(TestApi.Url, TestApi.Json(TestApi.ValidPulse))).StatusCode);
        var limited = await client.PostAsync(TestApi.Url, TestApi.Json(TestApi.ValidPulse));

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.Contains("Retry-After"));
        var json = await limited.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Çok fazla istek", json.GetProperty("title").GetString());
        Assert.Equal(429, json.GetProperty("status").GetInt32());
        Assert.Equal("no-store", limited.Headers.CacheControl?.ToString());

        // Reads are not limited.
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/elders/1/measurements")).StatusCode);
    }

    [Fact]
    public async Task Rate_limiting_can_be_disabled_by_configuration()
    {
        using var f = TestApi.Create(settings: new Dictionary<string, string>
        {
            ["RateLimiting:Enabled"] = "false",
            ["RateLimiting:PostPermitLimit"] = "1",
        });
        using var client = f.CreateSignedInClient();

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Created, (await client.PostAsync(TestApi.Url, TestApi.Json(TestApi.ValidPulse))).StatusCode);
    }

    [Fact]
    public async Task Default_limit_allows_normal_use()
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient();
        for (var i = 0; i < 20; i++)
            Assert.Equal(HttpStatusCode.Created, (await client.PostAsync(TestApi.Url, TestApi.Json(TestApi.ValidPulse))).StatusCode);
    }
}

public sealed class SecurityHeaderTests
{
    private static void AssertHeaders(HttpResponseMessage r)
    {
        Assert.Equal("nosniff", r.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", r.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("DENY", r.Headers.GetValues("X-Frame-Options").Single());
        var csp = r.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("default-src 'self'", csp);
        Assert.Contains("frame-ancestors 'none'", csp);
        Assert.DoesNotContain("unsafe-inline", csp);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/js/app.js")]
    [InlineData("/css/app.css")]
    [InlineData("/api/health")]
    [InlineData("/api/elders/1")]
    [InlineData("/api/elders/999")]   // 403 (no access)
    [InlineData("/nope")]             // 404 outside the API
    public async Task Every_response_has_security_headers(string path)
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient();
        AssertHeaders(await client.GetAsync(path));
    }

    [Fact]
    public async Task Error_responses_from_the_exception_handler_keep_the_headers()
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient();
        var response = await client.PostAsync(TestApi.Url, TestApi.Json("{{"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertHeaders(response);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("/api/health")]
    [InlineData("/api/elders/1")]
    [InlineData("/api/elders/1/measurements")]
    [InlineData("/api/measurement-types")]
    [InlineData("/api/elders/999")]
    public async Task Api_responses_are_no_store(string path)
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient();
        var response = await client.GetAsync(path);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Static_files_are_not_marked_no_store()
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient();
        var response = await client.GetAsync("/css/app.css");
        Assert.NotEqual("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Index_html_has_no_inline_script_or_style_that_the_csp_would_block()
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient();
        var html = await client.GetStringAsync("/");

        Assert.DoesNotContain(" style=", html);
        Assert.DoesNotContain("<style", html);
        Assert.DoesNotContain(" onclick=", html);
        Assert.DoesNotContain("javascript:", html);
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html, "<script[^>]*>"))
            Assert.Contains("src=", m.Value);
    }
}

public sealed class TransportTests
{
    [Fact]
    public async Task Development_does_not_redirect_to_https_by_default()
    {
        using var f = TestApi.Create("Development", requireHttps: false);
        using var client = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/health")).StatusCode);
    }

    [Fact]
    public async Task RequireHttps_redirects_http_requests()
    {
        using var f = TestApi.Create(settings: new Dictionary<string, string> { ["https_port"] = "443" }, requireHttps: true);
        using var client = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.TemporaryRedirect, response.StatusCode);
        Assert.StartsWith("https://", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task RequireHttps_sends_hsts_on_https_requests_outside_development()
    {
        using var f = TestApi.Create(settings: new Dictionary<string, string> { ["https_port"] = "443" }, requireHttps: true);
        using var client = f.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://app.example.test"),
        });

        var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.Contains("Strict-Transport-Security"));
    }

    [Fact]
    public async Task RequireHttps_defaults_to_true_in_production_and_false_in_development()
    {
        var prod = SecurityHelper.Settings("Production", null);
        var dev = SecurityHelper.Settings("Development", null);
        Assert.True(prod.RequireHttps);
        Assert.False(dev.RequireHttps);
        Assert.False(SecurityHelper.Settings("Production", "false").RequireHttps);
        await Task.CompletedTask;
    }
}

internal static class SecurityHelper
{
    public static Human360.Api.SecuritySettings Settings(string env, string? requireHttps)
    {
        var data = new Dictionary<string, string?>();
        if (requireHttps is not null) data["Security:RequireHttps"] = requireHttps;
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(data).Build();
        return Human360.Api.SecuritySettings.From(config, env == "Development");
    }
}

public sealed class RequestValidationTests
{
    private static async Task<(HttpStatusCode Status, JsonElement Body)> Post(HttpClient client, string json)
    {
        var r = await client.PostAsync(TestApi.Url, TestApi.Json(json));
        var text = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, text.Length == 0 ? default : JsonSerializer.Deserialize<JsonElement>(text));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task Malformed_json_has_the_same_turkish_errors_body_in_every_environment(string env)
    {
        using var f = TestApi.Create(env);
        using var client = f.CreateSignedInClient();

        var (status, body) = await Post(client, "{{");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("Doğrulama hatası", body.GetProperty("title").GetString());
        Assert.Equal("İstek gövdesi okunamadı. Geçerli bir JSON gönderin.", body.GetProperty("errors").GetProperty("body")[0].GetString());
    }

    [Theory]
    [InlineData("2026-11-23T09:42:00")]
    [InlineData("2026-11-23")]
    [InlineData("1999-12-31T23:59:59Z")]
    [InlineData("0001-01-01T00:00:00Z")]
    public async Task Bad_measuredAt_is_400_on_key_measuredAt(string measuredAt)
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient();

        var (status, body) = await Post(client, $$"""{"type":"Pulse","value":72,"healthStatus":"Good","measuredAt":"{{measuredAt}}"}""");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.NotEmpty(body.GetProperty("errors").GetProperty("measuredAt").EnumerateArray());
    }

    [Theory]
    [InlineData("2026-11-23T09:42:00Z")]
    [InlineData("2026-11-23T12:42:00+03:00")]
    public async Task MeasuredAt_with_offset_is_accepted_over_http(string measuredAt)
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient();

        var (status, body) = await Post(client, $$"""{"type":"Pulse","value":72,"healthStatus":"Good","measuredAt":"{{measuredAt}}"}""");

        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal(DateTime.Parse("2026-11-23T09:42:00Z", null, System.Globalization.DateTimeStyles.AdjustToUniversal), body.GetProperty("measuredAt").GetDateTime());
    }

    [Fact]
    public async Task Note_with_nul_or_bidi_override_is_400_on_key_note()
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient();

        foreach (var note in new[] { "a\\u0000b", "x\\u202Ey", "\\u001b[31m" })
        {
            var (status, body) = await Post(client, $$"""{"type":"Pulse","value":72,"healthStatus":"Good","note":"{{note}}"}""");
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Equal("Not geçersiz kontrol karakterleri içeriyor.", body.GetProperty("errors").GetProperty("note")[0].GetString());
        }
    }

    [Fact]
    public async Task Note_with_newline_and_tab_is_accepted()
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient();
        var (status, _) = await Post(client, """{"type":"Pulse","value":72,"healthStatus":"Good","note":"a\nb\tc\r\n"}""");
        Assert.Equal(HttpStatusCode.Created, status);
    }

    [Theory]
    [InlineData("\"80\"")]
    [InlineData("\"\"")]
    public async Task Numbers_sent_as_strings_are_rejected(string value)
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient();
        var (status, body) = await Post(client, $$"""{"type":"Pulse","value":{{value}},"healthStatus":"Good"}""");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.True(body.GetProperty("errors").TryGetProperty("body", out _));
    }

    [Fact]
    public async Task Secondary_value_as_string_is_rejected()
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient();
        var (status, _) = await Post(client, """{"type":"BloodPressure","value":120,"secondaryValue":"80","healthStatus":"Good"}""");
        Assert.Equal(HttpStatusCode.BadRequest, status);
    }

    [Theory]
    [InlineData("80.00000000001")]                    // 11 fractional digits
    [InlineData("80.0000000000000000000000000001")]   // would be rounded to 80 by the decimal parser
    public async Task Over_precise_numbers_are_rejected_instead_of_rounded(string value)
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient();
        var (status, _) = await Post(client, $$"""{"type":"Pulse","value":{{value}},"healthStatus":"Good"}""");
        Assert.Equal(HttpStatusCode.BadRequest, status);
    }

    [Fact]
    public async Task Plain_numbers_and_trailing_zero_decimals_still_work()
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient();

        Assert.Equal(HttpStatusCode.Created, (await Post(client, """{"type":"Pulse","value":80,"healthStatus":"Good"}""")).Status);
        Assert.Equal(HttpStatusCode.Created, (await Post(client, """{"type":"Pulse","value":80.0,"healthStatus":"Good"}""")).Status);
        Assert.Equal(HttpStatusCode.Created, (await Post(client, """{"type":"Temperature","value":36.6,"healthStatus":"Good"}""")).Status);
        var (status, body) = await Post(client, """{"type":"Pulse","value":80.5,"healthStatus":"Good"}""");
        Assert.Equal(HttpStatusCode.BadRequest, status); // domain rule: whole number
        Assert.True(body.GetProperty("errors").TryGetProperty("value", out _));
    }
}

public sealed class DemoSeedTests
{
    [Fact]
    public async Task Production_with_AllowInMemory_but_without_DemoSeed_starts_empty_and_nobody_has_access()
    {
        using var f = TestApi.Create("Production", seed: false);
        using var client = f.CreateSignedInClient();
        // Nothing seeded: the new user has no elder, so the answer is 403 (never 404 or 200).
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/elders/1")).StatusCode);
    }

    [Fact]
    public async Task Production_with_DemoSeed_true_has_the_demo_data()
    {
        using var f = TestApi.Create("Production", seed: true);
        using var client = f.CreateSignedInClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/elders/1")).StatusCode);
    }

    [Fact]
    public async Task Development_seeds_without_any_setting()
    {
        using var f = TestApi.Create("Development", new Dictionary<string, string> { ["Demo:Seed"] = "" });
        using var client = f.CreateSignedInClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/elders/1")).StatusCode);
    }

    [Theory]
    [InlineData(true, null, true)]
    [InlineData(false, null, false)]
    [InlineData(false, "true", true)]
    [InlineData(false, "TRUE", true)]
    [InlineData(false, "false", false)]
    [InlineData(false, "yes", false)]
    public void ShouldSeedDemoData_rule(bool development, string? setting, bool expected)
    {
        var data = new Dictionary<string, string?>();
        if (setting is not null) data["Demo:Seed"] = setting;
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(data).Build();
        Assert.Equal(expected, Human360.Infrastructure.DependencyInjection.ShouldSeedDemoData(config, development));
    }
}

public sealed class SecurityHelperTests
{
    private static IConfiguration Config(params (string Key, string Value)[] items) =>
        new ConfigurationBuilder().AddInMemoryCollection(items.ToDictionary(i => i.Key, i => (string?)i.Value)).Build();

    [Fact]
    public void RateLimitKey_without_an_address_is_one_shared_bucket()
        => Assert.Equal("unknown", Human360.Api.SecurityMiddleware.RateLimitKey(null));

    [Fact]
    public void RateLimitKey_uses_the_ipv4_address_and_maps_ipv4_mapped_ipv6_to_it()
    {
        var v4 = IPAddress.Parse("203.0.113.7");
        Assert.Equal("203.0.113.7", Human360.Api.SecurityMiddleware.RateLimitKey(v4));
        Assert.Equal("203.0.113.7", Human360.Api.SecurityMiddleware.RateLimitKey(v4.MapToIPv6()));
        Assert.Equal("203.0.113.7", Human360.Api.SecurityMiddleware.RateLimitKey(IPAddress.Parse("::ffff:203.0.113.7")));
    }

    [Fact]
    public void RateLimitKey_groups_ipv6_by_its_64_bit_prefix()
    {
        var a = Human360.Api.SecurityMiddleware.RateLimitKey(IPAddress.Parse("2001:db8:1:2::1"));
        var sameSubnet = Human360.Api.SecurityMiddleware.RateLimitKey(IPAddress.Parse("2001:db8:1:2:ffff:eeee:dddd:cccc"));
        var otherSubnet = Human360.Api.SecurityMiddleware.RateLimitKey(IPAddress.Parse("2001:db8:1:3::1"));

        Assert.Equal(a, sameSubnet);
        Assert.NotEqual(a, otherSubnet);
        Assert.StartsWith("v6:", a);
    }

    [Fact]
    public void RateLimitKey_keeps_ipv4_and_ipv6_buckets_apart()
        => Assert.NotEqual(Human360.Api.SecurityMiddleware.RateLimitKey(IPAddress.Parse("10.0.0.1")),
            Human360.Api.SecurityMiddleware.RateLimitKey(IPAddress.Parse("::1")));

    [Theory]
    [InlineData("https_port", "443", true)]
    [InlineData("HTTPS_PORT", "8443", true)]
    [InlineData("ASPNETCORE_HTTPS_PORT", "8443", true)]
    [InlineData("urls", "http://+:80;https://+:443", true)]
    [InlineData("ASPNETCORE_URLS", "HTTPS://localhost:5001", true)]
    [InlineData("urls", "http://localhost:5080", false)]
    [InlineData("https_port", " ", false)]
    public void HttpsPortConfigured_looks_at_port_settings_and_https_urls(string key, string value, bool expected)
        => Assert.Equal(expected, Human360.Api.SecurityMiddleware.HttpsPortConfigured(Config((key, value))));

    [Fact]
    public void HttpsPortConfigured_is_false_with_no_settings()
        => Assert.False(Human360.Api.SecurityMiddleware.HttpsPortConfigured(Config()));
}

public sealed class HstsAndStrictNumberTests
{
    private static WebApplicationFactoryClientOptions Https() => new()
    {
        AllowAutoRedirect = false,
        BaseAddress = new Uri("https://app.example.test"),
    };

    [Fact]
    public async Task Hsts_is_also_sent_on_error_responses_over_https()
    {
        using var f = TestApi.Create(settings: new Dictionary<string, string> { ["https_port"] = "443" }, requireHttps: true);
        using var client = f.CreateSignedInClient(options: Https());

        var response = await client.PostAsync(TestApi.Url, TestApi.Json("{{")); // goes through the exception handler

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(response.Headers.Contains("Strict-Transport-Security"));
        Assert.True(response.Headers.Contains("X-Content-Type-Options"));
    }

    [Fact]
    public async Task No_hsts_in_development_even_over_https()
    {
        using var f = TestApi.Create("Development", new Dictionary<string, string> { ["https_port"] = "443" }, requireHttps: true);
        using var client = f.CreateClient(Https());

        var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Strict-Transport-Security"));
    }

    private static async Task<HttpStatusCode> Post(HttpClient client, string json) =>
        (await client.PostAsync(TestApi.Url, TestApi.Json(json))).StatusCode;

    [Theory]
    [InlineData("1e2")]
    [InlineData("8E+1")]
    [InlineData("8e1")]
    public async Task Exponent_notation_is_rejected(string value)
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient();
        Assert.Equal(HttpStatusCode.BadRequest,
            await Post(client, $$"""{"type":"Pulse","value":{{value}},"healthStatus":"Good"}"""));
    }

    [Fact]
    public async Task Nullable_decimal_secondary_value_goes_through_the_strict_converter()
    {
        using var f = TestApi.Create();
        using var client = f.CreateSignedInClient();

        Assert.Equal(HttpStatusCode.Created,
            await Post(client, """{"type":"BloodPressure","value":120,"secondaryValue":80,"healthStatus":"Good"}"""));
        Assert.Equal(HttpStatusCode.Created,
            await Post(client, """{"type":"Pulse","value":72,"secondaryValue":null,"healthStatus":"Good"}"""));
        Assert.Equal(HttpStatusCode.BadRequest,   // over-precise
            await Post(client, """{"type":"BloodPressure","value":120,"secondaryValue":80.00000000001,"healthStatus":"Good"}"""));
        Assert.Equal(HttpStatusCode.BadRequest,   // exponent
            await Post(client, """{"type":"BloodPressure","value":120,"secondaryValue":8e1,"healthStatus":"Good"}"""));
        Assert.Equal(HttpStatusCode.BadRequest,   // string
            await Post(client, """{"type":"BloodPressure","value":120,"secondaryValue":"80","healthStatus":"Good"}"""));
    }

    [Fact]
    public async Task Too_large_body_413_has_title_status_and_detail()
    {
        using var f = TestApi.Create(settings: new Dictionary<string, string> { ["Limits:MaxApiBodyBytes"] = "100" });
        using var client = f.CreateSignedInClient();

        var response = await client.PostAsync(TestApi.Url, TestApi.Json($$"""{"note":"{{new string('a', 300)}}"}"""));

        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(413, json.GetProperty("status").GetInt32());
        Assert.Equal("İstek çok büyük", json.GetProperty("title").GetString());
        Assert.Equal("İstek gövdesi izin verilen boyutu aşıyor.", json.GetProperty("detail").GetString());
    }
}

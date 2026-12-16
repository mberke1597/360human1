using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Human360.UnitTests.Api;

/// <summary>HTTP smoke tests in Production on InMemory data: a host-only connection string, no password, and
/// <c>Database:AllowInMemory=true</c>.</summary>
public sealed class ApiSmokeTests : IDisposable
{
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    public ApiSmokeTests()
    {
        _factory = TestApi.Create("Production");
        _client = _factory.CreateSignedInClient();
    }

    private HttpClient Client() => _client;

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task Health_reports_in_memory_provider()
    {
        var json = await Client().GetFromJsonAsync<JsonElement>("/api/health");
        Assert.Equal("ok", json.GetProperty("status").GetString());
        Assert.Equal("InMemory", json.GetProperty("database").GetString());
    }

    [Fact]
    public async Task Elder_1_is_returned()
    {
        var response = await Client().GetAsync("/api/elders/1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Measurement_types_are_returned()
    {
        var json = await Client().GetFromJsonAsync<JsonElement>("/api/measurement-types");
        Assert.True(json.GetArrayLength() > 0);
    }

    [Fact]
    public async Task Invalid_measurement_returns_400_problem_details()
    {
        var response = await Client().PostAsJsonAsync("/api/elders/1/measurements", new { type = "Nope", value = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(400, json.GetProperty("status").GetInt32());
        Assert.True(json.TryGetProperty("errors", out _));
    }

    [Fact]
    public async Task Post_with_clientId_is_idempotent_and_conflicts_on_different_payload()
    {
        var key = Guid.NewGuid();
        var body = new { type = "Pulse", value = 72, healthStatus = "Good", clientId = key };

        var first = await Client().PostAsJsonAsync("/api/elders/1/measurements", body);
        var second = await Client().PostAsJsonAsync("/api/elders/1/measurements", body);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(first.Headers.Location, second.Headers.Location);
        var created = await first.Content.ReadFromJsonAsync<JsonElement>();
        var replayed = await second.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(key, created.GetProperty("clientId").GetGuid());
        Assert.Equal(created.GetProperty("id").GetInt32(), replayed.GetProperty("id").GetInt32());

        var list = await Client().GetFromJsonAsync<JsonElement>("/api/elders/1/measurements?type=Pulse");
        Assert.Equal(1, list.EnumerateArray().Count(m => m.GetProperty("clientId").ValueKind != JsonValueKind.Null
            && m.GetProperty("clientId").GetGuid() == key));

        var conflict = await Client().PostAsJsonAsync("/api/elders/1/measurements",
            new { type = "Pulse", value = 80, healthStatus = "Good", clientId = key });
        Assert.Equal((HttpStatusCode)422, conflict.StatusCode);
        var problem = await conflict.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Bu kayıt kimliği farklı bir ölçüm için kullanılmış.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Post_without_healthStatus_is_201_and_returns_null_then_replays()
    {
        var key = Guid.NewGuid();
        var body = new { type = "Pulse", value = 71, clientId = key };

        var first = await Client().PostAsJsonAsync("/api/elders/1/measurements", body);
        var second = await Client().PostAsJsonAsync("/api/elders/1/measurements", body);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var created = await first.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, created.GetProperty("healthStatus").ValueKind);
        var id = created.GetProperty("id").GetInt32();
        var one = await Client().GetFromJsonAsync<JsonElement>($"/api/elders/1/measurements/{id}");
        Assert.Equal(JsonValueKind.Null, one.GetProperty("healthStatus").ValueKind);
        var listed = await Client().GetFromJsonAsync<JsonElement>("/api/elders/1/measurements");
        Assert.Contains(listed.EnumerateArray(), m => m.GetProperty("id").GetInt32() == id
            && m.GetProperty("healthStatus").ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task Post_with_unknown_healthStatus_returns_400_on_healthStatus()
    {
        var response = await Client().PostAsJsonAsync("/api/elders/1/measurements",
            new { type = "Pulse", value = 71, healthStatus = "Great" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("errors").TryGetProperty("healthStatus", out _));
    }

    [Fact]
    public async Task List_filters_by_from_to_limit_newest_first_with_the_type_filter()
    {
        // Elder 2 does not exist; use elder 1 with readings in the year 2020 so the seeded data (recent) is out of the window.
        foreach (var (at, type, value) in new[]
        {
            ("2020-05-01T08:00:00Z", "Pulse", 70), ("2020-05-02T08:00:00Z", "Pulse", 71),
            ("2020-05-03T08:00:00Z", "Pulse", 72), ("2020-05-03T09:00:00Z", "BloodSugar", 95),
        })
        {
            var r = await Client().PostAsJsonAsync("/api/elders/1/measurements", new { type, value, measuredAt = at });
            Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        }

        // from inclusive, to exclusive; +03:00 offset URL-encoded (%2B)
        var window = await Client().GetFromJsonAsync<JsonElement>(
            "/api/elders/1/measurements?from=2020-05-01T11:00:00%2B03:00&to=2020-05-03T08:00:00Z");
        Assert.Equal([71, 70], window.EnumerateArray().Select(m => m.GetProperty("value").GetInt32()));

        var typed = await Client().GetFromJsonAsync<JsonElement>(
            "/api/elders/1/measurements?type=Pulse&from=2020-05-01T00:00:00Z&to=2021-01-01T00:00:00Z&limit=2");
        Assert.Equal([72, 71], typed.EnumerateArray().Select(m => m.GetProperty("value").GetInt32()));
    }

    [Theory]
    [InlineData("limit=0", "limit")]
    [InlineData("limit=501", "limit")]
    [InlineData("limit=abc", "limit")]
    [InlineData("from=2026-11-23T09:42:00", "from")]
    [InlineData("to=2026-11-23", "to")]
    [InlineData("from=2026-11-23T09:42:00Z&to=2026-11-23T09:42:00Z", "from")]
    [InlineData("from=2026-11-24T09:42:00Z&to=2026-11-23T09:42:00Z", "from")]
    [InlineData("from=2026-11-23T12:42:00+03:00", "from")] // unencoded '+' arrives as a space
    public async Task List_with_bad_query_returns_400_on_the_key(string query, string key)
    {
        var response = await Client().GetAsync("/api/elders/1/measurements?" + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("errors").TryGetProperty(key, out _));
    }

    [Fact]
    public async Task List_without_query_still_works_for_the_web_client()
    {
        var response = await Client().GetAsync("/api/elders/1/measurements");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.InRange(json.GetArrayLength(), 1, 500);
    }

    [Fact]
    public async Task Post_without_clientId_still_works_and_returns_null_clientId()
    {
        var response = await Client().PostAsJsonAsync("/api/elders/1/measurements",
            new { type = "Pulse", value = 70, healthStatus = "Good" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, json.GetProperty("clientId").ValueKind);
    }

    [Fact]
    public async Task Empty_guid_clientId_returns_400_on_clientId()
    {
        var response = await Client().PostAsJsonAsync("/api/elders/1/measurements",
            new { type = "Pulse", value = 70, healthStatus = "Good", clientId = Guid.Empty });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("errors").TryGetProperty("clientId", out _));
    }

    [Fact]
    public async Task Malformed_clientId_returns_400()
    {
        var response = await Client().PostAsJsonAsync("/api/elders/1/measurements",
            new { type = "Pulse", value = 70, healthStatus = "Good", clientId = "not-a-guid" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Blood_pressure_with_systolic_below_diastolic_returns_400_on_secondaryValue()
    {
        var response = await Client().PostAsJsonAsync("/api/elders/1/measurements",
            new { type = "BloodPressure", value = 90, secondaryValue = 150, healthStatus = "Good" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Küçük tansiyon, büyük tansiyondan küçük olmalı.",
            json.GetProperty("errors").GetProperty("secondaryValue")[0].GetString());
    }

    [Fact]
    public async Task Single_measurement_is_returned_by_id()
    {
        var created = await (await Client().PostAsJsonAsync("/api/elders/1/measurements",
            new { type = "Pulse", value = 71, healthStatus = "Good" })).Content.ReadFromJsonAsync<JsonElement>();

        var response = await Client().GetAsync($"/api/elders/1/measurements/{created.GetProperty("id").GetInt32()}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Client().GetAsync("/api/elders/1/measurements/999999")).StatusCode);
    }
}

public sealed class ApiStartupFailureTests
{
    [Fact]
    public void Production_with_no_database_and_no_AllowInMemory_fails_startup()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            foreach (var k in new[] { "ConnectionStrings:Human360", "ConnectionStrings:Human360Password", "Database:AllowInMemory" })
                b.UseSetting(k, "");
        });
        Exception? caught = null;
        try { using var _ = factory.CreateClient(); }
        catch (Exception ex) { caught = ex; }
        Assert.NotNull(caught);
        var found = false;
        for (var e = caught; e is not null; e = e.InnerException)
            found |= e is Human360.Infrastructure.DatabaseUnavailableException;
        Assert.True(found, caught!.ToString());
    }
}

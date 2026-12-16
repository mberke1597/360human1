using System.Net;
using System.Text.Json;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Tests.Support;

namespace Human360.Mobile.Core.Tests.Api;

public sealed class HumanApiClientTests
{
    private const string ElderJson = """{ "id": 1, "fullName": "Ayşe Demir", "birthDate": "1948-03-12", "age": 78 }""";

    private const string TypesJson = """
        [
          { "type": "Pulse", "displayName": "Nabız", "unit": "bpm", "decimals": 0,
            "normalMin": 60, "normalMax": 100, "inputMin": 20, "inputMax": 250,
            "hasSecondary": false, "secondary": null },
          { "type": "BloodPressure", "displayName": "Tansiyon", "unit": "mmHg", "decimals": 0,
            "normalMin": 90, "normalMax": 140, "inputMin": 50, "inputMax": 300,
            "hasSecondary": true,
            "secondary": { "label": "Küçük tansiyon", "normalMin": 60, "normalMax": 90, "inputMin": 30, "inputMax": 200 } },
          { "type": "BloodSugar", "displayName": "Kan şekeri", "unit": "mg/dL", "decimals": 0,
            "normalMin": 70, "normalMax": 140, "inputMin": 20, "inputMax": 600,
            "hasSecondary": false, "secondary": null },
          { "type": "Temperature", "displayName": "Ateş", "unit": "°C", "decimals": 1,
            "normalMin": 36.0, "normalMax": 37.5, "inputMin": 30, "inputMax": 45,
            "hasSecondary": false, "secondary": null }
        ]
        """;

    private const string MeasurementJson = """
        { "id": 12, "elderId": 1, "type": "Pulse", "value": 118, "secondaryValue": null,
          "unit": "bpm", "healthStatus": "Fair", "note": "Merdiven sonrası",
          "measuredAt": "2026-11-23T09:42:00Z", "isOutOfRange": true }
        """;

    private const string ValidationJson = """
        { "title": "Doğrulama hatası", "status": 400,
          "errors": { "value": ["Nabız 20 ile 250 bpm arasında olmalı."] } }
        """;

    private static (HumanApiClient Client, FakeHttpMessageHandler Handler) Create(
        Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new FakeHttpMessageHandler(respond);
        var http = new HttpClient(handler) { BaseAddress = new Uri(ApiOptions.EmulatorBaseUrl) };
        return (new HumanApiClient(http), handler);
    }

    private static HttpResponseMessage Ok(string json) => FakeHttpMessageHandler.Json(HttpStatusCode.OK, json);

    [Fact]
    public async Task GetElder_deserializes_the_contract_example()
    {
        var (client, handler) = Create(_ => Ok(ElderJson));

        var elder = await client.GetElderAsync(1, CancellationToken.None);

        Assert.Equal(new Elder(1, "Ayşe Demir", new DateOnly(1948, 3, 12), 78), elder);
        Assert.Equal("/api/elders/1", handler.Last.PathAndQuery);
    }

    [Fact]
    public async Task GetMeasurementTypes_deserializes_all_four_in_contract_order()
    {
        var (client, handler) = Create(_ => Ok(TypesJson));

        var types = await client.GetMeasurementTypesAsync(CancellationToken.None);

        Assert.Equal("/api/measurement-types", handler.Last.PathAndQuery);
        Assert.Equal(TestData.Types, types);
        Assert.Equal(new SecondaryRange("Küçük tansiyon", 60, 90, 30, 200), types[1].Secondary);
        Assert.Equal(36.0m, types[3].NormalMin);
    }

    [Fact]
    public async Task GetMeasurements_with_type_sends_type_query_and_deserializes()
    {
        var (client, handler) = Create(_ => Ok($"[{MeasurementJson}]"));

        var items = await client.GetMeasurementsAsync(1, MeasurementType.Pulse, CancellationToken.None);

        Assert.Equal("/api/elders/1/measurements?type=Pulse", handler.Last.PathAndQuery);
        var m = Assert.Single(items);
        Assert.Equal(12, m.Id);
        Assert.Equal(MeasurementType.Pulse, m.Type);
        Assert.Equal(118m, m.Value);
        Assert.Null(m.SecondaryValue);
        Assert.Equal(HealthStatus.Fair, m.HealthStatus);
        Assert.Equal("Merdiven sonrası", m.Note);
        Assert.Equal(new DateTimeOffset(2026, 11, 23, 9, 42, 0, TimeSpan.Zero), m.MeasuredAt);
        Assert.True(m.IsOutOfRange);
    }

    [Fact]
    public async Task GetMeasurements_without_type_has_no_query()
    {
        var (client, handler) = Create(_ => Ok("[]"));

        await client.GetMeasurementsAsync(1, null, CancellationToken.None);

        Assert.Equal("/api/elders/1/measurements", handler.Last.PathAndQuery);
    }

    [Fact]
    public async Task GetMeasurements_sends_from_to_limit_as_utc_and_invariant()
    {
        var (client, handler) = Create(_ => Ok("[]"));
        var from = new DateTimeOffset(2026, 11, 17, 3, 0, 0, TimeSpan.FromHours(3));

        await client.GetMeasurementsAsync(
            1, MeasurementType.Pulse, CancellationToken.None, from, from.AddDays(7), 1);

        Assert.Equal(
            "/api/elders/1/measurements?type=Pulse&from=2026-11-17T00:00:00Z&to=2026-11-24T00:00:00Z&limit=1",
            handler.Last.PathAndQuery);
    }

    [Fact]
    public async Task AddMeasurement_posts_camelCase_with_string_enums_and_null_measuredAt()
    {
        var (client, handler) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.Created, MeasurementJson));
        var request = new AddMeasurementRequest(
            MeasurementType.Pulse, 118, null, HealthStatus.Fair, "Merdiven sonrası", null);

        var saved = await client.AddMeasurementAsync(1, request, CancellationToken.None);

        Assert.Equal(HttpMethod.Post.Method, handler.Last.Method);
        Assert.Equal("/api/elders/1/measurements", handler.Last.PathAndQuery);

        using var doc = JsonDocument.Parse(handler.Last.Body!);
        var root = doc.RootElement;
        Assert.Equal(
            new[] { "type", "value", "secondaryValue", "healthStatus", "note", "measuredAt", "clientId" },
            root.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal("Pulse", root.GetProperty("type").GetString());
        Assert.Equal(118, root.GetProperty("value").GetDecimal());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("secondaryValue").ValueKind);
        Assert.Equal("Fair", root.GetProperty("healthStatus").GetString());
        Assert.Equal("Merdiven sonrası", root.GetProperty("note").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("measuredAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("clientId").ValueKind);

        Assert.Equal(12, saved.Id);
    }

    [Fact]
    public async Task AddMeasurement_without_health_status_posts_JSON_null_and_reads_null_back()
    {
        const string json = """
            { "id": 13, "elderId": 1, "type": "Pulse", "value": 72, "secondaryValue": null,
              "unit": "bpm", "healthStatus": null, "note": null,
              "measuredAt": "2026-11-23T09:42:00Z", "isOutOfRange": false }
            """;
        var (client, handler) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.Created, json));
        var request = new AddMeasurementRequest(MeasurementType.Pulse, 72, null, null, null, null);

        var saved = await client.AddMeasurementAsync(1, request, CancellationToken.None);

        using var doc = JsonDocument.Parse(handler.Last.Body!);
        Assert.True(doc.RootElement.TryGetProperty("healthStatus", out var status));
        Assert.Equal(JsonValueKind.Null, status.ValueKind);
        Assert.Null(saved.HealthStatus);
    }

    [Fact]
    public async Task AddMeasurement_sends_clientId_and_reads_it_back()
    {
        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        var (client, handler) = Create(_ => FakeHttpMessageHandler.Json(
            HttpStatusCode.Created, MeasurementJson.Replace("\"id\"", $"\"clientId\": \"{id}\", \"id\"")));
        var request = new AddMeasurementRequest(
            MeasurementType.Pulse, 118, null, HealthStatus.Fair, null, null, id);

        var saved = await client.AddMeasurementAsync(1, request, CancellationToken.None);

        using var doc = JsonDocument.Parse(handler.Last.Body!);
        Assert.Equal(id.ToString(), doc.RootElement.GetProperty("clientId").GetString());
        Assert.Equal(id, saved.ClientId);
    }

    [Fact]
    public async Task AddMeasurement_422_throws_conflict_with_server_detail()
    {
        const string json = """
            { "title": "Kayıt kimliği çakışması", "status": 422,
              "detail": "Bu kayıt kimliği farklı bir ölçüm için kullanılmış." }
            """;
        var (client, _) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.UnprocessableEntity, json));
        var request = new AddMeasurementRequest(MeasurementType.Pulse, 1, null, HealthStatus.Good, null, null, Guid.NewGuid());

        var ex = await Assert.ThrowsAsync<ApiConflictException>(
            () => client.AddMeasurementAsync(1, request, CancellationToken.None));

        Assert.Equal("Kaydedilemedi, lütfen tekrar deneyin.", ex.Message);
        Assert.Equal("Bu kayıt kimliği farklı bir ölçüm için kullanılmış.", ex.Detail);
    }

    [Fact]
    public async Task AddMeasurement_503_throws_retryable_with_turkish_message()
    {
        var (client, _) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.ServiceUnavailable, "{}"));
        var request = new AddMeasurementRequest(MeasurementType.Pulse, 1, null, HealthStatus.Good, null, null, Guid.NewGuid());

        var ex = await Assert.ThrowsAsync<ApiRetryableException>(
            () => client.AddMeasurementAsync(1, request, CancellationToken.None));

        Assert.Equal("Sunucu şu anda kaydedemedi, tekrar deneyin.", ex.Message);
    }

    [Fact]
    public async Task AddMeasurement_sends_measuredAt_as_utc_iso_string_when_given()
    {
        var (client, handler) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.Created, MeasurementJson));
        var request = new AddMeasurementRequest(
            MeasurementType.Temperature, 36.8m, null, HealthStatus.Good, null,
            new DateTimeOffset(2026, 11, 23, 9, 42, 0, TimeSpan.Zero));

        await client.AddMeasurementAsync(1, request, CancellationToken.None);

        using var doc = JsonDocument.Parse(handler.Last.Body!);
        Assert.Equal("2026-11-23T09:42:00Z", doc.RootElement.GetProperty("measuredAt").GetString());
        Assert.Equal(36.8m, doc.RootElement.GetProperty("value").GetDecimal());
    }

    [Fact]
    public async Task AddMeasurement_400_throws_validation_exception_with_camelCase_keys()
    {
        var (client, _) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.BadRequest, ValidationJson));
        var request = new AddMeasurementRequest(MeasurementType.Pulse, 500, null, HealthStatus.Good, null, null);

        var ex = await Assert.ThrowsAsync<ApiValidationException>(
            () => client.AddMeasurementAsync(1, request, CancellationToken.None));

        Assert.Equal("Doğrulama hatası", ex.Title);
        Assert.Equal(new[] { "Nabız 20 ile 250 bpm arasında olmalı." }, ex.Errors["value"]);
    }

    [Fact]
    public async Task Validation_keys_from_PascalCase_or_json_path_are_normalised()
    {
        const string json = """
            { "title": "Doğrulama hatası", "status": 400,
              "errors": { "$.SecondaryValue": ["Küçük tansiyon zorunlu."], "Value": ["Hata 1."], "request.value": ["Hata 2."] } }
            """;
        var (client, _) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.BadRequest, json));
        var request = new AddMeasurementRequest(MeasurementType.Pulse, 1, null, HealthStatus.Good, null, null);

        var ex = await Assert.ThrowsAsync<ApiValidationException>(
            () => client.AddMeasurementAsync(1, request, CancellationToken.None));

        Assert.Equal(new[] { "Küçük tansiyon zorunlu." }, ex.Errors["secondaryValue"]);
        Assert.Equal(new[] { "Hata 1.", "Hata 2." }, ex.Errors["value"]);
    }

    [Fact]
    public async Task Status_404_throws_not_found()
    {
        var (client, _) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.NotFound, "{\"status\":404}"));

        await Assert.ThrowsAsync<ApiNotFoundException>(() => client.GetElderAsync(99, CancellationToken.None));
    }

    [Fact]
    public async Task Other_status_throws_unavailable()
    {
        var (client, _) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.Conflict, "{}"));

        var ex = await Assert.ThrowsAsync<ApiUnavailableException>(() => client.GetElderAsync(1, CancellationToken.None));
        Assert.Equal("Sunucuya ulaşılamıyor.", ex.Message);
    }

    [Fact]
    public async Task Network_failure_throws_unavailable_with_inner_exception()
    {
        var network = new HttpRequestException("connection refused");
        var (client, _) = Create(_ => throw network);

        var ex = await Assert.ThrowsAsync<ApiUnavailableException>(() => client.GetElderAsync(1, CancellationToken.None));
        Assert.Equal("Sunucuya ulaşılamıyor.", ex.Message);
        Assert.Same(network, ex.InnerException);
    }

    [Fact]
    public async Task Timeout_not_caused_by_caller_throws_unavailable()
    {
        var (client, _) = Create(_ => throw new TaskCanceledException("timeout"));

        await Assert.ThrowsAsync<ApiUnavailableException>(() => client.GetElderAsync(1, CancellationToken.None));
    }

    [Fact]
    public async Task Caller_cancellation_is_not_reported_as_unavailable()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var (client, _) = Create(_ => throw new TaskCanceledException("cancelled"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GetElderAsync(1, cts.Token));
    }

    [Fact]
    public async Task GetHealth_returns_database_provider()
    {
        var (client, handler) = Create(_ => Ok("{\"status\":\"ok\",\"database\":\"inmemory\"}"));

        var database = await client.GetHealthAsync(CancellationToken.None);

        Assert.Equal("inmemory", database);
        Assert.Equal("/api/health", handler.Last.PathAndQuery);
    }

    [Fact]
    public async Task Success_with_html_body_throws_unavailable()
    {
        var (client, _) = Create(_ => FakeHttpMessageHandler.Html(HttpStatusCode.OK, "<html>proxy</html>"));

        var ex = await Assert.ThrowsAsync<ApiUnavailableException>(() => client.GetElderAsync(1, CancellationToken.None));
        Assert.Equal("Sunucuya ulaşılamıyor.", ex.Message);
    }

    [Fact]
    public async Task Bad_request_with_html_body_still_throws_validation_with_fallback_title()
    {
        var (client, _) = Create(_ => FakeHttpMessageHandler.Html(HttpStatusCode.BadRequest, "<html>bad</html>"));
        var request = new AddMeasurementRequest(MeasurementType.Pulse, 1, null, HealthStatus.Good, null, null);

        var ex = await Assert.ThrowsAsync<ApiValidationException>(
            () => client.AddMeasurementAsync(1, request, CancellationToken.None));

        Assert.Equal("Doğrulama hatası", ex.Title);
        Assert.Empty(ex.Errors);
    }

    [Fact]
    public async Task Client_without_base_address_throws_unavailable()
    {
        var handler = new FakeHttpMessageHandler(_ => Ok(ElderJson));
        var client = new HumanApiClient(new HttpClient(handler)); // relative path, no BaseAddress

        await Assert.ThrowsAsync<ApiUnavailableException>(() => client.GetElderAsync(1, CancellationToken.None));
    }

    private static AddMeasurementRequest SaveRequest() =>
        new(MeasurementType.Pulse, 1, null, HealthStatus.Good, null, null, Guid.NewGuid());

    private const string ConflictFallbackDetail = "Bu kayıt kimliği farklı bir ölçüm için kullanılmış.";

    [Theory]
    [InlineData("")]
    [InlineData("<html>oops</html>")]
    [InlineData("{ \"title\": \"Kayıt kimliği çakışması\", \"detail\": \"  \" }")]
    public async Task AddMeasurement_422_with_unusable_body_uses_the_fallback_detail(string body)
    {
        var (client, _) = Create(_ => body.StartsWith('<')
            ? FakeHttpMessageHandler.Html(HttpStatusCode.UnprocessableEntity, body)
            : FakeHttpMessageHandler.Json(HttpStatusCode.UnprocessableEntity, body));

        var ex = await Assert.ThrowsAsync<ApiConflictException>(
            () => client.AddMeasurementAsync(1, SaveRequest(), CancellationToken.None));

        Assert.Equal(ConflictFallbackDetail, ex.Detail);
        Assert.Equal("Kaydedilemedi, lütfen tekrar deneyin.", ex.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, typeof(ApiUnauthorizedException), "Oturumunuzun süresi doldu, lütfen tekrar giriş yapın.")]
    [InlineData(HttpStatusCode.Forbidden, typeof(ApiForbiddenException), "Bu işlem için yetkiniz yok.")]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, typeof(ApiPayloadTooLargeException), "Gönderilen veri çok büyük.")]
    [InlineData(HttpStatusCode.TooManyRequests, typeof(ApiRateLimitedException), "Çok fazla istek gönderildi, biraz sonra tekrar deneyin.")]
    [InlineData(HttpStatusCode.InternalServerError, typeof(ApiServerErrorException), "Sunucuda bir hata oluştu, tekrar deneyin.")]
    [InlineData(HttpStatusCode.BadGateway, typeof(ApiServerErrorException), "Sunucuda bir hata oluştu, tekrar deneyin.")]
    public async Task Status_codes_map_to_distinct_errors_on_save_and_read(HttpStatusCode status, Type expected, string message)
    {
        var (client, _) = Create(_ => FakeHttpMessageHandler.Json(status, "{}"));

        var onSave = await Assert.ThrowsAnyAsync<HumanApiException>(
            () => client.AddMeasurementAsync(1, SaveRequest(), CancellationToken.None));
        var onRead = await Assert.ThrowsAnyAsync<HumanApiException>(
            () => client.GetElderAsync(1, CancellationToken.None));

        Assert.IsType(expected, onSave);
        Assert.IsType(expected, onRead);
        Assert.Equal(message, onSave.Message);
    }

    [Fact]
    public async Task Read_503_is_unavailable_not_the_save_message()
    {
        var (client, _) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.ServiceUnavailable, "{}"));

        var ex = await Assert.ThrowsAsync<ApiUnavailableException>(
            () => client.GetMeasurementsAsync(1, null, CancellationToken.None));

        Assert.Equal("Sunucuya ulaşılamıyor.", ex.Message);
    }
}

using System.Net;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Tests.Support;

namespace Human360.Mobile.Core.Tests.Api;

public sealed class ConsentApiTests
{
    private static (HumanApiClient Client, FakeHttpMessageHandler Handler) Create(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new FakeHttpMessageHandler(respond);
        return (new HumanApiClient(new HttpClient(handler) { BaseAddress = new Uri(ApiOptions.EmulatorBaseUrl) }), handler);
    }

    private const string ConsentJson = """
        { "id": 3, "elderId": 5, "subject": "LegalRepresentative", "representativeName": "Can Demir", "representativeRelation": "Oğlu",
          "attestationConfirmed": true, "noticeVersion": "v1", "noticeHash": "h", "purposes": ["health-data-processing","transfer-abroad"],
          "status": "Withdrawn", "givenAt": "2026-12-16T09:00:00Z", "givenByUserId": 7, "withdrawnAt": "2026-12-17T09:00:00Z" }
        """;

    [Fact]
    public async Task GetElders_reads_the_list_with_consent_status()
    {
        var (client, handler) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.OK,
            """
            [ { "id": 1, "displayName": "Ayşe Demir", "birthYear": 1948, "role": "Owner", "consentStatus": "Active" },
              { "id": 2, "displayName": "Hasan", "birthYear": null, "role": "Owner", "consentStatus": "Withdrawn" } ]
            """));

        var elders = await client.GetEldersAsync(CancellationToken.None);

        Assert.Equal("/api/elders", handler.Last.PathAndQuery);
        Assert.Equal(new ElderListItem(1, "Ayşe Demir", 1948, "Owner", ElderConsentStatus.Active), elders[0]);
        Assert.Null(elders[1].BirthYear);
        Assert.Equal(ElderConsentStatus.Withdrawn, elders[1].ConsentStatus);
    }

    [Fact]
    public async Task GetElder_without_birth_date_and_age_has_nulls()
    {
        var (client, _) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.OK, """{ "id": 4, "fullName": "Hasan" }"""));

        var elder = await client.GetElderAsync(4, CancellationToken.None);

        Assert.Null(elder.BirthDate);
        Assert.Null(elder.Age);
        Assert.Equal(string.Empty, elder.AgeText);
    }

    [Fact]
    public async Task CreateElder_posts_the_name_and_birth_year()
    {
        var (client, handler) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.Created,
            """{ "id": 5, "displayName": "Hasan Kaya", "birthYear": 1945, "role": "Owner", "consentStatus": "None" }"""));

        var created = await client.CreateElderAsync(new CreateElderRequest("Hasan Kaya", 1945), CancellationToken.None);

        Assert.Equal("POST", handler.Last.Method);
        Assert.Equal("/api/elders", handler.Last.PathAndQuery);
        Assert.Contains("\"displayName\":\"Hasan Kaya\"", handler.Last.Body);
        Assert.Contains("\"birthYear\":1945", handler.Last.Body);
        Assert.Equal(ElderConsentStatus.None, created.ConsentStatus);
    }

    [Fact]
    public async Task CreateElder_400_throws_validation_with_the_field()
    {
        var (client, _) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.BadRequest,
            """{ "title": "Doğrulama hatası", "errors": { "displayName": ["Ad yazılmalıdır."] } }"""));

        var ex = await Assert.ThrowsAsync<ApiValidationException>(() => client.CreateElderAsync(new CreateElderRequest("", null), CancellationToken.None));
        Assert.Equal("Ad yazılmalıdır.", ex.Errors["displayName"][0]);
    }

    [Fact]
    public async Task RenameElder_patches_the_name()
    {
        var (client, handler) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.OK, """{ "id": 5, "fullName": "Hasan Amca" }"""));

        var elder = await client.RenameElderAsync(5, "Hasan Amca", CancellationToken.None);

        Assert.Equal("PATCH", handler.Last.Method);
        Assert.Equal("/api/elders/5", handler.Last.PathAndQuery);
        Assert.Equal("""{"displayName":"Hasan Amca"}""", handler.Last.Body);
        Assert.Equal("Hasan Amca", elder.FullName);
    }

    [Fact]
    public async Task GetCurrentNotice_reads_version_hash_text_and_draft_flag()
    {
        var (client, handler) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.OK,
            """{ "version": "v1", "hash": "abc", "text": "TASLAK ...", "isDraft": true }"""));

        var notice = await client.GetCurrentNoticeAsync(CancellationToken.None);

        Assert.Equal("/api/notices/current", handler.Last.PathAndQuery);
        Assert.Equal(new Notice("v1", "abc", "TASLAK ...", true), notice);
    }

    [Fact]
    public async Task RecordConsent_sends_the_contract_body()
    {
        var (client, handler) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.Created, ConsentJson));

        var record = await client.RecordConsentAsync(5,
            new RecordConsentRequest(ConsentSubject.LegalRepresentative, "v1", "abc", true, ConsentPurposes.Both, "Can Demir", "Oğlu", true),
            CancellationToken.None);

        Assert.Equal("/api/elders/5/consents", handler.Last.PathAndQuery);
        Assert.Contains("\"subject\":\"LegalRepresentative\"", handler.Last.Body);
        Assert.Contains("\"noticeVersion\":\"v1\"", handler.Last.Body);
        Assert.Contains("\"noticeHash\":\"abc\"", handler.Last.Body);
        Assert.Contains("\"noticeAcknowledged\":true", handler.Last.Body);
        Assert.Contains("\"purposes\":[\"health-data-processing\",\"transfer-abroad\"]", handler.Last.Body);
        Assert.Contains("\"attestationConfirmed\":true", handler.Last.Body);
        Assert.Equal(3, record.Id);
        Assert.Equal(ConsentRecordStatus.Withdrawn, record.Status);
        Assert.NotNull(record.WithdrawnAt);
    }

    [Fact]
    public async Task Notice_consent_text_is_read_and_echoed_in_the_consent()
    {
        var (client, handler) = Create(req => req.RequestUri!.AbsolutePath.EndsWith("/consents")
            ? FakeHttpMessageHandler.Json(HttpStatusCode.Created, ConsentJson)
            : FakeHttpMessageHandler.Json(HttpStatusCode.OK,
                """{ "version": "v1", "hash": "abc", "text": "T", "isDraft": true, "consentText": { "version": "c1", "hash": "ch1", "statement": "S", "purposes": [] } }"""));

        var notice = await client.GetCurrentNoticeAsync(CancellationToken.None);
        Assert.Equal(new NoticeConsentText("c1", "ch1"), notice.ConsentText);

        await client.RecordConsentAsync(5,
            new RecordConsentRequest(ConsentSubject.Elder, "v1", "abc", true, ConsentPurposes.Both, null, null, null,
                notice.ConsentText!.Version, notice.ConsentText.Hash),
            CancellationToken.None);
        Assert.Contains("\"consentTextVersion\":\"c1\"", handler.Last.Body);
        Assert.Contains("\"consentTextHash\":\"ch1\"", handler.Last.Body);
    }

    [Fact]
    public async Task GetConsents_and_withdraw_use_the_contract_paths()
    {
        var (client, handler) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.OK, $"[{ConsentJson}]"));
        var list = await client.GetConsentsAsync(5, CancellationToken.None);
        Assert.Equal("/api/elders/5/consents", handler.Last.PathAndQuery);
        Assert.Single(list);

        var (client2, handler2) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.OK, ConsentJson));
        await client2.WithdrawConsentAsync(5, 3, CancellationToken.None);
        Assert.Equal("POST", handler2.Last.Method);
        Assert.Equal("/api/elders/5/consents/3/withdraw", handler2.Last.PathAndQuery);
    }

    [Fact]
    public async Task Posting_a_measurement_without_consent_409_throws_consent_required()
    {
        var (client, _) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.Conflict,
            """{ "title": "Rıza gerekli", "status": 409, "detail": "Önce kişinin açık rızası alınmalı." }"""));

        var ex = await Assert.ThrowsAsync<ApiConsentRequiredException>(() => client.AddMeasurementAsync(
            5, new AddMeasurementRequest(MeasurementType.Pulse, 70, null, null, null, null), CancellationToken.None));
        Assert.Equal("Önce kişinin açık rızası alınmalı.", ex.Message);
    }
}

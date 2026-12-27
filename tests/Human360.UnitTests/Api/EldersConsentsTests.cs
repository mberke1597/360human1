using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Human360.Application.Consents;
using Human360.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Human360.UnitTests.Api;

/// <summary>P3: several elders, notice, consent records and the write gate, over HTTP on InMemory.</summary>
public sealed class EldersConsentsTests : IDisposable
{
    private const string OtherPhone = "+905551112233";
    private readonly WebApplicationFactory<Program> _f = TestApi.Create("Production");
    private readonly HttpClient _a;
    private readonly HttpClient _b;

    public EldersConsentsTests()
    {
        _a = _f.CreateSignedInClient();
        _b = _f.CreateSignedInClient(OtherPhone);
    }

    public void Dispose() { _a.Dispose(); _b.Dispose(); _f.Dispose(); }

    private static object ElderConsent(params string[] purposes) => new
    {
        subject = "Elder", noticeVersion = Notice.CurrentVersion, noticeHash = Notice.Hash, noticeAcknowledged = true,
        consentTextVersion = ConsentText.CurrentVersion, consentTextHash = ConsentText.Hash,
        purposes = purposes.Length == 0 ? new[] { "health-data-processing", "transfer-abroad" } : purposes,
    };

    private static async Task<int> CreateElder(HttpClient c, string name = "Hasan Kaya", int? year = 1945)
    {
        var r = await c.PostAsJsonAsync("/api/elders", new { displayName = name, birthYear = year });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private static object Pulse(Guid? key = null) => new { type = "Pulse", value = 72, clientId = key ?? Guid.NewGuid() };

    [Fact]
    public async Task Created_elder_is_owned_by_creator_and_listed_only_for_them()
    {
        var id = await CreateElder(_a);

        var mine = await _a.GetFromJsonAsync<JsonElement>("/api/elders");
        var item = mine.EnumerateArray().Single(e => e.GetProperty("id").GetInt32() == id);
        Assert.Equal("Owner", item.GetProperty("role").GetString());
        Assert.Equal("None", item.GetProperty("consentStatus").GetString());
        Assert.Equal(1945, item.GetProperty("birthYear").GetInt32());
        Assert.Contains(mine.EnumerateArray(), e => e.GetProperty("id").GetInt32() == 1); // the demo elder

        var theirs = await _b.GetFromJsonAsync<JsonElement>("/api/elders");
        Assert.Equal(0, theirs.GetArrayLength());
    }

    [Fact]
    public async Task Elder_requires_auth_and_valid_body()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _f.CreateClient().PostAsJsonAsync("/api/elders", new { displayName = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _f.CreateClient().GetAsync("/api/elders")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _a.PostAsJsonAsync("/api/elders", new { displayName = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _a.PostAsJsonAsync("/api/elders", new { displayName = "Ali", birthYear = 1850 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _a.PostAsJsonAsync("/api/elders", new { displayName = new string('a', 201) })).StatusCode);
    }

    [Fact]
    public async Task Elder_without_birth_year_is_accepted_and_omits_age()
    {
        var id = await CreateElder(_a, "Fatma", null);
        var json = await _a.GetFromJsonAsync<JsonElement>($"/api/elders/{id}");
        Assert.Equal("Fatma", json.GetProperty("fullName").GetString());
        Assert.False(json.TryGetProperty("age", out _));
    }

    [Fact]
    public async Task Other_users_get_403_on_every_elder_route_and_cannot_rename()
    {
        var id = await CreateElder(_a);
        foreach (var path in new[] { $"/api/elders/{id}", $"/api/elders/{id}/consents", $"/api/elders/{id}/measurements" })
            Assert.Equal(HttpStatusCode.Forbidden, (await _b.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _b.PostAsJsonAsync($"/api/elders/{id}/consents", ElderConsent())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _b.PostAsync($"/api/elders/{id}/consents/1/withdraw", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _b.PatchAsJsonAsync($"/api/elders/{id}", new { displayName = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _b.PostAsJsonAsync($"/api/elders/{id}/measurements", Pulse())).StatusCode);
    }

    [Fact]
    public async Task Rename_changes_the_name()
    {
        var id = await CreateElder(_a);
        var r = await _a.PatchAsJsonAsync($"/api/elders/{id}", new { displayName = "  Hasan Amca " });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Hasan Amca", (await _a.GetFromJsonAsync<JsonElement>($"/api/elders/{id}")).GetProperty("fullName").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await _a.PatchAsJsonAsync($"/api/elders/{id}", new { displayName = "" })).StatusCode);
    }

    [Fact]
    public async Task Notice_is_public_versioned_hashed_and_has_no_placeholders()
    {
        var json = await _f.CreateClient().GetFromJsonAsync<JsonElement>("/api/notices/current");
        Assert.Equal(Notice.CurrentVersion, json.GetProperty("version").GetString());
        Assert.Equal(Notice.Hash, json.GetProperty("hash").GetString());
        Assert.False(json.GetProperty("isDraft").GetBoolean());
        var text = json.GetProperty("text").GetString()!;
        Assert.DoesNotContain("TASLAK", text);
        Assert.DoesNotContain("[", text);
        Assert.Contains("Frankfurt", text);
        Assert.Contains("madde 11", text);
        Assert.Equal(64, Notice.Hash.Length);
    }

    [Fact]
    public async Task Writing_is_blocked_until_consent_then_allowed_then_blocked_after_withdrawal_but_reading_stays()
    {
        var id = await CreateElder(_a);
        var blocked = await _a.PostAsJsonAsync($"/api/elders/{id}/measurements", Pulse());
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Equal("Önce kişinin açık rızası alınmalı.", (await blocked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());

        var give = await _a.PostAsJsonAsync($"/api/elders/{id}/consents", ElderConsent());
        Assert.Equal(HttpStatusCode.Created, give.StatusCode);
        var consent = await give.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Active", consent.GetProperty("status").GetString());
        Assert.Equal("Elder", consent.GetProperty("subject").GetString());
        Assert.Equal(Notice.Hash, consent.GetProperty("noticeHash").GetString());
        Assert.Equal(HttpStatusCode.Created, (await _a.PostAsJsonAsync($"/api/elders/{id}/measurements", Pulse())).StatusCode);
        Assert.Equal("Active", await StatusOf(id));

        var withdraw = await _a.PostAsync($"/api/elders/{id}/consents/{consent.GetProperty("id").GetInt32()}/withdraw", null);
        Assert.Equal(HttpStatusCode.OK, withdraw.StatusCode);
        var withdrawn = await withdraw.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Withdrawn", withdrawn.GetProperty("status").GetString());
        Assert.True(withdrawn.TryGetProperty("withdrawnAt", out _));

        Assert.Equal(HttpStatusCode.Conflict, (await _a.PostAsJsonAsync($"/api/elders/{id}/measurements", Pulse())).StatusCode);
        Assert.Equal("Withdrawn", await StatusOf(id));
        // Existing data can still be read by the owner.
        var list = await _a.GetFromJsonAsync<JsonElement>($"/api/elders/{id}/measurements");
        Assert.Equal(1, list.GetArrayLength());
    }

    private async Task<string> StatusOf(int id) =>
        (await _a.GetFromJsonAsync<JsonElement>("/api/elders")).EnumerateArray()
            .Single(e => e.GetProperty("id").GetInt32() == id).GetProperty("consentStatus").GetString()!;

    [Fact]
    public async Task Consent_without_both_purposes_is_rejected_with_a_field_error()
    {
        var id = await CreateElder(_a);
        foreach (var purposes in new[] { new[] { "health-data-processing" }, new[] { "transfer-abroad" } })
        {
            var r = await _a.PostAsJsonAsync($"/api/elders/{id}/consents", ElderConsent(purposes));
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.True((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("purposes", out _));
        }
        Assert.Equal(0, (await _a.GetFromJsonAsync<JsonElement>($"/api/elders/{id}/consents")).GetArrayLength());
        Assert.Equal(HttpStatusCode.Conflict, (await _a.PostAsJsonAsync($"/api/elders/{id}/measurements", Pulse())).StatusCode);
    }

    [Fact]
    public async Task Consent_text_version_and_hash_are_validated_and_served_with_the_notice()
    {
        var notice = await _f.CreateClient().GetFromJsonAsync<JsonElement>("/api/notices/current");
        var text = notice.GetProperty("consentText");
        Assert.Equal(ConsentText.CurrentVersion, text.GetProperty("version").GetString());
        Assert.Equal(ConsentText.Hash, text.GetProperty("hash").GetString());
        Assert.Contains("{ad}", text.GetProperty("statement").GetString());
        Assert.Equal(new[] { "health-data-processing", "transfer-abroad" },
            text.GetProperty("purposes").EnumerateArray().Select(p => p.GetProperty("key").GetString()!));

        var id = await CreateElder(_a);
        foreach (var (v, h) in new[] { ("eski", ConsentText.Hash), (ConsentText.CurrentVersion, "00") })
        {
            var r = await _a.PostAsJsonAsync($"/api/elders/{id}/consents", new
            {
                subject = "Elder", noticeVersion = Notice.CurrentVersion, noticeHash = Notice.Hash, noticeAcknowledged = true,
                consentTextVersion = v, consentTextHash = h, purposes = new[] { "health-data-processing", "transfer-abroad" },
            });
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.True((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("consentTextVersion", out _));
        }
        // Missing fields are refused too.
        Assert.Equal(HttpStatusCode.BadRequest, (await _a.PostAsJsonAsync($"/api/elders/{id}/consents", new
        { subject = "Elder", noticeVersion = Notice.CurrentVersion, noticeHash = Notice.Hash, noticeAcknowledged = true, purposes = new[] { "health-data-processing", "transfer-abroad" } })).StatusCode);
    }

    [Fact]
    public void Notice_text_says_what_withdrawal_does_and_does_not_claim_interpretation()
    {
        Assert.Contains("silme talebinde", Notice.Text);
        Assert.Contains("yalnızca kayıtlı aralıkla karşılaştırır", Notice.Text);
        Assert.DoesNotContain("yorumlamaz", Notice.Text);
        Assert.NotEqual("2026-12-taslak-1", Notice.CurrentVersion);
    }

    [Fact]
    public async Task Elder_count_per_user_is_capped()
    {
        for (var i = 0; i < Human360.Application.Elders.CreateElder.MaxEldersPerUser; i++) await CreateElder(_b, $"Kişi {i}");
        var r = await _b.PostAsJsonAsync("/api/elders", new { displayName = "Fazla" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("en fazla", (await r.Content.ReadAsStringAsync()), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Human360.Application.Elders.CreateElder.MaxEldersPerUser, (await _b.GetFromJsonAsync<JsonElement>("/api/elders")).GetArrayLength());
    }

    [Fact]
    public async Task Consent_dtos_do_not_expose_the_giving_user_id()
    {
        var id = await CreateElder(_a);
        var json = await (await _a.PostAsJsonAsync($"/api/elders/{id}/consents", ElderConsent())).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(json.TryGetProperty("givenByUserId", out _));
    }

    [Fact]
    public async Task Legal_representative_needs_name_relation_and_attestation()
    {
        var id = await CreateElder(_a);
        var path = $"/api/elders/{id}/consents";
        object Body(string? name, string? rel, bool? att) => new
        {
            subject = "LegalRepresentative", noticeVersion = Notice.CurrentVersion, noticeHash = Notice.Hash, noticeAcknowledged = true,
            consentTextVersion = ConsentText.CurrentVersion, consentTextHash = ConsentText.Hash,
            purposes = new[] { "health-data-processing", "transfer-abroad" },
            representativeName = name, representativeRelation = rel, attestationConfirmed = att,
        };

        var bad = await _a.PostAsJsonAsync(path, Body(null, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var errors = (await bad.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.True(errors.TryGetProperty("representativeName", out _));
        Assert.True(errors.TryGetProperty("representativeRelation", out _));
        Assert.True(errors.TryGetProperty("attestationConfirmed", out _));

        var ok = await _a.PostAsJsonAsync(path, Body("Zeynep Kaya", "Kızı, vasi", true));
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        var json = await ok.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("LegalRepresentative", json.GetProperty("subject").GetString());
        Assert.Equal("Zeynep Kaya", json.GetProperty("representativeName").GetString());
        Assert.True(json.GetProperty("attestationConfirmed").GetBoolean());
    }

    [Fact]
    public async Task Consent_rejects_stale_notice_unacknowledged_and_bad_purposes()
    {
        var id = await CreateElder(_a);
        var path = $"/api/elders/{id}/consents";
        Assert.Equal(HttpStatusCode.BadRequest, (await _a.PostAsJsonAsync(path, new
        { subject = "Elder", noticeVersion = "eski", noticeHash = Notice.Hash, noticeAcknowledged = true, purposes = new[] { "transfer-abroad" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _a.PostAsJsonAsync(path, new
        { subject = "Elder", noticeVersion = Notice.CurrentVersion, noticeHash = "00", noticeAcknowledged = true, purposes = new[] { "transfer-abroad" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _a.PostAsJsonAsync(path, new
        { subject = "Elder", noticeVersion = Notice.CurrentVersion, noticeHash = Notice.Hash, noticeAcknowledged = false, purposes = new[] { "transfer-abroad" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _a.PostAsJsonAsync(path, ElderConsent("marketing"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _a.PostAsJsonAsync(path, new
        { subject = "Nobody", noticeVersion = Notice.CurrentVersion, noticeHash = Notice.Hash, noticeAcknowledged = true, purposes = new[] { "transfer-abroad" } })).StatusCode);
        Assert.Equal(0, (await _a.GetFromJsonAsync<JsonElement>(path)).GetArrayLength());
    }

    [Fact]
    public async Task A_new_consent_supersedes_the_old_one_and_withdrawal_is_elder_level_and_idempotent()
    {
        var id = await CreateElder(_a);
        var path = $"/api/elders/{id}/consents";
        var first = (await (await _a.PostAsJsonAsync(path, ElderConsent())).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var second = (await (await _a.PostAsJsonAsync(path, ElderConsent())).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        Assert.NotEqual(first, second);

        // At most one active row; the old row is kept, withdrawn with the new row's timestamp.
        var list = (await _a.GetFromJsonAsync<JsonElement>(path)).EnumerateArray().ToList();
        Assert.Equal(2, list.Count);
        var active = list.Single(c => c.GetProperty("status").GetString() == "Active");
        var old = list.Single(c => c.GetProperty("status").GetString() == "Withdrawn");
        Assert.Equal(second, active.GetProperty("id").GetInt32());
        Assert.Equal(active.GetProperty("givenAt").GetDateTime(), old.GetProperty("withdrawnAt").GetDateTime());
        Assert.Equal(HttpStatusCode.Created, (await _a.PostAsJsonAsync($"/api/elders/{id}/measurements", Pulse())).StatusCode);

        // Withdrawing through ANY record id withdraws the elder's consent.
        var w1 = await (await _a.PostAsync($"{path}/{first}/withdraw", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.Conflict, (await _a.PostAsJsonAsync($"/api/elders/{id}/measurements", Pulse())).StatusCode);
        Assert.Equal("Withdrawn", await StatusOf(id));
        var w2 = await (await _a.PostAsync($"{path}/{first}/withdraw", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(w1.GetProperty("withdrawnAt").GetDateTime(), w2.GetProperty("withdrawnAt").GetDateTime());
        Assert.All((await _a.GetFromJsonAsync<JsonElement>(path)).EnumerateArray(), c => Assert.Equal("Withdrawn", c.GetProperty("status").GetString()));
        Assert.Equal(2, (await _a.GetFromJsonAsync<JsonElement>(path)).GetArrayLength());

        // No edit or delete routes exist.
        Assert.Contains((await _a.DeleteAsync($"{path}/{first}")).StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
        Assert.Contains((await _a.PatchAsJsonAsync($"{path}/{first}", new { status = "Active" })).StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
        Assert.Equal(HttpStatusCode.NotFound, (await _a.PostAsync($"{path}/999/withdraw", null)).StatusCode);
    }

    [Fact]
    public async Task Legacy_two_active_rows_are_both_withdrawn_by_one_withdrawal_and_writes_then_return_409()
    {
        var id = await CreateElder(_a);
        using (var scope = _f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Human360DbContext>();
            for (var i = 0; i < 2; i++)
                db.Consents.Add(new Human360.Domain.Consents.Consent(id, Human360.Domain.Consents.ConsentSubject.Elder, null, null, false,
                    "v", "h", Human360.Domain.Consents.ConsentPurposes.All, 1, DateTime.UtcNow));
            await db.SaveChangesAsync();
        }
        Assert.Equal("Active", await StatusOf(id));
        Assert.Equal(HttpStatusCode.Created, (await _a.PostAsJsonAsync($"/api/elders/{id}/measurements", Pulse())).StatusCode);

        var w = await _a.PostAsync($"/api/elders/{id}/consents/withdraw", null);
        Assert.Equal(HttpStatusCode.OK, w.StatusCode);
        var all = (await w.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        Assert.Equal(2, all.Count);
        Assert.All(all, c => Assert.Equal("Withdrawn", c.GetProperty("status").GetString()));
        Assert.Equal("Withdrawn", await StatusOf(id));
        Assert.Equal(HttpStatusCode.Conflict, (await _a.PostAsJsonAsync($"/api/elders/{id}/measurements", Pulse())).StatusCode);
    }

    [Fact]
    public void Consent_state_is_none_active_or_withdrawn()
    {
        var all = Human360.Domain.Consents.ConsentPurposes.All;
        Human360.Domain.Consents.Consent C(IEnumerable<string> p, bool withdrawn = false)
        {
            var c = new Human360.Domain.Consents.Consent(1, Human360.Domain.Consents.ConsentSubject.Elder, null, null, false, "v", "h", p, 1, DateTime.UtcNow);
            if (withdrawn) c.Withdraw(1, DateTime.UtcNow);
            return c;
        }
        Assert.Equal("None", ConsentState.Of([]));
        Assert.Equal("Active", ConsentState.Of([C(all)]));
        Assert.Equal("Active", ConsentState.Of([C(all, withdrawn: true), C(all)]));
        Assert.Equal("Withdrawn", ConsentState.Of([C(all, withdrawn: true)]));
        Assert.Equal("None", ConsentState.Of([C(["transfer-abroad"])])); // partial legacy row: not consented
    }

    [Fact]
    public async Task Consent_of_another_elder_cannot_be_withdrawn_through_a_different_elder_route()
    {
        var mine = await CreateElder(_a);
        var other = await CreateElder(_a, "Başka");
        var cid = (await (await _a.PostAsJsonAsync($"/api/elders/{other}/consents", ElderConsent())).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.NotFound, (await _a.PostAsync($"/api/elders/{mine}/consents/{cid}/withdraw", null)).StatusCode);
    }

    [Fact]
    public async Task Demo_elder_has_a_seeded_consent_and_seeding_twice_adds_nothing()
    {
        Assert.Equal(HttpStatusCode.Created, (await _a.PostAsJsonAsync("/api/elders/1/measurements", Pulse())).StatusCode);
        Assert.Equal(1, (await _a.GetFromJsonAsync<JsonElement>("/api/elders/1/consents")).GetArrayLength());

        using var scope = _f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Human360DbContext>();
        await DemoDataSeeder.SeedAsync(db, DateTime.UtcNow);
        Assert.Equal(1, (await _a.GetFromJsonAsync<JsonElement>("/api/elders/1/consents")).GetArrayLength());
        Assert.Equal(1, (await _a.GetFromJsonAsync<JsonElement>("/api/elders")).EnumerateArray().Count(e => e.GetProperty("id").GetInt32() == 1));
    }

    [Fact]
    public async Task Consent_record_holds_no_ip_address()
    {
        var id = await CreateElder(_a);
        var json = await (await _a.PostAsJsonAsync($"/api/elders/{id}/consents", ElderConsent())).Content.ReadFromJsonAsync<JsonElement>();
        Assert.DoesNotContain(json.EnumerateObject(), p => p.Name.Contains("ip", StringComparison.OrdinalIgnoreCase) && p.Name.Contains("address", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(typeof(Human360.Domain.Consents.Consent).GetProperties(), p => p.Name.Contains("Ip", StringComparison.Ordinal));
    }
}

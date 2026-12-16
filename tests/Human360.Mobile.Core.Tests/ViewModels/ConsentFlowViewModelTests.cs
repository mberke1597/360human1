using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Formatting;
using Human360.Mobile.Core.Session;
using Human360.Mobile.Core.Tests.Support;
using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Core.Tests.ViewModels;

public sealed class ConsentFlowViewModelTests
{
    private sealed record Setup(FakeHumanApi Api, TestEnv Env, ElderDirectory Directory, ConsentFlowViewModel Vm, List<ConsentFlowExit> Exits);

    private static Setup Make()
    {
        var api = new FakeHumanApi();
        api.Elders.Clear();
        var env = new TestEnv(elderId: null);
        var directory = new ElderDirectory(api, env.Session, env.Messenger);
        var vm = new ConsentFlowViewModel(api, directory, TestData.Time());
        var exits = new List<ConsentFlowExit>();
        vm.Exited += (_, e) => exits.Add(e);
        return new Setup(api, env, directory, vm, exits);
    }

    private static async Task ToHandoverAsync(Setup s, string name = "Hasan Kaya")
    {
        s.Vm.StartNewElder();
        s.Vm.NameInput = name;
        await s.Vm.CreateElderCommand.ExecuteAsync(null);
    }

    private static async Task ToConsentAsync(Setup s, bool representative = false)
    {
        await ToHandoverAsync(s);
        if (representative) await s.Vm.ContinueAsRepresentativeCommand.ExecuteAsync(null);
        else await s.Vm.ContinueAsElderCommand.ExecuteAsync(null);
        s.Vm.NoticeAcknowledged = true;
        s.Vm.AcceptNoticeCommand.Execute(null);
    }

    [Fact]
    public void Starts_at_create_elder()
    {
        var s = Make();
        s.Vm.StartNewElder();
        Assert.Equal(ConsentFlowStep.CreateElder, s.Vm.Step);
        Assert.True(s.Vm.IsCreateStep);
    }

    [Fact]
    public async Task Create_requires_a_name_and_calls_nothing_without_it()
    {
        var s = Make();
        s.Vm.StartNewElder();

        await s.Vm.CreateElderCommand.ExecuteAsync(null);

        Assert.Equal(ConsentFlowViewModel.NameRequiredText, s.Vm.NameError);
        Assert.Empty(s.Api.CreateRequests);
        Assert.Equal(ConsentFlowStep.CreateElder, s.Vm.Step);
    }

    [Theory]
    [InlineData("1899")]
    [InlineData("2027")]
    [InlineData("abc")]
    [InlineData("-1950")]
    public async Task Create_rejects_a_bad_birth_year(string year)
    {
        var s = Make();
        s.Vm.StartNewElder();
        s.Vm.NameInput = "Hasan";
        s.Vm.BirthYearInput = year;

        await s.Vm.CreateElderCommand.ExecuteAsync(null);

        Assert.Equal(ConsentFlowViewModel.BirthYearInvalidText, s.Vm.BirthYearError);
        Assert.Empty(s.Api.CreateRequests);
    }

    [Fact]
    public async Task Create_sends_name_and_optional_year_selects_the_elder_and_moves_to_handover()
    {
        var s = Make();
        s.Vm.StartNewElder();
        s.Vm.NameInput = "  Hasan Kaya ";
        s.Vm.BirthYearInput = "1945";

        await s.Vm.CreateElderCommand.ExecuteAsync(null);

        Assert.Equal(new CreateElderRequest("Hasan Kaya", 1945), s.Api.CreateRequests.Single());
        Assert.Equal(ConsentFlowStep.Handover, s.Vm.Step);
        Assert.Equal(s.Vm.ElderId, s.Env.Session.SelectedElderId);
        Assert.Empty(s.Api.ConsentRequests);
    }

    [Fact]
    public async Task Create_without_birth_year_sends_null()
    {
        var s = Make();
        await ToHandoverAsync(s);
        Assert.Null(s.Api.CreateRequests.Single().BirthYear);
    }

    [Fact]
    public async Task Create_server_validation_is_shown_on_the_field()
    {
        var s = Make();
        s.Api.CreateFailure = new ApiValidationException("x", new Dictionary<string, string[]> { ["displayName"] = ["Ad yazılmalıdır."] });
        s.Vm.StartNewElder();
        s.Vm.NameInput = "Hasan";

        await s.Vm.CreateElderCommand.ExecuteAsync(null);

        Assert.Equal("Ad yazılmalıdır.", s.Vm.NameError);
        Assert.Equal(ConsentFlowStep.CreateElder, s.Vm.Step);
    }

    [Fact]
    public async Task Create_network_failure_shows_the_error_and_stays()
    {
        var s = Make();
        s.Api.CreateFailure = new ApiUnavailableException();
        s.Vm.StartNewElder();
        s.Vm.NameInput = "Hasan";

        await s.Vm.CreateElderCommand.ExecuteAsync(null);

        Assert.Equal("Sunucuya ulaşılamıyor.", s.Vm.ErrorMessage);
        Assert.Equal(ConsentFlowStep.CreateElder, s.Vm.Step);
    }

    [Fact]
    public async Task Handover_text_names_the_elder_with_the_dative_suffix()
    {
        var s = Make();
        await ToHandoverAsync(s, "Hasan Kaya");

        Assert.Equal("Telefonu Kaya'ya verin. Bundan sonraki adımları kendisi okuyup onaylamalı.", s.Vm.HandoverText);
        Assert.Equal("Ben Hasan Kaya", s.Vm.ElderButtonText);
    }

    [Theory]
    [InlineData("Ayşe", "Ayşe'ye")]
    [InlineData("Hasan", "Hasan'a")]
    [InlineData("Mehmet", "Mehmet'e")]
    [InlineData("Ali Veli", "Veli'ye")]
    [InlineData("Fatma", "Fatma'ya")]
    [InlineData("Ömer", "Ömer'e")]
    [InlineData("Mustafa Kaya", "Kaya'ya")]
    [InlineData("Zeynep Ulu", "Ulu'ya")]
    public void Dative_follows_vowel_harmony(string name, string expected) =>
        Assert.Equal(expected, TurkishFormat.Dative(name));

    [Fact]
    public async Task Handover_choice_sets_the_subject_and_loads_the_notice()
    {
        var s = Make();
        await ToHandoverAsync(s);

        await s.Vm.ContinueAsRepresentativeCommand.ExecuteAsync(null);

        Assert.Equal(ConsentFlowStep.Notice, s.Vm.Step);
        Assert.Equal(ConsentSubject.LegalRepresentative, s.Vm.Subject);
        Assert.Equal(s.Api.Notice.Text, s.Vm.NoticeText);
        Assert.True(s.Vm.IsDraft);
        Assert.Equal(1, s.Api.NoticeCalls);
        Assert.Empty(s.Api.ConsentRequests);
    }

    [Fact]
    public async Task Notice_cannot_be_passed_without_the_checkbox()
    {
        var s = Make();
        await ToHandoverAsync(s);
        await s.Vm.ContinueAsElderCommand.ExecuteAsync(null);

        s.Vm.AcceptNoticeCommand.Execute(null);

        Assert.Equal(ConsentFlowStep.Notice, s.Vm.Step);
        Assert.Equal(ConsentFlowViewModel.AcknowledgeRequiredText, s.Vm.ErrorMessage);
    }

    [Fact]
    public async Task Notice_load_failure_blocks_progress()
    {
        var s = Make();
        s.Api.NoticeFailure = new ApiUnavailableException();
        await ToHandoverAsync(s);
        await s.Vm.ContinueAsElderCommand.ExecuteAsync(null);
        s.Vm.NoticeAcknowledged = true;

        s.Vm.AcceptNoticeCommand.Execute(null);

        Assert.Equal(ConsentFlowStep.Notice, s.Vm.Step);
        Assert.Equal("Sunucuya ulaşılamıyor.", s.Vm.ErrorMessage);
        Assert.False(s.Vm.HasNotice);
    }

    [Fact]
    public async Task Approve_as_elder_sends_notice_version_hash_ack_and_both_purposes()
    {
        var s = Make();
        await ToConsentAsync(s);

        await s.Vm.ApproveCommand.ExecuteAsync(null);

        var request = s.Api.ConsentRequests.Single();
        Assert.Equal(ConsentSubject.Elder, request.Subject);
        Assert.Equal(s.Api.Notice.Version, request.NoticeVersion);
        Assert.Equal(s.Api.Notice.Hash, request.NoticeHash);
        Assert.True(request.NoticeAcknowledged);
        Assert.Equal(["health-data-processing", "transfer-abroad"], request.Purposes);
        Assert.Null(request.RepresentativeName);
        Assert.Equal(ConsentFlowStep.Done, s.Vm.Step);
        Assert.Equal(ElderConsentStatus.Active, s.Directory.Elders.Single().ConsentStatus);
    }

    [Fact]
    public async Task Representative_needs_name_relation_and_attestation()
    {
        var s = Make();
        await ToConsentAsync(s, representative: true);

        await s.Vm.ApproveCommand.ExecuteAsync(null);

        Assert.Equal(ConsentFlowViewModel.RepresentativeNameRequiredText, s.Vm.RepresentativeNameError);
        Assert.Equal(ConsentFlowViewModel.RepresentativeRelationRequiredText, s.Vm.RepresentativeRelationError);
        Assert.Equal(ConsentFlowViewModel.AttestationRequiredText, s.Vm.AttestationError);
        Assert.Empty(s.Api.ConsentRequests);
        Assert.Equal(ConsentFlowStep.Consent, s.Vm.Step);
    }

    [Fact]
    public async Task Representative_without_attestation_is_refused_even_with_names()
    {
        var s = Make();
        await ToConsentAsync(s, representative: true);
        s.Vm.RepresentativeName = "Can Demir";
        s.Vm.RepresentativeRelation = "Oğlu";

        await s.Vm.ApproveCommand.ExecuteAsync(null);

        Assert.Empty(s.Api.ConsentRequests);
        Assert.NotNull(s.Vm.AttestationError);
    }

    [Fact]
    public async Task Representative_approve_sends_the_representative_fields()
    {
        var s = Make();
        await ToConsentAsync(s, representative: true);
        s.Vm.RepresentativeName = " Can Demir ";
        s.Vm.RepresentativeRelation = "Oğlu";
        s.Vm.AttestationConfirmed = true;

        await s.Vm.ApproveCommand.ExecuteAsync(null);

        var request = s.Api.ConsentRequests.Single();
        Assert.Equal(ConsentSubject.LegalRepresentative, request.Subject);
        Assert.Equal("Can Demir", request.RepresentativeName);
        Assert.Equal("Oğlu", request.RepresentativeRelation);
        Assert.True(request.AttestationConfirmed);
        Assert.Equal(ConsentFlowStep.Done, s.Vm.Step);
    }

    [Fact]
    public async Task Approve_without_having_passed_the_notice_records_nothing()
    {
        var s = Make();
        await ToHandoverAsync(s);

        await s.Vm.ApproveCommand.ExecuteAsync(null); // still at the handover step

        Assert.Empty(s.Api.ConsentRequests);
    }

    [Fact]
    public async Task Approve_cannot_be_used_after_unticking_the_notice()
    {
        var s = Make();
        await ToConsentAsync(s);
        s.Vm.NoticeAcknowledged = false;

        await s.Vm.ApproveCommand.ExecuteAsync(null);

        Assert.Empty(s.Api.ConsentRequests);
    }

    [Fact]
    public async Task A_changed_notice_sends_the_user_back_to_read_it_again()
    {
        var s = Make();
        await ToConsentAsync(s);
        s.Api.ConsentFailure = new ApiValidationException("x", new Dictionary<string, string[]> { ["noticeVersion"] = ["eski"] });

        await s.Vm.ApproveCommand.ExecuteAsync(null);

        Assert.Equal(ConsentFlowStep.Notice, s.Vm.Step);
        Assert.False(s.Vm.NoticeAcknowledged);
        Assert.Equal(ConsentFlowViewModel.NoticeChangedText, s.Vm.ErrorMessage);
        Assert.Equal(2, s.Api.NoticeCalls);
    }

    [Fact]
    public async Task Approve_failure_shows_the_error_and_stays_on_consent()
    {
        var s = Make();
        await ToConsentAsync(s);
        s.Api.ConsentFailure = new ApiUnavailableException();

        await s.Vm.ApproveCommand.ExecuteAsync(null);

        Assert.Equal(ConsentFlowStep.Consent, s.Vm.Step);
        Assert.Equal("Sunucuya ulaşılamıyor.", s.Vm.ErrorMessage);
    }

    [Fact]
    public async Task Cancel_at_every_step_records_no_consent()
    {
        foreach (var target in new[] { ConsentFlowStep.CreateElder, ConsentFlowStep.Handover, ConsentFlowStep.Notice, ConsentFlowStep.Consent })
        {
            var s = Make();
            switch (target)
            {
                case ConsentFlowStep.CreateElder: s.Vm.StartNewElder(); break;
                case ConsentFlowStep.Handover: await ToHandoverAsync(s); break;
                case ConsentFlowStep.Notice: await ToHandoverAsync(s); await s.Vm.ContinueAsElderCommand.ExecuteAsync(null); break;
                case ConsentFlowStep.Consent: await ToConsentAsync(s); break;
            }

            s.Vm.CancelCommand.Execute(null);

            Assert.Equal([ConsentFlowExit.Closed], s.Exits);
            Assert.Empty(s.Api.ConsentRequests);
        }
    }

    [Fact]
    public async Task Back_walks_one_step_and_never_records_a_consent()
    {
        var s = Make();
        await ToConsentAsync(s);

        s.Vm.BackCommand.Execute(null);
        Assert.Equal(ConsentFlowStep.Notice, s.Vm.Step);
        s.Vm.BackCommand.Execute(null);
        Assert.Equal(ConsentFlowStep.Handover, s.Vm.Step);
        s.Vm.BackCommand.Execute(null);

        Assert.Equal([ConsentFlowExit.Closed], s.Exits);
        Assert.Empty(s.Api.ConsentRequests);
    }

    [Fact]
    public async Task StartConsent_for_an_existing_elder_skips_creation()
    {
        var s = Make();

        s.Vm.StartConsent(4, "Fatma");

        Assert.Equal(ConsentFlowStep.Handover, s.Vm.Step);
        Assert.Equal(4, s.Vm.ElderId);
        await s.Vm.ContinueAsElderCommand.ExecuteAsync(null);
        s.Vm.NoticeAcknowledged = true;
        s.Vm.AcceptNoticeCommand.Execute(null);
        await s.Vm.ApproveCommand.ExecuteAsync(null);
        Assert.Empty(s.Api.CreateRequests);
        Assert.Equal(4, s.Api.Consents.Single().ElderId);
    }

    [Fact]
    public async Task Done_offers_the_first_reading_or_closing()
    {
        var s = Make();
        await ToConsentAsync(s);
        await s.Vm.ApproveCommand.ExecuteAsync(null);

        s.Vm.AddFirstReadingCommand.Execute(null);

        Assert.Equal([ConsentFlowExit.AddFirstReading], s.Exits);
    }

    [Fact]
    public async Task AddFirstReading_is_ignored_before_the_consent_is_recorded()
    {
        var s = Make();
        await ToHandoverAsync(s);

        s.Vm.AddFirstReadingCommand.Execute(null);

        Assert.Empty(s.Exits);
    }
}

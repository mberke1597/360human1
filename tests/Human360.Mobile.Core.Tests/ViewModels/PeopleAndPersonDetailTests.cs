using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Session;
using Human360.Mobile.Core.Tests.Support;
using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Core.Tests.ViewModels;

public sealed class PeopleAndPersonDetailTests
{
    private static (FakeHumanApi Api, TestEnv Env, ElderDirectory Directory) Make()
    {
        var api = new FakeHumanApi();
        api.Elders.Clear();
        api.Elders.Add(new ElderListItem(1, "Ayşe Demir", 1948, "Owner", ElderConsentStatus.None));
        api.Elders.Add(new ElderListItem(2, "Hasan Kaya", null, "Owner", ElderConsentStatus.Active));
        api.Elders.Add(new ElderListItem(3, "Fatma", null, "Owner", ElderConsentStatus.Withdrawn));
        var env = new TestEnv(elderId: null);
        return (api, env, new ElderDirectory(api, env.Session, env.Messenger));
    }

    [Fact]
    public async Task People_list_shows_a_chip_per_consent_status()
    {
        var (_, env, directory) = Make();
        var people = new PeopleViewModel(directory, env.Messenger);

        await people.LoadCommand.ExecuteAsync(null);

        Assert.Equal(["Yok", "Aktif", "Geri alındı"], people.People.Select(p => p.StatusText));
        Assert.True(people.HasPeople);
        Assert.True(people.People[1].IsActive);
        Assert.Contains("rıza: Aktif", people.People[1].AccessibleDescription);
    }

    [Fact]
    public async Task People_load_failure_shows_the_error()
    {
        var (api, env, directory) = Make();
        api.EldersFailure = new ApiUnavailableException();
        var people = new PeopleViewModel(directory, env.Messenger);

        await people.LoadCommand.ExecuteAsync(null);

        Assert.Equal("Sunucuya ulaşılamıyor.", people.ErrorMessage);
    }

    [Fact]
    public async Task People_list_follows_changes_in_the_directory()
    {
        var (_, env, directory) = Make();
        var people = new PeopleViewModel(directory, env.Messenger);
        await people.LoadCommand.ExecuteAsync(null);

        await directory.AddAndSelectAsync(new ElderListItem(4, "Yeni", null, "Owner", ElderConsentStatus.None));

        Assert.Equal(4, people.People.Count);
    }

    private static async Task<PersonDetailViewModel> OpenAsync(FakeHumanApi api, ElderDirectory directory, int id, Func<string, string, Task<bool>>? confirm)
    {
        await directory.RefreshAsync();
        var vm = new PersonDetailViewModel(api, directory, TestData.Time()) { Confirm = confirm };
        await vm.InitAsync(id);
        return vm;
    }

    [Fact]
    public async Task Detail_lists_consent_records_with_date_subject_purposes_and_status()
    {
        var (api, _, directory) = Make();
        api.Consents.Add(new ConsentRecord(1, 2, ConsentSubject.LegalRepresentative, "Can Demir", "Oğlu", true, "v1", "h",
            ConsentPurposes.Both, ConsentRecordStatus.Active, TestData.UtcNow, null));
        api.Consents.Add(new ConsentRecord(2, 2, ConsentSubject.Elder, null, null, false, "v1", "h",
            [ConsentPurposes.HealthDataProcessing], ConsentRecordStatus.Withdrawn, TestData.UtcNow, TestData.UtcNow));

        var vm = await OpenAsync(api, directory, 2, null);

        Assert.Equal(2, vm.Consents.Count);
        var newest = vm.Consents[0];
        Assert.Equal("Kişinin kendisi", newest.SubjectText);
        Assert.Equal("Geri alındı", newest.StatusText);
        var rep = vm.Consents[1];
        Assert.Equal("1 Ara 2026 12:00", rep.DateText);
        Assert.Equal("Yasal temsilci: Can Demir (Oğlu)", rep.SubjectText);
        Assert.Equal("Sağlık verisinin işlenmesi, Yurt dışına aktarım", rep.PurposesText);
        Assert.True(rep.IsActive);
        Assert.Equal("Aktif", vm.StatusText);
        Assert.Equal("Hasan Kaya", vm.NameInput);
    }

    [Fact]
    public async Task Rename_sends_the_trimmed_name_and_updates_the_directory()
    {
        var (api, _, directory) = Make();
        var vm = await OpenAsync(api, directory, 2, null);
        vm.NameInput = "  Hasan Amca ";

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.Equal((2, "Hasan Amca"), api.RenameRequests.Single());
        Assert.Equal("Hasan Amca", directory.Elders.Single(e => e.Id == 2).DisplayName);
        Assert.Equal(PersonDetailViewModel.RenamedText, vm.Message);
    }

    [Fact]
    public async Task Rename_with_an_empty_name_sends_nothing()
    {
        var (api, _, directory) = Make();
        var vm = await OpenAsync(api, directory, 2, null);
        vm.NameInput = "   ";

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.Empty(api.RenameRequests);
        Assert.Equal(ConsentFlowViewModel.NameRequiredText, vm.NameError);
    }

    [Fact]
    public async Task Rename_server_validation_shows_on_the_field()
    {
        var (api, _, directory) = Make();
        api.RenameFailure = new ApiValidationException("x", new Dictionary<string, string[]> { ["displayName"] = ["Ad yazılmalıdır."] });
        var vm = await OpenAsync(api, directory, 2, null);

        await vm.RenameCommand.ExecuteAsync(null);

        Assert.Equal("Ad yazılmalıdır.", vm.NameError);
    }

    [Fact]
    public async Task Withdraw_asks_with_the_explanation_and_does_nothing_when_declined()
    {
        var (api, _, directory) = Make();
        api.Consents.Add(new ConsentRecord(1, 2, ConsentSubject.Elder, null, null, false, "v1", "h",
            ConsentPurposes.Both, ConsentRecordStatus.Active, TestData.UtcNow, null));
        string? title = null, message = null;
        var vm = await OpenAsync(api, directory, 2, (t, m) => { title = t; message = m; return Task.FromResult(false); });

        await vm.WithdrawCommand.ExecuteAsync(vm.Consents[0]);

        Assert.Equal(PersonDetailViewModel.WithdrawTitle, title);
        Assert.Contains("yeni ölçümler artık kaydedilemez", message);
        Assert.Empty(api.WithdrawRequests);
    }

    [Fact]
    public async Task Withdraw_without_a_confirmation_handler_sends_nothing()
    {
        var (api, _, directory) = Make();
        api.Consents.Add(new ConsentRecord(1, 2, ConsentSubject.Elder, null, null, false, "v1", "h",
            ConsentPurposes.Both, ConsentRecordStatus.Active, TestData.UtcNow, null));
        var vm = await OpenAsync(api, directory, 2, null);

        await vm.WithdrawCommand.ExecuteAsync(vm.Consents[0]);

        Assert.Empty(api.WithdrawRequests);
    }

    [Fact]
    public async Task Withdraw_confirmed_calls_the_api_and_refreshes_status()
    {
        var (api, _, directory) = Make();
        api.Consents.Add(new ConsentRecord(1, 2, ConsentSubject.Elder, null, null, false, "v1", "h",
            ConsentPurposes.Both, ConsentRecordStatus.Active, TestData.UtcNow, null));
        var vm = await OpenAsync(api, directory, 2, (_, _) => Task.FromResult(true));

        await vm.WithdrawCommand.ExecuteAsync(vm.Consents[0]);

        Assert.Equal((2, 1), api.WithdrawRequests.Single());
        Assert.Equal("Geri alındı", vm.StatusText);
        Assert.Equal(ElderConsentStatus.Withdrawn, directory.Elders.Single(e => e.Id == 2).ConsentStatus);
        Assert.Equal(PersonDetailViewModel.WithdrawnDoneText, vm.Message);
        Assert.True(vm.CanGiveConsent);
    }

    [Fact]
    public async Task Withdraw_of_an_already_withdrawn_record_is_ignored()
    {
        var (api, _, directory) = Make();
        api.Consents.Add(new ConsentRecord(1, 3, ConsentSubject.Elder, null, null, false, "v1", "h",
            ConsentPurposes.Both, ConsentRecordStatus.Withdrawn, TestData.UtcNow, TestData.UtcNow));
        var vm = await OpenAsync(api, directory, 3, (_, _) => Task.FromResult(true));

        await vm.WithdrawCommand.ExecuteAsync(vm.Consents[0]);

        Assert.Empty(api.WithdrawRequests);
    }

    [Fact]
    public async Task Withdraw_failure_shows_the_error()
    {
        var (api, _, directory) = Make();
        api.Consents.Add(new ConsentRecord(1, 2, ConsentSubject.Elder, null, null, false, "v1", "h",
            ConsentPurposes.Both, ConsentRecordStatus.Active, TestData.UtcNow, null));
        api.WithdrawFailure = new ApiUnavailableException();
        var vm = await OpenAsync(api, directory, 2, (_, _) => Task.FromResult(true));

        await vm.WithdrawCommand.ExecuteAsync(vm.Consents[0]);

        Assert.Equal("Sunucuya ulaşılamıyor.", vm.ErrorMessage);
    }

    [Fact]
    public async Task Settings_exposes_the_people_section_only_when_wired()
    {
        var (_, env, directory) = Make();
        var people = new PeopleViewModel(directory, env.Messenger);
        Assert.Null(new SettingsViewModel(_ => Task.FromResult("")).People);
        Assert.Same(people, new SettingsViewModel(_ => Task.FromResult(""), null, people).People);
        await Task.CompletedTask;
    }
}

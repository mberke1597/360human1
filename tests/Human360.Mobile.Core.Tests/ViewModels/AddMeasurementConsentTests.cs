using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Tests.Support;
using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Core.Tests.ViewModels;

public sealed class AddMeasurementConsentTests
{
    private static async Task<(AddMeasurementViewModel Vm, FakeHumanApi Api)> SaveWithoutConsentAsync()
    {
        var api = new FakeHumanApi { AddFailure = new ApiConsentRequiredException() };
        var vm = new TestEnv().Add(api);
        await vm.LoadCommand.ExecuteAsync(null);
        vm.ValueText = "72";
        await vm.SaveCommand.ExecuteAsync(null);
        return (vm, api);
    }

    [Fact]
    public async Task A_409_shows_the_consent_message_and_the_consent_button()
    {
        var (vm, _) = await SaveWithoutConsentAsync();

        Assert.True(vm.ConsentRequired);
        Assert.Equal("Önce kişinin açık rızası alınmalı.", vm.FormError);
        Assert.Equal("Önce kişinin açık rızası alınmalı.", vm.StatusMessage);
        Assert.Null(vm.Saved);
        Assert.Equal("72", vm.ValueText); // the reading stays in the form
    }

    [Fact]
    public async Task StartConsent_requests_the_flow_for_the_selected_elder_without_creating_anybody()
    {
        var (vm, api) = await SaveWithoutConsentAsync();
        (int ElderId, string ElderName)? requested = null;
        vm.ConsentFlowRequested += (_, e) => requested = e;

        vm.StartConsentCommand.Execute(null);

        Assert.Equal(1, requested?.ElderId);
        Assert.Equal("Ayşe Demir", requested?.ElderName);
        Assert.Empty(api.CreateRequests);
    }

    [Fact]
    public async Task ConsentGiven_clears_the_message_and_a_retry_saves()
    {
        var (vm, api) = await SaveWithoutConsentAsync();
        api.AddFailure = null;

        vm.ConsentGiven();
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.False(vm.ConsentRequired);
        Assert.NotNull(vm.Saved);
    }

    [Fact]
    public async Task The_next_save_attempt_clears_the_flag_first()
    {
        var (vm, api) = await SaveWithoutConsentAsync();
        api.AddFailure = new ApiUnavailableException();

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.False(vm.ConsentRequired);
    }
}

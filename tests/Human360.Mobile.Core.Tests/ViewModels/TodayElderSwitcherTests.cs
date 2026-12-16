using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Session;
using Human360.Mobile.Core.Tests.Support;
using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Core.Tests.ViewModels;

public sealed class TodayElderSwitcherTests
{
    private static (TodayViewModel Vm, FakeHumanApi Api, TestEnv Env, ElderDirectory Directory) Make(int elders, FakeTokenStore? store = null)
    {
        var api = new FakeHumanApi();
        api.Elders.Clear();
        for (var i = 1; i <= elders; i++) api.Elders.Add(new ElderListItem(i, $"Kişi {i}", null, "Owner", ElderConsentStatus.Active));
        var env = new TestEnv(elderId: null);
        var directory = new ElderDirectory(api, env.Session, env.Messenger, store);
        var vm = new TodayViewModel(api, env.Session, env.Messenger, TestData.Time(), directory);
        return (vm, api, env, directory);
    }

    [Fact]
    public async Task One_person_has_no_switcher_and_is_selected()
    {
        var (vm, api, env, _) = Make(1);
        api.Elder = new Elder(1, "Kişi 1", null, null);

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.False(vm.HasMultipleElders);
        Assert.False(vm.IsEmptyState);
        Assert.Equal(1, env.Session.SelectedElderId);
        Assert.Equal("Kimin için: Kişi 1", vm.WhoForText);
        Assert.Equal(string.Empty, vm.ElderAgeText);
    }

    [Fact]
    public async Task Several_people_show_the_switcher_with_all_names()
    {
        var (vm, api, _, _) = Make(3);
        api.Elder = new Elder(1, "Kişi 1", null, null);

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.True(vm.HasMultipleElders);
        Assert.Equal(["Kişi 1", "Kişi 2", "Kişi 3"], vm.ElderChoices.Select(e => e.DisplayName));
    }

    [Fact]
    public async Task Choosing_a_person_selects_them_persists_and_reloads_the_tiles()
    {
        var store = new FakeTokenStore(TestData.Stored(elderId: 1));
        var (vm, api, env, _) = Make(2, store);
        api.Elder = new Elder(1, "Kişi 1", null, null);
        await vm.LoadCommand.ExecuteAsync(null);
        api.Elder = new Elder(2, "Kişi 2", null, null);

        await vm.ChooseElderCommand.ExecuteAsync(vm.ElderChoices[1]);

        Assert.Equal(2, env.Session.SelectedElderId);
        Assert.Equal(2, store.Current!.ElderId);
        Assert.Equal("Kişi 2", vm.ElderName);
    }

    [Fact]
    public async Task No_people_shows_the_empty_state_and_no_error()
    {
        var (vm, _, _, _) = Make(0);

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.True(vm.IsEmptyState);
        Assert.Null(vm.ErrorMessage);
        Assert.Empty(vm.Tiles);
        Assert.Equal("Henüz kimse eklenmedi", TodayViewModel.EmptyText);
    }

    [Fact]
    public async Task Empty_state_ends_once_somebody_is_added()
    {
        var (vm, api, _, directory) = Make(0);
        await vm.LoadCommand.ExecuteAsync(null);
        api.Elder = new Elder(1, "Yeni", null, null);

        var created = new ElderListItem(1, "Yeni", null, "Owner", ElderConsentStatus.None);
        api.Elders.Add(created); // the server has them now
        await directory.AddAndSelectAsync(created);

        Assert.False(vm.IsEmptyState);
    }

    [Fact]
    public async Task List_failure_without_a_selection_shows_the_error_not_the_empty_state()
    {
        var (vm, api, _, _) = Make(1);
        api.EldersFailure = new ApiUnavailableException();

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.False(vm.IsEmptyState);
        Assert.Equal("Sunucuya ulaşılamıyor.", vm.ErrorMessage);
    }

    [Fact]
    public async Task A_rename_updates_the_header_name()
    {
        var (vm, api, _, directory) = Make(1);
        api.Elder = new Elder(1, "Kişi 1", null, null);
        await vm.LoadCommand.ExecuteAsync(null);

        directory.Update(directory.Elders[0] with { DisplayName = "Yeni Ad" });

        Assert.Equal("Yeni Ad", vm.ElderName);
    }
}

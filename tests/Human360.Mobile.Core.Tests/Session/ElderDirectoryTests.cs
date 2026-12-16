using CommunityToolkit.Mvvm.Messaging;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Session;
using Human360.Mobile.Core.Tests.Support;

namespace Human360.Mobile.Core.Tests.Session;

public sealed class ElderDirectoryTests
{
    private static FakeHumanApi TwoElders()
    {
        var api = new FakeHumanApi();
        api.Elders.Clear();
        api.Elders.Add(new ElderListItem(1, "Ayşe Demir", 1948, "Owner", ElderConsentStatus.Active));
        api.Elders.Add(new ElderListItem(2, "Hasan Kaya", null, "Owner", ElderConsentStatus.None));
        return api;
    }

    [Fact]
    public async Task Refresh_selects_the_first_elder_by_default()
    {
        var env = new TestEnv(elderId: null);
        var directory = new ElderDirectory(TwoElders(), env.Session, env.Messenger);

        await directory.RefreshAsync();

        Assert.Equal(1, env.Session.SelectedElderId);
        Assert.Equal(2, directory.Elders.Count);
        Assert.False(directory.IsEmpty);
    }

    [Fact]
    public async Task Refresh_selects_the_remembered_elder()
    {
        var env = new TestEnv(elderId: null);
        var store = new FakeTokenStore(TestData.Stored(elderId: 2));
        var directory = new ElderDirectory(TwoElders(), env.Session, env.Messenger, store);

        await directory.RefreshAsync();

        Assert.Equal(2, env.Session.SelectedElderId);
    }

    [Fact]
    public async Task Selecting_persists_the_choice_in_the_store()
    {
        var env = new TestEnv(elderId: null);
        var store = new FakeTokenStore(TestData.Stored(elderId: 1));
        var directory = new ElderDirectory(TwoElders(), env.Session, env.Messenger, store);
        await directory.RefreshAsync();

        await directory.SelectAsync(2);

        Assert.Equal(2, env.Session.SelectedElderId);
        Assert.Equal(2, store.Current!.ElderId);
    }

    [Fact]
    public async Task A_new_directory_after_restart_reads_the_persisted_choice()
    {
        var store = new FakeTokenStore(TestData.Stored(elderId: 1));
        var first = new TestEnv(elderId: null);
        var d1 = new ElderDirectory(TwoElders(), first.Session, first.Messenger, store);
        await d1.RefreshAsync();
        await d1.SelectAsync(2);

        var second = new TestEnv(elderId: null);
        var d2 = new ElderDirectory(TwoElders(), second.Session, second.Messenger, store);
        await d2.RefreshAsync();

        Assert.Equal(2, second.Session.SelectedElderId);
    }

    [Fact]
    public async Task Selecting_an_unknown_elder_does_nothing()
    {
        var env = new TestEnv(elderId: null);
        var directory = new ElderDirectory(TwoElders(), env.Session, env.Messenger);
        await directory.RefreshAsync();

        await directory.SelectAsync(99);

        Assert.Equal(1, env.Session.SelectedElderId);
    }

    [Fact]
    public async Task Empty_list_is_the_empty_state_and_clears_the_selection()
    {
        var env = new TestEnv(elderId: 1);
        var api = new FakeHumanApi();
        api.Elders.Clear();
        var directory = new ElderDirectory(api, env.Session, env.Messenger);

        await directory.RefreshAsync();

        Assert.True(directory.IsEmpty);
        Assert.Null(env.Session.SelectedElderId);
        Assert.Null(directory.Selected);
    }

    [Fact]
    public async Task A_selected_elder_that_is_gone_falls_back_to_the_first()
    {
        var env = new TestEnv(elderId: 7);
        var directory = new ElderDirectory(TwoElders(), env.Session, env.Messenger);

        await directory.RefreshAsync();

        Assert.Equal(1, env.Session.SelectedElderId);
    }

    [Fact]
    public async Task AddAndSelect_adds_selects_and_notifies()
    {
        var env = new TestEnv(elderId: null);
        var directory = new ElderDirectory(TwoElders(), env.Session, env.Messenger);
        await directory.RefreshAsync();
        var notified = 0;
        env.Messenger.Register<object, EldersChangedMessage>(this, (_, _) => notified++);

        await directory.AddAndSelectAsync(new ElderListItem(3, "Fatma", null, "Owner", ElderConsentStatus.None));

        Assert.Equal(3, env.Session.SelectedElderId);
        Assert.Equal(3, directory.Elders.Count);
        Assert.Equal(1, notified);
    }

    [Fact]
    public async Task Refresh_failure_is_thrown_and_keeps_the_old_list()
    {
        var env = new TestEnv(elderId: null);
        var api = TwoElders();
        var directory = new ElderDirectory(api, env.Session, env.Messenger);
        await directory.RefreshAsync();
        api.EldersFailure = new ApiUnavailableException();

        await Assert.ThrowsAsync<ApiUnavailableException>(() => directory.RefreshAsync());

        Assert.Equal(2, directory.Elders.Count);
    }
}

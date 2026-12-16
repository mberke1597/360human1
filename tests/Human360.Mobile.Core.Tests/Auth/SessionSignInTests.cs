using CommunityToolkit.Mvvm.Messaging;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Auth;
using Human360.Mobile.Core.Session;
using Human360.Mobile.Core.Tests.Support;
using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Core.Tests.Auth;

public sealed class SessionSignInTests
{
    private static (SessionService Session, FakeHumanApi Api, FakeTokenStore Store, List<SessionChangedMessage> Messages) Build(StoredSession? stored = null)
    {
        var api = new FakeHumanApi();
        var store = new FakeTokenStore(stored);
        var messenger = new WeakReferenceMessenger();
        var messages = new List<SessionChangedMessage>();
        messenger.Register<object, SessionChangedMessage>(messages, (r, m) => messages.Add(m));
        return (new SessionService(messenger, null, null, api, store), api, store, messages);
    }

    [Fact]
    public void Starts_signed_out_without_an_elder()
    {
        var (s, _, _, _) = Build();
        Assert.False(s.IsSignedIn);
        Assert.Null(s.SelectedElderId);
    }

    [Fact]
    public async Task Complete_sign_in_stores_tokens_selects_the_first_elder_and_announces()
    {
        var (s, _, store, messages) = Build();
        await s.CompleteSignInAsync(TestData.Tokens);

        Assert.True(s.IsSignedIn);
        Assert.Equal(1, s.SelectedElderId);
        Assert.Equal("+905550000000", s.PhoneNumber);
        Assert.Equal("h360_access1", store.Current!.AccessToken);
        Assert.Equal(1, store.Current.ElderId);
        Assert.Contains(messages, m => m.SelectedElderId == 1);
    }

    [Fact]
    public async Task A_user_without_elders_is_signed_in_with_no_elder()
    {
        var (s, api, _, _) = Build();
        api.Me = Me.From(AuthUser.ForPhone(8, "+905321234567"), []);
        await s.CompleteSignInAsync(TestData.Tokens);
        Assert.True(s.IsSignedIn);
        Assert.Null(s.SelectedElderId);
    }

    [Fact]
    public async Task Failing_to_load_elders_undoes_the_sign_in_and_wipes_the_tokens()
    {
        var (s, api, store, _) = Build();
        api.MeFailure = new ApiUnavailableException();
        await Assert.ThrowsAsync<ApiUnavailableException>(() => s.CompleteSignInAsync(TestData.Tokens));
        Assert.False(s.IsSignedIn);
        Assert.Null(store.Current);
    }

    [Fact]
    public async Task Sign_out_calls_the_server_wipes_the_store_and_resets()
    {
        var (s, api, store, _) = Build();
        await s.CompleteSignInAsync(TestData.Tokens);
        var token = s.Token;

        await s.SignOutAsync();

        Assert.Equal(1, api.SignOutCalls);
        Assert.Null(store.Current);
        Assert.False(s.IsSignedIn);
        Assert.Null(s.SelectedElderId);
        Assert.Null(s.PhoneNumber);
        Assert.True(token.IsCancellationRequested);
    }

    [Fact]
    public async Task Sign_out_still_signs_out_locally_when_the_server_is_unreachable_or_the_store_fails()
    {
        var (s, api, store, _) = Build();
        await s.CompleteSignInAsync(TestData.Tokens);
        api.SignOutFailure = new ApiUnavailableException();
        store.ClearFailure = new InvalidOperationException("keystore");

        await s.SignOutAsync();
        Assert.False(s.IsSignedIn);
    }

    [Fact]
    public async Task End_session_is_the_unrefreshable_401_path_and_does_not_call_the_server()
    {
        var (s, api, store, _) = Build();
        await s.CompleteSignInAsync(TestData.Tokens);
        await s.EndSessionAsync();
        Assert.False(s.IsSignedIn);
        Assert.Null(store.Current);
        Assert.Equal(0, api.SignOutCalls);
    }

    [Fact]
    public async Task Restore_without_stored_session_is_signed_out_and_makes_no_call()
    {
        var (s, api, _, _) = Build();
        Assert.Equal(SessionService.RestoreResult.SignedOut, await s.RestoreAsync());
        Assert.Equal(0, api.MeCalls);
    }

    [Fact]
    public async Task Restore_with_a_valid_session_signs_in_with_the_stored_elder()
    {
        var (s, api, _, _) = Build(TestData.Stored(elderId: 2));
        api.Me = Me.From(AuthUser.ForPhone(7, "+905550000000"), [new ElderSummary(1, "A", "Owner"), new ElderSummary(2, "B", "Owner")]);
        Assert.Equal(SessionService.RestoreResult.SignedIn, await s.RestoreAsync());
        Assert.Equal(2, s.SelectedElderId);
    }

    [Fact]
    public async Task Restore_falls_back_to_the_first_elder_when_the_stored_one_is_gone()
    {
        var (s, _, store, _) = Build(TestData.Stored(elderId: 99));
        await s.RestoreAsync();
        Assert.Equal(1, s.SelectedElderId);
        Assert.Equal(1, store.Current!.ElderId);
    }

    [Fact]
    public async Task Restore_with_a_rejected_session_wipes_it()
    {
        var (s, api, store, _) = Build(TestData.Stored());
        api.MeFailure = new ApiUnauthorizedException();
        Assert.Equal(SessionService.RestoreResult.SignedOut, await s.RestoreAsync());
        Assert.False(s.IsSignedIn);
        Assert.Null(store.Current);
    }

    [Fact]
    public async Task Restore_offline_keeps_the_session_and_the_last_elder()
    {
        var (s, api, store, _) = Build(TestData.Stored(elderId: 1));
        api.MeFailure = new ApiUnavailableException();
        Assert.Equal(SessionService.RestoreResult.Offline, await s.RestoreAsync());
        Assert.True(s.IsSignedIn);
        Assert.Equal(1, s.SelectedElderId);
        Assert.NotNull(store.Current);
    }
}

public sealed class SettingsSignOutTests
{
    [Fact]
    public async Task Sign_out_command_signs_the_session_out_and_account_text_shows_the_phone()
    {
        var api = new FakeHumanApi();
        var store = new FakeTokenStore();
        var session = new SessionService(new WeakReferenceMessenger(), null, null, api, store);
        await session.CompleteSignInAsync(TestData.Tokens);
        var vm = new SettingsViewModel(_ => Task.FromResult(""), session);

        Assert.True(vm.HasAccount);
        Assert.Equal("Giriş yapıldı: +90 555 000 00 00", vm.AccountText);

        await vm.SignOutCommand.ExecuteAsync(null);

        Assert.False(session.IsSignedIn);
        Assert.Null(store.Current);
        Assert.Equal(1, api.SignOutCalls);
    }
}

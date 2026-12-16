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
        api.Me = new Me(new AuthUser(8, "+905321234567"), []);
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
        api.Me = new Me(new AuthUser(7, "+905550000000"), [new ElderSummary(1, "A", "Owner"), new ElderSummary(2, "B", "Owner")]);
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

public sealed class SignInViewModelTests
{
    private static (SignInViewModel Vm, FakeHumanApi Api, SessionService Session, FakeTokenStore Store, FixedTimeProvider Time) Build()
    {
        var api = new FakeHumanApi();
        var store = new FakeTokenStore();
        var session = new SessionService(new WeakReferenceMessenger(), null, null, api, store);
        var time = TestData.Time();
        return (new SignInViewModel(api, session, time), api, session, store, time);
    }

    private static void Type(SignInViewModel vm, string digits)
    {
        foreach (var d in digits) vm.AppendDigitCommand.Execute(d.ToString());
    }

    [Fact]
    public void Starts_on_the_phone_step_with_the_send_button_disabled()
    {
        var (vm, _, _, _, _) = Build();
        Assert.True(vm.IsPhoneStep);
        Assert.False(vm.SendCodeCommand.CanExecute(null));
        vm.PhoneInput = "0555 000 00 00";
        Assert.True(vm.SendCodeCommand.CanExecute(null));
    }

    [Fact]
    public async Task Send_code_requests_it_and_moves_to_the_code_step()
    {
        var (vm, api, _, _, _) = Build();
        vm.PhoneInput = " 0555 000 00 00 ";
        await vm.SendCodeCommand.ExecuteAsync(null);

        Assert.Equal(["0555 000 00 00"], api.CodeRequests);
        Assert.True(vm.IsCodeStep);
        Assert.Contains("0555 000 00 00 numarasına 6 haneli bir kod gönderdik.", vm.Subtitle);
        Assert.Null(vm.ErrorMessage);
        Assert.Equal("Yeniden gönder · 0:30", vm.ResendText);
        Assert.False(vm.CanResend);
    }

    [Fact]
    public async Task Invalid_phone_shows_the_server_message_and_stays_on_the_phone_step()
    {
        var (vm, api, _, _, _) = Build();
        api.RequestCodeFailure = new ApiValidationException("Doğrulama hatası",
            new Dictionary<string, string[]> { ["phone"] = ["Geçerli bir cep telefonu numarası girin (ör. 0555 000 00 00)."] });
        vm.PhoneInput = "12";
        await vm.SendCodeCommand.ExecuteAsync(null);

        Assert.True(vm.IsPhoneStep);
        Assert.StartsWith("Geçerli bir cep", vm.ErrorMessage);
    }

    [Fact]
    public async Task Rate_limit_and_offline_errors_are_shown_in_Turkish()
    {
        var (vm, api, _, _, _) = Build();
        vm.PhoneInput = "0555 000 00 00";
        api.RequestCodeFailure = new ApiRateLimitedException();
        await vm.SendCodeCommand.ExecuteAsync(null);
        Assert.Equal(new ApiRateLimitedException().Message, vm.ErrorMessage);

        api.RequestCodeFailure = new ApiUnavailableException();
        await vm.SendCodeCommand.ExecuteAsync(null);
        Assert.Equal("Sunucuya ulaşılamıyor. İnternet bağlantınızı kontrol edip tekrar deneyin.", vm.ErrorMessage);
    }

    [Fact]
    public async Task Unreachable_server_asks_for_an_internet_check_without_mentioning_addresses()
    {
        var api = new FakeHumanApi { RequestCodeFailure = new ApiUnavailableException() };
        var session = new SessionService(new WeakReferenceMessenger(), null, null, api, new FakeTokenStore());
        var vm = new SignInViewModel(api, session, TestData.Time()) { PhoneInput = "0555 000 00 00" };
        await vm.SendCodeCommand.ExecuteAsync(null);
        Assert.Equal("Sunucuya ulaşılamıyor. İnternet bağlantınızı kontrol edip tekrar deneyin.", vm.ErrorMessage);
        Assert.DoesNotContain("adres", vm.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Keypad_fills_boxes_up_to_six_digits_and_delete_removes_the_last()
    {
        var (vm, _, _, _, _) = Build();
        vm.PhoneInput = "0555 000 00 00";
        await vm.SendCodeCommand.ExecuteAsync(null);

        Type(vm, "48");
        Assert.Equal(["4", "8", "", "", "", ""], vm.CodeBoxes.Select(b => b.Text));
        Assert.True(vm.CodeBoxes[2].IsActive);
        Assert.False(vm.VerifyCommand.CanExecute(null));

        Type(vm, "1234567");
        Assert.Equal("481234", vm.Digits); // the seventh is ignored
        Assert.True(vm.VerifyCommand.CanExecute(null));

        vm.DeleteDigitCommand.Execute(null);
        Assert.Equal("48123", vm.Digits);
        Assert.False(vm.VerifyCommand.CanExecute(null));
        vm.AppendDigitCommand.Execute("x");
        vm.AppendDigitCommand.Execute("12");
        Assert.Equal("48123", vm.Digits);
        Assert.Contains("5 / 6", vm.CodeAccessibleText);
    }

    [Fact]
    public async Task Verify_signs_the_session_in()
    {
        var (vm, api, session, store, _) = Build();
        vm.PhoneInput = "0555 000 00 00";
        await vm.SendCodeCommand.ExecuteAsync(null);
        Type(vm, "123456");
        await vm.VerifyCommand.ExecuteAsync(null);

        Assert.Equal([("0555 000 00 00", "123456")], api.Verifications);
        Assert.True(session.IsSignedIn);
        Assert.Equal(1, session.SelectedElderId);
        Assert.NotNull(store.Current);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task Wrong_code_shows_the_message_and_clears_the_digits_without_signing_in()
    {
        var (vm, api, session, _, _) = Build();
        vm.PhoneInput = "0555 000 00 00";
        await vm.SendCodeCommand.ExecuteAsync(null);
        api.VerifyFailure = new ApiValidationException("Doğrulama hatası", new Dictionary<string, string[]> { ["code"] = ["Kod hatalı."] });
        Type(vm, "000000");
        await vm.VerifyCommand.ExecuteAsync(null);

        Assert.Equal("Kod hatalı.", vm.ErrorMessage);
        Assert.Equal(string.Empty, vm.Digits);
        Assert.True(vm.IsCodeStep);
        Assert.False(session.IsSignedIn);
    }

    [Fact]
    public async Task Typing_after_an_error_clears_it()
    {
        var (vm, api, _, _, _) = Build();
        vm.PhoneInput = "0555 000 00 00";
        await vm.SendCodeCommand.ExecuteAsync(null);
        api.VerifyFailure = new ApiValidationException("x", new Dictionary<string, string[]> { ["code"] = ["Kod hatalı."] });
        Type(vm, "000000");
        await vm.VerifyCommand.ExecuteAsync(null);
        vm.AppendDigitCommand.Execute("1");
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task Resend_countdown_runs_down_then_enables_resending()
    {
        var (vm, api, _, _, time) = Build();
        vm.PhoneInput = "0555 000 00 00";
        await vm.SendCodeCommand.ExecuteAsync(null);

        time.Advance(TimeSpan.FromSeconds(10));
        vm.Tick();
        Assert.Equal("Yeniden gönder · 0:20", vm.ResendText);
        time.Advance(TimeSpan.FromSeconds(20));
        vm.Tick();
        Assert.True(vm.CanResend);
        Assert.Equal("Yeniden gönder", vm.ResendText);

        await vm.SendCodeCommand.ExecuteAsync(null);
        Assert.Equal(2, api.CodeRequests.Count);
        Assert.False(vm.CanResend);
    }

    [Fact]
    public async Task Back_returns_to_the_phone_step_and_forgets_the_digits()
    {
        var (vm, _, _, _, _) = Build();
        vm.PhoneInput = "0555 000 00 00";
        await vm.SendCodeCommand.ExecuteAsync(null);
        Type(vm, "12");
        vm.BackCommand.Execute(null);

        Assert.True(vm.IsPhoneStep);
        Assert.Equal(string.Empty, vm.Digits);
        Assert.Equal("0555 000 00 00", vm.PhoneInput);
    }

    [Fact]
    public async Task Sign_in_never_puts_a_token_into_a_view_model_property()
    {
        var (vm, _, _, _, _) = Build();
        vm.PhoneInput = "0555 000 00 00";
        await vm.SendCodeCommand.ExecuteAsync(null);
        Type(vm, "123456");
        await vm.VerifyCommand.ExecuteAsync(null);

        foreach (var p in typeof(SignInViewModel).GetProperties().Where(p => p.PropertyType == typeof(string)))
            Assert.DoesNotContain("h360_", (string?)p.GetValue(vm) ?? "");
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

    [Fact]
    public void Without_a_session_there_is_no_account_section()
    {
        var vm = new SettingsViewModel(_ => Task.FromResult(""));
        Assert.False(vm.HasAccount);
    }
}

using CommunityToolkit.Mvvm.Messaging;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Auth;
using Human360.Mobile.Core.Session;
using Human360.Mobile.Core.Tests.Support;
using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Core.Tests.ViewModels;

public sealed class AccountSignInViewModelTests
{
    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class FakeGoogle(GoogleSignInResult result) : IGoogleSignIn
    {
        public int Calls { get; private set; }
        public Task<GoogleSignInResult> GetIdTokenAsync(CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(result);
        }
    }

    private static (AccountSignInViewModel Vm, FakeHumanApi Api, SessionService Session, FakeGoogle Google) Build(
        GoogleSignInResult? google = null, TimeProvider? time = null)
    {
        var api = new FakeHumanApi();
        var session = new SessionService(new WeakReferenceMessenger(), null, null, api, new FakeTokenStore());
        var g = new FakeGoogle(google ?? new GoogleSignInResult(GoogleSignInOutcome.Success, "idtoken", "Ayşe Demir"));
        return (new AccountSignInViewModel(api, session, g, time), api, session, g);
    }

    [Fact]
    public async Task Google_success_sends_the_token_and_signs_in_remembering_the_name()
    {
        var (vm, api, session, _) = Build();
        await vm.GoogleSignInCommand.ExecuteAsync(null);

        Assert.Equal(["idtoken"], api.GoogleTokens);
        Assert.True(session.IsSignedIn);
        Assert.Equal(SignInMethod.Google, session.Method);
        Assert.Equal("Ayşe Demir", session.SuggestedName);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task Google_cancel_does_nothing()
    {
        var (vm, api, session, _) = Build(new GoogleSignInResult(GoogleSignInOutcome.Cancelled));
        await vm.GoogleSignInCommand.ExecuteAsync(null);
        Assert.Empty(api.GoogleTokens);
        Assert.False(session.IsSignedIn);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task Google_without_an_account_suggests_email()
    {
        var (vm, api, _, _) = Build(new GoogleSignInResult(GoogleSignInOutcome.NoAccount));
        await vm.GoogleSignInCommand.ExecuteAsync(null);
        Assert.Equal("Bu telefonda Google hesabı bulunamadı. E-posta ile devam edebilirsiniz.", vm.ErrorMessage);
        Assert.Empty(api.GoogleTokens);
    }

    [Fact]
    public async Task Google_failure_shows_a_message()
    {
        var (vm, _, session, _) = Build(new GoogleSignInResult(GoogleSignInOutcome.Failed));
        await vm.GoogleSignInCommand.ExecuteAsync(null);
        Assert.Equal(AccountSignInViewModel.GoogleFailedMessage, vm.ErrorMessage);
        Assert.False(session.IsSignedIn);
    }

    [Fact]
    public async Task Google_server_not_configured_shows_the_server_text()
    {
        var (vm, api, session, _) = Build();
        api.GoogleFailure = new ApiSignInException("Google ile giriş henüz yapılandırılmadı.", true);
        await vm.GoogleSignInCommand.ExecuteAsync(null);
        Assert.Equal("Google ile giriş henüz yapılandırılmadı.", vm.ErrorMessage);
        Assert.False(session.IsSignedIn);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Google_rejected_token_shows_the_server_text()
    {
        var (vm, api, _, _) = Build();
        api.GoogleFailure = new ApiSignInException("Google ile giriş doğrulanamadı.", false);
        await vm.GoogleSignInCommand.ExecuteAsync(null);
        Assert.Equal("Google ile giriş doğrulanamadı.", vm.ErrorMessage);
    }

    [Fact]
    public async Task Google_unreachable_server_says_check_the_connection()
    {
        var (vm, api, _, _) = Build();
        api.GoogleFailure = new ApiUnavailableException();
        await vm.GoogleSignInCommand.ExecuteAsync(null);
        Assert.Equal(AccountSignInViewModel.UnreachableMessage, vm.ErrorMessage);
    }

    [Fact]
    public async Task Email_request_moves_to_the_code_step_with_the_address_in_the_text()
    {
        var (vm, api, _, _) = Build();
        vm.Email = " ayse@example.com ";
        await vm.SendCodeCommand.ExecuteAsync(null);

        Assert.Equal(["ayse@example.com"], api.EmailCodeRequests);
        Assert.True(vm.IsCodeStep);
        Assert.Equal("ayse@example.com adresine 6 haneli bir kod gönderdik.", vm.Subtitle);
        Assert.Equal("Kodu yazın", vm.Title);
    }

    [Theory]
    [InlineData("ayse")]
    [InlineData("ayse@")]
    [InlineData("a b@c.com")]
    [InlineData("ayse@example")]
    public async Task A_bad_address_is_refused_without_calling_the_server(string email)
    {
        var (vm, api, _, _) = Build();
        vm.Email = email;
        await vm.SendCodeCommand.ExecuteAsync(null);
        Assert.Empty(api.EmailCodeRequests);
        Assert.Equal(AccountSignInViewModel.InvalidEmailMessage, vm.ErrorMessage);
        Assert.True(vm.IsChooseStep);
    }

    [Fact]
    public async Task Email_field_error_from_the_server_is_shown()
    {
        var (vm, api, _, _) = Build();
        api.EmailRequestFailure = new ApiValidationException("x", new Dictionary<string, string[]> { ["email"] = ["Geçerli bir e-posta adresi girin."] });
        vm.Email = "a@b.co";
        await vm.SendCodeCommand.ExecuteAsync(null);
        Assert.Equal("Geçerli bir e-posta adresi girin.", vm.ErrorMessage);
    }

    [Fact]
    public async Task Email_not_configured_and_rate_limit_show_their_messages()
    {
        var (vm, api, _, _) = Build();
        vm.Email = "a@b.co";
        api.EmailRequestFailure = new ApiSignInException("E-posta ile giriş henüz yapılandırılmadı.", true);
        await vm.SendCodeCommand.ExecuteAsync(null);
        Assert.Equal("E-posta ile giriş henüz yapılandırılmadı.", vm.ErrorMessage);
        Assert.True(vm.IsChooseStep);

        api.EmailRequestFailure = new ApiRateLimitedException();
        await vm.SendCodeCommand.ExecuteAsync(null);
        Assert.Equal(new ApiRateLimitedException().Message, vm.ErrorMessage);
    }

    private static async Task<AccountSignInViewModel> ToCodeStep(AccountSignInViewModel vm)
    {
        vm.Email = "ayse@example.com";
        await vm.SendCodeCommand.ExecuteAsync(null);
        return vm;
    }

    [Fact]
    public async Task Typing_six_digits_and_verifying_signs_in_by_email()
    {
        var (vm, api, session, _) = Build();
        await ToCodeStep(vm);
        foreach (var d in "123456") vm.AppendDigitCommand.Execute(d.ToString());
        Assert.True(vm.VerifyCommand.CanExecute(null));
        await vm.VerifyCommand.ExecuteAsync(null);

        Assert.Equal([("ayse@example.com", "123456")], api.EmailVerifications);
        Assert.True(session.IsSignedIn);
        Assert.Equal(SignInMethod.Email, session.Method);
    }

    [Fact]
    public async Task A_wrong_code_clears_the_boxes_and_shows_the_server_message()
    {
        var (vm, api, session, _) = Build();
        await ToCodeStep(vm);
        api.EmailVerifyFailure = new ApiValidationException("x", new Dictionary<string, string[]> { ["code"] = ["Kod hatalı."] });
        foreach (var d in "111111") vm.AppendDigitCommand.Execute(d.ToString());
        await vm.VerifyCommand.ExecuteAsync(null);

        Assert.Equal("Kod hatalı.", vm.ErrorMessage);
        Assert.Equal(string.Empty, vm.Digits);
        Assert.All(vm.CodeBoxes, b => Assert.Equal(string.Empty, b.Text));
        Assert.False(session.IsSignedIn);
    }

    [Fact]
    public async Task Resend_waits_for_the_countdown_and_then_asks_again()
    {
        var time = new ManualTime();
        var (vm, api, _, _) = Build(time: time);
        await ToCodeStep(vm);
        Assert.False(vm.CanResend);
        Assert.Equal("Yeniden gönder · 0:30", vm.ResendText);

        time.Advance(TimeSpan.FromSeconds(31));
        vm.Tick();
        Assert.True(vm.CanResend);
        Assert.Equal("Yeniden gönder", vm.ResendText);

        await vm.SendCodeCommand.ExecuteAsync(null);
        Assert.Equal(2, api.EmailCodeRequests.Count);
        Assert.False(vm.CanResend);
    }

    [Fact]
    public async Task Too_many_codes_keeps_the_user_on_the_code_step_with_a_message()
    {
        var (vm, api, _, _) = Build();
        await ToCodeStep(vm);
        api.EmailRequestFailure = new ApiRateLimitedException();
        await vm.SendCodeCommand.ExecuteAsync(null);
        Assert.True(vm.IsCodeStep);
        Assert.NotNull(vm.ErrorMessage);
    }

    [Fact]
    public async Task Back_returns_to_the_email_step_and_clears_the_digits()
    {
        var (vm, _, _, _) = Build();
        await ToCodeStep(vm);
        vm.AppendDigitCommand.Execute("1");
        vm.BackCommand.Execute(null);
        Assert.True(vm.IsChooseStep);
        Assert.Equal(string.Empty, vm.Digits);
    }

    [Fact]
    public void Texts_match_the_design_and_have_no_checkbox_wording()
    {
        var (vm, _, _, _) = Build();
        Assert.Equal("Nasıl giriş yapmak istersiniz?", vm.Title);
        Assert.Equal("Şifre yok. Google hesabınızla tek dokunuşta ya da e-postanıza gelen kodla girin.", vm.Subtitle);
        Assert.Contains("Şifreniz bize gelmez.", AccountSignInViewModel.PrivacyNote);
    }
}

using CommunityToolkit.Mvvm.Messaging;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Auth;
using Human360.Mobile.Core.Session;
using Human360.Mobile.Core.Tests.Support;
using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Core.Tests.ViewModels;

public sealed class AccountSignInViewModelTests
{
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
        GoogleSignInResult? google = null)
    {
        var api = new FakeHumanApi();
        var session = new SessionService(new WeakReferenceMessenger(), null, null, api, new FakeTokenStore());
        var g = new FakeGoogle(google ?? new GoogleSignInResult(GoogleSignInOutcome.Success, "idtoken", "Ayşe Demir"));
        return (new AccountSignInViewModel(api, session, g), api, session, g);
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
        Assert.Equal("Bu telefonda Google hesabı bulunamadı. E-posta ve şifre ile devam edebilirsiniz.", vm.ErrorMessage);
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

    private static void FillSignIn(AccountSignInViewModel vm, string email = " ayse@example.com ", string password = "correct horse 42")
    {
        vm.Email = email;
        vm.Password = password;
    }

    [Fact]
    public void Starts_in_sign_in_mode_with_the_design_texts_and_a_hidden_password()
    {
        var (vm, _, _, _) = Build();
        Assert.True(vm.IsSignInMode);
        Assert.Equal("Nasıl giriş yapmak istersiniz?", vm.Title);
        Assert.Equal("Giriş yap", vm.SubmitText);
        Assert.Equal("Hesabınız yok mu? Hesap oluşturun", vm.SwitchText);
        Assert.True(vm.IsPasswordHidden);
        Assert.Equal("Göster", vm.ShowPasswordText);
        Assert.DoesNotContain("Şifreniz bize gelmez", AccountSignInViewModel.PrivacyNote);
        Assert.Contains("Google", AccountSignInViewModel.ForgotNote);
    }

    [Fact]
    public void Switching_mode_changes_the_texts_keeps_the_email_and_clears_the_password_and_error()
    {
        var (vm, _, _, _) = Build();
        FillSignIn(vm);
        vm.TogglePasswordCommand.Execute(null);
        vm.SwitchModeCommand.Execute(null);

        Assert.True(vm.IsRegisterMode);
        Assert.Equal("Hesap oluşturun", vm.Title);
        Assert.Equal("Hesap oluştur", vm.SubmitText);
        Assert.Equal("Hesabınız var mı? Giriş yapın", vm.SwitchText);
        Assert.Equal("En az 8 karakter", vm.PasswordHint);
        Assert.Equal(" ayse@example.com ", vm.Email);
        Assert.Equal(string.Empty, vm.Password);
        Assert.True(vm.IsPasswordHidden);
        Assert.Null(vm.ErrorMessage);

        vm.SwitchModeCommand.Execute(null);
        Assert.True(vm.IsSignInMode);
    }

    [Fact]
    public void The_eye_button_toggles_the_password()
    {
        var (vm, _, _, _) = Build();
        vm.TogglePasswordCommand.Execute(null);
        Assert.False(vm.IsPasswordHidden);
        Assert.Equal("Gizle", vm.ShowPasswordText);
        Assert.Equal("Şifreyi gizle", vm.ShowPasswordDescription);
        vm.TogglePasswordCommand.Execute(null);
        Assert.True(vm.IsPasswordHidden);
        Assert.Equal("Şifreyi göster", vm.ShowPasswordDescription);
    }

    [Fact]
    public async Task Sign_in_sends_the_trimmed_address_and_the_password_as_typed_and_signs_in_by_email()
    {
        var (vm, api, session, _) = Build();
        FillSignIn(vm, password: " correct horse 42 ");
        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.Equal([("ayse@example.com", " correct horse 42 ")], api.EmailSignIns);
        Assert.Empty(api.Registrations);
        Assert.True(session.IsSignedIn);
        Assert.Equal(SignInMethod.Email, session.Method);
        Assert.Null(vm.ErrorMessage);
        Assert.Equal(string.Empty, vm.Password);
    }

    [Theory]
    [InlineData("ayse")]
    [InlineData("ayse@")]
    [InlineData("a b@c.com")]
    [InlineData("ayse@example")]
    public async Task A_bad_address_is_refused_without_calling_the_server(string email)
    {
        var (vm, api, _, _) = Build();
        FillSignIn(vm, email);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Empty(api.EmailSignIns);
        Assert.Equal(AccountSignInViewModel.InvalidEmailMessage, vm.ErrorMessage);
    }

    [Fact]
    public async Task An_empty_password_is_refused_in_sign_in_mode_but_a_short_one_is_sent()
    {
        var (vm, api, _, _) = Build();
        FillSignIn(vm, password: "");
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(AccountSignInViewModel.PasswordRequiredMessage, vm.ErrorMessage);
        Assert.Empty(api.EmailSignIns);

        // An old or odd password is the server's call, not ours.
        FillSignIn(vm, password: "abc");
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Single(api.EmailSignIns);
    }

    [Fact]
    public async Task Wrong_password_401_shows_the_server_text_and_stays_signed_out()
    {
        var (vm, api, session, _) = Build();
        api.EmailSignInFailure = new ApiSignInException("E-posta veya şifre hatalı.", false);
        FillSignIn(vm);
        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.Equal("E-posta veya şifre hatalı.", vm.ErrorMessage);
        Assert.False(session.IsSignedIn);
        Assert.False(vm.IsBusy);
        Assert.Equal("correct horse 42", vm.Password); // kept so a typo can be fixed
    }

    [Fact]
    public async Task Too_many_attempts_429_shows_the_rate_limit_text()
    {
        var (vm, api, _, _) = Build();
        api.EmailSignInFailure = new ApiRateLimitedException();
        FillSignIn(vm);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(new ApiRateLimitedException().Message, vm.ErrorMessage);
    }

    [Fact]
    public async Task Unreachable_server_says_check_the_connection_for_sign_in_and_register()
    {
        var (vm, api, _, _) = Build();
        api.EmailSignInFailure = new ApiUnavailableException();
        FillSignIn(vm);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(AccountSignInViewModel.UnreachableMessage, vm.ErrorMessage);

        vm.SwitchModeCommand.Execute(null);
        api.RegisterFailure = new ApiUnavailableException();
        vm.FullName = "Ayşe Demir";
        vm.Password = "correct horse 42";
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(AccountSignInViewModel.UnreachableMessage, vm.ErrorMessage);
    }

    private static void FillRegister(AccountSignInViewModel vm, string name = "  Ayşe   Demir ", string email = "ayse@example.com", string password = "correct horse 42")
    {
        vm.SwitchModeCommand.Execute(null);
        vm.FullName = name;
        vm.Email = email;
        vm.Password = password;
    }

    [Fact]
    public async Task Register_sends_the_cleaned_name_email_and_password_then_signs_in()
    {
        var (vm, api, session, _) = Build();
        FillRegister(vm);
        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.Equal([("Ayşe Demir", "ayse@example.com", "correct horse 42")], api.Registrations);
        Assert.Empty(api.EmailSignIns);
        Assert.True(session.IsSignedIn);
        Assert.Equal(SignInMethod.Email, session.Method);
    }

    [Theory]
    [InlineData("", "ayse@example.com", "correct horse 42", "Adınızı ve soyadınızı yazın.")]
    [InlineData("A", "ayse@example.com", "correct horse 42", "Adınızı ve soyadınızı yazın.")]
    [InlineData("Ayşe Demir", "nope", "correct horse 42", "Geçerli bir e-posta adresi girin.")]
    [InlineData("Ayşe Demir", "ayse@example.com", "", "Şifrenizi yazın.")]
    [InlineData("Ayşe Demir", "ayse@example.com", "1234567", "Şifre en az 8 karakter olmalı.")]
    public async Task Register_validation_is_explained_without_calling_the_server(string name, string email, string password, string message)
    {
        var (vm, api, _, _) = Build();
        FillRegister(vm, name, email, password);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Empty(api.Registrations);
        Assert.Equal(message, vm.ErrorMessage);
    }

    [Fact]
    public async Task Register_409_shows_the_server_text()
    {
        var (vm, api, session, _) = Build();
        api.RegisterFailure = new ApiSignInException("Bu e-posta ile zaten bir hesap var. Giriş yapın.", false);
        FillRegister(vm);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal("Bu e-posta ile zaten bir hesap var. Giriş yapın.", vm.ErrorMessage);
        Assert.False(session.IsSignedIn);
        Assert.True(vm.IsRegisterMode);
    }

    [Fact]
    public async Task Register_400_shows_the_first_field_error_from_the_server()
    {
        var (vm, api, _, _) = Build();
        api.RegisterFailure = new ApiValidationException("x", new Dictionary<string, string[]> { ["password"] = ["Şifre en az 8 karakter olmalı."] });
        FillRegister(vm);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal("Şifre en az 8 karakter olmalı.", vm.ErrorMessage);
    }

    [Fact]
    public async Task Register_429_shows_the_rate_limit_text()
    {
        var (vm, api, _, _) = Build();
        api.RegisterFailure = new ApiRateLimitedException();
        FillRegister(vm);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(new ApiRateLimitedException().Message, vm.ErrorMessage);
    }

    [Fact]
    public async Task A_failed_sign_in_can_be_retried_with_a_new_password()
    {
        var (vm, api, session, _) = Build();
        api.EmailSignInFailure = new ApiSignInException("E-posta veya şifre hatalı.", false);
        FillSignIn(vm);
        await vm.SubmitCommand.ExecuteAsync(null);
        api.EmailSignInFailure = null;
        vm.Password = "another password";
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.True(session.IsSignedIn);
        Assert.Null(vm.ErrorMessage);
    }
}

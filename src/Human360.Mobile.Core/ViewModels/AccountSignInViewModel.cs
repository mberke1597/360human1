using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Auth;
using Human360.Mobile.Core.Session;

namespace Human360.Mobile.Core.ViewModels;

public enum AccountSignInMode
{
    /// <summary>"Nasıl giriş yapmak istersiniz?": Google, or e-mail and password.</summary>
    SignIn,
    /// <summary>"Hesap oluşturun": name, e-mail and password.</summary>
    Register,
}

/// <summary>
/// The real sign-in (D73, D75, superseded by e-mail + password): "Giriş" with Google or with e-mail and password, and "Hesap oluşturun"
/// for a new e-mail account. No code step. There is no "forgot password": the screen points to Google sign-in.
/// The phone-plus-code screen (<see cref="SignInViewModel"/>) stays for Debug builds only.
/// </summary>
public sealed partial class AccountSignInViewModel : ObservableObject
{
    public const int PasswordMinLength = 8;
    public const string NoGoogleAccountMessage = "Bu telefonda Google hesabı bulunamadı. E-posta ve şifre ile devam edebilirsiniz.";
    public const string GoogleFailedMessage = "Google ile giriş yapılamadı. Tekrar deneyin ya da e-posta ile devam edin.";
    public const string InvalidEmailMessage = "Geçerli bir e-posta adresi girin.";
    public const string NameRequiredMessage = "Adınızı ve soyadınızı yazın.";
    public const string PasswordRequiredMessage = "Şifrenizi yazın.";
    public const string PasswordTooShortMessage = "Şifre en az 8 karakter olmalı.";
    public const string UnreachableMessage = "Sunucuya ulaşılamıyor. İnternet bağlantınızı kontrol edip tekrar deneyin.";
    public const string PrivacyNote = "Hesap, ölçümlerin yalnızca size ve izin verdiğiniz yakınlarınıza görünmesi için gerekli.";
    public const string ForgotNote = "Şifremi unuttum yok; Google ile giriş yapın.";
    public const string NoticeLinkText = "Hesap aydınlatma metni";
    public const string NoticePlaceholder = "Hesap aydınlatma metni hazırlanıyor.";

    private readonly IHumanApi _api;
    private readonly SessionService _session;
    private readonly IGoogleSignIn _google;
    private bool _busy;

    public AccountSignInViewModel(IHumanApi api, SessionService session, IGoogleSignIn google)
    {
        _api = api;
        _session = session;
        _google = google;
    }

    public string Title => IsRegisterMode ? "Hesap oluşturun" : "Nasıl giriş yapmak istersiniz?";

    public string Subtitle => IsRegisterMode
        ? "Adınızı, e-posta adresinizi ve bir şifre yazın."
        : "Google hesabınızla tek dokunuşta ya da e-posta ve şifrenizle girin.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignInMode), nameof(IsRegisterMode), nameof(Title), nameof(Subtitle), nameof(SubmitText), nameof(SwitchText), nameof(PasswordHint))]
    public partial AccountSignInMode Mode { get; set; }

    public bool IsSignInMode => Mode == AccountSignInMode.SignIn;

    public bool IsRegisterMode => Mode == AccountSignInMode.Register;

    public string SubmitText => IsRegisterMode ? "Hesap oluştur" : "Giriş yap";

    public string SwitchText => IsRegisterMode ? "Hesabınız var mı? Giriş yapın" : "Hesabınız yok mu? Hesap oluşturun";

    public string PasswordHint => IsRegisterMode ? "En az 8 karakter" : "Şifreniz";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    public partial string FullName { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    public partial string Email { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    public partial string Password { get; set; } = string.Empty;

    /// <summary>The password is hidden until the person taps the eye button.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPasswordText), nameof(ShowPasswordDescription))]
    public partial bool IsPasswordHidden { get; set; } = true;

    public string ShowPasswordText => IsPasswordHidden ? "Göster" : "Gizle";

    public string ShowPasswordDescription => IsPasswordHidden ? "Şifreyi göster" : "Şifreyi gizle";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmit), nameof(CanGoogle), nameof(IsNotBusy))]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand), nameof(GoogleSignInCommand))]
    public partial bool IsBusy { get; set; }

    public bool IsNotBusy => !IsBusy;

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    public bool CanGoogle => !IsBusy;

    /// <summary>The button stays tappable while fields are incomplete: tapping then explains what is missing, which is kinder than a dead button.</summary>
    public bool CanSubmit => !IsBusy;

    /// <summary>"Google ile devam et". Cancel does nothing; the app switches screens when the session says signed in.</summary>
    [RelayCommand(CanExecute = nameof(CanGoogle))]
    private async Task GoogleSignInAsync()
    {
        if (_busy) return;
        await RunAsync(async ct =>
        {
            var result = await _google.GetIdTokenAsync(ct);
            switch (result.Outcome)
            {
                case GoogleSignInOutcome.Cancelled:
                    return;
                case GoogleSignInOutcome.NoAccount:
                    ErrorMessage = NoGoogleAccountMessage;
                    return;
                case GoogleSignInOutcome.Success when !string.IsNullOrEmpty(result.IdToken):
                    var tokens = await _api.SignInWithGoogleAsync(result.IdToken, ct);
                    await _session.CompleteSignInAsync(tokens, ct, SignInMethod.Google, result.DisplayName);
                    return;
                default:
                    ErrorMessage = GoogleFailedMessage;
                    return;
            }
        });
    }

    /// <summary>"Giriş yap" or "Hesap oluştur", by <see cref="Mode"/>.</summary>
    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private async Task SubmitAsync()
    {
        if (_busy) return;
        var error = Validate();
        if (error is not null)
        {
            ErrorMessage = error;
            return;
        }
        var email = Email.Trim();
        var password = Password;
        var name = string.Join(' ', FullName.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        await RunAsync(async ct =>
        {
            var register = IsRegisterMode;
            var tokens = register
                ? await _api.RegisterWithEmailAsync(name, email, password, ct)
                : await _api.SignInWithEmailAsync(email, password, ct);
            await _session.CompleteSignInAsync(tokens, ct, SignInMethod.Email);
            Password = string.Empty;
            IsPasswordHidden = true;
        });
    }

    /// <summary>"Hesabınız yok mu? Hesap oluşturun" / "Hesabınız var mı? Giriş yapın". The e-mail stays, the password does not.</summary>
    [RelayCommand]
    private void SwitchMode()
    {
        if (IsBusy) return;
        Mode = IsRegisterMode ? AccountSignInMode.SignIn : AccountSignInMode.Register;
        Password = string.Empty;
        IsPasswordHidden = true;
        ErrorMessage = null;
    }

    [RelayCommand]
    private void TogglePassword() => IsPasswordHidden = !IsPasswordHidden;

    private string? Validate()
    {
        if (IsRegisterMode && FullName.Trim().Length < 2) return NameRequiredMessage;
        if (!LooksLikeEmail(Email)) return InvalidEmailMessage;
        if (string.IsNullOrEmpty(Password)) return PasswordRequiredMessage;
        if (IsRegisterMode && Password.Length < PasswordMinLength) return PasswordTooShortMessage;
        return null;
    }

    internal static bool LooksLikeEmail(string? value)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v) || v.Length > 254 || v.Any(char.IsWhiteSpace)) return false;
        var at = v.IndexOf('@');
        return at > 0 && at == v.LastIndexOf('@') && v.IndexOf('.', at) > at + 1 && !v.EndsWith('.');
    }

    private async Task RunAsync(Func<CancellationToken, Task> work)
    {
        _busy = true;
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            await work(CancellationToken.None);
        }
        catch (ApiValidationException ex)
        {
            ErrorMessage = FirstFieldError(ex) ?? ex.Title;
        }
        catch (ApiUnavailableException)
        {
            ErrorMessage = UnreachableMessage;
        }
        catch (HumanApiException ex)
        {
            // 401 "E-posta veya şifre hatalı.", 409 "Bu e-posta ile zaten bir hesap var. Giriş yapın." and 429 carry their own Turkish text.
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
            _busy = false;
        }
    }

    private static string? FirstFieldError(ApiValidationException ex)
    {
        foreach (var field in (string[])["email", "password", "fullName", "idToken"])
            if (ex.Errors.TryGetValue(field, out var messages) && messages.Length > 0) return messages[0];
        return null;
    }
}

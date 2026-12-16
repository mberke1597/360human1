using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Auth;
using Human360.Mobile.Core.Session;

namespace Human360.Mobile.Core.ViewModels;

/// <summary>One of the six boxes of the code entry ("Kodu yazın"): the digit, and whether it is the next to fill.</summary>
public sealed partial class CodeBox : ObservableObject
{
    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsActive { get; set; }
}

public enum AccountSignInStep
{
    /// <summary>"Nasıl giriş yapmak istersiniz?": Google or an e-mail address.</summary>
    Choose,
    /// <summary>"Kodu yazın": six digits sent to the e-mail address.</summary>
    Code,
}

/// <summary>
/// The real sign-in (D73, D75): "Giriş" with Google or e-mail, then "Kodu yazın" for the e-mail code. No password.
/// The phone-plus-code screen (<see cref="SignInViewModel"/>) stays for Debug builds only.
/// </summary>
public sealed partial class AccountSignInViewModel : ObservableObject
{
    public const int CodeLength = 6;
    public const string NoGoogleAccountMessage = "Bu telefonda Google hesabı bulunamadı. E-posta ile devam edebilirsiniz.";
    public const string GoogleFailedMessage = "Google ile giriş yapılamadı. Tekrar deneyin ya da e-posta ile devam edin.";
    public const string InvalidEmailMessage = "Geçerli bir e-posta adresi girin.";
    public const string UnreachableMessage = "Sunucuya ulaşılamıyor. İnternet bağlantınızı kontrol edip tekrar deneyin.";
    public const string PrivacyNote = "Hesap, ölçümlerin yalnızca size ve izin verdiğiniz yakınlarınıza görünmesi için gerekli. Şifreniz bize gelmez.";
    public const string NoticeLinkText = "Hesap aydınlatma metni";
    public const string NoticePlaceholder = "Hesap aydınlatma metni hazırlanıyor.";

    private readonly IHumanApi _api;
    private readonly SessionService _session;
    private readonly IGoogleSignIn _google;
    private readonly TimeProvider _time;
    private DateTimeOffset _resendAvailableAt;
    private bool _busy;

    public AccountSignInViewModel(IHumanApi api, SessionService session, IGoogleSignIn google, TimeProvider? time = null)
    {
        _api = api;
        _session = session;
        _google = google;
        _time = time ?? TimeProvider.System;
        for (var i = 0; i < CodeLength; i++) CodeBoxes.Add(new CodeBox());
        RefreshBoxes();
    }

    public string Title => IsCodeStep ? "Kodu yazın" : "Nasıl giriş yapmak istersiniz?";

    public string Subtitle => IsCodeStep
        ? $"{Email.Trim()} adresine {CodeLength} haneli bir kod gönderdik."
        : "Şifre yok. Google hesabınızla tek dokunuşta ya da e-postanıza gelen kodla girin.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChooseStep), nameof(IsCodeStep), nameof(Title), nameof(Subtitle))]
    public partial AccountSignInStep Step { get; set; }

    public bool IsChooseStep => Step == AccountSignInStep.Choose;

    public bool IsCodeStep => Step == AccountSignInStep.Code;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendCode), nameof(Subtitle))]
    [NotifyCanExecuteChangedFor(nameof(SendCodeCommand))]
    public partial string Email { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanVerify), nameof(CodeAccessibleText))]
    [NotifyCanExecuteChangedFor(nameof(VerifyCommand))]
    public partial string Digits { get; set; } = string.Empty;

    public ObservableCollection<CodeBox> CodeBoxes { get; } = [];

    public string CodeAccessibleText => $"Doğrulama kodu, {Digits.Length} / {CodeLength} hane girildi";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendCode), nameof(CanVerify), nameof(CanGoogle), nameof(IsNotBusy))]
    [NotifyCanExecuteChangedFor(nameof(SendCodeCommand), nameof(VerifyCommand), nameof(GoogleSignInCommand))]
    public partial bool IsBusy { get; set; }

    public bool IsNotBusy => !IsBusy;

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    public partial string ResendText { get; set; } = "Yeniden gönder";

    [ObservableProperty]
    public partial bool CanResend { get; set; } = true;

    public bool CanGoogle => !IsBusy;

    public bool CanSendCode => !IsBusy && !string.IsNullOrWhiteSpace(Email);

    public bool CanVerify => !IsBusy && Digits.Length == CodeLength;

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

    /// <summary>"E-postama kod gönder", also "Yeniden gönder".</summary>
    [RelayCommand(CanExecute = nameof(CanSendCode))]
    private async Task SendCodeAsync()
    {
        if (_busy) return;
        if (!LooksLikeEmail(Email))
        {
            ErrorMessage = InvalidEmailMessage;
            return;
        }
        await RunAsync(async ct =>
        {
            var info = await _api.RequestEmailCodeAsync(Email.Trim(), ct);
            _resendAvailableAt = _time.GetUtcNow().AddSeconds(info.ResendAfterSeconds);
            Digits = string.Empty;
            RefreshBoxes();
            Step = AccountSignInStep.Code;
            Tick();
        });
    }

    [RelayCommand]
    private void AppendDigit(string? digit)
    {
        if (IsBusy || digit is not { Length: 1 } || !char.IsAsciiDigit(digit[0]) || Digits.Length >= CodeLength) return;
        Digits += digit;
        ErrorMessage = null;
        RefreshBoxes();
    }

    [RelayCommand]
    private void DeleteDigit()
    {
        if (IsBusy || Digits.Length == 0) return;
        Digits = Digits[..^1];
        ErrorMessage = null;
        RefreshBoxes();
    }

    [RelayCommand(CanExecute = nameof(CanVerify))]
    private async Task VerifyAsync()
    {
        if (_busy) return;
        await RunAsync(async ct =>
        {
            try
            {
                var tokens = await _api.VerifyEmailCodeAsync(Email.Trim(), Digits, ct);
                await _session.CompleteSignInAsync(tokens, ct, SignInMethod.Email);
            }
            catch (ApiValidationException)
            {
                Digits = string.Empty;
                RefreshBoxes();
                throw;
            }
        });
    }

    /// <summary>Back arrow on the code screen: returns to the e-mail field.</summary>
    [RelayCommand]
    private void Back()
    {
        if (IsBusy) return;
        Step = AccountSignInStep.Choose;
        Digits = string.Empty;
        ErrorMessage = null;
        RefreshBoxes();
    }

    /// <summary>Once a second while the code screen shows.</summary>
    public void Tick()
    {
        var left = (int)Math.Ceiling((_resendAvailableAt - _time.GetUtcNow()).TotalSeconds);
        CanResend = left <= 0;
        ResendText = left <= 0 ? "Yeniden gönder" : $"Yeniden gönder · {left / 60}:{left % 60:00}";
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
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
            _busy = false;
        }
    }

    private static string? FirstFieldError(ApiValidationException ex) =>
        ex.Errors.TryGetValue("code", out var code) && code.Length > 0 ? code[0]
        : ex.Errors.TryGetValue("email", out var email) && email.Length > 0 ? email[0]
        : ex.Errors.TryGetValue("idToken", out var token) && token.Length > 0 ? token[0]
        : null;

    private void RefreshBoxes()
    {
        for (var i = 0; i < CodeLength; i++)
        {
            CodeBoxes[i].Text = i < Digits.Length ? Digits[i].ToString() : string.Empty;
            CodeBoxes[i].IsActive = i == Digits.Length;
        }
    }
}

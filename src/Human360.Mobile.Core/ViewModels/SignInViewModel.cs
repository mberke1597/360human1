using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Human360.Mobile.Core.Api;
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

public enum SignInStep
{
    /// <summary>"Hesabınızı oluşturalım": phone number.</summary>
    Phone,
    /// <summary>"Kodu yazın": the six digits.</summary>
    Code,
}

/// <summary>
/// The two sign-in screens (design "2 · Giriş" and "3 · Kodu girin"), phone number only. No password: the server sends
/// a one-time code (in Development it is written to the API log). The code is checked by the server; a wrong, expired or
/// locked code comes back as a Turkish message that is shown as is.
/// </summary>
public sealed partial class SignInViewModel : ObservableObject
{
    public const int CodeLength = 6;

    private readonly IHumanApi _api;
    private readonly SessionService _session;
    private readonly TimeProvider _time;
    private DateTimeOffset _resendAvailableAt;
    private bool _busy;

    /// <summary>Shown when the API cannot be reached, so the user knows to check the internet connection.</summary>
    public const string UnreachableMessage = "Sunucuya ulaşılamıyor. İnternet bağlantınızı kontrol edip tekrar deneyin.";

    public SignInViewModel(IHumanApi api, SessionService session, TimeProvider? time = null)
    {
        _api = api;
        _session = session;
        _time = time ?? TimeProvider.System;
        for (var i = 0; i < CodeLength; i++) CodeBoxes.Add(new CodeBox());
        RefreshBoxes();
    }

    public string Title => IsCodeStep ? "Kodu yazın" : "Hesabınızı oluşturalım";

    public string Subtitle => IsCodeStep
        ? $"{PhoneInput.Trim()} numarasına {CodeLength} haneli bir kod gönderdik."
        : $"Şifre yok. Size {CodeLength} haneli bir kod göndereceğiz, onu yazmanız yeterli.";

    public const string PrivacyNote = "Hesap, ölçümlerin yalnızca size ve sizin izin verdiğiniz yakınlarınıza görünmesi için gerekli.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPhoneStep), nameof(IsCodeStep), nameof(Title), nameof(Subtitle))]
    public partial SignInStep Step { get; set; }

    public bool IsPhoneStep => Step == SignInStep.Phone;

    public bool IsCodeStep => Step == SignInStep.Code;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendCode), nameof(Subtitle))]
    [NotifyCanExecuteChangedFor(nameof(SendCodeCommand))]
    public partial string PhoneInput { get; set; } = string.Empty;

    /// <summary>The digits typed so far (at most <see cref="CodeLength"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanVerify), nameof(CodeAccessibleText))]
    [NotifyCanExecuteChangedFor(nameof(VerifyCommand))]
    public partial string Digits { get; set; } = string.Empty;

    public ObservableCollection<CodeBox> CodeBoxes { get; } = [];

    /// <summary>For TalkBack: how many digits are in, never the digits themselves read out of context.</summary>
    public string CodeAccessibleText => $"Doğrulama kodu, {Digits.Length} / {CodeLength} hane girildi";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendCode), nameof(CanVerify), nameof(IsNotBusy))]
    [NotifyCanExecuteChangedFor(nameof(SendCodeCommand), nameof(VerifyCommand))]
    public partial bool IsBusy { get; set; }

    public bool IsNotBusy => !IsBusy;

    /// <summary>Turkish message of the last failed step; null otherwise.</summary>
    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    /// <summary>"Yeniden gönder" while the wait is over, else "Yeniden gönder · 0:42".</summary>
    [ObservableProperty]
    public partial string ResendText { get; set; } = "Yeniden gönder";

    [ObservableProperty]
    public partial bool CanResend { get; set; } = true;

    public bool CanSendCode => !IsBusy && !string.IsNullOrWhiteSpace(PhoneInput);

    public bool CanVerify => !IsBusy && Digits.Length == CodeLength;

    /// <summary>Asks the server for a code and shows the code screen. Also the "Yeniden gönder" action.</summary>
    [RelayCommand(CanExecute = nameof(CanSendCode))]
    private async Task SendCodeAsync()
    {
        if (_busy) return;
        await RunAsync(async ct =>
        {
            var info = await _api.RequestCodeAsync(PhoneInput.Trim(), ct);
            _resendAvailableAt = _time.GetUtcNow().AddSeconds(info.ResendAfterSeconds);
            Digits = string.Empty;
            RefreshBoxes();
            Step = SignInStep.Code;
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

    /// <summary>"Devam et": checks the code with the server and signs in. The app switches screens when the session says signed in.</summary>
    [RelayCommand(CanExecute = nameof(CanVerify))]
    private async Task VerifyAsync()
    {
        if (_busy) return;
        await RunAsync(async ct =>
        {
            try
            {
                var tokens = await _api.VerifyCodeAsync(PhoneInput.Trim(), Digits, ct);
                await _session.CompleteSignInAsync(tokens, ct);
            }
            catch (ApiValidationException)
            {
                Digits = string.Empty; // a wrong code is retyped from the start
                RefreshBoxes();
                throw;
            }
        });
    }

    /// <summary>Back arrow on the code screen: returns to the phone number.</summary>
    [RelayCommand]
    private void Back()
    {
        if (IsBusy) return;
        Step = SignInStep.Phone;
        Digits = string.Empty;
        ErrorMessage = null;
        RefreshBoxes();
    }

    /// <summary>Called once a second by the page while the code screen shows: updates the resend countdown.</summary>
    public void Tick()
    {
        var left = (int)Math.Ceiling((_resendAvailableAt - _time.GetUtcNow()).TotalSeconds);
        CanResend = left <= 0;
        ResendText = left <= 0 ? "Yeniden gönder" : $"Yeniden gönder · {left / 60}:{left % 60:00}";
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
        : ex.Errors.TryGetValue("phone", out var phone) && phone.Length > 0 ? phone[0]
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

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Formatting;
using Human360.Mobile.Core.Session;

namespace Human360.Mobile.Core.ViewModels;

/// <summary>"Sizi tanıyalım": name and mobile number, shown once after sign-in while the profile is incomplete.</summary>
public sealed partial class ProfileViewModel : ObservableObject
{
    public const string NameError = "Adınızı ve soyadınızı yazın (2 ile 80 harf arası).";
    public const string PhoneError = "Geçerli bir cep telefonu yazın, örneğin 532 123 45 67.";
    public const string GoogleNameHint = "Google hesabınızdaki adı yazdık; değiştirebilirsiniz.";
    public const string PhoneHint = "Giriş için kullanılmaz. Ailenizin size ulaşabilmesi için istiyoruz.";

    private readonly IHumanApi _api;
    private readonly SessionService _session;

    public ProfileViewModel(IHumanApi api, SessionService session)
    {
        _api = api;
        _session = session;
        var profile = session.Profile;
        FullName = !string.IsNullOrWhiteSpace(profile?.FullName) ? profile!.FullName! : session.SuggestedName?.Trim() ?? string.Empty;
        // Show the national part only: the "+90" is its own box.
        PhoneInput = TurkishPhone.TryNational(profile?.Phone) ?? string.Empty;
        IsGoogle = session.Method == SignInMethod.Google;
        Email = profile?.Email ?? string.Empty;
        ShowNameHint = IsGoogle && !string.IsNullOrWhiteSpace(session.SuggestedName) && FullName == session.SuggestedName.Trim();
    }

    public bool IsGoogle { get; }

    public string Email { get; }

    /// <summary>"Google ile giriş yapıldı", "E-posta ile giriş yapıldı" or, after a restore or a phone sign-in, just "Giriş yapıldı".</summary>
    public string MethodText => _session.Method switch
    {
        SignInMethod.Google => "Google ile giriş yapıldı",
        SignInMethod.Email => "E-posta ile giriş yapıldı",
        _ => "Giriş yapıldı",
    };

    public bool HasEmail => Email.Length > 0;

    public bool ShowNameHint { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string FullName { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string PhoneInput { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial bool IsBusy { get; set; }

    public bool IsNotBusy => !IsBusy;

    [ObservableProperty]
    public partial string? NameErrorMessage { get; set; }

    [ObservableProperty]
    public partial string? PhoneErrorMessage { get; set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    public static bool IsValidName(string? name)
    {
        var n = Collapse(name);
        return n.Length is >= 2 and <= 80;
    }

    private static string Collapse(string? s) => string.Join(' ', (s ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>"Devam et": checks both fields here, then saves. The app moves on when the session no longer needs a profile.</summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        NameErrorMessage = IsValidName(FullName) ? null : NameError;
        var phone = TurkishPhone.TryNormalize(PhoneInput);
        PhoneErrorMessage = phone is null ? PhoneError : null;
        ErrorMessage = null;
        if (NameErrorMessage is not null || phone is null) return;

        IsBusy = true;
        try
        {
            var user = await _api.UpdateProfileAsync(Collapse(FullName), phone, CancellationToken.None);
            _session.ApplyProfile(user);
        }
        catch (ApiValidationException ex)
        {
            if (ex.Errors.TryGetValue("fullName", out var n) && n.Length > 0) NameErrorMessage = n[0];
            if (ex.Errors.TryGetValue("phone", out var p) && p.Length > 0) PhoneErrorMessage = p[0];
            if (NameErrorMessage is null && PhoneErrorMessage is null) ErrorMessage = ex.Title;
        }
        catch (ApiUnavailableException)
        {
            ErrorMessage = AccountSignInViewModel.UnreachableMessage;
        }
        catch (HumanApiException ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanSave() => !IsBusy;

    /// <summary>"Başka hesapla gir": signs out (the app returns to the sign-in screen).</summary>
    [RelayCommand]
    private Task SignOutAsync() => _session.SignOutAsync();
}

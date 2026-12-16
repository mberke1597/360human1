using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Human360.Mobile.Core.Session;

namespace Human360.Mobile.Core.ViewModels;

/// <summary>One bundled licence in the "Lisanslar" list. The full text is read from the app package when first opened.</summary>
public sealed partial class LicenseItem(string title, string description, string assetPath) : ObservableObject
{
    public string Title { get; } = title;

    public string Description { get; } = description;

    /// <summary>Logical name of the bundled text file, for example "licenses/OFL-Figtree.txt".</summary>
    public string AssetPath { get; } = assetPath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleText))]
    public partial bool IsExpanded { get; set; }

    /// <summary>The licence text once read; null before the first time it is opened.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayText))]
    public partial string? Text { get; set; }

    /// <summary>Set when the last read failed. Kept apart from <see cref="Text"/> so the next expand reads again.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayText))]
    public partial string? ErrorText { get; set; }

    /// <summary>What the page shows: the licence text, or the error while there is no text.</summary>
    public string? DisplayText => Text ?? ErrorText;

    /// <summary>Label of the button that shows or hides the text. Also read by TalkBack together with <see cref="Title"/>.</summary>
    public string ToggleText => IsExpanded ? "Lisansı gizle" : "Lisansı göster";
}

/// <summary>Ayarlar tab: about text, disclaimer and the bundled licences (M.11, D21, D49).</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    public const string LicenseUnavailableText = "Lisans metni açılamadı.";

    private readonly Func<string, Task<string>> _loadText;

    private readonly SessionService? _session;

    /// <param name="loadText">Reads a bundled text file by its logical name (the app passes the MAUI package reader).</param>
    /// <param name="session">For "Çıkış yap"; null hides the account section (tests, tools).</param>
    /// <param name="people">The Kişiler section (P3); null hides it.</param>
    public SettingsViewModel(Func<string, Task<string>> loadText, SessionService? session = null, PeopleViewModel? people = null)
    {
        _loadText = loadText;
        _session = session;
        People = people;
        foreach (var item in DefaultLicenses()) Licenses.Add(item);
    }

    /// <summary>The Kişiler section: elders with their consent status. Null when not wired (tests).</summary>
    public PeopleViewModel? People { get; }

    /// <summary>True when there is a signed-in account to show (the Hesap section).</summary>
    public bool HasAccount => _session is { IsSignedIn: true };

    /// <summary>"+90 555 000 00 00" of the signed-in user, for the Hesap section.</summary>
    public string AccountText => _session?.PhoneNumber is { } phone ? $"Giriş yapıldı: {FormatPhone(phone)}" : string.Empty;

    public const string SignOutConfirmTitle = "Çıkış yapılsın mı?";

    public const string SignOutConfirmMessage = "Bu telefondaki oturum kapanır. Tekrar giriş için yeni bir kod gerekir.";

    /// <summary>"Çıkış yap": ends the session on the server (if reachable) and on this device. The page asks for confirmation first.</summary>
    [RelayCommand]
    private Task SignOutAsync() => _session?.SignOutAsync() ?? Task.CompletedTask;

    private static string FormatPhone(string e164) =>
        e164.Length == 13 && e164.StartsWith("+90", StringComparison.Ordinal)
            ? $"+90 {e164[3..6]} {e164[6..9]} {e164[9..11]} {e164[11..13]}"
            : e164;

    public ObservableCollection<LicenseItem> Licenses { get; } = [];

    /// <summary>Wording is a record-keeping description only: no claims about health or diagnosis.</summary>
    public string AboutText =>
        "360human, yakınınızın nabız, tansiyon, kan şekeri ve ateş ölçümlerini kaydetmeniz ve geçmişi görmeniz için bir kayıt uygulamasıdır.";

    public static IReadOnlyList<LicenseItem> DefaultLicenses() =>
    [
        new("Figtree yazı tipi",
            "SIL Open Font License 1.1. Telif hakkı The Figtree Project Authors. Uygulamaya Regular, Medium, SemiBold ve Bold kesimleri eklenmiştir.",
            "licenses/OFL-Figtree.txt"),
    ];

    /// <summary>Shows or hides a licence. The text is read once, on first open; a missing file shows a short message.</summary>
    [RelayCommand]
    private async Task ToggleLicenseAsync(LicenseItem? item)
    {
        if (item is null) return;
        if (item.IsExpanded)
        {
            item.IsExpanded = false;
            return;
        }

        if (item.Text is null)
        {
            try
            {
                item.Text = await _loadText(item.AssetPath);
                item.ErrorText = null;
            }
            catch (IOException)
            {
                // FileNotFoundException is an IOException. Text stays null, so the next expand reads again.
                item.ErrorText = LicenseUnavailableText;
                item.IsExpanded = true;
                return;
            }
        }

        item.IsExpanded = true;
    }
}

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Formatting;
using Human360.Mobile.Core.Session;

namespace Human360.Mobile.Core.ViewModels;

/// <summary>Consent status chip text shared by the lists: Aktif / Yok / Geri alındı.</summary>
public static class ConsentText
{
    public static string Chip(ElderConsentStatus status) => status switch
    {
        ElderConsentStatus.Active => "Aktif",
        ElderConsentStatus.Withdrawn => "Geri alındı",
        _ => "Yok",
    };

    public static string Purpose(string purpose) => purpose switch
    {
        ConsentPurposes.HealthDataProcessing => "Sağlık verisinin işlenmesi",
        ConsentPurposes.TransferAbroad => "Yurt dışına aktarım",
        _ => purpose,
    };
}

/// <summary>One row of the Kişiler list in Ayarlar.</summary>
public sealed record PersonItem(int Id, string Name, string StatusText, bool IsActive, string AccessibleDescription)
{
    public bool IsNotActive => !IsActive;

    public static PersonItem From(ElderListItem elder)
    {
        var status = ConsentText.Chip(elder.ConsentStatus);
        return new PersonItem(elder.Id, elder.DisplayName, status, elder.ConsentStatus == ElderConsentStatus.Active,
            $"{elder.DisplayName}, rıza: {status}");
    }
}

/// <summary>One consent record in the "Rızalar" list.</summary>
public sealed record ConsentItem(int Id, string DateText, string SubjectText, string PurposesText, string StatusText, bool IsActive, string AccessibleDescription)
{
    public static ConsentItem From(ConsentRecord record, TimeZoneInfo zone)
    {
        var date = TurkishFormat.Full(record.GivenAt, zone);
        var subject = record.Subject == ConsentSubject.Elder
            ? "Kişinin kendisi"
            : $"Yasal temsilci: {record.RepresentativeName} ({record.RepresentativeRelation})";
        var purposes = string.Join(", ", record.Purposes.Select(ConsentText.Purpose));
        var active = record.Status == ConsentRecordStatus.Active;
        var status = active ? "Aktif" : "Geri alındı";
        return new ConsentItem(record.Id, date, subject, purposes, status, active, $"{date}. {subject}. {purposes}. {status}");
    }
}

/// <summary>Kişiler list in Ayarlar (P3): everybody the user may open, with the consent status chip.</summary>
public sealed partial class PeopleViewModel : ObservableObject, IRecipient<EldersChangedMessage>
{
    public const string EmptyText = "Henüz kimse eklenmedi";

    private readonly ElderDirectory _directory;

    public PeopleViewModel(ElderDirectory directory, IMessenger messenger)
    {
        _directory = directory;
        messenger.Register<PeopleViewModel, EldersChangedMessage>(this, static (vm, m) => vm.Receive(m));
        Rebuild();
    }

    public ObservableCollection<PersonItem> People { get; } = [];

    public bool HasPeople => People.Count > 0;

    public bool IsEmpty => People.Count == 0;

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    public void Receive(EldersChangedMessage message) => Rebuild();

    [RelayCommand]
    private async Task LoadAsync()
    {
        try
        {
            await _directory.RefreshAsync();
            ErrorMessage = null;
        }
        catch (HumanApiException ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    private void Rebuild()
    {
        People.Clear();
        foreach (var elder in _directory.Elders) People.Add(PersonItem.From(elder));
        OnPropertyChanged(nameof(HasPeople));
        OnPropertyChanged(nameof(IsEmpty));
    }
}

/// <summary>
/// One person in Ayarlar: rename, the consent records and "Rızayı geri al". Withdrawing asks for confirmation through
/// <see cref="Confirm"/> (the page shows the dialog); without a "yes" nothing is sent.
/// </summary>
public sealed partial class PersonDetailViewModel : ObservableObject
{
    public const string WithdrawTitle = "Rıza geri alınsın mı?";

    public const string WithdrawMessage = "Rıza geri alınırsa bu kişi için yeni ölçümler artık kaydedilemez. Mevcut kayıtlar silinmez. Dilerseniz daha sonra yeniden rıza alabilirsiniz.";

    public const string WithdrawnDoneText = "Rıza geri alındı. Yeni ölçümler artık kaydedilemez.";

    public const string RenamedText = "Ad kaydedildi.";

    private readonly IHumanApi _api;
    private readonly ElderDirectory _directory;
    private readonly TimeProvider _time;
    private int _elderId;

    public PersonDetailViewModel(IHumanApi api, ElderDirectory directory, TimeProvider? time = null)
    {
        _api = api;
        _directory = directory;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Asks "title, message" and returns true when the user confirmed. Set by the page; null means "not confirmed".</summary>
    public Func<string, string, Task<bool>>? Confirm { get; set; }

    public int ElderId => _elderId;

    [ObservableProperty]
    public partial string NameInput { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? NameError { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGiveConsent))]
    public partial bool HasActiveConsent { get; set; }

    public bool CanGiveConsent => !HasActiveConsent;

    public ObservableCollection<ConsentItem> Consents { get; } = [];

    public bool HasConsents => Consents.Count > 0;

    [ObservableProperty]
    public partial string? Message { get; set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    public string ElderName => _directory.Elders.FirstOrDefault(e => e.Id == _elderId)?.DisplayName ?? string.Empty;

    /// <summary>Opens a person (from the list) and loads the consent records.</summary>
    public async Task InitAsync(int elderId)
    {
        _elderId = elderId;
        NameInput = ElderName;
        OnPropertyChanged(nameof(ElderName));
        await LoadAsync();
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        if (_elderId == 0) return;
        try
        {
            var records = await _api.GetConsentsAsync(_elderId, CancellationToken.None);
            ShowRecords(records);
            ErrorMessage = null;
        }
        catch (HumanApiException ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    private void ShowRecords(IReadOnlyList<ConsentRecord> records)
    {
        Consents.Clear();
        foreach (var record in records) Consents.Add(ConsentItem.From(record, _time.LocalTimeZone));
        OnPropertyChanged(nameof(HasConsents));
        HasActiveConsent = _directory.Elders.FirstOrDefault(e => e.Id == _elderId)?.ConsentStatus == ElderConsentStatus.Active;
        StatusText = ConsentText.Chip(_directory.Elders.FirstOrDefault(e => e.Id == _elderId)?.ConsentStatus ?? ElderConsentStatus.None);
    }

    [RelayCommand]
    private async Task RenameAsync()
    {
        if (IsBusy || _elderId == 0) return;
        NameError = ErrorMessage = Message = null;
        var name = NameInput.Trim();
        if (name.Length == 0) { NameError = ConsentFlowViewModel.NameRequiredText; return; }
        if (name.Length > 200) { NameError = ConsentFlowViewModel.NameTooLongText; return; }

        IsBusy = true;
        try
        {
            var updated = await _api.RenameElderAsync(_elderId, name, CancellationToken.None);
            if (_directory.Elders.FirstOrDefault(e => e.Id == _elderId) is { } current)
            {
                _directory.Update(current with { DisplayName = updated.FullName });
            }
            NameInput = updated.FullName;
            OnPropertyChanged(nameof(ElderName));
            Message = RenamedText;
        }
        catch (ApiValidationException ex)
        {
            NameError = ex.Errors.TryGetValue("displayName", out var m) && m.Length > 0 ? m[0] : ex.Message;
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

    /// <summary>"Rızayı geri al" on one record. Asks first; nothing is sent unless the user confirms.</summary>
    [RelayCommand]
    private async Task WithdrawAsync(ConsentItem? item)
    {
        if (IsBusy || item is null || !item.IsActive || _elderId == 0) return;
        var confirm = Confirm;
        if (confirm is null || !await confirm(WithdrawTitle, WithdrawMessage)) return;

        ErrorMessage = Message = null;
        IsBusy = true;
        try
        {
            await _api.WithdrawConsentAsync(_elderId, item.Id, CancellationToken.None);
            try
            {
                await _directory.RefreshAsync();
            }
            catch (HumanApiException)
            {
                // The record is withdrawn; the lists refresh the next time they load.
            }
            var records = await _api.GetConsentsAsync(_elderId, CancellationToken.None);
            ShowRecords(records);
            Message = WithdrawnDoneText;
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
}

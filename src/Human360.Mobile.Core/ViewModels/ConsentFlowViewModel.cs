using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Formatting;
using Human360.Mobile.Core.Session;

namespace Human360.Mobile.Core.ViewModels;

public enum ConsentFlowStep
{
    /// <summary>Kişi ekle: name and optional birth year.</summary>
    CreateElder,
    /// <summary>"Telefonu verin": the phone goes to the elder (or the representative continues).</summary>
    Handover,
    /// <summary>The full notice text and "Okudum, anladım".</summary>
    Notice,
    /// <summary>The explicit consent for the two purposes.</summary>
    Consent,
    /// <summary>Consent recorded; offers the first reading.</summary>
    Done,
}

public enum ConsentFlowExit
{
    /// <summary>Left the flow (cancel, back from the first step, or "Sonra"). No consent is recorded by leaving.</summary>
    Closed,
    /// <summary>Consent recorded and the user wants to add the first reading.</summary>
    AddFirstReading,
}

/// <summary>
/// The add-elder and give-consent flow (P3, D53-D71). One view model drives all steps of one page. A consent is
/// recorded only by <see cref="ApproveCommand"/> after the notice was shown and acknowledged; back and cancel never call
/// the consent endpoint. The flow starts at <see cref="ConsentFlowStep.CreateElder"/> (<see cref="StartNewElder"/>) or, for an
/// existing elder, at the handover (<see cref="StartConsent"/>).
/// </summary>
public sealed partial class ConsentFlowViewModel : ObservableObject
{
    public const string NameRequiredText = "Ad yazılmalıdır.";
    public const string NameTooLongText = "Ad en fazla 200 karakter olabilir.";
    public const string BirthYearInvalidText = "Doğum yılı geçerli değil.";
    public const string AcknowledgeRequiredText = "Devam etmek için metni okuyup onaylayın.";
    public const string RepresentativeNameRequiredText = "Yasal temsilcinin adı yazılmalıdır.";
    public const string RepresentativeRelationRequiredText = "Yakınlık yazılmalıdır.";
    public const string AttestationRequiredText = "Yasal temsilci olduğunuzu onaylamanız gerekir.";
    public const string NoticeChangedText = "Aydınlatma metni güncellendi. Lütfen yeniden okuyun.";
    public const string DraftBannerText = "TASLAK - bu metin hukuki incelemeden geçmemiştir.";
    public const string HealthPurposeText = "Nabız, tansiyon, kan şekeri ve ateş ölçümlerinin (sağlık verisi) bu uygulamada kaydedilmesi ve işlenmesi.";
    public const string TransferPurposeText = "Bu verilerin yurt dışındaki sunucularda saklanması (yurt dışına aktarım).";
    public const string DoneText = "Rıza kaydedildi. İsterseniz ilk ölçümü şimdi ekleyebilirsiniz.";

    private readonly IHumanApi _api;
    private readonly ElderDirectory _directory;
    private readonly TimeProvider _time;
    private Notice? _notice;
    private int? _elderId;

    public ConsentFlowViewModel(IHumanApi api, ElderDirectory directory, TimeProvider? time = null)
    {
        _api = api;
        _directory = directory;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Raised when the page should close. The page pops itself and, for <see cref="ConsentFlowExit.AddFirstReading"/>, opens the add tab.</summary>
    public event EventHandler<ConsentFlowExit>? Exited;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCreateStep), nameof(IsHandoverStep), nameof(IsNoticeStep), nameof(IsConsentStep), nameof(IsDoneStep), nameof(IsRepresentative), nameof(StepTitle))]
    public partial ConsentFlowStep Step { get; set; } = ConsentFlowStep.CreateElder;

    /// <summary>Heading of the current step (the page moves screen-reader focus to it).</summary>
    public string StepTitle => Step switch
    {
        ConsentFlowStep.CreateElder => "Kişi ekle",
        ConsentFlowStep.Handover => "Telefonu verin",
        ConsentFlowStep.Notice => "Aydınlatma metni",
        ConsentFlowStep.Consent => "Açık rıza",
        _ => "Rıza kaydedildi",
    };

    /// <summary>True once a consent was recorded in this flow (also when the user then closes it with "Sonra").</summary>
    public bool ConsentRecorded { get; private set; }

    public bool IsCreateStep => Step == ConsentFlowStep.CreateElder;
    public bool IsHandoverStep => Step == ConsentFlowStep.Handover;
    public bool IsNoticeStep => Step == ConsentFlowStep.Notice;
    public bool IsConsentStep => Step == ConsentFlowStep.Consent;
    public bool IsDoneStep => Step == ConsentFlowStep.Done;

    public int? ElderId => _elderId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HandoverText), nameof(ElderButtonText), nameof(ConsentIntroText))]
    public partial string ElderName { get; set; } = string.Empty;

    // ---- step 1: Kişi ekle -------------------------------------------------------------------

    [ObservableProperty]
    public partial string NameInput { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BirthYearInput { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? NameError { get; set; }

    [ObservableProperty]
    public partial string? BirthYearError { get; set; }

    // ---- step 2: handover --------------------------------------------------------------------

    public string HandoverText => $"Telefonu {TurkishFormat.Dative(ElderName)} verin. Bundan sonraki adımları kendisi okuyup onaylamalı.";

    public string ElderButtonText => $"Ben {ElderName}";

    public const string RepresentativeButtonText = "Yasal temsilci olarak devam et";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRepresentative), nameof(ConsentIntroText))]
    public partial ConsentSubject Subject { get; set; } = ConsentSubject.Elder;

    public bool IsRepresentative => Subject == ConsentSubject.LegalRepresentative;

    // ---- step 3: notice ----------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice), nameof(ShowNoticeRetry))]
    public partial string NoticeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsDraft { get; set; }

    public bool HasNotice => NoticeText.Length > 0;

    /// <summary>"Yeniden dene" shows when the notice could not be loaded.</summary>
    public bool ShowNoticeRetry => !HasNotice && !IsBusy;

    /// <summary>"Okudum, anladım". Must be true to leave the notice step.</summary>
    [ObservableProperty]
    public partial bool NoticeAcknowledged { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoticeRetry))]
    public partial bool IsBusy { get; set; }

    /// <summary>Turkish message for the step that failed or was refused; null when there is none.</summary>
    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    // ---- step 4: consent ---------------------------------------------------------------------

    public string ConsentIntroText => IsRepresentative
        ? $"Ben, {ElderName} adlı kişinin yasal temsilcisi olarak, aşağıdaki işlemlere kişi adına açık rızamı veriyorum:"
        : $"Ben, {ElderName}, aşağıdaki işlemlere açık rızamı veriyorum:";

    public string HealthPurposeLine => HealthPurposeText;

    public string TransferPurposeLine => TransferPurposeText;

    [ObservableProperty]
    public partial string RepresentativeName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RepresentativeRelation { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool AttestationConfirmed { get; set; }

    [ObservableProperty]
    public partial string? RepresentativeNameError { get; set; }

    [ObservableProperty]
    public partial string? RepresentativeRelationError { get; set; }

    [ObservableProperty]
    public partial string? AttestationError { get; set; }

    // ---- starting ----------------------------------------------------------------------------

    /// <summary>Starts at "Kişi ekle".</summary>
    public void StartNewElder()
    {
        Reset();
        Step = ConsentFlowStep.CreateElder;
    }

    /// <summary>Starts at the handover for an elder that already exists (409 route, or "Rıza ver" in Ayarlar).</summary>
    public void StartConsent(int elderId, string elderName)
    {
        Reset();
        _elderId = elderId;
        ElderName = elderName;
        Step = ConsentFlowStep.Handover;
    }

    private void Reset()
    {
        ConsentRecorded = false;
        _elderId = null;
        _notice = null;
        ElderName = string.Empty;
        NameInput = string.Empty;
        BirthYearInput = string.Empty;
        NameError = BirthYearError = null;
        Subject = ConsentSubject.Elder;
        NoticeText = string.Empty;
        IsDraft = false;
        NoticeAcknowledged = false;
        ErrorMessage = null;
        RepresentativeName = RepresentativeRelation = string.Empty;
        AttestationConfirmed = false;
        RepresentativeNameError = RepresentativeRelationError = AttestationError = null;
    }

    // ---- step 1 ------------------------------------------------------------------------------

    [RelayCommand]
    private async Task CreateElderAsync()
    {
        if (IsBusy || Step != ConsentFlowStep.CreateElder) return;
        NameError = BirthYearError = ErrorMessage = null;
        var name = NameInput.Trim();
        if (name.Length == 0) NameError = NameRequiredText;
        else if (name.Length > 200) NameError = NameTooLongText;

        int? birthYear = null;
        var yearText = BirthYearInput.Trim();
        if (yearText.Length > 0)
        {
            if (int.TryParse(yearText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var year)
                && year >= 1900 && year <= _time.GetUtcNow().Year)
            {
                birthYear = year;
            }
            else
            {
                BirthYearError = BirthYearInvalidText;
            }
        }
        if (NameError is not null || BirthYearError is not null) return;

        IsBusy = true;
        try
        {
            var created = await _api.CreateElderAsync(new CreateElderRequest(name, birthYear), CancellationToken.None);
            _elderId = created.Id;
            ElderName = created.DisplayName;
            await _directory.AddAndSelectAsync(created);
            Step = ConsentFlowStep.Handover;
        }
        catch (ApiValidationException ex)
        {
            NameError = ex.Errors.TryGetValue("displayName", out var n) && n.Length > 0 ? n[0] : null;
            BirthYearError = ex.Errors.TryGetValue("birthYear", out var b) && b.Length > 0 ? b[0] : null;
            if (NameError is null && BirthYearError is null) ErrorMessage = ex.Message;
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

    // ---- step 2 ------------------------------------------------------------------------------

    /// <summary>"Ben {ad}": the elder holds the phone.</summary>
    [RelayCommand]
    private Task ContinueAsElderAsync() => ContinueToNoticeAsync(ConsentSubject.Elder);

    /// <summary>"Yasal temsilci olarak devam et".</summary>
    [RelayCommand]
    private Task ContinueAsRepresentativeAsync() => ContinueToNoticeAsync(ConsentSubject.LegalRepresentative);

    private async Task ContinueToNoticeAsync(ConsentSubject subject)
    {
        if (Step != ConsentFlowStep.Handover || _elderId is null) return;
        Subject = subject;
        NoticeAcknowledged = false;
        ErrorMessage = null;
        Step = ConsentFlowStep.Notice;
        await LoadNoticeAsync();
    }

    // ---- step 3 ------------------------------------------------------------------------------

    /// <summary>Loads (or reloads) the current notice. Shown in full; the acknowledgement starts unticked.</summary>
    [RelayCommand]
    private async Task LoadNoticeAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var notice = await _api.GetCurrentNoticeAsync(CancellationToken.None);
            _notice = notice;
            NoticeText = notice.Text;
            IsDraft = notice.IsDraft;
            ErrorMessage = null;
        }
        catch (HumanApiException ex)
        {
            _notice = null;
            NoticeText = string.Empty;
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>"Devam": only with the notice loaded and "Okudum, anladım" ticked.</summary>
    [RelayCommand]
    private void AcceptNotice()
    {
        if (Step != ConsentFlowStep.Notice) return;
        if (_notice is null) return;
        if (!NoticeAcknowledged)
        {
            ErrorMessage = AcknowledgeRequiredText;
            return;
        }
        ErrorMessage = null;
        Step = ConsentFlowStep.Consent;
    }

    // ---- step 4 ------------------------------------------------------------------------------

    /// <summary>"Onaylıyorum": the only place a consent is recorded.</summary>
    [RelayCommand]
    private async Task ApproveAsync()
    {
        if (IsBusy || Step != ConsentFlowStep.Consent) return;
        if (_elderId is not { } elderId || _notice is not { } notice || !NoticeAcknowledged)
        {
            ErrorMessage = AcknowledgeRequiredText;
            return;
        }

        RepresentativeNameError = RepresentativeRelationError = AttestationError = ErrorMessage = null;
        string? repName = null, repRelation = null;
        bool? attestation = null;
        if (Subject == ConsentSubject.LegalRepresentative)
        {
            repName = RepresentativeName.Trim();
            repRelation = RepresentativeRelation.Trim();
            if (repName.Length == 0) RepresentativeNameError = RepresentativeNameRequiredText;
            if (repRelation.Length == 0) RepresentativeRelationError = RepresentativeRelationRequiredText;
            if (!AttestationConfirmed) AttestationError = AttestationRequiredText;
            if (RepresentativeNameError is not null || RepresentativeRelationError is not null || AttestationError is not null) return;
            attestation = true;
        }

        IsBusy = true;
        try
        {
            var request = new RecordConsentRequest(
                Subject, notice.Version, notice.Hash, NoticeAcknowledged: true, ConsentPurposes.Both,
                repName, repRelation, attestation,
                notice.ConsentText?.Version, notice.ConsentText?.Hash);
            await _api.RecordConsentAsync(elderId, request, CancellationToken.None);
            ConsentRecorded = true;
            await RefreshDirectoryAsync();
            Step = ConsentFlowStep.Done;
        }
        catch (ApiValidationException ex) when (ex.Errors.ContainsKey("noticeVersion") || ex.Errors.ContainsKey("consentTextVersion"))
        {
            // The notice changed since it was shown: show the new one again, nothing was recorded.
            NoticeAcknowledged = false;
            Step = ConsentFlowStep.Notice;
            IsBusy = false;
            await LoadNoticeAsync();
            ErrorMessage = NoticeChangedText;
        }
        catch (ApiValidationException ex)
        {
            RepresentativeNameError = First(ex, "representativeName");
            RepresentativeRelationError = First(ex, "representativeRelation");
            AttestationError = First(ex, "attestationConfirmed");
            if (RepresentativeNameError is null && RepresentativeRelationError is null && AttestationError is null) ErrorMessage = ex.Message;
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

    private static string? First(ApiValidationException ex, string key) =>
        ex.Errors.TryGetValue(key, out var messages) && messages.Length > 0 ? messages[0] : null;

    private async Task RefreshDirectoryAsync()
    {
        try
        {
            await _directory.RefreshAsync();
        }
        catch (HumanApiException)
        {
            // The consent is recorded; the list refreshes the next time it is shown.
        }
    }

    // ---- leaving -----------------------------------------------------------------------------

    /// <summary>Back button: one step back; from the first screen of the flow it closes. Never records a consent.</summary>
    [RelayCommand]
    private void Back()
    {
        ErrorMessage = null;
        switch (Step)
        {
            case ConsentFlowStep.Consent:
                Step = ConsentFlowStep.Notice;
                break;
            case ConsentFlowStep.Notice:
                Step = ConsentFlowStep.Handover;
                break;
            case ConsentFlowStep.Done:
                Exited?.Invoke(this, ConsentFlowExit.Closed);
                break;
            default:
                // CreateElder and Handover: the elder (if just created) stays in the list without a consent.
                Exited?.Invoke(this, ConsentFlowExit.Closed);
                break;
        }
    }

    /// <summary>"Vazgeç": leaves the flow from any step. Never records a consent.</summary>
    [RelayCommand]
    private void Cancel() => Exited?.Invoke(this, ConsentFlowExit.Closed);

    /// <summary>"Ölçüm ekle" on the success screen.</summary>
    [RelayCommand]
    private void AddFirstReading()
    {
        if (Step == ConsentFlowStep.Done) Exited?.Invoke(this, ConsentFlowExit.AddFirstReading);
    }
}

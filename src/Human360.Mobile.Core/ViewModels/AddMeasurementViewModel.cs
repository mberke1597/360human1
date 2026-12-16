using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Formatting;
using Human360.Mobile.Core.Session;

namespace Human360.Mobile.Core.ViewModels;

/// <summary>
/// Form for a new measurement. Checks input on the client before calling the API, shows a live
/// "outside normal range" warning, and maps server validation errors onto the same fields.
/// </summary>
public sealed partial class AddMeasurementViewModel : ObservableObject, IRecipient<SessionChangedMessage>
{
    public const int NoteMaxLength = 500;

    /// <summary>Same text as the server (api-contract.md).</summary>
    public const string BloodPressureOrderMessage = "Küçük tansiyon, büyük tansiyondan küçük olmalı.";

    /// <summary>The server accepts measuredAt up to 5 minutes ahead of its clock (api-contract.md).</summary>
    private static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);

    private readonly IHumanApi _api;
    private readonly TimeProvider _time;
    private readonly SessionService _session;
    private readonly IMessenger _messenger;
    private readonly Func<Guid> _newId;

    /// <summary>
    /// The id of the save in progress or last tried, with the content it was created for. Reused while the same
    /// content is sent again; dropped after a success, a 422, or when the content differs.
    /// </summary>
    /// <remarks>
    /// Only an untouched form retried as-is reuses the id: any edit (even back to the same values) and the 10-minute
    /// <see cref="PendingLifetime"/> drop it, so a later, deliberate identical reading is never merged into an old row.
    /// Known limitation: when a save has an unknown outcome (timeout) and the user then edits the form, the earlier
    /// attempt may have been stored, so two rows can exist.
    /// </remarks>
    private (Guid Id, AddMeasurementRequest Content, DateTimeOffset At)? _pending;

    private static readonly TimeSpan PendingLifetime = TimeSpan.FromMinutes(10);

    /// <summary>The session state the cached types, header and form belong to. A different value means the cache is stale.</summary>
    private (int Generation, int? ElderId) _stateOf;

    /// <summary>Remembered across reloads, so a cleared picker does not reset the user's choice.</summary>
    private MeasurementType _preferredType = MeasurementType.Pulse;

    /// <param name="session">Tells which elder to save for (read at load and save time, never cached).</param>
    /// <param name="messenger">Receives <see cref="SessionChangedMessage"/> and carries <see cref="MeasurementSavedMessage"/>.</param>
    public AddMeasurementViewModel(
        IHumanApi api, TimeProvider time, SessionService session, IMessenger messenger, Func<Guid>? newId = null)
    {
        _newId = newId ?? Guid.NewGuid;
        _api = api;
        _time = time;
        _session = session;
        _messenger = messenger;
        _stateOf = (session.Generation, session.SelectedElderId);
        ValueText = string.Empty;
        SecondaryValueText = string.Empty;
        Note = string.Empty;
        ElderName = string.Empty;
        ElderAgeText = string.Empty;
        MeasuredAtLocal = NowLocal();
        messenger.Register<AddMeasurementViewModel, SessionChangedMessage>(this, static (vm, m) => vm.Receive(m));

        // Built here, after the generated commands exist.
        foreach (var status in new[] { HealthStatus.Good, HealthStatus.Fair, HealthStatus.Poor })
        {
            HealthChoices.Add(new HealthChoice(status, TurkishFormat.HealthLabel(status), SelectHealthStatusCommand));
        }
    }

    public ObservableCollection<MeasurementTypeInfo> Types { get; } = [];

    /// <summary>Measurement-type tiles, built from <see cref="Types"/>. Exactly one is selected when a type is.</summary>
    public ObservableCollection<TypeChoice> TypeChoices { get; } = [];

    /// <summary>Overall-status buttons in order: İyi, Orta, Kötü.</summary>
    public ObservableCollection<HealthChoice> HealthChoices { get; } = [];

    [ObservableProperty]
    public partial MeasurementTypeInfo? SelectedType { get; set; }

    [ObservableProperty]
    public partial string ValueText { get; set; }

    [ObservableProperty]
    public partial string SecondaryValueText { get; set; }

    [ObservableProperty]
    public partial HealthStatus? SelectedHealthStatus { get; set; }

    [ObservableProperty]
    public partial string Note { get; set; }

    [ObservableProperty]
    public partial bool UseCustomTime { get; set; }

    /// <summary>Local wall-clock time, used only when <see cref="UseCustomTime"/> is true.</summary>
    [ObservableProperty]
    public partial DateTime MeasuredAtLocal { get; set; }

    /// <summary>Elder header ("Ayşe Demir"). Empty until the first successful load.</summary>
    [ObservableProperty]
    public partial string ElderName { get; set; }

    /// <summary>"78 yaş". Empty until the first successful load.</summary>
    [ObservableProperty]
    public partial string ElderAgeText { get; set; }

    /// <summary>Live Turkish warning while the typed value is outside its normal range; null otherwise.</summary>
    [ObservableProperty]
    public partial string? RangeWarning { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FirstErrorField), nameof(StatusMessage), nameof(StatusIsError))]
    public partial string? TypeError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FirstErrorField), nameof(StatusMessage), nameof(StatusIsError))]
    public partial string? ValueError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FirstErrorField), nameof(StatusMessage), nameof(StatusIsError))]
    public partial string? SecondaryValueError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FirstErrorField), nameof(StatusMessage), nameof(StatusIsError))]
    public partial string? HealthStatusError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FirstErrorField), nameof(StatusMessage), nameof(StatusIsError))]
    public partial string? NoteError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FirstErrorField), nameof(StatusMessage), nameof(StatusIsError))]
    public partial string? MeasuredAtError { get; set; }

    /// <summary>Errors not tied to a field.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusMessage), nameof(StatusIsError))]
    public partial string? FormError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusMessage), nameof(StatusIsError))]
    public partial string? SuccessMessage { get; set; }

    /// <summary>The "Kaydedildi" screen content (ADR-002 A5); null while the form is being filled in.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSaved), nameof(IsEditing))]
    public partial SavedResult? Saved { get; set; }

    public bool IsSaved => Saved is not null;

    public bool IsEditing => Saved is null;

    /// <summary>"Bir ölçüm daha ekle": back to the empty form.</summary>
    [RelayCommand]
    private void AddAnother()
    {
        Saved = null;
        SuccessMessage = null;
    }

    partial void OnSuccessMessageChanged(string? value)
    {
        if (value is null) Saved = null;
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(SaveButtonText))]
    public partial bool IsBusy { get; set; }

    /// <summary>Text of the Save button; shows progress while a save is in flight (only the button is disabled).</summary>
    public string SaveButtonText => IsBusy ? "Kaydediliyor…" : "Kaydet";

    /// <summary>
    /// The first field with an error, in screen order, or <see cref="FormField.None"/>. After a failed save the page
    /// scrolls to it and moves screen-reader focus there.
    /// </summary>
    public FormField FirstErrorField =>
        TypeError is not null ? FormField.Type
        : ValueError is not null ? FormField.Value
        : SecondaryValueError is not null ? FormField.SecondaryValue
        : HealthStatusError is not null ? FormField.HealthStatus
        : NoteError is not null ? FormField.Note
        : MeasuredAtError is not null ? FormField.MeasuredAt
        : FormField.None;

    /// <summary>Raised after a save fails with a field error; the argument is <see cref="FirstErrorField"/>.</summary>
    public event EventHandler<FormField>? ErrorFieldFocusRequested;

    /// <summary>
    /// One line for the page's status label (a polite live region, so screen readers speak it): the form error, the
    /// save result, or a short "Kaydedilemedi" with the first field error. Null when there is nothing to say.
    /// </summary>
    public string? StatusMessage =>
        FormError ?? SuccessMessage
        ?? (FirstErrorMessage() is { } fieldError ? $"Kaydedilemedi. {fieldError}" : null);

    /// <summary>True when <see cref="StatusMessage"/> reports a problem rather than a success.</summary>
    public bool StatusIsError => FormError is not null || (SuccessMessage is null && StatusMessage is not null);

    private string? FirstErrorMessage() => FirstErrorField switch
    {
        FormField.Type => TypeError,
        FormField.Value => ValueError,
        FormField.SecondaryValue => SecondaryValueError,
        FormField.HealthStatus => HealthStatusError,
        FormField.Note => NoteError,
        FormField.MeasuredAt => MeasuredAtError,
        _ => null,
    };

    public bool ShowSecondary => SelectedType?.Secondary is not null;

    /// <summary>"Büyük tansiyon" for blood pressure, otherwise the type's display name.</summary>
    public string ValueLabel => ShowSecondary ? "Büyük tansiyon" : SelectedType?.DisplayName ?? string.Empty;

    public string ValueUnit => SelectedType?.Unit ?? string.Empty;

    public string ValueHint => SelectedType is { } t
        ? $"Normal: {TurkishFormat.Range(t.NormalMin, t.NormalMax, t.Decimals, t.Unit)}"
        : string.Empty;

    public string SecondaryLabel => SelectedType?.Secondary?.Label ?? string.Empty;

    public string SecondaryHint => SelectedType?.Secondary is { } s && SelectedType is { } t
        ? $"Normal: {TurkishFormat.Range(s.NormalMin, s.NormalMax, t.Decimals, t.Unit)}"
        : string.Empty;

    public int NoteRemaining => NoteMaxLength - Note.Length;

    /// <summary>The date part of <see cref="MeasuredAtLocal"/>, for a date picker.</summary>
    public DateTime MeasuredAtDate
    {
        get => MeasuredAtLocal.Date;
        set => MeasuredAtLocal = value.Date + MeasuredAtLocal.TimeOfDay;
    }

    /// <summary>The time-of-day part of <see cref="MeasuredAtLocal"/>, for a time picker.</summary>
    public TimeSpan MeasuredAtTime
    {
        get => MeasuredAtLocal.TimeOfDay;
        set => MeasuredAtLocal = MeasuredAtLocal.Date + value;
    }

    partial void OnSelectedTypeChanged(MeasurementTypeInfo? value)
    {
        _pending = null;
        if (value is not null) _preferredType = value.Type;
        SyncTypeChoices();

        OnPropertyChanged(nameof(ShowSecondary));
        OnPropertyChanged(nameof(ValueLabel));
        OnPropertyChanged(nameof(ValueUnit));
        OnPropertyChanged(nameof(ValueHint));
        OnPropertyChanged(nameof(SecondaryLabel));
        OnPropertyChanged(nameof(SecondaryHint));

        if (!ShowSecondary)
        {
            SecondaryValueText = string.Empty;
            SecondaryValueError = null;
        }
        ClearFieldErrors();
        SuccessMessage = null;
        UpdateRangeWarning();
    }

    partial void OnValueTextChanged(string value)
    {
        _pending = null;
        ValueError = null;
        SuccessMessage = null;
        UpdateRangeWarning();
    }

    partial void OnSecondaryValueTextChanged(string value)
    {
        _pending = null;
        SecondaryValueError = null;
        SuccessMessage = null;
        UpdateRangeWarning();
    }

    partial void OnNoteChanged(string value)
    {
        _pending = null;
        NoteError = null;
        SuccessMessage = null;
        OnPropertyChanged(nameof(NoteRemaining));
    }

    partial void OnSelectedHealthStatusChanged(HealthStatus? value)
    {
        _pending = null;
        HealthStatusError = null;
        SuccessMessage = null;
        foreach (var choice in HealthChoices) choice.IsSelected = choice.Status == value;
    }

    private void SyncTypeChoices()
    {
        foreach (var choice in TypeChoices) choice.IsSelected = choice.Info.Type == SelectedType?.Type;
    }

    /// <summary>Tile tap: selects a measurement type.</summary>
    [RelayCommand]
    private void SelectType(MeasurementTypeInfo? info)
    {
        if (info is not null) SelectedType = info;
    }

    /// <summary>Button tap: selects an overall status; tapping the selected one clears it (the field is optional, D51).</summary>
    [RelayCommand]
    private void SelectHealthStatus(HealthStatus status) =>
        SelectedHealthStatus = SelectedHealthStatus == status ? null : status;

    /// <summary>
    /// Forgets everything tied to the previous session or server: types, tiles, elder header, what was typed, errors
    /// and the pending clientId. The next LoadCommand fetches again. The session calls this through
    /// <see cref="SessionChangedMessage"/>; it is also safe to call directly.
    /// </summary>
    public void InvalidateCache()
    {
        SelectedType = null;
        Types.Clear();
        TypeChoices.Clear();
        ElderName = string.Empty;
        ElderAgeText = string.Empty;
        ResetForm();
        _preferredType = MeasurementType.Pulse;
        _pending = null;
        FormError = null;
        ConsentRequired = false;
        RangeWarning = null;
        var snapshot = _session.Snapshot;
        _stateOf = (snapshot.Generation, snapshot.SelectedElderId);
    }

    /// <summary>
    /// The session ended or changed: clear everything, and when the form was on screen before and an elder is
    /// selected, load again, so a visible page is never left empty.
    /// </summary>
    public void Receive(SessionChangedMessage message)
    {
        InvalidateCache();
        if (_hasLoaded && message.SelectedElderId is not null) LoadCommand.Execute(null);
    }

    /// <summary>True when the state was loaded under another generation or elder than the session has now.</summary>
    private bool IsStale
    {
        get
        {
            var snapshot = _session.Snapshot;
            return _stateOf != (snapshot.Generation, snapshot.SelectedElderId);
        }
    }

    /// <summary>Set by the first load; only a form that was loaded reloads itself after a session change.</summary>
    private bool _hasLoaded;

    partial void OnMeasuredAtLocalChanged(DateTime value)
    {
        _pending = null;
        MeasuredAtError = null;
        SuccessMessage = null;
        OnPropertyChanged(nameof(MeasuredAtDate));
        OnPropertyChanged(nameof(MeasuredAtTime));
    }

    partial void OnUseCustomTimeChanged(bool value)
    {
        _pending = null;
        MeasuredAtError = null;
        SuccessMessage = null;
        // Start from "now" each time the custom time is switched on, not from a stale value.
        if (value) MeasuredAtLocal = NowLocal();
    }

    // Concurrent on purpose: a load that starts after a reset must never be dropped because an older one is still
    // running. The generation checks (and the cancelled session token) decide which one may write.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoadAsync()
    {
        _hasLoaded = true;
        if (IsStale) InvalidateCache();
        var snapshot = _session.Snapshot;
        if (snapshot.SelectedElderId is not { } elderId)
        {
            FormError = SessionService.NoElderMessage;
            return;
        }

        var ct = snapshot.Token;
        var generation = snapshot.Generation;
        try
        {
            if (Types.Count == 0)
            {
                var types = await _api.GetMeasurementTypesAsync(ct);
                ct.ThrowIfCancellationRequested();
                // Another load of the same session may have filled the list while this one waited.
                if (Types.Count == 0)
                {
                    foreach (var type in types)
                    {
                        Types.Add(type);
                        TypeChoices.Add(new TypeChoice(type, SelectTypeCommand));
                    }
                }
            }

            SelectedType = Types.FirstOrDefault(t => t.Type == _preferredType)
                ?? Types.FirstOrDefault(t => t.Type == MeasurementType.Pulse)
                ?? Types.FirstOrDefault();
            SyncTypeChoices();
            FormError = null;

            // Last, so a failed header request does not stop the form from working.
            if (ElderName.Length == 0)
            {
                var elder = await _api.GetElderAsync(elderId, ct);
                if (ct.IsCancellationRequested || _session.Snapshot.Generation != generation) return;
                ElderName = elder.FullName;
                ElderAgeText = elder.AgeText;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The session ended while loading; its state was already cleared.
        }
        catch (HumanApiException ex)
        {
            if (_session.Snapshot.Generation == generation) FormError = ex.Message;
        }
    }

    /// <summary>True after a 409 "Rıza gerekli": the page shows <see cref="StartConsentCommand"/>.</summary>
    [ObservableProperty]
    public partial bool ConsentRequired { get; set; }

    public const string StartConsentText = "Rızayı al";

    /// <summary>Raised with the elder id and name when the user wants to give consent now (the consent flow starts at the handover, without creating anybody).</summary>
    public event EventHandler<(int ElderId, string ElderName)>? ConsentFlowRequested;

    [RelayCommand]
    private void StartConsent()
    {
        if (_session.SelectedElderId is { } id) ConsentFlowRequested?.Invoke(this, (id, ElderName));
    }

    /// <summary>The page calls this after the flow recorded a consent: the message goes and the form can be saved again.</summary>
    public void ConsentGiven()
    {
        ConsentRequired = false;
        FormError = null;
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        if (IsBusy) return; // a second tap (or a direct ExecuteAsync) while a save is in flight
        if (IsStale) InvalidateCache();
        ClearErrors();
        var snapshot = _session.Snapshot;
        if (snapshot.SelectedElderId is not { } elderId)
        {
            FormError = SessionService.NoElderMessage;
            return;
        }

        var content = Validate();
        if (content is null)
        {
            RequestErrorFocus();
            return;
        }

        // Same content as the last attempt (a retry after a timeout or 503): same id. Anything else: a new reading.
        var now = _time.GetUtcNow();
        var id = _pending is { } p && p.Content == content && now - p.At <= PendingLifetime ? p.Id : _newId();
        _pending = (id, content, now);
        var request = content with { ClientId = id };

        var sent = FormSnapshot();
        var ct = snapshot.Token;
        var generation = snapshot.Generation;
        IsBusy = true;
        try
        {
            var saved = await _api.AddMeasurementAsync(elderId, request, ct);
            // The reading is stored for the elder it was sent for, even when the session ended meanwhile: tell History
            // (it ignores other elders), but leave the form alone, which now belongs to the new session.
            _messenger.Send(new MeasurementSavedMessage(elderId, generation, saved));
            if (_session.Snapshot.Generation != generation) return;
            _pending = null;
            // Edits made while the save was in flight are new input: keep them, only clear when nothing changed.
            if (FormSnapshot() == sent) ResetForm();
            else ClearErrors();
            Saved = SavedResult.Create(saved, Types.FirstOrDefault(t => t.Type == saved.Type), _time.GetUtcNow(), _time.LocalTimeZone);
            SuccessMessage = "Ölçüm kaydedildi.";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The session ended during the save: the state was cleared and the old clientId dropped with it.
        }
        catch (ApiValidationException ex) when (_session.Snapshot.Generation == generation)
        {
            ApplyServerErrors(ex);
            RequestErrorFocus();
        }
        catch (ApiConsentRequiredException ex) when (_session.Snapshot.Generation == generation)
        {
            // 409: nothing was stored. The page offers the consent flow for this elder; the reading stays in the form.
            _pending = null;
            ConsentRequired = true;
            FormError = ex.Message;
        }
        catch (ApiConflictException ex) when (_session.Snapshot.Generation == generation)
        {
            // The key belongs to another reading: never retry with it.
            _pending = null;
            FormError = ex.Message;
        }
        catch (HumanApiException ex) when (_session.Snapshot.Generation == generation)
        {
            // Timeout, unavailable, 503, 5xx: the outcome is unknown, so the pending id stays for the retry.
            FormError = ex.Message;
        }
        catch (HumanApiException)
        {
            // The session ended meanwhile: this error belongs to the old session and is not shown.
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanSave() => !IsBusy;

    private void RequestErrorFocus()
    {
        if (FirstErrorField is var field and not FormField.None) ErrorFieldFocusRequested?.Invoke(this, field);
    }

    /// <summary>Returns the request when every field is valid; otherwise sets the field errors and returns null.</summary>
    private AddMeasurementRequest? Validate()
    {
        if (SelectedType is not { } info)
        {
            TypeError = "Ölçüm türünü seçin.";
            return null;
        }

        var valid = true;

        var primaryError = ParseNumber(ValueText, ValueLabel, info.Decimals, out var value);
        if (primaryError is null && !RangeCheck.IsPrimaryWithinInputRange(info, value))
        {
            primaryError = InputRangeMessage(ValueLabel, info.InputMin, info.InputMax, info.Decimals, info.Unit);
        }
        ValueError = primaryError;
        valid &= primaryError is null;

        decimal? secondary = null;
        if (info.Secondary is { } rule)
        {
            var secondaryError = ParseNumber(SecondaryValueText, rule.Label, info.Decimals, out var secondaryValue);
            if (secondaryError is null && !RangeCheck.IsSecondaryWithinInputRange(info, secondaryValue))
            {
                secondaryError = InputRangeMessage(rule.Label, rule.InputMin, rule.InputMax, info.Decimals, info.Unit);
            }
            // Same input sanity check as the server (D42): systolic must be greater than diastolic.
            if (secondaryError is null && primaryError is null && value <= secondaryValue)
            {
                secondaryError = BloodPressureOrderMessage;
            }
            SecondaryValueError = secondaryError;
            valid &= secondaryError is null;
            secondary = secondaryValue;
        }

        var note = Note.Trim();
        if (note.Length > NoteMaxLength)
        {
            NoteError = $"Not en fazla {NoteMaxLength} karakter olabilir.";
            valid = false;
        }

        DateTimeOffset? measuredAt = null;
        if (UseCustomTime)
        {
            if (!TryToUtc(MeasuredAtLocal, out var utc))
            {
                MeasuredAtError = "Bu saat geçersiz (saat değişikliği).";
            }
            else if (utc > _time.GetUtcNow().Add(FutureTolerance))
            {
                MeasuredAtError = "Ölçüm zamanı gelecekte olamaz.";
            }
            else
            {
                measuredAt = utc;
            }
            valid &= MeasuredAtError is null;
        }

        if (!valid) return null;

        return new AddMeasurementRequest(
            info.Type,
            value,
            secondary,
            SelectedHealthStatus,
            note.Length == 0 ? null : note,
            measuredAt);
    }

    /// <summary>Syntax check only (empty, not a number, decimals). Returns the Turkish message, or null if valid.</summary>
    private static string? ParseNumber(string text, string label, int decimals, out decimal value)
    {
        var parsed = NumberParser.Parse(text, decimals);
        value = parsed.Value;
        return parsed.Problem switch
        {
            NumberProblem.Empty => $"{label} değerini girin.",
            NumberProblem.NotNumber => "Yalnızca sayı girin (ör. 37,5).",
            NumberProblem.NotInteger => $"{label} tam sayı olmalı.",
            NumberProblem.TooManyDecimals => $"En fazla {decimals} ondalık basamak girin.",
            _ => null,
        };
    }

    private static string InputRangeMessage(string label, decimal min, decimal max, int decimals, string unit) =>
        $"{label} {TurkishFormat.Limit(min, decimals)} ile {TurkishFormat.Limit(max, decimals)} {unit} arasında olmalı.";

    /// <summary>Describes where each typed value sits against its normal range. No interpretation or advice.</summary>
    private string? BuildRangeWarning()
    {
        if (SelectedType is not { } info) return null;

        var sentences = new List<string>(2);

        var primary = NumberParser.Parse(ValueText, info.Decimals);
        if (primary.IsValid
            && Sentence(ValueLabel, RangeCheck.PrimaryDirection(info, primary.Value), info.NormalMin, info.NormalMax, info) is { } first)
        {
            sentences.Add(first);
        }

        if (info.Secondary is { } rule)
        {
            var secondary = NumberParser.Parse(SecondaryValueText, info.Decimals);
            if (secondary.IsValid
                && Sentence(rule.Label, RangeCheck.SecondaryDirection(info, secondary.Value), rule.NormalMin, rule.NormalMax, info) is { } second)
            {
                sentences.Add(second);
            }
        }

        return sentences.Count == 0 ? null : $"{string.Join(" ", sentences)} Bu bir tanı değildir.";
    }

    private static string? Sentence(string label, RangeDirection direction, decimal min, decimal max, MeasurementTypeInfo info)
    {
        var word = direction switch
        {
            RangeDirection.High => "üstünde",
            RangeDirection.Low => "altında",
            _ => null,
        };
        return word is null
            ? null
            : $"{label} normal aralığın {word} ({TurkishFormat.Range(min, max, info.Decimals, info.Unit)}).";
    }

    private void UpdateRangeWarning() => RangeWarning = BuildRangeWarning();

    /// <summary>
    /// Maps server field errors onto the form. If none matched a field, <see cref="FormError"/> shows the
    /// server's title (or the unmatched messages, when there are any).
    /// </summary>
    private void ApplyServerErrors(ApiValidationException ex)
    {
        var applied = false;
        var unmatched = new List<string>();
        foreach (var (key, messages) in ex.Errors)
        {
            var text = string.Join(" ", messages);
            switch (key)
            {
                case "type": TypeError = text; applied = true; break;
                case "value": ValueError = text; applied = true; break;
                case "secondaryValue": SecondaryValueError = text; applied = true; break;
                case "healthStatus": HealthStatusError = text; applied = true; break;
                case "note": NoteError = text; applied = true; break;
                case "measuredAt": MeasuredAtError = text; applied = true; break;
                default: unmatched.Add(text); break;
            }
        }

        if (unmatched.Count > 0) FormError = string.Join(" ", unmatched);
        else if (!applied) FormError = ex.Title;
    }

    /// <summary>Clears every field error (not FormError or SuccessMessage). Used when the measurement type changes.</summary>
    private void ClearFieldErrors()
    {
        TypeError = null;
        ValueError = null;
        SecondaryValueError = null;
        HealthStatusError = null;
        NoteError = null;
        MeasuredAtError = null;
    }

    private void ClearErrors()
    {
        TypeError = null;
        ValueError = null;
        SecondaryValueError = null;
        HealthStatusError = null;
        NoteError = null;
        MeasuredAtError = null;
        FormError = null;
        SuccessMessage = null;
        ConsentRequired = false;
    }

    private (MeasurementType? Type, string Value, string Secondary, HealthStatus? Health, string Note, bool Custom, DateTime At)
        FormSnapshot() =>
        (SelectedType?.Type, ValueText, SecondaryValueText, SelectedHealthStatus, Note, UseCustomTime, MeasuredAtLocal);

    private void ResetForm()
    {
        ValueText = string.Empty;
        SecondaryValueText = string.Empty;
        SelectedHealthStatus = null;
        Note = string.Empty;
        UseCustomTime = false;
        MeasuredAtLocal = NowLocal();
        ClearErrors();
    }

    private DateTime NowLocal()
    {
        var now = _time.GetLocalNow().DateTime;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMinute));
    }

    /// <summary>
    /// Converts the local wall-clock time to UTC in the device zone. False when the time does not exist
    /// (the clock jumps forward over it at a DST change), so no ArgumentException escapes.
    /// </summary>
    private bool TryToUtc(DateTime local, out DateTimeOffset utc)
    {
        var zone = _time.LocalTimeZone;
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(unspecified))
        {
            utc = default;
            return false;
        }

        try
        {
            utc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(unspecified, zone), TimeSpan.Zero);
            return true;
        }
        catch (ArgumentException)
        {
            utc = default;
            return false;
        }
    }
}

/// <summary>Form fields that can show an error, in the order they appear on the page.</summary>
public enum FormField
{
    None,
    Type,
    Value,
    SecondaryValue,
    HealthStatus,
    Note,
    MeasuredAt,
}

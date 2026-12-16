using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Charts;
using Human360.Mobile.Core.Session;

namespace Human360.Mobile.Core.ViewModels;

/// <summary>
/// One entry of the type filter. <see cref="Type"/> null is "Tümü" (all types).
/// <see cref="SelectCommand"/> takes the option itself as its parameter; <see cref="IsSelected"/> follows
/// HistoryViewModel.SelectedFilterOption.
/// </summary>
public sealed partial class FilterOption(MeasurementType? type, string label, ICommand selectCommand) : ObservableObject
{
    public MeasurementType? Type { get; } = type;

    public string Label { get; } = label;

    public ICommand SelectCommand { get; } = selectCommand;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>Elder header, type filter and measurement history. Refreshes after a save.</summary>
public sealed partial class HistoryViewModel : ObservableObject, IRecipient<MeasurementSavedMessage>, IRecipient<SessionChangedMessage>
{
    private readonly IHumanApi _api;
    private readonly TimeProvider _time;
    private readonly bool _loadDatabaseLabel;

    /// <summary>Set by the first load; only a list that was loaded reloads itself after a session change.</summary>
    private bool _hasLoaded;
    private readonly SessionService _session;
    private (int Generation, int? ElderId) _stateOf;
    private bool _clearing;
    private CancellationTokenSource? _loadCts;
    private bool _headerLoaded;
    private bool _filtersBuilt;
    private readonly FilterOption _allFilter;
    private FilterOption _lastFilterOption;

    /// <summary>The filter the rows in <see cref="Items"/> were loaded with.</summary>
    private MeasurementType? _shownFilter;

    /// <param name="loadDatabaseLabel">
    /// Whether to call GET /api/health for the header badge. A developer aid: the app turns it on in Debug builds only.
    /// </param>
    /// <param name="session">Tells which elder's history to show (read on every load, never cached).</param>
    /// <param name="messenger">Receives <see cref="SessionChangedMessage"/> and <see cref="MeasurementSavedMessage"/>.</param>
    public HistoryViewModel(
        IHumanApi api, TimeProvider time, SessionService session, IMessenger messenger, bool loadDatabaseLabel = true)
    {
        _loadDatabaseLabel = loadDatabaseLabel;
        _api = api;
        _time = time;
        _session = session;
        _stateOf = (session.Generation, session.SelectedElderId);
        ElderName = string.Empty;
        ElderAgeText = string.Empty;
        CountText = string.Empty;
        _allFilter = _lastFilterOption = new FilterOption(null, "Tümü", SelectFilterCommand);
        Filters.Add(_allFilter);
        SelectedFilterOption = _allFilter;
        messenger.Register<HistoryViewModel, MeasurementSavedMessage>(this, static (vm, m) => vm.Receive(m));
        messenger.Register<HistoryViewModel, SessionChangedMessage>(this, static (vm, m) => vm.Receive(m));
    }

    public ObservableCollection<MeasurementTypeInfo> Types { get; } = [];

    /// <summary>"Tümü" followed by one entry per type. Built once, when the types first load.</summary>
    public ObservableCollection<FilterOption> Filters { get; } = [];

    public ObservableCollection<MeasurementItemViewModel> Items { get; } = [];

    [ObservableProperty]
    public partial string ElderName { get; set; }

    [ObservableProperty]
    public partial string ElderAgeText { get; set; }

    /// <summary>"PostgreSQL" or "Demo verisi" for the header badge; null when unknown or the check failed.</summary>
    [ObservableProperty]
    public partial string? DatabaseLabel { get; set; }

    /// <summary>Null means "Tümü" (all types). Kept in sync with <see cref="SelectedFilterOption"/>.</summary>
    [ObservableProperty]
    public partial MeasurementType? SelectedFilter { get; set; }

    /// <summary>The filter picker binds to this.</summary>
    [ObservableProperty]
    public partial FilterOption? SelectedFilterOption { get; set; }

    /// <summary>7 or 30 days (D48). Only used when one type is selected: "Tümü" lists everything and has no chart.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWeek), nameof(IsMonth), nameof(PeriodText))]
    public partial ChartPeriod SelectedPeriod { get; set; }

    public bool IsWeek => SelectedPeriod == ChartPeriod.Week;

    public bool IsMonth => SelectedPeriod == ChartPeriod.Month;

    /// <summary>"Son 7 gün" / "Son 30 gün".</summary>
    public string PeriodText => SelectedPeriod == ChartPeriod.Week ? "Son 7 gün" : "Son 30 gün";

    /// <summary>The chart of the selected type; null while "Tümü" is selected.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowChart))]
    public partial RangeChartModel? Chart { get; set; }

    public bool ShowChart => Chart is not null;

    /// <summary>The band caption for the selected type ("Belirlenen aralık 60–100 bpm" style), empty without a type.</summary>
    [ObservableProperty]
    public partial string RangeText { get; set; } = string.Empty;

    [RelayCommand]
    private void SelectWeek() => SelectedPeriod = ChartPeriod.Week;

    [RelayCommand]
    private void SelectMonth() => SelectedPeriod = ChartPeriod.Month;

    partial void OnSelectedPeriodChanged(ChartPeriod value)
    {
        if (!_clearing && SelectedFilter is not null) LoadCommand.Execute(null);
    }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>Turkish message for the failed load; null when the last load succeeded.</summary>
    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    /// <summary>"3 kayıt · 1 aralık dışı", or empty while loading or on error.</summary>
    [ObservableProperty]
    public partial string CountText { get; set; }

    /// <summary>Most readings one filtered load asks for (also the API's page size for the chart window).</summary>
    public const int ResultLimit = 500;

    /// <summary>Neutral note shown when a load returned exactly <see cref="ResultLimit"/> rows, so more may exist; else null.</summary>
    [ObservableProperty]
    public partial string? LimitNote { get; set; }

    partial void OnSelectedFilterOptionChanged(FilterOption? value)
    {
        // A filter is never "nothing": clearing the selection restores the previous option.
        if (value is null)
        {
            SelectedFilterOption = _lastFilterOption;
            return;
        }

        _lastFilterOption = value;
        foreach (var option in Filters) option.IsSelected = ReferenceEquals(option, value);
        SelectedFilter = value.Type;
    }

    /// <summary>Chip tap: selects a filter option.</summary>
    [RelayCommand]
    private void SelectFilter(FilterOption? option)
    {
        if (option is not null) SelectedFilterOption = option;
    }

    partial void OnSelectedFilterChanged(MeasurementType? value)
    {
        if (Filters.FirstOrDefault(f => f.Type == value) is { } option) SelectedFilterOption = option;
        if (_shownFilter != value)
        {
            // Rows of another type must never sit under the newly selected chip, not even while loading or after an error.
            Items.Clear();
            Chart = null;
            RangeText = string.Empty;
            CountText = string.Empty;
            LimitNote = null;
            ErrorMessage = null;
            IsEmpty = false;
        }
        if (!_clearing) LoadCommand.Execute(null);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task LoadAsync() => RunLoadAsync(reloadHeader: !_headerLoaded);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task RefreshAsync() => RunLoadAsync(reloadHeader: true);

    /// <summary>
    /// A save for the elder on screen, in the current session generation, refreshes the list. A save for another elder
    /// or from an earlier generation is not this list's business.
    /// </summary>
    public void Receive(MeasurementSavedMessage message)
    {
        var snapshot = _session.Snapshot;
        if (message.ElderId == snapshot.SelectedElderId && message.Generation == snapshot.Generation)
        {
            RefreshCommand.Execute(null);
        }
    }

    /// <summary>
    /// The session ended or changed: clear everything, and when the list was loaded before and an elder is selected,
    /// load again, so a visible page is never left empty.
    /// </summary>
    public void Receive(SessionChangedMessage message)
    {
        ClearState();
        if (_hasLoaded && message.SelectedElderId is not null) LoadCommand.Execute(null);
    }

    /// <summary>
    /// Forgets everything of the previous session or server: rows, header, filters (back to "Tümü"), badge and errors.
    /// A load in flight is cancelled. The next Appearing or Refresh loads again.
    /// </summary>
    public void ClearState()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
        IsBusy = false;

        _clearing = true; // choosing "Tümü" below must not start a load
        try
        {
            Items.Clear();
            Types.Clear();
            for (var i = Filters.Count - 1; i >= 0; i--)
            {
                if (!ReferenceEquals(Filters[i], _allFilter)) Filters.RemoveAt(i);
            }
            SelectedFilterOption = _allFilter;
        }
        finally
        {
            _clearing = false;
        }

        _headerLoaded = false;
        _filtersBuilt = false;
        _shownFilter = null;
        Chart = null;
        RangeText = string.Empty;
        ElderName = string.Empty;
        ElderAgeText = string.Empty;
        DatabaseLabel = null;
        CountText = string.Empty;
        LimitNote = null;
        ErrorMessage = null;
        IsEmpty = false;
        var snapshot = _session.Snapshot;
        _stateOf = (snapshot.Generation, snapshot.SelectedElderId);
    }

    private async Task RunLoadAsync(bool reloadHeader)
    {
        _hasLoaded = true;
        var snapshot = _session.Snapshot;
        if (_stateOf != (snapshot.Generation, snapshot.SelectedElderId))
        {
            ClearState();
            reloadHeader = true;
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        if (snapshot.SelectedElderId is not { } elderId)
        {
            _loadCts = null;
            ShowError(SessionService.NoElderMessage);
            return;
        }

        // Linked to the session: ending the session (sign-out, another elder) stops this request too.
        var cts = _loadCts = CancellationTokenSource.CreateLinkedTokenSource(snapshot.Token);
        var ct = cts.Token;

        IsBusy = true;
        try
        {
            if (reloadHeader) await LoadHeaderAsync(elderId, ct);
            await LoadMeasurementsAsync(elderId, ct);
            ct.ThrowIfCancellationRequested();
            ErrorMessage = null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // A newer load replaced this one; its result is the one that counts.
        }
        catch (HumanApiException ex)
        {
            // A superseded load must not overwrite the state of the newer one.
            if (ReferenceEquals(cts, _loadCts)) ShowError(ex.Message);
        }
        finally
        {
            if (ReferenceEquals(cts, _loadCts)) IsBusy = false;
        }
    }

    private async Task LoadHeaderAsync(int elderId, CancellationToken ct)
    {
        var elder = await _api.GetElderAsync(elderId, ct);
        ct.ThrowIfCancellationRequested();
        ElderName = elder.FullName;
        ElderAgeText = $"{elder.Age} yaş";

        var types = await _api.GetMeasurementTypesAsync(ct);
        ct.ThrowIfCancellationRequested();
        Types.Clear();
        foreach (var type in types) Types.Add(type);

        if (!_filtersBuilt)
        {
            foreach (var type in types)
            {
                Filters.Add(new FilterOption(type.Type, type.DisplayName, SelectFilterCommand)
                {
                    IsSelected = type.Type == SelectedFilter,
                });
            }
            _filtersBuilt = true;
        }
        var label = await LoadDatabaseLabelAsync(ct);
        // A reset while the badge was loading: do not write its label or mark the header as loaded.
        ct.ThrowIfCancellationRequested();
        DatabaseLabel = label;
        _headerLoaded = true;
    }

    /// <summary>Maps the provider name from GET /api/health to a badge. Null for unknown providers.</summary>
    public static string? DatabaseLabelFor(string? provider)
    {
        if (string.IsNullOrWhiteSpace(provider)) return null;
        if (provider.Equals("InMemory", StringComparison.OrdinalIgnoreCase)) return "Demo verisi";
        if (provider.Equals("PostgreSQL", StringComparison.OrdinalIgnoreCase)
            || provider.Equals("Npgsql", StringComparison.OrdinalIgnoreCase)) return "PostgreSQL";
        return null;
    }

    private async Task<string?> LoadDatabaseLabelAsync(CancellationToken ct)
    {
        if (!_loadDatabaseLabel) return null;
        try
        {
            return DatabaseLabelFor(await _api.GetHealthAsync(ct));
        }
        catch (HumanApiException)
        {
            // The badge is optional: a failed health check must not hide the history.
            return null;
        }
    }

    private async Task LoadMeasurementsAsync(int elderId, CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        var zone = _time.LocalTimeZone;
        var filter = SelectedFilter;
        var period = SelectedPeriod;
        // One type selected: the list and the chart show the same 7 or 30 whole local days. "Tümü": the whole history.
        var measurements = filter is null
            ? await _api.GetMeasurementsAsync(elderId, null, ct, limit: ResultLimit)
            : await _api.GetMeasurementsAsync(
                elderId, filter, ct,
                from: RangeChartGeometry.WindowStart(period, now, zone),
                to: RangeChartGeometry.WindowEnd(now, zone),
                limit: ResultLimit);
        ct.ThrowIfCancellationRequested();

        var typeInfo = filter is null ? null : Types.FirstOrDefault(t => t.Type == filter);
        Chart = typeInfo is null ? null : RangeChartGeometry.Build(measurements, typeInfo, period, now, zone);
        RangeText = typeInfo is null ? string.Empty : RangeLabel(typeInfo);

        Items.Clear();
        _shownFilter = SelectedFilter;
        foreach (var measurement in measurements)
        {
            var info = Types.FirstOrDefault(t => t.Type == measurement.Type);
            Items.Add(MeasurementItemViewModel.Create(measurement, info, now, zone));
        }

        IsEmpty = Items.Count == 0;
        LimitNote = measurements.Count >= ResultLimit ? $"Son {ResultLimit} kayıt gösteriliyor" : null;
        var flagged = Items.Count(i => i.IsOutOfRange);
        CountText = Items.Count == 0
            ? (filter is null ? "Kayıt yok" : PeriodText + ": kayıt yok")
            : $"{Items.Count} kayıt" + (flagged > 0 ? $" · {flagged} aralık dışı" : string.Empty);
    }

    private static string RangeLabel(MeasurementTypeInfo info)
    {
        var text = $"Örnek aralık {Formatting.TurkishFormat.Range(info.NormalMin, info.NormalMax, info.Decimals, string.Empty).Trim()}";
        return info.Secondary is { } s
            ? $"{text} / {Formatting.TurkishFormat.Range(s.NormalMin, s.NormalMax, info.Decimals, info.Unit)}"
            : $"{text} {info.Unit}";
    }

    /// <summary>
    /// Shows the error above the list. The last good rows stay, so a dropped connection does not empty a list the
    /// user is reading; but rows of another filter would be misleading, so those go.
    /// </summary>
    private void ShowError(string message)
    {
        ErrorMessage = message;
        if (_shownFilter != SelectedFilter)
        {
            Items.Clear();
            CountText = string.Empty;
            LimitNote = null;
        }
        IsEmpty = false;
    }
}

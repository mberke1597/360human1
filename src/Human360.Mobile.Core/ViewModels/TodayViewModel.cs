using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Session;

namespace Human360.Mobile.Core.ViewModels;

/// <summary>
/// One tile of the Bugün summary: the latest reading of one type, or a neutral "Ölçüm yok" state.
/// The flag is word + icon + colour (<see cref="FlagText"/>); it only says where the value is against the range, never what it means.
/// </summary>
public sealed class TodayTile
{
    public const string NoReadingText = "Ölçüm yok";
    public const string InRangeText = "✓ Aralıkta";

    public string Name { get; init; } = string.Empty;

    /// <summary>"118 bpm"; <see cref="NoReadingText"/> when the type has no reading.</summary>
    public string ValueText { get; init; } = NoReadingText;

    /// <summary>"Bugün 09:42"; empty when there is no reading.</summary>
    public string WhenText { get; init; } = string.Empty;

    public bool HasReading { get; init; }

    public bool IsOutOfRange { get; init; }

    public bool IsInRange => HasReading && !IsOutOfRange;

    /// <summary>"▲ Yüksek", "▼ Düşük", "✓ Aralıkta" (or "Aralık dışı" without type rules); empty when there is no reading.</summary>
    public string FlagText { get; init; } = string.Empty;

    public string AccessibleDescription { get; init; } = string.Empty;
}

/// <summary>
/// The Bugün tab (D49, ADR-002 A6): elder header, the latest reading per measurement type and a neutral
/// "Bugün ölçüm yok" line when nothing was measured today. Reads the elder from the session on every load and reloads after a session change, like the other view models (U3).
/// </summary>
public sealed partial class TodayViewModel : ObservableObject, IRecipient<SessionChangedMessage>
{
    private readonly IHumanApi _api;
    private readonly SessionService _session;
    private readonly TimeProvider _time;
    private CancellationTokenSource? _loadCts;
    private bool _hasLoaded;

    public TodayViewModel(IHumanApi api, SessionService session, IMessenger messenger, TimeProvider? time = null)
    {
        _api = api;
        _session = session;
        _time = time ?? TimeProvider.System;
        ElderName = string.Empty;
        ElderAgeText = string.Empty;
        messenger.Register<TodayViewModel, SessionChangedMessage>(this, static (vm, m) => vm.Receive(m));
    }

    [ObservableProperty]
    public partial string ElderName { get; set; }

    [ObservableProperty]
    public partial string ElderAgeText { get; set; }

    public ObservableCollection<TodayTile> Tiles { get; } = [];

    /// <summary>"Bugün ölçüm yok" when no reading is from today; empty otherwise. Neutral, not a warning.</summary>
    [ObservableProperty]
    public partial string NoTodayText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>Turkish message for the failed load; null when the last load succeeded.</summary>
    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoadAsync()
    {
        _hasLoaded = true;
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;

        var snapshot = _session.Snapshot;
        if (snapshot.SelectedElderId is not { } elderId)
        {
            ClearHeader();
            ErrorMessage = SessionService.NoElderMessage;
            return;
        }

        var cts = _loadCts = CancellationTokenSource.CreateLinkedTokenSource(snapshot.Token);
        // Read once: a superseding load disposes this source while the requests are still in flight.
        var ct = cts.Token;
        IsBusy = true;
        try
        {
            var elder = await _api.GetElderAsync(elderId, ct);
            ct.ThrowIfCancellationRequested();
            ElderName = elder.FullName;
            ElderAgeText = $"{elder.Age} yaş";
            var types = await _api.GetMeasurementTypesAsync(ct);
            // One small request per type (limit=1) instead of the whole history, all at once: the newest reading is all a tile needs.
            var results = await Task.WhenAll(types.Select(info => _api.GetMeasurementsAsync(elderId, info.Type, ct, limit: 1)));
            var measurements = new List<Measurement>(types.Count);
            foreach (var newest in results)
            {
                if (newest.Count > 0) measurements.Add(newest[0]);
            }
            ct.ThrowIfCancellationRequested();
            BuildTiles(types, measurements);
            ErrorMessage = null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // A newer load or a session change replaced this one.
        }
        catch (HumanApiException ex)
        {
            if (ReferenceEquals(cts, _loadCts)) ErrorMessage = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(cts, _loadCts)) IsBusy = false;
        }
    }

    public void Receive(SessionChangedMessage message)
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
        IsBusy = false;
        ClearHeader();
        ErrorMessage = null;
        if (_hasLoaded && message.SelectedElderId is not null) LoadCommand.Execute(null);
    }

    private void BuildTiles(IReadOnlyList<MeasurementTypeInfo> types, IReadOnlyList<Measurement> measurements)
    {
        var now = _time.GetUtcNow();
        var zone = _time.LocalTimeZone;
        Tiles.Clear();
        foreach (var info in types)
        {
            var latest = measurements.Where(m => m.Type == info.Type).OrderByDescending(m => m.MeasuredAt).FirstOrDefault();
            if (latest is null)
            {
                Tiles.Add(new TodayTile
                {
                    Name = info.DisplayName,
                    AccessibleDescription = $"{info.DisplayName}: {TodayTile.NoReadingText}",
                });
                continue;
            }

            var item = MeasurementItemViewModel.Create(latest, info, now, zone);
            var flag = item.IsOutOfRange ? item.OutOfRangeText ?? "Aralık dışı" : TodayTile.InRangeText;
            Tiles.Add(new TodayTile
            {
                Name = info.DisplayName,
                ValueText = item.ValueText,
                WhenText = item.MeasuredAtText,
                HasReading = true,
                IsOutOfRange = item.IsOutOfRange,
                FlagText = flag,
                AccessibleDescription = item.AccessibleDescription,
            });
        }

        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var anyToday = measurements.Any(m => TimeZoneInfo.ConvertTime(m.MeasuredAt, zone).Date == today);
        NoTodayText = anyToday ? string.Empty : "Bugün ölçüm yok";
    }

    private void ClearHeader()
    {
        Tiles.Clear();
        NoTodayText = string.Empty;
        ElderName = string.Empty;
        ElderAgeText = string.Empty;
    }
}

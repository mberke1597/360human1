using CommunityToolkit.Mvvm.Messaging;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Tests.Support;
using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Core.Tests.ViewModels;

public sealed class HistoryViewModelTests
{
    private static Measurement Make(int id, MeasurementType type, decimal value, HealthStatus status, bool outOfRange,
        DateTimeOffset measuredAt, decimal? secondary = null) =>
        new(id, 1, type, value, secondary, TestData.Info(type).Unit, status, null, measuredAt, outOfRange);

    private static FakeHumanApi SeededApi()
    {
        var api = new FakeHumanApi();
        api.Measurements.Add(Make(1, MeasurementType.Pulse, 118, HealthStatus.Fair, true,
            new DateTimeOffset(2026, 12, 1, 8, 42, 0, TimeSpan.Zero)));       // 11:42 local
        api.Measurements.Add(Make(2, MeasurementType.Temperature, 37.8m, HealthStatus.Good, true,
            new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero)));      // Dün 18:00 local
        api.Measurements.Add(Make(3, MeasurementType.BloodPressure, 128, HealthStatus.Good, false,
            new DateTimeOffset(2026, 11, 30, 6, 0, 0, TimeSpan.Zero), 84));
        return api;
    }

    /// <summary>The fake API completes synchronously, but wait for the view model to settle regardless.</summary>
    private static async Task Settle(HistoryViewModel vm)
    {
        while (vm.IsBusy) await Task.Yield();
    }

    [Fact]
    public async Task Load_fills_header_types_and_formatted_items()
    {
        var api = SeededApi();
        var vm = new TestEnv().History(api);

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal("Ayşe Demir", vm.ElderName);
        Assert.Equal("78 yaş", vm.ElderAgeText);
        Assert.Equal(4, vm.Types.Count);
        Assert.Equal(3, vm.Items.Count);

        var pulse = vm.Items[0];
        Assert.Equal("Nabız", pulse.DisplayName);
        Assert.Equal("118 bpm", pulse.ValueText);
        Assert.Equal("Orta", pulse.HealthLabel);
        Assert.Equal("Bugün 11:42", pulse.MeasuredAtText);
        Assert.Equal("1 Ara 2026 11:42", pulse.MeasuredAtFullText);
        Assert.True(pulse.IsOutOfRange);

        Assert.Equal("37,8 °C", vm.Items[1].ValueText);
        Assert.Equal("Dün 18:00", vm.Items[1].MeasuredAtText);
        Assert.Equal("128/84 mmHg", vm.Items[2].ValueText);
        Assert.False(vm.Items[2].IsOutOfRange);

        Assert.Equal("3 kayıt · 2 aralık dışı", vm.CountText);
        Assert.False(vm.IsEmpty);
        Assert.Null(vm.ErrorMessage);
        Assert.False(vm.IsBusy);
    }

    [Theory]
    [InlineData("InMemory", "Demo verisi")]
    [InlineData("inmemory", "Demo verisi")]
    [InlineData("PostgreSQL", "PostgreSQL")]
    [InlineData("Npgsql", "PostgreSQL")]
    [InlineData("SomethingElse", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void DatabaseLabelFor_maps_provider_names(string? provider, string? expected) =>
        Assert.Equal(expected, HistoryViewModel.DatabaseLabelFor(provider));

    [Fact]
    public async Task Header_shows_database_badge_from_health_check()
    {
        var api = SeededApi();
        api.HealthProvider = "PostgreSQL";
        var vm = new TestEnv().History(api);

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal("PostgreSQL", vm.DatabaseLabel);
    }

    [Fact]
    public async Task Clearing_the_filter_restores_the_previous_option()
    {
        var vm = new TestEnv().History(SeededApi());
        await vm.LoadCommand.ExecuteAsync(null);
        var pulse = vm.Filters[1];

        vm.SelectedFilterOption = pulse;
        vm.SelectedFilterOption = null;

        Assert.Equal(pulse, vm.SelectedFilterOption);
        Assert.Equal(MeasurementType.Pulse, vm.SelectedFilter);
    }

    [Fact]
    public async Task Failed_health_check_hides_badge_but_keeps_history()
    {
        var api = SeededApi();
        api.HealthFailure = new ApiUnavailableException();
        var vm = new TestEnv().History(api);

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Null(vm.DatabaseLabel);
        Assert.Null(vm.ErrorMessage);
        Assert.Equal(3, vm.Items.Count);
    }

    [Fact]
    public async Task Empty_history_sets_IsEmpty()
    {
        var vm = new TestEnv().History(new FakeHumanApi());

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.True(vm.IsEmpty);
        Assert.Empty(vm.Items);
        Assert.Equal("Kayıt yok", vm.CountText);
    }

    [Fact]
    public async Task Choosing_a_filter_calls_the_api_with_the_type()
    {
        var api = SeededApi();
        var vm = new TestEnv().History(api);
        await vm.LoadCommand.ExecuteAsync(null);

        vm.SelectedFilter = MeasurementType.Pulse;
        await Settle(vm);

        Assert.Equal(MeasurementType.Pulse, api.MeasurementFilters[^1]);
        var item = Assert.Single(vm.Items);
        Assert.Equal(MeasurementType.Pulse, item.Type);

        vm.SelectedFilter = null;
        await Settle(vm);

        Assert.Null(api.MeasurementFilters[^1]);
        Assert.Equal(3, vm.Items.Count);
    }

    [Fact]
    public async Task Failed_refresh_keeps_the_last_good_rows_and_shows_the_error()
    {
        var api = SeededApi();
        var vm = new TestEnv().History(api);
        await vm.LoadCommand.ExecuteAsync(null);

        api.ReadFailure = new ApiUnavailableException();
        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("Sunucuya ulaşılamıyor.", vm.ErrorMessage);
        Assert.Equal(3, vm.Items.Count);
        Assert.Equal("3 kayıt · 2 aralık dışı", vm.CountText);
        Assert.False(vm.IsEmpty);
        Assert.False(vm.IsBusy);

        // "Tekrar dene" works once the server is back, and the banner goes away.
        api.ReadFailure = null;
        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Null(vm.ErrorMessage);
        Assert.Equal(3, vm.Items.Count);
    }

    [Fact]
    public async Task Failed_first_load_shows_the_error_with_no_rows()
    {
        var api = SeededApi();
        api.ReadFailure = new ApiUnavailableException();
        var vm = new TestEnv().History(api);

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal("Sunucuya ulaşılamıyor.", vm.ErrorMessage);
        Assert.Empty(vm.Items);
        Assert.False(vm.IsEmpty);
    }

    [Fact]
    public async Task Failed_load_for_another_filter_does_not_keep_rows_of_the_old_filter()
    {
        var api = SeededApi();
        var vm = new TestEnv().History(api);
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.Equal(3, vm.Items.Count);

        api.ReadFailure = new ApiUnavailableException();
        vm.SelectedFilter = MeasurementType.Pulse;
        await Settle(vm);

        Assert.NotNull(vm.ErrorMessage);
        Assert.Empty(vm.Items);
        Assert.Equal(string.Empty, vm.CountText);
    }

    [Fact]
    public async Task Select_command_chooses_the_filter_and_marks_only_that_option_selected()
    {
        var api = SeededApi();
        var vm = new TestEnv().History(api);
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.Equal([true, false, false, false, false], vm.Filters.Select(f => f.IsSelected));

        var tansiyon = vm.Filters[2];
        tansiyon.SelectCommand.Execute(tansiyon);
        await Settle(vm);

        Assert.Equal(MeasurementType.BloodPressure, vm.SelectedFilter);
        Assert.Equal(MeasurementType.BloodPressure, api.MeasurementFilters[^1]);
        Assert.Equal([false, false, true, false, false], vm.Filters.Select(f => f.IsSelected));

        vm.SelectedFilter = null;
        await Settle(vm);

        Assert.Equal([true, false, false, false, false], vm.Filters.Select(f => f.IsSelected));
    }

    [Fact]
    public async Task Rows_get_direction_text_and_one_spoken_description()
    {
        var api = SeededApi();
        api.Measurements.Add(Make(4, MeasurementType.BloodPressure, 150, HealthStatus.Poor, true,
            new DateTimeOffset(2026, 12, 1, 7, 0, 0, TimeSpan.Zero), 95));
        var vm = new TestEnv().History(api);

        await vm.LoadCommand.ExecuteAsync(null);

        var pulse = vm.Items.Single(i => i.Id == 1);
        Assert.Equal("▲ Yüksek", pulse.OutOfRangeText);
        Assert.Equal("Nabız, 118 bpm, Aralık dışı: Yüksek, Genel durum: Orta, Bugün 11:42", pulse.AccessibleDescription);

        var bp = vm.Items.Single(i => i.Id == 4);
        Assert.Equal("Büyük ▲ Yüksek, Küçük ▲ Yüksek", bp.OutOfRangeText);
        Assert.Equal(
            "Tansiyon, 150 bölü 95 mmHg, Aralık dışı: Büyük değer yüksek, küçük değer yüksek, Genel durum: Kötü, Bugün 10:00",
            bp.AccessibleDescription);

        var inRange = vm.Items.Single(i => i.Id == 3);
        Assert.Null(inRange.OutOfRangeText);
        Assert.DoesNotContain("Aralık dışı", inRange.AccessibleDescription);
    }

    [Fact]
    public void Row_without_type_rules_falls_back_to_the_server_flag_and_includes_the_note()
    {
        var measurement = new Measurement(9, 1, MeasurementType.Pulse, 118, null, "bpm", HealthStatus.Good,
            "merdiven sonrası", new DateTimeOffset(2026, 12, 1, 8, 42, 0, TimeSpan.Zero), true);

        var row = MeasurementItemViewModel.Create(measurement, null, TestData.UtcNow, TestData.Zone);

        Assert.Equal("Aralık dışı", row.OutOfRangeText);
        Assert.Equal(
            "Pulse, 118 bpm, Aralık dışı, Genel durum: İyi, Not: merdiven sonrası, Bugün 11:42",
            row.AccessibleDescription);
    }

    [Fact]
    public async Task Saved_measurement_message_refreshes_the_list()
    {
        var api = SeededApi();
        var env = new TestEnv();
        var vm = env.History(api);
        await vm.LoadCommand.ExecuteAsync(null);

        var saved = Make(50, MeasurementType.Pulse, 80, HealthStatus.Good, false, TestData.UtcNow);
        api.Measurements.Add(saved);
        env.Messenger.Send(new MeasurementSavedMessage(saved.ElderId, env.Session.Generation, saved));
        await Settle(vm);

        Assert.Equal(4, vm.Items.Count);
        Assert.Contains(vm.Items, i => i.Id == 50);
    }

    [Fact]
    public async Task Superseded_failed_load_leaves_no_error_and_keeps_the_newer_items()
    {
        var api = SeededApi();
        var vm = new TestEnv().History(api);
        await vm.LoadCommand.ExecuteAsync(null);

        var gate = new TaskCompletionSource<bool>();
        api.NextMeasurementsGate = gate;
        var stale = vm.RefreshCommand.ExecuteAsync(null); // parks on the gate
        Assert.True(vm.IsBusy);

        vm.SelectedFilter = MeasurementType.Pulse;        // newer load finishes straight away
        Assert.False(vm.IsBusy);
        Assert.Single(vm.Items);

        gate.SetException(new ApiUnavailableException());
        await stale;                                       // must not throw

        Assert.Null(vm.ErrorMessage);
        Assert.Single(vm.Items);
        Assert.Equal(MeasurementType.Pulse, vm.Items[0].Type);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Slow_first_load_that_is_overtaken_by_a_second_does_not_overwrite_its_result()
    {
        var api = SeededApi();
        var vm = new TestEnv().History(api);
        var gate = new TaskCompletionSource<bool>();
        api.NextMeasurementsGate = gate;
        var slow = vm.LoadCommand.ExecuteAsync(null);      // all types; parks on the gate

        vm.SelectedFilter = MeasurementType.Pulse;         // second load, answers at once
        await Settle(vm);
        Assert.Single(vm.Items);

        gate.SetResult(true);                              // the slow answer (3 rows) arrives last
        await slow;

        Assert.Single(vm.Items);
        Assert.Equal(MeasurementType.Pulse, vm.Items[0].Type);
        Assert.Equal("1 kayıt · 1 aralık dışı", vm.CountText);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Changing_the_filter_clears_rows_count_and_error_at_once()
    {
        var api = SeededApi();
        var vm = new TestEnv().History(api);
        await vm.LoadCommand.ExecuteAsync(null);
        api.ReadFailure = new ApiUnavailableException();
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(3, vm.Items.Count);
        Assert.NotNull(vm.ErrorMessage);

        var gate = new TaskCompletionSource<bool>();
        api.NextMeasurementsGate = gate;
        vm.SelectedFilter = MeasurementType.BloodPressure;  // load is parked: nothing of the old filter may show

        Assert.Empty(vm.Items);
        Assert.Equal(string.Empty, vm.CountText);
        Assert.Null(vm.ErrorMessage);
        Assert.False(vm.IsEmpty);

        api.ReadFailure = null;
        gate.SetResult(true);
        await Settle(vm);
        Assert.Single(vm.Items);
    }

    [Fact]
    public async Task Same_filter_refresh_keeps_the_rows_while_it_loads()
    {
        var api = SeededApi();
        var vm = new TestEnv().History(api);
        await vm.LoadCommand.ExecuteAsync(null);

        var gate = new TaskCompletionSource<bool>();
        api.NextMeasurementsGate = gate;
        var refresh = vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(3, vm.Items.Count);
        gate.SetResult(true);
        await refresh;
    }

    [Fact]
    public async Task Database_label_is_not_requested_when_turned_off()
    {
        var api = SeededApi();
        api.HealthProvider = "PostgreSQL";
        var vm = new TestEnv().History(api, loadDatabaseLabel: false);

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Null(vm.DatabaseLabel);
        Assert.Equal(0, api.HealthCalls);
    }

    [Fact]
    public async Task Filter_options_list_all_then_each_type_and_stay_in_sync()
    {
        var api = SeededApi();
        var vm = new TestEnv().History(api);
        await vm.LoadCommand.ExecuteAsync(null);
        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(new[] { "Tümü", "Nabız", "Tansiyon", "Kan şekeri", "Ateş" }, vm.Filters.Select(f => f.Label));

        vm.SelectedFilterOption = vm.Filters[4]; // Ateş
        Assert.Equal(MeasurementType.Temperature, vm.SelectedFilter);
        Assert.Equal(MeasurementType.Temperature, api.MeasurementFilters[^1]);

        vm.SelectedFilter = null;
        Assert.Same(vm.Filters[0], vm.SelectedFilterOption);
    }

    [Fact]
    public async Task All_filter_loads_everything_without_window_or_chart()
    {
        var api = SeededApi();
        var vm = new TestEnv().History(api);

        await vm.LoadCommand.ExecuteAsync(null);

        var query = Assert.Single(api.MeasurementQueries);
        Assert.Null(query.From);
        Assert.Equal(HistoryViewModel.ResultLimit, query.Limit); // explicit cap, same as the server default
        Assert.Null(vm.Chart);
        Assert.False(vm.ShowChart);
    }

    [Fact]
    public async Task Selecting_a_type_loads_the_7_day_window_and_builds_the_chart()
    {
        var api = SeededApi();
        var vm = new TestEnv().History(api);
        await vm.LoadCommand.ExecuteAsync(null);

        vm.SelectedFilter = MeasurementType.Pulse;
        await Settle(vm);

        var query = api.MeasurementQueries[^1];
        Assert.Equal(MeasurementType.Pulse, query.Type);
        Assert.Equal(new DateTimeOffset(2026, 11, 25, 0, 0, 0, TimeSpan.FromHours(3)), query.From);
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.FromHours(3)), query.To);
        Assert.Equal(500, query.Limit);
        Assert.True(vm.ShowChart);
        Assert.Single(vm.Chart!.Points);
        Assert.Equal("Örnek aralık 60–100 bpm", vm.RangeText);
        Assert.Equal("Son 7 gün", vm.PeriodText);
        Assert.Single(vm.Items);
    }

    [Fact]
    public async Task Switching_to_30_days_reloads_with_a_wider_window_and_bars()
    {
        var api = SeededApi();
        api.Measurements.Add(Make(9, MeasurementType.Pulse, 72, HealthStatus.Good, false,
            new DateTimeOffset(2026, 11, 10, 6, 0, 0, TimeSpan.Zero)));
        var vm = new TestEnv().History(api);
        await vm.LoadCommand.ExecuteAsync(null);
        vm.SelectedFilter = MeasurementType.Pulse;
        await Settle(vm);
        Assert.Single(vm.Items);

        vm.SelectMonthCommand.Execute(null);
        await Settle(vm);

        Assert.True(vm.IsMonth);
        Assert.False(vm.IsWeek);
        Assert.Equal(new DateTimeOffset(2026, 11, 2, 0, 0, 0, TimeSpan.FromHours(3)), api.MeasurementQueries[^1].From);
        Assert.Equal(2, vm.Items.Count);
        Assert.Equal(2, vm.Chart!.Bars.Count);
        Assert.Empty(vm.Chart.Points);
        Assert.Equal("Son 30 gün", vm.PeriodText);
    }

    [Fact]
    public async Task Blood_pressure_chart_has_segments_and_both_bands()
    {
        var api = SeededApi();
        var vm = new TestEnv().History(api);
        await vm.LoadCommand.ExecuteAsync(null);

        vm.SelectedFilter = MeasurementType.BloodPressure;
        await Settle(vm);

        Assert.Single(vm.Chart!.Segments);
        Assert.Equal(2, vm.Chart.Bands.Count);
        Assert.Equal("Örnek aralık 90–140 / 60–90 mmHg", vm.RangeText);
    }

    [Fact]
    public async Task Going_back_to_All_clears_the_chart()
    {
        var api = SeededApi();
        var vm = new TestEnv().History(api);
        await vm.LoadCommand.ExecuteAsync(null);
        vm.SelectedFilter = MeasurementType.Pulse;
        await Settle(vm);

        vm.SelectedFilter = null;
        await Settle(vm);

        Assert.Null(vm.Chart);
        Assert.Equal(string.Empty, vm.RangeText);
        Assert.Equal(3, vm.Items.Count);
    }
}

using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Session;
using Human360.Mobile.Core.Tests.Support;
using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Core.Tests.ViewModels;

public sealed class TodayViewModelTests
{
    private static TodayViewModel Make(TestEnv env, FakeHumanApi api) => new(api, env.Session, env.Messenger, new FixedTime());

    [Fact]
    public async Task Load_fills_the_elder_header()
    {
        var env = new TestEnv();
        var vm = Make(env, new FakeHumanApi());

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal("Ayşe Demir", vm.ElderName);
        Assert.Equal("78 yaş", vm.ElderAgeText);
        Assert.Null(vm.ErrorMessage);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Load_without_a_selected_elder_shows_the_no_elder_message()
    {
        var env = new TestEnv(elderId: null);
        var vm = Make(env, new FakeHumanApi());

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal(SessionService.NoElderMessage, vm.ErrorMessage);
        Assert.Equal(string.Empty, vm.ElderName);
    }

    [Fact]
    public async Task Load_failure_sets_the_error_and_clears_busy()
    {
        var env = new TestEnv();
        var api = new FakeHumanApi { ReadFailure = new ApiUnavailableException() };
        var vm = Make(env, api);

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal(new ApiUnavailableException().Message, vm.ErrorMessage);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Session_change_clears_the_header_and_reloads_when_already_loaded()
    {
        var env = new TestEnv();
        var api = new FakeHumanApi();
        var vm = Make(env, api);
        await vm.LoadCommand.ExecuteAsync(null);

        api.Elder = new Elder(2, "Mehmet Kaya", new DateOnly(1950, 1, 1), 76);
        env.Session.SelectElder(2);
        while (vm.IsBusy) await Task.Yield();

        Assert.Equal("Mehmet Kaya", vm.ElderName);
    }

    [Fact]
    public void Session_reset_before_any_load_only_clears()
    {
        var env = new TestEnv();
        var vm = Make(env, new FakeHumanApi());

        env.Session.Reset();

        Assert.Equal(string.Empty, vm.ElderName);
        Assert.Null(vm.ErrorMessage);
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => TestData.UtcNow;
        public override TimeZoneInfo LocalTimeZone => TestData.Zone;
    }

    [Fact]
    public async Task Load_without_readings_gives_one_neutral_tile_per_type_and_no_today_text()
    {
        var env = new TestEnv();
        var vm = Make(env, new FakeHumanApi());

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal(4, vm.Tiles.Count);
        Assert.All(vm.Tiles, t => Assert.False(t.HasReading));
        Assert.Equal("Bugün ölçüm yok", vm.NoTodayText);
    }

    [Fact]
    public async Task Load_shows_the_latest_reading_per_type_with_a_flag_word()
    {
        var env = new TestEnv();
        var api = new FakeHumanApi();
        api.Measurements.Add(new Measurement(1, 1, MeasurementType.Pulse, 70, null, "bpm", HealthStatus.Good, null,
            TestData.UtcNow.AddHours(-1), false, ClientId: null));
        api.Measurements.Add(new Measurement(2, 1, MeasurementType.Pulse, 118, null, "bpm", HealthStatus.Good, null,
            TestData.UtcNow.AddMinutes(-5), true, ClientId: null));
        api.Measurements.Add(new Measurement(3, 1, MeasurementType.Temperature, 36.6m, null, "°C", HealthStatus.Good, null,
            TestData.UtcNow.AddMinutes(-9), false, ClientId: null));
        var vm = Make(env, api);

        await vm.LoadCommand.ExecuteAsync(null);

        var pulse = vm.Tiles.Single(t => t.Name == "Nabız");
        Assert.Equal("118 bpm", pulse.ValueText);
        Assert.Equal("▲ Yüksek", pulse.FlagText);
        Assert.True(pulse.IsOutOfRange);
        Assert.Equal("✓ Aralıkta", vm.Tiles.Single(t => t.Name == "Ateş").FlagText);
        Assert.False(vm.Tiles.Single(t => t.Name == "Kan şekeri").HasReading);
        Assert.Equal(string.Empty, vm.NoTodayText);
    }

    [Fact]
    public async Task Load_asks_for_the_newest_reading_of_each_type_only()
    {
        var env = new TestEnv();
        var api = new FakeHumanApi();
        api.Measurements.Add(new Measurement(1, 1, MeasurementType.Pulse, 70, null, "bpm", HealthStatus.Good, null, TestData.UtcNow.AddDays(-2), false));
        api.Measurements.Add(new Measurement(2, 1, MeasurementType.Pulse, 118, null, "bpm", HealthStatus.Fair, null, TestData.UtcNow.AddHours(-1), true));
        var vm = Make(env, api);

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal(4, api.MeasurementQueries.Count);
        Assert.All(api.MeasurementQueries, q => { Assert.NotNull(q.Type); Assert.Equal(1, q.Limit); });
        Assert.Equal("118 bpm", vm.Tiles.Single(t => t.Name == "Nabız").ValueText);
        Assert.Equal("▲ Yüksek", vm.Tiles.Single(t => t.Name == "Nabız").FlagText);
    }
}

using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Tests.Support;
using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Core.Tests.ViewModels;

public sealed class HistoryLimitNoteTests
{
    private static FakeHumanApi ApiWithPulseReadings(int count)
    {
        var api = new FakeHumanApi();
        var start = TestData.UtcNow.AddHours(-1);
        for (var i = 0; i < count; i++)
        {
            api.Measurements.Add(new Measurement(
                i + 1, 1, MeasurementType.Pulse, 80, null, "bpm", HealthStatus.Good, null, start.AddMinutes(-i), false));
        }
        return api;
    }

    [Fact]
    public async Task Exactly_the_limit_shows_the_neutral_line()
    {
        var vm = new TestEnv().History(ApiWithPulseReadings(HistoryViewModel.ResultLimit));
        await vm.LoadCommand.ExecuteAsync(null);

        vm.SelectedFilterOption = vm.Filters.First(f => f.Type == MeasurementType.Pulse);
        while (vm.IsBusy) await Task.Yield();

        Assert.Equal(HistoryViewModel.ResultLimit, vm.Items.Count);
        Assert.Equal("Son 500 kayıt gösteriliyor", vm.LimitNote);
    }

    [Fact]
    public async Task Below_the_limit_shows_no_line()
    {
        var vm = new TestEnv().History(ApiWithPulseReadings(HistoryViewModel.ResultLimit - 1));
        await vm.LoadCommand.ExecuteAsync(null);

        vm.SelectedFilterOption = vm.Filters.First(f => f.Type == MeasurementType.Pulse);
        while (vm.IsBusy) await Task.Yield();

        Assert.Null(vm.LimitNote);
    }

    [Fact]
    public async Task Switching_back_to_all_keeps_the_line_while_the_cap_is_still_hit_and_clears_it_below()
    {
        var api = ApiWithPulseReadings(HistoryViewModel.ResultLimit);
        var vm = new TestEnv().History(api);
        await vm.LoadCommand.ExecuteAsync(null);
        vm.SelectedFilterOption = vm.Filters.First(f => f.Type == MeasurementType.Pulse);
        while (vm.IsBusy) await Task.Yield();
        Assert.NotNull(vm.LimitNote);

        vm.SelectedFilterOption = vm.Filters[0];
        while (vm.IsBusy) await Task.Yield();
        Assert.NotNull(vm.LimitNote);

        api.Measurements.RemoveRange(0, 10);
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.Null(vm.LimitNote);
    }

    [Fact]
    public async Task All_types_also_shows_the_line_when_the_server_cap_is_hit()
    {
        var api = ApiWithPulseReadings(HistoryViewModel.ResultLimit);
        var vm = new TestEnv().History(api);
        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Null(vm.SelectedFilter);
        Assert.Equal(HistoryViewModel.ResultLimit, vm.Items.Count);
        Assert.Equal("Son 500 kayıt gösteriliyor", vm.LimitNote);
        Assert.Equal(HistoryViewModel.ResultLimit, api.MeasurementQueries[0].Limit);
    }

    [Fact]
    public async Task All_types_below_the_cap_shows_no_line()
    {
        var vm = new TestEnv().History(ApiWithPulseReadings(HistoryViewModel.ResultLimit - 1));
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.Null(vm.LimitNote);
    }
}

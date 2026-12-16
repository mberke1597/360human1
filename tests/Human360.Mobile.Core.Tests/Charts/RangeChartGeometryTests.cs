using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Charts;
using Human360.Mobile.Core.Tests.Support;

namespace Human360.Mobile.Core.Tests.Charts;

public sealed class RangeChartGeometryTests
{
    // 12:00 local on 1 Dec 2026 (UTC+3).
    private static readonly DateTimeOffset Now = TestData.UtcNow;
    private static readonly MeasurementTypeInfo Pulse = TestData.Info(MeasurementType.Pulse);
    private static readonly MeasurementTypeInfo Bp = TestData.Info(MeasurementType.BloodPressure);

    private static Measurement M(MeasurementType type, decimal v, int daysAgo, int hourLocal = 9, decimal? sec = null, bool? outOfRange = null)
    {
        var info = TestData.Info(type);
        var at = new DateTimeOffset(2026, 12, 1, hourLocal, 0, 0, TimeSpan.FromHours(3)).AddDays(-daysAgo);
        var flag = outOfRange ?? (v < info.NormalMin || v > info.NormalMax);
        return new Measurement(1, 1, type, v, sec, info.Unit, HealthStatus.Good, null, at, flag);
    }

    [Fact]
    public void Window_is_whole_local_days_ending_after_today()
    {
        Assert.Equal(new DateTimeOffset(2026, 11, 25, 0, 0, 0, TimeSpan.FromHours(3)), RangeChartGeometry.WindowStart(ChartPeriod.Week, Now, TestData.Zone));
        Assert.Equal(new DateTimeOffset(2026, 11, 2, 0, 0, 0, TimeSpan.FromHours(3)), RangeChartGeometry.WindowStart(ChartPeriod.Month, Now, TestData.Zone));
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.FromHours(3)), RangeChartGeometry.WindowEnd(Now, TestData.Zone));
    }

    [Fact]
    public void No_readings_gives_the_empty_model()
    {
        var model = RangeChartGeometry.Build([], Pulse, ChartPeriod.Week, Now, TestData.Zone);
        Assert.True(model.IsEmpty);
        Assert.Empty(model.Points);
        Assert.Contains("ölçüm yok", model.AccessibleSummary);
    }

    [Fact]
    public void Readings_outside_the_window_are_ignored()
    {
        var model = RangeChartGeometry.Build([M(MeasurementType.Pulse, 80, 10)], Pulse, ChartPeriod.Week, Now, TestData.Zone);
        Assert.True(model.IsEmpty);
    }

    [Fact]
    public void Single_point_has_no_connecting_line_and_values_scale_inside_the_plot()
    {
        var model = RangeChartGeometry.Build([M(MeasurementType.Pulse, 118, 0)], Pulse, ChartPeriod.Week, Now, TestData.Zone);
        var p = Assert.Single(model.Points);
        Assert.False(p.ConnectsToPrevious);
        Assert.True(p.IsOutOfRange);
        Assert.InRange(p.X, 0, 1);
        Assert.InRange(p.Y, 0, 1);
        // 118 is above the 100 edge, so it sits higher (smaller Y) than the band top.
        Assert.True(p.Y < model.Bands[0].YTop);
    }

    [Fact]
    public void Band_edges_are_ordered_labelled_and_captioned()
    {
        var model = RangeChartGeometry.Build([M(MeasurementType.Pulse, 80, 0)], Pulse, ChartPeriod.Week, Now, TestData.Zone);
        var band = Assert.Single(model.Bands);
        Assert.True(band.YTop < band.YBottom);
        Assert.Equal("100", band.TopLabel);
        Assert.Equal("60", band.BottomLabel);
        Assert.Equal("örnek aralık", band.Caption);
    }

    [Fact]
    public void Value_in_the_middle_of_the_band_is_between_the_edges()
    {
        var model = RangeChartGeometry.Build([M(MeasurementType.Pulse, 80, 0)], Pulse, ChartPeriod.Week, Now, TestData.Zone);
        var y = model.Points[0].Y;
        Assert.InRange(y, model.Bands[0].YTop, model.Bands[0].YBottom);
        Assert.False(model.Points[0].IsOutOfRange);
    }

    [Fact]
    public void Week_points_are_in_time_order_and_the_line_breaks_after_a_gap_of_empty_days()
    {
        var model = RangeChartGeometry.Build(
            [M(MeasurementType.Pulse, 70, 0), M(MeasurementType.Pulse, 72, 1), M(MeasurementType.Pulse, 75, 5)],
            Pulse, ChartPeriod.Week, Now, TestData.Zone);
        Assert.Equal(3, model.Points.Count);
        Assert.True(model.Points[0].X < model.Points[1].X && model.Points[1].X < model.Points[2].X);
        Assert.False(model.Points[0].ConnectsToPrevious);
        Assert.False(model.Points[1].ConnectsToPrevious); // 4 empty days between
        Assert.True(model.Points[2].ConnectsToPrevious);
    }

    [Fact]
    public void Week_has_seven_day_ticks_ending_with_Bugun()
    {
        var model = RangeChartGeometry.Build([M(MeasurementType.Pulse, 70, 0)], Pulse, ChartPeriod.Week, Now, TestData.Zone);
        Assert.Equal(7, model.Ticks.Count);
        Assert.Equal("Bugün", model.Ticks[^1].Text);
        Assert.Equal("Ça", model.Ticks[0].Text); // 25 Nov 2026 is a Wednesday
    }

    [Fact]
    public void Blood_pressure_week_draws_one_segment_per_reading_and_two_bands()
    {
        var model = RangeChartGeometry.Build(
            [M(MeasurementType.BloodPressure, 150, 0, sec: 95), M(MeasurementType.BloodPressure, 128, 0, 18, sec: 82)],
            Bp, ChartPeriod.Week, Now, TestData.Zone);
        Assert.Empty(model.Points);
        Assert.Equal(2, model.Segments.Count);
        Assert.Equal(2, model.Bands.Count);
        Assert.All(model.Segments, s => Assert.True(s.YTop < s.YBottom));
        Assert.True(model.Segments[0].IsOutOfRange);
        Assert.False(model.Segments[1].IsOutOfRange);
    }

    [Fact]
    public void Blood_pressure_with_secondary_above_value_stays_inside_the_plot_and_keeps_top_above_bottom()
    {
        var model = RangeChartGeometry.Build(
            [M(MeasurementType.BloodPressure, 80, 0, sec: 160, outOfRange: true)],
            Bp, ChartPeriod.Week, Now, TestData.Zone);

        var s = Assert.Single(model.Segments);
        Assert.True(s.YTop < s.YBottom);
        Assert.InRange(s.YTop, 0, 1);
        Assert.InRange(s.YBottom, 0, 1);
    }

    [Fact]
    public void Month_groups_readings_into_a_daily_min_max_bar()
    {
        var model = RangeChartGeometry.Build(
            [M(MeasurementType.Pulse, 70, 0, 8), M(MeasurementType.Pulse, 110, 0, 20), M(MeasurementType.Pulse, 80, 3)],
            Pulse, ChartPeriod.Month, Now, TestData.Zone);
        Assert.Empty(model.Points);
        Assert.Equal(2, model.Bars.Count);
        var today = model.Bars[^1];
        Assert.True(today.IsOutOfRange);
        Assert.True(today.YTop < today.YBottom);
        Assert.False(model.Bars[0].IsOutOfRange);
        Assert.True(model.Bars[0].X < today.X);
        Assert.InRange(today.X, 0, 1);
    }

    [Fact]
    public void Month_blood_pressure_has_a_bar_per_value_per_day()
    {
        var model = RangeChartGeometry.Build(
            [M(MeasurementType.BloodPressure, 130, 0, sec: 85)], Bp, ChartPeriod.Month, Now, TestData.Zone);
        Assert.Equal(new[] { 0, 1 }, model.Bars.Select(b => b.Series).ToArray());
    }

    [Fact]
    public void Month_ticks_are_weekly_with_day_and_month()
    {
        var model = RangeChartGeometry.Build([M(MeasurementType.Pulse, 70, 0)], Pulse, ChartPeriod.Month, Now, TestData.Zone);
        Assert.Equal("2 Kas", model.Ticks[0].Text);
        Assert.Equal("1 Ara", model.Ticks[^1].Text);
    }

    [Fact]
    public void Summary_counts_flagged_readings_and_carries_the_disclaimer_without_interpretation()
    {
        var model = RangeChartGeometry.Build(
            [M(MeasurementType.Pulse, 118, 0), M(MeasurementType.Pulse, 70, 1)], Pulse, ChartPeriod.Week, Now, TestData.Zone);
        Assert.Contains("2 ölçüm", model.AccessibleSummary);
        Assert.Contains("1 tanesi örnek aralığın dışında", model.AccessibleSummary);
        Assert.Contains("Bu bir teşhis değildir.", model.AccessibleSummary);
    }

    [Fact]
    public void Reading_at_local_midnight_belongs_to_the_new_day_and_the_window_end_is_exclusive()
    {
        var start = RangeChartGeometry.WindowStart(ChartPeriod.Week, Now, TestData.Zone);
        var end = RangeChartGeometry.WindowEnd(Now, TestData.Zone);
        Measurement At(DateTimeOffset t) => new(1, 1, MeasurementType.Pulse, 80, null, "bpm", HealthStatus.Good, null, t, false);

        // First instant of the window is in; one tick before it is the previous day, out; the end instant is tomorrow, out.
        var model = RangeChartGeometry.Build(
            [At(start), At(start.AddTicks(-1)), At(end.AddTicks(-1)), At(end)], Pulse, ChartPeriod.Week, Now, TestData.Zone);
        Assert.Equal(2, model.Points.Count);
        Assert.Equal(0, model.Points[0].X, 6);
        Assert.InRange(model.Points[1].X, 6.0 / 7, 1.0);
    }

    [Fact]
    public void Day_is_taken_in_the_local_zone_not_utc()
    {
        // 22:30 UTC on 30 Nov is 01:30 local on 1 Dec (UTC+3): it must land on today's tick, not yesterday's.
        var m = new Measurement(1, 1, MeasurementType.Pulse, 80, null, "bpm", HealthStatus.Good, null,
            new DateTimeOffset(2026, 11, 30, 22, 30, 0, TimeSpan.Zero), false);
        var model = RangeChartGeometry.Build([m], Pulse, ChartPeriod.Month, Now, TestData.Zone);
        var bar = Assert.Single(model.Bars);
        Assert.Equal(29.5 / 30, bar.X, 6);
    }

    [Fact]
    public void Equal_values_still_scale_without_dividing_by_zero()
    {
        var model = RangeChartGeometry.Build([M(MeasurementType.Pulse, 80, 0)], Pulse, ChartPeriod.Week, Now, TestData.Zone);
        Assert.All(model.Points, p => Assert.True(double.IsFinite(p.Y)));
    }
}

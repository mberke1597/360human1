using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Formatting;

namespace Human360.Mobile.Core.Charts;

/// <summary>How many days the Geçmiş chart covers (D48/D50).</summary>
public enum ChartPeriod
{
    Week,
    Month,
}

/// <summary>One reading as a dot on the 7-day chart. X and Y are 0..1 inside the plot (Y 0 is the top).</summary>
/// <param name="ConnectsToPrevious">The data line is drawn from the previous point; false after a gap of more than one empty day.</param>
/// <param name="IsOutOfRange">Drawn as a diamond (not a circle) so the flag never depends on colour alone.</param>
public sealed record ChartPoint(double X, double Y, bool IsOutOfRange, bool ConnectsToPrevious);

/// <summary>One blood-pressure reading: a vertical segment from the small to the big value (7-day chart).</summary>
public sealed record ChartSegment(double X, double YTop, double YBottom, bool IsOutOfRange);

/// <summary>One day of the 30-day chart: the day's lowest to highest value (a daily min-max bar). Series 1 is the small blood-pressure value.</summary>
public sealed record ChartBar(double X, double YTop, double YBottom, bool IsOutOfRange, int Series);

/// <summary>The neutral band of the example range with its two labelled edges.</summary>
public sealed record ChartBand(double YTop, double YBottom, string TopLabel, string BottomLabel, string Caption);

public sealed record ChartTick(double X, string Text);

/// <summary>Everything the GraphicsView needs, in plot fractions. The drawable only scales and paints it.</summary>
public sealed record RangeChartModel(
    ChartPeriod Period,
    bool IsEmpty,
    IReadOnlyList<ChartBand> Bands,
    IReadOnlyList<ChartPoint> Points,
    IReadOnlyList<ChartSegment> Segments,
    IReadOnlyList<ChartBar> Bars,
    IReadOnlyList<ChartTick> Ticks,
    string AccessibleSummary)
{
    public static RangeChartModel Empty(ChartPeriod period) =>
        new(period, true, [], [], [], [], [], "Grafik: bu dönemde ölçüm yok.");
}

/// <summary>
/// Pure geometry of the Geçmiş chart (D48/D50): a neutral band for the example range with dashed, labelled edges;
/// one dot per reading for 7 days (blood pressure: one segment per reading); a min-max bar per day for 30 days.
/// No trend lines, no interpretation: only where values sit against the example range.
/// </summary>
public static class RangeChartGeometry
{
    private static readonly string[] DayAbbreviations = ["Pz", "Pt", "Sa", "Ça", "Pe", "Cu", "Ct"];
    private const double Padding = 0.08;

    public static int Days(ChartPeriod period) => period == ChartPeriod.Week ? 7 : 30;

    /// <summary>Start of the window (inclusive): local midnight of the first day, as an instant.</summary>
    public static DateTimeOffset WindowStart(ChartPeriod period, DateTimeOffset now, TimeZoneInfo zone) =>
        LocalMidnight(TodayLocal(now, zone).AddDays(-(Days(period) - 1)), zone);

    /// <summary>End of the window (exclusive): local midnight after today.</summary>
    public static DateTimeOffset WindowEnd(DateTimeOffset now, TimeZoneInfo zone) =>
        LocalMidnight(TodayLocal(now, zone).AddDays(1), zone);

    /// <param name="readings">Readings of one type; any order. Readings outside the window are ignored.</param>
    public static RangeChartModel Build(
        IReadOnlyList<Measurement> readings, MeasurementTypeInfo info, ChartPeriod period, DateTimeOffset now, TimeZoneInfo zone)
    {
        var days = Days(period);
        var firstDay = TodayLocal(now, zone).AddDays(-(days - 1));
        var inWindow = readings
            .Select(m => (m, Local: TimeZoneInfo.ConvertTime(m.MeasuredAt, zone).DateTime))
            .Where(t => t.Local.Date >= firstDay && t.Local.Date <= firstDay.AddDays(days - 1))
            .OrderBy(t => t.m.MeasuredAt)
            .ToList();
        if (inWindow.Count == 0) return RangeChartModel.Empty(period);

        var hasSecondary = info.Secondary is not null;
        var lo = info.NormalMin;
        var hi = info.NormalMax;
        if (info.Secondary is { } s)
        {
            lo = Math.Min(lo, s.NormalMin);
            hi = Math.Max(hi, s.NormalMax);
        }
        foreach (var (m, _) in inWindow)
        {
            // Secondary above Value is not expected (the API validates it), but the scale and the segment must not break if it happens.
            var second = hasSecondary ? m.SecondaryValue ?? m.Value : m.Value;
            lo = Math.Min(lo, Math.Min(m.Value, second));
            hi = Math.Max(hi, Math.Max(m.Value, second));
        }
        var pad = (hi - lo) * (decimal)Padding;
        lo -= pad;
        hi += pad;
        double Y(decimal v) => 1 - (double)((v - lo) / (hi - lo));
        double X(DateTime local) => (local - firstDay).TotalDays / days;

        var bands = new List<ChartBand> { Band(info.NormalMin, info.NormalMax, Y, hasSecondary ? "büyük" : null, info.Decimals) };
        if (info.Secondary is { } sec) bands.Add(Band(sec.NormalMin, sec.NormalMax, Y, "küçük", info.Decimals));

        var points = new List<ChartPoint>();
        var segments = new List<ChartSegment>();
        var bars = new List<ChartBar>();

        if (period == ChartPeriod.Week)
        {
            DateTime? previousDay = null;
            foreach (var (m, local) in inWindow)
            {
                var x = X(local);
                if (hasSecondary)
                {
                    var second = m.SecondaryValue ?? m.Value;
                    segments.Add(new ChartSegment(x, Y(Math.Max(m.Value, second)), Y(Math.Min(m.Value, second)), m.IsOutOfRange));
                }
                else
                {
                    var connects = previousDay is { } p && (local.Date - p).TotalDays <= 1;
                    points.Add(new ChartPoint(x, Y(m.Value), m.IsOutOfRange, connects));
                }
                previousDay = local.Date;
            }
        }
        else
        {
            foreach (var day in inWindow.GroupBy(t => t.Local.Date).OrderBy(g => g.Key))
            {
                var x = (day.Key - firstDay).TotalDays / days + 0.5 / days;
                var flagged = day.Any(t => t.m.IsOutOfRange);
                bars.Add(new ChartBar(x, Y(day.Max(t => t.m.Value)), Y(day.Min(t => t.m.Value)), flagged, 0));
                if (hasSecondary)
                {
                    var small = day.Select(t => t.m.SecondaryValue ?? t.m.Value).ToList();
                    bars.Add(new ChartBar(x, Y(small.Max()), Y(small.Min()), flagged, 1));
                }
            }
        }

        var ticks = BuildTicks(period, firstDay, days);
        var outCount = inWindow.Count(t => t.m.IsOutOfRange);
        var summary = $"Grafik: son {days} gün, {inWindow.Count} ölçüm, {outCount} tanesi örnek aralığın dışında. Bu bir teşhis değildir.";
        return new RangeChartModel(period, false, bands, points, segments, bars, ticks, summary);
    }

    private static ChartBand Band(decimal min, decimal max, Func<decimal, double> y, string? which, int decimals)
    {
        string F(decimal v) => TurkishFormat.Limit(v, decimals);
        var caption = which is null ? "örnek aralık" : $"örnek aralık ({which})";
        return new ChartBand(y(max), y(min), F(max), F(min), caption);
    }

    private static List<ChartTick> BuildTicks(ChartPeriod period, DateTime firstDay, int days)
    {
        var ticks = new List<ChartTick>();
        for (var i = 0; i < days; i++)
        {
            var date = firstDay.AddDays(i);
            if (period == ChartPeriod.Week)
            {
                ticks.Add(new ChartTick((i + 0.5) / days, i == days - 1 ? "Bugün" : DayAbbreviations[(int)date.DayOfWeek]));
            }
            else if (i % 7 == 0 || i == days - 1)
            {
                ticks.Add(new ChartTick((i + 0.5) / days, TurkishFormat.DayMonth(date)));
            }
        }
        return ticks;
    }

    private static DateTime TodayLocal(DateTimeOffset now, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(now, zone).Date;

    private static DateTimeOffset LocalMidnight(DateTime localDate, TimeZoneInfo zone) =>
        new(localDate, zone.GetUtcOffset(localDate));
}

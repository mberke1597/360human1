using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Formatting;
using Human360.Mobile.Core.Tests.Support;

namespace Human360.Mobile.Core.Tests.Formatting;

public sealed class TurkishFormatTests
{
    [Fact]
    public void Numbers_use_the_type_decimals_and_a_comma()
    {
        Assert.Equal("36,8", TurkishFormat.Number(36.8m, 1));
        Assert.Equal("36,0", TurkishFormat.Number(36m, 1));
        Assert.Equal("118", TurkishFormat.Number(118m, 0));
        Assert.Equal("1234", TurkishFormat.Number(1234m, 0)); // no thousands separator
    }

    [Fact]
    public void Limits_drop_decimals_for_whole_numbers_only()
    {
        Assert.Equal("30", TurkishFormat.Limit(30, 1));
        Assert.Equal("45", TurkishFormat.Limit(45m, 1));
        Assert.Equal("36,5", TurkishFormat.Limit(36.5m, 1));
    }

    [Fact]
    public void Ranges_show_both_ends_and_the_unit()
    {
        Assert.Equal("60–100 bpm", TurkishFormat.Range(60, 100, 0, "bpm"));
        Assert.Equal("36,0–37,5 °C", TurkishFormat.Range(36.0m, 37.5m, 1, "°C"));
    }

    [Fact]
    public void Blood_pressure_value_is_slash_separated_without_unit()
    {
        Assert.Equal("128/84", TurkishFormat.Value(128, 84, 0));
        Assert.Equal("37,8", TurkishFormat.Value(37.8m, null, 1));
    }

    [Theory]
    [InlineData(HealthStatus.Good, "İyi")]
    [InlineData(HealthStatus.Fair, "Orta")]
    [InlineData(HealthStatus.Poor, "Kötü")]
    public void Health_labels_are_turkish(HealthStatus status, string expected)
    {
        Assert.Equal(expected, TurkishFormat.HealthLabel(status));
    }

    [Fact]
    public void Same_day_shows_Bugün_and_the_local_time()
    {
        var measured = new DateTimeOffset(2026, 12, 1, 9, 42, 0, TimeSpan.Zero); // 12:42 in Turkey

        Assert.Equal("Bugün 12:42", TurkishFormat.When(measured, TestData.UtcNow, TestData.Zone));
    }

    [Fact]
    public void Previous_day_shows_Dün()
    {
        var measured = new DateTimeOffset(2026, 11, 30, 15, 10, 0, TimeSpan.Zero); // 18:10 in Turkey

        Assert.Equal("Dün 18:10", TurkishFormat.When(measured, TestData.UtcNow, TestData.Zone));
    }

    [Fact]
    public void Older_dates_show_day_and_Turkish_month_abbreviation()
    {
        var sameYear = new DateTimeOffset(2026, 11, 21, 5, 5, 0, TimeSpan.Zero); // 08:05 in Turkey
        var otherYear = new DateTimeOffset(2025, 12, 2, 5, 5, 0, TimeSpan.Zero);

        Assert.Equal("21 Kas 08:05", TurkishFormat.When(sameYear, TestData.UtcNow, TestData.Zone));
        Assert.Equal("2 Ara 2025 08:05", TurkishFormat.When(otherYear, TestData.UtcNow, TestData.Zone));
    }

    [Fact]
    public void Full_timestamp_includes_the_year()
    {
        var measured = new DateTimeOffset(2026, 11, 21, 5, 5, 0, TimeSpan.Zero);

        Assert.Equal("21 Kas 2026 08:05", TurkishFormat.Full(measured, TestData.Zone));
    }
}

using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Formatting;
using Human360.Mobile.Core.Tests.Support;

namespace Human360.Mobile.Core.Tests.Formatting;

public sealed class RangeCheckTests
{
    [Theory]
    [InlineData(59, true)]
    [InlineData(60, false)]
    [InlineData(100, false)]
    [InlineData(101, true)]
    [InlineData(118, true)]
    public void Pulse_normal_range_boundaries_are_inclusive(decimal value, bool outOfRange)
    {
        Assert.Equal(outOfRange, RangeCheck.IsOutOfRange(TestData.Info(MeasurementType.Pulse), value, null));
    }

    [Fact]
    public void Blood_pressure_is_out_of_range_when_either_value_is_out()
    {
        var bp = TestData.Info(MeasurementType.BloodPressure);

        Assert.False(RangeCheck.IsOutOfRange(bp, 120, 85));
        Assert.True(RangeCheck.IsOutOfRange(bp, 120, 95));   // secondary above 90
        Assert.True(RangeCheck.IsOutOfRange(bp, 150, 85));   // primary above 140
        Assert.True(RangeCheck.IsPrimaryOutOfRange(bp, 150));
        Assert.False(RangeCheck.IsSecondaryOutOfRange(bp, null));
    }

    [Fact]
    public void Temperature_boundaries_use_one_decimal()
    {
        var temp = TestData.Info(MeasurementType.Temperature);

        Assert.False(RangeCheck.IsOutOfRange(temp, 36.0m, null));
        Assert.False(RangeCheck.IsOutOfRange(temp, 37.5m, null));
        Assert.True(RangeCheck.IsOutOfRange(temp, 37.6m, null));
    }

    [Theory]
    [InlineData(19, false)]
    [InlineData(20, true)]
    [InlineData(250, true)]
    [InlineData(251, false)]
    public void Pulse_input_range(decimal value, bool accepted)
    {
        Assert.Equal(accepted, RangeCheck.IsWithinInputRange(TestData.Info(MeasurementType.Pulse), value, null));
    }

    [Fact]
    public void Blood_pressure_input_requires_both_values_in_their_input_ranges()
    {
        var bp = TestData.Info(MeasurementType.BloodPressure);

        Assert.True(RangeCheck.IsWithinInputRange(bp, 120, 80));
        Assert.True(RangeCheck.IsWithinInputRange(bp, 120, 200));
        Assert.False(RangeCheck.IsWithinInputRange(bp, 120, null));  // secondary missing
        Assert.False(RangeCheck.IsWithinInputRange(bp, 120, 25));    // secondary below 30
        Assert.False(RangeCheck.IsWithinInputRange(bp, 40, 80));     // primary below 50
    }

    [Fact]
    public void Secondary_value_is_rejected_for_types_without_one()
    {
        Assert.False(RangeCheck.IsWithinInputRange(TestData.Info(MeasurementType.Pulse), 80, 70));
    }

    [Theory]
    [InlineData(59, RangeDirection.Low)]
    [InlineData(60, RangeDirection.None)]
    [InlineData(100, RangeDirection.None)]
    [InlineData(101, RangeDirection.High)]
    public void Primary_direction_uses_inclusive_bounds(decimal value, RangeDirection expected) =>
        Assert.Equal(expected, RangeCheck.PrimaryDirection(TestData.Info(MeasurementType.Pulse), value));

    [Theory]
    [InlineData(59, RangeDirection.Low)]
    [InlineData(60, RangeDirection.None)]
    [InlineData(91, RangeDirection.High)]
    public void Secondary_direction_is_none_without_a_rule(decimal value, RangeDirection expectedForBp)
    {
        var bp = TestData.Info(MeasurementType.BloodPressure);
        Assert.Equal(expectedForBp, RangeCheck.SecondaryDirection(bp, value));
        Assert.Equal(RangeDirection.None, RangeCheck.SecondaryDirection(TestData.Info(MeasurementType.Pulse), value));
        Assert.Equal(RangeDirection.None, RangeCheck.SecondaryDirection(bp, null));
    }

    [Theory]
    [InlineData(MeasurementType.Pulse, 118, 0, "▲ Yüksek", "Yüksek")]
    [InlineData(MeasurementType.Pulse, 50, 0, "▼ Düşük", "Düşük")]
    [InlineData(MeasurementType.Temperature, 37.8, 0, "▲ Yüksek", "Yüksek")]
    [InlineData(MeasurementType.BloodPressure, 150, 80, "Büyük ▲ Yüksek", "Büyük değer yüksek")]
    [InlineData(MeasurementType.BloodPressure, 120, 55, "Küçük ▼ Düşük", "küçük değer düşük")]
    [InlineData(MeasurementType.BloodPressure, 150, 55, "Büyük ▲ Yüksek, Küçük ▼ Düşük", "Büyük değer yüksek, küçük değer düşük")]
    [InlineData(MeasurementType.BloodPressure, 120, 95, "Küçük ▲ Yüksek", "küçük değer yüksek")]
    public void Direction_text_names_the_value_that_is_out(
        MeasurementType type, double value, double secondary, string symbols, string spoken)
    {
        var info = TestData.Info(type);
        decimal? sec = secondary == 0 ? null : (decimal)secondary;

        Assert.Equal(symbols, RangeCheck.DirectionText(info, (decimal)value, sec, true));
        Assert.Equal(spoken, RangeCheck.SpokenDirectionText(info, (decimal)value, sec, true));
    }

    [Fact]
    public void Direction_text_is_null_in_range_and_falls_back_to_the_server_flag()
    {
        var pulse = TestData.Info(MeasurementType.Pulse);

        Assert.Null(RangeCheck.DirectionText(pulse, 80, null, false));
        Assert.Equal("Aralık dışı", RangeCheck.DirectionText(null, 118, null, true));
        Assert.Null(RangeCheck.DirectionText(null, 118, null, false));
        // Server flag set although the loaded ranges say in range (ranges changed): still flagged, no direction.
        Assert.Equal("Aralık dışı", RangeCheck.DirectionText(pulse, 80, null, true));
    }
}

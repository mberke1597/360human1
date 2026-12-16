using Human360.Domain.Elders;
using Human360.Domain.Measurements;

namespace Human360.UnitTests.Domain;

public class MeasurementRulesTests
{
    private static readonly DateTime Now = new(2026, 11, 23, 10, 0, 0, DateTimeKind.Utc);

    private static Measurement Create(MeasurementType type, decimal value, decimal? secondary = null) =>
        Measurement.Create(1, type, value, secondary, HealthStatus.Good, null, Now.AddHours(-1), Now);

    [Theory]
    [InlineData(MeasurementType.Pulse, 60, false)]
    [InlineData(MeasurementType.Pulse, 100, false)]
    [InlineData(MeasurementType.Pulse, 59, true)]
    [InlineData(MeasurementType.Pulse, 118, true)]
    [InlineData(MeasurementType.BloodSugar, 70, false)]
    [InlineData(MeasurementType.BloodSugar, 141, true)]
    [InlineData(MeasurementType.Temperature, 36.0, false)]
    [InlineData(MeasurementType.Temperature, 37.5, false)]
    [InlineData(MeasurementType.Temperature, 37.6, true)]
    [InlineData(MeasurementType.Temperature, 35.9, true)]
    public void IsOutOfRange_follows_normal_range(MeasurementType type, double value, bool expected) =>
        Assert.Equal(expected, Create(type, (decimal)value).IsOutOfRange);

    [Theory]
    [InlineData(120, 80, false)]
    [InlineData(150, 80, true)]  // systolic high
    [InlineData(120, 95, true)]  // only diastolic high
    [InlineData(120, 55, true)]  // only diastolic low
    [InlineData(90, 60, false)]  // boundaries inclusive
    public void BloodPressure_checks_both_values(int systolic, int diastolic, bool expected) =>
        Assert.Equal(expected, Create(MeasurementType.BloodPressure, systolic, diastolic).IsOutOfRange);

    [Fact]
    public void Health_status_is_optional()
    {
        var m = Measurement.Create(1, MeasurementType.Pulse, 72, null, null, null, Now.AddHours(-1), Now);

        Assert.Null(m.HealthStatus);
        Assert.Equal(HealthStatus.Poor,
            Measurement.Create(1, MeasurementType.Pulse, 72, null, HealthStatus.Poor, null, Now.AddHours(-1), Now).HealthStatus);
    }

    [Fact]
    public void Temperature_accepts_one_decimal_but_not_two()
    {
        Assert.Equal(37.8m, Create(MeasurementType.Temperature, 37.8m).Value);

        var ex = Assert.Throws<MeasurementValidationException>(() => Create(MeasurementType.Temperature, 37.85m));
        Assert.Contains(ex.Errors, e => e.Field == "value" && e.Message == "Ateş en fazla 1 ondalık basamak içermeli.");
    }

    [Fact]
    public void Pulse_rejects_decimals()
    {
        var ex = Assert.Throws<MeasurementValidationException>(() => Create(MeasurementType.Pulse, 72.5m));
        Assert.Contains(ex.Errors, e => e.Message == "Nabız tam sayı olmalı.");
    }

    [Theory]
    [InlineData(MeasurementType.Pulse, 19, "Nabız 20 ile 250 bpm arasında olmalı.")]
    [InlineData(MeasurementType.Pulse, 251, "Nabız 20 ile 250 bpm arasında olmalı.")]
    [InlineData(MeasurementType.BloodSugar, 601, "Kan şekeri 20 ile 600 mg/dL arasında olmalı.")]
    [InlineData(MeasurementType.Temperature, 45.1, "Ateş 30 ile 45 °C arasında olmalı.")]
    [InlineData(MeasurementType.Temperature, 29.9, "Ateş 30 ile 45 °C arasında olmalı.")]
    public void Values_outside_input_range_are_rejected(MeasurementType type, double value, string message)
    {
        var ex = Assert.Throws<MeasurementValidationException>(() => Create(type, (decimal)value));
        var error = Assert.Single(ex.Errors);
        Assert.Equal("value", error.Field);
        Assert.Equal(message, error.Message);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(250)]
    public void Input_range_boundaries_are_accepted(int value) =>
        Assert.Equal(value, Create(MeasurementType.Pulse, value).Value);

    [Theory]
    [InlineData(90, 90)]
    [InlineData(120, 120)]
    [InlineData(90, 150)]
    [InlineData(80, 120)]
    public void BloodPressure_systolic_must_exceed_diastolic(decimal systolic, decimal diastolic)
    {
        var ex = Assert.Throws<MeasurementValidationException>(() => Create(MeasurementType.BloodPressure, systolic, diastolic));
        Assert.Contains(ex.Errors, e => e.Field == "secondaryValue" && e.Message == "Küçük tansiyon, büyük tansiyondan küçük olmalı.");
    }

    [Fact]
    public void BloodPressure_systolic_one_above_diastolic_is_accepted() =>
        Assert.Equal(81, Create(MeasurementType.BloodPressure, 81, 80).Value);

    [Fact]
    public void BloodPressure_secondary_outside_input_range_is_rejected()
    {
        var ex = Assert.Throws<MeasurementValidationException>(() => Create(MeasurementType.BloodPressure, 120, 201));
        Assert.Contains(ex.Errors, e => e.Field == "secondaryValue" && e.Message == "Küçük tansiyon 30 ile 200 mmHg arasında olmalı.");
    }

    [Fact]
    public void Secondary_value_not_allowed_for_other_types()
    {
        var ex = Assert.Throws<MeasurementValidationException>(() => Create(MeasurementType.Pulse, 72, 80));
        Assert.Contains(ex.Errors, e => e.Field == "secondaryValue");
    }

    [Fact]
    public void Rules_are_listed_in_contract_order()
    {
        Assert.Equal(
            [MeasurementType.Pulse, MeasurementType.BloodPressure, MeasurementType.BloodSugar, MeasurementType.Temperature],
            MeasurementRules.All.Select(r => r.Type));
        Assert.True(MeasurementRules.BloodPressure.HasSecondary);
        Assert.Equal(1, MeasurementRules.Temperature.Decimals);
    }

    [Fact]
    public void Unit_comes_from_rule() => Assert.Equal("mmHg", Create(MeasurementType.BloodPressure, 120, 80).Unit);

    [Theory]
    [InlineData(2026, 11, 23, 78)]
    [InlineData(2026, 3, 11, 77)]
    [InlineData(2026, 3, 12, 78)]
    public void Elder_age(int y, int m, int d, int expected) =>
        Assert.Equal(expected, new Elder(1, "Ayşe Demir", new DateOnly(1948, 3, 12)).AgeOn(new DateOnly(y, m, d)));
}

public class ElderDomainTests
{
    [Fact]
    public void Age_from_birth_year_only_and_unknown()
    {
        var today = new DateOnly(2026, 12, 16);
        Assert.Equal(76, Elder.Create("Ali", 1950).AgeOn(today));
        Assert.Null(Elder.Create("Ali", null).AgeOn(today));
    }

    [Fact]
    public void Name_is_required_trimmed_and_renamable()
    {
        Assert.Throws<ArgumentException>(() => Elder.Create("  ", null));
        var e = Elder.Create("  Ali ", null);
        Assert.Equal("Ali", e.FullName);
        e.Rename(" Veli ");
        Assert.Equal("Veli", e.FullName);
    }
}

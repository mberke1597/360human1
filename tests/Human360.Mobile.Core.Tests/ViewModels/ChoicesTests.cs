using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Tests.Support;
using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Core.Tests.ViewModels;

public sealed class ChoicesTests
{
    [Fact]
    public void Choices_expose_label_and_start_unselected()
    {
        var health = new HealthChoice(HealthStatus.Fair, "Orta", null!);
        var type = new TypeChoice(TestData.Info(MeasurementType.Pulse), null!);
        var filter = new FilterOption(MeasurementType.Pulse, "Nabız", null!);

        Assert.Equal("Orta", health.Label);
        Assert.Equal("Nabız", type.Label);
        Assert.Equal("Nabız", filter.Label);
        Assert.False(health.IsSelected);
        Assert.False(type.IsSelected);
        Assert.False(filter.IsSelected);
    }

    [Fact]
    public void FilterOption_raises_PropertyChanged_for_IsSelected()
    {
        var filter = new FilterOption(null, "Tümü", null!);
        var raised = 0;
        filter.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FilterOption.IsSelected)) raised++;
        };

        filter.IsSelected = true;

        Assert.True(filter.IsSelected);
        Assert.Equal(1, raised);
    }
}

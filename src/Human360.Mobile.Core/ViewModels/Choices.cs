using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using Human360.Mobile.Core.Api;

namespace Human360.Mobile.Core.ViewModels;

/// <summary>
/// One measurement-type tile. <see cref="SelectCommand"/> takes <see cref="Info"/> as its parameter.
/// <see cref="IsSelected"/> is kept in step with AddMeasurementViewModel.SelectedType.
/// </summary>
public sealed partial class TypeChoice(MeasurementTypeInfo info, ICommand selectCommand) : ObservableObject
{
    public MeasurementTypeInfo Info { get; } = info;

    public ICommand SelectCommand { get; } = selectCommand;

    public string Label => Info.DisplayName;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Label for screen readers; announces the selected state.</summary>
    public string AccessibleLabel => IsSelected ? $"{Label}, seçili" : Label;

    partial void OnIsSelectedChanged(bool value) => OnPropertyChanged(nameof(AccessibleLabel));
}

/// <summary>
/// One overall-status button. <see cref="SelectCommand"/> takes <see cref="Status"/> as its parameter.
/// <see cref="IsSelected"/> follows AddMeasurementViewModel.SelectedHealthStatus.
/// </summary>
public sealed partial class HealthChoice(HealthStatus status, string label, ICommand selectCommand) : ObservableObject
{
    public HealthStatus Status { get; } = status;

    public ICommand SelectCommand { get; } = selectCommand;

    public string Label { get; } = label;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Label for screen readers; announces the selected state.</summary>
    public string AccessibleLabel => IsSelected ? $"{Label}, seçili" : Label;

    partial void OnIsSelectedChanged(bool value) => OnPropertyChanged(nameof(AccessibleLabel));
}

using Human360.Mobile.Core.ViewModels;
using Human360.Mobile.Services;

namespace Human360.Mobile.Pages;

public partial class TodayPage : ContentPage
{
	public TodayPage(TodayViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = viewModel;
	}

	private TodayViewModel ViewModel => (TodayViewModel)BindingContext;

	protected override void OnAppearing()
	{
		base.OnAppearing();
		ViewModel.LoadCommand.Execute(null);
	}

	private async void OnAddClicked(object? sender, EventArgs e) => await Shell.Current.GoToAsync("//add");

	private async void OnAddPersonClicked(object? sender, EventArgs e)
	{
		if (await Flows.AddElderAsync()) ViewModel.LoadCommand.Execute(null);
	}

	private async void OnSwitchClicked(object? sender, EventArgs e)
	{
		var names = ViewModel.ElderChoices.Select(c => c.DisplayName).ToArray();
		var chosen = await DisplayActionSheetAsync("Kimin için?", "Vazgeç", null, names);
		if (chosen is null || chosen == "Vazgeç") return;
		var index = Array.IndexOf(names, chosen);
		if (index >= 0) ViewModel.ChooseElderCommand.Execute(ViewModel.ElderChoices[index]);
	}
}

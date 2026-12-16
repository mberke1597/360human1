using Human360.Mobile.Core.ViewModels;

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
}

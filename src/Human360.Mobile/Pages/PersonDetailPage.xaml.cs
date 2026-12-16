using Human360.Mobile.Core.ViewModels;
using Human360.Mobile.Services;

namespace Human360.Mobile.Pages;

public partial class PersonDetailPage : ContentPage
{
	public PersonDetailPage(PersonDetailViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = viewModel;
		// The dialog explains that new readings can no longer be saved (PersonDetailViewModel.WithdrawMessage).
		viewModel.Confirm = (title, message) => DisplayAlertAsync(title, message, "Rızayı geri al", "Vazgeç");
		viewModel.Consents.CollectionChanged += (_, _) => NoConsentsLabel.IsVisible = viewModel.Consents.Count == 0;
	}

	private PersonDetailViewModel ViewModel => (PersonDetailViewModel)BindingContext;

	public async Task OpenAsync(int elderId)
	{
		await ViewModel.InitAsync(elderId);
		NoConsentsLabel.IsVisible = ViewModel.Consents.Count == 0;
		Title = ViewModel.ElderName;
	}

	private async void OnGiveConsentClicked(object? sender, EventArgs e)
	{
		var id = ViewModel.ElderId;
		if (await Flows.GiveConsentAsync(id, ViewModel.ElderName)) await ViewModel.InitAsync(id);
	}
}

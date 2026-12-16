namespace Human360.Mobile.Pages;

public partial class AccountNoticePage : ContentPage
{
	public AccountNoticePage() => InitializeComponent();

	private async void OnBack(object? sender, EventArgs e) => await Navigation.PopAsync();
}

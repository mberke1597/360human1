using Human360.Mobile.Core.ViewModels;
using Human360.Mobile.Services;

namespace Human360.Mobile.Pages;

public partial class SettingsPage : ContentPage
{
#if DEBUG
	private readonly ServerSettings _settings;
#endif

#if DEBUG
	public SettingsPage(SettingsViewModel viewModel, ServerSettings settings)
#else
	public SettingsPage(SettingsViewModel viewModel)
#endif
	{
		InitializeComponent();
		BindingContext = viewModel;
#if DEBUG
		// Developer tool: change the API address. Not in Release builds at all (pentest M3, M4).
		_settings = settings;
		DeveloperSection.IsVisible = true;
		DeveloperSection.Children.Add(new Label { Text = "Geliştirici", Style = (Style)Application.Current!.Resources["SectionHeadingLabel"] });
		var button = new Button { Text = "Sunucu adresi", Style = (Style)Application.Current!.Resources["SecondaryButton"] };
		button.Clicked += async (_, _) => await OnServerClicked();
		DeveloperSection.Children.Add(button);
#endif
	}

	protected override void OnAppearing()
	{
		base.OnAppearing();
		((SettingsViewModel)BindingContext).People?.LoadCommand.Execute(null);
	}

	private async void OnPersonTapped(object? sender, TappedEventArgs e)
	{
		if (e.Parameter is int id) await Flows.OpenPersonAsync(id);
	}

	private async void OnAddPersonClicked(object? sender, EventArgs e) => await Flows.AddElderAsync();

	private async void OnSignOutClicked(object? sender, EventArgs e)
	{
		var confirmed = await DisplayAlertAsync(
			SettingsViewModel.SignOutConfirmTitle, SettingsViewModel.SignOutConfirmMessage, "Çıkış yap", "Vazgeç");
		if (confirmed) ((SettingsViewModel)BindingContext).SignOutCommand.Execute(null);
	}

#if DEBUG
	private Task OnServerClicked() => ServerPrompt.ShowAsync(this, _settings);
#endif
}

using Human360.Mobile.Core.ViewModels;
#if DEBUG
using Human360.Mobile.Core.Api;
using Human360.Mobile.Services;
#endif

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

	private async void OnSignOutClicked(object? sender, EventArgs e)
	{
		var confirmed = await DisplayAlertAsync(
			SettingsViewModel.SignOutConfirmTitle, SettingsViewModel.SignOutConfirmMessage, "Çıkış yap", "Vazgeç");
		if (confirmed) ((SettingsViewModel)BindingContext).SignOutCommand.Execute(null);
	}

#if DEBUG
	private async Task OnServerClicked()
	{
		var input = await DisplayPromptAsync(
			title: "Sunucu",
			message: "API adresi (ör. http://192.168.1.20:5080/)",
			accept: "Kaydet",
			cancel: "Vazgeç",
			placeholder: ApiOptions.EmulatorBaseUrl,
			initialValue: _settings.BaseAddress.AbsoluteUri,
			keyboard: Keyboard.Url);
		if (input is null) return;

		if (!_settings.TryChange(input, out var error))
		{
			await DisplayAlertAsync("Sunucu", error ?? "Adres geçersiz.", "Tamam");
		}
	}
#endif
}

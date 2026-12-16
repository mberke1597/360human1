using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Pages;

public partial class AccountSignInPage : ContentPage
{
	private readonly IDispatcherTimer _timer;
	private readonly IServiceProvider _services;

	public AccountSignInPage(AccountSignInViewModel viewModel, IServiceProvider services)
	{
		InitializeComponent();
		_services = services;
		BindingContext = viewModel;
		_timer = Dispatcher.CreateTimer();
		_timer.Interval = TimeSpan.FromSeconds(1);
		_timer.Tick += (_, _) => ViewModel.Tick();
		EmailEntry.Completed += (_, _) => ViewModel.SendCodeCommand.Execute(null);
		NoticeButton.Clicked += async (_, _) => await Navigation.PushAsync(_services.GetRequiredService<AccountNoticePage>());
		viewModel.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(AccountSignInViewModel.Step)) Heading.SetSemanticFocus();
		};
#if !DEBUG && !HUMAN360_EMAIL_SIGNIN
		// E-mail sign-in needs a verified sender domain (SES); until then Release shows Google only.
		EmailSection.IsVisible = false;
#endif
	}

	private AccountSignInViewModel ViewModel => (AccountSignInViewModel)BindingContext;

	protected override void OnAppearing()
	{
		base.OnAppearing();
		_timer.Start();
	}

	protected override void OnDisappearing()
	{
		_timer.Stop();
		base.OnDisappearing();
	}

	protected override bool OnBackButtonPressed()
	{
		if (!ViewModel.IsCodeStep) return base.OnBackButtonPressed();
		ViewModel.BackCommand.Execute(null);
		return true;
	}
}

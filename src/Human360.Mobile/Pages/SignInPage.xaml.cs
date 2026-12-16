using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Pages;

public partial class SignInPage : ContentPage
{
	private readonly IDispatcherTimer _timer;

	public SignInPage(SignInViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = viewModel;
		_timer = Dispatcher.CreateTimer();
		_timer.Interval = TimeSpan.FromSeconds(1);
		_timer.Tick += (_, _) => ViewModel.Tick();
		PhoneEntry.Completed += (_, _) => ViewModel.SendCodeCommand.Execute(null);
		viewModel.PropertyChanged += (_, e) =>
		{
			// Move the screen reader to the new heading when the step changes.
			if (e.PropertyName == nameof(SignInViewModel.Step)) Heading.SetSemanticFocus();
		};
	}

	private SignInViewModel ViewModel => (SignInViewModel)BindingContext;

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

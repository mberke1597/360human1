using System.ComponentModel;
using Human360.Mobile.Core.Session;
using Human360.Mobile.Pages;

namespace Human360.Mobile;

public partial class App : Application
{
	private readonly IServiceProvider _services;
	private readonly SessionService _session;
	private Window? _window;
	private int? _showing;

	public App(IServiceProvider services, SessionService session)
	{
		InitializeComponent();
		_services = services;
		_session = session;

		// Light theme only for now. Brand tokens are in Resources/Styles/Colors.xaml.
		UserAppTheme = AppTheme.Light;
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		// Signed out until the stored session (if any) has been checked: a plain loading page first.
		_window = new Window(new ContentPage
		{
			BackgroundColor = Colors.White,
			Content = new ActivityIndicator { IsRunning = true, Color = Color.FromArgb("#E0694B"), VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center },
		});
		// Android creates a new window when the activity is recreated (back out, then open again): the new window
		// starts on the loading page, so forget what the old one showed or ShowForState would never replace it.
		_showing = null;
		_session.PropertyChanged -= OnSessionPropertyChanged;
		_session.PropertyChanged += OnSessionPropertyChanged;
		_ = RestoreAsync();
		return _window;
	}

	private async Task RestoreAsync()
	{
		try
		{
			await _session.RestoreAsync();
		}
		catch (Exception)
		{
			// An unexpected failure must not leave the loading page: fall through to the sign-in screen.
		}
		ShowForState();
	}

	/// <summary>Shows the tabs while signed in and the sign-in screens otherwise. Session changes arrive on the UI thread.</summary>
	private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName is nameof(SessionService.IsSignedIn) or nameof(SessionService.NeedsProfile)) ShowForState();
	}

	private void ShowForState()
	{
		if (_window is null) return;
		// 0 sign-in, 1 profile ("Sizi tanıyalım"), 2 tabs.
		var state = !_session.IsSignedIn ? 0 : _session.NeedsProfile ? 1 : 2;
		if (_showing == state) return;
		_showing = state;
		_window.Page = state switch
		{
			0 => new NavigationPage(_services.GetRequiredService<AccountSignInPage>()) { BarBackgroundColor = Colors.White },
			1 => _services.GetRequiredService<ProfilePage>(),
			_ => new AppShell(),
		};
	}
}

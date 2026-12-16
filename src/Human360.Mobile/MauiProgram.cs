using CommunityToolkit.Mvvm.Messaging;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Auth;
using Human360.Mobile.Core.Session;
using Human360.Mobile.Core.ViewModels;
using Human360.Mobile.Pages;
using Human360.Mobile.Services;
using Microsoft.Extensions.Logging;

namespace Human360.Mobile;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("Figtree-Regular.ttf", "FigtreeRegular");
				fonts.AddFont("Figtree-Medium.ttf", "FigtreeMedium");
				fonts.AddFont("Figtree-SemiBold.ttf", "FigtreeSemiBold");
				fonts.AddFont("Figtree-Bold.ttf", "FigtreeBold");
			});

		builder.Services.AddSingleton(TimeProvider.System);
		builder.Services.AddSingleton<ServerSettings>();

		// Tokens live in SecureStorage only (pentest M9). The API client follows the address chosen with "Sunucu"
		// and signs requests with the stored access token (see ServerAwareHumanApi and BearerTokenHandler).
		builder.Services.AddSingleton<ITokenStore, SecureTokenStore>();
		builder.Services.AddSingleton<IHumanApi>(sp => new ServerAwareHumanApi(
			sp.GetRequiredService<ServerSettings>(),
			sp.GetRequiredService<ITokenStore>(),
			// A 401 that cannot be refreshed: sign out on this device. Resolved late, SessionService needs the API.
			() => sp.GetRequiredService<SessionService>().EndSessionAsync()));

		// One messenger and one session for the whole app (D40). The app starts signed out; App restores a stored
		// session or shows the sign-in screens, and SessionService holds the selected elder.
		builder.Services.AddSingleton<IMessenger>(_ => new WeakReferenceMessenger());
		builder.Services.AddSingleton(sp =>
		{
			var session = new SessionService(
				sp.GetRequiredService<IMessenger>(),
				selectedElderId: null,
				// Reset may be called from any thread (a 401 handler): view models react on the UI thread.
				dispatcher: action =>
				{
					if (MainThread.IsMainThread) action();
					else MainThread.BeginInvokeOnMainThread(action);
				},
				api: sp.GetRequiredService<IHumanApi>(),
				store: sp.GetRequiredService<ITokenStore>());
			// Tokens belong to one server: a new address means signing in again.
			sp.GetRequiredService<ServerSettings>().Changed += (_, _) => _ = session.EndSessionAsync();
			return session;
		});

		// The list of people and the selected one (P3); the choice is remembered in the secure session store.
		builder.Services.AddSingleton(sp => new ElderDirectory(
			sp.GetRequiredService<IHumanApi>(), sp.GetRequiredService<SessionService>(), sp.GetRequiredService<IMessenger>(), sp.GetRequiredService<ITokenStore>()));

		// View models and pages are transient: Shell creates one page per tab, and the page gets its own view model.
		// Nothing outlives a page, and shared state lives in SessionService.
		builder.Services.AddTransient<AddMeasurementViewModel>();
		builder.Services.AddTransient(sp => new HistoryViewModel(
			sp.GetRequiredService<IHumanApi>(),
			sp.GetRequiredService<TimeProvider>(),
			sp.GetRequiredService<SessionService>(),
			sp.GetRequiredService<IMessenger>(),
#if DEBUG
			loadDatabaseLabel: true));
#else
			loadDatabaseLabel: false)); // no GET /api/health in Release: the badge is a developer aid
#endif

		builder.Services.AddTransient<TodayViewModel>();
		builder.Services.AddTransient<PeopleViewModel>();
		builder.Services.AddTransient<PersonDetailViewModel>();
		builder.Services.AddTransient<ConsentFlowViewModel>();
		builder.Services.AddSingleton<IGoogleSignIn, GoogleSignIn>();
		builder.Services.AddTransient<AccountSignInViewModel>();
		builder.Services.AddTransient<ProfileViewModel>();
		builder.Services.AddTransient(sp => new SettingsViewModel(async name =>
		{
			await using var stream = await FileSystem.OpenAppPackageFileAsync(name);
			using var reader = new StreamReader(stream);
			return await reader.ReadToEndAsync();
		}, sp.GetRequiredService<SessionService>(), sp.GetRequiredService<PeopleViewModel>()));

		builder.Services.AddTransient<TodayPage>();
		builder.Services.AddTransient<SettingsPage>();
		builder.Services.AddTransient<AccountSignInPage>();
		builder.Services.AddTransient<ProfilePage>();
		builder.Services.AddTransient<AccountNoticePage>();
		builder.Services.AddTransient<AddMeasurementPage>();
		builder.Services.AddTransient<HistoryPage>();
		builder.Services.AddTransient<ConsentFlowPage>();
		builder.Services.AddTransient<PersonDetailPage>();

#if DEBUG
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}
}

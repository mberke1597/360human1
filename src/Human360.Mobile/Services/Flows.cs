using Human360.Mobile.Core.Session;
using Human360.Mobile.Core.ViewModels;
using Human360.Mobile.Pages;

namespace Human360.Mobile.Services;

/// <summary>Opens the add-elder / consent flow and the person detail page on top of the tabs.</summary>
public static class Flows
{
	private static IServiceProvider Services => IPlatformApplication.Current!.Services;

	/// <summary>Kişi ekle, then the consent steps. Returns true when a consent was recorded.</summary>
	public static Task<bool> AddElderAsync() => RunAsync(vm => vm.StartNewElder());

	/// <summary>The consent steps for an existing elder (409 route, Ayarlar). Returns true when a consent was recorded.</summary>
	public static Task<bool> GiveConsentAsync(int elderId, string fallbackName)
	{
		var name = Services.GetRequiredService<ElderDirectory>().Elders.FirstOrDefault(e => e.Id == elderId)?.DisplayName;
		return RunAsync(vm => vm.StartConsent(elderId, name ?? fallbackName));
	}

	public static async Task OpenPersonAsync(int elderId)
	{
		var page = Services.GetRequiredService<PersonDetailPage>();
		await page.OpenAsync(elderId);
		await Shell.Current.Navigation.PushAsync(page);
	}

	private static async Task<bool> RunAsync(Action<ConsentFlowViewModel> start)
	{
		var page = Services.GetRequiredService<ConsentFlowPage>();
		var vm = page.ViewModel;
		start(vm);
		var done = new TaskCompletionSource<ConsentFlowExit>();
		vm.Exited += async (_, exit) =>
		{
			try
			{
				if (Shell.Current.Navigation.NavigationStack.LastOrDefault() == page) await Shell.Current.Navigation.PopAsync();
			}
			catch (Exception)
			{
				// Already gone (system back): nothing to pop.
			}
			done.TrySetResult(exit);
		};
		page.Closed += (_, _) => done.TrySetResult(ConsentFlowExit.Closed);
		await Shell.Current.Navigation.PushAsync(page);
		var result = await done.Task;
		if (result == ConsentFlowExit.AddFirstReading) await Shell.Current.GoToAsync("//add");
		return vm.ConsentRecorded;
	}
}

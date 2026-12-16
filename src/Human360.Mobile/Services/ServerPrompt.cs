#if DEBUG
using Human360.Mobile.Core.Api;

namespace Human360.Mobile.Services;

/// <summary>Debug builds only: the "Sunucu" prompt shared by Giriş and Ayarlar. Validation lives in <see cref="ServerAddressPolicy"/>.</summary>
internal static class ServerPrompt
{
	public static async Task ShowAsync(Page page, ServerSettings settings)
	{
		var input = await page.DisplayPromptAsync(
			title: "Sunucu",
			message: "API adresi (ör. http://192.168.1.20:5080/)",
			accept: "Kaydet",
			cancel: "Vazgeç",
			placeholder: ApiOptions.EmulatorBaseUrl,
			initialValue: settings.BaseAddress.AbsoluteUri,
			keyboard: Keyboard.Url);
		if (input is null) return;

		// A saved change raises ServerSettings.Changed, which ends the session (same as before).
		if (!settings.TryChange(input, out var error))
		{
			await page.DisplayAlertAsync("Sunucu", error ?? "Adres geçersiz.", "Tamam");
		}
	}
}
#endif

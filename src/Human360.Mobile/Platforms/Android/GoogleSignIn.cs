using Android.OS;
using AndroidX.Credentials;
using Human360.Mobile.Core.Auth;
using Java.Util.Concurrent;
using Xamarin.GoogleAndroid.Libraries.Identity.GoogleId;

namespace Human360.Mobile.Services;

/// <summary>Sign in with Google through Credential Manager (D73). Only the ID token and the display name leave this class.</summary>
public sealed class GoogleSignIn : IGoogleSignIn
{
	public Task<GoogleSignInResult> GetIdTokenAsync(CancellationToken ct)
	{
		var activity = Platform.CurrentActivity;
		if (activity is null) return Task.FromResult(new GoogleSignInResult(GoogleSignInOutcome.Failed));

		var tcs = new TaskCompletionSource<GoogleSignInResult>(TaskCreationOptions.RunContinuationsAsynchronously);
		try
		{
			var option = new GetGoogleIdOption.Builder()
				.SetFilterByAuthorizedAccounts(false)
				.SetAutoSelectEnabled(false)
				.SetServerClientId(BuildConfig.GoogleServerClientId)
				.Build();
			var request = new GetCredentialRequest.Builder().AddCredentialOption(option).Build();
			var manager = CredentialManager.Create(activity);
			var signal = new CancellationSignal();
			ct.Register(() => signal.Cancel());
			manager.GetCredentialAsync(activity, request, signal, Executors.NewSingleThreadExecutor()!, new Callback(tcs));
		}
		catch (Exception)
		{
			tcs.TrySetResult(new GoogleSignInResult(GoogleSignInOutcome.Failed));
		}
		return tcs.Task;
	}

	private sealed class Callback(TaskCompletionSource<GoogleSignInResult> tcs) : Java.Lang.Object, ICredentialManagerCallback
	{
		public void OnResult(Java.Lang.Object? result)
		{
			try
			{
				var credential = (result as GetCredentialResponse)?.Credential;
				if (credential is CustomCredential custom && custom.Type == GoogleIdTokenCredential.TypeGoogleIdTokenCredential)
				{
					var google = GoogleIdTokenCredential.CreateFrom(custom.Data);
					tcs.TrySetResult(new GoogleSignInResult(GoogleSignInOutcome.Success, google.IdToken, google.DisplayName));
					return;
				}
			}
			catch (Exception)
			{
				// falls through to Failed
			}
			tcs.TrySetResult(new GoogleSignInResult(GoogleSignInOutcome.Failed));
		}

		public void OnError(Java.Lang.Object? error)
		{
			var name = error?.Class?.Name ?? string.Empty;
			var outcome = name.EndsWith("GetCredentialCancellationException", StringComparison.Ordinal) ? GoogleSignInOutcome.Cancelled
				: name.EndsWith("NoCredentialException", StringComparison.Ordinal) ? GoogleSignInOutcome.NoAccount
				: GoogleSignInOutcome.Failed;
			tcs.TrySetResult(new GoogleSignInResult(outcome));
		}
	}
}

using Android.App;
using Android.Runtime;

namespace Human360.Mobile;

// Cleartext HTTP is allowed in Debug only, for the local API (emulator 10.0.2.2 and the LAN profile).
// Release must use HTTPS once real data exists (ADR-001, Phase 2.8).
#if DEBUG
[Application(UsesCleartextTraffic = true)]
#else
[Application]
#endif
public class MainApplication : MauiApplication
{
	public MainApplication(IntPtr handle, JniHandleOwnership ownership)
		: base(handle, ownership)
	{
	}

	protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}

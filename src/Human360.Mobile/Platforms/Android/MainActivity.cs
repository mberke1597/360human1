using Android.App;
using Android.Content.PM;
using Android.OS;

namespace Human360.Mobile;

// FontScale, Locale and the keyboard flags are handled here, so a font-size change in the system settings does not
// recreate the activity (which leaked the old page and its event handlers).
[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
}

using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.OS;
using Android.Views;
using AndroidX.Activity;
using AndroidX.Core.View;
using Microsoft.Identity.Client;

namespace SnapDoc.Platforms.Android
{
    [Activity(Theme = "@style/Maui.SplashTheme",
              MainLauncher = true,
              LaunchMode = LaunchMode.SingleTop,
              ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density,
              WindowSoftInputMode = SoftInput.AdjustResize)]
    public class MainActivity : MauiAppCompatActivity
    {
        protected override void OnCreate(Bundle? savedInstanceState)
        {
            // Edge-to-Edge für alle Android-Versionen (ab API 35 ohnehin erzwungen).
            // Muss vor base.OnCreate aufgerufen werden.
            EdgeToEdge.Enable(this);

            base.OnCreate(savedInstanceState);

            UpdateSystemBarIcons();
        }

        public override void OnConfigurationChanged(Configuration newConfig)
        {
            base.OnConfigurationChanged(newConfig);
            UpdateSystemBarIcons();
        }

        /// <summary>
        /// Statusleiste: immer helle Symbole (farbige Shell-Topbar).
        /// Navigationsleiste: dunkle Symbole im Light Theme, helle im Dark Theme.
        /// </summary>
        private void UpdateSystemBarIcons()
        {
            var window = Window;
            var decorView = window?.DecorView;
            if (window is null || decorView is null)
                return;

            bool isDark = (Resources?.Configuration?.UiMode & UiMode.NightMask) == UiMode.NightYes;

            var controller = WindowCompat.GetInsetsController(window, decorView);
            if (controller is null)
                return;

            controller.AppearanceLightStatusBars = false;
            controller.AppearanceLightNavigationBars = !isDark;
        }

        protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
        {
            base.OnActivityResult(requestCode, resultCode, data);
            AuthenticationContinuationHelper.SetAuthenticationContinuationEventArgs(requestCode, resultCode, data);
        }
    }
}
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

            ScheduleSystemBarUpdate();
        }

        public override void OnConfigurationChanged(Configuration newConfig)
        {
            base.OnConfigurationChanged(newConfig);
            ScheduleSystemBarUpdate();
        }

        /// <summary>
        /// Führt das Update nach dem nächsten Layout-Durchlauf aus,
        /// damit MAUI die Einstellungen nicht wieder überschreibt.
        /// </summary>
        private void ScheduleSystemBarUpdate()
        {
            this.Window?.DecorView?.Post(UpdateSystemBars);
        }

        /// <summary>
        /// Statusleiste: Farbe kommt aus colorPrimary (colors.xml, values / values-night).
        /// Fensterhintergrund: PageBackgroundLight/Dark aus Colors.xaml.
        /// Farbe der Navigationstasten: AppShell (Helper.UpdateNavigationBarIcons).
        /// </summary>
        private void UpdateSystemBars()
        {
            var window = this.Window;
            var decorView = window?.DecorView;
            if (window is null || decorView is null)
                return;

            bool isDark = (this.Resources?.Configuration?.UiMode & UiMode.NightMask) == UiMode.NightYes;

            // Fensterhintergrund = Seitenhintergrund, sichtbar hinter der Navigationsleiste
            if (GetResourceColor(isDark ? "PageBackgroundDark" : "PageBackgroundLight") is { } pageColor)
                decorView.SetBackgroundColor(pageColor);

            // Kein grauer Kontrast-Balken hinter der 3-Tasten-Navigation
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
                window.NavigationBarContrastEnforced = false;

            var controller = WindowCompat.GetInsetsController(window, decorView);
            if (controller is null)
                return;

            controller.AppearanceLightStatusBars = false;       // Topbar ist immer dunkel
        }

        private static global::Android.Graphics.Color? GetResourceColor(string key)
        {
            if (Microsoft.Maui.Controls.Application.Current?.Resources.TryGetValue(key, out var value) == true &&
                value is Microsoft.Maui.Graphics.Color color)
            {
                return Microsoft.Maui.Platform.ColorExtensions.ToPlatform(color);
            }

            return null;
        }

        protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
        {
            base.OnActivityResult(requestCode, resultCode, data);
            AuthenticationContinuationHelper.SetAuthenticationContinuationEventArgs(requestCode, resultCode, data);
        }
    }
}

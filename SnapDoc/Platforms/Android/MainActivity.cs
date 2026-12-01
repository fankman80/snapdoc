using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.Graphics.Drawables;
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

        public override void OnAttachedToWindow()
        {
            base.OnAttachedToWindow();
            ScheduleSystemBarUpdate();
        }

        /// <summary>
        /// Wartet bis zum nächsten Layout-Durchlauf, damit die Insets
        /// (Höhe der Statusleiste) korrekt verfügbar sind.
        /// </summary>
        private void ScheduleSystemBarUpdate()
        {
            this.Window?.DecorView?.Post(UpdateSystemBars);
        }

        /// <summary>
        /// Statusleiste: Farbe der Shell-Topbar (TitleColorLight/Dark).
        /// Gestenbereich: Seitenhintergrund (PageBackgroundLight/Dark).
        /// Alle Werte kommen ausschliesslich aus Colors.xaml.
        /// </summary>
        private void UpdateSystemBars()
        {
            var window = this.Window;
            var decorView = window?.DecorView;
            if (window is null || decorView is null)
                return;

            bool isDark = (this.Resources?.Configuration?.UiMode & UiMode.NightMask) == UiMode.NightYes;

            var pageColor = GetResourceColor(isDark ? "PageBackgroundDark" : "PageBackgroundLight");
            var topBarColor = GetResourceColor(isDark ? "TitleColorDark" : "TitleColorLight");

            int statusBarHeight = ViewCompat.GetRootWindowInsets(decorView)
                ?.GetInsets(WindowInsetsCompat.Type.StatusBars())
                ?.Top ?? 0;

            if (pageColor is { } page)
            {
                if (topBarColor is { } top && statusBarHeight > 0 && OperatingSystem.IsAndroidVersionAtLeast(23))
                {
                    var layer = new LayerDrawable([new ColorDrawable(page), new ColorDrawable(top)]);
                    layer.SetLayerGravity(1, GravityFlags.Top | GravityFlags.FillHorizontal);
                    layer.SetLayerHeight(1, statusBarHeight);
                    decorView.Background = layer;
                }
                else
                {
                    decorView.SetBackgroundColor(page);
                }
            }

            // Kein grauer Kontrast-Balken hinter der 3-Tasten-Navigation
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
                window.NavigationBarContrastEnforced = false;

            var controller = WindowCompat.GetInsetsController(window, decorView);
            if (controller is null)
                return;

            controller.AppearanceLightStatusBars = false;
            controller.AppearanceLightNavigationBars = !isDark;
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
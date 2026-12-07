#nullable disable
using CommunityToolkit.Maui.Extensions;
using CommunityToolkit.Maui.Alerts;
using SnapDoc.Models;
using SnapDoc.Resources.Languages;
using SnapDoc.Services;
using SnapDoc.Services.Cloud;
using SnapDoc.Views;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Input;

namespace SnapDoc.ViewModels;

public enum PinGeoUpdate { Applied, NotBetter, Abort }

/// <summary>
/// Standorterfassung bei Bedarf: kein Dauer-Tracking.
/// Beim Setzen eines Pins wird ein Sofortwert geliefert (falls frisch vorhanden)
/// und anschliessend eine kurze Messphase gestartet, die den Pin nachführt,
/// bis die Zielgenauigkeit erreicht oder das Zeitfenster abgelaufen ist.
/// </summary>
public partial class GeolocationViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    public static GeolocationViewModel Instance { get; } = new();

    private sealed class Refinement(Func<Location, bool> onImproved, double bestAccuracy, DateTime untilUtc)
    {
        public Func<Location, bool> OnImproved { get; } = onImproved;
        public double BestAccuracy { get; set; } = bestAccuracy;
        public DateTime UntilUtc { get; } = untilUtc;
    }

    private readonly Lock _sync = new();
    private readonly List<Refinement> _refinements = [];
    private bool _burstRunning;
    private string _gpsButtonIcon;
    private Location _lastKnownLocation;

    public GeolocationViewModel()
    {
        ToggleGPSCommand = new Command(async () =>
        {
            try { await OnToggleGPSAsync(); }
            catch (Exception ex) { Debug.WriteLine($"GPS-Umschaltung fehlgeschlagen: {ex.Message}"); }
        });
        SettingsService.Instance.PropertyChanged += Settings_PropertyChanged;
        UpdateGPSButtonIcon();
    }

    // ----------------------------------------------------------------------
    // Schalter: Standort bei Pins erfassen ja/nein
    // ----------------------------------------------------------------------
    public bool IsGpsActive
    {
        get => SettingsService.Instance.IsGpsActive;
        set
        {
            if (SettingsService.Instance.IsGpsActive == value)
                return;

            SettingsService.Instance.IsGpsActive = value;
            OnPropertyChanged();
            UpdateGPSButtonIcon();

            SettingsService.Instance.SaveSettings();
            if (!value)
                StopRefinements();
        }
    }

    public string GPSButtonIcon
    {
        get => _gpsButtonIcon;
        set => SetProperty(ref _gpsButtonIcon, value);
    }

    /// <summary>Letzte während einer Messphase empfangene Position.</summary>
    public Location LastKnownLocation
    {
        get => _lastKnownLocation;
        private set => SetProperty(ref _lastKnownLocation, value);
    }

    public ICommand ToggleGPSCommand { get; }

    public async Task OnToggleGPSAsync()
    {
        if (IsGpsActive)
        {
            IsGpsActive = false;
            return;
        }

        if (!await EnsurePermissionAsync())
        {
            await Shell.Current.CurrentPage.ShowPopupAsync(new PopupAlert(AppResources.standort_berechtigung_fehlt, AppResources.gps_deaktiviert), Settings.PopupOptions);
            return;
        }

        if (!await IsSystemGpsEnabledAsync())
        {
            var popup = new PopupDualResponse(AppResources.gps_system_einschalten_aufforderung, AppResources.gps_deaktiviert, AppResources.einstellungen_oeffnen, AppResources.abbrechen);
            var result = await Shell.Current.CurrentPage.ShowPopupAsync<DualPopupResult>(popup, Settings.PopupOptions);
            if (result?.Result is DualPopupResult.Ok)
                OpenLocationSettings();

            return;
        }
        IsGpsActive = true;
    }

    private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsService.IsGpsActive))
        {
            OnPropertyChanged(nameof(IsGpsActive));
            UpdateGPSButtonIcon();
        }
    }

    private void UpdateGPSButtonIcon() =>
        GPSButtonIcon = IsGpsActive ? Settings.GPSButtonOnIcon : Settings.GPSButtonOffIcon;

    // ----------------------------------------------------------------------
    // Voraussetzungen
    // ----------------------------------------------------------------------
    private static async Task<bool> EnsurePermissionAsync()
    {
        var status = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
        if (status == PermissionStatus.Granted) return true;
        status = await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
        return status == PermissionStatus.Granted;
    }

    public async Task<bool> EnsureReadyAsync()
    {
        if (!IsGpsActive)
            return false;

        try
        {
            if (!await EnsurePermissionAsync())
            {
#if WINDOWS
                // Windows unterscheidet nicht zwischen "Ortung aus" und "App nicht berechtigt"
                await HandleSystemGpsDisabledAsync();
#endif
                return false;
            }

            if (!await IsSystemGpsEnabledAsync())
            {
                await HandleSystemGpsDisabledAsync();
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Standort nicht bereit: {ex.Message}");
            return false;
        }
    }

    private static void OpenLocationSettings()
    {
#if ANDROID
        var intent = new Android.Content.Intent(Android.Provider.Settings.ActionLocationSourceSettings);
        intent.AddFlags(Android.Content.ActivityFlags.NewTask);
        Android.App.Application.Context.StartActivity(intent);
#elif IOS
    AppInfo.Current.ShowSettingsUI();
#elif WINDOWS
    _ = global::Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:privacy-location"));
#endif
    }

    public static async Task<bool> IsSystemGpsEnabledAsync()
    {
#if ANDROID
        try
        {
            var locationManager = (Android.Locations.LocationManager)
                Android.App.Application.Context.GetSystemService(Android.Content.Context.LocationService);
            return locationManager.IsProviderEnabled(Android.Locations.LocationManager.GpsProvider)
                || locationManager.IsProviderEnabled(Android.Locations.LocationManager.NetworkProvider);
        }
        catch
        {
            return false;
        }
#elif IOS
        return CoreLocation.CLLocationManager.LocationServicesEnabled;
#elif WINDOWS
        var access = await global::Windows.Devices.Geolocation.Geolocator.RequestAccessAsync();
        return access == global::Windows.Devices.Geolocation.GeolocationAccessStatus.Allowed;
#else
        await Task.CompletedTask;
        return true;
#endif
    }

    public async Task HandleSystemGpsDisabledAsync()
    {
        if (!IsGpsActive)
            return;

        IsGpsActive = false; // stoppt auch laufende Nachführungen

        try
        {
            await MainThread.InvokeOnMainThreadAsync(() =>
                Snackbar.Make(
                    AppResources.gps_system_einschalten_aufforderung,
                    action: OpenLocationSettings,
                    actionButtonText: AppResources.einstellungen_oeffnen,
                    duration: TimeSpan.FromSeconds(6))
                .Show());
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"GPS-Hinweis konnte nicht angezeigt werden: {ex.Message}");
        }
    }

    // ----------------------------------------------------------------------
    // Öffentliche API
    // ----------------------------------------------------------------------

    /// <summary>Sofortwert ohne Warten: frische, ausreichend genaue Position oder null.</summary>
    public async Task<Location> GetQuickLocationAsync()
    {
        var maxAge = TimeSpan.FromSeconds(SettingsService.Instance.GpsMaxCacheAge);

        if (IsUsable(LastKnownLocation, maxAge))
            return LastKnownLocation;

        try
        {
            var os = await Geolocation.Default.GetLastKnownLocationAsync();
            if (IsUsable(os, maxAge))
                return os;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"GetLastKnownLocation: {ex.Message}");
        }
        return null;
    }

    /// <summary>Wartet auf die erste brauchbare Position (max. GpsResponseTimeOut).</summary>
    public async Task<Location> WaitForFixAsync(CancellationToken ct = default)
    {
#if WINDOWS
        try
        {
            var request = new GeolocationRequest(
                GeolocationAccuracy.Medium,
                TimeSpan.FromSeconds(SettingsService.Instance.GpsResponseTimeOut));

            var location = await Geolocation.Default.GetLocationAsync(request, ct);

            Debug.WriteLine($"Windows-Standort: {location?.Latitude}, {location?.Longitude}, Genauigkeit: {location?.Accuracy} m");

            return IsUsable(location, TimeSpan.FromSeconds(SettingsService.Instance.GpsMaxCacheAge)) ? location : null;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Windows-Standortfehler: {ex}");
            return null;
        }
#else
        var tcs = new TaskCompletionSource<Location>(TaskCreationOptions.RunContinuationsAsynchronously);

        AddRefinement(loc => { tcs.TrySetResult(loc); return false; }, double.MaxValue);

        try
        {
            var timeout = TimeSpan.FromSeconds(SettingsService.Instance.GpsResponseTimeOut);
            return await tcs.Task.WaitAsync(timeout, ct);
        }
        catch (TimeoutException) { return null; }
        catch (OperationCanceledException) { return null; }
#endif
    }

    /// <summary>
    /// Startet eine zeitlich begrenzte Nachführung.
    /// Der Callback läuft auf dem MainThread.
    /// Rückgabe false = Nachführung abbrechen.
    /// </summary>
    public void StartRefinement(Func<Location, bool> onImproved, double? currentAccuracy)
    {
        if (!IsGpsActive || onImproved == null)
            return;

        if (currentAccuracy is double acc && acc <= SettingsService.Instance.GpsTargetAccuracy)
            return;

        AddRefinement(onImproved, currentAccuracy ?? double.MaxValue);
    }

    /// <summary>
    /// Schreibt eine Position in einen Pin.
    /// force = true: immer übernehmen (z. B. "Position aus GPS setzen").
    /// Sonst nur, wenn genauer und nicht manuell gesetzt (Accuracy == 0).
    /// </summary>
    public static PinGeoUpdate ApplyToPin(string planId, string pinId, Location loc, bool force = false)
    {
        if (loc?.Accuracy is not double acc || acc <= 0)
            return PinGeoUpdate.NotBetter;

        if (!SyncOps.TryGetLivePlan(planId, out var plan) || !SyncOps.TryGetLivePin(plan, pinId, out var pin))
            return PinGeoUpdate.Abort;

        var current = pin.GeoLocation;
        if (!force && current?.WGS84 != null)
        {
            if (current.IsManual) return PinGeoUpdate.Abort;
            if (current.Accuracy <= acc) return PinGeoUpdate.NotBetter;
        }

        var geo = new GeoLocData(loc);
        pin.GeoLocation = geo;   // löst via SyncModel.OnPropertyChanged bereits Touch() aus

        _ = CompleteAndSaveAsync(geo);
        return PinGeoUpdate.Applied;
    }

    private static async Task CompleteAndSaveAsync(GeoLocData geo)
    {
        try
        {
            await geo.UpdateCH1903Async();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Geo] LV95-Umrechnung fehlgeschlagen: {ex}");
        }

        SaveManager.NotifyDataChanged();
    }

    // ----------------------------------------------------------------------
    // Kurze Messphase
    // ----------------------------------------------------------------------
    private void AddRefinement(Func<Location, bool> onImproved, double bestAccuracy)
    {
        bool start;

        lock (_sync)
        {
            var until = DateTime.UtcNow.AddSeconds(SettingsService.Instance.GpsRefineWindow);
            _refinements.Add(new Refinement(onImproved, bestAccuracy, until));

            start = !_burstRunning;
            _burstRunning = true;
        }

        if (start)
        {
            MainThread.BeginInvokeOnMainThread(async () =>
            {
#if WINDOWS
                await RunWindowsBurstAsync();
#else
                await RunBurstAsync();
#endif
            });
        }
    }

    private void StopRefinements()
    {
        lock (_sync) _refinements.Clear(); // Messphase endet beim nächsten Tick
    }

    private async Task RunBurstAsync()
    {
        Geolocation.LocationChanged += OnLocationChanged;
        try
        {
            if (!Geolocation.IsListeningForeground)
            {
                var request = new GeolocationListeningRequest(
                    GeolocationAccuracy.Best,
                    TimeSpan.FromSeconds(SettingsService.Instance.GpsMinTimeUpdate));

                if (!await Geolocation.StartListeningForegroundAsync(request))
                {
                    lock (_sync) { _refinements.Clear(); _burstRunning = false; }
                    return;
                }
            }

            while (true)
            {
                await Task.Delay(500);
                lock (_sync)
                {
                    var now = DateTime.UtcNow;
                    _refinements.RemoveAll(r => r.UntilUtc <= now);
                    if (_refinements.Count == 0)
                    {
                        _burstRunning = false;
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"GPS-Messphase: {ex.Message}");
            lock (_sync) { _refinements.Clear(); _burstRunning = false; }
        }
        finally
        {
            Geolocation.LocationChanged -= OnLocationChanged;
            try
            {
                if (Geolocation.IsListeningForeground)
                    Geolocation.StopListeningForeground();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"GPS stoppen: {ex.Message}");
            }
        }
    }

#if WINDOWS
    private async Task RunWindowsBurstAsync()
    {
        try
        {
            while (IsGpsActive)
            {
                DateTime untilUtc;

                lock (_sync)
                {
                    var now = DateTime.UtcNow;

                    _refinements.RemoveAll(
                        r => r.UntilUtc <= now);

                    if (_refinements.Count == 0)
                        break;

                    untilUtc = _refinements.Max(
                        r => r.UntilUtc);
                }

                var remaining = untilUtc - DateTime.UtcNow;

                if (remaining <= TimeSpan.Zero)
                    break;

                try
                {
                    var timeout = TimeSpan.FromSeconds(SettingsService.Instance.GpsResponseTimeOut);

                    if (timeout <= TimeSpan.Zero)
                        break;

                    if (timeout > remaining)
                        timeout = remaining;

                    using var cts = new CancellationTokenSource(timeout);
                    var request = new GeolocationRequest(GeolocationAccuracy.Best, timeout);
                    var location = await Geolocation.Default.GetLocationAsync(request, cts.Token);

                    if (location != null)
                        ProcessLocation(location);
                }
                catch (OperationCanceledException)
                {
                    // Zeitlimit der einzelnen Messung erreicht.
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Windows-GPS-Nachführung: {ex}");
                }

                lock (_sync)
                {
                    if (_refinements.Count == 0)
                        break;
                }

                // Kurze Pause zwischen den Messungen.
                await Task.Delay(1000);
            }
        }
        finally
        {
            bool restart;

            lock (_sync)
            {
                var now = DateTime.UtcNow;
                _refinements.RemoveAll(r => r.UntilUtc <= now);
                _burstRunning = false;
                restart = IsGpsActive && _refinements.Count > 0;

                if (restart)
                    _burstRunning = true;
            }

            if (restart)
                MainThread.BeginInvokeOnMainThread(async () => await RunWindowsBurstAsync());
        }
    }
#endif

    private void OnLocationChanged(object sender, GeolocationLocationChangedEventArgs e)
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(() => OnLocationChanged(sender, e));
            return;
        }
        ProcessLocation(e.Location);
    }

    private void ProcessLocation(Location loc)
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread( () => ProcessLocation(loc));
            return;
        }

        if (loc?.Accuracy is not double acc || !double.IsFinite(acc) || acc <= 0) return;

        LastKnownLocation = loc;

        if (acc > SettingsService.Instance.GpsMaxAcceptAccuracy)
            return;

        double target = SettingsService.Instance.GpsTargetAccuracy;

        List<Refinement> due;

        lock (_sync)
        {
            var now = DateTime.UtcNow;
            _refinements.RemoveAll(r => r.UntilUtc <= now);
            due = [.. _refinements.Where(r => acc < r.BestAccuracy)];
        }

        foreach (var r in due)
        {
            bool keep;

            try
            {
                keep = r.OnImproved(loc);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Pin-Nachführung: {ex.Message}");
                keep = false;
            }

            lock (_sync)
            {
                if (!_refinements.Contains(r))
                    continue;

                r.BestAccuracy = acc;

                if (!keep || acc <= target)
                    _refinements.Remove(r);
            }
        }
    }

    private static bool IsUsable(Location l, TimeSpan maxAge) =>
        l?.Accuracy is double acc
        && double.IsFinite(acc)
        && acc > 0
        && acc <= SettingsService.Instance.GpsMaxAcceptAccuracy
        && DateTimeOffset.UtcNow - l.Timestamp <= maxAge;
}
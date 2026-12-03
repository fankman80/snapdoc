#nullable disable
using BruTile.Predefined;
using BruTile.Web;
using CommunityToolkit.Maui;
using CommunityToolkit.Maui.Alerts;
using CommunityToolkit.Maui.Extensions;
using CommunityToolkit.Maui.Storage;
using CommunityToolkit.Mvvm.Messaging;
using Mapsui;
using Mapsui.Extensions;
using Mapsui.Layers;
using Mapsui.Nts;
using Mapsui.Nts.Extensions;
using Mapsui.Projections;
using Mapsui.Styles;
using Mapsui.Tiling.Layers;
using Mapsui.UI.Maui;
using Mapsui.Widgets.BoxWidgets;
using Mapsui.Widgets.ScaleBar;
using SkiaSharp;
using SnapDoc.Messages;
using SnapDoc.Models;
using SnapDoc.Resources.Languages;
using SnapDoc.Services;
using SnapDoc.Services.Cloud;
using SnapDoc.ViewModels;
using System.Diagnostics;
using System.Globalization;
using Color = Mapsui.Styles.Color;
using Font = Mapsui.Styles.Font;
using Map = Mapsui.Map;
using Point = NetTopologySuite.Geometries.Point;
using Size = Microsoft.Maui.Graphics.Size;

namespace SnapDoc.Views;

public partial class MapView : IQueryAttributable
{
    private const string OsmUserAgent = "SnapDoc (+m.fankhauser@gmx.net)";
    private const string OsmTileUrl = "https://tile.openstreetmap.org/{z}/{x}/{y}.png";
    private string planId;
    private string pinId = string.Empty;
    private readonly GeolocationViewModel geoViewModel = GeolocationViewModel.Instance;
    private readonly List<GeometryFeature> _features = [];
    private readonly Map map = new();
    private bool _mapInitialized = false;
    private bool _isDraggingPin;
    private GeometryFeature _draggedPin;
    private Mapsui.Styles.Image pinImage;
    private readonly TextBoxWidget _instructionWidget;
    private readonly Microsoft.Maui.Graphics.Color hexColor = (Microsoft.Maui.Graphics.Color)Application.Current.Resources["Primary"];
    private readonly MemoryLayer _measureLayer = new() { Name = "MeasureLayer" };
    private readonly List<GeometryFeature> _measureFeatures = [];
    private readonly List<MPoint> _measurePoints = [];
    private int _draggedMeasurePointIndex = -1;
    private bool _isPolygonClosed = false;
    private readonly Color _widgetColor;
    private double? _previousAngle = null;
    private bool _isAnimating = false;

    private PinItem pin;
    public PinItem Pin
    {
        get => pin;
        set
        {
            if (pin != value)
            {
                pin = value;
                OnPropertyChanged(nameof(Pin));
            }
        }
    }

    public MapView() : this(string.Empty)
    {
    }

    public MapView(string _planId = "")
    {
        InitializeComponent();

        planId = _planId;

        _widgetColor = new Color((int)(hexColor.Red * 255), (int)(hexColor.Green * 255), (int)(hexColor.Blue * 255));

        _instructionWidget = CreateInstructionTextBox(AppResources.tippen_und_ziehen_messvorgang);
        _instructionWidget.Enabled = false; // initial unsichtbar
        _instructionWidget.BackColor = new Color(0, 0, 0, 180);

        _measureLayer.Features = _measureFeatures;
        _measureLayer.Style = null;

        LayerPicker.ItemsSource = Settings.SwissTopoLayers;
        LayerPicker.SelectedIndex = 1;

        map.Layers.Add(CreateSwissTopoLayer("ch.swisstopo.pixelkarte-farbe"));
        map.Layers.Add(CreatePinLayer());
        map.Layers.Add(_measureLayer);

        map.Widgets.Clear();
        map.Widgets.Add(new ScaleBarWidget(map) { MaxWidth = 180, Margin = new MRect(8), TextAlignment = Mapsui.Widgets.Alignment.Center, Font = new Font { FontFamily = "sans serif", Size = 14 }, HorizontalAlignment = Mapsui.Widgets.HorizontalAlignment.Left, VerticalAlignment = Mapsui.Widgets.VerticalAlignment.Bottom });
        map.Widgets.Add(_instructionWidget);

        MapControl.Map = map;

        map.Tapped += OnMapTapped;
        map.PointerPressed += OnPressed;
        map.PointerMoved += OnMoved;
        map.PointerReleased += OnReleased;
        map.Navigator.ViewportChanged += Navigator_ViewportChanged;

        WeakReferenceMessenger.Default.Register<PinDeletedMessage>(this, (r, m) =>
        {
            var pinIdToDelete = m.Value;

            MainThread.BeginInvokeOnMainThread(() =>
            {
                var pinLayer = map?.Layers
                    .OfType<MemoryLayer>()
                    .FirstOrDefault(l => l.Name == "Pins");

                if (pinLayer != null)
                {
                    var featureToRemove = _features
                        .FirstOrDefault(f => f["PinId"]?.ToString() == pinIdToDelete);

                    if (featureToRemove != null)
                    {
                        _features.Remove(featureToRemove);
                        pinLayer.Features = (IFeature[])[.. _features];
                        pinLayer.DataHasChanged();
                        MapControl.RefreshGraphics();
                    }
                }
            });
        });
    }

    protected async override void OnAppearing()
    {
        base.OnAppearing();

        var appShell = Shell.Current as AppShell;
        appShell?.HighlightCurrentPlan(planId);

        if (!_mapInitialized)
        {
            _mapInitialized = true;
            LoadPins();
            await UpdateUiFromQueryAsync();
        }
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        string newPinId = string.Empty;

        if (query.TryGetValue("pinZoom", out var pinIdObj))
            newPinId = pinIdObj as string ?? string.Empty;

        if (query.TryGetValue("planId", out var planIdObj))
        {
            planId = planIdObj as string ?? string.Empty;
            Title = ProjectItem.Current?.AllPlanItems.FirstOrDefault(i => i.PlanId == planId)!.Title;
        }

        if (newPinId != pinId)
        {
            pinId = newPinId;
            _ = UpdateUiFromQueryAsync();
        }
    }

    private void AddPin(Map map, Point pos, string planId, string pinId)
    {
        var (x, y) = SphericalMercator.FromLonLat(pos.X, pos.Y);
        double scale = (double)SettingsService.Instance.MapIconSize / 100.0;

        var newFeature = new GeometryFeature
        {
            Geometry = new Point(x, y),
            ["PinId"] = pinId,
            ["PlanId"] = planId,
            Styles = { new ImageStyle { Image = pinImage, SymbolScale = scale, RelativeOffset = new RelativeOffset(0, 0.5) } }
        };

        _features.Add(newFeature);

        var layer = map.Layers.OfType<MemoryLayer>().FirstOrDefault(l => l.Name == "Pins");
        if (layer != null)
        {
            layer.Features = (IFeature[])[.. _features];
            layer.DataHasChanged();
            MapControl.RefreshGraphics();
        }
    }

    private MemoryLayer CreatePinLayer()
    {
        return new MemoryLayer
        {
            Name = "Pins",
            Features = _features,
            Style = null
        };
    }

    private async void LoadPins()
    {
        _features.Clear();

        var pinLayer = map.Layers.OfType<MemoryLayer>().FirstOrDefault(l => l.Name == "Pins");
        pinLayer?.Features = [];

        string uri = SettingsService.Instance.MapIcons[SettingsService.Instance.MapIcon];

        if (uri == "themeColorPin")
            uri = new Uri(Helper.LoadSvgWithColor("customcolor.svg", "#999999", hexColor.ToRgbaHex())).AbsoluteUri;
        else
        {
            await MauiResourceLoader.CopyAppPackageFileAsync(Settings.CacheDirectory, uri);
            uri = new Uri(Path.Combine(Settings.CacheDirectory, uri)).AbsoluteUri;
        }

        pinImage = new Mapsui.Styles.Image { Source = uri };

        var plansToSearch = string.IsNullOrEmpty(planId)
            ? SyncOps.LivePlans(GlobalJson.Data)
            : SyncOps.LivePlans(GlobalJson.Data).Where(p => p.Key == planId);

        foreach (var planEntry in plansToSearch)
        {
            var currentPlanId = planEntry.Key;

            foreach (var pinEntry in SyncOps.LivePins(planEntry.Value))
            {
                var p = pinEntry.Value;

                if (p.GeoLocation?.WGS84 != null)
                {
                    var loc = p.GeoLocation.WGS84;
                    AddPin(map, new Point(loc.Longitude, loc.Latitude), currentPlanId, pinEntry.Key);
                }
            }
        }

        MapControl.RefreshGraphics();
    }

    private async Task UpdateUiFromQueryAsync()
    {
        try
        {
            SetPosBtn.IsVisible = false;
            double targetLon = 8.226692;
            double targetLat = 46.80121;
            int targetZoom = 8;
            bool useGps = false;

            if (!string.IsNullOrEmpty(planId) && !string.IsNullOrEmpty(pinId))
            {
                if (SyncOps.TryGetLivePlan(planId, out var plan) &&
                    SyncOps.TryGetLivePin(plan, pinId, out var pinData))
                {
                    Pin = new PinItem(pinData);
                    SetPosBtn.IsVisible = true;

                    if (pinData.GeoLocation?.WGS84 != null)
                    {
                        targetLon = pinData.GeoLocation.WGS84.Longitude;
                        targetLat = pinData.GeoLocation.WGS84.Latitude;
                        targetZoom = 18;
                    }
                    else
                        useGps = true;
                }
            }
            else
                useGps = true;

            if (useGps && await geoViewModel.EnsureReadyAsync())
            {
                var location = await geoViewModel.GetQuickLocationAsync();
                if (location != null)
                {
                    targetLon = location.Longitude;
                    targetLat = location.Latitude;
                    targetZoom = 18;
                }
                else
                    _ = CenterOnFirstFixAsync(); // nicht blockieren
            }

            CenterMap(targetLon, targetLat, targetZoom);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Fehler bei UpdateUi: {ex.Message}");
        }
    }

    private async void SetPosClicked(object sender, EventArgs e)
    {
        if (!SettingsService.Instance.IsGpsActive)
        {
            await ShowGpsDisabledMessageAsync();
            return;
        }

        try
        {
            if (!await geoViewModel.EnsureReadyAsync()) return;

            var location = await GetLocationOrWaitAsync();
            if (location == null)
            {
                _ = Snackbar.Make(AppResources.fehler_standortabfrage).Show();
                return;
            }

            string pinPlanId = planId;
            string pinKey = pinId;

            if (GeolocationViewModel.ApplyToPin(pinPlanId, pinKey, location, force: true) != PinGeoUpdate.Applied)
                return;

            MovePinFeature(pinPlanId, pinKey, location);
            CenterMap(location.Longitude, location.Latitude, 18);

            geoViewModel.StartRefinement(l => OnPinLocationImproved(pinPlanId, pinKey, l), location.Accuracy);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Fehler bei SetPos: {ex.Message}");
        }
    }

    private async void SetPinClicked(object sender, EventArgs e)
    {
        if (!SettingsService.Instance.IsGpsActive)
        {
            await ShowGpsDisabledMessageAsync();
            return;
        }

        try
        {
            if (!await geoViewModel.EnsureReadyAsync()) return;

            var location = await GetLocationOrWaitAsync();
            if (location == null)
            {
                _ = Snackbar.Make(AppResources.fehler_standortabfrage).Show();
                return;
            }

            var newPinId = SyncClock.NewId();
            string pinPlanId = planId;
            var geo = new GeoLocData(location);

            // CH1903-Umrechnung durchführen
            try { await geo.UpdateCH1903Async(); }
            catch (Exception ex) { Debug.WriteLine($"LV95-Umrechnung fehlgeschlagen: {ex.Message}"); }

            Models.Pin newPinData = new()
            {
                Pos = new Microsoft.Maui.Graphics.Point(0, 0),
                Anchor = new Microsoft.Maui.Graphics.Point(0, 0),
                Size = new Microsoft.Maui.Graphics.Size(0, 0),
                IsLockPosition = false,
                IsLockRotate = true,
                IsLockAutoScale = true,
                IsCustomPin = false,
                IsCustomIcon = false,
                IsWebMapPin = true,
                PinName = "",
                PinDesc = "",
                PriorityKey = string.Empty,
                PinLocation = "",
                CreatedBy = SettingsService.Instance.CurrentUserName,
                PinIcon = SettingsService.Instance.DefaultPinIcon,
                Fotos = [],
                OnPlanId = pinPlanId,
                SelfId = newPinId,
                DateTime = DateTime.Now,
                PinColor = SKColors.Red,
                PinScale = 1,
                PinRotation = 0,
                GeoLocation = geo,
                IsAllowExport = true,
            };

            if (!GlobalJson.Data.Plans.TryGetValue(pinPlanId, out Plan plan)) return;

            plan.Pins ??= [];
            newPinData.Touch();
            plan.Pins[newPinId] = newPinData;
            plan.PinCount = SyncOps.LivePinCount(plan);
            SaveManager.NotifyDataChanged();

            AddPin(map, new Point(location.Longitude, location.Latitude), pinPlanId, newPinId);
            CenterMap(location.Longitude, location.Latitude, 18);

            geoViewModel.StartRefinement(l => OnPinLocationImproved(pinPlanId, newPinId, l), location.Accuracy);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Fehler bei SetPin: {ex.Message}");
        }
    }

    private void OnRulerClicked(object sender, EventArgs e)
    {
        bool isActivating = RulerButton.Text != AppResources.abbrechen;

        _measurePoints.Clear();
        _draggedMeasurePointIndex = -1;
        _isPolygonClosed = false;

        _instructionWidget.Enabled = isActivating;
        RulerButton.Text = isActivating ? AppResources.abbrechen : AppResources.vermessung;

        if (!isActivating)
        {
            _measureFeatures.Clear();
            _measureLayer.FeaturesWereModified();
            _instructionWidget.Text = AppResources.tippen_und_ziehen_messvorgang;
        }

        MapControl.RefreshGraphics();
    }

    private static async Task ShowGpsDisabledMessageAsync()
    {
        _ = Snackbar.Make(AppResources.standortdienste_aktivieren_aufforderung).Show();
    }

    private async void KmlExportClicked(object sender, EventArgs e)
    {
        var project = ProjectItem.Current;
        string outputPath = Path.Combine(project.ProjectDirectory, SettingsService.Instance.ProjectPath + ".kml");

        List<(double Latitude, double Longitude, string Name, DateTime Time, string Desc)> coordinates = [];

        foreach (var plan in SyncOps.LivePlans(GlobalJson.Data))
        {
            foreach (var pinEntry in SyncOps.LivePins(plan.Value))
            {
                var pin = pinEntry.Value;

                if (pin.GeoLocation?.WGS84 != null)
                {
                    coordinates.Add((pin.GeoLocation.WGS84.Latitude,
                                     pin.GeoLocation.WGS84.Longitude,
                                     pin.PinName,
                                     pin.DateTime,
                                     pin.PinDesc));
                }
            }
        }

        KmlGenerator.GenerateKml(outputPath, coordinates);

        var saveStream = File.Open(outputPath, FileMode.Open);
        var fileSaveResult = await FileSaver.Default.SaveAsync(SettingsService.Instance.ProjectPath + ".kml", saveStream);

        if (fileSaveResult.IsSuccessful)
            await this.DisplaySnackbar(AppResources.kml_gespeichert, actionButtonText: AppResources.ok);
        else
            await this.DisplaySnackbar(AppResources.kml_nicht_gespeichert, actionButtonText: AppResources.ok);

        saveStream.Close();

        if (File.Exists(outputPath))
            File.Delete(outputPath);
    }

    private async void OnMapTapped(object sender, MapEventArgs e)
    {
        if (map == null) return;

        // Nur Pins-Layer abfragen
        var pinLayer = map.Layers.FirstOrDefault(l => l.Name == "Pins");
        if (pinLayer == null) return;

        var mapInfo = e.GetMapInfo((ILayer[])[pinLayer]);
        if (mapInfo?.Feature is not GeometryFeature feature) return;

        var pinId = feature["PinId"].ToString();
        var planId = feature["PlanId"].ToString();

        var popup = new PopupPinView(planId, pinId);
        PopupOptions popupOptions = new()
        {
            CanBeDismissedByTappingOutsideOfPopup = true,
            Shape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(8), StrokeThickness = 0 }
        };
        var result = await this.ShowPopupAsync<string>(popup, popupOptions);

        if (result.Result == "edit")
            LoadPins();
        else if (result.Result == "export")
            await ExportPinMapImageAsync(planId, pinId, feature.Geometry.Centroid);
    }

    private async Task ExportPinMapImageAsync(string planId, string pinId, NetTopologySuite.Geometries.Geometry center)
    {
        var imageSize = new Size(2000, 2000);
        byte[] imageBytes;

        try
        {
            await BusyService.ShowAsync(AppResources.kartenausschnitt_wird_erstellt);
            imageBytes = await ExportMapAsImageAsync(imageSize, center);
        }
        finally
        {
            await BusyService.HideAsync();
        }

        if (imageBytes == null || imageBytes.Length == 0)
        {
            await this.DisplaySnackbar(AppResources.kartenausschnitt_fehler, actionButtonText: AppResources.ok);
            return;
        }

        // Vorschau anzeigen – Antippen ausserhalb / Abbrechen => false
        var previewPopup = new PopupMapPreview(imageBytes);
        var previewResult = await this.ShowPopupAsync<bool>(previewPopup, Settings.PopupOptions);
        if (previewResult?.Result != true) return;

        await SaveMapImageAsync(planId, pinId, imageBytes, imageSize);
    }

    private static async Task SaveMapImageAsync(string planId, string pinId, byte[] imageBytes, Size imageSize)
    {
        string filename = $"MAP_IMG_{SyncClock.NewId()}.jpg";
        var project = ProjectItem.Current;
        string folderPath = Path.Combine(project.ProjectDirectory, project.ImageFolder);
        string thumbFolderPath = Path.Combine(project.ProjectDirectory, project.ThumbnailFolder);
        string filepath = Path.Combine(folderPath, filename);
        string thumbPath = Path.Combine(thumbFolderPath, filename);

        // Bestehendes MAP_IMG ersetzen
        var currentPin = GlobalJson.Data.Plans[planId].Pins[pinId];
        var mapImage = SyncOps.LiveFotos(currentPin)
            .Select(kv => kv.Value)
            .FirstOrDefault(f => f.File.Contains("MAP_IMG_", StringComparison.OrdinalIgnoreCase));

        if (mapImage != null)
        {
            try { File.Delete(Path.Combine(folderPath, mapImage.File)); } catch { }
            try { File.Delete(Path.Combine(thumbFolderPath, mapImage.File)); } catch { }
            SaveManager.QueueCloudDelete($"{project.ImageFolder}/{mapImage.File}");
            SaveManager.QueueCloudDelete($"{project.ThumbnailFolder}/{mapImage.File}");
            // Tombstone statt Remove
            SyncOps.DeleteFoto(planId, pinId, Path.GetFileName(mapImage.File));
        }

        await File.WriteAllBytesAsync(filepath, imageBytes);
        await Thumbnail.Generate(filepath, thumbPath);

        Foto newImageData = new()
        {
            AllowExport = true,
            File = filename,
            DateTime = DateTime.Now,
            ImageSize = imageSize
        };
        newImageData.Touch();
        currentPin.Fotos[filename] = newImageData;
        currentPin.Touch();

        // JSON + beide Bilddateien für den Cloud-Sync registrieren
        SaveManager.NotifyDataChanged(
        [
            (filepath, project.ImageFolder), (thumbPath, project.ThumbnailFolder)
        ]);
    }

    private void OnPressed(object sender, MapEventArgs e)
    {
        var worldPos = map.Navigator.Viewport.ScreenToWorld(new Mapsui.Manipulations.ScreenPosition(e.ScreenPosition.X, e.ScreenPosition.Y));

        if (RulerButton.Text == AppResources.abbrechen)
        {
            double tolerance = map.Navigator.Viewport.Resolution * 15;
            int hitIndex = _measurePoints.FindIndex(p => p.Distance(worldPos) < tolerance);

            if (hitIndex == 0 && _measurePoints.Count >= 3)
            {
                _isPolygonClosed = true;
                _draggedMeasurePointIndex = 0; // Erlaubt das Verschieben des "Schlusspunkts"
            }
            else if (hitIndex != -1)
            {
                _draggedMeasurePointIndex = hitIndex;
            }
            else if (!_isPolygonClosed) // Nur neue Punkte hinzufügen, wenn noch nicht geschlossen
            {
                _measurePoints.Add(worldPos);
                _draggedMeasurePointIndex = _measurePoints.Count - 1;
            }

            map.Navigator.PanLock = true;
            UpdateMeasureLayer();
            return;
        }

        var pinLayer = map.Layers.FirstOrDefault(l => l.Name == "Pins");
        if (pinLayer == null) return;

        var mapInfo = e.GetMapInfo((ILayer[])[pinLayer]);

        if (mapInfo?.Feature is GeometryFeature feature && feature["PinId"] != null)
        {
            _draggedPin = feature;
            _isDraggingPin = true;
            map.Navigator.PanLock = true; // verhindert Verschieben
        }
    }

    private void OnMoved(object sender, MapEventArgs e)
    {
        var worldPos = map.Navigator.Viewport.ScreenToWorld(
            new Mapsui.Manipulations.ScreenPosition(e.ScreenPosition.X, e.ScreenPosition.Y));

        if (RulerButton.Text == AppResources.abbrechen && _draggedMeasurePointIndex != -1)
        {
            _measurePoints[_draggedMeasurePointIndex] = worldPos;
            UpdateMeasureLayer();
            return;
        }

        if (_isDraggingPin && _draggedPin != null)
        {
            _draggedPin.Geometry = new Point(worldPos.X, worldPos.Y);
            MapControl.RefreshGraphics();
            return;
        }
    }

    private async void OnReleased(object sender, MapEventArgs e)
    {
        map.Navigator.PanLock = false;

        if (_isDraggingPin && _draggedPin != null)
        {
            try
            {
                var planKey = _draggedPin["PlanId"]?.ToString();
                var pinKey = _draggedPin["PinId"]?.ToString();

                if (planKey != null && pinKey != null && _draggedPin.Geometry is Point point)
                {
                    var (lon, lat) = SphericalMercator.ToLonLat(point.X, point.Y);
                    await UpdateAndSavePinLocationAsync(planKey, pinKey, lon, lat);

                    var pinLayer = map.Layers.OfType<MemoryLayer>().FirstOrDefault(l => l.Name == "Pins");
                    pinLayer?.FeaturesWereModified();
                    pinLayer?.DataHasChanged();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Fehler beim Speichern: {ex.Message}");
            }
        }

        _draggedMeasurePointIndex = -1;
        CleanupDragging();
        MapControl.RefreshGraphics();
    }

    private void CleanupDragging()
    {
        _isDraggingPin = false;
        _draggedPin = null;
        map.Navigator.PanLock = false;
    }

    private void UpdateMeasureLayer()
    {
        _measureFeatures.Clear();
        if (_measurePoints.Count < 1) return;

        var coordinates = _measurePoints.Select(p => new NetTopologySuite.Geometries.Coordinate(p.X, p.Y)).ToList();

        foreach (var p in _measurePoints)
        {
            _measureFeatures.Add(new GeometryFeature(new Point(p.X, p.Y))
            {
                Styles = { new SymbolStyle { SymbolScale = 0.5,
                                             Fill = new Mapsui.Styles.Brush(Color.White),
                                             Outline = new Pen(Color.Black, 1) } }
            });
        }

        string measurementResult = "";

        if (_isPolygonClosed && _measurePoints.Count >= 3)
        {
            var (lon, lat) = SphericalMercator.ToLonLat(_measurePoints[0].X, _measurePoints[0].Y);
            double cosLat = Math.Cos(lat * Math.PI / 180.0);

            var ringCoords = new List<NetTopologySuite.Geometries.Coordinate>(coordinates) { coordinates[0] };
            var polygon = new NetTopologySuite.Geometries.Polygon(new NetTopologySuite.Geometries.LinearRing([.. ringCoords]));

            var polygonFeature = new GeometryFeature(polygon);
            polygonFeature.Styles.Add(new VectorStyle
            {
                Fill = new Mapsui.Styles.Brush(new Color(_widgetColor.R, _widgetColor.G, _widgetColor.B, 128)),
                Line = new Pen(Color.Black, 1)
            });

            _measureFeatures.Add(polygonFeature);

            double realArea = polygon.Area * (cosLat * cosLat);

            measurementResult = realArea >= 1000000
                ? $"{(realArea / 1000000.0).ToString("0.##", new CultureInfo("de-CH"))} km²"
                : $"{realArea.ToString("N1", new CultureInfo("de-CH"))} m²";
        }
        else if (_measurePoints.Count > 1)
        {
            var lineFeature = new GeometryFeature(new NetTopologySuite.Geometries.LineString([.. coordinates]));
            lineFeature.Styles.Add(new VectorStyle
            {
                Line = new Pen { Color = _widgetColor, Width = 2 }
            });

            _measureFeatures.Add(lineFeature);

            double totalRealDistanceInMeters = 0;

            for (int i = 1; i < _measurePoints.Count; i++)
            {
                var (lon1, lat1) = SphericalMercator.ToLonLat(_measurePoints[i - 1].X, _measurePoints[i - 1].Y);
                var (lon2, lat2) = SphericalMercator.ToLonLat(_measurePoints[i].X, _measurePoints[i].Y);

                totalRealDistanceInMeters += Location.CalculateDistance(
                    lat1, lon1, lat2, lon2, DistanceUnits.Kilometers) * 1000;
            }

            measurementResult = totalRealDistanceInMeters >= 1000
                ? $"{(totalRealDistanceInMeters / 1000.0).ToString("0.##", new CultureInfo("de-CH"))} km"
                : $"{totalRealDistanceInMeters.ToString("N1", new CultureInfo("de-CH"))} m";
        }

        string prefix = _isPolygonClosed ? $"{AppResources.flaeche}" : $"{AppResources.distanz}";
        _instructionWidget.Text = $"{prefix}: {measurementResult}";

        _measureLayer.FeaturesWereModified();
        MapControl.RefreshGraphics();
    }

    private static TextBoxWidget CreateInstructionTextBox(string text) => new()
    {
        Text = text,
        TextSize = 13,
        VerticalAlignment = Mapsui.Widgets.VerticalAlignment.Top,
        HorizontalAlignment = Mapsui.Widgets.HorizontalAlignment.Center,
        Margin = new MRect(50),
        Padding = new MRect(8),
        CornerRadius = 4,
        BackColor = new Color(108, 117, 125, 128),
        TextColor = Color.White,
    };

    private static TileLayer CreateSwissTopoLayer(string layerName)
    {
        string version = "1.0.0";
        string style = "default";
        string time = "current"; // Stand der Karte
        string projection = "3857"; // Web Mercator für MAUI/OSM Kompatibilität
        string format = "jpeg";

        var swisstopoUrl = $"https://wmts.geo.admin.ch/{version}/{layerName}/{style}/{time}/{projection}/{{z}}/{{x}}/{{y}}.{format}";

        var tileSource = new HttpTileSource(
            new GlobalSphericalMercator(0, 18),
            swisstopoUrl,
            name: layerName
        );

        return new TileLayer(tileSource)
        {
            Name = "SwissTopo",
            Enabled = true
        };
    }

    private static TileLayer CreateOpenStreetMapLayer()
    {
        var tileSource = new HttpTileSource(
            new GlobalSphericalMercator(0, 19),
            OsmTileUrl,
            name: "OpenStreetMap",
            attribution: new BruTile.Attribution(
                "© OpenStreetMap contributors",
                "https://www.openstreetmap.org/copyright"),
            configureHttpRequestMessage: r => r.Headers.TryAddWithoutValidation("User-Agent", OsmUserAgent)
        );

        return new TileLayer(tileSource)
        {
            Name = "OpenStreetMap",
            Enabled = true
        };
    }

    public async Task<byte[]> ExportMapAsImageAsync(Size targetSize, NetTopologySuite.Geometries.Geometry targetCenter)
    {
        var center = new MPoint(targetCenter.Centroid.X, targetCenter.Centroid.Y);

        var exportViewport = new Viewport(
            center.X,
            center.Y,
            0.2, // Zoomstufe für den Export (je kleiner, desto näher dran)
            0, // Rotation 0 für Nord oben
            targetSize.Width,
            targetSize.Height
        );

        var tempMap = new Map();

        foreach (var layer in map.Layers)
        {
            tempMap.Layers.Add(layer);
        }

        tempMap.RefreshData(exportViewport);

        int timeoutCounter = 0;
        bool stillLoading = true;

        await Task.Delay(100);

        while (stillLoading && timeoutCounter < 50)
        {
            stillLoading = tempMap.Layers.OfType<TileLayer>().Any(l => l.Busy);

            if (stillLoading)
            {
                await Task.Delay(200);
                timeoutCounter++;
            }
        }

        return await Task.Run(() =>
        {
            try
            {
                var renderer = new Mapsui.Rendering.Skia.MapRenderer();
                var renderService = new Mapsui.Rendering.RenderService();

                using var bitmapStream = renderer.RenderToBitmapStream(
                    exportViewport,
                    tempMap.Layers,
                    renderService,
                    Color.White,
                    1.0f,
                    null,
                    Mapsui.Rendering.RenderFormat.Jpeg,
                    90
                );

                if (bitmapStream == null) return null;

                using var ms = new MemoryStream();
                bitmapStream.Position = 0;
                bitmapStream.CopyTo(ms);

                tempMap.Layers.Clear();

                return ms.ToArray();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Export Fehler: " + ex.Message);
                tempMap.Layers.Clear();
                return null;
            }
        });
    }

    private void OnLayerChanged(object sender, EventArgs e)
    {
        var picker = (Picker)sender;

        if (picker.SelectedItem is not MapViewItem selectedItem || map == null) return;

        var functionalLayers = map.Layers
            .Where(l => l.Name == "Pins" || l.Name == "MeasureLayer")
            .ToList();

        map.Layers.Clear();

        ILayer baseLayer;

        if (!string.IsNullOrEmpty(selectedItem.Id))
        {
            if (selectedItem.Id.Contains("OpenStreetMap"))
                baseLayer = CreateOpenStreetMapLayer();
            else
                baseLayer = CreateSwissTopoLayer(selectedItem.Id);
        }
        else
        {
            baseLayer = CreateOpenStreetMapLayer();
        }

        map.Layers.Add(baseLayer);

        foreach (var layer in functionalLayers)
        {
            map.Layers.Add(layer);
        }

        map.RefreshGraphics();
    }

    private async void OnDeleteButtonClicked(object sender, EventArgs e)
    {
        var popup = new PopupDualResponse(AppResources.wollen_sie_diesen_plan_wirklich_loeschen, okText: AppResources.loeschen, alert: true);
        var result = await this.ShowPopupAsync<DualPopupResult>(popup, Settings.PopupOptions);

        if (result?.Result is not DualPopupResult.Ok) return;
        if (Shell.Current is not AppShell shell) return;

        await Shell.Current.GoToAsync("//homescreen");

        // Shell-Navigation entfernen
        var shellContent = shell.FindByName<ShellContent>(planId);
        if (shellContent?.Parent is ShellSection section)
            section.Items.Remove(shellContent);

        // Masterliste bereinigen
        var masterItem = ProjectItem.Current.AllPlanItems
            .FirstOrDefault(p => p.PlanId == planId);

        if (masterItem != null)
            ProjectItem.Current.AllPlanItems.Remove(masterItem);

        if (!SyncOps.TryGetLivePlan(planId, out var plan)) return;

        var project = ProjectItem.Current;
        string planFolder = Path.Combine(project.ProjectDirectory, project.PlanFolder);

        DeleteIfExists(Path.Combine(planFolder, plan.File));
        DeleteIfExists(Path.Combine(planFolder, "gs_" + plan.File));
        DeleteIfExists(Path.Combine(planFolder, "thumbnails", plan.File));

        SaveManager.QueueCloudDelete($"{project.PlanFolder}/{plan.File}");
        SaveManager.QueueCloudDelete($"{project.PlanFolder}/thumbnails/{plan.File}");

        SyncOps.DeletePlan(planId);
        ProjectItem.Current.ApplyFilterAndSorting();
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
    }

    private static async Task UpdateAndSavePinLocationAsync(string planId, string pinId, double lon, double lat)
    {
        if (!SyncOps.TryGetLivePlan(planId, out var plan)) return;
        if (!SyncOps.TryGetLivePin(plan, pinId, out var pin)) return;

        pin.GeoLocation ??= new GeoLocData();

        if (pin.GeoLocation.WGS84 == null ||
            Math.Abs(pin.GeoLocation.WGS84.Latitude - lat) > 0.0000001 ||
            Math.Abs(pin.GeoLocation.WGS84.Longitude - lon) > 0.0000001)
        {
            pin.GeoLocation.WGS84 = new LocationWGS84(lat, lon);
            pin.GeoLocation.Accuracy = 0;

            await pin.GeoLocation.UpdateCH1903Async();
            pin.Touch();

            // save data to file
            SaveManager.NotifyDataChanged();
        }
    }

    private void OnTitleChanged(object sender, EventArgs e)
    {
        if (sender is not Entry entry) return;

        // Titel speichern
        ProjectItem.Current?.AllPlanItems.FirstOrDefault(i => i.PlanId == planId)!.Title = Title;
        GlobalJson.Data.Plans[planId].Name = Title;

        // save data to file
        SaveManager.NotifyDataChanged();

        // Fokus entfernen
        entry.Unfocus();

#if ANDROID
        try
        {
            if (entry.Handler?.PlatformView is Android.Views.View nativeView)
            {
                var inputMethodManager = nativeView.Context?.GetSystemService(
                    Android.Content.Context.InputMethodService) as Android.Views.InputMethods.InputMethodManager;

                // Tastatur schließen
                inputMethodManager?.HideSoftInputFromWindow(nativeView.WindowToken, 0);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Android keyboard hide failed: {ex.Message}");
        }
#endif

#if IOS
        try
        {
            UIKit.UIApplication.SharedApplication.InvokeOnMainThread(() =>
            {
                if (entry.Handler?.PlatformView is UIKit.UITextField textField)
                {
                    textField.ResignFirstResponder(); // Tastatur schließen
                }
            });
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"iOS keyboard hide failed: {ex.Message}");
        }
#endif
    }

    private void Navigator_ViewportChanged(object sender, Mapsui.ViewportChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Navigator.Viewport))
        {
            var rotation = map.Navigator.Viewport.Rotation;
            NorthArrow.Rotation = rotation;
            UpdateArrowFading(rotation);
        }
    }

    private void OnResetRotationClicked(object sender, EventArgs e)
    {
        map.Navigator.RotateTo(0);
    }

    private async void UpdateArrowFading(double rotation)
    {
        bool shouldBeVisible = Math.Abs(rotation) > 0.1;

        if (_isAnimating) return;
        if (shouldBeVisible && NorthArrow.Opacity >= 1) return;
        if (!shouldBeVisible && !NorthArrow.IsVisible) return;

        _isAnimating = true;

        if (shouldBeVisible)
        {
            NorthArrow.IsVisible = true;
            await NorthArrow.FadeToAsync(1, 250, Easing.CubicIn);
        }
        else
        {
            await NorthArrow.FadeToAsync(0, 250, Easing.CubicOut);
            NorthArrow.IsVisible = false;
        }

        _isAnimating = false;
    }

    private void OnPointerPressed(object sender, MapEventArgs e)
    {
        if (IsShiftPressed())
        {
            _previousAngle = CalculateAngle(e);
            e.Handled = true; // Verhindert, dass die Karte gleichzeitig verschoben wird
        }
    }

    private void OnPointerMoved(object sender, MapEventArgs e)
    {
        if (_previousAngle != null && IsShiftPressed())
        {
            var currentAngle = CalculateAngle(e);
            var deltaAngle = currentAngle - _previousAngle.Value;

            var currentRotation = MapControl.Map.Navigator.Viewport.Rotation;
            MapControl.Map.Navigator.RotateTo(currentRotation + deltaAngle, 0);

            _previousAngle = currentAngle;
            e.Handled = true;
        }
    }

    private void OnPointerReleased(object sender, MapEventArgs e)
    {
        _previousAngle = null;
    }

    private double CalculateAngle(Mapsui.MapEventArgs e)
    {
        var position = e.ScreenPosition;

        double centerX = MapControl.Width / 2;
        double centerY = MapControl.Height / 2;

        double dx = position.X - centerX;
        double dy = position.Y - centerY;

        return Math.Atan2(dy, dx) * (180 / Math.PI);
    }

    private static bool IsShiftPressed()
    {
#if WINDOWS
    var state = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(
        Windows.System.VirtualKey.Shift);
    return state.HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
#else
        return false;
#endif
    }

    // ---------------------------------------------------------------
    // Hilfsmethoden Standort
    // ---------------------------------------------------------------
    private async Task<Location> GetLocationOrWaitAsync()
    {
        var location = await geoViewModel.GetQuickLocationAsync();
        if (location != null) return location;

        // Nur wenn kein frischer Wert existiert: bis zur ersten Position warten
        await BusyService.ShowAsync(AppResources.suche_standort);
        try { return await geoViewModel.WaitForFixAsync(); }
        finally { await BusyService.HideAsync(); }
    }

    private async Task CenterOnFirstFixAsync()
    {
        var location = await geoViewModel.WaitForFixAsync();
        if (location != null)
            CenterMap(location.Longitude, location.Latitude, 18);
    }

    private bool OnPinLocationImproved(string pinPlanId, string pinKey, Location loc)
    {
        var result = GeolocationViewModel.ApplyToPin(pinPlanId, pinKey, loc);
        if (result == PinGeoUpdate.Applied)
            MovePinFeature(pinPlanId, pinKey, loc);
        return result != PinGeoUpdate.Abort;
    }

    private void MovePinFeature(string pinPlanId, string pinKey, Location loc)
    {
        var pinLayer = map.Layers.OfType<MemoryLayer>().FirstOrDefault(l => l.Name == "Pins");
        if (pinLayer == null) return;

        var feature = _features.FirstOrDefault(f =>
            f["PinId"]?.ToString() == pinKey && f["PlanId"]?.ToString() == pinPlanId);

        if (feature == null)
        {
            AddPin(map, new Point(loc.Longitude, loc.Latitude), pinPlanId, pinKey);
            return;
        }

        // Nicht unter dem Finger wegziehen
        if (_isDraggingPin && ReferenceEquals(_draggedPin, feature)) return;

        var (x, y) = SphericalMercator.FromLonLat(loc.Longitude, loc.Latitude);
        feature.Geometry = new Point(x, y);
        pinLayer.FeaturesWereModified();
        pinLayer.DataHasChanged();
        MapControl.RefreshGraphics();
    }

    private void CenterMap(double lon, double lat, int zoom)
    {
        if (map?.Navigator == null) return;
        var center = SphericalMercator.FromLonLat(lon, lat).ToMPoint();
        map.Navigator.CenterOnAndZoomTo(center, map.Navigator.Resolutions[zoom]);
        MapControl.RefreshGraphics();
    }
}

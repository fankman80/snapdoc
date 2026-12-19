#nullable disable
using CommunityToolkit.Maui.Core;
using CommunityToolkit.Maui.Extensions;
using CommunityToolkit.Mvvm.Messaging;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SnapDoc.Controls;
using SnapDoc.DrawingTool;
using SnapDoc.Messages;
using SnapDoc.Models;
using SnapDoc.Resources.Languages;
using SnapDoc.Services;
using SnapDoc.Services.Cloud;
using SnapDoc.ViewModels;
using System.ComponentModel;

namespace SnapDoc.Views;

public partial class NewPage : IQueryAttributable, INotifyPropertyChanged
{
    private readonly string planId;
    private string pinZoom = null;
    private readonly Plan thisPlan;
    private bool isPinSet = false;
    private MapPin tappedPin = null;
    private string _pinIdToRefreshOnReturn;
    private bool isFirstLoad = true;
    private readonly GeolocationViewModel geoViewModel = GeolocationViewModel.Instance;
    private readonly System.Collections.ObjectModel.ObservableCollection<MapPin> pinList = [];
    private readonly DrawingController drawingController;
    private bool _isShowingPopup = false;
    private string planImageSource = "";
    private bool isGrayscaleMode;
    private bool isInvertColorMode;
    private bool isToolButtonsVisible = false;
    private bool isMeasureVisible = false;
    private bool isMeasureToggleVisible;
    private const float PdfPointFactor = 0.0254f / 72f;
    private bool isRulerActive;
    private MapPin _editingCustomPin;
    private readonly Dictionary<string, bool> _pendingLockChanges = [];
    private readonly record struct DrawingExportResult(SKRect PlanBounds, int PixelWidth, int PixelHeight, float PinScale);
    public string PlanImageSource { get => planImageSource; set { planImageSource = value; OnPropertyChanged(); } }
    public bool IsGrayscaleMode { get => isGrayscaleMode; set { isGrayscaleMode = value; OnPropertyChanged(); } }
    public bool IsInvertColorMode { get => isInvertColorMode; set { isInvertColorMode = value; OnPropertyChanged(); } }


    public bool IsToolButtonsVisible
    {
        get => isToolButtonsVisible;
        set
        {
            isToolButtonsVisible = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsDrawToolbarVisible));
        }
    }

    public bool IsDrawToolbarVisible => IsToolButtonsVisible && !IsRulerActive;

    public bool IsMeasureToggleVisible
    {
        get => isMeasureToggleVisible;
        set { if (isMeasureToggleVisible == value) return; isMeasureToggleVisible = value; OnPropertyChanged(); }
    }

    public bool IsMeasureVisible
    {
        get => isMeasureVisible;
        set
        {
            if (isMeasureVisible == value) return;
            isMeasureVisible = value;
            OnPropertyChanged();
            if (value && drawingController.IsActive)
                drawingController.MeasureFactor = GetCurrentMeasureFactor();
            drawingController.IsMeasureActive = value;
            PlanImage?.InvalidateSurface();
        }
    }

    public bool IsRulerActive
    {
        get => isRulerActive;
        set
        {
            if (isRulerActive == value) return;
            isRulerActive = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsDrawToolbarVisible));
        }
    }

    public NewPage(string _planId)
    {
        planId = _planId;
        thisPlan = GlobalJson.Data.Plans[planId];
        drawingController = new DrawingController(new TransformViewModel());
        drawingController.SetStyleScale(1f);
        drawingController.SetHandleBaseScale((float)Settings.DisplayDensity);

        InitializeComponent();

        // Gemeinsame Zeichen-UI
        DrawToolbar.Attach(drawingController);
        DrawToolbar.RedrawRequested += (_, _) => PlanImage.InvalidateSurface();
        DrawToolbar.DrawModeChanged += OnToolbarDrawModeChanged;

        RegisterMessenger();
    }

    protected override bool OnBackButtonPressed()
    {
        if (DrawToolbar.CloseOpenSheet()) return true;
        if (MoreMenuOverlay.IsVisible) { _ = HideMoreMenuAsync(); return true; }

        if (IsRulerActive)
        {
            OnMeasureCancel(this, EventArgs.Empty);
            return true;
        }

        if (IsToolButtonsVisible) { CancelDrawing(); return true; }
        return base.OnBackButtonPressed();
    }

    protected async override void OnAppearing()
    {
        base.OnAppearing();

        PlanImage.PinTapped += OnPinTapped;
        PlanImage.PinDoubleTapped += OnPinDoubleTapped;
        PlanImage.CanvasTapped += OnCanvasTapped;
        PlanImage.CanvasLongPressed += OnCanvasLongPressed;
        PlanImage.PinMoved += OnPinMoved;

        if (isFirstLoad)
        {
            isFirstLoad = false;
            await AddPlan();

            if (pinZoom != null)
                ZoomToPin(pinZoom);
            else
                ImageFit(null, null);
        }
        else if (pinZoom != null)
            ZoomToPin(pinZoom);

        RefreshPinThumbnailsOnReturn();

        var appShell = Shell.Current as AppShell;
        appShell?.HighlightCurrentPlan(planId);

        if (_pendingLockChanges.Count > 0)
        {
            Dispatcher.Dispatch(() =>
            {
                foreach (var (id, locked) in _pendingLockChanges)
                {
                    var p = pinList.FirstOrDefault(x => x.Id == id);
                    p?.IsLockPosition = locked;
                }
                _pendingLockChanges.Clear();
                PlanImage.InvalidateSurface();
            });
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();

        PlanImage.PinTapped -= OnPinTapped;
        PlanImage.PinDoubleTapped -= OnPinDoubleTapped;
        PlanImage.CanvasTapped -= OnCanvasTapped;
        PlanImage.CanvasLongPressed -= OnCanvasLongPressed;
        PlanImage.PinMoved -= OnPinMoved;

        if (!_isShowingPopup && !PopupTracker.IsShowing)
            Cleanup();
    }

    private void OnToolbarDrawModeChanged(object sender, DrawMode mode)
    {
        IsRulerActive = mode == DrawMode.Ruler;
        IsMeasureToggleVisible = mode is DrawMode.Rect or DrawMode.Poly;
    }

    private void RegisterMessenger()
    {
        WeakReferenceMessenger.Default.Register<PinPropertyChangedMessage>(this, (r, m) =>
        {
            var (pinId, isLockPosition) = m.Value;
            if (MainThread.IsMainThread) _pendingLockChanges[pinId] = isLockPosition;
            else MainThread.BeginInvokeOnMainThread(() => _pendingLockChanges[pinId] = isLockPosition);
        });

        WeakReferenceMessenger.Default.Register<PinDeletedMessage>(this, (r, m) =>
        {
            var pinId = m.Value;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                var pin = pinList.FirstOrDefault(p => p.Id == pinId);
                if (pin != null)
                {
                    pinList.Remove(pin);
                    PlanImage.InvalidateSurface();
                }
            });
        });

        WeakReferenceMessenger.Default.Register<PinChangedMessage>(this, (r, m) =>
        {
            var pinId = m.Value;
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                var pin = pinList.FirstOrDefault(p => p.Id == pinId);
                if (pin != null && thisPlan.Pins.TryGetValue(pinId, out var pinData))
                {
                    string pinIcon = pinData.PinIcon;
                    string resolvedPath = null;
                    var currentAnchor = pinData.Anchor;

                    if (pinData.IsCustomPin)
                    {
                        resolvedPath = Path.Combine(Settings.DataDirectory, SettingsService.Instance.ProjectPath, GlobalJson.Data.CustomPinsPath, pinIcon);

                        if (!File.Exists(resolvedPath))
                        {
                            await SaveManager.DownloadMediaOnDemandAsync(pinIcon, GlobalJson.Data.CustomPinsPath);
                            string dataFileName = Path.ChangeExtension(pinIcon, ".data");
                            await SaveManager.DownloadMediaOnDemandAsync(dataFileName, GlobalJson.Data.CustomPinsPath);
                        }
                    }
                    else if (pinData.IsCustomIcon)
                    {
                        var customIconPath = Path.Combine(Settings.DataDirectory, "customicons", pinIcon);
                        if (File.Exists(customIconPath))
                            resolvedPath = customIconPath;
                    }
                    else
                        resolvedPath = pinIcon;

                    bool iconChanged = !string.Equals(pin.IconPath, resolvedPath, StringComparison.Ordinal);
                    if (iconChanged)
                    {
                        pin.Icon = null;
                        pin.IconPath = resolvedPath;
                    }
                    pin.Anchor = currentAnchor;
                    pin.RelativeX = (float)pinData.Pos.X;
                    pin.RelativeY = (float)pinData.Pos.Y;
                    pin.IsLockAutoScale = pinData.IsLockAutoScale;
                    pin.IsLockRotate = pinData.IsLockRotate;
                    pin.IsLockPosition = pinData.IsLockPosition;
                    pin.Rotation = pinData.IsLockRotate
                        ? (float)pinData.PinRotation
                        : (float)PlanImage.CurrentRotation * -1 + (float)pinData.PinRotation;
                    pin.PinScale = (float)pinData.PinScale;

                    PlanImage.InvalidateSurface();
                }
            });
        });

        WeakReferenceMessenger.Default.Register<PinAddedMessage>(this, (r, m) =>
        {
            var (incomingPlanId, pinId) = m.Value;
            if (incomingPlanId != planId) return;

            MainThread.BeginInvokeOnMainThread(async () =>
            {
                await AddPin(pinId);
                PlanImage.InvalidateSurface();
            });
        });

        WeakReferenceMessenger.Default.Register<ResetTouchesMessage>(this, (r, m) =>
        {
            MainThread.BeginInvokeOnMainThread(() => { ResetTouchState(); });
        });

        WeakReferenceMessenger.Default.Register<PlanDetailsChangedMessage>(this, (r, m) =>
        {
            var (updatedPlanId, newName, _, measureUnit, measureFactor, isGrayscale, isInvertColor, _) = m.Value;
            if (updatedPlanId != planId) return;

            MainThread.BeginInvokeOnMainThread(() =>
            {
                Title = newName;
                IsGrayscaleMode = isGrayscale;
                IsInvertColorMode = isInvertColor;
                UpdateGrayscaleMenuText();
                drawingController.Measure.MeasureUnit = measureUnit;
                drawingController.MeasureFactor = PdfPointFactor * measureFactor;
                PlanImage.InvalidateSurface();
            });
        });
    }

    public async void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("pinZoom", out object value1))
            pinZoom = value1 as string;

        if (query.TryGetValue("pinMove", out object value2))
        {
            var pinId = value2 as string;
            pinZoom = value2 as string;

            if (!isFirstLoad)
            {
                await AddPin(pinId);
                PlanImage.InvalidateSurface();
            }
        }
        query.Clear();
    }

    private void ResetTouchState()
    {
        PlanImage?.ResetTouchState();
    }

    private async Task AddPlan()
    {
        var planImagePath = Path.Combine(Settings.DataDirectory, SettingsService.Instance.ProjectPath, GlobalJson.Data.PlanPath, thisPlan.File);

        if (!File.Exists(planImagePath))
            await SaveManager.DownloadMediaOnDemandAsync(thisPlan.File, GlobalJson.Data.PlanPath);

        PlanImageSource = planImagePath;

        IsGrayscaleMode = thisPlan.IsGrayscale;
        IsInvertColorMode = thisPlan.IsInvertColor;
        UpdateGrayscaleMenuText();

        pinList.Clear();

        foreach (var pinEntry in SyncOps.LivePins(thisPlan))
            await AddPin(pinEntry.Key);

        PlanImage.Pins = pinList;
    }

    private async Task<MapPin> AddPin(string pinId)
    {
        if (pinList.Any(p => p.Id == pinId)) return null;   // schon vorhanden
        var pin = await CreateMapPinAsync(pinId);
        if (pin != null)
        {
            pinList.Add(pin);
            thisPlan.PinCount = SyncOps.LivePinCount(thisPlan);
        }
        return pin;
    }

    private void RefreshPinThumbnailsOnReturn()
    {
        var pinId = _pinIdToRefreshOnReturn;
        _pinIdToRefreshOnReturn = null;

        if (string.IsNullOrEmpty(pinId) ||
            !SyncOps.TryGetLivePlan(planId, out var livePlan) ||
            !SyncOps.TryGetLivePin(livePlan, pinId, out var pinData))
            return;

        var mapPin = pinList.FirstOrDefault(p => p.Id == pinId);

        if (mapPin == null)
            return;

        mapPin.PhotoItems = BuildPhotoItems(pinData);

        PlanImage.InvalidateSurface();
    }

    private List<FotoItem> BuildPhotoItems(Pin pinData)
    {
        return [.. SyncOps.LiveFotos(pinData)
            .Where(kv => !string.IsNullOrWhiteSpace(kv.Value.File))
            .Select(kv => new FotoItem
            {
                ImagePath = Path.Combine(Settings.DataDirectory, SettingsService.Instance.ProjectPath, GlobalJson.Data.ThumbnailPath, kv.Value.File),
                FotoKey = kv.Key,
                OnPlanId = planId,
                OnPinId = pinData.SelfId,
                AllowExport = kv.Value.AllowExport,
                CreatedBy = kv.Value.CreatedBy ?? string.Empty,
                DateTime = kv.Value.DateTime

            }.Initialize())];
    }

    private async Task<MapPin> CreateMapPinAsync(string pinId)
    {
        if (!SyncOps.TryGetLivePin(thisPlan, pinId, out var pinData))
            return null;

        string pinIcon = pinData.PinIcon;
        string resolvedPath = null;
        var currentAnchor = pinData.Anchor;

        if (pinData.IsCustomPin)
        {
            resolvedPath = Path.Combine(
                Settings.DataDirectory,
                SettingsService.Instance.ProjectPath,
                GlobalJson.Data.CustomPinsPath,
                pinIcon);

            // 1. Icon-Datei herunterladen
            if (!File.Exists(resolvedPath))
                await SaveManager.DownloadMediaOnDemandAsync(pinIcon, GlobalJson.Data.CustomPinsPath);

            // 2. Zuordnen der .data-Datei ueber Path.ChangeExtension
            string dataFileName = Path.ChangeExtension(pinIcon, ".data");
            string dataLocalPath = Path.Combine(
                Settings.DataDirectory,
                SettingsService.Instance.ProjectPath,
                GlobalJson.Data.CustomPinsPath,
                dataFileName);

            // .data-Datei nachladen, falls sie lokal fehlt
            if (!File.Exists(dataLocalPath))
                await SaveManager.DownloadMediaOnDemandAsync(dataFileName, GlobalJson.Data.CustomPinsPath);
        }
        else if (pinData.IsCustomIcon)
        {
            var customIconPath = Path.Combine(Settings.DataDirectory, "customicons", pinIcon);
            if (File.Exists(customIconPath))
            {
                resolvedPath = customIconPath;
            }
            else
            {
                string defaultPin = SettingsService.Instance.DefaultPinIcon;
                var iconItem = Helper.IconLookup.Get(defaultPin);
                if (iconItem != null)
                {
                    resolvedPath = iconItem.FileName;
                    currentAnchor = iconItem.AnchorPoint;
                }
            }
        }
        else
        {
            resolvedPath = pinIcon;
        }

        return new MapPin
        {
            Id = pinData.SelfId,
            RelativeX = (float)pinData.Pos.X,
            RelativeY = (float)pinData.Pos.Y,
            PhotoItems = BuildPhotoItems(pinData),
            IconPath = resolvedPath,
            IsLockRotate = pinData.IsLockRotate,
            IsLockPosition = pinData.IsLockPosition,
            IsCustomPin = pinData.IsCustomPin,
            IsLockAutoScale = pinData.IsLockAutoScale,
            Rotation = pinData.IsLockRotate ? (float)pinData.PinRotation : (float)PlanImage.CurrentRotation * -1 + (float)pinData.PinRotation,
            PinScale = (float)pinData.PinScale,
            Anchor = currentAnchor
        };
    }

    private async void OnPinTapped(object sender, MapPin pin)
    {
        if (pin == null) return;
        if (!SyncOps.TryGetLivePlan(planId, out var plan) ||
            !SyncOps.TryGetLivePin(plan, pin.Id, out _)) return;
        if (isPinSet) return;

        tappedPin = pin;
        _pinIdToRefreshOnReturn = pin.Id;
        await Shell.Current.GoToAsync($"setpin?planId={planId}&pinId={pin.Id}");
    }

    private void OnPinDoubleTapped(object sender, MapPin pin)
    {
        if (pin == null) return;
        if (!SyncOps.TryGetLivePlan(planId, out var plan) ||
            !SyncOps.TryGetLivePin(plan, pin.Id, out _)) return;
        if (isPinSet) return;

        tappedPin = pin;

        PinSizeSlider.LowerValue = pin.PinScale * 100;
        PercentLabel.Text = $"{PinSizeSlider.LowerValue:0}%";

        PinRotateSlider.LowerValue = Helper.ToSliderValue(pin.Rotation);
        DegreesLabel.Text = $"{Helper.ToSliderValue(pin.Rotation):0}°";

        DrawBtn.IsVisible = false;
        SettingsService.Instance.IsPinPlaceBtnManualHide = true;
        PinEditBorder.IsVisible = true;

        LoadCustomPinBtn.IsVisible = pin.IsCustomPin;

        if (pin.IsLockRotate)
        {
            RotateModeLabel.Text = AppResources.drehung_fixiert;
            RotateModeBtn.Text = Settings.PinEditRotateModeLockIcon;
        }
        else
        {
            RotateModeLabel.Text = AppResources.automatische_drehung;
            RotateModeBtn.Text = Settings.PinEditRotateModeUnlockIcon;
        }

        if (pin.IsLockAutoScale)
        {
            SizeModeLabel.Text = AppResources.groesse_fixiert;
            SizeModeBtn.Text = Settings.PinEditSizeModeLockIcon;
        }
        else
        {
            SizeModeLabel.Text = AppResources.automatische_groessenanpassung;
            SizeModeBtn.Text = Settings.PinEditSizeModeUnlockIcon;
        }
    }

    private async void OnPinPhotoPreviewTapped(object sender, PinPhotoPreviewTappedEventArgs e)
    {
        var item = e.FotoItem;
        await Shell.Current.GoToAsync($"imageview?imgSource={item.FotoKey}&planId={e.PlanId}&pinId={e.PinId}&gotoBtn=true");
    }

    private async void OnCanvasTapped(object sender, SKPoint e)
    {
        if (SettingsService.Instance.PinPlaceMode == 1 && isPinSet)
        {
            PlanImage.PinCreationMode = PinCreationMode.SingleTap;

            Point relativePoint = PlanImage.GetRelativeFactorFromScreenPoint(e, clamp: true);
            await SetPin(relativePoint);

            PlanImage.PinCreationMode = PinCreationMode.LongPress;

            DrawBtn.IsVisible = true;
            SetPinFrame.IsVisible = false;
            isPinSet = false;
        }
    }

    private async void OnCanvasLongPressed(object sender, SKPoint e)
    {
        if (SettingsService.Instance.PinPlaceMode == 2)
        {
            Point relativePoint = PlanImage.GetRelativeFactorFromScreenPoint(e, clamp: true);
            await SetPin(relativePoint);
        }
    }

    private void OnPinMoved(object sender, MapPin movedPin)
    {
        if (movedPin == null) return;
        if (!SyncOps.TryGetLivePlan(planId, out var plan) ||
            !SyncOps.TryGetLivePin(plan, movedPin.Id, out var pin)) return;

        if (pin.IsLockPosition)
        {
            movedPin.RelativeX = (float)pin.Pos.X;
            movedPin.RelativeY = (float)pin.Pos.Y;
            movedPin.IsLockPosition = true;
            PlanImage.InvalidateSurface();
            return;
        }

        pin.Pos = new Point(movedPin.RelativeX, movedPin.RelativeY);

        if (SettingsService.Instance.IsPinAutoLock)
        {
            pin.IsLockPosition = true;
            movedPin.IsLockPosition = true;
        }

        pin.Touch();
        SaveManager.NotifyDataChanged();
    }

    private async void SetPinClicked(object sender, EventArgs e)
    {
        if (SettingsService.Instance.PinPlaceMode == 0)
        {
            Point centerFactor = PlanImage.GetPlanFactorAtControlCenter();
            await SetPin(new Point(centerFactor.X, centerFactor.Y));
        }

        if (SettingsService.Instance.PinPlaceMode == 1)
        {
            DrawBtn.IsVisible = false;
            SetPinFrame.IsVisible = true;
            isPinSet = true;
        }
    }

    private void OnPinSetCancelClicked(object sender, EventArgs e)
    {
        DrawBtn.IsVisible = true;
        SetPinFrame.IsVisible = false;
        isPinSet = false;
    }

    private async Task SetPin(Point _pos,
                        string customName = null,
                        int customPinSizeWidth = 0,
                        int customPinSizeHeight = 0,
                        SKColor? pinColor = null,
                        double customScale = 1,
                        double _rotation = 0,
                        string customDisplayName = "",
                        bool overwrite = false)
    {

        string currentDateTime = SyncClock.NewId();
        string _newPin = SettingsService.Instance.DefaultPinIcon;
        var iconItem = Helper.IconLookup.Get(_newPin);

        pinColor ??= SKColors.Red;
        Point _anchorPoint = iconItem.AnchorPoint;
        Size _size = iconItem.IconSize;
        bool _isRotationLocked = iconItem.IsRotationLocked;
        bool _isAutoScaleLocked = iconItem.IsAutoScaleLocked;
        bool _isPosLocked = false;
        bool _isCustomPin = false;
        bool _isCustomIcon = iconItem.IsCustomIcon;
        bool _isAllowExport = true;
        string _displayName = iconItem.DisplayName;
        double _scale = iconItem.IconScale;

        if (customName != null)
        {
            _anchorPoint = new Point(0.5, 0.5);
            _size = new Size(customPinSizeWidth, customPinSizeHeight);
            _isRotationLocked = true;
            _isAutoScaleLocked = true;
            _isPosLocked = true;
            _isCustomPin = true;
            _isCustomIcon = false;
            _newPin = customName;
            _displayName = customDisplayName;
            _isAllowExport = true;
            _scale = customScale;
        }

        Pin newPinData = new()
        {
            Pos = _pos,
            Anchor = _anchorPoint,
            Size = _size,
            IsLockPosition = _isPosLocked,
            IsLockRotate = _isRotationLocked,
            IsLockAutoScale = _isAutoScaleLocked,
            IsCustomPin = _isCustomPin,
            IsCustomIcon = _isCustomIcon,
            IsWebMapPin = false,
            PinName = _displayName,
            PinDesc = "",
            PriorityKey = string.Empty,
            PinLocation = "",
            CreatedBy = SettingsService.Instance.CurrentUserName,
            PinIcon = _newPin,
            Fotos = [],
            OnPlanId = planId,
            SelfId = currentDateTime,
            DateTime = DateTime.Now,
            PinColor = (SKColor)pinColor,
            PinScale = _scale,
            PinRotation = _rotation,
            GeoLocation = null, // noch nicht bekannt
            IsAllowExport = _isAllowExport,
        };

        if (!overwrite)
        {
            if (GlobalJson.Data.Plans.TryGetValue(planId, out Plan plan))
            {
                plan.Pins ??= [];
                newPinData.Touch();
                plan.Pins[currentDateTime] = newPinData;

                SaveManager.NotifyDataChanged();

                await AddPin(currentDateTime);
                thisPlan.PinCount = SyncOps.LivePinCount(plan);
                _ = UpdatePinLocationAsync(newPinData);
            }
        }
        else
        {
            var pinData = thisPlan.Pins[tappedPin.Id];
            pinData.PinIcon = _newPin;
            pinData.Size = _size;
            pinData.PinScale = _scale;
            pinData.Pos = _pos;
            pinData.PinRotation = _rotation;
            pinData.PinName = _displayName;

            pinData.Touch();

            // save data to file
            SaveManager.NotifyDataChanged();

            var pinPath = Path.Combine(Settings.DataDirectory, SettingsService.Instance.ProjectPath, GlobalJson.Data.CustomPinsPath, _newPin);
            var customPin = new MapPin
            {
                Id = pinData.SelfId,
                RelativeX = (float)pinData.Pos.X,
                RelativeY = (float)pinData.Pos.Y,
                PhotoItems = BuildPhotoItems(pinData),
                IconPath = pinPath,
                IsLockRotate = pinData.IsLockRotate,
                IsLockPosition = pinData.IsLockPosition,
                IsCustomPin = pinData.IsCustomPin,
                IsLockAutoScale = pinData.IsLockAutoScale,
                Rotation = (float)_rotation,
                PinScale = (float)_scale,
                Anchor = pinData.Anchor
            };

            pinList.Add(customPin);
            tappedPin = null;
        }
        PlanImage.InvalidateSurface();
    }

    private async Task UpdatePinLocationAsync(Pin pin)
    {
        try
        {
            if (!await geoViewModel.EnsureReadyAsync())
                return;

            string pinPlanId = planId;
            string pinId = pin.SelfId;
            var quick = await geoViewModel.GetQuickLocationAsync();

            if (quick != null)
                GeolocationViewModel.ApplyToPin(pinPlanId, pinId, quick);
            geoViewModel.StartRefinement(loc => GeolocationViewModel.ApplyToPin(pinPlanId, pinId, loc) != PinGeoUpdate.Abort, quick?.Accuracy);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Pin-Standort: {ex}");
        }
    }

    private void ZoomToPin(string pinId, double? factor = null)
    {
        double zoom = factor ?? SettingsService.Instance.DefaultPinZoom;

        PlanImage.ZoomToPin(pinId, zoom);

        pinZoom = null;
    }

    private void ImageFit(object sender, EventArgs e) => PlanImage.ImageFit();

    private async Task StartDrawing(bool setDefaultMode = true)
    {
        SettingsService.Instance.IsPinPlaceBtnManualHide = true;
        DrawBtn.IsVisible = false;

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            try
            {
                if (setDefaultMode)
                    drawingController.Reset();

                // Stil + Standardwerkzeug (Rechteck) setzt die Toolbar
                DrawToolbar.InitializeDrawing(setDefaultMode);

                drawingController.InitialRotation = 0f;
                drawingController.MeasureFactor = GetCurrentMeasureFactor();
                drawingController.Measure.MeasureTextSize = 16f;
                drawingController.Measure.MeasureUnit = thisPlan.MeasureUnit;
                drawingController.IsMeasureActive = IsMeasureVisible;
                drawingController.IsActive = true;

                PlanImage.DrawingLayer = drawingController;
                IsToolButtonsVisible = true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Fehler beim Starten des Drawings: {ex.Message}");
                DrawBtn.IsVisible = true;
                IsToolButtonsVisible = false;
            }
        });
    }

    private async void OnMeasureAdjust(object sender, EventArgs e)
    {
        drawingController.RulerDrawable.Reset();
        await DrawToolbar.CloseSheetsAsync();
        DrawToolbar.SetDrawMode(DrawMode.Ruler);
    }

    private void OnMeasureCancel(object sender, EventArgs e)
    {
        drawingController.RulerDrawable.Reset();
        DrawToolbar.SetDrawMode(DrawMode.Rect);
    }

    private void CancelDrawingClicked(object sender, EventArgs e) => CancelDrawing();

    private void CancelDrawing()
    {
        drawingController.Reset();
        Cleanup();   // stellt einen bearbeiteten Custom-Pin wieder her
    }

    private float GetCurrentMeasureFactor() => PdfPointFactor * thisPlan.MeasureFactor;

    private async void OnMeasureFactorConfirmed(object sender, EventArgs e)
    {
        if (thisPlan == null)
            return;

        // Es müssen zuerst 2 Punkte mit dem Ruler gesetzt worden sein
        if (!drawingController.RulerDrawable.HasContent || drawingController.RulerDrawable.RawLength <= 0f)
        {
            await DisplayAlertAsync(AppResources.massstab_kalibrieren, AppResources.bitte_zuerst_distanz_messen, AppResources.ok);
            return;
        }

        var nf = new System.Globalization.NumberFormatInfo
        {
            NumberDecimalSeparator = ".",
            NumberGroupSeparator = "'",
            NumberGroupSizes = [3]
        };

        string currentScale = thisPlan.MeasureFactor > 0 ? thisPlan.MeasureFactor.ToString("N2", nf) : "–";
        string measured = drawingController.RulerDrawable.LengthText;
        string unit = drawingController.Measure.MeasureUnit;

        var popup = new PopupEntry(
                    header: AppResources.effektive_laenge,
                    desc: string.Format(AppResources.aktueller_massstab_0, currentScale) + "\n" +
                          string.Format(AppResources.gemessen_0, measured) + "\n\n" +
                          string.Format(AppResources.effektive_laenge_in_0_eingeben, unit),
                    okText: AppResources.ok);

        _isShowingPopup = true;
        IPopupResult<string> result;
        try { result = await this.ShowPopupAsync<string>(popup, Settings.PopupOptions); }
        finally { _isShowingPopup = false; }
        if (result?.Result == null) return;

        // Eingabe z.B. "2.50" oder "2,50"
        string text = result.Result.Trim().Replace(',', '.');

        if (!float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float realLength) || realLength <= 0f)
        {
            await DisplayAlertAsync(AppResources.ungueltige_laenge, AppResources.bitte_gueltige_laenge_eingeben, AppResources.ok);
            return;
        }

        float rawLength = drawingController.RulerDrawable.RawLength;

        if (!TryCalculatePlanMeasureFactor(rawLength, realLength, out float newPlanMeasureFactor))
        {
            await DisplayAlertAsync(AppResources.kalibrierung_fehlgeschlagen, AppResources.kein_gueltiger_massstab, AppResources.ok);
            return;
        }

        thisPlan.MeasureFactor = newPlanMeasureFactor;
        thisPlan.Touch();
        SaveManager.NotifyDataChanged();

        drawingController.MeasureFactor = GetCurrentMeasureFactor();

        // Ruler wieder entfernen
        drawingController.RulerDrawable.Reset();

        // Wieder zum Rechteck wechseln
        DrawToolbar.SetDrawMode(DrawMode.Rect);

        PlanImage.InvalidateSurface();
    }

    private static bool TryCalculatePlanMeasureFactor(float rawPixelLength, float enteredLength, out float planMeasureFactor)
    {
        planMeasureFactor = 0f;

        if (!float.IsFinite(rawPixelLength) || rawPixelLength <= 0f ||
            !float.IsFinite(enteredLength) || enteredLength <= 0f)
            return false;

        planMeasureFactor = enteredLength / (rawPixelLength * PdfPointFactor);

        return float.IsFinite(planMeasureFactor) && planMeasureFactor > 0f;
    }

    private async void DrawingClicked(object sender, EventArgs e) => await StartDrawing();

    private async void CheckClicked(object sender, EventArgs e)
    {
        await DrawToolbar.CloseSheetsAsync();

        if (drawingController.IsEmpty())
        {
            Cleanup();
            return;
        }

        var plan = thisPlan;

        var customPinPath = Path.Combine(
            Settings.DataDirectory,
            SettingsService.Instance.ProjectPath,
            GlobalJson.Data.CustomPinsPath);

        Directory.CreateDirectory(customPinPath);

        string newBaseName = $"custompin_{DateTime.Now.Ticks}";
        string pngFileName = newBaseName + ".png";
        string dataFileName = newBaseName + ".data";
        string pngPath = Path.Combine(customPinPath, pngFileName);
        string dataPath = Path.Combine(customPinPath, dataFileName);
        bool isOverwrite = false;
        string oldPngPath = null;
        string oldDataPath = null;
        string oldFileName = null;

        if (tappedPin != null &&
            plan.Pins.TryGetValue(tappedPin.Id, out var oldPin))
        {
            isOverwrite = true;
            oldFileName = Path.GetFileName(oldPin.PinIcon);
            oldPngPath = Path.Combine(customPinPath, oldFileName);
            oldDataPath = Path.Combine(customPinPath, Path.ChangeExtension(oldFileName, ".data"));
        }

        DrawingExportResult? export = await SaveDrawingAsCroppedPngAsync(pngPath);

        if (export == null)
        {
            Cleanup();
            return;
        }

        drawingController.SaveToFile(dataPath);

        SaveManager.NotifyDataChanged([(pngPath, GlobalJson.Data.CustomPinsPath), (dataPath, GlobalJson.Data.CustomPinsPath)]);

        SKRect planBounds = export.Value.PlanBounds;
        double relativeX = planBounds.MidX / PlanImage.OriginalImageSize.Width;
        double relativeY = planBounds.MidY / PlanImage.OriginalImageSize.Height;
        Point relativePosition = new(Math.Clamp(relativeX, 0d, 1d), Math.Clamp(relativeY, 0d, 1d));
        string displayText = drawingController.CombinedDrawable?.RectDrawable?.Text ?? "";

        await SetPin(
            relativePosition,
            pngFileName,
            export.Value.PixelWidth,
            export.Value.PixelHeight,
            new SKColor(DrawToolbar.SelectedBorderColor.ToUint()),
            export.Value.PinScale,
            0,
            displayText,
            isOverwrite);

        _editingCustomPin = null;

        if (isOverwrite)
        {
            try
            {
                if (!string.IsNullOrEmpty(oldPngPath) && File.Exists(oldPngPath))
                    File.Delete(oldPngPath);

                if (!string.IsNullOrEmpty(oldDataPath) && File.Exists(oldDataPath))
                    File.Delete(oldDataPath);

                _ = SaveManager.DeleteCloudFileAsync($"{GlobalJson.Data.CustomPinsPath}/{oldFileName}");
                _ = SaveManager.DeleteCloudFileAsync($"{GlobalJson.Data.CustomPinsPath}/" + $"{Path.ChangeExtension(oldFileName, ".data")}");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Löschfehler: {ex.Message}");
            }
        }

        Cleanup();
    }

    private void Cleanup()
    {
        drawingController.IsActive = false;
        PlanImage.DrawingLayer = null;
        drawingController.DrawMode = DrawMode.None;
        drawingController.RulerDrawable.Reset();

        DrawToolbar.Reset();
        _ = DrawToolbar.CloseSheetsAsync();

        IsRulerActive = false;
        IsMeasureToggleVisible = false;
        IsToolButtonsVisible = false;
        DrawBtn.IsVisible = true;
        SettingsService.Instance.IsPinPlaceBtnManualHide = false;
        tappedPin = null;

        if (_editingCustomPin != null && !pinList.Contains(_editingCustomPin))
            pinList.Add(_editingCustomPin);
        _editingCustomPin = null;

        PlanImage.InvalidateSurface();
    }

    private async Task<DrawingExportResult?> SaveDrawingAsCroppedPngAsync(string filePath)
    {
        SKRect? bounds = drawingController.CalculatePlanBoundingBox();

        if (bounds == null || bounds.Value.Width <= 0f || bounds.Value.Height <= 0f) return null;

        float exportScale = Math.Max(0.01f, (float)PlanImage.CurrentScale);
        float pinScale = 1f / exportScale;
        const float exportPaddingPx = 4f;
        float paddingPlan = exportPaddingPx / exportScale;

        SKRect crop = bounds.Value;
        crop.Inflate(paddingPlan, paddingPlan);

        // Grösse des zu erzeugenden PNG.
        int pixelWidth = Math.Max(1, (int)MathF.Ceiling(crop.Width * exportScale));
        int pixelHeight = Math.Max(1, (int)MathF.Ceiling(crop.Height * exportScale));

        // Sicherheit gegen extrem grosse PNG-Dateien.
        const int maxExportEdge = 8192;
        int longestEdge = Math.Max(pixelWidth, pixelHeight);

        if (longestEdge > maxExportEdge)
        {
            float reduce = (float)maxExportEdge / longestEdge;
            exportScale *= reduce;
            pinScale = 1f / exportScale;
            pixelWidth = Math.Max(1, (int)MathF.Ceiling(crop.Width * exportScale));
            pixelHeight = Math.Max(1, (int)MathF.Ceiling(crop.Height * exportScale));
        }

        var info = new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);

        if (surface == null)
            return null;

        SKCanvas canvas = surface.Canvas;

        canvas.Clear(SKColors.Transparent);
        canvas.Scale(exportScale);
        canvas.Translate(-crop.Left, -crop.Top);

        // Zeichnung ohne Handles rendern.
        drawingController.RenderForExport(canvas);
        canvas.Flush();

        using SKImage image = surface.Snapshot();
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        await using var stream = File.Create(filePath);
        data.SaveTo(stream);

        return new DrawingExportResult(crop, pixelWidth, pixelHeight, pinScale);
    }

    private void OnToggleMeasureClicked(object sender, EventArgs e) => IsMeasureVisible = !IsMeasureVisible;

    private void OnFullScreenButtonClicked(object sender, EventArgs e)
    {
        PinEditBorder.IsVisible = false;
        DrawBtn.IsVisible = true;
        SettingsService.Instance.IsPinPlaceBtnManualHide = false;
        tappedPin = null;
    }

    private async void LoadCustomPinClicked(object sender, EventArgs e)
    {
        if (tappedPin == null ||
            !thisPlan.Pins.TryGetValue(tappedPin.Id, out var pinData) ||
            !pinData.IsCustomPin)
        {
            return;
        }

        var file =
            Path.GetFileNameWithoutExtension(pinData.PinIcon) + ".data";

        var filePath = Path.Combine(
            Settings.DataDirectory,
            SettingsService.Instance.ProjectPath,
            GlobalJson.Data.CustomPinsPath,
            file);

        if (!File.Exists(filePath))
            return;

        ZoomToPin(tappedPin.Id, 1 / pinData.PinScale);

        _editingCustomPin = tappedPin;

        // PNG-Pin während der Bearbeitung ausblenden.
        pinList.Remove(tappedPin);

        PinEditBorder.IsVisible = false;
        SettingsService.Instance.IsPinPlaceBtnManualHide = false;

        // Drawing-Layer auf TileImageView aktivieren.
        await StartDrawing(false);

        var targetCenter = new SKPoint(
            (float)(pinData.Pos.X * PlanImage.OriginalImageSize.Width),
            (float)(pinData.Pos.Y * PlanImage.OriginalImageSize.Height));

        drawingController.LoadFromFile(filePath, targetCenter);

        // -----------------------------------------------------
        // Style wiederherstellen
        // -----------------------------------------------------
        var style = drawingController.LoadedStyle;
        if (style != null)
        {
            var combined = drawingController.CombinedDrawable;

            var (textColor, cloudRadius, cloudIncise) = drawingController.DrawMode switch
            {
                DrawMode.Rect when combined?.RectDrawable != null =>
                    (combined.RectDrawable.TextColor, combined.RectDrawable.CloudRadius, combined.RectDrawable.CloudInciseDeg),
                DrawMode.Oval when combined?.OvalDrawable != null =>
                    (combined.OvalDrawable.TextColor, combined.OvalDrawable.CloudRadius, combined.OvalDrawable.CloudInciseDeg),
                DrawMode.Poly when combined?.PolyDrawable != null =>
                    (SKColors.Black, combined.PolyDrawable.CloudRadius, combined.PolyDrawable.CloudInciseDeg),
                _ => (SKColors.Black, DrawToolbar.CloudRadius, DrawToolbar.CloudInciseDeg)
            };

            DrawToolbar.LoadStyle(
                SKColor.Parse(style.LineColor).ToMauiColor(),
                SKColor.Parse(style.FillColor).ToMauiColor(),
                textColor.ToMauiColor(),
                (int)style.LineThickness, style.StrokeStyle,
                style.IsHatchEffect, style.HatchStrokeWidth, style.HatchStrokeSpace, style.HatchRotation,
                cloudRadius, cloudIncise);
        }

        // Werkzeug + Wolken-Zustand der geladenen Form übernehmen
        if (drawingController.DrawMode != DrawMode.None)
            DrawToolbar.SetDrawMode(drawingController.DrawMode);
            
        PlanImage.InvalidateSurface();
    }

    private void OnSizeModeClicked(object sender, EventArgs e)
    {
        if (tappedPin == null) return;

        var mapPin = pinList.FirstOrDefault(p => p.Id == tappedPin.Id);
        if (mapPin == null) return;

        if (thisPlan.Pins[tappedPin.Id].IsLockAutoScale)
        {
            thisPlan.Pins[tappedPin.Id].IsLockAutoScale = false;
            SizeModeLabel.Text = AppResources.automatische_groessenanpassung;
            SizeModeBtn.Text = Settings.PinEditSizeModeUnlockIcon;
        }
        else
        {
            thisPlan.Pins[tappedPin.Id].IsLockAutoScale = true;
            SizeModeLabel.Text = AppResources.groesse_fixiert;
            SizeModeBtn.Text = Settings.PinEditSizeModeLockIcon;
        }

        mapPin.IsLockAutoScale = thisPlan.Pins[tappedPin.Id].IsLockAutoScale;
        thisPlan.Pins[tappedPin.Id].Touch();

        // save data to file
        SaveManager.NotifyDataChanged();

        PlanImage.InvalidateSurface();
    }

    private void OnRotateModeClicked(object sender, EventArgs e)
    {
        if (tappedPin == null) return;

        var mapPin = pinList.FirstOrDefault(p => p.Id == tappedPin.Id);
        if (mapPin == null) return;

        if (thisPlan.Pins[tappedPin.Id].IsLockRotate)
        {
            thisPlan.Pins[tappedPin.Id].IsLockRotate = false;
            thisPlan.Pins[tappedPin.Id].PinRotation = 0;
            RotateModeLabel.Text = AppResources.automatische_drehung;
            RotateModeBtn.Text = Settings.PinEditRotateModeUnlockIcon;
            PinRotateSlider.LowerValue = 0;

            mapPin.IsLockRotate = false;
            mapPin.Rotation = 0;
        }
        else
        {
            thisPlan.Pins[tappedPin.Id].IsLockRotate = true;
            thisPlan.Pins[tappedPin.Id].PinRotation = Helper.NormalizeAngle360(-PlanImage.CurrentRotation);
            RotateModeLabel.Text = AppResources.drehung_fixiert;
            RotateModeBtn.Text = Settings.PinEditRotateModeLockIcon;
            PinRotateSlider.LowerValue = Helper.ToSliderValue(-PlanImage.CurrentRotation);

            mapPin.IsLockRotate = true;
            mapPin.Rotation = (float)Helper.NormalizeAngle360(-PlanImage.CurrentRotation);
        }

        thisPlan.Pins[tappedPin.Id].Touch();

        // save data to file
        SaveManager.NotifyDataChanged();

        PlanImage.InvalidateSurface();
    }

    private void OnRotateSliderValueChanged(object sender, EventArgs e)
    {
        if (tappedPin == null || !thisPlan.Pins.ContainsKey(tappedPin.Id)) return;

        var sliderValue = Math.Round(((RangeSlider)sender).LowerValue, 0);

        DegreesLabel.Text = $"{sliderValue}°";
        tappedPin.Rotation = (float)Helper.SliderToRotation(sliderValue);

        if (!tappedPin.IsLockRotate)
            tappedPin.IsLockRotate = true;

        PlanImage.InvalidateSurface();
    }

    private void OnRotateSliderDragCompleted(object sender, EventArgs e)
    {
        if (tappedPin == null || !thisPlan.Pins.TryGetValue(tappedPin.Id, out var pinData)) return;

        var rotation = Helper.SliderToRotation(Math.Round(((RangeSlider)sender).LowerValue, 0));
        if (rotation != 0)
            pinData.IsLockRotate = true;
        pinData.PinRotation = pinData.IsLockRotate ? rotation : 0;
        pinData.Touch();

        SaveManager.NotifyDataChanged();
        PinEditBorder.IsVisible = false;
        DrawBtn.IsVisible = true;
        SettingsService.Instance.IsPinPlaceBtnManualHide = false;
        tappedPin = null;
    }

    private void OnResizeSliderValueChanged(object sender, EventArgs e)
    {
        var sliderValue = Math.Round(((RangeSlider)sender).LowerValue, 0);
        double scaleValue = sliderValue / 100.0;

        if (tappedPin != null && thisPlan.Pins.TryGetValue(tappedPin.Id, out var pinData))
        {
            pinData.PinScale = scaleValue;
            pinData.Touch();
            var mapPin = pinList.FirstOrDefault(p => p.Id == tappedPin.Id);
            mapPin?.PinScale = (float)scaleValue;

            PlanImage.InvalidateSurface();
        }

        PercentLabel.Text = $"{sliderValue}%";
    }

    private void OnResizeSliderDragCompleted(object sender, EventArgs e)
    {
        // save data to file
        SaveManager.NotifyDataChanged();

        PinEditBorder.IsVisible = false;
        DrawBtn.IsVisible = true;
        SettingsService.Instance.IsPinPlaceBtnManualHide = false;
        tappedPin = null;
    }

    private void OnRotateSnapCklicked(object sender, EventArgs e)
    {
        if (tappedPin == null || !thisPlan.Pins.TryGetValue(tappedPin.Id, out var pinData)) return;

        var snapValue = 0;
        if ((PinRotateSlider.LowerValue * 4 / 360) % 1 == 0)
        {
            if (PinRotateSlider.LowerValue == 0)
                snapValue = 90;
            else if (PinRotateSlider.LowerValue == 90)
                snapValue = 180;
            else if (PinRotateSlider.LowerValue == 180)
                snapValue = -90;
            else if (PinRotateSlider.LowerValue == -90)
                snapValue = 0;
        }
        else
        {
            snapValue = (int)Math.Round(PinRotateSlider.LowerValue * 4 / 360, 0) * 90;
        }

        PinRotateSlider.LowerValue = snapValue;
        DegreesLabel.Text = $"{snapValue}°";

        double rotation = Helper.SliderToRotation(snapValue);
        tappedPin.Rotation = (float)rotation;
        tappedPin.IsLockRotate = true;
        pinData.IsLockRotate = true;
        pinData.PinRotation = rotation;
        pinData.Touch();

        SaveManager.NotifyDataChanged();
        PlanImage.InvalidateSurface();
    }

    private async void OnEditClicked()
    {
        var popup = new PopupPlanEdit(name: thisPlan.Name,
                                      desc: thisPlan.Description,
                                      measureUnit: thisPlan.MeasureUnit,
                                      export: thisPlan.AllowExport,
                                      planColor: thisPlan.PlanColor);
        _isShowingPopup = true;
        IPopupResult<PlanEditReturn> result;
        try { result = await this.ShowPopupAsync<PlanEditReturn>(popup, Settings.PopupOptions); }
        finally { _isShowingPopup = false; }
        
        if (result?.Result == null) return;

        string newName = result.Result.NameEntry?.Trim() ?? "";
        var item = ProjectItem.Current.AllPlanItems.FirstOrDefault(i => i.PlanId == planId);
        item?.Title = newName;
        Title = newName;
        thisPlan.Name = newName;
        thisPlan.Description = result.Result.DescEntry;
        thisPlan.MeasureUnit = result.Result.MeasureUnit;
        thisPlan.AllowExport = result.Result.AllowExport;
        thisPlan.PlanColor = result.Result.PlanColor;

        drawingController.Measure.MeasureUnit = thisPlan.MeasureUnit;

        thisPlan.Touch();

        // Rotate Plan
        if (result.Result.PlanRotate != 0)
        {
            await PlanRotate(result.Result.PlanRotate);
            ImageFit(null, null);
        }

        // Update lock action
        if (result.Result.LockAction is bool lockAll)
        {
            foreach (var p in pinList.Where(p => lockAll || !p.IsCustomPin)) p.IsLockPosition = lockAll;
            foreach (var p in SyncOps.LivePins(thisPlan).Where(p => lockAll || !p.Value.IsCustomPin))
            {
                p.Value.IsLockPosition = lockAll;
                p.Value.Touch();
            }
        }

        PlanImage.InvalidateSurface();

        // save data to file
        SaveManager.NotifyDataChanged();
    }

    private async void OnDeleteClick()
    {
        var popup = new PopupDualResponse(AppResources.wollen_sie_diesen_plan_wirklich_loeschen, okText: AppResources.loeschen, alert: true);

        _isShowingPopup = true;
        IPopupResult<DualPopupResult> result;
        try { result = await Shell.Current.ShowPopupAsync<DualPopupResult>(popup, Settings.PopupOptions); }
        finally { _isShowingPopup = false; }
        if (result?.Result is not DualPopupResult.Ok) return;

        // Lokal sichern, die Seite wird gleich entfernt
        string id = planId;

        // Daten löschen (unabhängig von der Shell)
        if (SyncOps.TryGetLivePlan(id, out var plan))
        {
            string planDir = Path.Combine(Settings.DataDirectory, SettingsService.Instance.ProjectPath, GlobalJson.Data.PlanPath);
            DeleteIfExists(Path.Combine(planDir, plan.File));
            DeleteIfExists(Path.Combine(planDir, "thumbnails", plan.File));

            SaveManager.QueueCloudDelete($"{GlobalJson.Data.PlanPath}/{plan.File}");
            SaveManager.QueueCloudDelete($"{GlobalJson.Data.PlanPath}/thumbnails/{plan.File}");

            TileCache.DeleteForPlanFile(plan.File);

            SyncOps.DeletePlan(id);
        }

        // Masterliste bereinigen
        var masterItem = ProjectItem.Current.AllPlanItems.FirstOrDefault(p => p.PlanId == id);
        if (masterItem != null)
            ProjectItem.Current.AllPlanItems.Remove(masterItem);

        ProjectItem.Current.ApplyFilterAndSorting();

        // UI: zuerst weg von dieser Seite, dann den Shell-Eintrag entfernen
        if (Shell.Current is AppShell shell)
        {
            await shell.GoToAsync("//homescreen");

            var shellContent = shell.FindByName<ShellContent>(id);
            if (shellContent?.Parent is ShellSection section)
                section.Items.Remove(shellContent);
        }
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
    }

    private async Task PlanRotate(int angle)
    {
        if (string.IsNullOrEmpty(thisPlan.File)) return; // Webmap-Plan

        string planDir = Path.Combine(Settings.DataDirectory, SettingsService.Instance.ProjectPath, GlobalJson.Data.PlanPath);
        string thumbDir = Path.Combine(planDir, "thumbnails");
        string oldFile = thisPlan.File;
        string imagePath = Path.Combine(planDir, oldFile);
        string thumbPath = Path.Combine(thumbDir, oldFile);

        // Quelle muss lokal vorhanden sein
        if (!File.Exists(imagePath))
            await SaveManager.DownloadMediaOnDemandAsync(oldFile, GlobalJson.Data.PlanPath);
        if (!File.Exists(imagePath)) return;

        string newFile = $"{TileCache.GetPlanRootName(oldFile)}_r{DateTime.UtcNow.Ticks}{Path.GetExtension(oldFile)}";
        string outputPath = Path.Combine(planDir, newFile);
        string thumbOutputPath = Path.Combine(thumbDir, newFile);

        int thumbSize = (int)SettingsService.Instance.PlanThumbSize;
        await Task.Run(() =>
        {
            Helper.RotateImageFile(imagePath, outputPath, angle);
            CreatePlanThumbnail(outputPath, thumbOutputPath, thumbSize);
        });

        // Nur den Header lesen statt das ganze Planbild zu dekodieren
        using (var codec = SKCodec.Create(outputPath))
        {
            if (codec != null)
                thisPlan.ImageSize = new Size(codec.Info.Width, codec.Info.Height);
        }

        // Pins VOR dem Neuladen umrechnen
        foreach (var (_, pinData) in SyncOps.LivePins(thisPlan).ToList())
        {
            pinData.Pos = RotatePin(pinData.Pos, angle);
            if (pinData.IsLockRotate)
                pinData.PinRotation = (pinData.PinRotation + angle) % 360;
            pinData.Touch();
        }

        thisPlan.File = newFile;
        thisPlan.Touch();

        TileCache.DeleteForPlanFile(oldFile);

        await AddPlan();

        var masterItem = ProjectItem.Current.AllPlanItems.FirstOrDefault(p => p.PlanId == planId);
        masterItem?.Thumbnail = thumbOutputPath;
        ProjectItem.Current.ApplyFilterAndSorting();

        // Alte Dateien: lokal sofort, Cloud erst nach dem JSON-Sync
        TryDelete(imagePath);
        TryDelete(thumbPath);
        SaveManager.QueueCloudDelete($"{GlobalJson.Data.PlanPath}/{oldFile}");
        SaveManager.QueueCloudDelete($"{GlobalJson.Data.PlanPath}/thumbnails/{oldFile}");

        // Neue Dateien hochladen
        SaveManager.NotifyDataChanged([(outputPath, GlobalJson.Data.PlanPath), (thumbOutputPath, $"{GlobalJson.Data.PlanPath}/thumbnails")]);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Löschen fehlgeschlagen: {ex.Message}"); }
    }

    private static void CreatePlanThumbnail(string sourcePath, string destPath, int maxEdge)
    {
        using var codec = SKCodec.Create(sourcePath);
        if (codec == null) return;

        var info = codec.Info;
        float scale = Math.Min(1f, (float)maxEdge / Math.Max(info.Width, info.Height));
        int w = Math.Max(1, (int)Math.Round(info.Width * scale));
        int h = Math.Max(1, (int)Math.Round(info.Height * scale));

        // Vom Codec unterstützte Zwischengröße (bei PNG = Originalgröße)
        var decodeSize = codec.GetScaledDimensions(scale);
        using var decoded = SKBitmap.Decode(codec, new SKImageInfo(decodeSize.Width, decodeSize.Height));
        if (decoded == null) return;

        using var resized = decoded.Width == w && decoded.Height == h
            ? decoded.Copy()
            : decoded.Resize(new SKImageInfo(w, h),
                             new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        if (resized == null) return;

        bool isPng = Path.GetExtension(destPath).Equals(".png", StringComparison.OrdinalIgnoreCase);
        using var image = SKImage.FromBitmap(resized);
        using var data = image.Encode(isPng ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg, 90);

        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
        using var stream = File.Create(destPath);
        data.SaveTo(stream);
    }

    static Point RotatePin(Point oldPos, int angle)
    {
        angle = ((angle % 360) + 360) % 360; // Normalisiere auf 0..359

        return angle switch
        {
            0 => new Point(oldPos.X, oldPos.Y),
            90 => new Point(1 - oldPos.Y, oldPos.X),
            180 => new Point(1 - oldPos.X, 1 - oldPos.Y),
            270 => new Point(oldPos.Y, 1 - oldPos.X),
            _ => throw new NotSupportedException($"Nur 0/90/180/270 Grad werden unterstützt (nicht: {angle})."),
        };
    }

    private void OnTitleChanged(object sender, EventArgs e)
    {
        if (sender is not Entry entry) return;

        // Titel speichern
        ProjectItem.Current?.AllPlanItems.FirstOrDefault(i => i.PlanId == planId)!.Title = Title;

        thisPlan.Name = Title;
        thisPlan.Touch();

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
            UIKit.UIApplication.SharedApplication.SendAction(
                new ObjCRuntime.Selector("resignFirstResponder"), null, null, null);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"iOS keyboard hide failed: {ex.Message}");
        }
#endif
    }

    private async void OnMoreClicked(object sender, EventArgs e)
    {
        if (MoreMenuOverlay.IsVisible)
        {
            await HideMoreMenuAsync();
            return;
        }

        // Aufklappen von oben rechts
        MoreMenu.AnchorX = 1;
        MoreMenu.AnchorY = 0;
        MoreMenu.Opacity = 0;
        MoreMenu.Scale = 0.92;
        MoreMenuOverlay.IsVisible = true;

        await Task.WhenAll(
            MoreMenu.FadeToAsync(1, 120, Easing.CubicOut),
            MoreMenu.ScaleToAsync(1, 120, Easing.CubicOut));
    }

    private async Task HideMoreMenuAsync()
    {
        if (!MoreMenuOverlay.IsVisible)
            return;

        await MoreMenu.FadeToAsync(0, 90, Easing.CubicIn);
        MoreMenuOverlay.IsVisible = false;
    }

    private async void OnMoreMenuDismiss(object sender, EventArgs e) =>
        await HideMoreMenuAsync();

    private async void OnSettingsTapped(object sender, EventArgs e)
    {
        await HideMoreMenuAsync();
        OnEditClicked();
    }

    private async void OnGrayscaleClicked(object sender, EventArgs e)
    {
        await HideMoreMenuAsync();

        IsGrayscaleMode = thisPlan.IsGrayscale = !thisPlan.IsGrayscale;
        thisPlan.Touch();

        UpdateGrayscaleMenuText();

        // save data to file
        SaveManager.NotifyDataChanged();
    }

    private async void OnInvertColorClicked(object sender, EventArgs e)
    {
        await HideMoreMenuAsync();

        IsInvertColorMode = thisPlan.IsInvertColor = !thisPlan.IsInvertColor;
        thisPlan.Touch();
    }

    private void UpdateGrayscaleMenuText() => grayscaleButtonText.Text = IsGrayscaleMode ? AppResources.farben_hinzufuegen : AppResources.farben_entfernen;

    private async void OnMenuDeleteTapped(object sender, EventArgs e)
    {
        await HideMoreMenuAsync();
        OnDeleteClick();
    }
}

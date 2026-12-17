using CommunityToolkit.Maui.Core;
using Microsoft.Maui.Layouts;
using SkiaSharp;
using SnapDoc.Services;
using System.Runtime.CompilerServices;

namespace SnapDoc.Views;

public partial class CameraPage : ContentPage
{
    private static readonly (string Name, double Value)[] NominalRatios =
    [
        ("16:9", 16.0 / 9.0),
        ("3:2", 3.0 / 2.0),
        ("4:3", 4.0 / 3.0),
        ("5:4", 5.0 / 4.0),
        ("1:1", 1.0),
    ];

    private const double RatioTolerance = 0.05;

#if ANDROID
    // Android: Vorschau und Foto kommen immer aus einem 16:9-Bild und werden
    // beide mittig auf das gewählte Format beschnitten (Sucher = Foto).
    private const double AndroidCaptureRatio = 16.0 / 9.0;
#endif

    private string? _tempFilePath = string.Empty;
    private double _userSelectedRatio = 4.0 / 3.0;
    private CameraFlashMode _currentFlashMode = (CameraFlashMode)SettingsService.Instance.FlashMode;
    private bool _isZoomSupported = false;
    private bool _suppressZoomEvents = false;
    private bool _isRatioPickerExpanded = false;
    private bool _isInPreviewMode = false;
    private CancellationTokenSource? _zoomTimerCts;
    private bool _isTorchOn = false;
    private IReadOnlyList<CameraInfo> _cameras = [];
    private bool _isStarted = false;
    private bool _isCapturing = false;
    private bool _isErrorShown = false;
    private int _deviceRotation = 0;
    private int _previewRotation = 0;

    // ------------------------------------------------------------------
    // Gebundene Kamera-Eigenschaften
    // ------------------------------------------------------------------

    private CameraInfo? _selectedCamera;
    private float _currentZoom = 1f;
    private CameraFlashMode _flashMode = CameraFlashMode.Off;
    private Size _captureResolution = Size.Zero;
    private bool _isTorchActive;

    public CameraInfo? SelectedCamera
    {
        get => _selectedCamera;
        set => SetField(ref _selectedCamera, value);
    }

    public float CurrentZoom
    {
        get => _currentZoom;
        private set => SetField(ref _currentZoom, value);
    }

    public CameraFlashMode FlashMode
    {
        get => _flashMode;
        private set => SetField(ref _flashMode, value);
    }

    public Size CaptureResolution
    {
        get => _captureResolution;
        private set => SetField(ref _captureResolution, value);
    }

    public bool IsTorchActive
    {
        get => _isTorchActive;
        private set => SetField(ref _isTorchActive, value);
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    public CameraPage()
    {
        InitializeComponent();
        BindingContext = this;

#if WINDOWS
        // Workaround: Unter Windows wird die Hintergrundfarbe beim ersten Aufbau nicht übernommen
        controlScrim.Loaded += (_, _) =>
        {
            var color = controlScrim.BackgroundColor;
            controlScrim.BackgroundColor = Colors.Transparent;
            controlScrim.BackgroundColor = color;
        };
#endif

        previewArea.SizeChanged += (_, _) => UpdateCameraLayout();
        topBar.SizeChanged += (_, _) => UpdateCameraLayout();
    }

    // ------------------------------------------------------------------
    // Lebenszyklus
    // ------------------------------------------------------------------

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _isErrorShown = false;
        OrientationLock.LockPortrait();
        StartOrientationTracking();
        ApplyControlRotation(animate: false);

        try
        {
            await InitializeCameraAsync();
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            await ShowCameraUnavailableAsync();
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        IsTorchActive = false;
        StopOrientationTracking();
        OrientationLock.Unlock();
        CameraResultService.SetResult(null);
        cameraView.StopCameraPreview();
        _isStarted = false;
    }

    private async Task InitializeCameraAsync()
    {
        if (_isStarted) return;

        var status = await Permissions.CheckStatusAsync<Permissions.Camera>();
        bool permissionWasRequested = false;
        if (status != PermissionStatus.Granted)
        {
            status = await Permissions.RequestAsync<Permissions.Camera>();
            permissionWasRequested = true;
        }
        if (status != PermissionStatus.Granted)
            return;

        for (int i = 0; i < 30 && (cameraView.Handler == null || !cameraView.IsAvailable); i++)
            await Task.Delay(100);

        if (cameraView.Handler == null)
            return;

        _cameras = await cameraView.GetAvailableCameras(CancellationToken.None);
        if (_cameras.Count == 0)
            return;

        switchCameraButton.IsVisible = _cameras.Count > 1;

        var camera = _cameras.FirstOrDefault(c => c.Position == CameraPosition.Rear) ?? _cameras[0];
        _isStarted = true;
        ApplyCamera(camera);

        if (permissionWasRequested)
            await StartPreviewAsync();
    }

    private void ApplyCamera(CameraInfo camera)
    {
        // Gespeicherte Vorliebe, sonst das beste Format der Kamera
        double saved = SettingsService.Instance.CaptureRatio;
        _userSelectedRatio = saved != 0 ? saved : GetBestRatio(camera);

        SelectedCamera = camera;

        // Zuerst die verfügbaren Formate bestimmen: passt _userSelectedRatio an,
        // falls diese Kamera das gespeicherte Format nicht anbietet
        PopulateRatioButtons(camera);

        // Erst danach die Auflösung zum (ggf. angepassten) Format wählen
        CaptureResolution = SelectResolution(camera, _userSelectedRatio);
        UpdateFlashButtonUI();

        _isTorchOn = false;
        torchButton.IsVisible = camera.IsFlashSupported;
        UpdateTorchUI();

        UpdateCameraLayout();
        ApplyZoomRange(camera);
        ApplyTorch();   // setzt auch FlashMode

#if ANDROID
        Dispatcher.Dispatch(ApplyPreviewFill);
#endif
    }

    private async Task StartPreviewAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await cameraView.StartCameraPreview(cts.Token);
        }
        catch (OperationCanceledException) { }
        catch (InvalidOperationException) { }
    }

    private void OnCameraErrorOccurred(object? sender, ErrorOccurredEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(async () => await ShowCameraUnavailableAsync());
    }

    private async Task ShowCameraUnavailableAsync()
    {
        if (_isErrorShown)
            return;

        _isErrorShown = true;
        await Shell.Current.GoToAsync("..");
    }

    // ------------------------------------------------------------------
    // Android: Vorschau füllend darstellen
    // ------------------------------------------------------------------

    private void OnCameraHandlerChanged(object? sender, EventArgs e)
    {
#if ANDROID
        // Vorschau füllend darstellen (mittig beschnitten) statt eingepasst mit schwarzen Rändern
        ApplyPreviewFill();
#endif
    }

#if ANDROID
    private void ApplyPreviewFill()
    {
        var root = cameraView.Handler?.PlatformView as Android.Views.View;
        var previewView = FindPreviewView(root);
        previewView?.SetScaleType(AndroidX.Camera.View.PreviewView.ScaleType.FillCenter!);
    }

    private static AndroidX.Camera.View.PreviewView? FindPreviewView(Android.Views.View? view)
    {
        if (view is AndroidX.Camera.View.PreviewView pv)
            return pv;

        if (view is Android.Views.ViewGroup group)
        {
            for (int i = 0; i < group.ChildCount; i++)
            {
                if (FindPreviewView(group.GetChildAt(i)) is { } found)
                    return found;
            }
        }
        return null;
    }
#endif

    // ------------------------------------------------------------------
    // Geraeteausrichtung
    // ------------------------------------------------------------------

    private void StartOrientationTracking()
    {
        try
        {
            if (!Accelerometer.Default.IsSupported)
                return;

            Accelerometer.Default.ReadingChanged -= OnAccelerometerReadingChanged;
            Accelerometer.Default.ReadingChanged += OnAccelerometerReadingChanged;

            if (!Accelerometer.Default.IsMonitoring)
                Accelerometer.Default.Start(SensorSpeed.UI);
        }
        catch (Exception) { }
    }

    private void StopOrientationTracking()
    {
        try
        {
            Accelerometer.Default.ReadingChanged -= OnAccelerometerReadingChanged;
            if (Accelerometer.Default.IsMonitoring)
                Accelerometer.Default.Stop();
        }
        catch (Exception) { }
    }

    private void OnAccelerometerReadingChanged(object? sender, AccelerometerChangedEventArgs e)
    {
        var a = e.Reading.Acceleration;
        double x = a.X, y = a.Y;

        if (Math.Sqrt(x * x + y * y) < 0.5) return;

        double angle = Math.Atan2(x, y) * 180.0 / Math.PI;

        int candidate = _deviceRotation;
        if (Math.Abs(angle) < 35) candidate = 0;
        else if (angle > 55 && angle < 125) candidate = 90;
        else if (angle < -55 && angle > -125) candidate = -90;

        if (candidate == _deviceRotation) return;

        _deviceRotation = candidate;
        MainThread.BeginInvokeOnMainThread(() => ApplyControlRotation(animate: true));
    }

    private IEnumerable<VisualElement> RotatableViews()
    {
        yield return closeButton;
        yield return flashButton;
        yield return switchCameraButton;
        yield return retakeButton;
        yield return confirmButton;
        yield return torchButton;

        foreach (var child in ratioContainer.Children)
            if (child is VisualElement ve)
                yield return ve;
    }

    private void ApplyControlRotation(bool animate)
    {
        double target = _deviceRotation;

        foreach (var view in RotatableViews())
        {
            view.CancelAnimations();
            if (animate)
                _ = view.RotateToAsync(target, 200, Easing.CubicOut);
            else
                view.Rotation = target;
        }
    }

    // ------------------------------------------------------------------
    // Aufloesung / Seitenverhaeltnis
    // ------------------------------------------------------------------

    private static double NormalizeRatio(double w, double h) => Math.Max(w, h) / Math.Min(w, h);

    private static IEnumerable<Size> ValidResolutions(CameraInfo camera) => camera.SupportedResolutions?.Where(r => r.Width > 0 && r.Height > 0) ?? [];

    private static double GetBestRatio(CameraInfo camera)
    {
        var valid = ValidResolutions(camera).ToList();
        if (valid.Count == 0)
#if WINDOWS
            return 16.0 / 9.0;   // Webcam meldet keine Auflösungen; Vorschau-Stream ist 16:9
#else
            return 4.0 / 3.0;
#endif

#if ANDROID
        if (valid.Any(r => Math.Abs(NormalizeRatio(r.Width, r.Height) - AndroidCaptureRatio) < RatioTolerance))
            return AndroidCaptureRatio;
#endif

        var largest = valid.OrderByDescending(r => r.Width * r.Height).First();
        double ratio = NormalizeRatio(largest.Width, largest.Height);

        var (Name, Value) = NominalRatios.OrderBy(n => Math.Abs(n.Value - ratio)).First();
        return Math.Abs(Value - ratio) < RatioTolerance ? Value : ratio;
    }

    private double ResolveUserRatio()
    {
        if (_userSelectedRatio == -1.0)
            return (Width > 0 && Height > 0) ? NormalizeRatio(Width, Height) : 4.0 / 3.0;

        if (_userSelectedRatio <= 0) return 4.0 / 3.0;

        return _userSelectedRatio < 1.0 ? 1.0 / _userSelectedRatio : _userSelectedRatio;
    }

    /// <summary>
    /// Android: immer die grösste 16:9-Auflösung, damit Foto und Vorschau dieselbe
    /// Bildfläche haben; das Zielformat entsteht durch mittigen Zuschnitt.
    /// Andere Plattformen: grösste Auflösung mit passendem Verhältnis, sonst die grösste.
    /// </summary>
    private Size SelectResolution(CameraInfo camera, double userRatio)
    {
        var valid = ValidResolutions(camera).ToList();
        if (valid.Count == 0)
            return Size.Zero;    // Standardauflösung der Kamera verwenden

#if ANDROID
        var wide = valid
            .Where(r => Math.Abs(NormalizeRatio(r.Width, r.Height) - AndroidCaptureRatio) < RatioTolerance)
            .OrderByDescending(r => r.Width * r.Height)
            .FirstOrDefault();

        if (wide.Width > 0)
            return wide;
#endif

        double target = userRatio == -1.0
            ? ((Width > 0 && Height > 0) ? NormalizeRatio(Width, Height) : 4.0 / 3.0)
            : (userRatio <= 0 ? 4.0 / 3.0 : (userRatio < 1.0 ? 1.0 / userRatio : userRatio));

        var matching = valid
            .Where(r => Math.Abs(NormalizeRatio(r.Width, r.Height) - target) < RatioTolerance)
            .OrderByDescending(r => r.Width * r.Height)
            .ToList();

        return matching.Count > 0
            ? matching[0]
            : valid.OrderByDescending(r => r.Width * r.Height).First();
    }

    private double GetCaptureRatio()
    {
        var res = CaptureResolution;
        if (res.Width <= 0 || res.Height <= 0) return 4.0 / 3.0;
        return NormalizeRatio(res.Width, res.Height);
    }

    private void UpdateCameraLayout()
    {
        bool isFull = _userSelectedRatio == -1.0;

        // Normale Formate beginnen unter der Top-Bar, "Voll" ganz oben
        double top = isFull ? 0 : topBar.Y + topBar.Height;

        double width = previewArea.Width;
        double height = previewArea.Height - top;
        if (width <= 0 || height <= 0) return;

        bool isPortrait = height > width;
        double userRatio = isFull
            ? NormalizeRatio(previewArea.Width, previewArea.Height)
            : ResolveUserRatio();
        double target = isPortrait ? (1 / userRatio) : userRatio;

        double finalWidth, finalHeight;
        if ((width / height) > target)
        {
            finalHeight = height;
            finalWidth = height * target;
        }
        else
        {
            finalWidth = width;
            finalHeight = width / target;
        }

        Dispatcher.Dispatch(() =>
        {
            previewHost.Margin = new Thickness(0, top, 0, 0);
            previewHost.WidthRequest = finalWidth;
            previewHost.HeightRequest = finalHeight;
            cameraFrame.WidthRequest = finalWidth;
            cameraFrame.HeightRequest = finalHeight;

            // Im Vollformat liegt die Top-Bar über dem Bild -> leicht abdunkeln
            topBar.BackgroundColor = isFull ? Color.FromArgb("#59000000") : Colors.Transparent;

            if (_isInPreviewMode)
                LayoutPreviewImage();
        });
    }

    /// <summary>
    /// Android: Da jedes Format aus dem 16:9-Bild zugeschnitten wird, sind alle Formate
    /// bis 16:9 möglich - auch wenn die Kamera keine passende native Auflösung hat.
    /// Andere Plattformen: nur Formate mit passender Kamera-Auflösung.
    /// </summary>
    private void PopulateRatioButtons(CameraInfo camera)
    {
        var ratios = ValidResolutions(camera)
            .Select(r => NormalizeRatio(r.Width, r.Height))
            .ToList();

#if ANDROID
        bool hasWide = ratios.Any(r => Math.Abs(r - AndroidCaptureRatio) < RatioTolerance);
        var available = NominalRatios
            .Where(n => hasWide
                ? n.Value <= AndroidCaptureRatio + RatioTolerance
                : ratios.Any(r => Math.Abs(r - n.Value) < RatioTolerance))
            .Select(n => new CameraRatio { Name = n.Name, Value = n.Value })
            .ToList();

        // "Voll": Bildschirmformat, aus dem 16:9-Bild seitlich zugeschnitten
        if (hasWide)
            available.Add(new CameraRatio { Name = "Voll", Value = -1.0 });
#else
        var available = NominalRatios
            .Where(n => ratios.Any(r => Math.Abs(r - n.Value) < RatioTolerance))
            .Select(n => new CameraRatio { Name = n.Name, Value = n.Value })
            .ToList();
#endif
        // Kamera meldet keine Formate (z.B. Windows-Webcam)
        if (available.Count == 0)
            _userSelectedRatio = GetBestRatio(camera);

        if (available.Count > 0 && !available.Any(r => Math.Abs(r.Value - _userSelectedRatio) < RatioTolerance))
        {
            double current = ResolveUserRatio();
            _userSelectedRatio = available.OrderBy(r => Math.Abs(r.Value - current)).First().Value;
            UpdateCameraLayout();
        }

        Dispatcher.Dispatch(() =>
        {
            BindableLayout.SetItemsSource(ratioContainer, available);
            _isRatioPickerExpanded = false;
            UpdateRatioPickerUI(animate: false);
            ApplyControlRotation(animate: false);
        });
    }

    private void UpdateRatioPickerUI(bool animate = true)
    {
        foreach (var child in ratioContainer.Children)
        {
            if (child is Button btn && btn.CommandParameter is double val)
            {
                bool isSelected = Math.Abs(val - _userSelectedRatio) < RatioTolerance;
                bool shouldBeVisible = _isRatioPickerExpanded || isSelected;

                btn.TextColor = isSelected ? Colors.Yellow : Colors.White;

                if (shouldBeVisible)
                {
                    btn.IsVisible = true;
                    if (animate) btn.FadeToAsync(1, 200); else btn.Opacity = 1;
                }
                else
                {
                    btn.IsVisible = false;
                }
            }
        }

        flashButton.IsVisible = !_isInPreviewMode && !_isRatioPickerExpanded;
    }

    // ------------------------------------------------------------------
    // Zoom
    // ------------------------------------------------------------------

    private void ApplyZoomRange(CameraInfo camera)
    {
        _suppressZoomEvents = true;
        try
        {
            _isZoomSupported = camera.MaximumZoomFactor > camera.MinimumZoomFactor;
            if (_isZoomSupported)
            {
                customZoomSlider.Minimum = camera.MinimumZoomFactor;
                customZoomSlider.Maximum = Math.Min(camera.MaximumZoomFactor, 10);
                customZoomSlider.Value = camera.MinimumZoomFactor;
            }
            CurrentZoom = camera.MinimumZoomFactor;
        }
        finally
        {
            _suppressZoomEvents = false;
        }
    }

    private void OnZoomSliderValueChanged(object? sender, ValueChangedEventArgs e)
    {
        if (_suppressZoomEvents || !_isZoomSupported) return;
        CurrentZoom = (float)e.NewValue;
        ShowZoomSliderWithTimeout();
    }

    private async void ShowZoomSliderWithTimeout()
    {
        _zoomTimerCts?.Cancel();
        _zoomTimerCts = new CancellationTokenSource();
        var token = _zoomTimerCts.Token;

        try
        {
            customZoomSlider.IsVisible = true;
            await customZoomSlider.FadeToAsync(1, 200);
            await Task.Delay(3000, token);
            await customZoomSlider.FadeToAsync(0, 500);
            customZoomSlider.IsVisible = false;
        }
        catch (OperationCanceledException) { }
    }

    // ------------------------------------------------------------------
    // Aufnahme
    // ------------------------------------------------------------------

    private async void OnCaptureClicked(object? sender, EventArgs e)
    {
        if (_isCapturing) return;
        _isCapturing = true;

        int captureRotation = _deviceRotation;
        var flashTask = FlashAsync();

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var stream = await cameraView.CaptureImage(cts.Token).WaitAsync(cts.Token);

            // Auf Android ist GetCaptureRatio() 16:9 -> NormalizeImage schneidet mittig
            // auf das gewählte Format zu, genau wie FillCenter den Sucher beschneidet.
            _tempFilePath = await SavePhotoToCache(stream, ResolveUserRatio(), GetCaptureRatio(), captureRotation);
            ShowCapturedImage(_tempFilePath!, captureRotation);
            ToggleUI(isPreview: true);
            cameraView.StopCameraPreview();
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            await RestartPreview();
        }
        finally
        {
            await flashTask;
            flashOverlay.IsVisible = false;
            _isCapturing = false;
        }
    }

    private async Task FlashAsync()
    {
        flashOverlay.Opacity = 1;
        flashOverlay.IsVisible = true;
        await flashOverlay.FadeToAsync(0, 250);
        flashOverlay.IsVisible = false;
    }

    private static async Task<string?> SavePhotoToCache(Stream photoStream, double targetRatio, double captureRatio, int deviceRotation)
    {
        var path = Path.Combine(FileSystem.CacheDirectory, $"Cap_{DateTime.Now:yyyyMMdd_HHmmss_fff}.jpg");

        using (var fs = File.Create(path))
            await photoStream.CopyToAsync(fs);

        await Task.Run(() => NormalizeImage(path, targetRatio, captureRatio, deviceRotation));

        return path;
    }

    // ------------------------------------------------------------------
    // Bildnachbearbeitung (EXIF, Drehung, Zuschnitt)
    // ------------------------------------------------------------------

    private static void NormalizeImage(string path, double targetRatio, double captureRatio, int deviceRotation)
    {
        try
        {
            SKEncodedOrigin origin;
            SKBitmap? bitmap;

            using (var codec = SKCodec.Create(path))
            {
                if (codec == null) return;
                origin = codec.EncodedOrigin;
                bitmap = SKBitmap.Decode(codec);
            }

            if (bitmap == null) return;

            try
            {
                bool changed = false;

                if (origin != SKEncodedOrigin.TopLeft)
                {
                    Replace(ref bitmap, ApplyOrigin(bitmap, origin));
                    changed = true;
                }

                int missing = GetMissingRotation(bitmap.Width, bitmap.Height, deviceRotation);
                if (missing != 0)
                {
                    Replace(ref bitmap, Transform(bitmap, missing));
                    changed = true;
                }

                // Zuschnitt anhand des tatsächlichen Bildes prüfen (nicht nur der
                // angeforderten Auflösung), falls die Kamera ein anderes Format liefert.
                double actualRatio = NormalizeRatio(bitmap.Width, bitmap.Height);
                if (Math.Abs(captureRatio - targetRatio) > RatioTolerance ||
                    Math.Abs(actualRatio - targetRatio) > RatioTolerance)
                {
                    var cropped = CropToRatio(bitmap, targetRatio);
                    if (cropped != null)
                    {
                        Replace(ref bitmap, cropped);
                        changed = true;
                    }
                }

                if (!changed) return;

                using var image = SKImage.FromBitmap(bitmap);
                using var data = image.Encode(SKEncodedImageFormat.Jpeg, SettingsService.Instance.FotoQuality);
                using var fs = File.Create(path);
                data.SaveTo(fs);
            }
            finally
            {
                bitmap.Dispose();
            }
        }
        catch (Exception) { }
    }

    private static void Replace(ref SKBitmap current, SKBitmap next)
    {
        if (ReferenceEquals(current, next)) return;
        current.Dispose();
        current = next;
    }

    private static int GetMissingRotation(int width, int height, int deviceRotation)
    {
        if (deviceRotation == 0) return 0;

        bool isLandscape = width > height;
        if (width == height || !isLandscape)
            return -deviceRotation;

        return 0;
    }

    private static SKBitmap ApplyOrigin(SKBitmap src, SKEncodedOrigin origin) => origin switch
    {
        SKEncodedOrigin.TopRight => Transform(src, 0, flipH: true),
        SKEncodedOrigin.BottomRight => Transform(src, 180),
        SKEncodedOrigin.BottomLeft => Transform(src, 180, flipH: true),
        SKEncodedOrigin.LeftTop => Transform(src, 90, flipH: true),
        SKEncodedOrigin.RightTop => Transform(src, 90),
        SKEncodedOrigin.RightBottom => Transform(src, -90, flipH: true),
        SKEncodedOrigin.LeftBottom => Transform(src, -90),
        _ => src
    };

    private static SKBitmap Transform(SKBitmap src, int degrees, bool flipH = false)
    {
        bool swap = Math.Abs(degrees) % 180 == 90;
        int w = swap ? src.Height : src.Width;
        int h = swap ? src.Width : src.Height;

        var dst = new SKBitmap(w, h, src.ColorType, src.AlphaType);
        using var canvas = new SKCanvas(dst);
        using var image = SKImage.FromBitmap(src);

        canvas.Translate(w / 2f, h / 2f);
        if (flipH) canvas.Scale(-1, 1);
        canvas.RotateDegrees(degrees);
        canvas.Translate(-src.Width / 2f, -src.Height / 2f);
        canvas.DrawImage(image, 0, 0, SKSamplingOptions.Default);

        return dst;
    }

    private static SKBitmap? CropToRatio(SKBitmap original, double resolvedRatio)
    {
        if (resolvedRatio <= 0) return null;

        bool isLandscape = original.Width >= original.Height;
        double longSide = Math.Max(original.Width, original.Height);
        double shortSide = Math.Min(original.Width, original.Height);
        double currentRatio = longSide / shortSide;

        if (Math.Abs(currentRatio - resolvedRatio) < 0.02) return null;

        int newLong, newShort;
        if (currentRatio > resolvedRatio)
        {
            newShort = (int)shortSide;
            newLong = (int)Math.Round(shortSide * resolvedRatio);
        }
        else
        {
            newLong = (int)longSide;
            newShort = (int)Math.Round(longSide / resolvedRatio);
        }

        int newWidth = isLandscape ? newLong : newShort;
        int newHeight = isLandscape ? newShort : newLong;
        int left = (original.Width - newWidth) / 2;
        int top = (original.Height - newHeight) / 2;

        // ExtractSubset teilt sich den Speicher mit dem Original -> Kopie erzeugen.
        using var subset = new SKBitmap();
        if (!original.ExtractSubset(subset, new SKRectI(left, top, left + newWidth, top + newHeight)))
            return null;

        return subset.Copy();
    }

    // ------------------------------------------------------------------
    // Vorschau des aufgenommenen Bildes
    // ------------------------------------------------------------------

    private void ShowCapturedImage(string path, int rotation)
    {
        _previewRotation = rotation;
        previewImage.Source = ImageSource.FromFile(path);
        LayoutPreviewImage();
    }

    private void LayoutPreviewImage()
    {
        double w = previewHost.Width > 0 ? previewHost.Width : previewHost.WidthRequest;
        double h = previewHost.Height > 0 ? previewHost.Height : previewHost.HeightRequest;
        if (w <= 0 || h <= 0) return;

        bool rotated = _previewRotation != 0;
        var bounds = rotated
            ? new Rect((w - h) / 2, (h - w) / 2, h, w)
            : new Rect(0, 0, w, h);

        AbsoluteLayout.SetLayoutFlags(previewImage, AbsoluteLayoutFlags.None);
        AbsoluteLayout.SetLayoutBounds(previewImage, bounds);
        previewImage.Rotation = _previewRotation;
    }

    private Task RestartPreview() => StartPreviewAsync();

    // ------------------------------------------------------------------
    // UI-Aktionen
    // ------------------------------------------------------------------

    private void OnFlashButtonClicked(object? sender, EventArgs e)
    {
        _currentFlashMode = _currentFlashMode switch
        {
            CameraFlashMode.Auto => CameraFlashMode.On,
            CameraFlashMode.On => CameraFlashMode.Off,
            _ => CameraFlashMode.Auto
        };

        ApplyTorch();   // setzt den Blitz, ausser die Taschenlampe ist an
        SettingsService.Instance.FlashMode = (int)_currentFlashMode;
        UpdateFlashButtonUI();
    }

    private void UpdateFlashButtonUI()
    {
        flashButton.Text = _currentFlashMode switch
        {
            CameraFlashMode.On => MaterialIcons.Flash_on,
            CameraFlashMode.Off => MaterialIcons.Flash_off,
            _ => MaterialIcons.Flash_auto
        };

        flashButton.TextColor = _currentFlashMode == CameraFlashMode.Off ? Colors.White : Colors.Yellow;
    }

    // ------------------------------------------------------------------
    // Taschenlampe
    // ------------------------------------------------------------------

    private void OnTorchClicked(object? sender, EventArgs e)
    {
        _isTorchOn = !_isTorchOn;
        ApplyTorch();
    }

    private void ApplyTorch()
    {
        bool supported = SelectedCamera?.IsFlashSupported == true;
        if (!supported) _isTorchOn = false;

        bool on = _isTorchOn && !_isInPreviewMode;
        IsTorchActive = on;
        FlashMode = on ? CameraFlashMode.Off : _currentFlashMode;

        UpdateTorchUI();
    }

    private void UpdateTorchUI()
    {
        torchButton.Text = _isTorchOn ? MaterialIcons.Flashlight_on : MaterialIcons.Flashlight_off;
        torchButton.TextColor = _isTorchOn ? Colors.Black : Colors.White;
        torchButton.BackgroundColor = _isTorchOn ? Colors.Yellow : Color.FromArgb("#33FFFFFF");

        // Blitz ist bei Dauerlicht wirkungslos -> sichtbar deaktivieren.
        flashButton.IsEnabled = !_isTorchOn;
        flashButton.Opacity = _isTorchOn ? 0.4 : 1.0;
    }

    private void OnRatioClicked(object? sender, EventArgs e)
    {
        if (sender is not Button btn || btn.CommandParameter is not double val) return;

        if (!_isRatioPickerExpanded)
        {
            _isRatioPickerExpanded = true;
            UpdateRatioPickerUI();
            return;
        }

        _userSelectedRatio = val;
        SettingsService.Instance.CaptureRatio = val;
        SettingsService.Instance.SaveSettings();
        _isRatioPickerExpanded = false;
        UpdateRatioPickerUI();

        if (SelectedCamera is { } cam)
        {
            // Auf Android bleibt die Auflösung 16:9 -> SetField löst keine Änderung aus, die Vorschau startet also nicht neu
            CaptureResolution = SelectResolution(cam, val);
            UpdateCameraLayout();
        }
    }

    private async void OnRetakeClicked(object? sender, EventArgs e)
    {
        previewImage.Source = null;

        if (!string.IsNullOrEmpty(_tempFilePath) && File.Exists(_tempFilePath))
            File.Delete(_tempFilePath);

        _tempFilePath = string.Empty;
        ToggleUI(isPreview: false);
        await RestartPreview();
        ApplyTorch();
    }

    private async void OnConfirmClicked(object? s, EventArgs e)
    {
        CameraResultService.SetResult(!string.IsNullOrEmpty(_tempFilePath) ? new FileResult(_tempFilePath) : null);
        await Shell.Current.GoToAsync("..");
    }

    private async void OnCloseClicked(object? s, EventArgs e) => await Shell.Current.GoToAsync("..");

    private void OnSwitchCameraClicked(object? sender, EventArgs e)
    {
        if (_cameras.Count <= 1 || _isCapturing)
            return;

        var currentPosition = SelectedCamera?.Position ?? CameraPosition.Rear;
        var next = _cameras.FirstOrDefault(c => c.Position != currentPosition) ?? _cameras[0];

        // Das Toolkit startet die Vorschau bei einem Wechsel von SelectedCamera selbst neu
        ApplyCamera(next);
    }

    private void ToggleUI(bool isPreview)
    {
        _isInPreviewMode = isPreview;
        previewImageLayer.IsVisible = isPreview;
        previewButtons.IsVisible = isPreview;
        liveButtons.IsVisible = !isPreview;
        ratioContainer.IsVisible = !isPreview;

        if (isPreview)
        {
            _isRatioPickerExpanded = false;
            customZoomSlider.IsVisible = false;
            IsTorchActive = false;
        }
        else
        {
            _previewRotation = 0;
            previewImage.Rotation = 0;
        }

        flashButton.IsVisible = !isPreview && !_isRatioPickerExpanded;
    }

    private void OnContainerTapped(object? sender, EventArgs e)
    {
        if (_isRatioPickerExpanded)
        {
            _isRatioPickerExpanded = false;
            UpdateRatioPickerUI();
        }

        if (_isZoomSupported) ShowZoomSliderWithTimeout();
    }
}

public static class CameraResultService
{
    private static TaskCompletionSource<FileResult?>? _tcs;

    public static Task<FileResult?> WaitForCaptureAsync()
    {
        _tcs = new TaskCompletionSource<FileResult?>();
        return _tcs.Task;
    }

    public static void SetResult(FileResult? result) => _tcs?.TrySetResult(result);
}

public class CameraRatio
{
    public string? Name { get; set; }
    public double Value { get; set; }
}

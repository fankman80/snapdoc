using SkiaSharp.Views.Maui;
using SkiaSharp;

namespace SnapDoc.Controls;

public partial class BorderedEditor : ContentView
{
    public event EventHandler<TextChangedEventArgs>? TextChanged;

    public static readonly BindableProperty TextProperty = BindableProperty.Create(nameof(Text), typeof(string), typeof(BorderedEditor), defaultBindingMode: BindingMode.TwoWay, propertyChanged: OnTextChanged);
    public static readonly BindableProperty PlaceholderProperty = BindableProperty.Create(nameof(Placeholder), typeof(string), typeof(BorderedEditor), string.Empty);
    public static readonly BindableProperty PlaceholderColorProperty = BindableProperty.Create(nameof(PlaceholderColor), typeof(Color), typeof(BorderedEditor), Colors.Gray, propertyChanged: OnVisualPropertyChanged);
    public static readonly BindableProperty BorderColorProperty = BindableProperty.Create(nameof(BorderColor), typeof(Color), typeof(BorderedEditor), Colors.Gray, propertyChanged: OnVisualPropertyChanged);
    public static readonly BindableProperty FocusedBorderColorProperty = BindableProperty.Create(nameof(FocusedBorderColor), typeof(Color), typeof(BorderedEditor), Color.FromArgb("#512BD4"), propertyChanged: OnVisualPropertyChanged);
    public static readonly BindableProperty BorderThicknessProperty = BindableProperty.Create(nameof(BorderThickness), typeof(double), typeof(BorderedEditor), 1.0, propertyChanged: OnVisualPropertyChanged);
    public static readonly BindableProperty FocusedBorderThicknessProperty = BindableProperty.Create(nameof(FocusedBorderThickness), typeof(double), typeof(BorderedEditor), 1.0, propertyChanged: OnVisualPropertyChanged);
    public static readonly BindableProperty CornerRadiusProperty = BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(BorderedEditor), new CornerRadius(8), propertyChanged: OnVisualPropertyChanged);
    public static new readonly BindableProperty BackgroundColorProperty = BindableProperty.Create(nameof(BackgroundColor), typeof(Color), typeof(BorderedEditor), Colors.White, propertyChanged: OnVisualPropertyChanged);
    public static readonly BindableProperty KeyboardProperty = BindableProperty.Create(nameof(Keyboard), typeof(Keyboard), typeof(BorderedEditor), Keyboard.Default);
    public static readonly BindableProperty TextColorProperty = BindableProperty.Create(nameof(TextColor), typeof(Color), typeof(BorderedEditor), default(Color));
    public static readonly BindableProperty FontSizeProperty = BindableProperty.Create(nameof(FontSize), typeof(double?), typeof(BorderedEditor), default(double?));
    public static readonly BindableProperty FontFamilyProperty = BindableProperty.Create(nameof(FontFamily), typeof(string), typeof(BorderedEditor), default(string));
    public static readonly BindableProperty IsResizableProperty = BindableProperty.Create(nameof(IsResizable), typeof(bool), typeof(BorderedEditor), false, propertyChanged: OnVisualPropertyChanged);

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string Placeholder { get => (string)GetValue(PlaceholderProperty); set => SetValue(PlaceholderProperty, value); }
    public Color PlaceholderColor { get => (Color)GetValue(PlaceholderColorProperty); set => SetValue(PlaceholderColorProperty, value); }
    public Color BorderColor { get => (Color)GetValue(BorderColorProperty); set => SetValue(BorderColorProperty, value); }
    public Color FocusedBorderColor { get => (Color)GetValue(FocusedBorderColorProperty); set => SetValue(FocusedBorderColorProperty, value); }
    public double BorderThickness { get => (double)GetValue(BorderThicknessProperty); set => SetValue(BorderThicknessProperty, value); }
    public double FocusedBorderThickness { get => (double)GetValue(FocusedBorderThicknessProperty); set => SetValue(FocusedBorderThicknessProperty, value); }
    public CornerRadius CornerRadius { get => (CornerRadius)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public Keyboard Keyboard { get => (Keyboard)GetValue(KeyboardProperty); set => SetValue(KeyboardProperty, value); }
    public new Color BackgroundColor { get => (Color)GetValue(BackgroundColorProperty); set => SetValue(BackgroundColorProperty, value); }
    public Color TextColor { get => (Color)GetValue(TextColorProperty); set => SetValue(TextColorProperty, value); }
    public double? FontSize { get => (double?)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public string FontFamily { get => (string)GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }
    public bool IsResizable { get => (bool)GetValue(IsResizableProperty); set => SetValue(IsResizableProperty, value); }

    public BorderedEditor()
    {
        InitializeComponent();

        this.Loaded += (s, e) =>
        {
            Application.Current?.RequestedThemeChanged += OnThemeChanged;
            UpdateFloatingLabelState(animate: false);
            BorderCanvas?.InvalidateSurface();
#if WINDOWS
            // Nochmals setzen, falls MAUI den ManipulationMode beim Anhängen der Gesten überschrieben hat
            ApplyWindowsManipulationMode();
#endif
        };

        this.Unloaded += (s, e) =>
        {
            Application.Current?.RequestedThemeChanged -= OnThemeChanged;
            FloatingLabel.CancelAnimations();
        };

        FloatingLabel.SizeChanged += (s, e) =>
        {
            UpdateFloatingLabelState(animate: false);
            BorderCanvas?.InvalidateSurface();
        };

        ResizeHandle.HandlerChanging += OnResizeHandleHandlerChanging;
        ResizeHandle.HandlerChanged += OnResizeHandleHandlerChanged;
    }

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e)
    {
        Dispatcher.Dispatch(() =>
        {
            UpdateFloatingLabelState(animate: false);
            BorderCanvas?.InvalidateSurface();
        });
    }

    private void InnerEditor_Focused(object? sender, FocusEventArgs e)
    {
        UpdateFloatingLabelState(animate: true);
        BorderCanvas.InvalidateSurface();
    }

    private void InnerEditor_Unfocused(object? sender, FocusEventArgs e)
    {
        UpdateFloatingLabelState(animate: true);
        BorderCanvas.InvalidateSurface();
    }

    private void InnerEditor_TextChanged(object? sender, TextChangedEventArgs e)
    {
        UpdateFloatingLabelState(animate: true);
        TextChanged?.Invoke(this, e);
    }

    private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        var info = e.Info;
        var canvas = e.Surface.Canvas;
        canvas.Clear();

        bool isFocused = InnerEditor.IsFocused;
        bool hasText = !string.IsNullOrEmpty(InnerEditor.Text);
        bool shouldFloat = isFocused || hasText;

        Color currentBorderColor = isFocused ? FocusedBorderColor : BorderColor;
        double currentThickness = isFocused ? FocusedBorderThickness : BorderThickness;

        float scale = (float)DeviceDisplay.MainDisplayInfo.Density;
        float strokeWidth = (float)currentThickness * scale;
        float cornerRadius = (float)CornerRadius.TopLeft * scale;
        float hs = strokeWidth / 2f;
        float r = cornerRadius;
        float w = info.Width;
        float h = info.Height;

        using (var backgroundPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = BackgroundColor.ToSKColor(),
            IsAntialias = true
        })
        {
            var backgroundRect = new SKRoundRect(
                new SKRect(hs, hs, w - hs, h - hs),
                cornerRadius,
                cornerRadius);
            canvas.DrawRoundRect(backgroundRect, backgroundPaint);
        }

        // Umrandung
        using var paint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            Color = currentBorderColor.ToSKColor(),
            StrokeWidth = strokeWidth,
            IsAntialias = true,
            StrokeCap = SKStrokeCap.Round
        };

        using var pathBuilder = new SKPathBuilder();

        if (shouldFloat && !string.IsNullOrEmpty(Placeholder))
        {
            double actualLabelWidth = FloatingLabel.Width > 0
                ? FloatingLabel.Width
                : Placeholder.Length * FloatingLabel.FontSize * 0.6;

            float dipGapStart = 10f - 2f;
            float dipGapEnd = 10f + (float)(actualLabelWidth * 0.8) + 2f;
            float gapStart = dipGapStart * scale;
            float gapEnd = dipGapEnd * scale;

            pathBuilder.MoveTo(r + hs, hs);
            pathBuilder.LineTo(gapStart, hs);
            pathBuilder.MoveTo(gapEnd, hs);
            pathBuilder.LineTo(w - r - hs, hs);
            pathBuilder.ArcTo(new SKRect(w - 2 * r - hs, hs, w - hs, 2 * r + hs), 270, 90, false);
            pathBuilder.LineTo(w - hs, h - r - hs);
            pathBuilder.ArcTo(new SKRect(w - 2 * r - hs, h - 2 * r - hs, w - hs, h - hs), 0, 90, false);
            pathBuilder.LineTo(r + hs, h - hs);
            pathBuilder.ArcTo(new SKRect(hs, h - 2 * r - hs, 2 * r + hs, h - hs), 90, 90, false);
            pathBuilder.LineTo(hs, r + hs);
            pathBuilder.ArcTo(new SKRect(hs, hs, 2 * r + hs, 2 * r + hs), 180, 90, false);
        }
        else
        {
            pathBuilder.MoveTo(r + hs, hs);
            pathBuilder.LineTo(w - r - hs, hs);
            pathBuilder.ArcTo(new SKRect(w - 2 * r - hs, hs, w - hs, 2 * r + hs), 270, 90, false);
            pathBuilder.LineTo(w - hs, h - r - hs);
            pathBuilder.ArcTo(new SKRect(w - 2 * r - hs, h - 2 * r - hs, w - hs, h - hs), 0, 90, false);
            pathBuilder.LineTo(r + hs, h - hs);
            pathBuilder.ArcTo(new SKRect(hs, h - 2 * r - hs, 2 * r + hs, h - hs), 90, 90, false);
            pathBuilder.LineTo(hs, r + hs);
            pathBuilder.ArcTo(new SKRect(hs, hs, 2 * r + hs, 2 * r + hs), 180, 90, false);
        }

        using var path = pathBuilder.Detach();
        canvas.DrawPath(path, paint);

        if (IsResizable)
        {
            using var gripPaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                Color = currentBorderColor.ToSKColor(),
                StrokeWidth = 1.5f * scale,
                IsAntialias = true,
                StrokeCap = SKStrokeCap.Round
            };

            float inset = 5f * scale;
            float step = 5f * scale;
            float right = w - hs - inset;
            float bottom = h - hs - inset;

            // Zwei diagonale Linien wie bei einer klassischen Ziehecke
            for (int i = 1; i <= 2; i++)
                canvas.DrawLine(right - i * step, bottom, right, bottom - i * step, gripPaint);
        }
    }

    private void UpdateFloatingLabelState(bool animate)
    {
        if (this.Handler == null || !this.IsLoaded)
            return;

        bool hasText = !string.IsNullOrEmpty(Text);
        bool isFocused = InnerEditor.IsFocused;
        bool shouldFloat = isFocused || hasText;
        double fineTuningOffsetY = 6.0;

        Dispatcher.Dispatch(() =>
        {
            if (this.Handler == null || !this.IsLoaded)
                return;

            FloatingLabel.TextColor = isFocused ? FocusedBorderColor : PlaceholderColor;

            double floatingY;
            if (FloatingLabel.Height > 0)
                floatingY = -(FloatingLabel.Y + (FloatingLabel.Height / 2.0)) + fineTuningOffsetY;
            else
                floatingY = -16;

            if (shouldFloat)
            {
                if (animate)
                {
                    FloatingLabel.TranslateToAsync(0, floatingY, 150, Easing.CubicOut);
                    FloatingLabel.ScaleToAsync(0.8, 150, Easing.CubicOut);
                }
                else
                {
                    FloatingLabel.CancelAnimations();
                    FloatingLabel.TranslationY = floatingY;
                    FloatingLabel.Scale = 0.8;
                }
            }
            else
            {
                if (animate)
                {
                    FloatingLabel.TranslateToAsync(0, 0, 150, Easing.CubicIn);
                    FloatingLabel.ScaleToAsync(1.0, 150, Easing.CubicIn);
                }
                else
                {
                    FloatingLabel.CancelAnimations();
                    FloatingLabel.TranslationY = 0;
                    FloatingLabel.Scale = 1.0;
                }
            }
        });
    }

    private void InnerEditor_SizeChanged(object? sender, EventArgs e)
    {
        this.InvalidateMeasure();
    }

    private static void OnTextChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is BorderedEditor control)
        {
            if (control.InnerEditor != null && control.InnerEditor.Text != control.Text)
                control.InnerEditor.Text = control.Text;

            control.UpdateFloatingLabelState(animate: false);
            control.BorderCanvas?.InvalidateSurface();
        }
    }

    private static void OnVisualPropertyChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is BorderedEditor control)
        {
            control.UpdateFloatingLabelState(animate: false);
            control.BorderCanvas?.InvalidateSurface();
        }
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        UpdateFloatingLabelState(animate: false);
        BorderCanvas?.InvalidateSurface();
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        Dispatcher.Dispatch(() =>
        {
            UpdateFloatingLabelState(animate: false);
            BorderCanvas?.InvalidateSurface();
        });
    }

    private void OnFrameTapped(object? sender, TappedEventArgs e)
    {
        if (!InnerEditor.IsFocused)
            InnerEditor.Focus();
    }

    // ───────────────────────── Grösse ändern ─────────────────────────

    private double _resizeStartHeight;
    private double _baseMinimumHeight = double.NaN;

    private void OnResizeHandlePanUpdated(object? sender, PanUpdatedEventArgs e)
    {
        switch (e.StatusType)
        {
            case GestureStatus.Started:
                if (double.IsNaN(_baseMinimumHeight))
                    _baseMinimumHeight = Math.Max(MinimumHeightRequest, 0);

                _resizeStartHeight = Height;
#if WINDOWS
                LockParentScroll();
#endif
                break;

            case GestureStatus.Running:
                double max = MaximumHeightRequest > 0 ? MaximumHeightRequest : double.PositiveInfinity;
                max = Math.Max(max, _baseMinimumHeight);
                MinimumHeightRequest = Math.Clamp(_resizeStartHeight + e.TotalY, _baseMinimumHeight, max);
                break;

            case GestureStatus.Completed:
            case GestureStatus.Canceled:
#if WINDOWS
                UnlockParentScroll();
#endif
                break;
        }
    }

    // ─────────────── Native Anbindung des Griffs (pro Plattform) ───────────────

    private void OnResizeHandleHandlerChanging(object? sender, HandlerChangingEventArgs e)
    {
#if ANDROID
        if (e.OldHandler?.PlatformView is Android.Views.View oldView)
            oldView.Touch -= OnResizeHandleNativeTouch;
#elif IOS || MACCATALYST
        if (e.OldHandler?.PlatformView is UIKit.UIView oldView && _touchDownRecognizer is not null)
        {
            oldView.RemoveGestureRecognizer(_touchDownRecognizer);
            _touchDownRecognizer = null;
        }
#endif
    }

    private void OnResizeHandleHandlerChanged(object? sender, EventArgs e)
    {
#if ANDROID
        if (ResizeHandle.Handler?.PlatformView is Android.Views.View v)
            v.Touch += OnResizeHandleNativeTouch;
#elif IOS || MACCATALYST
        if (ResizeHandle.Handler?.PlatformView is UIKit.UIView v)
        {
            _touchDownRecognizer = new UIKit.UILongPressGestureRecognizer(OnResizeHandleNativeTouch)
            {
                // Sofort beim Aufsetzen auslösen, nicht erst nach einem langen Druck
                MinimumPressDuration = 0,
                // Berührungen nicht abfangen, damit der Pan von MAUI weiterläuft
                CancelsTouchesInView = false,
                DelaysTouchesBegan = false,
                DelaysTouchesEnded = false,
                // Parallel zum Pan von MAUI erkennen
                ShouldRecognizeSimultaneously = (_, _) => true
            };
            v.AddGestureRecognizer(_touchDownRecognizer);
        }
#elif WINDOWS
        ApplyWindowsManipulationMode();
#endif
    }

#if ANDROID
    private static void OnResizeHandleNativeTouch(object? sender, Android.Views.View.TouchEventArgs e)
    {
        if (sender is Android.Views.View v && e.Event?.ActionMasked == Android.Views.MotionEventActions.Down)
            v.Parent?.RequestDisallowInterceptTouchEvent(true);
    }
#endif

#if IOS
    private UIKit.UILongPressGestureRecognizer? _touchDownRecognizer;
    private UIKit.UIScrollView? _nativeScroll;
    private bool _nativeScrollWasEnabled;

    private void OnResizeHandleNativeTouch(UIKit.UILongPressGestureRecognizer recognizer)
    {
        switch (recognizer.State)
        {
            case UIKit.UIGestureRecognizerState.Began:
                // Finger runter: übergeordnete ScrollView sperren, bevor sie die Geste übernimmt
                _nativeScroll = FindNativeScrollView(recognizer.View);
                if (_nativeScroll is not null)
                {
                    _nativeScrollWasEnabled = _nativeScroll.ScrollEnabled;
                    _nativeScroll.ScrollEnabled = false;
                }
                break;

            case UIKit.UIGestureRecognizerState.Ended:
            case UIKit.UIGestureRecognizerState.Cancelled:
            case UIKit.UIGestureRecognizerState.Failed:
                // Finger hoch: Scrollen wieder freigeben
                if (_nativeScroll is not null)
                {
                    _nativeScroll.ScrollEnabled = _nativeScrollWasEnabled;
                    _nativeScroll = null;
                }
                break;
        }
    }

    private static UIKit.UIScrollView? FindNativeScrollView(UIKit.UIView? view)
    {
        var s = view?.Superview;
        while (s is not null and not UIKit.UIScrollView)
            s = s.Superview;
        return s as UIKit.UIScrollView;
    }
#endif

#if WINDOWS
    private ScrollView? _parentScroll;
    private ScrollOrientation _savedScrollOrientation;

    private void ApplyWindowsManipulationMode()
    {
        if (ResizeHandle.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement el)
            el.ManipulationMode = Microsoft.UI.Xaml.Input.ManipulationModes.TranslateX | Microsoft.UI.Xaml.Input.ManipulationModes.TranslateY;
    }

    private void LockParentScroll()
    {
        _parentScroll ??= FindParentScrollView();
        if (_parentScroll is null)
            return;

        _savedScrollOrientation = _parentScroll.Orientation;
        _parentScroll.Orientation = ScrollOrientation.Neither;
    }

    private void UnlockParentScroll()
    {
        _parentScroll?.Orientation = _savedScrollOrientation;
    }

    private ScrollView? FindParentScrollView()
    {
        Element? p = Parent;
        while (p is not null and not ScrollView)
            p = p.Parent;
        return p as ScrollView;
    }
#endif
}
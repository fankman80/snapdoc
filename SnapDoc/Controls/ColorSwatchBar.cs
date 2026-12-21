#nullable disable
using SnapDoc.Resources.Languages;
using CommunityToolkit.Maui.Extensions;
using SnapDoc.Services;
using SnapDoc.Views;

namespace SnapDoc.Controls;

public partial class ColorSwatchBar : ContentView
{
    private bool _isColorPickerOpen;
    private bool _isListeningForPaletteChanges;
    private List<string> _builtPalette;
    public static readonly BindableProperty SelectedColorProperty = BindableProperty.Create(
        nameof(SelectedColor), typeof(Color), typeof(ColorSwatchBar), Colors.Black, BindingMode.TwoWay,
        propertyChanged: (b, _, _) => ((ColorSwatchBar)b).UpdateSelection());

    public static readonly BindableProperty ShowNoneSwatchProperty = BindableProperty.Create(
        nameof(ShowNoneSwatch), typeof(bool), typeof(ColorSwatchBar), false,
        propertyChanged: (b, _, _) => ((ColorSwatchBar)b).Build());

    public Color SelectedColor
    {
        get => (Color)GetValue(SelectedColorProperty);
        set => SetValue(SelectedColorProperty, value);
    }

    public bool ShowNoneSwatch
    {
        get => (bool)GetValue(ShowNoneSwatchProperty);
        set => SetValue(ShowNoneSwatchProperty, value);
    }

    public float DefaultAlpha { get; set; } = 1f;

    public event EventHandler ColorChanged;

    internal static Color Accent =>
        Application.Current?.Resources.TryGetValue("PrimaryDark", out var c) == true && c is Color color
            ? color
            : Color.FromArgb("#1BB0CE");

    private readonly ScrollView _scroll;
    private readonly HorizontalStackLayout _row;
    private sealed record Swatch(Grid Host, Border Ring);
    private const double DotSize = 30;
    private const double RingSize = 40;
    private readonly List<(Swatch Swatch, Color Color)> _swatches = [];
    private Swatch _noneSwatch;
    private Swatch _customSwatch;

    public ColorSwatchBar()
    {
        _row = new HorizontalStackLayout
        {
            Spacing = 0,
            Padding = DeviceInfo.Platform == DevicePlatform.WinUI
                ? new Thickness(20, 2, 20, 16) // Platz für den Scrollbalken
                : new Thickness(20, 2)
        };

        _scroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = DeviceInfo.Platform == DevicePlatform.WinUI
                ? ScrollBarVisibility.Default
                : ScrollBarVisibility.Never,
            Margin = new Thickness(-20, 0),   // randlos bis zum Bildschirmrand
            Content = _row
        };

        Content = _scroll;
        Build();

        Loaded += OnSwatchBarLoaded;
        Unloaded += OnSwatchBarUnloaded;
    }

    private void Build(bool scrollToSelection = true)
    {
        _row.Children.Clear();
        _swatches.Clear();
        _noneSwatch = null;

        if (ShowNoneSwatch)
        {
            // Weisser Kreis mit rotem Schrägstrich
            var slash = new BoxView
            {
                Color = Color.FromArgb("#E53935"),
                WidthRequest = 3,
                HeightRequest = 30,
                Rotation = 45,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center
            };

            _noneSwatch = CreateSwatch(Colors.White, slash);
            AddTap(_noneSwatch.Host, () => Pick(null));
            _row.Children.Add(_noneSwatch.Host);
        }

        _builtPalette = SettingsService.Instance.ColorList;

        foreach (var hex in _builtPalette)
        {
            if (string.IsNullOrWhiteSpace(hex))
                continue;

            Color color;
            try
            {
                color = Color.FromRgba(hex).WithAlpha(1f);
            }
            catch (FormatException)
            {
                continue;
            }
            catch (ArgumentException)
            {
                continue;
            }

            var swatch = CreateSwatch(color);
            AddTap(swatch.Host, () => Pick(color));
            _swatches.Add((swatch, color));
            _row.Children.Add(swatch.Host);
        }

        var icon = new Label
        {
            Text = MaterialIcons.Palette,
            Padding = 0,
            FontFamily = "MaterialOutlined",
            FontSize = 20,
            TextColor = Colors.White,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true
        };

        _customSwatch = CreateSwatch(Color.FromArgb("#555555"), icon);
        SemanticProperties.SetDescription(_customSwatch.Host, AppResources.farbe_waehlen);
        ToolTipProperties.SetText(_customSwatch.Host, AppResources.farbe_waehlen);
        AddTap(_customSwatch.Host, OpenCustomPicker);
        _row.Children.Add(_customSwatch.Host);

        UpdateSelection(scrollToSelection);
    }

    private static Swatch CreateSwatch(Color color, View content = null)
    {
        var ring = new Border
        {
            WidthRequest = RingSize,
            HeightRequest = RingSize,
            Padding = 0,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = RingSize / 2 },
            StrokeThickness = 1.5,
            BackgroundColor = Colors.Transparent,
            IsVisible = false,
            InputTransparent = true
        };
        ring.SetDynamicResource(Border.StrokeProperty, "Primary");

        var dot = new Border
        {
            WidthRequest = DotSize,
            HeightRequest = DotSize,
            Padding = 0,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = DotSize / 2 },
            StrokeThickness = 1,
            Stroke = Color.FromArgb("#55FFFFFF"),
            BackgroundColor = color,
            Content = content
        };

        var host = new Grid { WidthRequest = RingSize, HeightRequest = RingSize };
        host.Children.Add(ring);
        host.Children.Add(dot);

        return new Swatch(host, ring);
    }

    private static void AddTap(View view, Action action)
    {
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => action();
        view.GestureRecognizers.Add(tap);
    }

    private void Pick(Color color)
    {
        var current = SelectedColor ?? Colors.Black;
        SelectedColor = color == null
            ? current.WithAlpha(0f)
            : color.WithAlpha(current.Alpha > 0f ? current.Alpha : DefaultAlpha);
        ColorChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateSelection(bool scrollToSelection = true)
    {
        var c = SelectedColor ?? Colors.Black;
        bool isNone = c.Alpha <= 0.001f;
        bool matched = isNone && _noneSwatch != null;

        foreach (var (swatch, color) in _swatches)
        {
            bool sel = !isNone && SameRgb(color, c);
            matched |= sel;
            Mark(swatch, sel);
        }

        if (_noneSwatch != null)
            Mark(_noneSwatch, isNone);

        Mark(_customSwatch, !matched);

        if (scrollToSelection && !_isColorPickerOpen)
            ScrollToSelected();
    }

    private void ScrollToSelected()
    {
        if (_scroll?.Handler == null) return;   // vor dem ersten Layout nichts tun

        var c = SelectedColor ?? Colors.Black;
        Swatch target = c.Alpha <= 0.001f && _noneSwatch != null
            ? _noneSwatch
            : _swatches.FirstOrDefault(s => SameRgb(s.Color, c)).Swatch;

        if (target == null)
            return;

        Dispatcher.Dispatch(async () =>
        {
            if (_scroll.Handler == null || !_row.Children.Contains(target.Host))
                return;

            await _scroll.ScrollToAsync(target.Host, ScrollToPosition.MakeVisible, false);
        });
    }

    private static void Mark(Swatch swatch, bool selected)
    {
        if (swatch == null) return;
        swatch.Ring.IsVisible = selected;
    }

    private static bool SameRgb(Color a, Color b) =>
        Math.Abs(a.Red - b.Red) < 0.01f &&
        Math.Abs(a.Green - b.Green) < 0.01f &&
        Math.Abs(a.Blue - b.Blue) < 0.01f;

    private async void OpenCustomPicker()
    {
        if (_isColorPickerOpen || Shell.Current is not { } shell)
            return;

        var paletteBefore = SettingsService.Instance.ColorList;

        _isColorPickerOpen = true;

        try
        {
            var current = SelectedColor ?? Colors.Black;
            var popup = new PopupColorSelection(current, title: null, showOpacity: true);
            var result = await PopupTracker.RunAsync(() =>
                shell.ShowPopupAsync<Color>(popup, Settings.PopupOptions));

            if (result?.Result is not Color color || Equals(color, current))
                return;

            SelectedColor = color;
            ColorChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _isColorPickerOpen = false;

            if (!ReferenceEquals(paletteBefore, SettingsService.Instance.ColorList))
                Build(scrollToSelection: false);
        }
    }

    private void OnSwatchBarLoaded(object sender, EventArgs e)
    {
        if (!_isListeningForPaletteChanges)
        {
            SettingsService.Instance.PropertyChanged += OnSettingsPropertyChanged;
            _isListeningForPaletteChanges = true;
        }

        // Änderungen nachholen, die passiert sind, während die Leiste nicht geladen war.
        RefreshPaletteIfChanged();
    }

    private void OnSwatchBarUnloaded(object sender, EventArgs e)
    {
        if (!_isListeningForPaletteChanges)
            return;

        _isListeningForPaletteChanges = false;
        SettingsService.Instance.PropertyChanged -= OnSettingsPropertyChanged;
    }

    private void OnSettingsPropertyChanged(
        object sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SettingsService.ColorList))
            return;

        Dispatcher.Dispatch(() =>
        {
            if (_isListeningForPaletteChanges)
                RefreshPaletteIfChanged();
        });
    }

    private void RefreshPaletteIfChanged()
    {
        // Beim eigenen Picker übernimmt der bestehende finally-Block den Neuaufbau.
        if (_isColorPickerOpen ||
            ReferenceEquals(_builtPalette, SettingsService.Instance.ColorList))
            return;

        Build(scrollToSelection: false);
    }
}

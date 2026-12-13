#nullable disable
using CommunityToolkit.Maui.Views;
using SnapDoc.Resources.Languages;

namespace SnapDoc.Controls;

public partial class ColorSwatchBar : ContentView
{
    public static readonly string[] Palette =
    [
        "#FFFFFF", "#000000", "#E53935", "#FB8C00", "#FDD835",
        "#43A047", "#1BB0CE", "#1E88E5", "#8E24AA", "#9E9E9E"
    ];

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
    private readonly List<(Border Border, Color Color)> _swatches = [];
    private Border _noneSwatch;
    private Border _customSwatch;

    public ColorSwatchBar()
    {
        _row = new HorizontalStackLayout
        {
            Spacing = 10,
            // 20 = seitlicher Abstand des BottomSheets, 6 oben/unten für die Vergrösserung (Scale 1.12)
            Padding = DeviceInfo.Platform == DevicePlatform.WinUI
                ? new Thickness(20, 6, 20, 16)   // Platz für den Scrollbalken
                : new Thickness(20, 6)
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
    }

    private void Build()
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
            AddTap(_noneSwatch, () => Pick(null));
            _row.Children.Add(_noneSwatch);
        }

        foreach (var hex in Palette)
        {
            var color = Color.FromArgb(hex);
            var swatch = CreateSwatch(color);
            AddTap(swatch, () => Pick(color));
            _swatches.Add((swatch, color));
            _row.Children.Add(swatch);
        }

        // Eigener Farbwähler: rundes Symbol mit Toolkit-Picker darüber
        var colorPicker = new ColorPicker
        {
            SupportsAlpha = true,
            Title = AppResources.farbe_waehlen,
            Opacity = 0.01,
            InputTransparent = false,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill
        };

        // Auch nach einem Klick auf einen Palettenpunkt zeigt der Picker
        // beim Öffnen die aktuelle Farbe der Leiste.
        colorPicker.SetBinding(ColorPicker.SelectedColorProperty,
            new Binding(nameof(SelectedColor), mode: BindingMode.OneWay, source: this)
            {
                TargetNullValue = Colors.Black
            });

        colorPicker.SelectedColorChanged += (_, _) =>
        {
            var color = colorPicker.SelectedColor;

            // Änderungen aus dem Binding nicht nochmals als Benutzerauswahl melden.
            if (color == null || Equals(color, SelectedColor ?? Colors.Black))
                return;

            SelectedColor = color;
            ColorChanged?.Invoke(this, EventArgs.Empty);
        };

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

        var content = new Grid();
        content.Children.Add(icon);
        content.Children.Add(colorPicker);

        _customSwatch = CreateSwatch(Color.FromArgb("#555555"), content);
        _row.Children.Add(_customSwatch);

        UpdateSelection();
    }

    private static Border CreateSwatch(Color color, View content = null) => new()
    {
        WidthRequest = 32,
        HeightRequest = 32,
        Padding = 0,
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 16 },
        StrokeThickness = 1.5,
        Stroke = Color.FromArgb("#55FFFFFF"),
        BackgroundColor = color,
        Content = content
    };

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

    private void UpdateSelection()
    {
        var c = SelectedColor ?? Colors.Black;
        bool isNone = c.Alpha <= 0.001f;
        bool matched = isNone && _noneSwatch != null;

        foreach (var (border, color) in _swatches)
        {
            bool sel = !isNone && SameRgb(color, c);
            matched |= sel;
            Mark(border, sel);
        }

        if (_noneSwatch != null)
            Mark(_noneSwatch, isNone);

        Mark(_customSwatch, !matched, selectedStrokeThickness: 2.5);

        ScrollToSelected();
    }

    private void ScrollToSelected()
    {
        if (_scroll?.Handler == null) return;   // vor dem ersten Layout nichts tun

        var c = SelectedColor ?? Colors.Black;
        Border target = c.Alpha <= 0.001f && _noneSwatch != null
            ? _noneSwatch
            : _swatches.FirstOrDefault(s => SameRgb(s.Color, c)).Border;

        if (target != null)
            Dispatcher.Dispatch(async () =>
                await _scroll.ScrollToAsync(target, ScrollToPosition.MakeVisible, false));
    }

    private static void Mark(Border border, bool selected, double selectedStrokeThickness = 3)
    {
        if (border == null) return;

        border.Stroke = selected ? Accent : Color.FromArgb("#55FFFFFF");
        border.StrokeThickness = selected ? selectedStrokeThickness : 1.5;
        border.Scale = selected ? 1.12 : 1.0;
    }

    private static bool SameRgb(Color a, Color b) =>
        Math.Abs(a.Red - b.Red) < 0.01f &&
        Math.Abs(a.Green - b.Green) < 0.01f &&
        Math.Abs(a.Blue - b.Blue) < 0.01f;
}

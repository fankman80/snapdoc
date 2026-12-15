#nullable enable
using CommunityToolkit.Maui.Views;
using SnapDoc.Services;
using System.Collections.ObjectModel;
using SnapDoc.Resources.Languages;

namespace SnapDoc.Views;

public sealed partial class PopupColorSelection : Popup<Color>
{
    private readonly SpectrumMarker _marker = new();
    public ObservableCollection<FavoriteColorItem> FavoriteColors { get; } = [];
    private bool ContainsFavorite(string hex) => FavoriteColors.Any(item => string.Equals(item.Hex, hex, StringComparison.OrdinalIgnoreCase));
    private readonly bool _showOpacity;
    private Color _working;
    private double _hue, _saturation, _value;
    private bool _updating, _closing;
    private string _hexText = string.Empty;
    public string HexText
    {
        get => _hexText;
        set
        {
            if (!SetHexText(value ?? string.Empty))
                return;

            if (TryGetRgbDigits(_hexText, out var digits))
            {
                var color = Color.FromArgb("#" + digits);
                SelectColor(color.WithAlpha(_working.Alpha), updateHexText: false);
            }
        }
    }

    public bool IsHexValid => TryGetRgbDigits(_hexText, out _);

    private bool SetHexText(string text)
    {
        if (_hexText == text)
            return false;

        _hexText = text;
        OnPropertyChanged(nameof(HexText));
        OnPropertyChanged(nameof(IsHexValid));
        OnPropertyChanged(nameof(CanAddFavorite));
        OnPropertyChanged(nameof(CanRemoveFavorite));
        return true;
    }

    private static bool TryGetRgbDigits(string text, out string digits)
    {
        digits = text.Trim();

        if (digits.StartsWith('#'))
            digits = digits[1..];

        return digits.Length == 6 && digits.All(Uri.IsHexDigit);
    }
    public bool CanAddFavorite => IsHexValid && !ContainsFavorite(RgbHex(_working));
    public bool CanRemoveFavorite => IsHexValid && ContainsFavorite(RgbHex(_working));

    public PopupColorSelection(Color initialColor, string? title, bool showOpacity = false)
    {
        ArgumentNullException.ThrowIfNull(initialColor);
        _working = initialColor;
        _showOpacity = showOpacity;
        InitializeComponent();

        var inset = SpectrumMarker.Inset;
        SpectrumPointer.Margin = new Thickness(-inset);
        var display = DeviceDisplay.Current.MainDisplayInfo;
        var fieldHeight = display.Density > 0 ? Math.Clamp(display.Height / display.Density - 420, 72, 130) : 130;

        SpectrumPointer.HeightRequest = fieldHeight + 2 * inset;

        TitleLabel.Text = title;
        TitleLabel.IsVisible = !string.IsNullOrWhiteSpace(title);
        OpacityPanel.IsVisible = showOpacity;

        SpectrumPointer.Drawable = _marker;
        SpectrumPointer.StartInteraction += OnSpectrumInteraction;
        SpectrumPointer.DragInteraction += OnSpectrumInteraction;
        SpectrumPointer.EndInteraction += (_, _) => SyncSelection();
        SpectrumPointer.CancelInteraction += (_, _) => SyncSelection();
        HueSlider.ValueChanged += (_, e) =>
        {
            if (_updating) return;
            _hue = e.NewValue;
            _marker.HueColor = FromHsv(_hue, 1, 1, 1);
            _working = FromHsv(_hue, _saturation, _value, _working.Alpha);
            RenderPreview();
            SyncSelection();
        };
        OpacitySlider.ValueChanged += (_, e) =>
        {
            if (_updating || !_showOpacity) return;
            _working = _working.WithAlpha((float)e.NewValue);
            RenderPreview(updateHexText: false);
            SyncSelection();
        };

        LoadFavorites();
        SelectColor(initialColor);
    }

    private void SelectColor(Color color, bool updateHexText = true)
    {
        _working = color;
        double r = color.Red, g = color.Green, b = color.Blue;
        double max = Math.Max(r, Math.Max(g, b));
        double delta = max - Math.Min(r, Math.Min(g, b));
        _value = max;
        _saturation = max > 0 ? delta / max : 0;
        if (delta > 0)
        {
            double sector = max == r ? (g - b) / delta
                : max == g ? (b - r) / delta + 2 : (r - g) / delta + 4;
            _hue = (sector * 60 + 360) % 360;
        }

        _updating = true;
        try
        {
            HueSlider.Value = Math.Min(_hue, HueSlider.Maximum);
            if (_showOpacity) OpacitySlider.Value = color.Alpha;
        }
        finally { _updating = false; }

        _marker.HueColor = FromHsv(_hue, 1, 1, 1);
        RenderPreview(updateHexText);
        SyncSelection();
    }

    private void OnSpectrumInteraction(object? sender, TouchEventArgs e)
    {
        if (e.Touches.Length == 0)
            return;

        float inset = SpectrumMarker.Inset;
        double width = SpectrumPointer.Width - 2 * inset;
        double height = SpectrumPointer.Height - 2 * inset;

        if (width <= 0 || height <= 0)
            return;

        var point = e.Touches[0];
        _saturation = Math.Clamp((point.X - inset) / width, 0, 1);
        _value = 1 - Math.Clamp((point.Y - inset) / height, 0, 1);

        _working = FromHsv(_hue, _saturation, _value, _working.Alpha);
        RenderPreview(updateHexText: true);
    }

    private void RenderPreview(bool updateHexText = true)
    {
        _marker.Saturation = (float)_saturation;
        _marker.Value = (float)_value;
        SpectrumPointer.Invalidate();

        PreviewSwatch.BackgroundColor = _working;

        if (updateHexText)
            SetHexText(RgbHex(_working));

        if (_showOpacity)
            OpacityLabel.Text = $"{AppResources.deckkraft}: {_working.Alpha:P0}";
    }

    private void SyncSelection()
    {
        string hex = RgbHex(_working);

        foreach (var item in FavoriteColors)
            item.IsSelected = string.Equals(
                item.Hex, hex, StringComparison.OrdinalIgnoreCase);

        OnPropertyChanged(nameof(CanAddFavorite));
        OnPropertyChanged(nameof(CanRemoveFavorite));
    }

    private void LoadFavorites()
    {
        foreach (string value in SettingsService.Instance.ColorList)
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            try { AddFavoriteSwatch(Color.FromRgba(value).WithAlpha(1)); }
            catch (FormatException) { }
            catch (ArgumentException) { }
        }
    }

    private void AddFavoriteSwatch(Color color)
    {
        string hex = RgbHex(color);

        if (!ContainsFavorite(hex))
            FavoriteColors.Add(new FavoriteColorItem(color, hex));
    }

    private void OnFavoriteClicked(object? sender, EventArgs e)
    {
        if (sender is Button { BindingContext: FavoriteColorItem item })
            SelectColor(item.Color.WithAlpha(_working.Alpha));
    }

    private void OnAddFavoriteClicked(object? sender, EventArgs e)
    {
        var color = _working.WithAlpha(1f);
        if (ContainsFavorite(RgbHex(color)))
            return;

        var settings = SettingsService.Instance;
        settings.ColorList = [.. settings.ColorList, color.ToHex()];
        settings.SaveSettings();

        AddFavoriteSwatch(color);
        SyncSelection();
    }

    private void OnRemoveFavoriteClicked(object? sender, EventArgs e)
    {
        if (!CanRemoveFavorite)
            return;

        var hex = RgbHex(_working);
        var item = FavoriteColors.FirstOrDefault(item =>
            string.Equals(item.Hex, hex, StringComparison.OrdinalIgnoreCase));

        if (item is null)
            return;

        var settings = SettingsService.Instance;
        settings.ColorList = [.. settings.ColorList.Where(value =>
        !MatchesFavoriteRgb(value, hex))];
        settings.SaveSettings();

        FavoriteColors.Remove(item);
        SyncSelection();
    }

    private static bool MatchesFavoriteRgb(string? value, string hex)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        try
        {
            return string.Equals(
                RgbHex(Color.FromRgba(value)),
                hex,
                StringComparison.OrdinalIgnoreCase);
        }
        catch (FormatException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private async void OnCancelClicked(object? sender, EventArgs e) => await FinishAsync(null);
    private async void OnApplyClicked(object? sender, EventArgs e) => await FinishAsync(_working);

    private async Task FinishAsync(Color? result)
    {
        if (_closing) return;
        _closing = true;
        try { await CloseAsync(result!); }
        finally { _closing = false; }
    }

    private static string RgbHex(Color c) =>
        $"#{(int)Math.Round(c.Red * 255):X2}{(int)Math.Round(c.Green * 255):X2}{(int)Math.Round(c.Blue * 255):X2}";

    private static Color FromHsv(double hue, double saturation, double value, float alpha)
    {
        double c = value * saturation;
        double x = c * (1 - Math.Abs(hue / 60 % 2 - 1));
        double m = value - c;
        var (r, g, b) = ((int)(hue / 60)) switch
        {
            0 => (c, x, 0d), 1 => (x, c, 0d), 2 => (0d, c, x),
            3 => (0d, x, c), 4 => (x, 0d, c), _ => (c, 0d, x)
        };
        return Color.FromRgba(r + m, g + m, b + m, (double)alpha);
    }

    private sealed class SpectrumMarker : IDrawable
    {
        private readonly LinearGradientPaint _saturationPaint = new()
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 0),
            StartColor = Colors.White,
            EndColor = Colors.Red
        };

        private readonly LinearGradientPaint _valuePaint = new()
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            StartColor = Colors.Black.WithAlpha(0f),
            EndColor = Colors.Black
        };

        public Color HueColor
        {
            get => _saturationPaint.EndColor;
            set => _saturationPaint.EndColor = value;
        }

        public float Saturation, Value;
        public const float Inset = 14f;
        public void Draw(ICanvas canvas, RectF bounds)
        {
            var field = new RectF(
                bounds.X + Inset,
                bounds.Y + Inset,
                bounds.Width - 2 * Inset,
                bounds.Height - 2 * Inset);

            if (field.Width < 4 || field.Height < 4)
                return;

            canvas.SetFillPaint(_saturationPaint, field);
            canvas.FillRoundedRectangle(field, 6);

            canvas.SetFillPaint(_valuePaint, field);
            canvas.FillRoundedRectangle(field, 6);

            float x = field.Left + Math.Clamp(Saturation, 0f, 1f) * field.Width;
            float y = field.Top + (1f - Math.Clamp(Value, 0f, 1f)) * field.Height;

            canvas.StrokeColor = Colors.Black;
            canvas.StrokeSize = 3;
            canvas.DrawCircle(x, y, 6);

            canvas.StrokeColor = Colors.White;
            canvas.StrokeSize = 1.5f;
            canvas.DrawCircle(x, y, 6);
        }
    }
}

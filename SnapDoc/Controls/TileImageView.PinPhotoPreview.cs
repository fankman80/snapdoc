#nullable disable
using SkiaSharp;
using SnapDoc.Services;
using System.Diagnostics;

namespace SnapDoc.Controls;

public partial class TileImageView
{
    private int _previewMaxPhotos;
    private const float PreviewGapDp = 6f;
    private const float PreviewMarginDp = 10f;
    private readonly SKPaint _previewCardPaint = new() { IsAntialias = true };
    private MapPin _previewPin;
    private IReadOnlyList<string> _previewPaths;
    private List<SKBitmap> _previewBitmaps = [];
    private int _previewVersion;
    private bool _previewLoadRunning;
    private bool _previewLoadPending;
    private SKImageFilter _previewShadowFilter;
    private float _previewShadowSigma = -1f;

    public static readonly BindableProperty IsShowPinPhotoPreviewProperty =
        BindableProperty.Create(
            nameof(IsShowPinPhotoPreview),
            typeof(bool),
            typeof(TileImageView),
            false,
            propertyChanged: (bindable, _, _) =>
            {
                var view = (TileImageView)bindable;
                view.ResetPinPhotoPreview();
                view.RequestRender();
            });

    public bool IsShowPinPhotoPreview
    {
        get => (bool)GetValue(IsShowPinPhotoPreviewProperty);
        set => SetValue(IsShowPinPhotoPreviewProperty, value);
    }

    private void DrawPinPhotoPreview(SKCanvas canvas, SKRect viewport)
    {
        if (!IsShowPinPhotoPreview)
            return;

        MapPin pin = FindPinPhotoPreviewTarget(viewport);
        var paths = pin?.ThumbnailPaths;
        int maxPhotos = pin == null ? 0 : Math.Clamp(SettingsService.Instance.MaxPreviewPhotos, 1, 10);

        if (!ReferenceEquals(pin, _previewPin) || !ReferenceEquals(paths, _previewPaths) || maxPhotos != _previewMaxPhotos)
        {
            ResetPinPhotoPreview();
            _previewPin = pin;
            _previewPaths = paths;
            _previewMaxPhotos = maxPhotos;
            _previewLoadPending = paths is { Count: > 0 };
        }

        if (_previewLoadPending && !_previewLoadRunning)
        {
            _previewLoadPending = false;
            _previewLoadRunning = true;

            string[] snapshot = paths
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Take(maxPhotos)
                .ToArray();

            _ = LoadPinPhotoPreviewAsync(snapshot, _previewVersion);
        }

        int count = _previewBitmaps.Count;
        if (pin == null || count == 0) return;

        float pxPerDp = _canvasView.Width > 0
            ? (float)(viewport.Width / _canvasView.Width)
            : (float)Settings.DisplayDensity;

        if (!TryGetPreviewPinGeometry(pin, out var badgeCenter, out float badgeRadius))
            return;

        float margin = PreviewMarginDp * pxPerDp;
        float gap = PreviewGapDp * pxPerDp;
        float padding = 5f * pxPerDp;
        float clearance = 8f * pxPerDp;
        float radius = 8f * pxPerDp;
        float availableWidth = viewport.Width - 2f * margin;
        float availableHeight = viewport.Height - 2f * margin;
        float size = MathF.Min(SettingsService.Instance.PreviewSizeDp * pxPerDp, MathF.Min(availableWidth - 2f * padding, (availableHeight - 2f * padding - (count - 1) * gap) / count));

        if (size <= 0f)
            return;

        float cardWidth = size + 2f * padding;
        float cardHeight = count * size + (count - 1) * gap + 2f * padding;

        // Links am Schloss ausrichten und nur am Ansichtsrand begrenzen.
        float preferredX = badgeCenter.X - badgeRadius - clearance - cardWidth;
        float minX = viewport.Left + margin;
        float maxX = MathF.Max(minX, viewport.Right - margin - cardWidth);
        float x = Math.Clamp(preferredX, minX, maxX);
        float preferredY = badgeCenter.Y - badgeRadius - padding;
        float minY = viewport.Top + margin;
        float maxY = MathF.Max(minY, viewport.Bottom - margin - cardHeight);
        float y = Math.Clamp(preferredY, minY, maxY);
        var card = SKRect.Create(x, y, cardWidth, cardHeight);
        var paint = _previewCardPaint;

        // Weicher Schatten, leicht nach rechts unten versetzt.
        var shadowRect = SKRect.Create(x + 2f * pxPerDp, y + 3f * pxPerDp, cardWidth, cardHeight);
        paint.Color = new SKColor(0, 0, 0, 55);
        paint.ImageFilter = GetPreviewShadowFilter(pxPerDp);
        canvas.DrawRoundRect(shadowRect, radius, radius, paint);

        // Filter vor dem Zeichnen der Karte entfernen.
        paint.ImageFilter = null;

        // Weisse Karte darüber zeichnen.
        paint.Color = SKColors.White;
        canvas.DrawRoundRect(card, radius, radius, paint);

        float photoY = card.Top + padding;
        foreach (var bitmap in _previewBitmaps)
        {
            float side = Math.Min(bitmap.Width, bitmap.Height);
            var source = SKRect.Create((bitmap.Width - side) / 2f, (bitmap.Height - side) / 2f, side, side);
            var destination = SKRect.Create(card.Left + padding, photoY, size, size);
            canvas.DrawBitmap(bitmap, source, destination, LinearSampling);
            photoY += size + gap;
        }
    }

    private SKImageFilter GetPreviewShadowFilter(float pxPerDp)
    {
        float sigma = 5f * pxPerDp;

        if (_previewShadowFilter != null && MathF.Abs(_previewShadowSigma - sigma) < 0.01f)
            return _previewShadowFilter;

        _previewShadowFilter?.Dispose();
        _previewShadowFilter = SKImageFilter.CreateBlur(sigma, sigma);
        _previewShadowSigma = sigma;

        return _previewShadowFilter;
    }

    private MapPin FindPinPhotoPreviewTarget(SKRect viewport)
    {
        if (!IsShowPinPhotoPreview || !HasValidViewport ||
            _maxGeneratedLevel < 0 || _draggedPin != null || IsDrawingActive)
            return null;

        var imageSize = OriginalImageSize;
        float fitScale = MathF.Min(
            viewport.Width / imageSize.Width,
            viewport.Height / imageSize.Height);

        if (_scale < fitScale * SettingsService.Instance.PreviewZoomThreshold)
            return null;

        var matrix = BuildMapMatrix();
        float bestDistanceSquared = float.PositiveInfinity;
        MapPin best = null;

        foreach (var pin in _sortedPins)
        {
            var point = matrix.MapPoint(
                pin.RelativeX * imageSize.Width,
                pin.RelativeY * imageSize.Height);

            if (!viewport.Contains(point.X, point.Y))
                continue;

            float dx = point.X - viewport.MidX;
            float dy = point.Y - viewport.MidY;
            float distanceSquared = dx * dx + dy * dy;

            if (distanceSquared < bestDistanceSquared)
            {
                bestDistanceSquared = distanceSquared;
                best = pin;
            }
        }

        return best;
    }

    private bool TryGetPreviewPinGeometry(MapPin pin, out SKPoint badgeCenter, out float badgeRadius)
    {
        badgeCenter = default;
        badgeRadius = 0f;

        var bitmap = pin.Icon;
        if (bitmap == null &&
            (string.IsNullOrEmpty(pin.IconPath) ||
             !_pinIconCache.TryGetValue(pin.IconPath, out bitmap)))
            return false;

        var hull = GetPinHull(bitmap);
        if (hull.Length == 0)
            return false;

        var settings = SettingsService.Instance;
        float pinScale = GetPinScale(pin, _scale, settings.OsBaseScale, settings.PinMaxScaleLimit / 100.0, settings.PinMinScaleLimit / 100.0);
        var imageSize = OriginalImageSize;
        var matrix = BuildMapMatrix()
            .PreConcat(SKMatrix.CreateTranslation(
                pin.RelativeX * imageSize.Width,
                pin.RelativeY * imageSize.Height))
            .PreConcat(SKMatrix.CreateRotationDegrees(
                pin.IsLockRotate ? pin.Rotation : -_rotationDegrees))
            .PreConcat(SKMatrix.CreateScale(pinScale, pinScale));

        float left = -(float)(pin.Anchor.X * bitmap.Width);
        float top = -(float)(pin.Anchor.Y * bitmap.Height);

        float badgeSize = GetLockBadgeSizePx() * GetLockBadgeScale();
        badgeRadius = badgeSize / 2f;
        badgeCenter = GetLockBadgeCenter(matrix, hull, left, top, badgeSize, settings.LockIconOffset);

        return true;
    }

    private async Task LoadPinPhotoPreviewAsync(string[] paths, int version)
    {
        List<SKBitmap> loaded = [];

        try
        {
            // Kurz warten: Beim schnellen Schieben übersprungene Pins
            // lösen so in der Regel gar keinen Dateizugriff aus.
            await Task.Delay(150);

            bool stillCurrent = await MainThread.InvokeOnMainThreadAsync(() => !_disposed && version == _previewVersion);

            if (!stillCurrent) return;

            await Task.Run(() =>
            {
                foreach (string path in paths)
                {
                    // Nur echte Thumbnail-Pfade übergeben, keine Originalfotos.
                    var bitmap = TryDecodeFull(path);
                    if (bitmap == null) continue;

                    bitmap.SetImmutable();
                    loaded.Add(bitmap);
                }
            });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Fehler beim Laden der Pin-Vorschau: {ex.Message}");
        }
        finally
        {
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                _previewLoadRunning = false;

                if (!_disposed && version == _previewVersion)
                    _previewBitmaps = loaded;
                else
                    foreach (var bitmap in loaded)
                        bitmap.Dispose();

                RequestRender();
            });
        }
    }

    private void ResetPinPhotoPreview()
    {
        unchecked { _previewVersion++; }

        _previewPin = null;
        _previewPaths = null;
        _previewLoadPending = false;

        foreach (var bitmap in _previewBitmaps)
            bitmap.Dispose();

        _previewBitmaps.Clear();
    }
}
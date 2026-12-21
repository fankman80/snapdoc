#nullable disable
using SkiaSharp;
using SnapDoc.Services;
using System.Diagnostics;

namespace SnapDoc.Controls;

public partial class TileImageView
{
    private int _previewMaxPhotos;
    private const float PreviewStartZoomFactor = 0.60f;
    private const float PreviewStartSizeFactor = 0.25f;
    private const float PreviewFadeEndFactor = 0.85f;
    private const float PreviewClearanceDp = 8f;
    private readonly record struct PreviewPhotoSource(FotoItem FotoItem, int Index);
    private readonly record struct PreviewPhotoBitmap(PreviewPhotoSource Source, SKBitmap Bitmap);
    private readonly record struct PreviewPhotoHit(MapPin Pin, PreviewPhotoSource Source, SKRect Bounds);
    private readonly List<PreviewPhotoHit> _previewPhotoHits = [];
    private readonly SKPaint _previewLayerPaint = new();
    private PreviewPhotoHit? _pressedPreviewPhoto;
    private bool _previewPhotoTapMoved;

    public event EventHandler<PinPhotoPreviewTappedEventArgs> PinPhotoPreviewTapped;

    public static readonly BindableProperty IsLastPinPhotoFirstProperty =
        BindableProperty.Create(
            nameof(IsLastPinPhotoFirst), typeof(bool), typeof(TileImageView), false,
            propertyChanged: (bindable, _, _) =>
            {
                var view = (TileImageView)bindable;
                view.ResetPinPhotoPreview();
                view.RequestRender();
            });

    public bool IsLastPinPhotoFirst
    {
        get => (bool)GetValue(IsLastPinPhotoFirstProperty);
        set => SetValue(IsLastPinPhotoFirstProperty, value);
    }

    private PreviewPhotoHit? GetPreviewPhotoAt(SKPoint point)
    {
        if (_disposed || !IsShowPinPhotoPreview || IsDrawingActive || _draggedPin != null ||
            point.X < 0f || point.Y < 0f ||
            point.X >= _canvasView.CanvasSize.Width || point.Y >= _canvasView.CanvasSize.Height)
            return null;

        foreach (var hit in _previewPhotoHits)
            if (hit.Bounds.Contains(point.X, point.Y))
                return hit;

        return null;
    }
    private const float PreviewGapDp = 6f;
    private const float PreviewMarginDp = 10f;
    private readonly SKPaint _previewCardPaint = new() { IsAntialias = true };
    private MapPin _previewPin;
    private IReadOnlyList<FotoItem> _previewPhotoItems;
    private List<PreviewPhotoBitmap> _previewBitmaps = [];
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
        _previewPhotoHits.Clear();

        if (!IsShowPinPhotoPreview)
            return;

        float sizeFactor = GetPinPhotoPreviewSizeFactor(viewport);
        MapPin pin = sizeFactor > 0f ? FindPinPhotoPreviewTarget(viewport) : null;
        var photoItems = pin?.PhotoItems;
        int maxPhotos = pin == null ? 0 : Math.Clamp(SettingsService.Instance.MaxPreviewPhotos, 1, 10);

        if (!ReferenceEquals(pin, _previewPin) || !ReferenceEquals(photoItems, _previewPhotoItems) || maxPhotos != _previewMaxPhotos)
        {
            ResetPinPhotoPreview();

            _previewPin = pin;
            _previewPhotoItems = photoItems;
            _previewMaxPhotos = maxPhotos;
            _previewLoadPending = photoItems is { Count: > 0 };
        }

        if (_previewLoadPending && !_previewLoadRunning)
        {
            _previewLoadPending = false;
            _previewLoadRunning = true;

            IEnumerable<PreviewPhotoSource> sources = photoItems.Select((item, index) => new PreviewPhotoSource(item, index));

            if (IsLastPinPhotoFirst)
                sources = sources.Reverse();

            var snapshot = sources
                .Where(source =>
                    source.FotoItem != null &&
                    !string.IsNullOrWhiteSpace(source.FotoItem.ImagePath))
                .Take(maxPhotos)
                .ToArray();

            _ = LoadPinPhotoPreviewAsync(snapshot, _previewVersion);
        }

        int count = _previewBitmaps.Count;
        if (pin == null || count == 0) return;

        float pxPerDp = _canvasView.Width > 0 ? (float)(viewport.Width / _canvasView.Width) : (float)Settings.DisplayDensity;

        if (!TryGetPreviewPinGeometry(pin, out var badgeCenter, out float badgeRadius))
            return;

        float margin = PreviewMarginDp * pxPerDp;
        float fullGap = PreviewGapDp * pxPerDp;
        float fullPadding = 5f * pxPerDp;
        float availableWidth = viewport.Width - 2f * margin;
        float availableHeight = viewport.Height - 2f * margin;
        float fullSize = MathF.Min(SettingsService.Instance.PreviewSizeDp * pxPerDp,
            MathF.Min(availableWidth - 2f * fullPadding, (availableHeight - 2f * fullPadding - (count - 1) * fullGap) / count));
        if (fullSize <= 0f)
            return;

        float size = fullSize * sizeFactor;
        float padding = fullPadding * sizeFactor;
        float gap = fullGap * sizeFactor;
        float radius = 8f * pxPerDp * sizeFactor;
        float clearance = PreviewClearanceDp * pxPerDp;
        float cardWidth = size + 2f * padding;
        float cardHeight = count * size + (count - 1) * gap + 2f * padding;

        // Fester Abstand zur linken Badge-Kante, auch am Ansichtsrand.
        float x = badgeCenter.X - badgeRadius - clearance - cardWidth;
        float y = badgeCenter.Y - badgeRadius - padding;
        var card = SKRect.Create(x, y, cardWidth, cardHeight);

        // Deckkraft abhängig vom Zoom
        float opacity = GetPinPhotoPreviewOpacity(viewport);

        if (opacity <= 0f)
            return;

        // Ganze Vorschau inklusive Schatten und Fotos gemeinsam einblenden
        // Zusätzliche Ebene nur während des Fade-Ins verwenden
        bool useLayer = opacity < 0.999f;
        if (useLayer)
        {
            _previewLayerPaint.Color = SKColors.White.WithAlpha((byte)Math.Clamp( (int)MathF.Round(opacity * 255f), 0, 255));
            canvas.SaveLayer(new SKRect(card.Left - 20f * pxPerDp, card.Top - 20f * pxPerDp, card.Right + 20f * pxPerDp, card.Bottom + 20f * pxPerDp), _previewLayerPaint);
        }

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
        foreach (var photo in _previewBitmaps)
        {
            var bitmap = photo.Bitmap;
            float side = Math.Min(bitmap.Width, bitmap.Height);
            var source = SKRect.Create((bitmap.Width - side) / 2f, (bitmap.Height - side) / 2f, side, side);
            var destination = SKRect.Create(card.Left + padding, photoY, size, size);
            canvas.DrawBitmap(bitmap, source, destination, LinearSampling);
            _previewPhotoHits.Add(new PreviewPhotoHit(pin, photo.Source, destination));
            photoY += size + gap;
        }
        if (useLayer)
            canvas.Restore();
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

    private float GetPinPhotoPreviewSizeFactor(SKRect viewport)
    {
        if (!HasValidViewport || _maxGeneratedLevel < 0 || _draggedPin != null || IsDrawingActive)
            return 0f;

        var imageSize = OriginalImageSize;
        float fitScale = MathF.Min(viewport.Width / imageSize.Width, viewport.Height / imageSize.Height);
        float fullScale = fitScale * SettingsService.Instance.PreviewZoomThreshold;
        if (fullScale <= 0f)
            return 1f;

        float startScale = fullScale * PreviewStartZoomFactor;
        if (_scale < startScale)
            return 0f;
        if (_scale >= fullScale)
            return 1f;

        float t = (_scale - startScale) / (fullScale - startScale);
        t = t * t * (3f - 2f * t);
        return PreviewStartSizeFactor + (1f - PreviewStartSizeFactor) * t;
    }

    private MapPin FindPinPhotoPreviewTarget(SKRect viewport)
    {
        var imageSize = OriginalImageSize;
        var matrix = BuildMapMatrix();
        float bestDistanceSquared = float.PositiveInfinity;
        MapPin best = null;

        foreach (var pin in _sortedPins)
        {
            // Pins ohne Fotos ignorieren
            if (pin.PhotoItems is not { Count: > 0 })
                continue;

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

    private float GetPinPhotoPreviewOpacity(SKRect viewport)
    {
        if (!HasValidViewport)
            return 0f;

        var imageSize = OriginalImageSize;
        float fitScale = MathF.Min(viewport.Width / imageSize.Width, viewport.Height / imageSize.Height);
        float fullScale = fitScale * SettingsService.Instance.PreviewZoomThreshold;

        if (fullScale <= 0f)
            return 1f;

        float startScale = fullScale * PreviewStartZoomFactor;
        float fadeEndScale = fullScale * PreviewFadeEndFactor;
        float t = Math.Clamp((_scale - startScale) / (fadeEndScale - startScale), 0f, 1f);

        // Smoothstep für weiches Einblenden
        return t * t * (3f - 2f * t);
    }

    private bool TryGetPreviewPinGeometry(MapPin pin, out SKPoint badgeCenter, out float badgeRadius)
    {
        badgeCenter = default;
        badgeRadius = 0f;

        var bitmap = pin.Icon;
        if (bitmap == null && (string.IsNullOrEmpty(pin.IconPath) || !_pinIconCache.TryGetValue(pin.IconPath, out bitmap)))
            return false;

        var hull = GetPinHull(bitmap);
        if (hull.Length == 0)
            return false;

        var settings = SettingsService.Instance;
        float pinScale = GetPinScale(pin, _scale, settings.OsBaseScale, settings.PinMaxScaleLimit / 100.0, settings.PinMinScaleLimit / 100.0);
        var imageSize = OriginalImageSize;
        var matrix = BuildMapMatrix()
            .PreConcat(SKMatrix.CreateTranslation(pin.RelativeX * imageSize.Width, pin.RelativeY * imageSize.Height))
            .PreConcat(SKMatrix.CreateRotationDegrees(pin.IsLockRotate ? pin.Rotation : -_rotationDegrees))
            .PreConcat(SKMatrix.CreateScale(pinScale, pinScale));

        float left = -(float)(pin.Anchor.X * bitmap.Width);
        float top = -(float)(pin.Anchor.Y * bitmap.Height);

        float badgeSize = GetLockBadgeSizePx() * GetLockBadgeScale();
        badgeRadius = badgeSize / 2f;
        badgeCenter = GetLockBadgeCenter(matrix, hull, left, top, badgeSize, settings.LockIconOffset);

        return true;
    }

    private async Task LoadPinPhotoPreviewAsync(PreviewPhotoSource[] sources, int version)
    {
        List<PreviewPhotoBitmap> loaded = [];

        try
        {
            // Kurz warten: Beim schnellen Schieben übersprungene Pins
            // lösen so in der Regel gar keinen Dateizugriff aus.
            await Task.Delay(75);

            bool stillCurrent = await MainThread.InvokeOnMainThreadAsync(() => !_disposed && version == _previewVersion);

            if (!stillCurrent) return;

            await Task.Run(() =>
            {
                foreach (var source in sources)
                {
                    var bitmap = TryDecodeFull(source.FotoItem.ImagePath);
                    if (bitmap == null) continue;

                    bitmap.SetImmutable();
                    loaded.Add(new PreviewPhotoBitmap(source, bitmap));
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
                    foreach (var photo in loaded)
                        photo.Bitmap.Dispose();

                RequestRender();
            });
        }
    }

    private void ResetPinPhotoPreview()
    {
        unchecked { _previewVersion++; }

        _previewPin = null;
        _previewPhotoItems = null;
        _previewLoadPending = false;
        _previewPhotoHits.Clear();

        foreach (var photo in _previewBitmaps)
            photo.Bitmap.Dispose();

        _previewBitmaps.Clear();
    }
}
public sealed class PinPhotoPreviewTappedEventArgs(string planId, string pinId, FotoItem fotoItem) : EventArgs
{
    public string PlanId { get; } = planId;
    public string PinId { get; } = pinId;
    public FotoItem FotoItem { get; } = fotoItem;
}

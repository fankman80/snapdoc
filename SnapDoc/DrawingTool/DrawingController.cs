using Codeuctivity.OpenXmlPowerTools;
using SkiaSharp;
using SnapDoc.Controls;
using SnapDoc.Services;
using SnapDoc.ViewModels;

namespace SnapDoc.DrawingTool;

public partial class DrawingController(TransformViewModel transformVm) : IDisposable, IPlanDrawingLayer
{
    public SKPoint? ActiveHandle { get; private set; }
    private int? activeIndex = null;
    private DateTime? lastClickTime;
    private SKPoint? lastClickPosition;
    private SKPoint? rectDragStart;
    private SKPoint? ovalDragStart;
    private SKPoint? arrowDragStart;
    private bool isRotatingRectangle = false;
    private bool isRotatingOval = false;
    private bool isRotatingArrow = false;
    private SKPoint? rectResizeAnchor;
    private SKPoint? ovalResizeAnchor;
    private SKPoint? arrowResizeAnchor;
    private Action<SKPoint>? moveSetCenter;
    private SKPoint moveStartPoint;
    private SKPoint moveStartCenter;
    private float moveThreshold;
    private bool moveActivated;
    public CombinedDrawable? CombinedDrawable { get; private set; }
    public DrawingStyleDto? LoadedStyle { get; private set; }
    public DrawMode DrawMode { get; set; } = DrawMode.None;
    public bool IsActive { get; set; }
    public event EventHandler? Invalidated;
    public InteractiveRulerDrawable RulerDrawable { get; } = new();
    public float RulerLength => RulerDrawable.Length;
    public string RulerLengthText => RulerDrawable.LengthText;

    private SKPoint touchLift = SKPoint.Empty;
    private bool isLiftActive = false;
    private bool IsHandleDrag() => DrawMode switch
    {
        DrawMode.Poly => activeIndex != null,
        DrawMode.Ruler => activeIndex != null,
        DrawMode.Rect => activeIndex != null && !isRotatingRectangle,
        DrawMode.Oval => activeIndex != null && !isRotatingOval,
        DrawMode.Arrow => activeIndex != null && !isRotatingArrow,
        _ => false
    };

    private void Invalidate() => Invalidated?.Invoke(this, EventArgs.Empty);
    private float viewScale = 1f;        // Plan-Pixel pro Bildschirm-Pixel
    private float viewRotationDeg = 0f;
    private bool pressConsumed;
    private float handleBaseScale = 1f;
    public void SetHandleBaseScale(float scale)
    {
        if (!float.IsFinite(scale) || scale <= 0f)
            scale = 1f;

        if (MathF.Abs(handleBaseScale - scale) < 0.0001f)
            return;

        handleBaseScale = scale;
        ApplyHandleScale();
    }

    public void SetViewTransform(float scale, float rotationDeg)
    {
        if (scale <= 0.0001f)
            return;

        viewRotationDeg = rotationDeg;

        float newViewScale = 1f / scale;

        if (MathF.Abs(newViewScale - viewScale) < 1e-7f)
            return;

        viewScale = newViewScale;

        ApplyHandleScale();
    }

    private void ApplyHandleScale()
    {
        float uiScale = viewScale * handleBaseScale;

        Measure.ViewScale = uiScale;

        float handleRadius = (float)SettingsService.Instance.PolyLineHandleTouchRadius * uiScale;
        float pointRadius = (float)SettingsService.Instance.PolyLineHandleRadius * uiScale;

        RulerDrawable.HandleRadius = handleRadius;
        RulerDrawable.PointRadius = pointRadius;

        if (CombinedDrawable == null)
            return;

        CombinedDrawable.PolyDrawable.HandleRadius = handleRadius;
        CombinedDrawable.PolyDrawable.PointRadius = pointRadius;
        CombinedDrawable.RectDrawable.HandleRadius = handleRadius;
        CombinedDrawable.RectDrawable.PointRadius = pointRadius;
        CombinedDrawable.OvalDrawable.HandleRadius = handleRadius;
        CombinedDrawable.OvalDrawable.PointRadius = pointRadius;
        CombinedDrawable.ArrowDrawable.HandleRadius = handleRadius;
        CombinedDrawable.ArrowDrawable.PointRadius = pointRadius;
    }

    private SKPoint ComputeLift()
    {
        float x = SettingsService.Instance.TouchLiftDp.X * handleBaseScale;
        float y = SettingsService.Instance.TouchLiftDp.Y * handleBaseScale;
        float a = -viewRotationDeg * MathF.PI / 180f;
        float cos = MathF.Cos(a), sin = MathF.Sin(a);

        return new SKPoint((x * cos - y * sin) * viewScale, (x * sin + y * cos) * viewScale);
    }

    public void Draw(SKCanvas canvas)
    {
        CombinedDrawable?.Draw(canvas);

        if (DrawMode == DrawMode.Ruler)
            RulerDrawable.Draw(canvas);
    }

    public void DrawWithoutHandles(SKCanvas canvas)
    {
        DrawShapesWithoutHandles(canvas);

        if (DrawMode == DrawMode.Ruler && RulerDrawable.HasPoints)
        {
            bool h = RulerDrawable.DisplayHandles;
            RulerDrawable.DisplayHandles = false;
            RulerDrawable.Draw(canvas);
            RulerDrawable.DisplayHandles = h;
        }
    }

    private void DrawShapesWithoutHandles(SKCanvas canvas)
    {
        if (CombinedDrawable == null)
            return;

        var poly = CombinedDrawable.PolyDrawable;
        var rect = CombinedDrawable.RectDrawable;
        var oval = CombinedDrawable.OvalDrawable;
        var arrow = CombinedDrawable.ArrowDrawable;

        bool polyHandles = poly.DisplayHandles;
        bool rectHandles = rect.DisplayHandles;
        bool ovalHandles = oval.DisplayHandles;
        bool arrowHandles = arrow.DisplayHandles;

        try
        {
            poly.DisplayHandles = false;
            rect.DisplayHandles = false;
            oval.DisplayHandles = false;
            arrow.DisplayHandles = false;

            CombinedDrawable.Draw(canvas);
        }
        finally
        {
            poly.DisplayHandles = polyHandles;
            rect.DisplayHandles = rectHandles;
            oval.DisplayHandles = ovalHandles;
            arrow.DisplayHandles = arrowHandles;
        }
    }

    public void SetStyleScale(float scale)
    {
        if (!float.IsFinite(scale) || scale <= 0f)
            scale = 1f;

        if (CombinedDrawable != null)
        {
            CombinedDrawable.RectDrawable.StyleScale = scale;
            CombinedDrawable.OvalDrawable.StyleScale = scale;
            CombinedDrawable.PolyDrawable.StyleScale = scale;
            CombinedDrawable.ArrowDrawable.StyleScale = scale;
            CombinedDrawable.FreeDrawable.StyleScale = scale;
        }

        RulerDrawable.StyleScale = scale;

        Invalidate();
    }

    public bool OnPressed(SKPoint p)
    {
        pressConsumed = false;
        OnStartInteraction(p);

        bool handled = pressConsumed || (DrawMode switch
        {
            DrawMode.Free => true,
            DrawMode.Poly => activeIndex != null,
            DrawMode.Ruler => activeIndex != null,
            DrawMode.Rect => activeIndex != null || rectDragStart.HasValue || isRotatingRectangle,
            DrawMode.Oval => activeIndex != null || ovalDragStart.HasValue || isRotatingOval,
            DrawMode.Arrow => activeIndex != null || arrowDragStart.HasValue || isRotatingArrow,
            _ => false
        });

        return handled || TryBeginShapeMove(p);
    }

    public void OnMoved(SKPoint p) => OnDragInteraction(p);
    public void OnReleased() => OnEndInteraction();

    public void OnTap(SKPoint p)
    {
        if (DrawMode == DrawMode.Poly &&
            CombinedDrawable?.PolyDrawable is { IsClosed: false } poly)
        {
            poly.Points.Add(p);
            Invalidate();
        }
        else if (DrawMode == DrawMode.Ruler)
        {
            if (RulerDrawable.Points.Count < 2)
            {
                RulerDrawable.Points.Add(p);
                Invalidate();
            }
        }
    }

    public void OnCancel()
    {
        if (moveActivated)
            moveSetCenter?.Invoke(moveStartCenter);

        if (CombinedDrawable is { } d)
        {
            if (rectDragStart.HasValue)
                d.RectDrawable.Reset();

            if (ovalDragStart.HasValue)
                d.OvalDrawable.Reset();

            if (arrowDragStart.HasValue)
                d.ArrowDrawable.Reset();
        }

        OnEndInteraction();
    }

    public float InitialRotation = 0f;
    public float MinX { get; private set; }
    public float MinY { get; private set; }
    public float MaxX { get; private set; }
    public float MaxY { get; private set; }
    public MeasureSettings Measure { get; } = new();

    public bool IsMeasureActive
    {
        get => Measure.IsMeasureActive;
        set { Measure.IsMeasureActive = value; Invalidate(); }
    }

    public float MeasureFactor
    {
        get => Measure.MeasureFactor;
        set
        {
            if (MathF.Abs(Measure.MeasureFactor - value) < 1e-9f) return;
            Measure.MeasureFactor = value;
            if (Measure.IsMeasureActive)
                Invalidate();
        }
    }

    private void ApplyMeasureSettings()
    {
        RulerDrawable.Measure = Measure;

        if (CombinedDrawable == null)
            return;

        CombinedDrawable.PolyDrawable.Measure = Measure;
        CombinedDrawable.RectDrawable.Measure = Measure;
        CombinedDrawable.OvalDrawable.Measure = Measure;
        CombinedDrawable.ArrowDrawable.Measure = Measure;
    }

    private bool TryBeginShapeMove(SKPoint p)
    {
        if (CombinedDrawable is not { } d)
            return false;

        return DrawMode switch
        {
            DrawMode.Rect when d.RectDrawable is { IsDrawn: true, HasContent: true } r =>
                TryBeginShapeMove(p, r.Points, r.Center, r.HandleRadius,
                    r.LineThickness * r.StyleScale,
                    r.IsCloud ? r.CloudRadius * r.StyleScale : 0f,
                    r.DrawGeometry, r.SetCenter),

            DrawMode.Oval when d.OvalDrawable is { IsDrawn: true, HasContent: true } o =>
                TryBeginShapeMove(p, o.GetBoundingCorners(), o.Center, o.HandleRadius,
                    o.LineThickness * o.StyleScale,
                    o.IsCloud ? o.CloudRadius * o.StyleScale : 0f,
                    o.DrawGeometry, o.SetCenter),

            DrawMode.Arrow when d.ArrowDrawable is { IsDrawn: true, HasContent: true } a =>
                TryBeginShapeMove(p, a.BoundingPoints, a.Center, a.HandleRadius,
                    a.LineThickness * a.StyleScale, 0f,
                    a.DrawGeometry, a.SetCenter),

            DrawMode.Poly when d.PolyDrawable is { IsClosed: true, HasContent: true } m =>
                TryBeginShapeMove(p, m.Points, m.Points[0], m.HandleRadius,
                    m.LineThickness * m.StyleScale,
                    m.IsCloud ? m.CloudRadius * m.StyleScale : 0f,
                    m.DrawGeometry, m.CreateMoveAction()),
            _ => false
        };
    }

    private bool TryBeginShapeMove(
        SKPoint p,
        IEnumerable<SKPoint> corners,
        SKPoint center,
        float handleRadius,
        float strokeWidth,
        float cloudRadius,
        Action<SKCanvas> drawGeometry,
        Action<SKPoint> setCenter)
    {
        float left = float.PositiveInfinity;
        float top = float.PositiveInfinity;
        float right = float.NegativeInfinity;
        float bottom = float.NegativeInfinity;

        foreach (var corner in corners)
        {
            left = MathF.Min(left, corner.X);
            top = MathF.Min(top, corner.Y);
            right = MathF.Max(right, corner.X);
            bottom = MathF.Max(bottom, corner.Y);
        }

        float pad = MathF.Max(0f, cloudRadius) + 2f * MathF.Max(0f, strokeWidth);
        var bounds = new SKRect(left - pad, top - pad, right + pad, bottom + pad);

        if (!HitTestShapeHull(p, bounds, drawGeometry))
            return false;

        moveSetCenter = setCenter;
        moveStartPoint = p;
        moveStartCenter = center;
        moveThreshold = handleRadius * 0.25f;
        moveActivated = false;

        DisableViewTransforms();
        return true;
    }

    private static bool HitTestShapeHull(SKPoint p, SKRect bounds, Action<SKCanvas> drawGeometry)
    {
        float longestSide = MathF.Max(bounds.Width, bounds.Height);

        if (!float.IsFinite(longestSide) || longestSide <= 0f || !bounds.Contains(p.X, p.Y))
            return false;

        const int maxBitmapSide = 256;
        const int border = 2;

        float scale = MathF.Min(1f, (maxBitmapSide - 2f * border) / longestSide);
        int width = (int)MathF.Ceiling(bounds.Width * scale) + 2 * border;
        int height = (int)MathF.Ceiling(bounds.Height * scale) + 2 * border;

        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));

        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Translate(border, border);
            canvas.Scale(scale, scale);
            canvas.Translate(-bounds.Left, -bounds.Top);
            drawGeometry(canvas);
            canvas.Flush();
        }

        var hull = BitmapHull.ComputeOpaqueHull(bitmap, alphaThreshold: 32, fallbackToBounds: false);

        if (hull.Length < 3)
            return false;

        using var builder = new SKPathBuilder();
        builder.MoveTo(hull[0]);

        for (int i = 1; i < hull.Length; i++)
            builder.LineTo(hull[i]);

        builder.Close();
        using var path = builder.Detach();

        float x = border + (p.X - bounds.Left) * scale;
        float y = border + (p.Y - bounds.Top) * scale;
        return path.Contains(x, y);
    }

    public void Detach() => IsActive = false;

    public void InitializeDrawing(
                SKColor lineColor,
                SKColor fillColor,
                SKColor textColor,
                float lineThickness,
                string strokeStyle,
                bool isHatchEffect,
                float hatchStrokeWidth,
                float hatchStrokeSpace,
                float hatchRotation,
                float cloudRadius,
                float cloudInciseDeg,
                float rotationAngle = 0f,
                bool forceReset = false)
    {

        if (forceReset || CombinedDrawable == null)
        {
            CombinedDrawable = new CombinedDrawable
            {
                FreeDrawable = new InteractiveFreehandDrawable(),
                PolyDrawable = new InteractivePolylineDrawable(),
                RectDrawable = new InteractiveRectangleDrawable(),
                OvalDrawable = new InteractiveOvalDrawable(),
                ArrowDrawable = new InteractiveArrowDrawable()
            };
        }

        // Freehand
        CombinedDrawable.FreeDrawable.LineColor = lineColor;
        CombinedDrawable.FreeDrawable.LineThickness = lineThickness;

        // Polyline
        var poly = CombinedDrawable.PolyDrawable;
        poly.FillColor = fillColor;
        poly.LineColor = lineColor;
        poly.StrokeStyle = strokeStyle;
        poly.PointColor = SKColor.Parse(SettingsService.Instance.PolyLineHandleColor).WithAlpha(SettingsService.Instance.PolyLineHandleAlpha);
        poly.StartPointColor = SKColor.Parse(SettingsService.Instance.PolyLineStartHandleColor).WithAlpha(SettingsService.Instance.PolyLineHandleAlpha);
        poly.LineThickness = lineThickness;
        poly.IsHatchEffect = isHatchEffect;
        poly.HatchRotation = hatchRotation;
        poly.HatchStrokeWidth = hatchStrokeWidth;
        poly.HatchStrokeSpace = hatchStrokeSpace;
        poly.CloudRadius = cloudRadius;
        poly.CloudInciseDeg = cloudInciseDeg;

        // Rectangle
        var rect = CombinedDrawable.RectDrawable;
        rect.FillColor = fillColor;
        rect.LineColor = lineColor;
        rect.PointColor = SKColor.Parse(SettingsService.Instance.PolyLineHandleColor).WithAlpha(SettingsService.Instance.PolyLineHandleAlpha);
        rect.TextColor = textColor;
        rect.LineThickness = lineThickness;
        rect.StrokeStyle = strokeStyle;
        rect.AllowedAngleDeg = rotationAngle;
        rect.IsHatchEffect = isHatchEffect;
        rect.HatchRotation = hatchRotation;
        rect.HatchStrokeWidth = hatchStrokeWidth;
        rect.HatchStrokeSpace = hatchStrokeSpace;
        rect.CloudRadius = cloudRadius;
        rect.CloudInciseDeg = cloudInciseDeg;

        // Oval
        var oval = CombinedDrawable.OvalDrawable;
        oval.FillColor = fillColor;
        oval.LineColor = lineColor;
        oval.PointColor = SKColor.Parse(SettingsService.Instance.PolyLineHandleColor).WithAlpha(SettingsService.Instance.PolyLineHandleAlpha);
        oval.TextColor = textColor;
        oval.LineThickness = lineThickness;
        oval.StrokeStyle = strokeStyle;
        oval.AllowedAngleDeg = rotationAngle;
        oval.IsHatchEffect = isHatchEffect;
        oval.HatchRotation = hatchRotation;
        oval.HatchStrokeWidth = hatchStrokeWidth;
        oval.HatchStrokeSpace = hatchStrokeSpace;
        oval.CloudRadius = cloudRadius;
        oval.CloudInciseDeg = cloudInciseDeg;

        // Arrow
        var arrow = CombinedDrawable.ArrowDrawable;
        arrow.FillColor = fillColor;
        arrow.LineColor = lineColor;
        arrow.PointColor = SKColor.Parse(SettingsService.Instance.PolyLineHandleColor).WithAlpha(SettingsService.Instance.PolyLineHandleAlpha);
        arrow.LineThickness = lineThickness;
        arrow.StrokeStyle = strokeStyle;
        arrow.AllowedAngleDeg = rotationAngle;
        arrow.IsHatchEffect = isHatchEffect;
        arrow.HatchRotation = hatchRotation;
        arrow.HatchStrokeWidth = hatchStrokeWidth;
        arrow.HatchStrokeSpace = hatchStrokeSpace;

        ApplyHandleScale();
        ApplyMeasureSettings();
        Invalidate();
    }

    private void OnStartInteraction(SKPoint p)
    {
        isLiftActive = false;
        touchLift = SKPoint.Empty;

        if (CombinedDrawable == null) return;

        if (DrawMode == DrawMode.Poly)
        {
            var poly = CombinedDrawable.PolyDrawable;
            int? pointIndex = poly.FindPointIndex(p.X, p.Y);
            var now = DateTime.Now;

            // Doppeltipp auf Punkt -> löschen
            if (pointIndex.HasValue && lastClickTime.HasValue &&
                (now - lastClickTime.Value).TotalMilliseconds <= SettingsService.Instance.DoubleClickThresholdMs &&
                lastClickPosition.HasValue &&
                Distance(p, lastClickPosition.Value) <= poly.HandleRadius)
            {
                DeletePointAt(p);
                lastClickTime = null;
                lastClickPosition = null;
                pressConsumed = true;
                Invalidate();
                return;
            }
            lastClickTime = pointIndex.HasValue ? now : null;
            lastClickPosition = pointIndex.HasValue ? p : null;

            // Tipp auf Startpunkt -> schliessen
            if (!poly.IsClosed && poly.Points.Count > 2 && Distance(p, poly.Points[0]) <= poly.HandleRadius)
            {
                poly.TryClosePolygon(p.X, p.Y);
                pressConsumed = true;
                Invalidate();
                return;
            }

            // Punkt greifen
            activeIndex = pointIndex;
            if (activeIndex != null)
                poly.IsResizing = true;

            Invalidate();
        }
        else if (DrawMode == DrawMode.Free)
        {
            var free = CombinedDrawable.FreeDrawable;
            free.StartStroke();
            free.AddPoint(p);
            Invalidate();
            DisableViewTransforms();
        }
        else if (DrawMode == DrawMode.Rect)
        {
            var rect = CombinedDrawable.RectDrawable;

            if (rect == null) return;

            if (!rect.IsDrawn)
            {
                rect.AllowedAngleDeg = 0f;
                rectDragStart = p;
                DisableViewTransforms();
            }
            else if (rect.IsOverRotationHandle(p))
            {
                isRotatingRectangle = true;
                DisableViewTransforms();
            }
            else
            {
                activeIndex = rect.FindPointIndex(p.X, p.Y);
                if (activeIndex != null)
                {
                    rectResizeAnchor = rect.GetOppositePoint(activeIndex.Value);
                    rect.IsResizing = true;
                    DisableViewTransforms();
                }
            }
            Invalidate();
        }
        else if (DrawMode == DrawMode.Oval)
        {
            var oval = CombinedDrawable.OvalDrawable;

            if (oval == null) return;

            if (!oval.IsDrawn)
            {
                oval.AllowedAngleDeg = 0f;
                ovalDragStart = p;
                DisableViewTransforms();
            }
            else if (oval.IsOverRotationHandle(p))
            {
                isRotatingOval = true;
                DisableViewTransforms();
            }
            else
            {
                activeIndex = oval.FindPointIndex(p.X, p.Y);
                if (activeIndex != null)
                {
                    ovalResizeAnchor = oval.GetOppositePoint(activeIndex.Value);
                    DisableViewTransforms();
                }
            }
            Invalidate();
        }
        else if (DrawMode == DrawMode.Arrow)
        {
            var arrow = CombinedDrawable.ArrowDrawable;

            if (arrow == null) return;

            if (!arrow.IsDrawn)
            {
                arrow.AllowedAngleDeg = 0f;
                arrowDragStart = p;
                DisableViewTransforms();
            }
            else if (arrow.IsOverRotationHandle(p))
            {
                isRotatingArrow = true;
                DisableViewTransforms();
            }
            else
            {
                activeIndex = arrow.FindPointIndex(p.X, p.Y);
                if (activeIndex != null)
                {
                    if (activeIndex < 4)
                        arrowResizeAnchor = arrow.GetOppositePoint(activeIndex.Value);
                    DisableViewTransforms();
                }
            }
            Invalidate();
        }
        else if (DrawMode == DrawMode.Ruler)
        {
            activeIndex = RulerDrawable.FindPointIndex(p.X, p.Y);

            if (activeIndex != null)
                DisableViewTransforms();

            Invalidate();
        }
    }

    private void OnDragInteraction(SKPoint p)
    {
        if (CombinedDrawable == null) return;

        if (moveSetCenter is { } setCenter)
        {
            if (!moveActivated && Distance(moveStartPoint, p) < moveThreshold)
                return;

            moveActivated = true;
            ActiveHandle = null;

            setCenter(new SKPoint(
                moveStartCenter.X + (p.X - moveStartPoint.X),
                moveStartCenter.Y + (p.Y - moveStartPoint.Y)));

            Invalidate();
            return;
        }

        // Beim ersten Move eines Handle-Drags einmalig nach oben springen
        SKPoint h = p;

        if (SettingsService.Instance.IsMoveOffsetEnabled && IsHandleDrag())
        {
            if (!isLiftActive)
            {
                touchLift = ComputeLift();
                isLiftActive = true;
            }

            h = new SKPoint(p.X + touchLift.X, p.Y + touchLift.Y);
        }

        bool isCreatingShape = DrawMode switch
        {
            DrawMode.Rect => rectDragStart.HasValue,
            DrawMode.Oval => ovalDragStart.HasValue,
            DrawMode.Arrow => arrowDragStart.HasValue,
            _ => false
        };

        ActiveHandle = IsHandleDrag() ? h : isCreatingShape ? p : null;

        if (DrawMode == DrawMode.Poly && activeIndex != null)
            CombinedDrawable.PolyDrawable.Points[(int)activeIndex] = h;
        else if (DrawMode == DrawMode.Ruler && activeIndex != null)
            RulerDrawable.Points[(int)activeIndex] = h;
        else if (DrawMode == DrawMode.Free)
            CombinedDrawable.FreeDrawable.AddPoint(p);
        else if (DrawMode == DrawMode.Rect)
        {
            var rect = CombinedDrawable.RectDrawable;
            if (rect == null) return;

            if (isRotatingRectangle)
                rect.SetRotationFromPoint(p);
            else if (activeIndex != null && rectResizeAnchor.HasValue)
                rect.SetFromDrag(rectResizeAnchor.Value, h);
            else if (rectDragStart.HasValue)
                rect.SetFromDrag(rectDragStart.Value, p);
        }
        else if (DrawMode == DrawMode.Oval)
        {
            var oval = CombinedDrawable.OvalDrawable;
            if (oval == null) return;

            if (isRotatingOval)
                oval.SetRotationFromPoint(p);
            else if (activeIndex != null)
                oval.ResizeFromHandle(activeIndex.Value, h);
            else if (ovalDragStart.HasValue)
                oval.SetFromDrag(ovalDragStart.Value, p);
        }
        else if (DrawMode == DrawMode.Arrow)
        {
            var arrow = CombinedDrawable.ArrowDrawable;
            if (arrow == null) return;

            if (isRotatingArrow)
                arrow.SetRotationFromPoint(p);
            else if (activeIndex == 4)
                arrow.UpdateShape(h);
            else if (activeIndex != null && arrowResizeAnchor.HasValue)
                arrow.SetFromDrag(arrowResizeAnchor.Value, h);
            else if (arrowDragStart.HasValue)
                arrow.SetFromDrag(arrowDragStart.Value, p);
        }

        Invalidate();
    }

    private void OnEndInteraction()
    {
        ActiveHandle = null;

        moveSetCenter = null;
        moveActivated = false;

        if (DrawMode == DrawMode.Poly)
        {
            if (CombinedDrawable?.PolyDrawable is { } poly)
                poly.IsResizing = false;
            activeIndex = null;
        }
        else if (DrawMode == DrawMode.Free)
            CombinedDrawable?.FreeDrawable.EndStroke();
        else if (DrawMode == DrawMode.Rect)
        {
            var rect = CombinedDrawable?.RectDrawable;

            rect?.IsResizing = false;

            if (rect is { IsDrawn: false })
                rect.IsDrawn = rect.HasContent;

            rectResizeAnchor = null;
            activeIndex = null;
            isRotatingRectangle = false;
            rectDragStart = null;
        }
        else if (DrawMode == DrawMode.Oval)
        {
            var oval = CombinedDrawable?.OvalDrawable;

            if (oval is { IsDrawn: false })
                oval.IsDrawn = oval.HasContent;

            ovalResizeAnchor = null;
            activeIndex = null;
            isRotatingOval = false;
            ovalDragStart = null;
        }
        else if (DrawMode == DrawMode.Arrow)
        {
            var arrow = CombinedDrawable?.ArrowDrawable;

            if (arrow is { IsDrawn: false })
                arrow.IsDrawn = arrow.HasContent;

            arrowResizeAnchor = null;
            activeIndex = null;
            isRotatingArrow = false;
            arrowDragStart = null;
        }
        else if (DrawMode == DrawMode.Ruler)
        {
            activeIndex = null;
        }

        isLiftActive = false;
        touchLift = SKPoint.Empty;
        EnableViewTransforms();

        Invalidate();
    }

    private void EnableViewTransforms()
    {
        transformVm.IsPanningEnabled = true;
        transformVm.IsPinchingEnabled = true;
        transformVm.IsRotatingEnabled = true;
    }

    private void DisableViewTransforms()
    {
        transformVm.IsPanningEnabled = false;
        transformVm.IsPinchingEnabled = false;
        transformVm.IsRotatingEnabled = false;
    }

    private void DeletePointAt(SKPoint p)
    {
        var poly = CombinedDrawable?.PolyDrawable;
        if (poly == null) return;

        for (int i = 0; i < poly.Points.Count; i++)
        {
            if (Distance(p, poly.Points[i]) <= poly.HandleRadius)
            {
                poly.Points.RemoveAt(i);
                if (poly.Points.Count <= 2)
                    poly.Reset();
                return;
            }
        }
    }

    public void UpdateDrawingStyles(SKColor lineColor, SKColor fillColor, SKColor textColor, float lineWidth, string strokeStyle, bool isHatchEffect, float hatchStrokeWidth, float hatchStrokeSpace, float hatchRotation, float cloudRadius, float cloudInciseDeg)
    {
        if (CombinedDrawable == null) return;

        // Freehand aktualisieren
        var free = CombinedDrawable.FreeDrawable;
        if (free != null)
        {
            free.LineColor = lineColor;
            free.LineThickness = lineWidth;
        }

        // Polyline aktualisieren
        var poly = CombinedDrawable.PolyDrawable;
        if (poly != null)
        {
            poly.LineColor = lineColor;
            poly.FillColor = fillColor;
            poly.LineThickness = lineWidth;
            poly.StrokeStyle = strokeStyle;
            poly.CloudRadius = cloudRadius;
            poly.CloudInciseDeg = cloudInciseDeg;
            poly.IsHatchEffect = isHatchEffect;
            poly.HatchRotation = hatchRotation;
            poly.HatchStrokeWidth = hatchStrokeWidth;
            poly.HatchStrokeSpace = hatchStrokeSpace;
        }

        // Rectangle aktualisieren
        var rect = CombinedDrawable.RectDrawable;
        if (rect != null)
        {
            rect.LineColor = lineColor;
            rect.FillColor = fillColor;
            rect.TextColor = textColor;
            rect.LineThickness = lineWidth;
            rect.StrokeStyle = strokeStyle;
            rect.CloudRadius = cloudRadius;
            rect.CloudInciseDeg = cloudInciseDeg;
            rect.IsHatchEffect = isHatchEffect;
            rect.HatchRotation = hatchRotation;
            rect.HatchStrokeWidth = hatchStrokeWidth;
            rect.HatchStrokeSpace = hatchStrokeSpace;
        }

        // Oval aktualisieren
        var oval = CombinedDrawable.OvalDrawable;
        if (oval != null)
        {
            oval.LineColor = lineColor;
            oval.FillColor = fillColor;
            oval.TextColor = textColor;
            oval.LineThickness = lineWidth;
            oval.StrokeStyle = strokeStyle;
            oval.CloudRadius = cloudRadius;
            oval.CloudInciseDeg = cloudInciseDeg;
            oval.IsHatchEffect = isHatchEffect;
            oval.HatchRotation = hatchRotation;
            oval.HatchStrokeWidth = hatchStrokeWidth;
            oval.HatchStrokeSpace = hatchStrokeSpace;
        }

        // Arrow aktualisieren
        var arrow = CombinedDrawable.ArrowDrawable;
        if (arrow != null)
        {
            arrow.LineColor = lineColor;
            arrow.FillColor = fillColor;
            arrow.LineThickness = lineWidth;
            arrow.StrokeStyle = strokeStyle;
            arrow.IsHatchEffect = isHatchEffect;
            arrow.HatchRotation = hatchRotation;
            arrow.HatchStrokeWidth = hatchStrokeWidth;
            arrow.HatchStrokeSpace = hatchStrokeSpace;
        }

        Invalidate();
    }

    private static float Distance(SKPoint a, SKPoint b)
        => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    public bool IsEmpty()
    {
        if (CombinedDrawable == null)
            return true;

        bool polyEmpty =
            CombinedDrawable.PolyDrawable == null ||
            !CombinedDrawable.PolyDrawable.HasContent;

        bool freeEmpty =
            CombinedDrawable.FreeDrawable == null ||
            CombinedDrawable.FreeDrawable.Points.Count == 0;

        bool rectEmpty =
            CombinedDrawable.RectDrawable == null ||
            !CombinedDrawable.RectDrawable.HasContent;

        bool ovalEmpty =
            CombinedDrawable.OvalDrawable == null ||
            !CombinedDrawable.OvalDrawable.HasContent;

        bool arrowEmpty =
            CombinedDrawable.ArrowDrawable == null ||
            !CombinedDrawable.ArrowDrawable.HasContent;

        return polyEmpty && freeEmpty && rectEmpty && ovalEmpty && arrowEmpty;
    }

    public void Reset()
    {
        CombinedDrawable?.Reset();
        Invalidate();
    }

    public void SaveToFile(string path)
    {
        if (CombinedDrawable == null)
            return;

        DrawingPersistenceService.Save(path, CombinedDrawable, 0f);
    }

    public void LoadFromFile(string path, SKPoint position)
    {
        CombinedDrawable ??= new CombinedDrawable
        {
            FreeDrawable = new InteractiveFreehandDrawable(),
            PolyDrawable = new InteractivePolylineDrawable(),
            RectDrawable = new InteractiveRectangleDrawable(),
            OvalDrawable = new InteractiveOvalDrawable(),
            ArrowDrawable = new InteractiveArrowDrawable()
        };

        // Wir laden das DTO und befüllen das CombinedDrawable
        var dto = DrawingPersistenceService.Load(path, CombinedDrawable, position, this);
        ApplyMeasureSettings();
        ApplyHandleScale();

        if (dto != null)
        {
            InitialRotation = dto.InitialRotation;
            LoadedStyle = dto.Style;

            if (dto.Rect != null)
                DrawMode = DrawMode.Rect;
            else if (dto.Oval != null)
                DrawMode = DrawMode.Oval;
            else if (dto.Poly != null)
                DrawMode = DrawMode.Poly;
            else if (dto.Arrow != null)
                DrawMode = DrawMode.Arrow;
            else if (dto.Free != null)
                DrawMode = DrawMode.Free;
            else
                DrawMode = DrawMode.None;
        }
        else
            DrawMode = DrawMode.None;

        HideAllHandles();
        UpdateHandleVisibility();
        Invalidate();
    }

    private void HideAllHandles()
    {
        if (CombinedDrawable == null) return;

        CombinedDrawable.PolyDrawable?.DisplayHandles = false;
        CombinedDrawable.RectDrawable?.DisplayHandles = false;
        CombinedDrawable.OvalDrawable?.DisplayHandles = false;
        CombinedDrawable.ArrowDrawable?.DisplayHandles = false;
    }

    private void UpdateHandleVisibility()
    {
        if (CombinedDrawable == null) return;

        // Nur die Handles des aktiven Modus einblenden
        CombinedDrawable.RectDrawable.DisplayHandles = (DrawMode == DrawMode.Rect);
        CombinedDrawable.OvalDrawable.DisplayHandles = (DrawMode == DrawMode.Oval);
        CombinedDrawable.PolyDrawable.DisplayHandles = (DrawMode == DrawMode.Poly);
        CombinedDrawable.ArrowDrawable.DisplayHandles = (DrawMode == DrawMode.Arrow);
    }

    public SKRect? CalculatePlanBoundingBox()
    {
        if (CombinedDrawable == null)
            return null;

        SKRect? result = null;

        // Fügt Punkte hinzu und erweitert die Box um "pad" in alle Richtungen
        void Add(IEnumerable<SKPoint> pts, float pad)
        {
            bool any = false;
            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;

            foreach (var p in pts)
            {
                any = true;
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
            }
            if (!any) return;

            var r = new SKRect(minX - pad, minY - pad, maxX + pad, maxY + pad);
            result = result is { } cur ? SKRect.Union(cur, r) : r;
        }

        // Rand für Formen mit optionaler Wolkenkontur
        float Pad(bool isCloud, float cloudRadius, float lineThickness)
        {
            float stroke = lineThickness / 2f;

            return isCloud
                ? cloudRadius + stroke
                : stroke;
        }

        var poly = CombinedDrawable.PolyDrawable;
        if (poly?.HasPoints == true)
            Add(poly.Points, Pad(poly.IsCloud, poly.CloudRadius, poly.LineThickness));

        var free = CombinedDrawable.FreeDrawable;
        if (free?.HasContent == true)
            Add(free.Points.SelectMany(s => s), free.LineThickness / 2f);

        var rect = CombinedDrawable.RectDrawable;
        if (rect?.HasContent == true)
            Add(rect.Points, Pad(rect.IsCloud, rect.CloudRadius, rect.LineThickness));

        var oval = CombinedDrawable.OvalDrawable;
        if (oval?.HasContent == true)
            Add(oval.GetBoundingCorners(), Pad(oval.IsCloud, oval.CloudRadius, oval.LineThickness));

        var arrow = CombinedDrawable.ArrowDrawable;
        if (arrow?.HasContent == true)
            Add(arrow.Points, arrow.LineThickness / 2f);

        return result;
    }

    public void RenderForExport(SKCanvas canvas)
    {
        if (CombinedDrawable == null)
            return;

        var poly = CombinedDrawable.PolyDrawable;
        var rect = CombinedDrawable.RectDrawable;
        bool polyResizing = poly.IsResizing;
        bool rectResizing = rect.IsResizing;

        try
        {
            poly.IsResizing = false;
            rect.IsResizing = false;

            DrawWithoutHandles(canvas);
        }
        finally
        {
            poly.IsResizing = polyResizing;
            rect.IsResizing = rectResizing;
        }
    }

    public void Dispose()
    {
        Detach();
        GC.SuppressFinalize(this);
    }
}

using SkiaSharp;

namespace SnapDoc.Controls;

internal static class BitmapHull
{
    /// <summary>
    /// Konvexe Hülle aller sichtbaren Pixel (Alpha >= Schwelle) in Bitmap-Koordinaten.
    /// Pro Zeile werden nur der linke und rechte Randpixel berücksichtigt -> schnell.
    /// </summary>
    internal static SKPoint[] ComputeOpaqueHull(SKBitmap bmp, byte alphaThreshold = 128, bool fallbackToBounds = true)
    {
        int w = bmp.Width, h = bmp.Height;
        var points = new List<SKPoint>(h * 4);
        bool fast = bmp.BytesPerPixel == 4 && (bmp.ColorType == SKColorType.Rgba8888 || bmp.ColorType == SKColorType.Bgra8888);
        ReadOnlySpan<byte> pixels = fast ? bmp.GetPixelSpan() : default;
        int rowBytes = bmp.RowBytes;

        for (int y = 0; y < h; y++)
        {
            int l = -1;
            for (int x = 0; x < w; x++)
                if (AlphaAt(bmp, pixels, fast, rowBytes, x, y) >= alphaThreshold) { l = x; break; }
            if (l < 0) continue;

            int r = l;
            for (int x = w - 1; x > l; x--)
                if (AlphaAt(bmp, pixels, fast, rowBytes, x, y) >= alphaThreshold) { r = x; break; }

            // Pixelkanten statt Pixelmitten -> Umriss liegt exakt auf dem sichtbaren Rand
            points.Add(new SKPoint(l, y));
            points.Add(new SKPoint(l, y + 1));
            points.Add(new SKPoint(r + 1, y));
            points.Add(new SKPoint(r + 1, y + 1));
        }

        // Komplett transparent -> Bitmap-Rechteck als Fallback
        if (points.Count == 0)
            return fallbackToBounds ? [new(0, 0), new(w, 0), new(w, h), new(0, h)] : [];
        return ConvexHull(points);
    }

    private static byte AlphaAt(SKBitmap bmp, ReadOnlySpan<byte> pixels, bool fast, int rowBytes, int x, int y)
        => fast ? pixels[y * rowBytes + x * 4 + 3] : bmp.GetPixel(x, y).Alpha;

    /// <summary>Andrew's Monotone Chain - liefert die Hülle im Uhrzeigersinn ohne Duplikate.</summary>
    private static SKPoint[] ConvexHull(List<SKPoint> pts)
    {
        pts.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));

        static float Cross(SKPoint o, SKPoint a, SKPoint b)
            => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);

        var hull = new SKPoint[pts.Count * 2];
        int k = 0;

        for (int i = 0; i < pts.Count; i++)
        {
            while (k >= 2 && Cross(hull[k - 2], hull[k - 1], pts[i]) <= 0) k--;
            hull[k++] = pts[i];
        }

        for (int i = pts.Count - 2, lower = k + 1; i >= 0; i--)
        {
            while (k >= lower && Cross(hull[k - 2], hull[k - 1], pts[i]) <= 0) k--;
            hull[k++] = pts[i];
        }

        return hull[..Math.Max(1, k - 1)];
    }
}

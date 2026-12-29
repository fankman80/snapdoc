﻿#nullable disable
using SkiaSharp;
using CommunityToolkit.Maui.Alerts;
using SnapDoc.Resources.Languages;
using SnapDoc.Services;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using SnapDoc.Models;
using SnapDoc.Services.Cloud;

namespace SnapDoc;

public class Helper
{
#if ANDROID
    /// <summary>
    /// Setzt die Farbe der Tasten in der Navigationsleiste.
    /// light = true → dunkle Tasten (für hellen Hintergrund),
    /// light = false → helle Tasten (für dunklen Hintergrund).
    /// </summary>
    public static void SetLightNavigationBarIcons(bool light)
    {
        var window = Platform.CurrentActivity?.Window;
        var decorView = window?.DecorView;
        if (window is null || decorView is null)
            return;

        var controller = AndroidX.Core.View.WindowCompat.GetInsetsController(window, decorView);
        if (controller is null)
            return;

        controller.AppearanceLightNavigationBars = light;
    }

    /// <summary>
    /// Tastenfarbe der Navigationsleiste passend zum Seitenhintergrund:
    /// dunkler Hintergrund → helle Tasten, heller Hintergrund → dunkle Tasten.
    /// Ohne eigenen Hintergrund entscheidet das Theme.
    /// </summary>
    public static void UpdateNavigationBarIcons(Page page)
    {
        bool isDarkTheme = Application.Current?.RequestedTheme == AppTheme.Dark;
        var background = page?.BackgroundColor;

        bool isDarkBackground = background is null || background.Alpha < 0.5f
            ? isDarkTheme
            : background.GetLuminosity() < 0.5f;

        SetLightNavigationBarIcons(!isDarkBackground);
    }
#endif

    public static void PackDirectory(string sourceDirectory, string destinationZipFile)
    {
        if (!Directory.Exists(sourceDirectory))
            throw new DirectoryNotFoundException($"Das Quellverzeichnis '{sourceDirectory}' wurde nicht gefunden.");

        if (File.Exists(destinationZipFile))
            File.Delete(destinationZipFile);

        ZipFile.CreateFromDirectory(sourceDirectory, destinationZipFile, CompressionLevel.Optimal, includeBaseDirectory: true);
    }

    public static void UnpackDirectory(string zipFilePath, string extractPath)
    {
        if (!File.Exists(zipFilePath))
            throw new FileNotFoundException($"Die Zip-Datei '{zipFilePath}' wurde nicht gefunden.");

        ZipFile.ExtractToDirectory(zipFilePath, extractPath);
    }

    public static async Task CopyFileFromResourcesAsync(string fileName, string destinationPath)
    {
        using var stream = await FileSystem.OpenAppPackageFileAsync(fileName);

        if (stream == null) return;

        using var fileStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write);
        await stream.CopyToAsync(fileStream);
    }

    public static List<IconItem> LoadIconItems(string filePath, out List<string> allCategories, string category = null)
    {
        var iconItems = new List<IconItem>();
        var categories = new HashSet<string>();
        category ??= AppResources.alle_icons;

        try
        {
            categories.Add(AppResources.alle_icons);
            XDocument doc = XDocument.Load(filePath);
            foreach (var itemElement in doc.Descendants("Item"))
            {
                // Erfasse alle Kategorien
                var categoryValue = itemElement.Element("Category")?.Value ?? string.Empty;
                if (!string.IsNullOrEmpty(categoryValue))
                    categories.Add(categoryValue);

                // Wenn eine Kategorie zum Filtern übergeben wurde
                if (category != AppResources.alle_icons && !categoryValue.Equals(category, StringComparison.OrdinalIgnoreCase))
                    continue;

                var fileName = itemElement.Element("FileName")?.Value ?? string.Empty;
                var iconItem = new IconItem(
                    fileName,
                    itemElement.Element("Description")?.Value ?? string.Empty,
                    new Point(
                        double.Parse(itemElement.Element("AnchorPoint")?.Attribute("X")?.Value ?? "0.0", CultureInfo.InvariantCulture),
                        double.Parse(itemElement.Element("AnchorPoint")?.Attribute("Y")?.Value ?? "0.0", CultureInfo.InvariantCulture)),
                    new Size(
                        double.Parse(itemElement.Element("Size")?.Attribute("Width")?.Value ?? "0", CultureInfo.InvariantCulture),
                        double.Parse(itemElement.Element("Size")?.Attribute("Height")?.Value ?? "0", CultureInfo.InvariantCulture)),
                    bool.Parse(itemElement.Element("RotationLocked")?.Value ?? "false"),
                    bool.Parse(itemElement.Element("AutoScaleLocked")?.Value ?? "false"),
                    bool.Parse(itemElement.Element("CustomIcon")?.Value ?? "false"),
                    new SKColor(
                        byte.Parse(itemElement.Element("Color")?.Attribute("Red")?.Value ?? "0"),
                        byte.Parse(itemElement.Element("Color")?.Attribute("Green")?.Value ?? "0"),
                        byte.Parse(itemElement.Element("Color")?.Attribute("Blue")?.Value ?? "0")),
                    double.Parse(itemElement.Element("Scale")?.Value ?? "1.0", CultureInfo.InvariantCulture),
                    itemElement.Element("Category")?.Value ?? string.Empty,
                    SettingsService.Instance.DefaultPinIcon == fileName
                );

                iconItems.Add(iconItem);
            }
        }
        catch (Exception ex)
        {
			_ = Snackbar.Make($"Fehler in der Icon-Datenbank. {ex.Message}", actionButtonText: AppResources.ok).Show();
        }

        allCategories = [.. categories];
        return iconItems;
    }

    public static void UpdateIconItem(string filePath, IconItem updatedIconItem)
    {
        try
        {
            XDocument doc = XDocument.Load(filePath);
            var itemElement = doc.Descendants("Item")
                .FirstOrDefault(x => x.Element("FileName")?.Value == updatedIconItem.FileName);

            if (itemElement != null)
            {
                // Update values
                itemElement.Element("Description").Value = updatedIconItem.DisplayName;
                itemElement.Element("AnchorPoint").SetAttributeValue("X", updatedIconItem.AnchorPoint.X.ToString(CultureInfo.InvariantCulture));
                itemElement.Element("AnchorPoint").SetAttributeValue("Y", updatedIconItem.AnchorPoint.Y.ToString(CultureInfo.InvariantCulture));
                itemElement.Element("Size").SetAttributeValue("Width", updatedIconItem.IconSize.Width.ToString());
                itemElement.Element("Size").SetAttributeValue("Height", updatedIconItem.IconSize.Height.ToString());
                itemElement.Element("RotationLocked").Value = updatedIconItem.IsRotationLocked.ToString();
                itemElement.Element("AutoScaleLocked").Value = updatedIconItem.IsAutoScaleLocked.ToString();
                itemElement.Element("CustomIcon").Value = updatedIconItem.IsCustomIcon.ToString();
                itemElement.Element("Color").SetAttributeValue("Red", updatedIconItem.PinColor.Red.ToString());
                itemElement.Element("Color").SetAttributeValue("Green", updatedIconItem.PinColor.Green.ToString());
                itemElement.Element("Color").SetAttributeValue("Blue", updatedIconItem.PinColor.Blue.ToString());
                itemElement.Element("Scale").Value = updatedIconItem.IconScale.ToString(CultureInfo.InvariantCulture);
                itemElement.Element("Category").Value = updatedIconItem.Category;
            }
            else
            {
                // Add new item if not found
                doc.Root.Add(new XElement("Item",
                    new XElement("FileName", updatedIconItem.FileName),
                    new XElement("Description", updatedIconItem.DisplayName),
                    new XElement("AnchorPoint",
                        new XAttribute("X", updatedIconItem.AnchorPoint.X),
                        new XAttribute("Y", updatedIconItem.AnchorPoint.Y)),
                    new XElement("Size",
                        new XAttribute("Width", updatedIconItem.IconSize.Width),
                        new XAttribute("Height", updatedIconItem.IconSize.Height)),
                    new XElement("RotationLocked", updatedIconItem.IsRotationLocked),
                    new XElement("AutoScaleLocked", updatedIconItem.IsAutoScaleLocked),
                    new XElement("CustomIcon", updatedIconItem.IsCustomIcon),
                    new XElement("Color",
                        new XAttribute("Red", updatedIconItem.PinColor.Red),
                        new XAttribute("Green", updatedIconItem.PinColor.Green),
                        new XAttribute("Blue", updatedIconItem.PinColor.Blue)),
                    new XElement("Scale", updatedIconItem.IconScale),
                    new XElement("Category", updatedIconItem.Category)
                ));
            }

            // Save the changes back to the file
            doc.Save(filePath);
        }
        catch (Exception ex)
        {
            Console.WriteLine("Error writing to the XML file: " + ex.Message);
        }
    }

    public static void DeleteIconItem(string filePath, string fileName)
    {
        try
        {
            // XML-Datei laden
            XDocument doc = XDocument.Load(filePath);

            // Element finden, das gelöscht werden soll
            var itemElement = doc.Descendants("Item")
                .FirstOrDefault(x => x.Element("FileName")?.Value == fileName);

            if (itemElement != null)
            {
                // Element löschen
                itemElement.Remove();

                // Änderungen zurück in die Datei speichern
                doc.Save(filePath);

                Console.WriteLine($"Item mit FileName '{fileName}' wurde erfolgreich gelöscht.");
            }
            else
            {
                Console.WriteLine($"Kein Item mit FileName '{fileName}' gefunden.");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("Fehler beim Löschen des Items in der XML-Datei: " + ex.Message);
        }
    }

    public static void BitmapResizer(string sourcePath, string destinationPath, int maxDimension, int quality = 90)
    {
        if (!File.Exists(sourcePath)) return;

        using var inputStream = File.OpenRead(sourcePath);
        using var codec = SKCodec.Create(inputStream);
        if (codec == null) return;

        int originalWidth = codec.Info.Width;
        int originalHeight = codec.Info.Height;

        if (originalWidth <= maxDimension && originalHeight <= maxDimension)
        {
            inputStream.Dispose();
            File.Copy(sourcePath, destinationPath, overwrite: true);
            return;
        }

        double ratio = (double)maxDimension / Math.Max(originalWidth, originalHeight);
        int newWidth = Math.Max(1, (int)(originalWidth * ratio));
        int newHeight = Math.Max(1, (int)(originalHeight * ratio));
        SKSizeI supportedSize = codec.GetScaledDimensions((float)ratio);
        var decodeInfo = new SKImageInfo(supportedSize.Width, supportedSize.Height, codec.Info.ColorType, codec.Info.AlphaType);

        using var inputBitmap = SKBitmap.Decode(codec, decodeInfo);
        if (inputBitmap == null) return;

        using var resizedBitmap = new SKBitmap(newWidth, newHeight, inputBitmap.ColorType, inputBitmap.AlphaType);
        using var canvas = new SKCanvas(resizedBitmap);
        var samplingOptions = new SKSamplingOptions(SKCubicResampler.Mitchell);
        canvas.DrawBitmap(inputBitmap, new SKRect(0, 0, newWidth, newHeight), samplingOptions);

        using var image = SKImage.FromBitmap(resizedBitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, quality);
        using var outputStream = File.Create(destinationPath);
        data.SaveTo(outputStream);
    }

    private static readonly HttpClient _httpClient = new();
    public static async Task<(double E, double N, double? BesselAltitude)> Wgs84ToLv95Async(double latitude, double longitude, double? ellipsoidalAltitude = null)
    {
        string url = FormattableString.Invariant($"https://geodesy.geo.admin.ch/reframe/wgs84tolv95?easting={longitude:R}&northing={latitude:R}&format=json");
        bool useHeight = ellipsoidalAltitude is double height && double.IsFinite(height);

        if (useHeight)
            url += FormattableString.Invariant($"&altitude={ellipsoidalAltitude.Value:R}");

        try
        {
            using var response = await _httpClient.GetAsync(url);
            response.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = doc.RootElement;

            double e = ReadCoordinate(root, "easting");
            double n = ReadCoordinate(root, "northing");
            double? besselAltitude = useHeight ? ReadCoordinate(root, "altitude") : null;

            System.Diagnostics.Debug.WriteLine(useHeight ? "[Geo] REFRAME 3D erfolgreich." : "[Geo] REFRAME 2D erfolgreich.");

            return (e, n, besselAltitude);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            System.Diagnostics.Debug.WriteLine($"[Geo] REFRAME fehlgeschlagen: {ex.GetType().Name}. Offline-Näherung verwendet.");
            var (e, n) = Wgs84ToLv95Approx(latitude, longitude);
            return (e, n, null);
        }

        static double ReadCoordinate(JsonElement root, string name)
        {
            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty(name, out var property))
            {
                double value;
                bool parsed = property.ValueKind switch
                {
                    JsonValueKind.Number => property.TryGetDouble(out value),
                    JsonValueKind.String => double.TryParse(property.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value),
                    _ => double.TryParse(null as string, out value)
                };

                if (parsed && double.IsFinite(value))
                    return value;
            }
            throw new JsonException($"REFRAME lieferte keinen gültigen Wert für '{name}'.");
        }
    }

    // Näherungsformel von Dupraz/Marti (swisstopo 1999) – Genauigkeit ~1 m
    public static (double E, double N) Wgs84ToLv95Approx(double latitude, double longitude)
    {
        // Schritt 1: Umrechnung in Sexagesimalsekunden
        double latSec = latitude * 3600.0;
        double lonSec = longitude * 3600.0;

        // Schritt 2: Hilfsgrössen (Differenz zu Bern in 10000")
        double latAux = (latSec - 169028.66) / 10000.0;
        double lonAux = (lonSec - 26782.5) / 10000.0;

        // Schritt 3: LV95 berechnen (nach swisstopo-Dokument)
        double e = 2600072.37
                   + 211455.93 * lonAux
                   - 10938.51 * lonAux * latAux
                   - 0.36 * lonAux * latAux * latAux
                   - 44.54 * Math.Pow(lonAux, 3);

        double n = 1200147.07
                   + 308807.95 * latAux
                   + 3745.25 * lonAux * lonAux
                   + 76.63 * latAux * latAux
                   - 194.56 * lonAux * lonAux * latAux
                   + 119.79 * Math.Pow(latAux, 3);

        return (e, n);
    }

    // Hilfsmethoden für Rotation
    public static double SliderToRotation(double sliderValue)
    {
        if (sliderValue >= 0)
            return sliderValue;

        return 360 + sliderValue;
    }

    public static double ToSliderValue(double angle)
    {
        angle %= 360;
        if (angle < 0)
            angle += 360;

        if (angle > 180)
            return angle - 360;

        return angle;
    }

    public static double NormalizeAngle360(double angle)
    {
        angle %= 360;
        if (angle < 0)
            angle += 360;
        return angle;
    }

    public static class IconLookup
    {
        private static readonly Dictionary<string, IconItem> _icons = [with(StringComparer.OrdinalIgnoreCase)];
        private static readonly Lock _lock = new();
        private static IconItem _fallback;

        // Lädt die Icon-Liste komplett neu.
        public static void Initialize(IEnumerable<IconItem> icons)
        {
            lock (_lock)
            {
                _icons.Clear();

                foreach (var icon in icons)
                    _icons[icon.FileName] = icon;

                // Fallback = erstes Icon (falls vorhanden)
                _fallback = _icons.Values.FirstOrDefault();
            }
        }

        // Entfernt alle Icons.
        public static void Reset()
        {
            lock (_lock)
            {
                _icons.Clear();
                _fallback = null;
            }
        }

        // Fügt ein Icon hinzu oder aktualisiert es.
        public static void AddOrUpdate(IconItem icon)
        {
            lock (_lock)
            {
                _icons[icon.FileName] = icon;
                _fallback ??= icon;
            }
        }

        public static void Remove(string fileName)
        {
            lock (_lock)
            {
                _icons.Remove(fileName);

                // Fallback neu setzen, falls das gelöschte Icon der Fallback war
                if (_fallback != null && _fallback.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase))
                    _fallback = _icons.Values.FirstOrDefault();
            }
        }

        // Holt ein Icon; wenn nicht gefunden, gibt das Fallback zurück.
        public static IconItem Get(string fileName)
        {
            lock (_lock)
            {
                if (_icons.TryGetValue(fileName, out var icon))
                    return icon;

                return _fallback;
            }
        }
    }

    public static string LoadSvgWithColor(string rawFileName, string replaceColor, string newColor)
    {
        // Temporären Pfad erzeugen
        string tempPath = Path.Combine(FileSystem.CacheDirectory, $"temp_{newColor.TrimStart('#')}.svg");

        // Wenn bereits vorhanden → direkt zurückgeben
        if (File.Exists(tempPath))
            return tempPath;

        // SVG aus dem Paket laden
        using var stream = FileSystem.OpenAppPackageFileAsync(rawFileName).Result;
        using var reader = new StreamReader(stream);
        string svgText = reader.ReadToEnd();

        // Farbe ersetzen
        svgText = svgText.Replace(replaceColor, newColor, StringComparison.OrdinalIgnoreCase);

        // Geänderten SVG-Text in Datei schreiben
        File.WriteAllText(tempPath, svgText);

        // FileStream öffnen und zurückgeben
        return tempPath;
    }

    public static float[] ParseDashArray(string strokeStyle, float scale = 1f, float lineWidth = 1f)
    {
        if (string.IsNullOrWhiteSpace(strokeStyle))
            return null;

        var values = strokeStyle
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : -1f)
            .Where(v => v > 0)
            .Select(v => v * scale * lineWidth)
            .ToList();

        // gerade Anzahl erzwingen
        if (values.Count % 2 != 0)
            values.RemoveAt(values.Count - 1);

        return values.Count >= 2 ? [.. values] : null;
    }

    public static void RotateImageFile(string inputPath, string outputPath, int angle)
    {
        if (!File.Exists(inputPath)) return;

        using var inputStream = File.OpenRead(inputPath);
        using var originalBitmap = SKBitmap.Decode(inputStream);
        if (originalBitmap == null) return;

        int width = originalBitmap.Width;
        int height = originalBitmap.Height;

        // Zielgrösse berechnen
        int rotatedWidth = angle % 180 == 0 ? width : height;
        int rotatedHeight = angle % 180 == 0 ? height : width;

        using var rotatedBitmap = new SKBitmap(rotatedWidth, rotatedHeight);
        using var canvas = new SKCanvas(rotatedBitmap);
        canvas.Clear(SKColors.White);

        // Transformation
        float cx = width / 2f;
        float cy = height / 2f;
        float dx = rotatedWidth / 2f;
        float dy = rotatedHeight / 2f;

        canvas.Translate(dx, dy);
        canvas.RotateDegrees(angle);
        canvas.Translate(-cx, -cy);

        canvas.DrawBitmap(originalBitmap, 0, 0, SKSamplingOptions.Default);

        // Speichern
        using var image = SKImage.FromBitmap(rotatedBitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 80);
        using var outputStream = File.Open(outputPath, FileMode.Create);
        data.SaveTo(outputStream);
    }

    public static SKPathEffect GetValidDashEffect(string strokeStyle, float styleScale, float lineThickness)
    {
        if (string.IsNullOrWhiteSpace(strokeStyle))
            return null;

        try
        {
            var dashArray = ParseDashArray(strokeStyle, styleScale, lineThickness);

            if (dashArray != null && dashArray.Length > 0 && dashArray.Any(v => v > 0))
                return SKPathEffect.CreateDash(dashArray, 0f);
        }
        catch
        {
            // Ungültiges Muster -> durchgezogene Linie
        }

        return null;
    }

    public static async Task<bool> UpdateProjectTitleImageAsync(JsonDataModel projectData, string projectDir, string oldFileName, string newFileName)
    {
        if (projectData == null || string.IsNullOrWhiteSpace(projectDir))
            return false;

        string thumbnailFolder = !string.IsNullOrWhiteSpace(projectData.ThumbnailPath)
            ? projectData.ThumbnailPath
            : "thumbnails";

        string imageFolder = !string.IsNullOrWhiteSpace(projectData.ImagePath)
            ? projectData.ImagePath
            : "images";

        bool hasNew = !string.IsNullOrWhiteSpace(newFileName);

        // 1. Alte Dateien loeschen (auch wenn das Titelbild entfernt wurde)
        if (!string.IsNullOrWhiteSpace(oldFileName) &&
            !string.Equals(oldFileName, newFileName, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                string oldThumbPath = Path.Combine(projectDir, thumbnailFolder, oldFileName);
                string oldImagePath = Path.Combine(projectDir, imageFolder, oldFileName);

                if (File.Exists(oldThumbPath))
                    File.Delete(oldThumbPath);

                if (File.Exists(oldImagePath))
                    File.Delete(oldImagePath);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Alte Titelbilder konnten nicht gelöscht werden: {ex.Message}");
            }
        }

        // 2. Titelbild entfernt -> nichts herunterzuladen, Aenderung gilt als erfolgreich
        if (!hasNew)
            return true;

        // 3. Ab hier wird die Cloud benoetigt
        string newThumbPath = Path.Combine(projectDir, thumbnailFolder, newFileName);
        string newImagePath = Path.Combine(projectDir, imageFolder, newFileName);

        bool thumbnailExists = File.Exists(newThumbPath);
        bool imageExists = File.Exists(newImagePath);

        if (thumbnailExists && imageExists)
            return true;

        if (string.IsNullOrWhiteSpace(projectData.CloudDriveId) ||
            string.IsNullOrWhiteSpace(projectData.CloudFolderId))
            return false;

        // 4. Thumbnail herunterladen
        if (!thumbnailExists)
        {
            await SaveManager.DownloadMediaOnDemandAsync(
                fileName: newFileName,
                subFolder: thumbnailFolder,
                driveId: projectData.CloudDriveId,
                folderId: projectData.CloudFolderId,
                projectDir: projectDir);

            thumbnailExists = File.Exists(newThumbPath);
        }

        // 5. Original herunterladen
        if (!imageExists)
        {
            await SaveManager.DownloadMediaOnDemandAsync(
                fileName: newFileName,
                subFolder: imageFolder,
                driveId: projectData.CloudDriveId,
                folderId: projectData.CloudFolderId,
                projectDir: projectDir);

            imageExists = File.Exists(newImagePath);
        }

        return thumbnailExists && imageExists;
    }
}

public sealed class PinContext
{
    public string PlanId { get; init; } = "";
    public string PinId { get; init; } = "";
}

public partial class SquareView : ContentView
{
    protected override Size MeasureOverride(double widthConstraint, double heightConstraint)
    {
        if (!double.IsInfinity(widthConstraint))
        {
            var size = widthConstraint;
            Content?.Measure(size, size);
            return new Size(size, size);
        }
        return base.MeasureOverride(widthConstraint, heightConstraint);
    }
}

public static class EntryExtensions
{
    /// <summary>Numerische Tastatur, auf Android Punkt und Komma als Dezimalzeichen erlauben.</summary>
    public static void UseDecimalInput(this Entry entry)
    {
        entry.Keyboard = Keyboard.Numeric;

#if ANDROID
        void Apply()
        {
            if (entry.Handler?.PlatformView is Android.Widget.EditText et)
            {
                et.InputType = Android.Text.InputTypes.ClassNumber | Android.Text.InputTypes.NumberFlagDecimal;
                et.KeyListener = Android.Text.Method.DigitsKeyListener.GetInstance("0123456789.,");
            }
        }

        entry.HandlerChanged += (s, e) => Apply();
        Apply();   // falls der Handler schon existiert
#endif
    }
}

public static class PluralHelper
{
    public static string Format(int count, string one, string other)
    {
        var culture = CultureInfo.CurrentUICulture;

        // FR: 0 und 1 sind Singular, DE/EN: nur 1
        bool singular = culture.TwoLetterISOLanguageName == "fr"
            ? count is 0 or 1
            : count == 1;

        return string.Format(culture, singular ? one : other, count);
    }
}

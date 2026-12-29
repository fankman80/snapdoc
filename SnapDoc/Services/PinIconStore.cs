#nullable disable
using System.Diagnostics;

namespace SnapDoc.Services;

public static class PinIconStore
{
    private const string PackageFolder = "pins";
    private const string VersionMarker = ".version";
    public static string IconDirectory { get; } = Path.Combine(FileSystem.AppDataDirectory, PackageFolder);
    public static void EnsureExtracted(IEnumerable<string> fileNames)
    {
        string marker = Path.Combine(IconDirectory, VersionMarker);
        string version = AppInfo.BuildString;

        try
        {
            if (File.Exists(marker) && File.ReadAllText(marker) == version)
                return;

            Directory.CreateDirectory(IconDirectory);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"PinIconStore: Ordner nicht verfügbar: {ex.Message}");
            return;
        }

        bool allOk = true;

        foreach (var name in fileNames.Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string target = Path.Combine(IconDirectory, name);
            string temp = $"{target}.{Guid.NewGuid():N}.tmp";
            try
            {
                using (var source = OpenPackageFile($"{PackageFolder}/{name}"))
                using (var dest = File.Create(temp))
                    source.CopyTo(dest);

                File.Move(temp, target, overwrite: true);
            }
            catch (Exception ex)
            {
                allOk = false;
                Debug.WriteLine($"PinIconStore: '{name}' konnte nicht extrahiert werden: {ex.Message}");
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }

        if (allOk)
            File.WriteAllText(marker, version);
    }

    /// <summary>
    /// Öffnet eine MauiAsset-Datei synchron, ohne async-über-sync auf dem UI-Thread.
    /// </summary>
    private static Stream OpenPackageFile(string relativePath)
    {
#if ANDROID
        return global::Android.App.Application.Context.Assets.Open(relativePath);
#elif IOS || MACCATALYST
        return File.OpenRead(Path.Combine(Foundation.NSBundle.MainBundle.ResourcePath, relativePath));
#elif WINDOWS
        return File.OpenRead(Path.Combine(AppContext.BaseDirectory, relativePath));
#else
        return FileSystem.OpenAppPackageFileAsync(relativePath).GetAwaiter().GetResult();
#endif
    }

    public static string Resolve(string pinIcon, bool isCustomPin = false, bool isCustomIcon = false)
    {
        if (string.IsNullOrEmpty(pinIcon))
            return GetDefaultPath();

        if (isCustomPin)
            return Path.Combine(Settings.DataDirectory, SettingsService.Instance.ProjectPath,
                                GlobalJson.Data.CustomPinsPath, pinIcon);

        string path = isCustomIcon
            ? Path.Combine(Settings.DataDirectory, "customicons", pinIcon)
            : Path.Combine(IconDirectory, pinIcon);

        return File.Exists(path) ? path : GetDefaultPath();
    }

    private static string GetDefaultPath()
    {
        var item = Helper.IconLookup.Get(SettingsService.Instance.DefaultPinIcon);
        if (item == null)
            return null;

        string path = item.IsCustomIcon
            ? Path.Combine(Settings.DataDirectory, "customicons", item.FileName)
            : Path.Combine(IconDirectory, item.FileName);

        // Kein weiterer Fallback -> keine Rekursion
        return File.Exists(path) ? path : null;
    }
}
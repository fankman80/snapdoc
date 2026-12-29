#nullable disable
using SnapDoc.Services;
using System.Xml.Linq;

#if ANDROID
using Android.Hardware.Display;
using Android.Content;
#endif

#if WINDOWS
using Microsoft.UI.Windowing;
#endif

#if IOS
using UIKit;
#endif

namespace SnapDoc;

public partial class App : Application
{
    private readonly IServiceProvider _serviceProvider;

    public App(IServiceProvider serviceProvider)
    {
        InitializeComponent();
        _serviceProvider = serviceProvider;
    }

    protected override async void OnStart()
    {
        base.OnStart();

        await InitializeAsync();
    }

    private async static Task InitializeAsync()
    {
        Directory.CreateDirectory(Settings.TemplateDirectory);

        var copyTasks = new List<Task>();

        static async Task SafeCopy(string fileName, string targetPath)
        {
            try
            {
                await Helper.CopyFileFromResourcesAsync(fileName, targetPath);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Fehler beim Kopieren von {fileName}: {ex.Message}");
            }
        }

        string ebbePath = Path.Combine(Settings.TemplateDirectory, "ebbe_template.docx");
        if (!File.Exists(ebbePath))
            copyTasks.Add(SafeCopy("ebbe_template.docx", ebbePath));

        string samplePath = Path.Combine(Settings.TemplateDirectory, "sample_template.docx");
        if (!File.Exists(samplePath))
            copyTasks.Add(SafeCopy("sample_template.docx", samplePath));

        string iconPath = Path.Combine(Settings.TemplateDirectory, "IconData.xml");
        if (!File.Exists(iconPath))
            copyTasks.Add(SafeCopy("IconData.xml", iconPath));

        await Task.WhenAll(copyTasks);

        await CheckAndExecuteUpdateTasksAsync();

        // Icon-Daten einlesen
        Settings.IconData = Helper.LoadIconItems(Path.Combine(Settings.TemplateDirectory, "IconData.xml"), out List<string> iconCategories);
        SettingsService.Instance.IconCategories = iconCategories;

        // Mitgelieferte Pin-Icons ins Datenverzeichnis kopieren (nur nach App-Update)
        var builtInIcons = Settings.IconData
            .Where(i => !i.IsCustomIcon)
            .Select(i => i.FileName)
            .ToList();
        await Task.Run(() => PinIconStore.EnsureExtracted(builtInIcons));

        Helper.IconLookup.Initialize(Settings.IconData);

        // lade Einstellungen
        SettingsService.Instance.LoadSettings();

        // ermittle die Höhe der Navigationsleiste (für CustomPinOffset)
        double bottomInset = 0;
#if ANDROID
        var displayManager = Android.App.Application.Context.GetSystemService(Context.DisplayService) as DisplayManager;
        var defaultdisplay = displayManager.GetDisplay(Android.Views.Display.DefaultDisplay);
        var gotheight = Android.App.Application.Context.CreateDisplayContext(defaultdisplay).Resources.DisplayMetrics.HeightPixels;

        // this is the status bar height
        var statusid = Platform.CurrentActivity.ApplicationContext.Resources.GetIdentifier("status_bar_height", "dimen", "android");
        var statusbarheight = Platform.CurrentActivity.ApplicationContext.Resources.GetDimensionPixelSize(statusid);

        // this is the navigation bar height
        var navid = Platform.CurrentActivity.ApplicationContext.Resources.GetIdentifier("navigation_bar_height", "dimen", "android");
        var navbarheight = Platform.CurrentActivity.ApplicationContext.Resources.GetDimensionPixelSize(navid);

        bottomInset = navbarheight / DeviceDisplay.MainDisplayInfo.Density;
#endif
#if IOS
        var window = UIApplication.SharedApplication
            .ConnectedScenes
            .OfType<UIWindowScene>()
            .FirstOrDefault()?
            .Windows
            .FirstOrDefault(w => w.IsKeyWindow);

        var safeAreaBottom = window?.SafeAreaInsets.Bottom ?? 0;

        bottomInset = safeAreaBottom;
#endif
        // Display-Density speichern
        Settings.DisplayDensity = DeviceDisplay.MainDisplayInfo.Density;

        SettingsService.Instance.CustomPinOffset = new Point(0, -bottomInset / 2);

        // Einstellungen speichern
        SettingsService.Instance.SaveSettings();
    }

    protected override Window CreateWindow(IActivationState activationState)
    {
        var shell = _serviceProvider.GetRequiredService<AppShell>();

        var window = new Window(shell)
        {
            Title = "SnapDoc"
        };

#if WINDOWS
        window.HandlerChanged += (sender, args) =>
        {
            if (window.Handler?.PlatformView is MauiWinUIWindow w)
            {
                var presenter = (w.AppWindow.Presenter as OverlappedPresenter);
            }
        };
#endif
        return window;
    }

    private async static Task CheckAndExecuteUpdateTasksAsync()
    {
        string currentVersion = VersionTracking.Default.CurrentVersion;
        string lastInstalledVersion = Preferences.Default.Get("LastInstalledVersion", string.Empty);

        if (currentVersion == lastInstalledVersion)
            return;

        try
        {
            // Task-Samples
            //< Command Type = "Reset" Target = "appsettings.ini" />
            //< Command Type = "Delete" Target = "templates/template_ebbe.docx" />
            //< Command Type = "Copy" Target = "templates/template_ebbe.docx" />

            using var stream = await FileSystem.OpenAppPackageFileAsync("startTasks.xml");
            XDocument doc = XDocument.Load(stream);

            var commands = doc.Descendants("Command");
            foreach (XElement command in commands)
            {
                string commandType = command.Attribute("Type")?.Value ?? string.Empty;
                string target = command.Attribute("Target")?.Value ?? string.Empty;

                switch (commandType)
                {
                    case "Reset":
                        var iniFilePath = Path.Combine(Settings.DataDirectory, target);
                        if (File.Exists(iniFilePath))
                            File.Delete(iniFilePath);

                        SettingsService.Instance.ResetSettingsToDefaults();
                        SettingsService.Instance.SaveSettings();
                        break;

                    case "Delete":
                        string[] deleteParts = target.Split('/', StringSplitOptions.RemoveEmptyEntries);
                        var deleteFilePath = Path.Combine([Settings.DataDirectory, .. deleteParts]);
                        if (File.Exists(deleteFilePath))
                            File.Delete(deleteFilePath);
                        break;

                    case "Copy":
                        string[] copyParts = target.Split('/', StringSplitOptions.RemoveEmptyEntries);
                        var copyFilePath = Path.Combine([Settings.DataDirectory, .. copyParts]);
                        try
                        {
                            await Helper.CopyFileFromResourcesAsync(Path.GetFileName(copyFilePath), copyFilePath);
                        }
                        catch (Exception ex)
                        {
                            System.Diagnostics.Debug.WriteLine($"Fehler beim Kopieren von {Path.GetFileName(copyFilePath)}: {ex.Message}");
                        }
                        break;
                }
            }

            Preferences.Default.Set("LastInstalledVersion", currentVersion);
            System.Diagnostics.Debug.WriteLine($"Update-Tasks für Version {currentVersion} erfolgreich ausgeführt.");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Fehler beim Update-Prozess: {ex.Message}");
        }
    }
}

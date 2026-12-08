#nullable disable
using CommunityToolkit.Maui.Extensions;
using SkiaSharp;
using SnapDoc.Resources.Languages;
using SnapDoc.Services;
using SnapDoc.Services.Cloud;
using System.Globalization;

namespace SnapDoc.Views;

[QueryProperty(nameof(BackToHome), "backToHome")]
public partial class ProjectDetails : ContentPage
{
    public bool BackToHome { get; set; }
    private const uint MenuAnimationMs = 150;
    private const double MenuSlideOffset = 24;
    private bool _isTitleMenuOpen;

    public ProjectDetails()
    {
        InitializeComponent();
        BindingContext = ProjectItem.Current;

        Shell.SetBackButtonBehavior(this, new BackButtonBehavior
        {
            Command = new Command(async () => await NavigateBackAsync())
        });
    }

    protected override bool OnBackButtonPressed()
    {
        _ = NavigateBackAsync();
        return true;
    }

    private async Task NavigateBackAsync()
    {
        if (BackToHome)
        {
            await Shell.Current.GoToAsync("//homescreen");
            return;
        }

        await Shell.Current.GoToAsync("..");
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        BindingContext = ProjectItem.Current;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        CloseTitleMenuImmediately();
    }

    // ------------------------------------------------------------------
    // Titelbild-Menue
    // ------------------------------------------------------------------

    private async void OnTitleEditClicked(object sender, EventArgs e) => await SetTitleMenuAsync(!_isTitleMenuOpen);

    private async void OnTitleMenuScrimTapped(object sender, TappedEventArgs e) => await SetTitleMenuAsync(false);

    private async void OnTitleCameraTapped(object sender, TappedEventArgs e)
    {
        await SetTitleMenuAsync(false);
        await CaptureTitleImageAsync();
    }

    private async void OnTitleFileTapped(object sender, TappedEventArgs e)
    {
        await SetTitleMenuAsync(false);
        await PickTitleImageAsync();
    }

    private async void OnTitleRemoveTapped(object sender, EventArgs e)
    {
        await SetTitleMenuAsync(false);

        var popup = new PopupDualResponse(AppResources.titelbild_entfernen + "?", okText: AppResources.loeschen);
        var result = await this.ShowPopupAsync<DualPopupResult>(popup, Settings.PopupOptions);

        if (result.Result is not DualPopupResult.Ok)
            return;

        RemoveTitleImage();
    }

    /// <summary>
    /// Klappt die Aktionen animiert auf/zu. Der Stift wird dabei zum X.
    /// Der Papierkorb (oben links) erscheint nur bei eigenem Bild.
    /// </summary>
    private async Task SetTitleMenuAsync(bool open)
    {
        if (_isTitleMenuOpen == open) return;
        _isTitleMenuOpen = open;

        titleEditButton.Text = open ? MaterialIcons.Close : MaterialIcons.Edit;

        titleMenu.CancelAnimations();
        titleMenuScrim.CancelAnimations();
        titleRemoveChip.CancelAnimations();

        bool showRemove = ProjectItem.Current.HasTitleImage;

        if (open)
        {
            titleMenu.TranslationX = MenuSlideOffset;
            titleMenu.Opacity = 0;
            titleMenu.IsVisible = true;
            titleMenuScrim.Opacity = 0;
            titleMenuScrim.IsVisible = true;
            titleRemoveChip.Opacity = 0;
            titleRemoveChip.IsVisible = showRemove;

            await Task.WhenAll(
                titleMenu.FadeToAsync(1, MenuAnimationMs),
                titleMenu.TranslateToAsync(0, 0, MenuAnimationMs, Easing.CubicOut),
                titleMenuScrim.FadeToAsync(1, MenuAnimationMs),
                showRemove ? titleRemoveChip.FadeToAsync(1, MenuAnimationMs) : Task.CompletedTask);
        }
        else
        {
            await Task.WhenAll(
                titleMenu.FadeToAsync(0, MenuAnimationMs),
                titleMenu.TranslateToAsync(MenuSlideOffset, 0, MenuAnimationMs, Easing.CubicIn),
                titleMenuScrim.FadeToAsync(0, MenuAnimationMs),
                titleRemoveChip.FadeToAsync(0, MenuAnimationMs));

            if (!_isTitleMenuOpen)
            {
                titleMenu.IsVisible = false;
                titleMenuScrim.IsVisible = false;
                titleRemoveChip.IsVisible = false;
            }
        }
    }

    private void CloseTitleMenuImmediately()
    {
        _isTitleMenuOpen = false;
        titleMenu.CancelAnimations();
        titleMenuScrim.CancelAnimations();
        titleRemoveChip.CancelAnimations();
        titleMenu.IsVisible = false;
        titleMenu.Opacity = 0;
        titleMenuScrim.IsVisible = false;
        titleMenuScrim.Opacity = 0;
        titleRemoveChip.IsVisible = false;
        titleRemoveChip.Opacity = 0;
        titleEditButton.Text = MaterialIcons.Edit;
    }

    // ------------------------------------------------------------------
    // Titelbild
    // ------------------------------------------------------------------

    private async void OnImageTapped(object sender, EventArgs e)
    {
        if (_isTitleMenuOpen)
        {
            await SetTitleMenuAsync(false);
            return;
        }

        if (!ProjectItem.Current.HasTitleImage)
        {
            await SetTitleMenuAsync(true);
            return;
        }

        await Shell.Current.GoToAsync($"imageview?imgSource=showTitle&gotoBtn=false");
    }

    public async void OnTitleCaptureClicked(object sender, EventArgs e)
        => await CaptureTitleImageAsync();

    private static async Task CaptureTitleImageAsync()
    {
        try
        {
            // Alten Dateinamen vor der Kameraaufnahme sichern
            string oldTitleImage = GlobalJson.Data.TitleImage;
            string thumbFileName = $"title_{DateTime.Now.Ticks}.jpg";

            (FileResult result, Size imgSize) = await CapturePicture.Capture(
                Path.Combine(SettingsService.Instance.ProjectPath, GlobalJson.Data.ImagePath),
                Path.Combine(SettingsService.Instance.ProjectPath, GlobalJson.Data.ThumbnailPath),
                thumbFileName, true, true);

            if (result == null) return;

            // Alte Dateien lokal UND aus der Cloud loeschen
            DeleteTitleImageFiles(oldTitleImage);

            // JSON aktualisieren
            ProjectItem.Current.TitleImage = thumbFileName;
            GlobalJson.Data.TitleImageSize = imgSize;
            GlobalJson.SaveToFile();

            // JSON-Aenderungen UND die 2 neuen Bilddateien an SaveManager uebergeben
            var (imagePath, thumbPath) = GetTitleImagePaths(thumbFileName);
            SaveManager.NotifyDataChanged([
                (imagePath, GlobalJson.Data.ImagePath),
                (thumbPath, GlobalJson.Data.ThumbnailPath)
            ]);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Fehler bei der Titelbild-Aufnahme: {ex.Message}");
        }
    }

    private static async Task PickTitleImageAsync()
    {
        try
        {
            var fileResult = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = AppResources.bitte_waehle_bild,
                FileTypes = FilePickerFileType.Jpeg
            });

            if (fileResult == null) return;

            // Alten Dateinamen vor dem Ueberschreiben merken
            string oldTitleImage = GlobalJson.Data.TitleImage;
            string thumbFileName = $"title_{DateTime.Now.Ticks}.jpg";
            string sourceFilePath = fileResult.FullPath;

            var (destinationPath, destinationThumbPath) = GetTitleImagePaths(thumbFileName);

            if (File.Exists(destinationPath)) File.Delete(destinationPath);
            if (File.Exists(destinationThumbPath)) File.Delete(destinationThumbPath);

            using (FileStream sourceStream = new(sourceFilePath, FileMode.Open, FileAccess.Read))
            using (FileStream destinationStream = new(destinationPath, FileMode.Create))
            {
                await sourceStream.CopyToAsync(destinationStream);
            }

            await Thumbnail.Generate(sourceFilePath, destinationThumbPath);

            // Alte Dateien lokal UND in der Cloud loeschen
            DeleteTitleImageFiles(oldTitleImage);

            // JSON aktualisieren
            ProjectItem.Current.TitleImage = thumbFileName;

            // Codec in einem using-Block kapseln, um Memory Leaks zu verhindern
            using (var codec = SKCodec.Create(sourceFilePath))
            {
                GlobalJson.Data.TitleImageSize = codec != null
                    ? new Size(codec.Info.Size.Width, codec.Info.Size.Height)
                    : new Size(500, 500);
            }

            GlobalJson.SaveToFile();

            // JSON UND die zwei neuen Bilddateien fuer den Upload registrieren
            SaveManager.NotifyDataChanged([
                (destinationPath, GlobalJson.Data.ImagePath),         // Originalbild im Images-Ordner
                (destinationThumbPath, GlobalJson.Data.ThumbnailPath) // Thumbnail im Thumbnails-Ordner
            ]);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Fehler beim Auswaehlen der Datei: {ex.Message}");
        }
    }

    /// <summary>
    /// Loescht das eigene Titelbild (TitleImage = null -> Platzhalter per XAML-Trigger).
    /// </summary>
    private static void RemoveTitleImage()
    {
        try
        {
            DeleteTitleImageFiles(GlobalJson.Data.TitleImage);

            ProjectItem.Current.TitleImage = null;
            GlobalJson.Data.TitleImageSize = new Size(0, 0);

            GlobalJson.SaveToFile();
            SaveManager.NotifyDataChanged();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Fehler beim Entfernen des Titelbilds: {ex.Message}");
        }
    }

    private static (string ImagePath, string ThumbPath) GetTitleImagePaths(string fileName)
    {
        string projectDir = Path.Combine(Settings.DataDirectory, SettingsService.Instance.ProjectPath);
        return (
            Path.Combine(projectDir, GlobalJson.Data.ImagePath, fileName),
            Path.Combine(projectDir, GlobalJson.Data.ThumbnailPath, fileName));
    }

    private static void DeleteTitleImageFiles(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return;

        var (imagePath, thumbPath) = GetTitleImagePaths(fileName);

        // Alter Platzhalterwert ("banner_thumbnail.png") existiert lokal nie -> kein Cloud-Delete
        if (!File.Exists(thumbPath) && !File.Exists(imagePath)) return;

        if (File.Exists(thumbPath)) File.Delete(thumbPath);
        if (File.Exists(imagePath)) File.Delete(imagePath);

        _ = SaveManager.DeleteCloudFileAsync($"{GlobalJson.Data.ThumbnailPath}/{fileName}");
        _ = SaveManager.DeleteCloudFileAsync($"{GlobalJson.Data.ImagePath}/{fileName}");
    }

    private async void CalendarClicked(object sender, EventArgs e)
    {
        var popup = new PopupCalendarView(ProjectItem.Current.CreationDate);
        var result = await this.ShowPopupAsync<string>(popup, Settings.PopupOptions);
        if (string.IsNullOrEmpty(result?.Result)) return;
        if (DateTime.TryParseExact(result.Result, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var picked))
            ProjectItem.Current.CreationDate = picked;
    }
}

#nullable disable
using SkiaSharp;
using CommunityToolkit.Maui.Alerts;
using SnapDoc.Models;
using SnapDoc.Resources.Languages;
using SnapDoc.Services;
using SnapDoc.Services.Cloud;

namespace SnapDoc.Views;

public partial class LoadPDFPages : ContentPage, IQueryAttributable
{
    private List<FileResult> _preselectedFiles;
    private bool _isLoaded;
    IEnumerable<FileResult> resultList;
    private bool _isProcessing = false;
    private bool _isListView;
    private const double TileSpacing = 4;
    private int _span;
    private int _firstVisibleIndex;
    private readonly IDispatcherTimer _relayoutTimer;
    private static readonly FilePickerFileType CustomMediaFileType = new(
        new Dictionary<DevicePlatform, IEnumerable<string>>
        {
            { DevicePlatform.iOS, new[] { "com.adobe.pdf", "public.jpeg", "public.png" } },
            { DevicePlatform.Android, new[] { "application/pdf", "image/jpeg", "image/png" } },
            { DevicePlatform.WinUI, new[] { ".pdf", ".jpg", ".jpeg", ".png" } },
            { DevicePlatform.MacCatalyst, new[] { "com.adobe.pdf", "public.jpeg", "public.png" } }
        });

    public double TileHeight { get; private set; } = 200;

    public LoadPDFPages()
    {
        InitializeComponent();
        btnRows.Text = Settings.TableRowIcon;

        // Resize entprellen (Windows feuert beim Ziehen dauernd)
        _relayoutTimer = Dispatcher.CreateTimer();
        _relayoutTimer.Interval = TimeSpan.FromMilliseconds(120);
        _relayoutTimer.IsRepeating = false;
        _relayoutTimer.Tick += (_, _) => UpdateSpan();

        // Position merken, um sie nach dem Neuaufbau wiederherzustellen
        fileListView.Scrolled += (_, e) => _firstVisibleIndex = e.FirstVisibleItemIndex;
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("files", out var value) && value is List<FileResult> files)
            _preselectedFiles = files;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        fileListView.SizeChanged += OnListSizeChanged;

        if (_isLoaded) return;
        _isLoaded = true;
        LoadPreviewPDFImages();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        fileListView.SizeChanged -= OnListSizeChanged;
        _relayoutTimer.Stop();
    }

    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);

        if (!Navigation.NavigationStack.Contains(this))
        {
            ClearCache();
            ClearCloudImport();
        }
    }

    private async void LoadPreviewPDFImages()
    {
        if (_isProcessing) return;
        _isProcessing = true;

        try
        {
            ClearCache();

            resultList = _preselectedFiles ?? await PickMediaFileAsync();

            if (resultList == null || !resultList.Any())
            {
                ClearCloudImport();
                await Shell.Current.GoToAsync("..");
                return;
            }

            await BusyService.ShowAsync(AppResources.lade_pdf_seiten);

            string importId = DateTime.Now.ToString("yyyyMMddHHmmss");
            int thumbSize = SettingsService.Instance.PlanThumbSize;
            int fullDpi = SettingsService.Instance.PdfFullViewDpi;
            List<PdfItem> pdfImages = [];

            await Task.Run(async () =>
            {
                Directory.CreateDirectory(Settings.CacheDirectory);

                int fileIndex = 0;
                foreach (var file in resultList)
                {
                    string ext = Path.GetExtension(file.FileName).ToLowerInvariant();

                    if (ext == ".pdf")
                    {
                        string localPdfPath = Path.Combine(Settings.CacheDirectory, $"input_{fileIndex}.pdf");
                        using (var sourceStream = await file.OpenReadAsync())
                        using (var destStream = File.Create(localPdfPath))
                        {
                            await sourceStream.CopyToAsync(destStream);
                        }

                        byte[] pdfBytes = await File.ReadAllBytesAsync(localPdfPath);
                        using var nativeDoc = await NativePdfRenderer.OpenDocumentAsync(pdfBytes);

                        for (int i = 0; i < nativeDoc.PageCount; i++)
                        {
                            string imgBaseName = $"pdf_{importId}_{fileIndex}_page_{i}";
                            string previewPath = Path.Combine(Settings.CacheDirectory, "preview_" + imgBaseName + ".jpg");
                            string imgPath = Path.Combine(Settings.CacheDirectory, imgBaseName + ".jpg");

                            // Vorschau direkt klein rendern (laengste Kante = PlanThumbSize)
                            await NativePdfRenderer.SaveThumbnailAsync(nativeDoc, previewPath, i, thumbSize);

                            pdfImages.Add(new PdfItem
                            {
                                ImagePath = imgPath,
                                PreviewPath = previewPath,
                                PdfPath = localPdfPath,
                                IsChecked = true,
                                Dpi = fullDpi,
                                DisplayName = $"Plan {fileIndex + 1} – Seite {i + 1}",
                                ImageName = imgBaseName,
                                PdfPage = i,
                                // Wird in LoadPDFImages() beim Vollrendern gesetzt
                                FinalWidth = 0,
                                FinalHeight = 0
                            });
                        }
                    }
                    else if (ext == ".jpg" || ext == ".jpeg" || ext == ".png")
                    {
                        string imgBaseName = $"img_{importId}_{fileIndex}";
                        string previewPath = Path.Combine(Settings.CacheDirectory, "preview_" + imgBaseName + ".jpg");
                        string imgPath = Path.Combine(Settings.CacheDirectory, imgBaseName + ".jpg");

                        int imageWidth, imageHeight;

                        if (ext == ".png")
                        {
                            using var sourceStream = await file.OpenReadAsync();
                            using var bitmap = SKBitmap.Decode(sourceStream);
                            imageWidth = bitmap.Width;
                            imageHeight = bitmap.Height;

                            using var image = SKImage.FromBitmap(bitmap);
                            using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
                            using var destStream = File.Create(imgPath);
                            data.SaveTo(destStream);
                        }
                        else
                        {
                            using (var sourceStream = await file.OpenReadAsync())
                            using (var destStream = File.Create(imgPath))
                            {
                                await sourceStream.CopyToAsync(destStream);
                            }

                            // Nur Header lesen, nicht das ganze Bild dekodieren
                            using var codec = SKCodec.Create(imgPath);
                            imageWidth = codec.Info.Width;
                            imageHeight = codec.Info.Height;
                        }

                        // Vorschau verkleinert erzeugen statt 1:1 kopieren
                        CreateDownscaledPreview(imgPath, previewPath, thumbSize);

                        pdfImages.Add(new PdfItem
                        {
                            ImagePath = imgPath,
                            PreviewPath = previewPath,
                            PdfPath = null,
                            IsChecked = true,
                            Dpi = 0,
                            DisplayName = Path.GetFileNameWithoutExtension(file.FileName),
                            ImageName = imgBaseName,
                            PdfPage = -1,
                            FinalWidth = imageWidth,
                            FinalHeight = imageHeight
                        });
                    }

                    fileIndex++;
                }
            });
            fileListView.ItemsSource = pdfImages;
            UpdateSpan();
        }
        catch (Exception ex)
        {
            await this.DisplaySnackbar($"{AppResources.fehler}: {ex.Message}", actionButtonText: AppResources.ok);
        }
        finally
        {
            await BusyService.HideAsync();
            _isProcessing = false;
        }
    }

    private static void CreateDownscaledPreview(string sourcePath, string previewPath, int maxSize)
    {
        using var src = SKBitmap.Decode(sourcePath);
        if (src == null)
        {
            File.Copy(sourcePath, previewPath, overwrite: true);
            return;
        }

        double scale = Math.Min(1.0, (double)maxSize / Math.Max(src.Width, src.Height));
        int w = Math.Max(1, (int)Math.Round(src.Width * scale));
        int h = Math.Max(1, (int)Math.Round(src.Height * scale));

        using var resized = scale < 1.0
            ? src.Resize(new SKImageInfo(w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
            : src.Copy();

        using var img = SKImage.FromBitmap(resized);
        using var data = img.Encode(SKEncodedImageFormat.Jpeg, 80);
        using var fs = File.Create(previewPath);
        data.SaveTo(fs);
    }

    public static async Task<IEnumerable<FileResult>> PickMediaFileAsync()
    {
        try
        {
            var fileResult = await FilePicker.Default.PickMultipleAsync(new PickOptions
            {
                PickerTitle = AppResources.pdf_dateien_auswaehlen,
                FileTypes = CustomMediaFileType
            });
            if (fileResult != null)
                return fileResult;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Fehler beim Auswaehlen der Datei: {ex.Message}");
        }
        return null;
    }

    private async void OnCancelClicked(object sender, EventArgs e)
    {
        ClearCache();
        ClearCloudImport();
        await Shell.Current.GoToAsync("..");
    }

    private void OnPagesAddClicked(object sender, EventArgs e) => AddPdfImages();

    private async void AddPdfImages()
    {
        if (_isProcessing) return;
        _isProcessing = true;

        try
        {
            await BusyService.ShowAsync(AppResources.pdf_wird_konvertiert);

            await LoadPDFImages();
            var uploads = await ProcessFileOrganizationLogic();
            SaveManager.NotifyDataChanged([.. uploads]);

            if (Shell.Current is AppShell)
                ProjectItem.Current.ApplyFilterAndSorting();

            await BusyService.HideAsync();
            await Shell.Current.GoToAsync("project_details?backToHome=true");
        }
        catch (Exception ex)
        {
            await this.DisplaySnackbar($"PDF-Error: {ex.Message}", actionButtonText: AppResources.ok);
        }
        finally
        {
            await BusyService.HideAsync();
            _isProcessing = false;
        }
    }

    private async Task LoadPDFImages()
    {
        var itemsToProcess = fileListView.ItemsSource.Cast<PdfItem>()
            .Where(x => x.IsChecked && !string.IsNullOrEmpty(x.PdfPath))
            .ToList();

        int totalPages = itemsToProcess.Count;
        int processedPages = 0;

        var groups = itemsToProcess.GroupBy(x => x.PdfPath).ToList();

        await Parallel.ForEachAsync(groups,
            new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount },
            async (group, cancellationToken) =>
            {
                byte[] pdfBytes = await File.ReadAllBytesAsync(group.Key, cancellationToken);
                using var nativeDoc = await NativePdfRenderer.OpenDocumentAsync(pdfBytes);

                foreach (var item in group)
                {
                    int current = Interlocked.Increment(ref processedPages);
                    await BusyService.SetMessageAsync(string.Format(AppResources.pdf_seite_wird_generiert, current, totalPages));

                    var (width, height) = await NativePdfRenderer.SavePageAsync(nativeDoc, item.ImagePath, item.PdfPage, item.Dpi);
                    item.FinalWidth = width;
                    item.FinalHeight = height;
                }
            });
    }

    private async Task<List<(string LocalFilePath, string SubFolder)>> ProcessFileOrganizationLogic()
    {
        var items = fileListView.ItemsSource?.Cast<PdfItem>()
            .Where(x => x.IsChecked)
            .ToList() ?? [];

        if (items.Count == 0)
            return [];

        var uploads = new System.Collections.Concurrent.ConcurrentBag<(string, string)>();
        string planFolder = GlobalJson.Data.PlanPath;
        string thumbFolder = $"{planFolder}/thumbnails";

        await Task.Run(() =>
        {
            _ = SyncClock.DeviceId;

            string imageDirectory = Path.Combine(Settings.DataDirectory, SettingsService.Instance.ProjectPath, planFolder);
            Directory.CreateDirectory(imageDirectory);
            Directory.CreateDirectory(Path.Combine(imageDirectory, "thumbnails"));

            var processedPlans = new KeyValuePair<string, Plan>[items.Count];

            Parallel.For(0, items.Count, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
            {
                var item = items[i];

                if (!File.Exists(item.ImagePath))
                {
                    System.Diagnostics.Debug.WriteLine($"Planbild fehlt, Eintrag wird uebersprungen: {item.ImagePath}");
                    return;
                }

                string baseName = $"plan_{SyncClock.NewId()}_{i}";
                string fileName = baseName + ".jpg";
                string destinationFilePath = Path.Combine(imageDirectory, fileName);
                string destinationThumbPath = Path.Combine(imageDirectory, "thumbnails", fileName);

                Plan plan = new()
                {
                    Name = item.DisplayName,
                    File = fileName,
                    ImageSize = new Size(item.FinalWidth, item.FinalHeight),
                    IsGrayscale = false,
                    AllowExport = true,
                    PlanColor = "#00FFFFFF",
                    MeasureFactor = 20,
                    MeasureUnit = "m",
                };
                plan.Touch();

                // Vorschau hat bereits PlanThumbSize -> direkt als Thumbnail uebernehmen
                try { File.Copy(item.PreviewPath, destinationThumbPath, overwrite: true); } catch { }

                File.Copy(item.ImagePath, destinationFilePath, overwrite: true);

                uploads.Add((destinationFilePath, planFolder));
                if (File.Exists(destinationThumbPath))
                    uploads.Add((destinationThumbPath, thumbFolder));

                processedPlans[i] = new KeyValuePair<string, Plan>(baseName, plan);
            });

            lock (GlobalJson.Data)
            {
                GlobalJson.Data.Plans ??= [];
                foreach (var planKvp in processedPlans)
                {
                    if (planKvp.Value != null)
                        GlobalJson.Data.Plans[planKvp.Key] = planKvp.Value;
                }
            }

            MainThread.BeginInvokeOnMainThread(() =>
            {
                foreach (var planKvp in processedPlans)
                {
                    if (planKvp.Value != null)
                        LoadDataToView.AddPlan(planKvp);
                }
            });

            ClearCache();
            ClearCloudImport();
        });

        return [.. uploads];
    }

    private static void ClearCache()
    {
        if (!Directory.Exists(Settings.CacheDirectory)) return;
        foreach (var file in Directory.GetFiles(Settings.CacheDirectory))
        {
            try { File.Delete(file); } catch { }
        }
    }

    private static void ClearCloudImport()
    {
        string dir = Path.Combine(Settings.CacheDirectory, "cloud_import");
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
    }

    private void OnListSizeChanged(object sender, EventArgs e)
    {
        _relayoutTimer.Stop();
        _relayoutTimer.Start();
    }

    private void OnChangeRowsClicked(object sender, EventArgs e)
    {
        _isListView = !_isListView;
        btnRows.Text = _isListView ? Settings.TableGridIcon : Settings.TableRowIcon;
        UpdateSpan();   // sofort, nicht entprellt
    }

    private void UpdateSpan()
    {
        double w = fileListView.Width;
        if (w <= 0) return;

        int span = _isListView
            ? 1
            : Math.Max(SettingsService.Instance.GridViewMinColumns,
                       (int)(w / SettingsService.Instance.PlanPreviewSize));

        double tileWidth = (w - TileSpacing * (span - 1)) / span;
        double tileHeight = Math.Floor(tileWidth / Math.Sqrt(2));

        if (span == _span && Math.Abs(tileHeight - TileHeight) < 0.5)
            return;

        _span = span;
        TileHeight = tileHeight;   // neue Zellen lesen den Wert beim Erzeugen

        int keepIndex = _firstVisibleIndex;
        var src = fileListView.ItemsSource;

        fileListView.ItemsSource = null;
        gridLayout.Span = span;
        fileListView.ItemsSource = src;

        if (src != null && keepIndex > 0)
            Dispatcher.Dispatch(() =>
                fileListView.ScrollTo(keepIndex, position: ScrollToPosition.Start, animate: false));
    }
}

using CommunityToolkit.Maui.Extensions;
using Microsoft.Graph;
using Microsoft.Graph.Models;
using SnapDoc.Models;
using SnapDoc.Resources.Languages;
using SnapDoc.Services;
using SnapDoc.Services.Cloud;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
namespace SnapDoc.Views;

[QueryProperty(nameof(ModeParam), "mode")]
public partial class CloudPickerPage : ContentPage, INotifyPropertyChanged
{
    private CloudPickerMode _mode = CloudPickerMode.SelectFolder;
    private bool _isInitialized;
    private bool _isNavigating;
    private bool _isImporting;
    private CloudFolderSelection? _pickedFolder;
    private static TaskCompletionSource<CloudFolderSelection?>? _folderPickTcs;
    private readonly Dictionary<string, CloudFileSelection> _pickedFiles = [];
    private static readonly SemaphoreSlim _objectNameLookupGate = new(4);
    private static string FileKey(string driveId, string itemId) => $"{driveId}|{itemId}";
    private static string _pendingExportFileName = string.Empty;
    private string _exportFileName = string.Empty;
    private string CurrentDriveId => Breadcrumbs.LastOrDefault()?.DriveId ?? string.Empty;
    private CancellationTokenSource? _projectScanCts;
    private readonly Dictionary<CloudItem, Task<RemoteProjectDto?>> _projectChecks = [];
    private bool ProjectsAreTerminal => IsJsonMode || IsFolderMode;
    public string UploadTargetPreview => $"{Breadcrumbs.LastOrDefault()?.Name} / {SaveManager.GetNewCloudProjectFolderName()}";
    private static bool IsPlanFileName(string? name) =>
        name != null && (name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)
                      || name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                      || name.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
                      || name.EndsWith(".png", StringComparison.OrdinalIgnoreCase));
    private string GetTitle() => _mode switch
    {
        CloudPickerMode.SelectExportFolder => AppResources.bericht_in_cloud_hochladen,
        CloudPickerMode.SelectFolder => AppResources.projekt_upload,
        CloudPickerMode.SelectPlanFiles => AppResources.plaene_aus_cloud,
        _ => AppResources.projekt_download
    };
    public bool ShowHeaderCard => !IsFolderMode && !IsPlanMode;
    public bool ShowActionBar => IsFolderSelection || IsPlanMode;
    public bool IsPlanMode => _mode == CloudPickerMode.SelectPlanFiles;
    public bool HasSelectedFiles => _pickedFiles.Count > 0;
    public string PlanActionText => _pickedFiles.Count switch
    {
        0 => AppResources.dateien_auswaehlen,
        1 => AppResources.eine_datei_uebernehmen,
        _ => string.Format(AppResources.x_dateien_uebernehmen, _pickedFiles.Count)
    };
    public bool ShowEmptyState => (IsJsonMode || IsPlanMode) && IsListEmpty;
    public bool IsListEmpty => CloudItems == null || CloudItems.Count == 0;
    public ObservableCollection<BreadcrumbItem> Breadcrumbs { get; set; } = [];
    public CloudPickerMode Mode => _mode;
    public bool IsFolderMode => _mode == CloudPickerMode.SelectFolder;
    public bool IsJsonMode => _mode == CloudPickerMode.SelectJsonFile;
    public bool IsExportMode => _mode == CloudPickerMode.SelectExportFolder;
    public bool IsFolderSelection => IsFolderMode || IsExportMode;
    public string EmptyStateText => IsPlanMode ? AppResources.keine_plandateien_gefunden : AppResources.keine_projekte_gefunden;
    public string ActionButtonText => IsExportMode ? AppResources.bericht_hier_speichern : AppResources.projekt_hier_speichern;
    public ObservableCollection<CloudItem> CloudItems { get; set; } = [];
    public ObservableCollection<CloudItemGroup> CloudGroups { get; } = [];
    public string ExportFileName
    {
        get => _exportFileName;
        set
        {
            if (_exportFileName == value) return;
            _exportFileName = value;
            OnPropertyChanged();
        }
    }
    public string ModeParam
    {
        set
        {
            if (Enum.TryParse<CloudPickerMode>(value, out var parsedMode))
            {
                _mode = parsedMode;
                Title = GetTitle();
                OnPropertyChanged(nameof(Title));
                OnPropertyChanged(nameof(Mode));
                OnPropertyChanged(nameof(IsFolderMode));
                OnPropertyChanged(nameof(IsJsonMode));
                OnPropertyChanged(nameof(IsExportMode));
                OnPropertyChanged(nameof(IsFolderSelection));
                OnPropertyChanged(nameof(IsPlanMode));
                OnPropertyChanged(nameof(HeaderSubtitle));
                OnPropertyChanged(nameof(ActionButtonText));
                OnPropertyChanged(nameof(ShowEmptyState));
                OnPropertyChanged(nameof(HasSelectedFiles));
                OnPropertyChanged(nameof(PlanActionText));
                OnPropertyChanged(nameof(ShowActionBar));
                OnPropertyChanged(nameof(EmptyStateText));
                OnPropertyChanged(nameof(ShowHeaderCard));
            }
        }
    }
    public string HeaderSubtitle => _mode switch
    {
        CloudPickerMode.SelectExportFolder => AppResources.ordner_auswaehlen_bericht_speichern,
        CloudPickerMode.SelectFolder => AppResources.ordner_auswaehlen_projekt_speichern,
        CloudPickerMode.SelectPlanFiles => AppResources.pdf_oder_bild_auswaehlen,
        _ => AppResources.projektdatei_auswaehlen_zum_synchronisieren
    };

    public CloudPickerPage()
    {
        InitializeComponent();
        Breadcrumbs.CollectionChanged += (_, _) => OnPropertyChanged(nameof(UploadTargetPreview));
        Title = GetTitle();
        ExportFileName = _pendingExportFileName;
        BindingContext = this;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_isInitialized)
            return;
        _isInitialized = true;
        Title = GetTitle();
        await LoadRootFolderAsync();
    }

    private async Task LoadRootFolderAsync()
    {
        if (SaveManager.CurrentAuth?.GraphClient == null)
            return;
        try
        {
            // Einstiegspunkt bleibt das eigene OneDrive. Geteilte Ordner erscheinen
            // darin als Verknuepfung ("Zu Meine Dateien hinzufuegen").
            var myDrive = await SaveManager.CurrentAuth.GraphClient.Me.Drive.GetAsync();
            if (myDrive != null && !string.IsNullOrEmpty(myDrive.Id))
            {
                string rootName = !string.IsNullOrWhiteSpace(myDrive.Name)
                    ? myDrive.Name
                    : "Cloud";
                Breadcrumbs.Clear();
                Breadcrumbs.Add(new BreadcrumbItem { DriveId = myDrive.Id, Id = "root", Name = rootName, IsLast = true });
                await LoadFolderContentAsync(myDrive.Id, "root");
            }
        }
        catch (Exception ex)
        {
            await this.ShowPopupAsync(new PopupAlert($"{AppResources.konnte_onedrive_nicht_laden}: {ex.Message}", AppResources.fehler), Settings.PopupOptions);
        }
    }

    private async Task<bool> LoadFolderContentAsync(string driveId, string folderId)
    {
        if (SaveManager.CurrentAuth?.GraphClient == null)
            return false;
        try
        {
            var children = await SaveManager.CurrentAuth.GraphClient
                .Drives[driveId]
                .Items[folderId]
                .Children
                .GetAsync(config =>
                {
                    config.QueryParameters.Select =
                        ["id", "name", "folder", "file", "lastModifiedDateTime", "parentReference", "remoteItem"];
                });

            _projectScanCts?.Cancel();
            _projectScanCts?.Dispose();
            _projectScanCts = new CancellationTokenSource();
            _projectChecks.Clear();

            CloudItems.Clear();
            if (children?.Value != null)
            {
                foreach (var item in children.Value)
                {
                    // Geteilter Ordner als Verknuepfung: zeigt auf das Drive einer anderen Person.
                    // item.Folder ist hier null, die echten Daten stehen in RemoteItem.
                    var remote = item.RemoteItem;
                    bool isShortcut = remote?.Folder != null
                                      && !string.IsNullOrEmpty(remote.Id)
                                      && !string.IsNullOrEmpty(remote.ParentReference?.DriveId);

                    bool isFolder = item.Folder != null || isShortcut;
                    bool isFile = item.File != null;
                    bool isJson = isFile && item.Name?.EndsWith(".json", StringComparison.OrdinalIgnoreCase) == true;
                    bool isPlanFile = isFile && IsPlanFileName(item.Name);

                    // Ordner immer, JSON im Download-Modus, alle Dateien im Export-Modus, PDF/Bild im Plan-Modus
                    if (!(isFolder || (IsJsonMode && isJson) || (IsExportMode && isFile) || (IsPlanMode && isPlanFile)))
                        continue;

                    var cloudItem = new CloudItem
                    {
                        Id = isShortcut ? remote!.Id! : item.Id ?? string.Empty,
                        DriveId = isShortcut ? remote!.ParentReference!.DriveId! : driveId,
                        Name = item.Name ?? "Unbekannt",
                        IsFolder = isFolder,
                        LastModified = item.LastModifiedDateTime,
                        IsCheckable = IsPlanMode && isPlanFile,
                        DimWhenProject = IsFolderMode
                    };

                    // Auswahl beim Zurücknavigieren wiederherstellen
                    if (cloudItem.IsCheckable)
                        cloudItem.IsChecked = _pickedFiles.ContainsKey(FileKey(cloudItem.DriveId, cloudItem.Id));

                    // Projektinfos nur im Download-Modus
                    if (isJson && IsJsonMode)
                    {
                        cloudItem.RemoteProject = new RemoteProjectDto
                        {
                            DriveId = item.ParentReference?.DriveId ?? driveId,
                            FolderId = item.ParentReference?.Id ?? folderId,
                            FileName = item.Name ?? string.Empty,
                            LastModified = item.LastModifiedDateTime ?? DateTimeOffset.MinValue
                        };
                        // Objektbezeichnung im Hintergrund nachladen
                        _ = ResolveObjectNameAsync(cloudItem);
                    }

                    CloudItems.Add(cloudItem);
                }
            }

            if (ProjectsAreTerminal)
            {
                var token = _projectScanCts.Token;
                foreach (var folder in CloudItems.Where(i => i.IsFolder))
                    _projectChecks[folder] = DetectProjectAsync(folder, token);
            }
            
            RebuildGroups();

            OnPropertyChanged(nameof(IsListEmpty));
            OnPropertyChanged(nameof(ShowEmptyState));
            return true;
        }
        catch (Exception ex)
        {
            await this.ShowPopupAsync(new PopupAlert($"{AppResources.ordnerinhalt_konnte_nicht_geladen_werden}: {ex.Message}", AppResources.fehler), Settings.PopupOptions);
            return false;
        }
    }

    private void RebuildGroups()
    {
        CloudGroups.Clear();

        var folders = CloudItems.Where(i => i.IsFolder).ToList();
        var files = CloudItems.Where(i => !i.IsFolder).ToList();

        if (folders.Count > 0)
            CloudGroups.Add(new CloudItemGroup(string.Format(AppResources.ordner_x, folders.Count), folders));

        // Im Plan-Modus "Dateien (0)" mit Hinweis zeigen, wenn nur Ordner vorhanden sind
        if (files.Count > 0 || (IsPlanMode && folders.Count > 0))
            CloudGroups.Add(new CloudItemGroup(
                string.Format(AppResources.dateien_x, files.Count),
                files,
                files.Count == 0 ? AppResources.keine_plandateien_in_ordner : null));
    }

    /// <summary>
    /// Prüft, ob der Ordner eine gültige SnapDoc-JSON enthält.
    /// Rückgabe null = kein Projekt.
    /// </summary>
    private async Task<RemoteProjectDto?> DetectProjectAsync(CloudItem folder, CancellationToken ct)
    {
        var graph = SaveManager.CurrentAuth?.GraphClient;
        if (graph == null)
            return null;

        try { await _objectNameLookupGate.WaitAsync(ct); }
        catch (OperationCanceledException) { return null; }

        try
        {
            DriveItem? json;
            try
            {
                json = await graph.Drives[folder.DriveId].Items[folder.Id]
                    .ItemWithPath(SettingsService.DefaultJson)
                    .GetAsync(c => c.QueryParameters.Select = ["id", "name", "file", "lastModifiedDateTime"], ct);
            }
            catch (Microsoft.Graph.Models.ODataErrors.ODataError ex) when (ex.ResponseStatusCode == 404)
            {
                return null; // normaler Ordner
            }

            if (json?.File == null)
                return null;

            var project = new RemoteProjectDto
            {
                DriveId = folder.DriveId,
                FolderId = folder.Id,
                FileName = json.Name ?? SettingsService.DefaultJson,
                LastModified = json.LastModifiedDateTime ?? DateTimeOffset.MinValue
            };

            string? objectName = await ReadObjectNameAsync(graph, project, ct);
            if (objectName == null)
                return null; // Datei vorhanden, aber keine gültige SnapDoc-JSON

            project.ObjectName = objectName;

            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (ct.IsCancellationRequested)
                    return;

                folder.RemoteProject = project;
                folder.LastModified = project.LastModified;
                folder.OpensAsProject = ProjectsAreTerminal;
                if (!string.IsNullOrWhiteSpace(objectName))
                    folder.ObjectName = objectName;
                folder.IsProject = true;
            });

            return project;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Projektprüfung fehlgeschlagen ({folder.Name}): {ex.Message}");
            return null;
        }
        finally
        {
            _objectNameLookupGate.Release();
        }
    }

    /// <summary>"" = gültig ohne Namen, null = ungültig.</summary>
    private static async Task<string?> ReadObjectNameAsync(GraphServiceClient graph, RemoteProjectDto project, CancellationToken ct)
    {
        await using var stream = await graph.Drives[project.DriveId].Items[project.FolderId]
            .ItemWithPath(project.FileName)
            .Content
            .GetAsync(cancellationToken: ct);

        if (stream == null)
            return null;

        try
        {
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Object_name", out var name))
                return null;

            return name.ValueKind == JsonValueKind.String ? name.GetString() ?? string.Empty : string.Empty;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Wartet bei Bedarf auf eine noch laufende Projektprüfung.</summary>
    private async Task<RemoteProjectDto?> GetProjectAsync(CloudItem item)
    {
        if (!_projectChecks.TryGetValue(item, out var check))
            return null;

        if (check.IsCompleted)
            return check.Result;

        await BusyService.ShowAsync(AppResources.projekt_wird_geprueft);
        try { return await check; }
        finally { await BusyService.HideAsync(); }
    }

    /// <summary>
    /// Liest ausschliesslich das Feld "Object_name" aus der Cloud-JSON aus (ohne komplettes
    /// Deserialisieren) und ersetzt anschliessend im UI den Dateinamen durch die Objektbezeichnung.
    /// Schlägt der Abruf fehl (z.B. Netzwerkfehler oder Feld fehlt), bleibt einfach der Dateiname stehen.
    /// </summary>
    private static async Task ResolveObjectNameAsync(CloudItem cloudItem)
    {
        var project = cloudItem.RemoteProject;
        if (project == null || SaveManager.CurrentAuth?.GraphClient == null)
            return;
        await _objectNameLookupGate.WaitAsync();
        try
        {
            await using var stream = await SaveManager.CurrentAuth.GraphClient
                .Drives[project.DriveId]
                .Items[project.FolderId]
                .ItemWithPath(project.FileName)
                .Content
                .GetAsync();
            if (stream == null)
                return;
            using var document = await JsonDocument.ParseAsync(stream);
            if (document.RootElement.TryGetProperty("Object_name", out var property))
            {
                string? objectName = property.GetString();
                if (!string.IsNullOrWhiteSpace(objectName))
                {
                    project.ObjectName = objectName;
                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        cloudItem.ObjectName = objectName;
                    });
                }
            }
        }
        catch
        {
            // Datei evtl. (noch) nicht lesbar / kein Object_name vorhanden.
        }
        finally
        {
            _objectNameLookupGate.Release();
        }
    }

    private async void OnItemTapped(object? sender, TappedEventArgs e)
    {
        if (e.Parameter is not CloudItem selectedItem)
            return;

        if (selectedItem.IsFolder && ProjectsAreTerminal)
        {
            if (_isNavigating)
                return;

            var detectedProject = await GetProjectAsync(selectedItem);
            if (detectedProject != null)
            {
                if (IsJsonMode)
                    await DownloadProjectAsync(detectedProject);
                else
                    await this.ShowPopupAsync(new PopupAlert(
                        string.Format(AppResources.ordner_ist_bereits_projekt, detectedProject.DisplayName),
                        AppResources.info), Settings.PopupOptions);
                return;
            }
        }

        // Ordner öffnen (auch geteilte Ordner – dann wechselt das Drive)
        if (selectedItem.IsFolder)
        {
            if (_isNavigating)
                return;
            _isNavigating = true;
            try
            {
                await BusyService.ShowAsync(AppResources.verzeichnis_wird_geladen);

                if (!await LoadFolderContentAsync(selectedItem.DriveId, selectedItem.Id))
                    return; // Breadcrumbs bleiben unverändert

                if (Breadcrumbs.Count > 0)
                    Breadcrumbs.Last().IsLast = false;
                Breadcrumbs.Add(new BreadcrumbItem
                {
                    DriveId = selectedItem.DriveId,
                    Id = selectedItem.Id,
                    Name = selectedItem.Name,
                    IsLast = true
                });
                ScrollBreadcrumbsToRight();
            }
            finally
            {
                await BusyService.HideAsync();
                _isNavigating = false;
            }
            return;
        }

        // Plan-Modus: Datei an-/abwählen
        if (IsPlanMode)
        {
            if (!selectedItem.IsCheckable)
                return;

            string key = FileKey(selectedItem.DriveId, selectedItem.Id);
            if (_pickedFiles.Remove(key))
                selectedItem.IsChecked = false;
            else
            {
                _pickedFiles[key] = new CloudFileSelection(selectedItem.DriveId, selectedItem.Id, selectedItem.Name);
                selectedItem.IsChecked = true;
            }

            OnPropertyChanged(nameof(HasSelectedFiles));
            OnPropertyChanged(nameof(PlanActionText));
            return;
        }

        // Export-Modus: Dateiname übernehmen (zum Überschreiben)
        if (IsExportMode)
        {
            ExportFileName = selectedItem.Name;
            return;
        }

        // Nur im JSON-Modus können Dateien ausgewählt werden
        if (!IsJsonMode)
            return;
        if (!selectedItem.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            return;
        if (selectedItem.RemoteProject == null)
        {
            await this.ShowPopupAsync(new PopupAlert(AppResources.fehler_beim_herunterladen_des_projekts, AppResources.fehler), Settings.PopupOptions);
            return;
        }

        await DownloadProjectAsync(selectedItem.RemoteProject);
    }

    private async Task DownloadProjectAsync(RemoteProjectDto project)
    {
        string projectName = project.DisplayName;
        var popup = new PopupDualResponse(string.Format(AppResources.projekt_wirklich_herunterladen, projectName), AppResources.info);
        var result = await this.ShowPopupAsync<DualPopupResult>(popup, Settings.PopupOptions);
        if (result?.Result is not DualPopupResult.Ok) return;

        try
        {
            await BusyService.ShowAsync(AppResources.projekt_wird_heruntergeladen);
            bool success = await SaveManager.DownloadRemoteProjectAsync(project);
            await BusyService.HideAsync();
            if (success)
            {
                await this.ShowPopupAsync(new PopupAlert(AppResources.projekt_erfolgreich_heruntergeladen, AppResources.info), Settings.PopupOptions);
                await Navigation.PopAsync();
            }
            else
            {
                await this.ShowPopupAsync(new PopupAlert(AppResources.fehler_beim_herunterladen_des_projekts, AppResources.fehler), Settings.PopupOptions);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Fehler beim Herunterladen des Projekts: {ex}");
            await BusyService.HideAsync();
            await this.ShowPopupAsync(new PopupAlert(ex.Message, AppResources.fehler), Settings.PopupOptions);
        }
    }

    private async void OnBreadcrumbTapped(object? sender, TappedEventArgs e)
    {
        var tappedItem = e.Parameter as BreadcrumbItem ?? (sender as Element)?.BindingContext as BreadcrumbItem;
        if (tappedItem == null || tappedItem.IsLast || _isNavigating)
            return;

        int targetIndex = Breadcrumbs.IndexOf(tappedItem);
        if (targetIndex == -1)
            return;

        _isNavigating = true;
        try
        {
            await BusyService.ShowAsync(AppResources.verzeichnis_wird_geladen);

            if (!await LoadFolderContentAsync(tappedItem.DriveId, tappedItem.Id))
                return;

            while (Breadcrumbs.Count > targetIndex + 1)
                Breadcrumbs.RemoveAt(Breadcrumbs.Count - 1);
            Breadcrumbs.Last().IsLast = true;
            ScrollBreadcrumbsToRight();
        }
        finally
        {
            await BusyService.HideAsync();
            _isNavigating = false;
        }
    }

    private async void OnConfirmFilesClicked(object? sender, EventArgs e)
    {
        if (!IsPlanMode || _pickedFiles.Count == 0 || _isImporting)
            return;

        _isImporting = true;
        List<FileResult> files;

        try
        {
            await BusyService.ShowAsync(AppResources.dateien_werden_heruntergeladen);
            files = await CloudFileDownloader.DownloadAsync(
                _pickedFiles.Values.ToList(),
                Path.Combine(Settings.CacheDirectory, "cloud_import"),
                (current, total) => BusyService.SetMessageAsync(
                    string.Format(AppResources.datei_x_von_y_wird_heruntergeladen, current, total)));
        }
        catch (Exception ex)
        {
            await BusyService.HideAsync();
            await this.ShowPopupAsync(new PopupAlert(ex.Message, AppResources.fehler), Settings.PopupOptions);
            _isImporting = false;
            return;
        }

        await BusyService.HideAsync();

        // Picker in EINER Navigation durch LoadPDFPages ersetzen (kein Pop + Push)
        await Shell.Current.GoToAsync("../loadPdfImages", new ShellNavigationQueryParameters
    {
        { "files", files }
    });
    }

    private async void OnSelectFolderClicked(object? sender, EventArgs e)
    {
        if (Breadcrumbs.Count == 0 || string.IsNullOrEmpty(CurrentDriveId))
            return;

        var current = Breadcrumbs.Last();

        // Export-Modus: nur Ordner zurückgeben, Upload macht ExportSettings
        if (IsExportMode)
        {
            string? fileName = NormalizeExportFileName(ExportFileName);
            if (fileName == null)
            {
                await this.ShowPopupAsync(new PopupAlert(AppResources.ungueltiger_dateiname, AppResources.fehler), Settings.PopupOptions);
                return;
            }
            bool exists = CloudItems.Any(i => !i.IsFolder && string.Equals(i.Name, fileName, StringComparison.OrdinalIgnoreCase));
            if (exists)
            {
                var popup = new PopupDualResponse(string.Format(AppResources.datei_existiert_ueberschreiben, fileName), AppResources.info);
                var result = await this.ShowPopupAsync<DualPopupResult>(popup, Settings.PopupOptions);
                if (result?.Result is not DualPopupResult.Ok)
                    return;
            }
            _pickedFolder = new CloudFolderSelection(current.DriveId, current.Id, current.Name, fileName);
            await Navigation.PopAsync();
            CompleteFolderPick();
            return;
        }

        if (!IsFolderMode)
            return;

        bool isSuccess = false;
        try
        {
            string newFolderName = SaveManager.GetNewCloudProjectFolderName();
            if (CloudItems.Any(i => i.IsFolder && string.Equals(i.Name, newFolderName, StringComparison.OrdinalIgnoreCase)))
            {
                await this.ShowPopupAsync(new PopupAlert(
                    string.Format(AppResources.projektordner_existiert_bereits, newFolderName),
                    AppResources.fehler), Settings.PopupOptions);
                return;
            }

            await BusyService.ShowAsync(AppResources.projekt_wird_hochgeladen);
            var (success, driveId, folderId) =
                await SaveManager.CreateAndSyncNewCloudProjectAsync(current.DriveId, current.Id);
            isSuccess = success;
            // CloudDriveId/CloudFolderId setzt und speichert CreateAndSyncNewCloudProjectAsync bereits
            // (GlobalJson.SaveToFile). Das fruehere manuelle File.WriteAllText ist daher entfallen.
        }
        catch (Exception ex)
        {
            await this.ShowPopupAsync(new PopupAlert(ex.Message, AppResources.fehler), Settings.PopupOptions);
        }
        finally
        {
            await BusyService.HideAsync();
        }

        if (isSuccess)
            await Navigation.PopAsync();
        else
            await this.ShowPopupAsync(new PopupAlert(AppResources.projektverzeichnis_cloud_konnte_nicht_erstellt_werden, AppResources.fehler), Settings.PopupOptions);
    }

    /// <summary>
    /// Bereinigt den Dateinamen und ergänzt .docx. null = ungültig.
    /// </summary>
    private static string? NormalizeExportFileName(string? input)
    {
        string name = input?.Trim() ?? string.Empty;
        if (name.Length == 0)
            return null;
        char[] invalid = ['"', '*', ':', '<', '>', '?', '/', '\\', '|'];
        if (name.IndexOfAny(invalid) >= 0 || name.EndsWith('.'))
            return null;
        if (!name.EndsWith(".docx", StringComparison.OrdinalIgnoreCase))
            name += ".docx";
        return name;
    }

    private async void ScrollBreadcrumbsToRight()
    {
        await Task.Delay(50);
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                double contentWidth = BreadcrumbScrollView.ContentSize.Width;
                double viewportWidth = BreadcrumbScrollView.Width;
                if (contentWidth > viewportWidth)
                    await BreadcrumbScrollView.ScrollToAsync(contentWidth - viewportWidth, 0, true);
            }
            catch
            {
                // Fallback falls die Viewport-Berechnung beim ersten Laden hakt
            }
        });
    }

    /// <summary>
    /// Öffnet den Picker im Export-Modus und liefert Ordner + Dateiname zurück
    /// (null = abgebrochen).
    /// </summary>
    public static async Task<CloudFolderSelection?> PickExportFolderAsync(string? defaultFileName = null)
    {
        _folderPickTcs?.TrySetResult(null);
        var tcs = new TaskCompletionSource<CloudFolderSelection?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _folderPickTcs = tcs;
        _pendingExportFileName = defaultFileName ?? string.Empty;
        try
        {
            await Shell.Current.GoToAsync($"cloudPickerPage?mode={CloudPickerMode.SelectExportFolder}");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"CloudPicker konnte nicht geöffnet werden: {ex}");
            _folderPickTcs = null;
            return null;
        }
        return await tcs.Task;
    }

    private void CompleteFolderPick()
    {
        if (!IsExportMode)
            return;
        var tcs = _folderPickTcs;
        _folderPickTcs = null;
        tcs?.TrySetResult(_pickedFolder);
    }

    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);
        if (!Navigation.NavigationStack.Contains(this))
            CompleteFolderPick();
    }

    public new event PropertyChangedEventHandler? PropertyChanged;

    protected new void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName ?? string.Empty));
    }
}

public partial class BreadcrumbItem : INotifyPropertyChanged
{
    private bool _isLast;
    public string DriveId { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    public bool IsLast
    {
        get => _isLast;
        set
        {
            _isLast = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsLast)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed partial class CloudItemGroup(string title, IEnumerable<CloudItem> items, string? hint = null) : List<CloudItem>(items)
{
    public string Title { get; } = title;
    public string? Hint { get; } = hint;
    public bool HasHint => !string.IsNullOrEmpty(Hint);
}

public sealed record CloudFolderSelection(string DriveId, string FolderId, string FolderName, string FileName);

public sealed record CloudFileSelection(string DriveId, string ItemId, string FileName);

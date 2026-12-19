using SkiaSharp;

namespace SnapDoc.Models;

internal class SettingsModel
{
    public double? OsBaseScale { get; set; } // Basis-Skalierung für das Betriebssystem
    public string? DefaultJson { get; set; } // Standard JSON-Datei für die App
    public int? PinMinScaleLimit { get; set; } // Skalierungsgrenze für Pins (Minimum)
    public int? PinMaxScaleLimit { get; set; } // Skalierungsgrenze für Pins (Maximum)
    public int? MapIconSize { get; set; } // Größe der Karten-Icons auf swisstopo
    public int? MapIcon { get; set; } // Ausgewähltes Karten-Icon auf swisstopo
    public int? PinPlaceMode { get; set; } // Modus zum Platzieren der Pins
    public double? PinDuplicateOffset { get; set; } // Abstand, um den Pins bei der Platzierung verschoben werden, wenn sich bereits ein Pin an der Position befindet
    public int? IconSortCrit { get; set; } // Kriterium zur Sortierung der Icons
    public int? PinSortCrit { get; set; } // Kriterium zur Sortierung der Pins
    public int? IconCategory { get; set; } // Icon-Kategorie
    public bool? IsPlanRotateLocked { get; set; } // Planrotation sperren
    public bool? IsShowLockBadges { get; set; } // Sperr-Icons auf den Pins anzeigen
    public bool? IsShowPinPhotoPreview { get; set; } // Zeige Foto-Thumbnails neben den Pins
    public bool? IsPlanListThumbnails { get; set; } // Planliste mit Thumbnails anzeigen
    public bool? IsHideInactivePlans { get; set; } // Inaktive Pläne in der Planliste ausblenden
    public bool? IsPinAutoLock { get; set; } // Pin nach Platzierung automatisch sperren
    public int? MaxPdfPixelCount { get; set; } // Maximale Pixelanzahl eines PDF-Bildes beim Import
    public int? PdfFullViewDpi { get; set; } // DPI für die vollständige PDF-Anzeige
    public int? PdfThumbDpi { get; set; } // DPI der PDF-Thumbnails im Import-Dialog
    public int? SelectedColorTheme { get; set; } // App-Farbschema
    public int? SelectedAppTheme { get; set; } // App-Design (Hell/Dunkel)
    public int? SelectedAppLanguage { get; set; } // App-Sprache
    public bool? IsPlanExport { get; set; } // Pläne im Bericht exportieren
    public bool? IsPosImageExport { get; set; } // Positionsbilder im Bericht exportieren
    public bool? IsPinIconExport { get; set; } // Pin-Icons im Bericht exportieren
    public bool? IsImageExport { get; set; } // Fotos im Bericht exportieren
    public bool? IsFotoOverlayExport { get; set; } // Foto-Overlays im Bericht exportieren
    public int? MaxFotoExportSize { get; set; } // Maximale Bildabmessung der Fotos im Worddokument (Breite oder Höhe in Pixel)
    public int? MaxPlanExportSize { get; set; } // Maximale Bildabmessung der Pläne im Worddokument (Breite oder Höhe in Pixel)
    public string? PinLabelPrefix { get; set; } // Präfix für Pin-Beschriftungen
    public double? PinLabelFontSize { get; set; } // Schriftgröße der Pin-Beschriftungen
    public double? PinExportSize { get; set; } // Größe der Pins im Bericht in Milimeter
    public int? PinPosCropExportSize { get; set; } // Größe der zugeschnittenen Pin-Position-Bilder im Bericht
    public bool? IconGalleryGridView { get; set; } // Modus der Icon-Galerie (Raster oder Liste)
    public bool? PhotoGalleryGridView { get; set; } // Modus der Foto-Galerie (Raster oder Liste)
    public bool? PinListCompactView { get; set; } // Modus der Pin-Liste (Kompakt oder Normal)
    public int? FotoThumbSize { get; set; } // Thumbnail-Größe der Fotos (minimale Kantenlänge)
    public int? FotoThumbQuality { get; set; } // Thumbnail Kompressionsqualität (0-100)
    public int? FotoQuality { get; set; } // Foto Kompressionsqualität (0-100)
    public int? PlanQuality { get; set; } // Plan Kompressionsqualität (0-100)
    public int? PlanPreviewSize { get; set; } // Grösse Planvorschau im PDF-Import-Dialog
    public int? PlanThumbSize { get; set; } // Grösse Plan-Thumbnail in der Planliste
    public int? FotoPreviewSize { get; set; } // Grösse Fotovorschau in der Foto-Galerie
    public int? IconPreviewSize { get; set; } // Grösse der Icons in der Icon-Auswahl
    public int? GridViewMinColumns { get; set; } // Minimale Spaltenanzahl im Rastermodus
    public double? DefaultPinZoom { get; set; } // Standard Zoomstufe für Pins
    public double? GpsResponseTimeOut { get; set; } // Maximale Wartezeit auf GPS-Daten
    public float? GpsMinTimeUpdate { get; set; } // Minimale Zeitänderung für GPS-Updates
    public bool? IsGpsActive { get; set; } // GPS Ein/Aus
    public int? SelectedCameraTool { get; set; } // Ausgewähltes Kamera-Tool / 0 = Auto, 1 = System Kamera, 2 = Maui.Camera
    public double? CaptureRatio { get; set; } // Seitenverhältnis für die Kameraaufnahme
    public string? EditorTheme { get; set; } // Json Editor Thema
    public float? PolyLineHandleRadius { get; set; } // Radius der Griffe für Polylinien
    public float? PolyLineHandleTouchRadius { get; set; } // Touch-Radius der Griffe für Polylinien
    public SKPoint? TouchLiftDp { get; set; } // Versatz für Touch-Lift-Operationen
    public int? DoubleClickThresholdMs { get; set; } // Zeitspanne für Doppelklick-Erkennung in Millisekunden
    public string? PolyLineHandleColor { get; set; } // Farbe der Griffe für Polylinien (Hex-Wert)
    public string? PolyLineStartHandleColor { get; set; } // Farbe des Start-Griffs für Polylinien (Hex-Wert)
    public byte? PolyLineHandleAlpha { get; set; } // Alpha-Wert der Griffe für Polylinien (Hex-Wert)
    public Point? CustomPinOffset { get; set; } // Offset für die CustomPins unterschiedlich nach Betriebssystem
    public string? DefaultPinIcon { get; set; } // Standard Pin Icon
    public int? MaxTileCache { get; set; } // Maximale Anzahl der zwischengespeicherten Kartenkacheln
    public int? TileSize { get; set; } // Größe der Kartenkacheln
    public int? MaxZoomLevel { get; set; } // Anzahl der LOD-Stufen für die Kartenkacheln
    public bool? ShowFpsCounter { get; set; } // FPS-Zähler in der Kartenansicht anzeigen
    public bool? IsLoupeEnabled { get; set; } // Lupe aktivieren/deaktivieren
    public float? LoupeRadius { get; set; } // Radius der Lupe in Pixeln
    public float? LoupeZoomFactor { get; set; } // Zoomfaktor der Lupe
    public bool? IsMoveOffsetEnabled { get; set; } // Verschiebung der Pins beim Verschieben aktivieren/deaktivieren
    public float? LockIconOffset { get; set; } // Offset der Sperr-Icons auf den Pins
    public float? LockIconSize { get; set; } // Größe der Sperr-Icons auf den Pins
    public byte? LockIconOpacity { get; set; } // Transparenz der Sperr-Icons auf den Pins
    public int? MaxPreviewPhotos { get; set; } // Maximale Anzahl der Fotos, die in der Vorschau angezeigt werden
    public float? PreviewZoomThreshold { get; set; } // Zoomstufe, ab der die Foto-Vorschau angezeigt wird
    public int? PreviewSizeDp { get; set; } // Größe der Foto-Vorschau in Dp
    public bool? IsLastPinPhotoFirst { get; set; } // Reihenfolge der Fotos in der Vorschau (neueste zuerst)
    public int? ParallelDownloads { get; set; } // Anzahl paralleler Downloads
    public int? ParallelUploads { get; set; } // Anzahl paralleler Uploads
    public int? CloudPollingIntervall { get; set; } // Intervall für die Cloud-Abfrage in Sekunden
    public int? TombstoneKeepDays { get; set; } // Anzahl Tage, die gelöschte Elemente (Tombstones) in der Cloud behalten werden
    public List<string>? ColorList { get; set; } // Systemweite Farbliste (Hex-Werte)
    public List<PriorityItem>? PriorityItems { get; set; } // Liste der Prioritätsstufen (Name und Hex-Farbcode)
    public List<StylePickerItem>? StyleTemplateItems { get; set; } // Liste der Stilvorlagen für den Stil-Editor
}
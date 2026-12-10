using CommunityToolkit.Mvvm.ComponentModel;
using SnapDoc.Services.Cloud;

namespace SnapDoc.Models;

public partial class CloudItem : ObservableObject
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsFolder { get; set; }
    public string DriveId { get; set; } = string.Empty;
    public DateTimeOffset? LastModified { get; set; }
    public RemoteProjectDto? RemoteProject { get; set; }
    public bool IsCheckable { get; set; }
    public bool OpensAsProject { get; set; }
    public bool DimWhenProject { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Icon), nameof(ShowChevron), nameof(ShowSubtitle), nameof(LastModifiedText), nameof(ItemOpacity), nameof(ShowDownloadIcon))]
    public partial bool IsProject { get; set; }
    [ObservableProperty] public partial bool? IsChecked { get; set; }
    [ObservableProperty] public partial string? ObjectName { get; set; }

    partial void OnObjectNameChanged(string? value)
    {
        OnPropertyChanged(nameof(DisplayName));
    }

    public bool IsBackNavigation => Id == "..";
    private bool IsTerminalProject => IsProject && OpensAsProject;
    public bool ShowChevron => IsFolder && !IsBackNavigation && !IsTerminalProject;
    public bool ShowDownloadIcon => IsTerminalProject && !DimWhenProject;
    public bool ShowSubtitle => !IsFolder || IsProject;
    public double ItemOpacity => IsProject && DimWhenProject ? 0.5 : 1.0;

    // Gibt das Datum und die Uhrzeit formatiert zurück
    public string LastModifiedText => LastModified.HasValue
        ? LastModified.Value.ToLocalTime().ToString("dd.MM.yyyy | HH:mm")
        : string.Empty;

    public string Icon => IsBackNavigation
        ? MaterialIcons.Subdirectory_arrow_left
        : IsTerminalProject
            ? MaterialIcons.Home_work
            : IsFolder
                ? MaterialIcons.Folder
                : FileIcon;

    private string FileIcon => Path.GetExtension(Name).ToLowerInvariant() switch
    {
        ".pdf" => MaterialIcons.Picture_as_pdf, ".jpg" or ".jpeg" or ".png" => MaterialIcons.Image,
        _ => MaterialIcons.Description
    };

    public string DisplayName => IsBackNavigation
        ? "Übergeordneter Ordner"
        : (string.IsNullOrWhiteSpace(ObjectName) ? Name : ObjectName);
}

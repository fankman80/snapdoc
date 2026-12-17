#nullable disable
using SnapDoc.Resources.Languages;
using System.ComponentModel;
using SnapDoc.Services;

namespace SnapDoc.Views;

public partial class PopupPinPhotoPreviewSettings : INotifyPropertyChanged
{
    private readonly int _initialPreviewSizeDp;
    private readonly int _initialMaxPreviewPhotos;
    private readonly float _initialPreviewZoomThreshold;

    public PopupPinPhotoPreviewSettings(string okText = null, string cancelText = null)
    {
        InitializeComponent();
        okButtonText.Text = okText ?? AppResources.ok;
        cancelButtonText.Text = cancelText ?? AppResources.abbrechen;

        _initialPreviewSizeDp = SettingsService.Instance.PreviewSizeDp;
        _initialMaxPreviewPhotos = SettingsService.Instance.MaxPreviewPhotos;
        _initialPreviewZoomThreshold = SettingsService.Instance.PreviewZoomThreshold;

        BindingContext = this;
    }

    private async void OnOkClicked(object sender, EventArgs e)
    {
        try { await CloseAsync(); }
        catch (InvalidOperationException) { }
    }

    private async void OnCancelClicked(object sender, EventArgs e)
    {
        SettingsService.Instance.PreviewSizeDp = _initialPreviewSizeDp;
        SettingsService.Instance.MaxPreviewPhotos = _initialMaxPreviewPhotos;
        SettingsService.Instance.PreviewZoomThreshold = _initialPreviewZoomThreshold;

        try { await CloseAsync(); }
        catch (InvalidOperationException) { }
    }
}
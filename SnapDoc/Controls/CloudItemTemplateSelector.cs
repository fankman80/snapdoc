using SnapDoc.Models;

namespace SnapDoc.Controls;

public sealed class CloudItemTemplateSelector : DataTemplateSelector
{
    public DataTemplate FolderTemplate { get; set; } = null!;
    public DataTemplate FileTemplate { get; set; } = null!;

    protected override DataTemplate OnSelectTemplate(object item, BindableObject container)
        => item is CloudItem { IsFolder: true } ? FolderTemplate : FileTemplate;
}
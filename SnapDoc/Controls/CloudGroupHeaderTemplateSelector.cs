using SnapDoc.Views;

namespace SnapDoc.Controls;

public sealed class CloudGroupHeaderTemplateSelector : DataTemplateSelector
{
    public DataTemplate HeaderTemplate { get; set; } = null!;
    public DataTemplate HeaderWithHintTemplate { get; set; } = null!;

    protected override DataTemplate OnSelectTemplate(object item, BindableObject container)
        => item is CloudItemGroup { HasHint: true } ? HeaderWithHintTemplate : HeaderTemplate;
}
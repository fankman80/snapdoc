#nullable disable
using CommunityToolkit.Maui.Views;

namespace SnapDoc.Views;

public partial class PopupRadioPicker : Popup<string>
{
    private readonly string _initialSelection;

    private string _listTitle;
    public string ListTitle
    {
        get => _listTitle;
        set
        {
            if (_listTitle != value)
            {
                _listTitle = value;
                OnPropertyChanged();
            }
        }
    }

    public PopupRadioPicker(List<string> items, string currentSelection, string title = null)
    {
        InitializeComponent();
        BindingContext = this;

        _initialSelection = currentSelection ?? string.Empty;
        ListTitle = !string.IsNullOrEmpty(title) ? title : null;

        BindableLayout.SetItemsSource(RadioGroupContainer, items);
        RadioButtonGroup.SetSelectedValue(RadioGroupContainer, _initialSelection);
    }

    private async void OnRadioButtonCheckedChanged(object sender, CheckedChangedEventArgs e)
    {
        if (e.Value && sender is RadioButton radioButton)
        {
            var selectedValue = radioButton.Value?.ToString();

            if (selectedValue == _initialSelection)
                return;

            try { await CloseAsync(selectedValue); }
            catch (InvalidOperationException) { }
        }
    }

    private async void OnCancelClicked(object sender, EventArgs e)
    {
        try { await CloseAsync(null); }
        catch (InvalidOperationException) { }
    }
}
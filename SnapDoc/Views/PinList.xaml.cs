#nullable disable
using CommunityToolkit.Mvvm.Messaging;
using SnapDoc.Messages;
using SnapDoc.Resources.Languages;
using SnapDoc.Services;
using SnapDoc.Services.Cloud;
using System.Collections.ObjectModel;

namespace SnapDoc.Views;

public partial class PinList : ContentPage
{
    public Command<IconItem> IconTappedCommand { get; }
    public ObservableCollection<PinItem> DisplayPins { get; } = [];
    private readonly List<PinItem> _allPins = [];
    private string OrderDirection = "asc";

    public PinList()
    {
        InitializeComponent();
        BindingContext = this;

        WeakReferenceMessenger.Default.Register<PinList, PinDeletedMessage>(this, (r, m) =>
        MainThread.BeginInvokeOnMainThread(() => r.RemovePin(m.Value)));

        WeakReferenceMessenger.Default.Register<PinList, PinAddedMessage>(this, (r, m) =>
        MainThread.BeginInvokeOnMainThread(() =>
        {
            var (planId, pinId) = m.Value;
            r.AddPin(planId, pinId);
        }));

        WeakReferenceMessenger.Default.Register<PinList, PinChangedMessage>(this, (r, m) =>
        MainThread.BeginInvokeOnMainThread(() => r.RefreshPinIcon(m.Value)));
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        Dispatcher.Dispatch(async () =>
        {
            await Task.Delay(100);

            LoadPins();

            SortPicker.SelectedIndexChanged += OnSortPickerChanged;
        });
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();

        SortPicker.SelectedIndexChanged -= OnSortPickerChanged;
    }

    private void RefreshPinIcon(string pinId)
    {
        var item = _allPins.FirstOrDefault(p => p.SelfId == pinId);
        item?.RefreshIcon();
    }

    private void LoadPins()
    {
        foreach (var item in _allPins) item.Dispose();
        _allPins.Clear();

        foreach (var plan in SyncOps.LivePlans(GlobalJson.Data))
        {
            foreach (var pin in SyncOps.LivePins(plan.Value))
                _allPins.Add(new PinItem(pin.Value));
        }

        ApplyFilterAndSort();
    }

    private void RemovePin(string pinId)
    {
        var item = _allPins.FirstOrDefault(p => p.SelfId == pinId);
        if (item == null) return;

        _allPins.Remove(item);
        item.Dispose();
        ApplyFilterAndSort();
    }

    private void AddPin(string planId, string pinId)
    {
        if (_allPins.Any(p => p.SelfId == pinId)) return;

        if (!SyncOps.TryGetLivePlan(planId, out var plan) ||
            !SyncOps.TryGetLivePin(plan, pinId, out var pinData))
            return;

        _allPins.Add(new PinItem(pinData));
        ApplyFilterAndSort();
    }

    private void ApplyFilterAndSort()
    {
        if (SortPicker.SelectedItem == null) return;

        var selectedCrit = SortPicker.SelectedItem.ToString();
        SettingsService.Instance.PinSortCrit = selectedCrit;

        var searchText = SearchEntry.Text?.ToLower() ?? string.Empty;
        var query = _allPins.Where(pin =>
            string.IsNullOrWhiteSpace(searchText) ||
            (pin.OnPlanId?.Contains(searchText, StringComparison.OrdinalIgnoreCase) ?? false) ||
            (pin.PinLocation?.Contains(searchText, StringComparison.OrdinalIgnoreCase) ?? false) ||
            (pin.PinName?.Contains(searchText, StringComparison.OrdinalIgnoreCase) ?? false) ||
            (pin.PinDesc?.Contains(searchText, StringComparison.OrdinalIgnoreCase) ?? false)
        );

        var priorityOrder = PriorityService.PickerKeys();   // "" steht an Position 0
        int PriorityRank(string key)
        {
            int i = priorityOrder.FindIndex(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            return i < 0 ? int.MaxValue : i;   // unbekannte Keys ans Ende
        }

        object keySelector(PinItem pin)
        {
            var crits = SettingsService.Instance.PinSortCrits;
            if (selectedCrit == crits[0]) return pin.OnPlanId;
            if (selectedCrit == crits[1]) return pin.PinIcon;
            if (selectedCrit == crits[2]) return pin.PinLocation;
            if (selectedCrit == crits[3]) return pin.PinName;
            if (selectedCrit == crits[4]) return pin.IsAllowExport;
            if (selectedCrit == crits[5]) return pin.Time;
            if (selectedCrit == crits[6]) return PriorityRank(pin.PriorityKey);
            if (selectedCrit == crits[7]) return pin.CreatedBy;
            return pin.Time; // Default
        }

        var sorted = OrderDirection == "asc"
            ? [.. query.OrderBy(keySelector)]
            : query.OrderByDescending(keySelector).ToList();

        MainThread.BeginInvokeOnMainThread(() => {
            DisplayPins.Clear();
            foreach (var item in sorted)
            {
                DisplayPins.Add(item);
            }
            PinCounterLabel.Text = PluralHelper.Format(DisplayPins.Count, AppResources.pin_count_one, AppResources.pin_count_other);
        });
    }

    private async void OnPinClicked(object sender, EventArgs e)
    {
        var button = sender as Button;
        string planId = button.AutomationId;
        string pinId = button.ClassId;

        await Shell.Current.GoToAsync($"///{planId}?pinZoom={pinId}");
    }

    private async void OnPinIconClicked(object sender, EventArgs e)
    {
        var button = sender as Image;
        string planId = button.AutomationId;
        string pinId = button.ClassId;

        if (!SyncOps.TryGetLivePlan(planId, out var plan)) return;
        if (!SyncOps.TryGetLivePin(plan, pinId, out var pinData)) return;
        if (pinData.IsCustomPin) return; ;

        await Shell.Current.GoToAsync($"icongallery?planId={planId}&pinId={pinId}");
    }

    private async void OnEditClicked(object sender, EventArgs e)
    {
        if (sender is not VisualElement element) return;
        if (element.BindingContext is not PinItem item) return;

        await Shell.Current.GoToAsync($"setpin?planId={item.OnPlanId}&pinId={item.SelfId}");
    }

    private void OnAllowExportClicked(object sender, EventArgs e)
    {
        if (sender is Button { BindingContext: PinItem item })
            item.IsAllowExport = !item.IsAllowExport; // speichert selbst
    }

    private void OnSortPickerChanged(object sender, EventArgs e)
    {
        ApplyFilterAndSort();
        SettingsService.Instance.SaveSettings();
    }

    private void OnSortDirectionClicked(object sender, EventArgs e)
    {
        OrderDirection = (OrderDirection == "asc") ? "desc" : "asc";
        SortDirection.ScaleY *= -1;
        ApplyFilterAndSort();
    }

    private void SearchEntry_TextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyFilterAndSort();
    }
}

#nullable disable
using CommunityToolkit.Mvvm.Messaging;
using SnapDoc.Messages;
using SnapDoc.Resources.Languages;
using SnapDoc.Services;
using SnapDoc.Services.Cloud;

namespace SnapDoc.Views;

public partial class PinList : ContentPage
{
    private readonly List<PinItem> _allPins = [];
    private string OrderDirection = "asc";
    private bool _isActiveToggle;
    private CancellationTokenSource _refreshCts;
    public bool IsActiveToggle
    {
        get => _isActiveToggle;
        set
        {
            if (_isActiveToggle == value) return;

            _isActiveToggle = value;
            OnPropertyChanged();
            ApplyFilterAndSorting();
        }
    }

    public PinList()
    {
        InitializeComponent();
        BindingContext = this;

        ApplyListMode();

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

    protected override void OnAppearing()
    {
        base.OnAppearing();

        UpdateCompactToggleIcon();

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

        _refreshCts?.Cancel();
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

        ApplyFilterAndSorting();
    }

    private void RemovePin(string pinId)
    {
        var item = _allPins.FirstOrDefault(p => p.SelfId == pinId);
        if (item == null) return;
        _allPins.Remove(item);
        item.Dispose();
        RequestRefresh();
    }

    private void AddPin(string planId, string pinId)
    {
        if (_allPins.Any(p => p.SelfId == pinId)) return;
        if (!SyncOps.TryGetLivePlan(planId, out var plan) ||
            !SyncOps.TryGetLivePin(plan, pinId, out var pinData))
            return;
        _allPins.Add(new PinItem(pinData));
        RequestRefresh();
    }

    private void OnFilterInactiveClicked(object sender, EventArgs e)
    {
        IsActiveToggle = !IsActiveToggle;
    }

    private void RequestRefresh()
    {
        _refreshCts?.Cancel();
        _refreshCts?.Dispose();
        _refreshCts = new CancellationTokenSource();
        var token = _refreshCts.Token;

        Dispatcher.Dispatch(async () =>
        {
            try
            {
                await Task.Delay(150, token);
                ApplyFilterAndSorting();
            }
            catch (TaskCanceledException) { }
        });
    }

    private void ApplyFilterAndSorting()
    {
        _refreshCts?.Cancel();

        if (_allPins == null || SortPicker.SelectedItem?.ToString() is not { } selectedCrit) return;
        SettingsService.Instance.PinSortCrit = selectedCrit;

        // 1. Filtern
        var searchText = SearchEntry.Text?.Trim() ?? string.Empty;
        var filtered = _allPins
            .Where(p => !IsActiveToggle || p.IsAllowExport)
            .Where(p => MatchesSearch(p, searchText));

        // 2. Sortieren
        var keySelector = GetSortKeySelector(selectedCrit);
        List<PinItem> result = OrderDirection == "asc"
            ? [.. filtered.OrderBy(keySelector)]
            : [.. filtered.OrderByDescending(keySelector)];

        // 3. Anzeigen – ein einziges Reset statt Clear + n × Add
        PinCollection.ItemsSource = result;
        PinCounterLabel.Text = PluralHelper.Format(result.Count, AppResources.pin_count_one, AppResources.pin_count_other);
    }

    private static bool MatchesSearch(PinItem pin, string searchText) =>
        string.IsNullOrEmpty(searchText) ||
        ContainsIgnoreCase(pin.PlanDisplay, searchText) ||
        ContainsIgnoreCase(pin.PinLocation, searchText) ||
        ContainsIgnoreCase(pin.PinName, searchText) ||
        ContainsIgnoreCase(pin.PinDesc, searchText);

    private static bool ContainsIgnoreCase(string value, string searchText) =>
        value?.Contains(searchText, StringComparison.OrdinalIgnoreCase) == true;

    private static Func<PinItem, object> GetSortKeySelector(string selectedCrit)
    {
        var crits = SettingsService.Instance.PinSortCrits;
        var priorityOrder = PriorityService.PickerKeys(); // "" steht an Position 0

        return crits.IndexOf(selectedCrit) switch
        {
            0 => p => p.OnPlanId,
            1 => p => p.PinIcon,
            2 => p => p.PinLocation,
            3 => p => p.PinName,
            4 => p => p.IsAllowExport,
            5 => p => p.Time,
            6 => p => PriorityRank(priorityOrder, p.PriorityKey),
            7 => p => p.CreatedBy,
            _ => p => p.Time
        };
    }

    private static int PriorityRank(List<string> priorityOrder, string key)
    {
        int i = priorityOrder.FindIndex(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
        return i < 0 ? int.MaxValue : i; // unbekannte Keys ans Ende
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
        ApplyFilterAndSorting();
        SettingsService.Instance.SaveSettings();
    }

    private void OnSortDirectionClicked(object sender, EventArgs e)
    {
        OrderDirection = (OrderDirection == "asc") ? "desc" : "asc";
        SortDirection.ScaleY *= -1;
        ApplyFilterAndSorting();
    }

    private void SearchEntry_TextChanged(object sender, TextChangedEventArgs e)
    {
        RequestRefresh();
    }

    private void OnCompactViewClicked(object sender, EventArgs e)
    {
        SettingsService.Instance.PinListCompactView = !SettingsService.Instance.PinListCompactView;
        SettingsService.Instance.SaveSettings();
        ApplyListMode();
    }

    private void ApplyListMode()
    {
        var key = SettingsService.Instance.PinListCompactView ? "CompactPinTemplate" : "NormalPinTemplate";
        PinCollection.ItemTemplate = (DataTemplate)Resources[key];
        PinCollection.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical)
        {
            ItemSpacing = SettingsService.Instance.PinListCompactView ? 4 : 8
        };
        UpdateCompactToggleIcon();
    }

    private void UpdateCompactToggleIcon()
    {
        CompactToggle.Text = SettingsService.Instance.PinListCompactView ? MaterialIcons.Density_medium : MaterialIcons.Density_small;
    }
}

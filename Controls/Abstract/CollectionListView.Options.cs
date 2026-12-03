using System.ComponentModel;
using CollectionLib.Controls.Components;
using CollectionLib.Controls.Components.Search;
using CollectionLib.Enums;
using CollectionLib.Models;
using CollectionLib.Resources.ExtensionResources;
using GroupLib.Models;
using SortLib.Enums;
using SortLib.Models;
using WhereLib.Models;

namespace CollectionLib.Controls.Abstract;

public abstract partial class CollectionListView<
    TItem,TFilterParameter,TSearchParameter,TGroupParameter,TSortParameter,TFilterRule,TSearchRule,TGroupRule,TSortRule>
    where TItem : class, INotifyPropertyChanged
    where TFilterParameter : struct, Enum
    where TSearchParameter : struct, Enum
    where TGroupParameter : struct, Enum
    where TSortParameter : struct, Enum
    where TFilterRule : FilterRule<TFilterParameter>, new()
    where TSearchRule : SearchRule<TSearchParameter>, new()
    where TGroupRule : GroupRule<TGroupParameter>, new()
    where TSortRule : SortRule<TSortParameter>, new()
{
    private bool hasSynchronizedSortParameterOrder;
    private bool hasSynchronizedGroupParameterOrder;

    /// <summary>
    /// Determines whether the specified sort field is available for the current collection.
    /// </summary>
    /// <param name="parameter">The sort field to check.</param>
    /// <returns><see langword="true"/> when the field can be used in the sorting options.</returns>
    protected virtual bool IsSortParameterAvailable(TSortParameter parameter) => ItemsSource?.Count > 0;

    /// <summary>
    /// Determines whether the specified filter field is available for the current collection.
    /// </summary>
    /// <param name="parameter">The filter field to check.</param>
    /// <returns><see langword="true"/> when the field can be used in the filtering options.</returns>
    protected virtual bool IsFilterParameterAvailable(TFilterParameter parameter) => ItemsSource?.Count > 0;

    /// <summary>
    /// Gets the display name of a sorting algorithm.
    /// </summary>
    /// <param name="kind">The sorting algorithm to name.</param>
    /// <returns>The display name shown in the sorting options.</returns>
    protected virtual string GetSortKindDisplayName(SortKind kind) => kind.ToString();

    /// <summary>
    /// Gets whether the user may change the sorting algorithm from the sort context.
    /// Domain controls can hide this implementation detail while keeping developer configuration available.
    /// </summary>
    protected virtual bool IsSortAlgorithmSelectionEnabled => true;

    /// <summary>
    /// Provides a hook for derived controls to append domain-specific filtering options.
    /// </summary>
    protected virtual void OnAppendAdditionalFilterOptions() { }

    /// <summary>
    /// Provides a hook for derived controls to reset filter state not managed by the base collection controller.
    /// </summary>
    protected virtual void ClearAdditionalFilterState() { }

    /// <summary>
    /// Provides a hook for derived controls to append commands to the central options popup.
    /// </summary>
    protected virtual void AppendAdditionalCentralOptions() { }

    /// <summary>
    /// Builds the central popup containing the primary collection operations.
    /// </summary>
    protected virtual void OnBuildCentralContext()
    {
        if (ItemsSource is not { Count: > 0 })
        {
            AddPopupText("No items to configure.");

            return;
        }

        AddPopupButton("Search", CollectionListImageKeys.ListSearch, "list_search.svg", () => ShowPopup(PopupKind.SearchOptions, true));
        AddPopupButton("Sort", CollectionListImageKeys.ListSort, "list_sort.svg", () => ShowPopup(PopupKind.Sort, true));
        AddPopupButton("Filter", CollectionListImageKeys.ListFilter, "list_filter.svg", () => ShowPopup(PopupKind.Filter, true));
        AddPopupButton("Group", CollectionListImageKeys.ListGroup, "list_group.svg", () => ShowPopup(PopupKind.Group, true));
        AppendAdditionalCentralOptions();
    }

    /// <summary>
    /// Builds the popup section that configures searchable fields and search behavior.
    /// </summary>
    protected virtual void OnBuildSearchOptionsContext()
    {
        if (ItemsSource is not { Count: > 0 })
        {
            AddPopupText("Нет сообщений для поиска.");

            return;
        }

        CollectionListOptionDescriptor[] searchFieldOptions = SearchParameterValues
            .Select((parameter, index) =>
            {
                bool selected = selectedSearchParameters.Contains(parameter);

                return new CollectionListOptionDescriptor(
                    $"search:{parameter}",
                    SearchParameterNameSelector(parameter),
                    GetIcon(
                        selected ? CollectionListImageKeys.ListStateEnabled : CollectionListImageKeys.ListStateDisabled,
                        selected ? "list_state_enabled.svg" : "list_state_disabled.svg"),
                    () => ToggleSearchParameter(parameter),
                    AddDivider: SearchParameterValues.Skip(index + 1).Any(IsSearchParameterAvailable),
                    IsAvailable: () => IsSearchParameterAvailable(parameter));
            })
            .ToArray();

        AddPopupOptionSection("Поля поиска", searchFieldOptions);

        bool strict = ItemsSource.SearchOptions.IsStrict;
        CollectionListOptionDescriptor strictOption = new(
            "search:strict",
            "Точное совпадение целого значения",
            GetIcon(
                strict ? CollectionListImageKeys.ListStateEnabled : CollectionListImageKeys.ListStateDisabled,
                strict ? "list_state_enabled.svg" : "list_state_disabled.svg"),
            ToggleStrictSearch);

        AddPopupOptionSection(
            "Сопоставление",
            new[] { strictOption },
            addDivider: false,
            appendContent: section =>
            {
                SearchAccuracyOptionsView accuracyOptions = new();
                accuracyOptions.SetAccuracy(ItemsSource.SearchOptions.MaxLevenshteinDistance);
                accuracyOptions.AccuracyChanged += (_, value) =>
                {
                    viewController?.SetMaximumLevenshteinDistance(value);
                    UpdateSearchSettingsVisuals();
                };

                section.Children.Add(accuracyOptions);
            });

        AddPopupText("Режим и регистр переключаются иконками справа от строки поиска.");
        AddPopupText("Последнее выбранное поле поиска нельзя отключить.");
    }

    /// <summary>
    /// Builds the popup section that configures sort fields, their order, and the sorting algorithm.
    /// </summary>
    protected virtual void OnBuildSortContext()
    {
        if (ItemsSource is not { Count: > 0 })
        {
            AddPopupText("Нет сообщений для сортировки.");

            return;
        }

        AddPopupText("Нажатие переключает состояние: выключено → по возрастанию → по убыванию → выключено.");

        viewController?.SynchronizeSelectedSortKind();

        SortKind[] algorithms = Enum.GetValues<SortKind>();

        if (IsSortAlgorithmSelectionEnabled)
        {
            AddCollapsibleSection("Sorting algorithm", section =>
            {
                SortAlgorithmPickerView picker = new();

                picker.Configure(algorithms.Select(GetSortKindDisplayName), Array.IndexOf(algorithms, selectedSortKind));

                picker.SelectionChanged += (_, selectedIndex) =>
                {
                    if (ItemsSource is null) return;

                    selectedSortKind = algorithms[selectedIndex];
                };

                section.Children.Add(picker);
            });
        }

        SynchronizeSortParameterOrder();

        CollectionListOptionDescriptor[] sortOptions = sortParameterOrder
            .Select((parameter, index) =>
            {
                SortType? direction = viewController?.GetSortDirection(parameter);
                string resourceKey = direction is null
                    ? CollectionListImageKeys.ListStateDisabled
                    : direction == SortType.Ascending
                        ? CollectionListImageKeys.ListStateAscending
                        : CollectionListImageKeys.ListStateDescending;
                string iconFile = direction is null
                    ? "list_state_disabled.svg"
                    : direction == SortType.Ascending
                        ? "list_state_ascending.svg"
                        : "list_state_descending.svg";

                return new CollectionListOptionDescriptor(
                    $"sort:{parameter}",
                    SortParameterNameSelector(parameter),
                    GetIcon(resourceKey, iconFile),
                    () => CycleSort(parameter),
                    AddDivider: index != sortParameterOrder.Count - 1,
                    ReorderAction: ReorderSortParameters);
            })
            .ToArray();

        AddCollapsibleSection(
            "Критерии сортировки",
            section =>
            {
                foreach (CollectionListOptionDescriptor option in sortOptions) AddPopupOption(section, option);
            },
            initiallyExpanded: false,
            addDivider: false);

        ImageButton clearButton = CreateIconButton(CollectionListImageKeys.ListReset, "list_reset.svg", "Очистить сортировку", 34);

        clearButton.Clicked += (_, _) => ClearSorting();

        clearSortButton = clearButton;
        clearButton.IsVisible = ItemsSource.SortRules.Count > 0;

        PopupContent.Children.Add(clearButton);
    }

    private void CycleSort(TSortParameter parameter)
    {
        if (viewController is null) return;

        viewController.CycleSort(parameter);
        UpdateSortOptionState(parameter);
        UpdateAppliedIndicators();
        RenderItems();
    }

    private void UpdateSortOptionState(TSortParameter parameter)
    {
        SortType? direction = viewController?.GetSortDirection(parameter);
        string resourceKey = direction is null
            ? CollectionListImageKeys.ListStateDisabled
            : direction == SortType.Ascending
                ? CollectionListImageKeys.ListStateAscending
                : CollectionListImageKeys.ListStateDescending;
        string iconFile = direction is null
            ? "list_state_disabled.svg"
            : direction == SortType.Ascending
                ? "list_state_ascending.svg"
                : "list_state_descending.svg";

        SetPopupOptionState($"sort:{parameter}", resourceKey, iconFile);
    }

    /// <summary>
    /// Builds the popup section that configures the collection filter rules.
    /// </summary>
    protected virtual void OnBuildFilterContext()
    {
        if (ItemsSource is not { Count: > 0 })
        {
            AddPopupText("Нет сообщений для фильтрации.");

            return;
        }

        AddPopupText("Для каждого атрибута переключается состояние: все → да → нет.");

        TFilterParameter[] availableParameters = BooleanFilterParameterValues.Where(IsFilterParameterAvailable).ToArray();
        CollectionListOptionDescriptor[] filterOptions = availableParameters
            .Select((parameter, index) =>
            {
                bool? value = GetOwnedBooleanFilter(parameter);
                string resourceKey = value is null
                    ? CollectionListImageKeys.ListStateAll
                    : value.Value
                        ? CollectionListImageKeys.ListStateYes
                        : CollectionListImageKeys.ListStateNo;
                string iconFile = value is null
                    ? "list_state_all.svg"
                    : value.Value
                        ? "list_state_yes.svg"
                        : "list_state_no.svg";

                return new CollectionListOptionDescriptor(
                    $"filter:{parameter}",
                    FilterParameterNameSelector(parameter),
                    GetIcon(resourceKey, iconFile),
                    () => CycleBooleanFilter(parameter),
                    AddDivider: index != availableParameters.Length - 1,
                    IsAvailable: () => IsFilterParameterAvailable(parameter));
            })
            .ToArray();

        AddPopupOptionSection("Атрибуты сообщений", filterOptions);
        OnAppendAdditionalFilterOptions();

        clearFilterButton = AddPopupResetButton("Сбросить фильтрацию", ClearFilters);
        clearFilterButton.IsVisible = ItemsSource.FilterRules.Count > 0;
    }

    /// <summary>
    /// Builds the popup section that configures grouping fields and their display mode.
    /// </summary>
    protected virtual void OnBuildGroupContext()
    {
        if (ItemsSource is not { Count: > 0 })
        {
            AddPopupText("Нет сообщений для группировки.");

            return;
        }

        AddPopupText("Выбранные параметры образуют последовательные уровни дерева. Перетаскивайте строки, чтобы изменить их порядок.");

        SynchronizeGroupParameterOrder();

        CollectionListOptionDescriptor[] groupOptions = groupParameterOrder
            .Select((parameter, index) =>
            {
                bool selected = viewController?.IsGroupEnabled(parameter) == true;

                return new CollectionListOptionDescriptor(
                    $"group:{parameter}",
                    GroupParameterNameSelector(parameter),
                    GetIcon(
                        selected ? CollectionListImageKeys.ListStateEnabled : CollectionListImageKeys.ListStateDisabled,
                        selected ? "list_state_enabled.svg" : "list_state_disabled.svg"),
                    () => ToggleGroup(parameter),
                    AddDivider: index != groupParameterOrder.Count - 1,
                    ReorderAction: ReorderGroupParameters);
            })
            .ToArray();

        AddPopupOptionSection("Уровни группировки", groupOptions, addDivider: false);

        clearGroupButton = AddPopupResetButton("Сбросить группировку", ClearGrouping);
        clearGroupButton.IsVisible = ItemsSource.GroupRules.Count > 0;
    }

    /// <summary>
    /// Builds the popup section that configures item and list backgrounds.
    /// </summary>
    protected virtual void OnPopupOptionAvailabilityChanged() { }

    private void ToggleGroup(TGroupParameter parameter)
    {
        if (viewController is null) return;

        viewController.ToggleGroup(parameter);

        bool selected = viewController?.IsGroupEnabled(parameter) == true;

        SetPopupOptionState($"group:{parameter}",
            selected ? CollectionListImageKeys.ListStateEnabled : CollectionListImageKeys.ListStateDisabled,
            selected ? "list_state_enabled.svg" : "list_state_disabled.svg");
        UpdateAppliedIndicators();
    }

    private void SynchronizeSortParameterOrder()
    {
        if (viewController is null) return;
        if (!hasSynchronizedSortParameterOrder)
        {
            hasSynchronizedSortParameterOrder = true;

            viewController.SynchronizeSortParameterOrder();
        }

        sortParameterOrder = viewController.SortParameterOrder;
    }

    private void ReorderSortParameters(int oldIndex, int newIndex) => viewController?.ReorderSortParameters(oldIndex, newIndex);

    private void SynchronizeGroupParameterOrder()
    {
        if (viewController is null || hasSynchronizedGroupParameterOrder) return;

        hasSynchronizedGroupParameterOrder = true;
        viewController.SynchronizeGroupParameterOrder();
    }

    private void ReorderGroupParameters(int oldIndex, int newIndex) => viewController?.ReorderGroupParameters(oldIndex, newIndex);

    private void NormalizeGroupLevels() => viewController?.NormalizeGroupLevels();

    /// <summary>
    /// Removes the collection filter rules and clears filter state maintained by derived controls.
    /// </summary>
    protected void ClearFilters()
    {
        if (ItemsSource is null) return;

        viewController?.ClearFilters();
        ClearAdditionalFilterState();

        foreach (TFilterParameter parameter in BooleanFilterParameterValues)
            SetPopupOptionState($"filter:{parameter}", CollectionListImageKeys.ListStateAll, "list_state_all.svg");

        UpdateAppliedIndicators();
        UpdatePopupOptionAvailability();
        RenderItems();
    }

    /// <summary>
    /// Removes the collection sort rules and resets the corresponding option indicators.
    /// </summary>
    protected void ClearSorting()
    {
        viewController?.ClearSorting();

        foreach (TSortParameter parameter in SortParameterValues)
            SetPopupOptionState($"sort:{parameter}", CollectionListImageKeys.ListStateDisabled, "list_state_disabled.svg");

        UpdateAppliedIndicators();
        RenderItems();
    }

    /// <summary>
    /// Removes the collection grouping rules and resets the corresponding option indicators.
    /// </summary>
    protected void ClearGrouping()
    {
        if (ItemsSource is null) return;

        viewController?.ClearGrouping();

        foreach (TGroupParameter parameter in GroupParameterValues)
            SetPopupOptionState($"group:{parameter}", CollectionListImageKeys.ListStateDisabled, "list_state_disabled.svg");

        UpdatePopupOptionAvailability();
        UpdateAppliedIndicators();
        RenderItems();
    }

    private bool? GetOwnedBooleanFilter(TFilterParameter parameter) => viewController?.GetBooleanFilterValue(parameter);

    private void CycleBooleanFilter(TFilterParameter parameter)
    {
        if (viewController is null) return;

        bool? next = viewController.CycleBooleanFilter(parameter);
        string resourceKey = next is null
            ? CollectionListImageKeys.ListStateAll
            : next.Value
                ? CollectionListImageKeys.ListStateYes
                : CollectionListImageKeys.ListStateNo;
        string iconFile = next is null
            ? "list_state_all.svg"
            : next.Value
                ? "list_state_yes.svg"
                : "list_state_no.svg";

        SetPopupOptionState($"filter:{parameter}", resourceKey, iconFile);
        UpdateAppliedIndicators();
        RenderItems();
    }

    /// <summary>
    /// Sets the value of a filter rule owned by this collection-list control.
    /// </summary>
    /// <param name="parameter">The filter field whose value is changed.</param>
    /// <param name="value">The filter value; <see langword="null"/> clears the value for the field.</param>
    protected void SetOwnedFilter(TFilterParameter parameter, object? value) => viewController?.SetFilterValue(parameter, value);

    private void UpdateControlAvailability()
    {
        bool hasItems = ItemCount > 0;
        SearchButton.IsVisible = hasItems;
        SortButton.IsVisible = hasItems;
        FilterButton.IsVisible = hasItems;
        GroupButton.IsVisible = hasItems;
        ClearHistoryButton.IsVisible = hasItems;

        OnAdditionalControlsAvailabilityChanged(hasItems);

        if (!hasItems && isSearchVisible)
        {
            SearchEntry.Unfocus();
            SearchHost.IsVisible = false;
            isSearchVisible = false;
            isSearchSettingsOpen = false;
        }

        UpdatePopupOptionAvailability();

        if (!hasItems && PopupLayer.IsVisible)
        {
            PopupLayer.IsVisible = false;
            activePopup = PopupKind.None;
            isSearchSettingsOpen = false;
            popupOpenedFromCentral = false;
        }
    }

    /// <summary>
    /// Refreshes the indicators that show which search, filter, sort, and grouping options are active.
    /// </summary>
    protected void UpdateAppliedIndicators()
    {
        AppliedIndicators.Children.Clear();
        UpdateControlAvailability();

        if (ItemsSource is null)
        {
            AppliedIndicators.IsVisible = false;

            return;
        }

        AddAppliedIndicator(CollectionListImageKeys.ListSearch, "list_search.svg", "Search", HasSearch);
        AddAppliedIndicator(CollectionListImageKeys.ListFilter, "list_filter.svg", "Filter", HasFilters);
        AddAppliedIndicator(CollectionListImageKeys.ListSort, "list_sort.svg", "Sort", HasSorting);
        AddAppliedIndicator(CollectionListImageKeys.ListGroup, "list_group.svg", "Group", HasGrouping);

        AppliedIndicators.IsVisible = ItemsSource.Count > 0 && AppliedIndicators.Children.Count > 0;

        UpdateSearchSettingsVisuals();
    }

    private void AddAppliedIndicator(string resourceKey, string fileName, string tooltip, bool isActive)
    {
        if (!isActive) return;

        AppliedIndicatorView indicator = new();

        indicator.Configure(GetIcon(resourceKey, fileName), tooltip);
        AppliedIndicators.Children.Add(indicator);
    }
}
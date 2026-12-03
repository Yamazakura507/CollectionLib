using System.Collections.Specialized;
using System.ComponentModel;
using CollectionLib.Interactions;
using CollectionLib.Resources;
using LottieAgent.Controls;
using LottieAgent.Interfaces;
using LottieAgent.Models;
using ResourcesLib.Models;
using ResourcesLib.Resolvers;
using CollectionLib.Collections;
using CollectionLib.Controllers;
using CollectionLib.Resources.ExtensionResources;
using PagingLib.Enums;
using GroupLib.Models;
using SortLib.Enums;
using SortLib.Models;
using WhereLib.Models;
using PagingLib.Controllers;

namespace CollectionLib.Controls.Abstract;

/// <summary>
/// Typed collection-list implementation. It owns the collection/controller lifecycle, item-view
/// caching, flat/grouped rendering and common appearance behavior. A domain control supplies only
/// its rule/enum types, parameter lists, group labels and item-view factory.
/// </summary>
public abstract partial class CollectionListView<
    TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter, TFilterRule, TSearchRule, TGroupRule, TSortRule> : CollectionListViewBase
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
    private readonly Dictionary<TItem, View> itemViews = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<TItem> observedItems = new(ReferenceEqualityComparer.Instance);
    private bool hasRenderedGroupedView;
    private LottiePlaybackInteraction? previousPageArrowInteraction;
    private LottiePlaybackInteraction? nextPageArrowInteraction;
    private PagingController<TItem>? pagingController;

    /// <summary>
    /// Initializes the generic collection list and configures its available search, sort, filter, and grouping parameters.
    /// </summary>
    /// <param name="searchParameters">The search fields supported by the collection.</param>
    /// <param name="sortParameters">The sort fields supported by the collection.</param>
    /// <param name="booleanFilterParameters">The Boolean filter fields supported by the collection.</param>
    /// <param name="groupParameters">The fields that can be used to group items.</param>
    /// <param name="getSearchParameterName">Resolves a display name for a search field.</param>
    /// <param name="getSortParameterName">Resolves a display name for a sort field.</param>
    /// <param name="getFilterParameterName">Resolves a display name for a filter field.</param>
    /// <param name="getGroupParameterName">Resolves a display name for a grouping field.</param>
    /// <param name="formatGroupValue">Formats a grouping field value for display.</param>
    /// <exception cref="ArgumentNullException">A parameter collection or display-name formatter is <see langword="null"/>.</exception>
    protected CollectionListView(
        IEnumerable<TSearchParameter> searchParameters,
        IEnumerable<TSortParameter> sortParameters,
        IEnumerable<TFilterParameter> booleanFilterParameters,
        IEnumerable<TGroupParameter> groupParameters,
        Func<TSearchParameter, string> getSearchParameterName,
        Func<TSortParameter, string> getSortParameterName,
        Func<TFilterParameter, string> getFilterParameterName,
        Func<TGroupParameter, string> getGroupParameterName,
        Func<TGroupParameter, object?, string> formatGroupValue)
    {
        SearchParameterValues = searchParameters?.Distinct().ToArray() ?? throw new ArgumentNullException(nameof(searchParameters));
        SortParameterValues = sortParameters?.Distinct().ToArray() ?? throw new ArgumentNullException(nameof(sortParameters));
        BooleanFilterParameterValues = booleanFilterParameters?.Distinct().ToArray() ?? throw new ArgumentNullException(nameof(booleanFilterParameters));
        GroupParameterValues = groupParameters?.Distinct().ToArray() ?? throw new ArgumentNullException(nameof(groupParameters));
        SearchParameterNameSelector = getSearchParameterName ?? throw new ArgumentNullException(nameof(getSearchParameterName));
        SortParameterNameSelector = getSortParameterName ?? throw new ArgumentNullException(nameof(getSortParameterName));
        FilterParameterNameSelector = getFilterParameterName ?? throw new ArgumentNullException(nameof(getFilterParameterName));
        GroupParameterNameSelector = getGroupParameterName ?? throw new ArgumentNullException(nameof(getGroupParameterName));
        GroupValueFormatter = formatGroupValue ?? throw new ArgumentNullException(nameof(formatGroupValue));
        sortParameterOrder = SortParameterValues.ToList();
        groupParameterOrder = GroupParameterValues.ToList();
        selectedSearchParameters = SearchParameterValues.Take(1).ToHashSet();

        WireControlEvents();
        ConfigurePagingArrowNavigation();

        MessagesScroll.Scrolled += MessagesScrollOnScrolled;
        MessagesScroll.SizeChanged += MessagesViewportOnSizeChanged;
        MessagesHost.SizeChanged += MessagesViewportOnSizeChanged;

        UpdateIcons();
        UpdateHeader();
        UpdateSearchSettingsVisuals();
    }

    /// <summary>
    /// Identifies the source collection bindable property.
    /// </summary>
    public static readonly BindableProperty ItemsSourceProperty =
        BindableProperty.Create(
            nameof(ItemsSource),
            typeof(CollectionViewCollection<
                TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter,
                TFilterRule, TSearchRule, TGroupRule, TSortRule>),
            typeof(CollectionListView<
                TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter,
                TFilterRule, TSearchRule, TGroupRule, TSortRule>),
            default(CollectionViewCollection<
                TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter,
                TFilterRule, TSearchRule, TGroupRule, TSortRule>),
            propertyChanged: OnItemsSourceChanged);

    /// <summary>
    /// Gets or sets the typed collection rendered by this list.
    /// </summary>
    public CollectionViewCollection<
        TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter,
        TFilterRule, TSearchRule, TGroupRule, TSortRule>? ItemsSource
    {
        get => (CollectionViewCollection<
            TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter,
            TFilterRule, TSearchRule, TGroupRule, TSortRule>?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <summary>
    /// Gets the distinct search fields supported by this collection list.
    /// </summary>
    protected IReadOnlyList<TSearchParameter> SearchParameterValues { get; }

    /// <summary>
    /// Gets the distinct sort fields supported by this collection list.
    /// </summary>
    protected IReadOnlyList<TSortParameter> SortParameterValues { get; }

    /// <summary>
    /// Gets the distinct Boolean filter fields supported by this collection list.
    /// </summary>
    protected IReadOnlyList<TFilterParameter> BooleanFilterParameterValues { get; }

    /// <summary>
    /// Gets the distinct grouping fields supported by this collection list.
    /// </summary>
    protected IReadOnlyList<TGroupParameter> GroupParameterValues { get; }

    /// <summary>
    /// Gets the delegate that resolves display names for search fields.
    /// </summary>
    protected Func<TSearchParameter, string> SearchParameterNameSelector { get; }

    /// <summary>
    /// Gets the delegate that resolves display names for sort fields.
    /// </summary>
    protected Func<TSortParameter, string> SortParameterNameSelector { get; }

    /// <summary>
    /// Gets the delegate that resolves display names for filter fields.
    /// </summary>
    protected Func<TFilterParameter, string> FilterParameterNameSelector { get; }

    /// <summary>
    /// Gets the delegate that resolves display names for grouping fields.
    /// </summary>
    protected Func<TGroupParameter, string> GroupParameterNameSelector { get; }

    /// <summary>
    /// Gets the delegate that formats grouping values for display.
    /// </summary>
    protected Func<TGroupParameter, object?, string> GroupValueFormatter { get; }

    /// <summary>
    /// Gets the controller attached to the current source collection, or <see langword="null"/> when no collection is assigned.
    /// </summary>
    protected CollectionViewController<
        TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter,
        TFilterRule, TSearchRule, TGroupRule, TSortRule>? viewController;

    /// <summary>
    /// Gets the mutable ordering of sort fields shown in the sorting options.
    /// </summary>
    protected List<TSortParameter> sortParameterOrder;

    /// <summary>
    /// Gets the mutable ordering of grouping fields used to build nested groups.
    /// </summary>
    protected List<TGroupParameter> groupParameterOrder;

    /// <summary>
    /// Gets the set of search fields currently selected for searching.
    /// </summary>
    protected HashSet<TSearchParameter> selectedSearchParameters;

    /// <summary>
    /// Gets the filter rules created and managed by this list control.
    /// </summary>
    protected Dictionary<TFilterParameter, TFilterRule> ownedFilterRules = [];

    /// <summary>
    /// Gets the search rules created and managed by this list control.
    /// </summary>
    protected List<TSearchRule> ownedSearchRules = [];

    /// <summary>
    /// Gets or sets the sorting algorithm used by the attached collection controller.
    /// </summary>
    protected SortKind SelectedSortKind
    {
        get => viewController?.SelectedSortKind ?? SortKind.Auto;
        set => viewController?.SetSortKind(value);
    }

    /// <summary>
    /// Gets or sets the selected sorting algorithm through the legacy protected member name.
    /// </summary>
    protected SortKind selectedSortKind
    {
        get => SelectedSortKind;
        set => SelectedSortKind = value;
    }

    /// <summary>
    /// Creates the domain-specific item visual (for example MessageProvider).
    /// </summary>
    protected abstract View CreateItemView(TItem item);

    /// <summary>
    /// Wraps a domain item view with optional item-specific actions.
    /// </summary>
    protected virtual View WrapItemView(TItem item, View itemView) => itemView;

    /// <summary>
    /// Called before the base replaces the current source collection.
    /// </summary>
    protected virtual void OnItemsSourceReplacing(
        CollectionViewCollection<
            TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter,
            TFilterRule, TSearchRule, TGroupRule, TSortRule>? previous,
        CollectionViewCollection<
            TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter,
            TFilterRule, TSearchRule, TGroupRule, TSortRule>? current) { }

    /// <summary>
    /// Called after the new source collection is attached and rendered.
    /// </summary>
    protected virtual void OnItemsSourceReplaced() { }

    /// <summary>
    /// Called when an item property changes; derived controls can refresh domain-specific UI.
    /// </summary>
    protected virtual void OnSourceItemPropertyChanged(TItem item, PropertyChangedEventArgs e) { }

    /// <summary>
    /// Called after the source collection changes.
    /// </summary>
    protected virtual void OnSourceCollectionChanged() { }

    /// <summary>
    /// Called after the filtered result changes.
    /// </summary>
    protected virtual void OnFilteredCollectionChanged() { }

    /// <summary>
    /// Refreshes cached item views and renders the list after the source collection changes.
    /// </summary>
    /// <param name="e">The collection change notification.</param>
    protected override void OnCollectionSourceChanged(NotifyCollectionChangedEventArgs e)
    {
        UpdateAppliedIndicators();
        OnSourceCollectionChanged();
    }

    /// <summary>
    /// Renders the updated flat result and refreshes applied-option indicators after filtering.
    /// </summary>
    /// <param name="e">The filtered-item collection change notification.</param>
    protected override void OnFilteredItemsChanged(NotifyCollectionChangedEventArgs e)
    {
        RefreshPagingItems();
        UpdateAppliedIndicators();
        OnFilteredCollectionChanged();
    }

    /// <summary>
    /// Refreshes grouped rendering when the source collection group structure changes.
    /// </summary>
    /// <param name="e">Details about the changed source-collection property.</param>
    protected override void OnCollectionSourcePropertyChanged(PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CollectionViewCollection<
                TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter,
                TFilterRule, TSearchRule, TGroupRule, TSortRule>.Groups)
            && ItemsSource is not null
            && (ItemsSource.GroupRules.Count > 0 || hasRenderedGroupedView)) RenderItems();
    }

    /// <summary>
    /// Refreshes applied-option indicators and notifies derived controls when controller state changes.
    /// </summary>
    protected override void OnViewControllerStateChanged()
    {
        base.OnViewControllerStateChanged();
        UpdateAppliedIndicators();
        OnCollectionControllerStateChanged();
    }

    /// <summary>
    /// Called after search, filter, sort, group or source state changes.
    /// </summary>
    protected virtual void OnCollectionControllerStateChanged() { }

    /// <inheritdoc />
    protected override void OnPagingModeChanged(PagingMode mode)
    {
        base.OnPagingModeChanged(mode);
        AttachPagingController();
        RenderItems();
    }

    private void AttachPagingController()
    {
        if (pagingController is not null) pagingController.Changed -= PagingControllerOnChanged;

        pagingController = null;

        if (ItemsSource is not null)
        {
            pagingController = new PagingController<TItem>(PagingMode, ItemsSource.PaginationSettings, ItemsSource.HotScrollSettings);
            
            pagingController.SetItems(ItemsSource.FilteredItems);

            pagingController.Changed += PagingControllerOnChanged;
        }

        UpdatePagingFooterContainer();
    }

    private void RefreshPagingItems()
    {
        if (ItemsSource is null || pagingController is null || pagingController.Mode != PagingMode)
        {
            AttachPagingController();

            return;
        }

        pagingController.SetItems(ItemsSource.FilteredItems);
    }

    private void PagingControllerOnChanged(object? sender, EventArgs e)
    {
        void Refresh()
        {
            RenderItems();
            UpdatePagingFooterContainer();

            if (PagingMode == PagingMode.Pagination) _ = MessagesScroll.ScrollToAsync(0, 0, animated: false);
        }

        if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(Refresh);
        else Refresh();
    }

    private void ConfigurePagingArrowNavigation()
    {
        IServiceProvider? services = Application.Current?.Handler?.MauiContext?.Services;
        ILottieJsonLoader? jsonLoader = services?.GetService<ILottieJsonLoader>();
        ILottieModifierProcessor? modifierProcessor = services?.GetService<ILottieModifierProcessor>();

        if (jsonLoader is not null)
        {
            PreviousPageNavigationArrow.JsonLoader = jsonLoader;
            NextPageNavigationArrow.JsonLoader = jsonLoader;
        }

        if (modifierProcessor is not null)
        {
            PreviousPageNavigationArrow.ModifierProcessor = modifierProcessor;
            NextPageNavigationArrow.ModifierProcessor = modifierProcessor;
        }

        LottieResourceSettings settings = LottieResourceResolver.GetSettings(
            CollectionListLottieKeys.Arrow,
            defaultResources: CollectionListDefaultResourceDictionary.Instance,
            defaultRestingProgress: 0.6622d,
            defaultSpeed: 1.25d,
            applicationResourceKeys: new[] { CollectionListLottieKeys.Arrow },
            defaultResourceKeys: new[] { CollectionListLottieKeys.Arrow });

        ConfigurePagingArrow(PreviousPageNavigationArrow, settings);
        ConfigurePagingArrow(NextPageNavigationArrow, settings);
        NextPageNavigationArrow.RotationY = 180;

        previousPageArrowInteraction = new LottiePlaybackInteraction(
            PreviousPageNavigationArrow,
            restingProgress: settings.RestingProgress ?? 0.6622d,
            activateOnHover: true,
            resetToRestingOnDeactivate: true);

        nextPageArrowInteraction = new LottiePlaybackInteraction(
            NextPageNavigationArrow,
            restingProgress: settings.RestingProgress ?? 0.6622d,
            activateOnHover: true,
            resetToRestingOnDeactivate: true);

        PreviousPageNavigationArrow.GestureRecognizers.Add(
            new TapGestureRecognizer { Command = new Command(() => pagingController?.PreviousPage()) });
        NextPageNavigationArrow.GestureRecognizers.Add(
            new TapGestureRecognizer { Command = new Command(() => pagingController?.NextPage()) });
    }

    private static void ConfigurePagingArrow(LottieView arrow, LottieResourceSettings settings)
    {
        arrow.Source = settings.Source ?? string.Empty;
        arrow.Progress = settings.RestingProgress ?? 0.6622d;
        arrow.Speed = settings.Speed ?? 1.25d;
        arrow.IsReversed = settings.IsReversed ?? false;
        arrow.Modifiers = settings.Modifiers as LottieModifierCollection ?? new LottieModifierCollection();
        arrow.IsLooping = false;
        arrow.IsPlaying = false;
        arrow.BackgroundColor = Colors.Transparent;
    }

    private void UpdatePagingFooterContainer()
    {
        bool show = PagingMode == PagingMode.Pagination && pagingController is { PageCount: > 0 };
        PagingFooterContainer.IsVisible = show;
        bool hasPrevious = pagingController?.HasPreviousPage == true;
        bool hasNext = pagingController?.HasNextPage == true;
        PreviousPageNavigationArrow.IsEnabled = hasPrevious;
        PreviousPageNavigationArrow.Opacity = hasPrevious ? 1d : 0.28d;
        NextPageNavigationArrow.IsEnabled = hasNext;
        NextPageNavigationArrow.Opacity = hasNext ? 1d : 0.28d;

        if (!hasPrevious) previousPageArrowInteraction?.SetActive(false);
        if (!hasNext) nextPageArrowInteraction?.SetActive(false);

        PageNumbersContainer.Children.Clear();

        if (!show || pagingController is null) return;

        int currentPage = pagingController.CurrentPageNumber;
        int pageCount = pagingController.PageCount;

        foreach (int? pageNumber in GetVisiblePageNumbers(currentPage, pageCount))
        {
            PageNumbersContainer.Children.Add(
                pageNumber is int page ? CreatePageNumberButton(page, page == currentPage) : CreatePageGapIndicator());
        }
    }

    private Button CreatePageNumberButton(int pageNumber, bool isCurrent)
    {
        Color textColor = CollectionListColors.ForTheme("ListTextLight", "ListTextDark");
        Color hoverSurface = CollectionListColors.ForTheme("AccentSoftLight", "AccentSoftDark");
        Color hoverBorder = CollectionListColors.ForTheme("PopupBorderLight", "PopupBorderDark");

        Button button = new()
        {
            Text = pageNumber.ToString(System.Globalization.CultureInfo.InvariantCulture),
            WidthRequest = 32,
            HeightRequest = 32,
            MinimumWidthRequest = 32,
            MinimumHeightRequest = 32,
            Padding = 0,
            CornerRadius = 16,
            FontSize = 12,
            FontAttributes = isCurrent ? FontAttributes.Bold : FontAttributes.None,
            TextColor = textColor,
            BackgroundColor = isCurrent ? hoverSurface : Colors.Transparent,
            BorderColor = isCurrent ? hoverBorder : Colors.Transparent,
            BorderWidth = isCurrent ? 2 : 0,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center
        };

        SemanticProperties.SetDescription(button, $"Page {pageNumber}");

        if (!isCurrent)
        {
            PointerGestureRecognizer pointer = new();
            pointer.PointerEntered += (_, _) =>
            {
                button.BackgroundColor = hoverSurface;
                button.BorderColor = hoverBorder;
                button.BorderWidth = 1;
            };
            pointer.PointerExited += (_, _) =>
            {
                button.BackgroundColor = Colors.Transparent;
                button.BorderColor = Colors.Transparent;
                button.BorderWidth = 0;
            };
            button.GestureRecognizers.Add(pointer);
        }

        button.Clicked += (_, _) => pagingController?.GoToPage(pageNumber);

        return button;
    }

    private static View CreatePageGapIndicator()
    {
        Grid hitArea = new()
        {
            WidthRequest = 18,
            HeightRequest = 32,
            BackgroundColor = Colors.Transparent,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center
        };

        HorizontalStackLayout dots = new()
        {
            Spacing = 2,
            Opacity = 0,
            InputTransparent = true,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center
        };

        Color dotColor = CollectionListColors.ForTheme("ListMutedLight", "ListMutedDark");

        for (int index = 0; index < 3; index++)
        {
            dots.Children.Add(new BoxView
            {
                WidthRequest = 3,
                HeightRequest = 3,
                CornerRadius = 2,
                Color = dotColor
            });
        }

        hitArea.Children.Add(dots);

        PointerGestureRecognizer pointer = new();
        pointer.PointerEntered += (_, _) => _ = dots.FadeToAsync(1d, 110, Easing.CubicOut);
        pointer.PointerExited += (_, _) => _ = dots.FadeToAsync(0d, 110, Easing.CubicIn);

        hitArea.GestureRecognizers.Add(pointer);

        ToolTipProperties.SetText(hitArea, "Skipped pages");

        return hitArea;
    }

    private static IEnumerable<int?> GetVisiblePageNumbers(int currentPage, int pageCount)
    {
        if (pageCount <= 0) yield break;

        yield return 1;

        if (pageCount == 1) yield break;

        int firstMiddlePage = Math.Max(2, currentPage - 2);
        int lastMiddlePage = Math.Min(pageCount - 1, currentPage + 2);

        if (firstMiddlePage > 2) yield return null;

        for (int page = firstMiddlePage; page <= lastMiddlePage; page++) yield return page;

        if (lastMiddlePage < pageCount - 1) yield return null;

        yield return pageCount;
    }

    private void MessagesScrollOnScrolled(object? sender, ScrolledEventArgs e)
    {
        pagingController?.TryLoadMore(e.ScrollY, MessagesHost.Height, MessagesScroll.Height);
    }

    private void MessagesViewportOnSizeChanged(object? sender, EventArgs e)
    {
        if (PagingMode != PagingMode.HotScrolling) return;

        pagingController?.TryLoadMore(MessagesScroll.ScrollY, MessagesHost.Height, MessagesScroll.Height);
    }

    private static void OnItemsSourceChanged(BindableObject bindable, object oldValue, object newValue)
    {
        CollectionListView<
            TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter,
            TFilterRule, TSearchRule, TGroupRule, TSortRule> control =
            (CollectionListView<
                TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter,
                TFilterRule, TSearchRule, TGroupRule, TSortRule>) bindable;

        control.SetItemsSource(
            oldValue as CollectionViewCollection<
                TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter,
                TFilterRule, TSearchRule, TGroupRule, TSortRule>,
            newValue as CollectionViewCollection<
                TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter,
                TFilterRule, TSearchRule, TGroupRule, TSortRule>);
    }

    private void SetItemsSource(
        CollectionViewCollection<
            TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter,
            TFilterRule, TSearchRule, TGroupRule, TSortRule>? previous,
        CollectionViewCollection<
            TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter,
            TFilterRule, TSearchRule, TGroupRule, TSortRule>? current)
    {
        OnItemsSourceReplacing(previous, current);

        if (previous is not null) previous.ItemPropertyChanged -= SourceItemOnPropertyChanged;
        if (previous is not null)
        {
            foreach (TFilterRule rule in ownedFilterRules.Values) previous.FilterRules.Remove(rule);
            foreach (TSearchRule rule in ownedSearchRules) previous.SearchRules.Remove(rule);
        }

        DetachCollectionSource();

        foreach (View view in itemViews.Values)
        {
            if (view.Parent is Layout parent) parent.Remove(view);
        }

        itemViews.Clear();

        sortParameterOrder = SortParameterValues.ToList();
        groupParameterOrder = GroupParameterValues.ToList();
        selectedSearchParameters = SearchParameterValues.Take(1).ToHashSet();
        ownedFilterRules = [];
        ownedSearchRules = [];
        hasRenderedGroupedView = false;
        hasSynchronizedSortParameterOrder = false;
        hasSynchronizedGroupParameterOrder = false;
        viewController = current is null ? null : AttachCollectionSource(current, SortParameterValues, GroupParameterValues, SearchParameterValues);

        if (viewController is not null)
        {
            sortParameterOrder = viewController.SortParameterOrder;
            groupParameterOrder = viewController.GroupParameterOrder;
            selectedSearchParameters = viewController.SelectedSearchParameters;
            ownedFilterRules = viewController.OwnedFilterRules;
            ownedSearchRules = viewController.OwnedSearchRules;
        }

        AttachPagingController();

        if (current is not null) current.ItemPropertyChanged += SourceItemOnPropertyChanged;

        RenderItems();
        OnItemsSourceReplaced();
    }

    private void SourceItemOnPropertyChanged(TItem item, PropertyChangedEventArgs e)
    {
        if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(() => OnSourceItemPropertyChanged(item, e));
        else OnSourceItemPropertyChanged(item, e);
    }

    private View GetOrCreateItemSurface(TItem item)
    {
        if (itemViews.TryGetValue(item, out View? cached)) return cached;

        View view = WrapItemView(item, CreateItemView(item));

        itemViews.Add(item, view);

        return view;
    }

    /// <summary>
    /// Rebuilds the item host using either the filtered flat collection or its grouped hierarchy.
    /// </summary>
    protected void RenderItems()
    {
        if (MessagesHost is null || EmptyStateLabel is null) return;

        if (hasRenderedGroupedView)
        {
            foreach (View itemView in itemViews.Values)
            {
                if (itemView.Parent is Layout parent) parent.Remove(itemView);
            }
        }

        MessagesHost.Children.Clear();
        MessagesHost.Children.Add(EmptyStateLabel);

        if (ItemsSource is null || pagingController is null)
        {
            hasRenderedGroupedView = false;
            EmptyStateLabel.Text = "Нет элементов";
            EmptyStateLabel.IsVisible = true;

            UpdatePagingFooterContainer();

            return;
        }

        IReadOnlyList<TItem> visibleItems = pagingController.VisibleItems;
        HashSet<TItem> visibleSet = new(visibleItems, ReferenceEqualityComparer.Instance);

        foreach (TItem staleItem in itemViews.Keys.Where(item => !visibleSet.Contains(item)).ToArray()) itemViews.Remove(staleItem);

        hasRenderedGroupedView = ItemsSource.GroupRules.Count > 0;
        bool hasItems = false;

        if (hasRenderedGroupedView)
        {
            IReadOnlyList<GroupNode<TItem, TGroupParameter>> visibleGroups = ItemsSource.CreateGroups(visibleItems);

            for (int index = 0; index < visibleGroups.Count; index++)
            {
                GroupNode<TItem, TGroupParameter> group = visibleGroups[index];
                Func<bool, ImageSource> getChevron = expanded => GetIcon(
                    expanded ? CollectionListImageKeys.ListChevronDown : CollectionListImageKeys.ListChevronRight,
                    expanded ? "list_chevron_down.svg" : "list_chevron_right.svg");

                MessagesHost.Children.Add(CreateBlockGroupView(
                    group, 0, GetOrCreateItemSurface, GroupParameterNameSelector, GroupValueFormatter, getChevron));

                hasItems = true;
            }
        }
        else
        {
            foreach (TItem item in visibleItems)
            {
                MessagesHost.Children.Add(GetOrCreateItemSurface(item));

                hasItems = true;
            }
        }

        EmptyStateLabel.Text = ItemsSource.Count == 0
            ? "Нет элементов"
            : pagingController.TotalItems == 0
                ? "Нет элементов по выбранным условиям"
                : "Нет элементов для отображения";
        EmptyStateLabel.IsVisible = !hasItems;

        UpdatePagingFooterContainer();
    }
}

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using GroupLib.Models;
using GroupLib.Services;
using SortLib.Collections;
using SortLib.Models;
using WhereLib.Models;
using WhereLib.Services;
using PagingLib.Models;
using System.Diagnostics;
using CollectionLib.Events;

namespace CollectionLib.Collections;

/// <summary>
/// Observable collection with sorting, filtering, text search and hierarchical grouping.
/// Domain-specific property access is supplied through selectors, so this type has no knowledge
/// of the concrete item model.
/// </summary>
/// <typeparam name="TItem">Reference-type item represented by the collection.</typeparam>
/// <typeparam name="TFilterParameter">Enum identifying filterable item properties.</typeparam>
/// <typeparam name="TSearchParameter">Enum identifying searchable item properties.</typeparam>
/// <typeparam name="TGroupParameter">Enum identifying groupable item properties.</typeparam>
/// <typeparam name="TSortParameter">Enum identifying sortable item properties.</typeparam>
/// <typeparam name="TFilterRule">Rule type used to filter items.</typeparam>
/// <typeparam name="TSearchRule">Rule type used to search items.</typeparam>
/// <typeparam name="TGroupRule">Rule type used to group items.</typeparam>
/// <typeparam name="TSortRule">Rule type used to sort items.</typeparam>
public abstract class CollectionViewCollection
    <TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter, TFilterRule, TSearchRule, TGroupRule, TSortRule>
    : SortableObservableCollection<TItem, TSortParameter, TSortRule>
    where TItem : class, INotifyPropertyChanged
    where TFilterParameter : struct, Enum
    where TSearchParameter : struct, Enum
    where TGroupParameter : struct, Enum
    where TSortParameter : struct, Enum
    where TFilterRule : FilterRule<TFilterParameter>
    where TSearchRule : SearchRule<TSearchParameter>
    where TGroupRule : GroupRule<TGroupParameter>
    where TSortRule : SortRule<TSortParameter>, new()
{
    private readonly Func<TItem, TFilterRule, bool> filterMatcher;
    private readonly Func<TItem, TSearchRule, IEnumerable<string?>?> searchValuesSelector;
    private readonly Func<TItem, TGroupParameter, object?> groupKeySelector;
    private readonly ObservableCollection<TFilterRule> filterRules = [];
    private readonly ObservableCollection<TSearchRule> searchRules = [];
    private readonly ObservableCollection<TGroupRule> groupRules = [];
    private readonly ResettableObservableCollection<TItem> filteredItems = [];
    private readonly ReadOnlyObservableCollection<TItem> filteredItemsView;
    private readonly HashSet<TFilterRule> observedFilters = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<TSearchRule> observedSearches = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<TGroupRule> observedGroups = new(ReferenceEqualityComparer.Instance);
    private bool isDisposed;
    private CancellationTokenSource? activeRefresh;
    private long refreshVersion;
    private Task lastRefreshTask = Task.CompletedTask;
    private SearchOptions searchOptions = new();
    private IReadOnlyList<GroupNode<TItem, TGroupParameter>> groups = Array.Empty<GroupNode<TItem, TGroupParameter>>();

    /// <summary>
    /// Disables per-mutation sorting because this view controller owns the ordered refresh pipeline.
    /// </summary>
    protected override bool AutoSortOnMutation => false;

    /// <summary>
    /// Filter rules combined with AND by default.
    /// </summary>
    public ObservableCollection<TFilterRule> FilterRules => filterRules;

    /// <summary>
    /// Text search rules combined with OR by default.
    /// </summary>
    public ObservableCollection<TSearchRule> SearchRules => searchRules;

    /// <summary>
    /// Hierarchical grouping rules ordered by LevelIndex.
    /// </summary>
    public ObservableCollection<TGroupRule> GroupRules => groupRules;

    /// <summary>
    /// Current sorted, filtered and searched items. This view is read-only.
    /// </summary>
    public ReadOnlyObservableCollection<TItem> FilteredItems => filteredItemsView;

    /// <summary>
    /// Current hierarchical grouping snapshot for the complete filtered collection.
    /// </summary>
    public IReadOnlyList<GroupNode<TItem, TGroupParameter>> Groups => groups;

    /// <summary>
    /// Raised when an operation starts and when its result is committed or cancelled.
    /// </summary>
    public event EventHandler<CollectionLoadingActionEventArgs>? LoadingAction;

    /// <summary>
    /// Compatibility alias for <see cref="LoadingAction"/> using the historical spelling.
    /// </summary>
    public event EventHandler<CollectionLoadingActionEventArgs>? LodingAction
    {
        add => LoadingAction += value;
        remove => LoadingAction -= value;
    }

    /// <summary>
    /// Raised when a source item property changes.
    /// </summary>
    public event Action<TItem, PropertyChangedEventArgs>? ItemPropertyChanged;

    /// <summary>
    /// Gets the most recently scheduled view calculation.
    /// </summary>
    public Task LastRefreshTask => lastRefreshTask;

    /// <summary>
    /// Optional settings for explicit page-based navigation.
    /// Set either this property or <see cref="HotScrollSettings"/>, but not both.
    /// </summary>
    public PaginationSettings? PaginationSettings { get; set; }

    /// <summary>
    /// Optional settings for incremental loading during scrolling.
    /// Set either this property or <see cref="PaginationSettings"/>, but not both.
    /// </summary>
    public HotScrollSettings? HotScrollSettings { get; set; }

    /// <summary>
    /// Builds a grouping snapshot for the supplied visible slice.
    /// This is used by paged list controls so groups do not include items from other pages.
    /// </summary>
    /// <param name="items">The already filtered and sorted items to group.</param>
    /// <returns>The group hierarchy for the supplied items.</returns>
    public IReadOnlyList<GroupNode<TItem, TGroupParameter>> CreateGroups(IEnumerable<TItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        return groupRules.Count == 0
            ? Array.Empty<GroupNode<TItem, TGroupParameter>>()
            : items.GroupVisible(groups, groupRules, groupKeySelector);
    }

    /// <summary>
    /// Shared search options. Changes automatically refresh the view.
    /// </summary>
    public SearchOptions SearchOptions
    {
        get => searchOptions;
        set
        {
            ArgumentNullException.ThrowIfNull(value);

            if (ReferenceEquals(searchOptions, value)) return;

            searchOptions.PropertyChanged -= SearchOptionsOnPropertyChanged;
            searchOptions = value;
            searchOptions.PropertyChanged += SearchOptionsOnPropertyChanged;

            RefreshViews();
        }
    }

    /// <summary>
    /// Initializes an empty collection with domain-specific selectors.
    /// </summary>
    /// <param name="sortKeySelector">Returns the value used to compare an item for the requested sort parameter.</param>
    /// <param name="defaultSortParameter">Sort parameter applied by the base sortable collection initially.</param>
    /// <param name="filterMatcher">Determines whether an item satisfies a filter rule.</param>
    /// <param name="searchValuesSelector">Returns the text values to inspect for a search rule.</param>
    /// <param name="groupKeySelector">Returns the grouping key for an item and group parameter.</param>
    protected CollectionViewCollection(
        Func<TItem, TSortParameter, object?> sortKeySelector,
        TSortParameter defaultSortParameter,
        Func<TItem, TFilterRule, bool> filterMatcher,
        Func<TItem, TSearchRule, IEnumerable<string?>?> searchValuesSelector,
        Func<TItem, TGroupParameter, object?> groupKeySelector) : base(sortKeySelector, defaultSortParameter)
    {
        this.filterMatcher = filterMatcher ?? throw new ArgumentNullException(nameof(filterMatcher));
        this.searchValuesSelector = searchValuesSelector ?? throw new ArgumentNullException(nameof(searchValuesSelector));
        this.groupKeySelector = groupKeySelector ?? throw new ArgumentNullException(nameof(groupKeySelector));
        filteredItemsView = new ReadOnlyObservableCollection<TItem>(filteredItems);

        InitializeViewTracking();
    }

    /// <summary>
    /// Initializes the collection from an existing sequence.
    /// </summary>
    /// <param name="items">Initial items to add to the collection.</param>
    /// <param name="sortKeySelector">Returns the value used to compare an item for the requested sort parameter.</param>
    /// <param name="defaultSortParameter">Sort parameter applied by the base sortable collection initially.</param>
    /// <param name="filterMatcher">Determines whether an item satisfies a filter rule.</param>
    /// <param name="searchValuesSelector">Returns the text values to inspect for a search rule.</param>
    /// <param name="groupKeySelector">Returns the grouping key for an item and group parameter.</param>
    protected CollectionViewCollection(
        IEnumerable<TItem> items,
        Func<TItem, TSortParameter, object?> sortKeySelector,
        TSortParameter defaultSortParameter,
        Func<TItem, TFilterRule, bool> filterMatcher,
        Func<TItem, TSearchRule, IEnumerable<string?>?> searchValuesSelector,
        Func<TItem, TGroupParameter, object?> groupKeySelector) : base(items, sortKeySelector, defaultSortParameter)
    {
        this.filterMatcher = filterMatcher ?? throw new ArgumentNullException(nameof(filterMatcher));
        this.searchValuesSelector = searchValuesSelector ?? throw new ArgumentNullException(nameof(searchValuesSelector));
        this.groupKeySelector = groupKeySelector ?? throw new ArgumentNullException(nameof(groupKeySelector));
        filteredItemsView = new ReadOnlyObservableCollection<TItem>(filteredItems);

        InitializeViewTracking();
    }

    /// <summary>
    /// Releases all item, rule and search-option subscriptions owned by this collection.
    /// The collection remains readable but no longer maintains derived views.
    /// </summary>
    public override void Dispose()
    {
        if (isDisposed) return;

        isDisposed = true;

        filterRules.CollectionChanged -= FilterRulesOnCollectionChanged;
        searchRules.CollectionChanged -= SearchRulesOnCollectionChanged;
        groupRules.CollectionChanged -= GroupRulesOnCollectionChanged;
        searchOptions.PropertyChanged -= SearchOptionsOnPropertyChanged;

        foreach (TFilterRule rule in observedFilters) rule.PropertyChanged -= FilterRuleOnPropertyChanged;

        observedFilters.Clear();

        foreach (TSearchRule rule in observedSearches) rule.PropertyChanged -= SearchRuleOnPropertyChanged;

        observedSearches.Clear();

        foreach (TGroupRule rule in observedGroups) rule.PropertyChanged -= GroupRuleOnPropertyChanged;

        observedGroups.Clear();
        Interlocked.Exchange(ref activeRefresh, null)?.Cancel();

        LoadingAction = null;
        ItemPropertyChanged = null;

        base.Dispose();
    }

    /// <summary>
    /// Recalculates the filtered/search view and dependent groups.
    /// </summary>
    public void RefreshViews() => _ = RefreshViewsAsync("Обновление списка");

    /// <summary>
    /// Schedules the latest sort, filter, search and group calculation on a worker thread.
    /// </summary>
    /// <param name="description">Human-readable action passed through the loading event.</param>
    /// <returns>A task completed when this request completes or is superseded.</returns>
    public Task RefreshViewsAsync(string description = "Refresh")
    {
        if (isDisposed) return Task.CompletedTask;

        long operationId = Interlocked.Increment(ref refreshVersion);

        CancellationTokenSource next = new();
        CancellationTokenSource? previous = Interlocked.Exchange(ref activeRefresh, next);

        previous?.Cancel();

        TFilterRule[] filters = FilterRules.Select(rule => (TFilterRule)rule.Clone()).ToArray();
        TSearchRule[] searches = SearchRules.Select(rule => (TSearchRule)rule.Clone()).ToArray();
        TGroupRule[] groupSnapshot = GroupRules.Select(rule => (TGroupRule)rule.Clone()).ToArray();
        SortRule<TSortParameter>[] sortSnapshot = SortRules.Select(rule => rule.Clone()).ToArray();
        SearchOptions options = new()
        {
            Mode = SearchOptions.Mode,
            IsCaseSensitive = SearchOptions.IsCaseSensitive,
            IsStrict = SearchOptions.IsStrict,
            MaxLevenshteinDistance = SearchOptions.MaxLevenshteinDistance
        };

        RaiseLoadingAction(new CollectionLoadingActionEventArgs(operationId, description, false));

        lastRefreshTask = RunRefreshAsync(operationId, description, next, filters, searches, groupSnapshot, sortSnapshot, options);

        return lastRefreshTask;
    }

    private async Task RunRefreshAsync(
        long operationId, string description, CancellationTokenSource refreshSource,
        TFilterRule[] filters, TSearchRule[] searches, TGroupRule[] groupSnapshot,
        SortRule<TSortParameter>[] sortSnapshot, SearchOptions options)
    {
        Exception? failure = null;
        CancellationToken token = refreshSource.Token;

        try
        {
            var result = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();

                TItem[] snapshot = CaptureItemsSnapshot();

                SortSnapshotInPlace(snapshot, sortSnapshot, token);

                ArraySegment<TItem> filtered = 
                    WhereEngine.ApplyManyInPlace<TItem, TFilterParameter, TSearchParameter, TFilterRule, TSearchRule>(
                        snapshot, filters, filterMatcher, searches, searchValuesSelector, options, token);
                IReadOnlyList<GroupNode<TItem, TGroupParameter>> grouped = groupSnapshot.Length == 0
                    ? Array.Empty<GroupNode<TItem, TGroupParameter>>()
                    : GroupEngine.GroupCounts(filtered, groupSnapshot, groupKeySelector, token);

                token.ThrowIfCancellationRequested();

                return (Items: (IReadOnlyList<TItem>)filtered, Groups: grouped);
            }, token).ConfigureAwait(false);

            token.ThrowIfCancellationRequested();

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                if (isDisposed || operationId != Volatile.Read(ref refreshVersion)) return;

                groups = result.Groups;

                filteredItems.ReplaceAll(result.Items);
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {

        }
        catch (Exception exception)
        {
            failure = exception;

            Debug.WriteLine($"CollectionLib refresh failed: {exception}");
        }
        finally
        {
            RaiseLoadingAction(new CollectionLoadingActionEventArgs(operationId, description, true, token.IsCancellationRequested, failure));
            Interlocked.CompareExchange(ref activeRefresh, null, refreshSource);
            refreshSource.Dispose();
        }
    }

    private void RaiseLoadingAction(CollectionLoadingActionEventArgs args)
    {
        EventHandler<CollectionLoadingActionEventArgs>? handler = LoadingAction;

        if (handler is null) return;

        void Raise() => handler(this, args);

        if (MainThread.IsMainThread) Raise();
        else MainThread.BeginInvokeOnMainThread(Raise);
    }

    /// <summary>
    /// Rebuilds the grouping snapshot.
    /// </summary>
    public void RefreshGroups() => _ = RefreshViewsAsync("Группировка");

    /// <summary>
    /// Refreshes filters and search after external selector state changes.
    /// </summary>
    public void RefreshWhere() => _ = RefreshViewsAsync("Фильтрация");

    /// <summary>
    /// Refreshes the filtered and grouped views after an external source change.
    /// Intermediate Move events raised by the base sorting operation are suppressed.
    /// </summary>
    /// <param name="e">Details of the source collection change.</param>
    protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
    {
        base.OnCollectionChanged(e);

        if (!isDisposed && !IsApplyingSort && filteredItemsView is not null)
        {
            string description = e.Action switch
            {
                NotifyCollectionChangedAction.Add => "Добавление элементов",
                NotifyCollectionChangedAction.Remove => "Удаление элементов",
                NotifyCollectionChangedAction.Replace => "Изменение элементов",
                NotifyCollectionChangedAction.Move => "Перемещение элементов",
                NotifyCollectionChangedAction.Reset when Count == 0 => "Очистка списка",
                _ => "Обновление списка"
            };
            _ = RefreshViewsAsync(description);
        }
    }

    /// <inheritdoc />
    protected override void OnObservedItemPropertyChanged(TItem item, PropertyChangedEventArgs e)
    {
        ItemPropertyChanged?.Invoke(item, e);
        _ = RefreshViewsAsync("Изменение элемента");
    }

    /// <inheritdoc />
    protected override void OnSortRulesChanged()
    {
        base.OnSortRulesChanged();
        _ = RefreshViewsAsync("Сортировка");
    }

    private void InitializeViewTracking()
    {
        filterRules.CollectionChanged += FilterRulesOnCollectionChanged;
        searchRules.CollectionChanged += SearchRulesOnCollectionChanged;
        groupRules.CollectionChanged += GroupRulesOnCollectionChanged;
        searchOptions.PropertyChanged += SearchOptionsOnPropertyChanged;

        RefreshViews();
    }

    private void FilterRulesOnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RefreshObserved(filterRules, observedFilters, FilterRuleOnPropertyChanged);

        _ = RefreshViewsAsync("Фильтрация");
    }

    private void SearchRulesOnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RefreshObserved(searchRules, observedSearches, SearchRuleOnPropertyChanged);

        _ = RefreshViewsAsync("Поиск");
    }

    private void GroupRulesOnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RefreshObserved(groupRules, observedGroups, GroupRuleOnPropertyChanged);

        _ = RefreshViewsAsync("Группировка");
    }

    private static void RefreshObserved<TRule>(
        IEnumerable<TRule> rules,
        HashSet<TRule> observed,
        PropertyChangedEventHandler handler) where TRule : class, INotifyPropertyChanged
    {
        foreach (TRule rule in observed) rule.PropertyChanged -= handler;

        observed.Clear();

        foreach (TRule rule in rules)
        {
            if (observed.Add(rule)) rule.PropertyChanged += handler;
        }
    }

    private void FilterRuleOnPropertyChanged(object? sender, PropertyChangedEventArgs e) => _ = RefreshViewsAsync("Фильтрация");

    private void SearchRuleOnPropertyChanged(object? sender, PropertyChangedEventArgs e) => _ = RefreshViewsAsync("Поиск");

    private void GroupRuleOnPropertyChanged(object? sender, PropertyChangedEventArgs e) => _ = RefreshViewsAsync("Группировка");

    private void SearchOptionsOnPropertyChanged(object? sender, PropertyChangedEventArgs e) => _ = RefreshViewsAsync("Поиск");

}

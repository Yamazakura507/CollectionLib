using System.Collections.Specialized;
using System.ComponentModel;
using CollectionLib.Collections;
using CollectionLib.Controllers;
using CollectionLib.Extensions;
using SortLib.Models;
using WhereLib.Models;
using GroupLib.Models;
using CollectionLib.Interfaces;
using CollectionLib.Models;
using CollectionLib.Models.Popup;
using CollectionLib.Controls.Components.Group;
using CollectionLib.Resources.ExtensionResources;
using PagingLib.Enums;
using LottieAgent.Controls;

namespace CollectionLib.Controls;

/// <summary>
/// Shared MAUI base for collection-specific list controls. Shared popup presentation is declared
/// in XAML, while this class manages controller state, reusable popup composition and gestures.
/// Derived controls provide their domain-specific item templates, filter descriptors and rendering.
/// </summary>
public abstract partial class CollectionListViewBase : ContentView
{
    private const string PopupReorderPayloadKey = "CollectionListViewBase.ReorderPayload";
    private readonly Dictionary<string, bool> groupExpansionStates = new(StringComparer.Ordinal);

    private INotifyCollectionChanged? observedSourceCollection;
    private INotifyCollectionChanged? observedFilteredItems;
    private INotifyPropertyChanged? observedSourceProperties;

    /// <summary>
    /// Gets the previous-page animation control for derived list views.
    /// </summary>
    protected LottieView PreviousPageNavigationArrow => PreviousPageArrow;

    /// <summary>
    /// Gets the next-page animation control for derived list views.
    /// </summary>
    protected LottieView NextPageNavigationArrow => NextPageArrow;

    /// <summary>
    /// Gets the container that hosts page-number controls.
    /// </summary>
    protected HorizontalStackLayout PageNumbersContainer => PageButtonsHost;

    /// <summary>
    /// Gets the pagination footer container.
    /// </summary>
    protected HorizontalStackLayout PagingFooterContainer => PagingFooter;

    /// <summary>
    /// Gets the content container for the shared popup.
    /// </summary>
    protected VerticalStackLayout PopupContent => PopupContentElement;

    /// <summary>
    /// Gets a theme-aware foreground color for popup text.
    /// </summary>
    protected Color PopupTextColor => CollectionListColors.ForTheme("PopupTextLight", "PopupTextDark");

    /// <summary>
    /// Gets a theme-aware muted foreground color for secondary popup text.
    /// </summary>
    protected Color PopupMutedColor => CollectionListColors.ForTheme("PopupMutedLight", "PopupMutedDark");

    /// <summary>
    /// Gets a theme-aware color for popup separators.
    /// </summary>
    protected Color PopupDividerColor => CollectionListColors.ForTheme("PopupDividerLight", "PopupDividerDark");

    /// <summary>
    /// Gets or sets optional content inserted between the shared toolbar and search panel.
    /// Derived controls can use this slot for domain-specific filters or selectors.
    /// </summary>
    public View? AdditionalHeaderContent
    {
        get => (View?)GetValue(AdditionalHeaderContentProperty);
        set => SetValue(AdditionalHeaderContentProperty, value);
    }

    /// <summary>
    /// Gets or sets the controller that supplies this list's shared search, filter, sort and group state.
    /// </summary>
    public ICollectionListViewController? ViewController
    {
        get => (ICollectionListViewController?)GetValue(ViewControllerProperty);
        set => SetValue(ViewControllerProperty, value);
    }

    /// <summary>
    /// Gets or sets the fixed display mode used by this list. The default is incremental hot scrolling.
    /// </summary>
    public PagingMode PagingMode
    {
        get => (PagingMode)GetValue(PagingModeProperty);
        set => SetValue(PagingModeProperty, value);
    }

    /// <summary>
    /// Gets the current source item count, or zero when no controller is attached.
    /// </summary>
    public int ItemCount => ViewController?.ItemCount ?? 0;

    /// <summary>
    /// Gets whether a search query is active.
    /// </summary>
    public bool HasSearch => ViewController?.HasSearch ?? false;

    /// <summary>
    /// Gets whether any filters are active.
    /// </summary>
    public bool HasFilters => ViewController?.HasFilters ?? false;

    /// <summary>
    /// Gets whether any sort rules are active.
    /// </summary>
    public bool HasSorting => ViewController?.HasSorting ?? false;

    /// <summary>
    /// Gets whether any grouping rules are active.
    /// </summary>
    public bool HasGrouping => ViewController?.HasGrouping ?? false;

    /// <summary>
    /// Gets or sets the primary text displayed in the list header.
    /// </summary>
    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value ?? string.Empty);
    }

    /// <summary>
    /// Gets or sets the icon displayed in the list header.
    /// </summary>
    public ImageSource? Icon
    {
        get => (ImageSource?)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    /// <summary>
    /// Gets or sets the secondary title displayed by the list when docked.
    /// </summary>
    public string DockTitleText
    {
        get => (string)GetValue(DockTitleTextProperty);
        set => SetValue(DockTitleTextProperty, value ?? string.Empty);
    }

    /// <summary>
    /// Identifies the <see cref="AdditionalHeaderContent"/> bindable property.
    /// </summary>
    public static readonly BindableProperty AdditionalHeaderContentProperty =
        BindableProperty.Create(nameof(AdditionalHeaderContent), typeof(View), typeof(CollectionListViewBase), default(View));

    /// <summary>
    /// Identifies the <see cref="ViewController"/> bindable property.
    /// </summary>
    public static readonly BindableProperty ViewControllerProperty =
        BindableProperty.Create(nameof(ViewController), typeof(ICollectionListViewController),
            typeof(CollectionListViewBase), default(ICollectionListViewController),
            propertyChanged: OnViewControllerChanged);

    /// <summary>
    /// Identifies the <see cref="Title"/> bindable property.
    /// </summary>
    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(CollectionListViewBase), string.Empty, propertyChanged: OnHeaderConfigurationChanged);

    /// <summary>
    /// Identifies the <see cref="Icon"/> bindable property.
    /// </summary>
    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(ImageSource), typeof(CollectionListViewBase), default(ImageSource), propertyChanged: OnHeaderConfigurationChanged);

    /// <summary>
    /// Identifies the <see cref="DockTitleText"/> bindable property.
    /// </summary>
    public static readonly BindableProperty DockTitleTextProperty =
        BindableProperty.Create(nameof(DockTitleText), typeof(string), typeof(CollectionListViewBase), string.Empty, propertyChanged: OnHeaderConfigurationChanged);

    /// <summary>
    /// Identifies the <see cref="PagingMode"/> bindable property.
    /// </summary>
    public static readonly BindableProperty PagingModeProperty =
        BindableProperty.Create(
            nameof(PagingMode),
            typeof(PagingMode),
            typeof(CollectionListViewBase),
            PagingMode.HotScrolling,
            propertyChanged: (bindable, oldValue, newValue) =>
                ((CollectionListViewBase)bindable).OnPagingModeChanged((PagingMode)newValue));

    /// <summary>
    /// Gets the registered popup option visuals, indexed by descriptor key.
    /// </summary>
    protected Dictionary<string, CollectionPopupOptionVisual> PopupOptionVisuals { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets the popup section visuals created by the derived control.
    /// </summary>
    protected List<CollectionPopupSectionVisual> PopupSectionVisuals { get; } = [];

    /// <summary>
    /// Initializes the shared XAML resources used by popup controls.
    /// </summary>
    protected CollectionListViewBase() =>  InitializeComponent();

    /// <summary>
    /// Creates a nested block-style group view from the shared GroupNode model.
    /// Item creation, group labels and chevron resources are supplied by the derived list.
    /// </summary>
    protected View CreateBlockGroupView<TItem, TParameter>(
        GroupNode<TItem, TParameter> group,
        int depth,
        Func<TItem, View> createItemView,
        Func<TParameter, string> getParameterName,
        Func<TParameter, object?, string> formatGroupValue,
        Func<bool, ImageSource> getChevron,
        string parentKey = "") where TParameter : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(createItemView);
        ArgumentNullException.ThrowIfNull(getParameterName);
        ArgumentNullException.ThrowIfNull(formatGroupValue);
        ArgumentNullException.ThrowIfNull(getChevron);

        GroupBlockView view = new() { Margin = new Thickness(depth * 9, 1, 0, 2) };
        string valueKey = group.Value is null ? "<null>" : string.Concat(group.Value.GetType().FullName, ":", group.Value);
        string stateKey = string.Concat(parentKey, "/", group.Parameter, ":", valueKey);
        bool isExpanded = !groupExpansionStates.TryGetValue(stateKey, out bool savedExpansion) || savedExpansion;
        view.ChildrenHost.IsVisible = isExpanded;
        view.TitleLabel.Text = $"{formatGroupValue(group.Parameter, group.Value)}  ·  {group.TotalItemCount}";
        view.Chevron.Source = getChevron(isExpanded);

        foreach (GroupNode<TItem, TParameter> nested in group.Children)
            view.ChildrenHost.Children.Add(CreateBlockGroupView(nested, depth + 1, createItemView, getParameterName, formatGroupValue, getChevron, stateKey));
        
        foreach (TItem item in group.Items) view.ChildrenHost.Children.Add(createItemView(item));

        view.Header.GestureRecognizers.Add(new TapGestureRecognizer
        {
            Command = new Command(() =>
            {
                isExpanded = !isExpanded;
                groupExpansionStates[stateKey] = isExpanded;

                _ = ToggleGroupChildrenEffectAsync(view.ChildrenHost, expand =>
                {
                    isExpanded = expand;
                    groupExpansionStates[stateKey] = expand;
                    view.Chevron.Source = getChevron(expand);

                    ToolTipProperties.SetText(view.Header, expand ? "Collapse group" : "Expand group");
                });
            })
        });

        ToolTipProperties.SetText(view.Header, "Collapse group");

        return view;
    }

    private static int CountGroupItems<TItem, TParameter>(GroupNode<TItem, TParameter> group)
        where TParameter : struct, Enum => group.Items.Count + group.Children.Sum(CountGroupItems);

    /// <summary>
    /// Creates and attaches the generic controller for a collection and owns its change subscriptions.
    /// </summary>
    protected CollectionViewController<
        TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter,
        TFilterRule, TSearchRule, TGroupRule, TSortRule> AttachCollectionSource<
        TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter,
        TFilterRule, TSearchRule, TGroupRule, TSortRule>(
        CollectionViewCollection<
            TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter,
            TFilterRule, TSearchRule, TGroupRule, TSortRule> source,
        IEnumerable<TSortParameter> sortParameters,
        IEnumerable<TGroupParameter> groupParameters,
        IEnumerable<TSearchParameter> searchParameters)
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
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(sortParameters);
        ArgumentNullException.ThrowIfNull(groupParameters);
        ArgumentNullException.ThrowIfNull(searchParameters);

        DetachCollectionSource();

        CollectionViewController<
            TItem, TFilterParameter, TSearchParameter, TGroupParameter, TSortParameter,
            TFilterRule, TSearchRule, TGroupRule, TSortRule> controller = 
                new(source, sortParameters, groupParameters, searchParameters);

        observedSourceCollection = source;
        observedFilteredItems = source.FilteredItems;
        observedSourceProperties = source;

        observedSourceCollection.CollectionChanged += SourceCollectionOnCollectionChanged;
        observedFilteredItems.CollectionChanged += FilteredItemsOnCollectionChanged;
        observedSourceProperties.PropertyChanged += SourceOnPropertyChanged;

        ViewController = controller;

        return controller;
    }

    /// <summary>
    /// Detaches the current collection subscriptions and disposes its controller.
    /// </summary>
    protected void DetachCollectionSource()
    {
        if (observedSourceCollection is not null) observedSourceCollection.CollectionChanged -= SourceCollectionOnCollectionChanged;
        if (observedFilteredItems is not null) observedFilteredItems.CollectionChanged -= FilteredItemsOnCollectionChanged;
        if (observedSourceProperties is not null) observedSourceProperties.PropertyChanged -= SourceOnPropertyChanged;

        observedSourceCollection = null;
        observedFilteredItems = null;
        observedSourceProperties = null;

        ViewController?.Dispose();

        ViewController = null;
    }

    private void SourceCollectionOnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => DispatchToControl(() => OnCollectionSourceChanged(e));

    private void FilteredItemsOnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => DispatchToControl(() => OnFilteredItemsChanged(e));

    private void SourceOnPropertyChanged(object? sender, PropertyChangedEventArgs e) => DispatchToControl(() => OnCollectionSourcePropertyChanged(e));

    private void DispatchToControl(Action action)
    {
        if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(action);
        else action();
    }

    /// <summary>
    /// Called when the source collection changes.
    /// </summary>
    protected virtual void OnCollectionSourceChanged(NotifyCollectionChangedEventArgs e) { }

    /// <summary>
    /// Called when the filtered collection changes.
    /// </summary>
    protected virtual void OnFilteredItemsChanged(NotifyCollectionChangedEventArgs e) { }

    /// <summary>
    /// Called when a property on the source collection changes.
    /// </summary>
    protected virtual void OnCollectionSourcePropertyChanged(PropertyChangedEventArgs e) { }

    /// <summary>
    /// Shows a search panel without allocating an animation timeline.
    /// </summary>
    /// <param name="panel">The panel to reveal.</param>
    protected ValueTask ShowSearchPanelEffectAsync(VisualElement panel)
    {
        ArgumentNullException.ThrowIfNull(panel);

        panel.IsVisible = true;
        panel.Opacity = 1;

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Hides a search panel without allocating an animation timeline.
    /// </summary>
    /// <param name="panel">The panel to hide.</param>
    protected ValueTask HideSearchPanelEffectAsync(VisualElement panel)
    {
        ArgumentNullException.ThrowIfNull(panel);

        panel.IsVisible = false;
        panel.Opacity = 1;

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Toggles a grouped-items container and optionally reports its expanded state.
    /// </summary>
    /// <param name="children">The container whose visibility is toggled.</param>
    /// <param name="onExpandedChanged">Optional callback invoked with the new state.</param>
    /// <returns>The new expanded state.</returns>
    protected ValueTask<bool?> ToggleGroupChildrenEffectAsync(VisualElement children, Action<bool>? onExpandedChanged = null)
    {
        ArgumentNullException.ThrowIfNull(children);

        bool expanded = !children.IsVisible;
        children.IsVisible = expanded;

        onExpandedChanged?.Invoke(expanded);

        return ValueTask.FromResult<bool?>(expanded);
    }

    /// <summary>
    /// Clears the visual registries before rebuilding the popup content.
    /// </summary>
    protected void ResetPopupVisuals()
    {
        PopupOptionVisuals.Clear();
        PopupSectionVisuals.Clear();
    }

    /// <summary>
    /// Re-evaluates availability predicates for all registered popup options and sections.
    /// </summary>
    protected void RefreshPopupVisualAvailability()
    {
        foreach (CollectionPopupOptionVisual option in PopupOptionVisuals.Values) option.RefreshVisibility();
        foreach (CollectionPopupSectionVisual section in PopupSectionVisuals) section.RefreshVisibility();
    }

    /// <summary>
    /// Updates the state icon for a registered popup option.
    /// </summary>
    /// <param name="key">Key used when the option was registered.</param>
    /// <param name="source">New icon source.</param>
    protected void SetPopupOptionIcon(string key, ImageSource source)
    {
        if (PopupOptionVisuals.TryGetValue(key, out CollectionPopupOptionVisual? visual)) visual.SetIcon(source);
    }

    /// <summary>
    /// Creates a popup section using the XAML-defined shared section view.
    /// </summary>
    /// <param name="title">Section heading.</param>
    /// <param name="buildContent">Callback that populates the section body.</param>
    /// <param name="chevronSource">Factory for the expanded and collapsed state icons.</param>
    /// <param name="initiallyExpanded">Whether the section is initially expanded.</param>
    /// <param name="addDivider">Whether to append a separator.</param>
    /// <param name="isAvailable">Optional predicate controlling section visibility.</param>
    /// <returns>The created section's visual state.</returns>
    protected CollectionPopupSectionVisual CreatePopupSection(
        string title,
        Action<VerticalStackLayout> buildContent,
        Func<bool, ImageSource> chevronSource,
        bool initiallyExpanded = false,
        bool addDivider = true,
        Func<bool>? isAvailable = null)
    {
        CollectionPopupSectionVisual section =
            CollectionListPopupBuilder.CreateSection(title, buildContent, chevronSource, initiallyExpanded, addDivider, isAvailable);

        section.RefreshVisibility();

        return section;
    }

    /// <summary>
    /// Creates a popup option using the XAML-defined shared option view.
    /// </summary>
    /// <param name="text">Option label.</param>
    /// <param name="iconSource">Option icon source.</param>
    /// <param name="action">Action invoked when the option is selected.</param>
    /// <param name="addDivider">Whether to append a separator.</param>
    /// <param name="isAvailable">Optional predicate controlling option visibility.</param>
    /// <returns>The created option's visual state.</returns>
    protected CollectionPopupOptionVisual CreatePopupOption(
        string text,
        ImageSource iconSource,
        Action action,
        bool addDivider = true,
        Func<bool>? isAvailable = null)
    {
        CollectionPopupOptionVisual option = CollectionListPopupBuilder.CreateOption(text, iconSource, action, addDivider, isAvailable);

        option.RefreshVisibility();

        return option;
    }

    /// <summary>
    /// Creates and registers a context option, including optional drag-and-drop reordering.
    /// </summary>
    /// <param name="host">Layout that receives the option container.</param>
    /// <param name="descriptor">Option text, icon, action, availability and optional reorder callback.</param>
    /// <returns>The created option visual, registered by key when the descriptor supplies one.</returns>
    protected CollectionPopupOptionVisual AddPopupOption(VerticalStackLayout host, CollectionListOptionDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(descriptor.IconSource);
        ArgumentNullException.ThrowIfNull(descriptor.Action);

        CollectionPopupOptionVisual visual =
            CreatePopupOption(descriptor.Text, descriptor.IconSource, descriptor.Action, descriptor.AddDivider, descriptor.IsAvailable);

        host.Children.Add(visual.Container);

        if (!string.IsNullOrWhiteSpace(descriptor.Key)) PopupOptionVisuals[descriptor.Key] = visual;
        if (descriptor.ReorderAction is not null)
        {
            DateTime suppressTapUntil = DateTime.MinValue;

            visual.Row.GestureRecognizers.Clear();
            visual.Row.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(() =>
                {
                    if (DateTime.UtcNow >= suppressTapUntil) descriptor.Action();
                })
            });

            AttachPopupReorderGesture(visual.Row, visual.Container, host, descriptor.ReorderAction,
                () => suppressTapUntil = DateTime.UtcNow.AddMilliseconds(600));
        }

        return visual;
    }

    /// <summary>
    /// Builds a whole option section from descriptors, retaining any custom content.
    /// </summary>
    /// <param name="host">Layout that receives the section container.</param>
    /// <param name="descriptor">Section heading, options, optional content and visibility configuration.</param>
    /// <param name="chevronSource">Factory for the expanded and collapsed state icons.</param>
    /// <returns>The created section visual.</returns>
    protected CollectionPopupSectionVisual AddPopupSection(
        VerticalStackLayout host,
        CollectionListSectionDescriptor descriptor,
        Func<bool, ImageSource> chevronSource)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(descriptor);

        CollectionPopupSectionVisual section = CreatePopupSection(
            descriptor.Title,
            body =>
            {
                foreach (CollectionListOptionDescriptor option in descriptor.Options) AddPopupOption(body, option);

                descriptor.AppendContent?.Invoke(body);
            },
            chevronSource,
            descriptor.InitiallyExpanded,
            descriptor.AddDividerAfter,
            descriptor.IsAvailable);

        host.Children.Add(section.Container);
        PopupSectionVisuals.Add(section);

        return section;
    }

    private void AttachPopupReorderGesture(
        Grid row,
        VerticalStackLayout itemContainer,
        VerticalStackLayout host,
        Action<int, int> reorderAction,
        Action onDragDetected)
    {
        DragGestureRecognizer drag = new();

        drag.DragStarting += (_, args) =>
        {
            int sourceIndex = host.Children.IndexOf(itemContainer);

            if (sourceIndex < 0)
            {
                args.Cancel = true;

                return;
            }

            onDragDetected();

            row.Opacity = 0.65;
            row.Scale = 1.015;

            args.Data.Properties.Add(
                PopupReorderPayloadKey,
                new PopupReorderPayload(this, sourceIndex, reorderAction, host, itemContainer));
        };
        drag.DropCompleted += (_, _) =>
        {
            row.Opacity = 1;
            row.Scale = 1;
            row.BackgroundColor = Colors.Transparent;
        };

        DropGestureRecognizer drop = new();

        drop.DragOver += (_, args) =>
        {
            args.AcceptedOperation = DataPackageOperation.Copy;
            row.BackgroundColor = CollectionListColors.ForTheme("DragHighlightLight", "DragHighlightDark");
        };
        drop.DragLeave += (_, _) => row.BackgroundColor = Colors.Transparent;
        drop.Drop += (_, args) =>
        {
            row.BackgroundColor = Colors.Transparent;

            if (!args.Data.Properties.TryGetValue(PopupReorderPayloadKey, out object? data)
                || data is not PopupReorderPayload payload
                || !ReferenceEquals(payload.Owner, this)
                || !ReferenceEquals(payload.Host, host)) return;

            int targetIndex = host.Children.IndexOf(itemContainer);

            if (targetIndex >= 0 && payload.SourceIndex != targetIndex)
            {
                payload.ReorderAction(payload.SourceIndex, targetIndex);

                MovePopupOptionContainer(host, payload.SourceContainer, targetIndex);
            }

            args.Handled = true;
        };

        row.GestureRecognizers.Add(drag);
        row.GestureRecognizers.Add(drop);

        ToolTipProperties.SetText(row, "Перетащите строку, чтобы изменить порядок");
    }

    private static void MovePopupOptionContainer(VerticalStackLayout host, VerticalStackLayout container, int targetIndex)
    {
        int currentIndex = host.Children.IndexOf(container);

        if (currentIndex < 0 || currentIndex == targetIndex) return;

        host.Children.Remove(container);
        host.Children.Insert(Math.Clamp(targetIndex, 0, host.Children.Count), container);
    }

    /// <summary>
    /// Appends a divider using the XAML-defined separator view.
    /// </summary>
    /// <param name="host">Layout that receives the divider.</param>
    /// <param name="indent">Whether to indent the divider beneath the option icon column.</param>
    protected void CreatePopupDivider(VerticalStackLayout host, bool indent = true) => CollectionListPopupBuilder.AddDivider(host, indent);

    /// <summary>
    /// Creates a popup command row using the XAML-defined shared command view.
    /// </summary>
    /// <param name="text">Command label.</param>
    /// <param name="iconSource">Command icon.</param>
    /// <param name="action">Action invoked when the row is tapped.</param>
    /// <returns>The created command grid.</returns>
    protected Grid CreatePopupCommand(string text, ImageSource iconSource, Action action) => CollectionListPopupBuilder.CreateCommand(text, iconSource, action);

    private static void OnViewControllerChanged(BindableObject bindable, object oldValue, object newValue)
    {
        CollectionListViewBase control = (CollectionListViewBase)bindable;

        if (oldValue is ICollectionListViewController previous) previous.StateChanged -= control.ViewControllerOnStateChanged;
        if (newValue is ICollectionListViewController current) current.StateChanged += control.ViewControllerOnStateChanged;

        control.OnViewControllerStateChanged();
    }

    private static void OnHeaderConfigurationChanged(BindableObject bindable, object oldValue, object newValue) => ((CollectionListViewBase)bindable).OnHeaderConfigurationChanged();

    private void ViewControllerOnStateChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(OnViewControllerStateChanged);
        else OnViewControllerStateChanged();
    }

    /// <summary>
    /// Called when the XAML paging mode changes.
    /// </summary>
    protected virtual void OnPagingModeChanged(PagingMode mode) { }

    /// <summary>
    /// Called whenever the attached collection controller changes its view state.
    /// </summary>
    protected virtual void OnViewControllerStateChanged() { }

    /// <summary>
    /// Called when title, icon or secondary title changes.
    /// </summary>
    protected virtual void OnHeaderConfigurationChanged() { }
}

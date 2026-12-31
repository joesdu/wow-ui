using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Enterprise multi-column reference lookup selector (<c>ArcLookup.wowui</c> + <c>ArcLookup.wowui.cs</c>)
/// supporting local and asynchronous paginated remote data sources, configurable search debouncing with
/// request cancellation and stale-response discarding, multi-column code/name/mnemonic search, single and
/// multi-selection with full domain-model resolution, Recent &amp; Favorites scope tabs, optional Quick Create
/// slot/action, cascading <see cref="ContextFilters"/> invalidation, and Dropdown / Modal portal presentation.
/// </summary>
public partial class ArcLookup
{
    private static readonly IReadOnlyList<ArcLookupColumn> DefaultColumns =
    [
        new("code", "Code", 104f),
        new("name", "Name", 184f),
        new("description", "Description", 160f)
    ];

    private readonly Dictionary<string, ArcLookupItem> _knownItemsByKey = new(StringComparer.Ordinal);
    private readonly List<string> _recentKeys = [];
    private readonly HashSet<string> _favoriteKeys = [with(StringComparer.Ordinal)];

    private readonly ArcScopedState<string> _searchInputText = new(string.Empty);
    private readonly ArcScopedState<string> _committedSearchQuery = new(string.Empty);
    private readonly ArcScopedState<int> _currentPage = new(1);
    private readonly ArcScopedState<int> _highlightedIndex = new(-1);
    private readonly ArcScopedState<ArcLookupFilterTab> _activeTab = new(ArcLookupFilterTab.All);
    private readonly ArcScopedState<bool> _isLoading = new(false);
    private readonly ArcScopedState<string?> _loadError = new(null);
    private readonly ArcScopedState<IReadOnlyList<ArcLookupItem>> _remotePageItems = new([]);
    private readonly ArcScopedState<int> _remoteTotalCount = new(0);
    private readonly ArcScopedState<int> _revision = new(0);

    private readonly ArcPopupPortalHost _popupHost = new("ArcLookupPopup")
    {
        MatchAnchorWidth = false,
        AutoSizeWidth = true,
        AutoSizeHeight = true,
        MinPopupWidth = 440f,
        EstimatedWidth = 480f,
        EstimatedHeight = 340f
    };

    private NodeId _popupNode = NodeId.None;
    private NodeId _searchInputNode = NodeId.None;
    private ReactiveScheduler? _mountedScheduler;
    private CancellationTokenSource? _activeLoadCts;
    private CancellationTokenSource? _activeResolveCts;
    private ITimer? _debounceTimer;
    private bool _debouncePending;
    private int _requestVersion;
    private int _resolveVersion;
    private string _contextFingerprint = string.Empty;
    private Dictionary<string, string>? _contextFilters;
    private IReadOnlyList<ArcLookupItem>? _lastObservedLocalItems;
    private string? _lastResolvedSingleKey;
    private string _lastResolvedMultiFingerprint = string.Empty;

    /// <summary>Trigger button node in <see cref="NodeArena"/>.</summary>
    public NodeId TriggerNode { get; private set; } = NodeId.None;

    /// <summary>Active portal overlay entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay => _popupHost.ActiveOverlay;

    /// <summary>Preferred anchor placement when <see cref="Mode"/> is <see cref="ArcLookupPresentationMode.Dropdown"/>.</summary>
    public OverlayPlacement Placement
    {
        get => _popupHost.Placement;
        set => _popupHost.Placement = value;
    }

    /// <summary>Optional viewport rectangle override for <see cref="PortalOverlayManager"/> placement.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Width in logical pixels when <see cref="Mode"/> is <see cref="ArcLookupPresentationMode.Modal"/> (default <c>600</c>).</summary>
    public float ModalWidth
    {
        get => _popupHost.ModalWidth;
        set => _popupHost.ModalWidth = value > 240f ? value : 600f;
    }

    /// <summary>Whether clicking the backdrop closes the lookup in <see cref="ArcLookupPresentationMode.Modal"/> mode (default <see langword="true"/>).</summary>
    public bool MaskClosable
    {
        get => _popupHost.MaskClosable;
        set => _popupHost.MaskClosable = value;
    }

    /// <summary>Controllable time provider used for deterministic search debouncing (defaults to <see cref="TimeProvider.System"/>).</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Debounce delay in milliseconds applied when typing into the remote search box (default <c>120</c>; <c>0</c> disables debouncing).</summary>
    public int SearchDebounceMs
    {
        get => _searchDebounceMs;
        set => _searchDebounceMs = Math.Max(0, value);
    }
    private int _searchDebounceMs = 120;

    /// <summary>Maximum number of recently selected keys retained in the <see cref="ArcLookupFilterTab.Recent"/> list (default <c>20</c>).</summary>
    public int MaxRecentCount
    {
        get => _maxRecentCount;
        set => _maxRecentCount = Math.Max(1, value);
    }
    private int _maxRecentCount = 20;

    /// <summary>Empty state message shown when no records match.</summary>
    public string EmptyText { get; set; } = "No matching records";

    /// <summary>Status text shown while a remote page request is in flight.</summary>
    public string LoadingText { get; set; } = "Loading...";

    /// <summary>When <see langword="true"/> (default), prepends <see cref="ArcLookupItem.Code"/> to the trigger display label.</summary>
    public bool ShowCodeInLabel { get; set; } = true;

    /// <summary>When <see langword="true"/> (default), structural changes to <see cref="ContextFilters"/> clear selections belonging to the previous context.</summary>
    public bool ClearSelectionOnContextChange { get; set; } = true;

    /// <summary>Asynchronous remote data loader taking <see cref="ArcLookupQuery"/> and <see cref="CancellationToken"/>.</summary>
    public Func<ArcLookupQuery, CancellationToken, Task<ArcLookupPageResult>>? LoadAsync { get; set; }

    /// <summary>
    /// Optional asynchronous key resolver invoked when controlled <see cref="Value"/> or <see cref="Values"/>
    /// contains keys not yet cached locally so trigger labels and <see cref="SelectedItem"/> resolve immediately.
    /// </summary>
    public Func<IReadOnlyList<string>, IReadOnlyDictionary<string, string>?, CancellationToken, Task<IReadOnlyList<ArcLookupItem>>>? ResolveItemsByKeysAsync { get; set; }

    /// <summary>Optional custom local context predicate overriding default field-key equality when <see cref="Items"/> is used.</summary>
    public Func<ArcLookupItem, IReadOnlyDictionary<string, string>, bool>? LocalContextPredicate { get; set; }

    /// <summary>Optional custom search predicate for local <see cref="Items"/>.</summary>
    public Func<string, ArcLookupItem, bool>? LocalSearchPredicate { get; set; }

    /// <summary>Optional custom formatter producing the trigger display label for a selected <see cref="ArcLookupItem"/>.</summary>
    public Func<ArcLookupItem, string>? DisplayFormatter { get; set; }

    /// <summary>Invoked with the full <see cref="ArcLookupItem"/> model when single-select changes.</summary>
    public Action<ArcLookupItem?>? OnSelectItem { get; set; }

    /// <summary>Invoked with all resolved <see cref="ArcLookupItem"/> models when multi-select changes.</summary>
    public Action<IReadOnlyList<ArcLookupItem>>? OnSelectItems { get; set; }

    /// <summary>Callback invoked when the lookup popup opens or closes.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>Callback invoked when a search query executes.</summary>
    public Action<string>? OnSearch { get; set; }

    /// <summary>Callback invoked when an item's favorite star is toggled (<c>key, isFavorite</c>).</summary>
    public Action<string, bool>? OnFavoriteToggled { get; set; }

    /// <summary>Optional quick-create button label (defaults to <c>"New"</c> when <see cref="OnQuickCreate"/> is assigned).</summary>
    public string? QuickCreateText { get; set; }

    /// <summary>Optional callback invoked with the active search text when the user clicks the quick-create button.</summary>
    public Action<string>? OnQuickCreate { get; set; }

    /// <summary>Optional custom quick-create component mounted in the lookup footer.</summary>
    public WowComponent? QuickCreateContent { get; set; }

    /// <summary>
    /// External cascading filter context (e.g., selected company, organization, or warehouse).
    /// Changing its entries cancels stale in-flight requests, resets pagination to page 1, and refreshes results.
    /// </summary>
    public IReadOnlyDictionary<string, string>? ContextFilters
    {
        get => _contextFilters;
        set => SetContextFilters(value);
    }

    /// <summary>True when operating against <see cref="LoadAsync"/> rather than local <see cref="Items"/>.</summary>
    public bool IsRemoteMode => LoadAsync is not null;

    /// <summary>True while an asynchronous remote query is executing.</summary>
    public bool IsLoading => _isLoading.Value;

    /// <summary>Current remote load error message, or <see langword="null"/>.</summary>
    public string? LoadError => _loadError.Value;

    /// <summary>Currently active quick filter tab (<see cref="ArcLookupFilterTab.All"/>, <see cref="ArcLookupFilterTab.Recent"/>, or <see cref="ArcLookupFilterTab.Favorites"/>).</summary>
    public ArcLookupFilterTab ActiveTab => _activeTab.Value;

    /// <summary>Active 1-based page number.</summary>
    public int CurrentPage => _currentPage.Value;

    /// <summary>Effective page size (minimum 1).</summary>
    public int EffectivePageSize => Math.Max(1, PageSize);

    /// <summary>Active search text typed in the lookup input.</summary>
    public string SearchQuery => _searchInputText.Value;

    /// <summary>Total matching record count across all pages.</summary>
    public int TotalCount
    {
        get
        {
            _ = _revision.Value;
            return IsRemoteMode ? _remoteTotalCount.Value : BuildFilteredLocalItems().Count;
        }
    }

    /// <summary>Total number of available pages (at least 1).</summary>
    public int TotalPages => (int)Math.Max(1L, ((long)Math.Max(0, TotalCount) + EffectivePageSize - 1L) / EffectivePageSize);

    /// <summary>True when <see cref="CurrentPage"/> is greater than 1.</summary>
    public bool HasPreviousPage => CurrentPage > 1;

    /// <summary>True when <see cref="CurrentPage"/> is less than <see cref="TotalPages"/>.</summary>
    public bool HasNextPage => CurrentPage < TotalPages;

    /// <summary>Recently selected item keys (most recent first).</summary>
    public IReadOnlyList<string> RecentKeys => _recentKeys;

    /// <summary>Currently starred favorite item keys.</summary>
    public IReadOnlyCollection<string> FavoriteKeys => _favoriteKeys;

    /// <summary>True when at least one non-empty key is selected.</summary>
    public bool HasSelection
    {
        get
        {
            _ = _revision.Value;
            if (Multiple)
            {
                return Values is { Count: > 0 };
            }
            return !string.IsNullOrEmpty(Value);
        }
    }

    /// <summary>Resolved full <see cref="ArcLookupItem"/> for the active selection, or <see langword="null"/>.</summary>
    public ArcLookupItem? SelectedItem
    {
        get
        {
            _ = _revision.Value;
            EnsureLocalItemsIndexed();
            var key = Multiple ? (Values is { Count: > 0 } vs ? vs[0] : null) : Value;
            if (string.IsNullOrEmpty(key)) return null;
            return _knownItemsByKey.TryGetValue(key, out var item) ? item : null;
        }
    }

    /// <summary>Resolved full <see cref="ArcLookupItem"/> list for all active selected keys.</summary>
    public IReadOnlyList<ArcLookupItem> SelectedItems
    {
        get
        {
            _ = _revision.Value;
            EnsureLocalItemsIndexed();
            if (Multiple)
            {
                var vs = Values;
                if (vs is null || vs.Count == 0) return [];
                var list = new List<ArcLookupItem>(vs.Count);
                for (var i = 0; i < vs.Count; i++)
                {
                    if (!string.IsNullOrEmpty(vs[i]) && _knownItemsByKey.TryGetValue(vs[i], out var item))
                    {
                        list.Add(item);
                    }
                }
                return list;
            }

            return SelectedItem is { } single ? [single] : [];
        }
    }

    /// <summary>Resolved human-readable label for the current selection, or <see langword="null"/> when empty.</summary>
    public string? SelectedLabel
    {
        get
        {
            _ = _revision.Value;
            EnsureLocalItemsIndexed();

            if (Multiple)
            {
                var vs = Values;
                if (vs is null || vs.Count == 0) return null;
                var labels = new List<string>(vs.Count);
                for (var i = 0; i < vs.Count; i++)
                {
                    var k = vs[i];
                    if (string.IsNullOrEmpty(k)) continue;
                    labels.Add(_knownItemsByKey.TryGetValue(k, out var item) ? FormatItemLabel(item) : k);
                }
                return labels.Count == 0 ? null : string.Join(", ", labels);
            }

            var singleKey = Value;
            if (string.IsNullOrEmpty(singleKey)) return null;
            return _knownItemsByKey.TryGetValue(singleKey, out var found) ? FormatItemLabel(found) : singleKey;
        }
    }

    internal IReadOnlyList<ArcLookupColumn> EffectiveColumns
        => Columns is { Count: > 0 } cols ? cols : DefaultColumns;

    private string TriggerDisplayText
        => SelectedLabel ?? (string.IsNullOrEmpty(Placeholder) ? AmbientLocale.SelectPlaceholder : Placeholder);

    private bool ShowClearButton
        => AllowClear && !Disabled && !ReadOnly && HasSelection;

    private bool HasQuickCreateAction
        => OnQuickCreate is not null || !string.IsNullOrWhiteSpace(QuickCreateText);

    private string EffectiveQuickCreateText
        => string.IsNullOrWhiteSpace(QuickCreateText) ? "New" : QuickCreateText!;

    private string RecentTabLabel
    {
        get
        {
            _ = _revision.Value;
            return _recentKeys.Count > 0
                ? string.Format(CultureInfo.InvariantCulture, "Recent ({0})", _recentKeys.Count)
                : "Recent";
        }
    }

    private string FavoritesTabLabel
    {
        get
        {
            _ = _revision.Value;
            return _favoriteKeys.Count > 0
                ? string.Format(CultureInfo.InvariantCulture, "Favorites ({0})", _favoriteKeys.Count)
                : "Favorites";
        }
    }

    private string PaginationSummaryText
        => string.Format(CultureInfo.InvariantCulture, "{0} total", TotalCount);

    private string PageIndicatorText
        => string.Format(CultureInfo.InvariantCulture, "{0} / {1}", CurrentPage, TotalPages);

    private string SearchInputText
    {
        get => _searchInputText.Value;
        set => SetSearchQuery(value, immediate: !IsRemoteMode || _searchDebounceMs == 0);
    }

    internal ArcLookupRowView[] VisibleRows
    {
        get
        {
            _ = _revision.Value;
            EnsureLocalItemsIndexed();
            var pageItems = IsRemoteMode ? _remotePageItems.Value : BuildLocalPageItems();
            if (pageItems.Count == 0) return [];

            var cols = EffectiveColumns;
            var highlighted = _highlightedIndex.Value;
            var selectedSet = BuildSelectedKeySet();
            var views = new ArcLookupRowView[pageItems.Count];

            for (var r = 0; r < pageItems.Count; r++)
            {
                var item = pageItems[r];
                var cells = new ArcLookupCellView[cols.Count];
                for (var c = 0; c < cols.Count; c++)
                {
                    var col = cols[c];
                    var width = float.IsFinite(col.WidthPx) && col.WidthPx >= 40f ? col.WidthPx : 120f;
                    cells[c] = new ArcLookupCellView(
                        Key: $"{item.Key}::{col.Key}",
                        Text: item.GetField(col.Key),
                        WidthPx: width,
                        AlignRight: col.Align == ArcDataGridColumnAlign.Right,
                        AlignCenter: col.Align == ArcDataGridColumnAlign.Center);
                }

                views[r] = new ArcLookupRowView(
                    RowIndex: r,
                    Key: item.Key,
                    Item: item,
                    IsSelected: selectedSet.Contains(item.Key),
                    IsHighlighted: r == highlighted,
                    IsFavorite: _favoriteKeys.Contains(item.Key),
                    Cells: cells);
            }

            return views;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // PUBLIC PROGRAMMATIC API
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>Updates <see cref="ContextFilters"/>, cancelling stale requests and resetting pagination when filters change.</summary>
    public void SetContextFilters(IReadOnlyDictionary<string, string>? filters)
    {
        var nextFp = ComputeContextFingerprint(filters);
        _contextFilters = filters is null
            ? null
            : new Dictionary<string, string>(filters, StringComparer.Ordinal);

        if (string.Equals(_contextFingerprint, nextFp, StringComparison.Ordinal))
        {
            return;
        }

        var hadPreviousContext = _hasInitializedContext;
        _hasInitializedContext = true;
        _contextFingerprint = nextFp;

        CancelInFlightRemoteLoad(incrementVersion: true);
        _remotePageItems.Value = [];
        _remoteTotalCount.Value = 0;
        _loadError.Value = null;
        _currentPage.Value = 1;
        _highlightedIndex.Value = 0;

        if (hadPreviousContext && ClearSelectionOnContextChange && HasSelection)
        {
            ClearSelectionInternal(notifyCallbacks: true);
        }

        _revision.Value = _revision.Peek() + 1;
        if (Open)
        {
            TriggerDataRefresh(immediate: true);
        }
    }
    private bool _hasInitializedContext;

    /// <summary>Pre-populates recent item keys (most recent first).</summary>
    public void SeedRecentKeys(IEnumerable<string> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        _recentKeys.Clear();
        foreach (var k in keys)
        {
            if (!string.IsNullOrWhiteSpace(k) && !_recentKeys.Contains(k, StringComparer.Ordinal))
            {
                _recentKeys.Add(k);
                if (_recentKeys.Count >= _maxRecentCount) break;
            }
        }
        _revision.Value = _revision.Peek() + 1;
    }

    /// <summary>Pre-populates favorite item keys.</summary>
    public void SeedFavoriteKeys(IEnumerable<string> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        _favoriteKeys.Clear();
        foreach (var k in keys)
        {
            if (!string.IsNullOrWhiteSpace(k))
            {
                _favoriteKeys.Add(k);
            }
        }
        _revision.Value = _revision.Peek() + 1;
    }

    /// <summary>Toggles the favorite status of <paramref name="key"/> and notifies <see cref="OnFavoriteToggled"/>.</summary>
    public bool ToggleFavorite(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        bool nowFav;
        if (!_favoriteKeys.Remove(key))
        {
            _favoriteKeys.Add(key);
            nowFav = true;
        }
        else
        {
            nowFav = false;
        }

        _revision.Value = _revision.Peek() + 1;
        OnFavoriteToggled?.Invoke(key, nowFav);
        if (ActiveTab == ArcLookupFilterTab.Favorites)
        {
            _currentPage.Value = 1;
            TriggerDataRefresh(immediate: true);
        }
        return nowFav;
    }

    /// <summary>Switches the active scope tab (<see cref="ArcLookupFilterTab.All"/>, <see cref="ArcLookupFilterTab.Recent"/>, <see cref="ArcLookupFilterTab.Favorites"/>) and reloads page 1.</summary>
    public void SetActiveTab(ArcLookupFilterTab tab)
    {
        if (_activeTab.Peek() == tab) return;
        _activeTab.Value = tab;
        _currentPage.Value = 1;
        _highlightedIndex.Value = 0;
        TriggerDataRefresh(immediate: true);
    }

    /// <summary>Sets the search text, either scheduling a debounced remote query or executing immediately.</summary>
    public void SetSearchQuery(string? query, bool immediate = false)
    {
        var next = query ?? string.Empty;
        var textChanged = !string.Equals(_searchInputText.Peek(), next, StringComparison.Ordinal);
        _searchInputText.Value = next;

        if (!textChanged && !immediate && !_debouncePending)
        {
            return;
        }

        _currentPage.Value = 1;
        _highlightedIndex.Value = 0;

        if (!IsRemoteMode || immediate || _searchDebounceMs <= 0)
        {
            CancelDebounceTimer();
            _committedSearchQuery.Value = next;
            OnSearch?.Invoke(next);
            TriggerDataRefresh(immediate: true);
            return;
        }

        // Cancel stale in-flight query immediately when user types new characters so stale responses cannot land.
        CancelInFlightRemoteLoad(incrementVersion: true);
        ScheduleDebounce();
    }

    /// <summary>Immediately flushes any pending debounced search query.</summary>
    public void FlushPendingSearch()
    {
        if (!_debouncePending && string.Equals(_committedSearchQuery.Peek(), _searchInputText.Peek(), StringComparison.Ordinal))
        {
            return;
        }
        CancelDebounceTimer();
        var q = _searchInputText.Peek();
        _committedSearchQuery.Value = q;
        OnSearch?.Invoke(q);
        TriggerDataRefresh(immediate: true);
    }

    /// <summary>Retries loading the current remote page after an error.</summary>
    public void RetryLoad() => TriggerDataRefresh(immediate: true);

    /// <summary>Navigates to 1-based <paramref name="page"/> and triggers data refresh.</summary>
    public bool GoToPage(int page)
    {
        var target = Math.Clamp(page, 1, Math.Max(1, TotalPages));
        if (target == _currentPage.Peek() && !_isLoading.Peek() && _loadError.Peek() is null)
        {
            return false;
        }

        _currentPage.Value = target;
        _highlightedIndex.Value = 0;
        TriggerDataRefresh(immediate: true);
        return true;
    }

    /// <summary>Advances to the next page when available.</summary>
    public bool NextPage() => HasNextPage && GoToPage(CurrentPage + 1);

    /// <summary>Moves to the previous page when available.</summary>
    public bool PreviousPage() => HasPreviousPage && GoToPage(CurrentPage - 1);

    /// <summary>Opens the lookup dropdown or modal when neither <see cref="Disabled"/> nor <see cref="ReadOnly"/>.</summary>
    public void OpenLookup()
    {
        if (Disabled || ReadOnly || Open) return;
        EnsureLocalItemsIndexed();
        SyncPopupHostPresentation();
        Open = true;
        _highlightedIndex.Value = FindInitialHighlightIndex();
        OnOpenChange?.Invoke(true);
        TriggerDataRefresh(immediate: true);
    }

    /// <summary>Closes the lookup dropdown or modal.</summary>
    public void CloseLookup()
    {
        CancelDebounceTimer();
        if (!Open && _popupHost.ActiveOverlay is null) return;
        _popupHost.CloseOverlayProgrammatically();
        if (Open)
        {
            Open = false;
            OnOpenChange?.Invoke(false);
        }
    }

    /// <summary>Toggles the lookup open or closed.</summary>
    public void ToggleOpen()
    {
        if (Disabled || ReadOnly) return;
        if (Open) CloseLookup();
        else OpenLookup();
    }

    /// <summary>Selects a single item by primary <paramref name="key"/> (or toggles in <see cref="Multiple"/> mode).</summary>
    public bool SelectKey(string key)
    {
        if (Disabled || ReadOnly || string.IsNullOrEmpty(key)) return false;
        EnsureLocalItemsIndexed();
        if (_knownItemsByKey.TryGetValue(key, out var known) && known.Disabled)
        {
            return false;
        }

        if (Multiple)
        {
            return ToggleMultiKey(key);
        }

        RecordRecentKey(key);
        Value = key;
        _revision.Value = _revision.Peek() + 1;
        CloseLookup();

        var resolved = _knownItemsByKey.TryGetValue(key, out var item) ? item : null;
        OnChange?.Invoke(key);
        OnSelectItem?.Invoke(resolved);

        if (resolved is null)
        {
            TriggerMissingKeyResolution([key]);
        }
        return true;
    }

    /// <summary>Clears the current single or multi selection when permitted.</summary>
    public void Clear()
    {
        if (Disabled || ReadOnly || !HasSelection) return;
        ClearSelectionInternal(notifyCallbacks: true);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // LIFECYCLE & THEME
    // ═══════════════════════════════════════════════════════════════════════════

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _mountedScheduler = ReactiveScheduler.Current;
        EnsureLocalItemsIndexed();
        _searchInputText.Attach(ref disposables);
        _committedSearchQuery.Attach(ref disposables);
        _currentPage.Attach(ref disposables);
        _highlightedIndex.Attach(ref disposables);
        _activeTab.Attach(ref disposables);
        _isLoading.Attach(ref disposables);
        _loadError.Attach(ref disposables);
        _remotePageItems.Attach(ref disposables);
        _remoteTotalCount.Attach(ref disposables);
        _revision.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        _mountedScheduler = scheduler;

        disposables.Add(new ReactiveEffect(() =>
        {
            var local = Items;
            if (!ReferenceEquals(local, _lastObservedLocalItems))
            {
                _lastObservedLocalItems = local;
                IndexItems(local);
                _revision.Value = _revision.Peek() + 1;
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            var single = Value;
            var multi = Values;
            var isMulti = Multiple;

            if (isMulti)
            {
                var fp = multi is { Count: > 0 } ? string.Join('\u001F', multi) : string.Empty;
                if (!string.Equals(fp, _lastResolvedMultiFingerprint, StringComparison.Ordinal))
                {
                    _lastResolvedMultiFingerprint = fp;
                    CheckAndResolveMissingControlledKeys();
                }
            }
            else if (!string.Equals(single, _lastResolvedSingleKey, StringComparison.Ordinal))
            {
                _lastResolvedSingleKey = single;
                CheckAndResolveMissingControlledKeys();
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            _popupHost.ExplicitManager = OverlayManager;
            SyncPopupHostPresentation();
        }, scheduler));

        _popupHost.Attach(
            arena,
            rootNode,
            ref disposables,
            isOpen: () => Open,
            getPopupNode: () => _popupNode,
            getAnchorNode: () => TriggerNode,
            getViewportRect: () => ResolveViewportRect(ViewportRect),
            refreshPopup: ApplyPopupStyles,
            onDismissed: () =>
            {
                CancelDebounceTimer();
                if (Open)
                {
                    Open = false;
                    OnOpenChange?.Invoke(false);
                }
            },
            isBlocked: () => Disabled || ReadOnly || AmbientDisabled);

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Disabled;
            _ = ReadOnly;
            _ = Open;
            _ = Value;
            _ = Values;
            _ = AriaLabel;
            _ = Placeholder;
            _ = _revision.Value;
            if (!arena.IsAlive(rootNode)) return;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            CancelDebounceTimer();
            CancelInFlightRemoteLoad(incrementVersion: true);
            CancelInFlightKeyResolve();
            _mountedScheduler = null;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var globalToken = ResolveArcToken(in theme, config, out var patchHash);
        _popupHost.BackdropColor = globalToken.Scrim;
        var token = ArcSelectToken.FromGlobal(in globalToken);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        _popupHost.RefreshTheme(arena, (a, popup) =>
        {
            ApplyExtendedLayoutTree(a, popup, in token);
            StyleResolver.ResolveTree(a, popup);
        });
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var name = !string.IsNullOrWhiteSpace(AriaLabel)
            ? AriaLabel!
            : (string.IsNullOrWhiteSpace(Placeholder) ? "Lookup" : Placeholder);
        var stateDesc = ReadOnly
            ? (SelectedLabel is { Length: > 0 } sl ? $"{sl} (Read-only)" : "Read-only")
            : (SelectedLabel ?? string.Empty);

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Button,
            name: name,
            value: stateDesc,
            isEnabled: !Disabled,
            isFocusable: !Disabled);
    }

    protected override void OnUnmounting()
    {
        CancelDebounceTimer();
        CancelInFlightRemoteLoad(incrementVersion: true);
        CancelInFlightKeyResolve();
        _popupHost.CloseOverlayProgrammatically();
        base.OnUnmounting();
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // INTERNAL ASYNC REMOTE LOADER, DEBOUNCE & LOCAL FILTERING
    // ═══════════════════════════════════════════════════════════════════════════

    private void SyncPopupHostPresentation()
    {
        var theme = CurrentTheme;
        var globalToken = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
        _popupHost.BackdropColor = globalToken.Scrim;
        _popupHost.CenterInViewportModal = Mode == ArcLookupPresentationMode.Modal;
    }

    private void ApplyPopupStyles(NodeArena arena, NodeId popup)
    {
        var theme = CurrentTheme;
        var globalToken = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
        var token = ArcSelectToken.FromGlobal(in globalToken);
        ApplyExtendedLayoutTree(arena, popup, in token);
        StyleResolver.ResolveTree(arena, popup);
    }

    private void ScheduleDebounce()
    {
        CancelDebounceTimer();
        _debouncePending = true;
        var delay = TimeSpan.FromMilliseconds(_searchDebounceMs);
        _debounceTimer = TimeProvider.CreateTimer(
            static state =>
            {
                var self = (ArcLookup)state!;
                self.MarshalToUi(self.OnDebounceTimerFired);
            },
            this,
            delay,
            Timeout.InfiniteTimeSpan);
    }

    private void OnDebounceTimerFired()
    {
        if (!_debouncePending) return;
        _debouncePending = false;
        _debounceTimer?.Dispose();
        _debounceTimer = null;

        var q = _searchInputText.Peek();
        _committedSearchQuery.Value = q;
        OnSearch?.Invoke(q);
        TriggerDataRefresh(immediate: true);
    }

    private void CancelDebounceTimer()
    {
        _debouncePending = false;
        if (_debounceTimer is not null)
        {
            _debounceTimer.Dispose();
            _debounceTimer = null;
        }
    }

    private void TriggerDataRefresh(bool immediate)
    {
        _ = immediate;
        if (!IsRemoteMode)
        {
            _loadError.Value = null;
            _isLoading.Value = false;
            var rows = VisibleRows;
            if (_highlightedIndex.Peek() >= rows.Length)
            {
                _highlightedIndex.Value = rows.Length > 0 ? 0 : -1;
            }
            _revision.Value = _revision.Peek() + 1;
            return;
        }

        var loader = LoadAsync;
        if (loader is null) return;

        CancelInFlightRemoteLoad(incrementVersion: true);
        var cts = new CancellationTokenSource();
        _activeLoadCts = cts;
        var version = _requestVersion;

        var query = new ArcLookupQuery(
            SearchText: _committedSearchQuery.Peek(),
            Page: _currentPage.Peek(),
            PageSize: EffectivePageSize,
            ContextFilters: _contextFilters,
            ActiveTab: _activeTab.Peek(),
            RecentKeys: _recentKeys.ToArray(),
            FavoriteKeys: _favoriteKeys.ToArray());

        _isLoading.Value = true;
        _loadError.Value = null;
        _revision.Value = _revision.Peek() + 1;

        _ = RunRemoteLoadAsync(loader, query, version, cts);
    }

    private async Task RunRemoteLoadAsync(
        Func<ArcLookupQuery, CancellationToken, Task<ArcLookupPageResult>> loader,
        ArcLookupQuery query,
        int version,
        CancellationTokenSource cts)
    {
        ArcLookupPageResult? pageResult = null;
        string? error = null;
        var canceled = false;

        try
        {
            pageResult = await loader(query, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }
        catch (Exception ex)
        {
            error = string.IsNullOrWhiteSpace(ex.Message) ? "Failed to load records." : ex.Message;
        }

        MarshalToUi(() =>
        {
            // Strict race guard: discard stale or canceled responses even if the provider ignored CancellationToken.
            if (version != _requestVersion)
            {
                return;
            }

            if (ReferenceEquals(_activeLoadCts, cts))
            {
                _activeLoadCts = null;
                cts.Dispose();
            }

            if (canceled)
            {
                _isLoading.Value = false;
                _revision.Value = _revision.Peek() + 1;
                return;
            }

            if (error is not null)
            {
                _isLoading.Value = false;
                _loadError.Value = error;
                _remotePageItems.Value = [];
                _revision.Value = _revision.Peek() + 1;
                return;
            }

            var items = pageResult?.Items ?? [];
            IndexItems(items);
            var total = Math.Max(items.Count, pageResult?.TotalCount ?? items.Count);

            ReactiveScheduler.Current.Batch(() =>
            {
                _isLoading.Value = false;
                _loadError.Value = null;
                _remotePageItems.Value = items;
                _remoteTotalCount.Value = total;
                _highlightedIndex.Value = FindFirstEnabledIndex(items);
                _revision.Value = _revision.Peek() + 1;
            });
        });
    }

    private void CheckAndResolveMissingControlledKeys()
    {
        EnsureLocalItemsIndexed();
        var resolver = ResolveItemsByKeysAsync;
        if (resolver is null) return;

        var missing = new List<string>(4);
        if (Multiple)
        {
            if (Values is { Count: > 0 } vs)
            {
                for (var i = 0; i < vs.Count; i++)
                {
                    if (!string.IsNullOrEmpty(vs[i]) && !_knownItemsByKey.ContainsKey(vs[i]))
                    {
                        missing.Add(vs[i]);
                    }
                }
            }
        }
        else if (!string.IsNullOrEmpty(Value) && !_knownItemsByKey.ContainsKey(Value))
        {
            missing.Add(Value);
        }

        if (missing.Count > 0)
        {
            TriggerMissingKeyResolution(missing);
        }
    }

    private void TriggerMissingKeyResolution(List<string> keys)
    {
        var resolver = ResolveItemsByKeysAsync;
        if (resolver is null || keys.Count == 0) return;

        CancelInFlightKeyResolve();
        var cts = new CancellationTokenSource();
        _activeResolveCts = cts;
        var version = ++_resolveVersion;
        var contextSnap = _contextFilters;

        _ = RunResolveKeysAsync(resolver, keys, contextSnap, version, cts);
    }

    private async Task RunResolveKeysAsync(
        Func<IReadOnlyList<string>, IReadOnlyDictionary<string, string>?, CancellationToken, Task<IReadOnlyList<ArcLookupItem>>> resolver,
        IReadOnlyList<string> keys,
        IReadOnlyDictionary<string, string>? contextSnap,
        int version,
        CancellationTokenSource cts)
    {
        IReadOnlyList<ArcLookupItem>? resolved;
        try
        {
            resolved = await resolver(keys, contextSnap, cts.Token).ConfigureAwait(false);
        }
        catch
        {
            return;
        }

        MarshalToUi(() =>
        {
            if (version != _resolveVersion) return;
            if (ReferenceEquals(_activeResolveCts, cts))
            {
                _activeResolveCts = null;
                cts.Dispose();
            }

            if (resolved is { Count: > 0 })
            {
                IndexItems(resolved);
                _revision.Value = _revision.Peek() + 1;
            }
        });
    }

    private void CancelInFlightRemoteLoad(bool incrementVersion)
    {
        if (incrementVersion)
        {
            _requestVersion++;
        }
        if (_activeLoadCts is not null)
        {
            try
            {
                _activeLoadCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            _activeLoadCts.Dispose();
            _activeLoadCts = null;
        }
        _isLoading.Value = false;
    }

    private void CancelInFlightKeyResolve()
    {
        _resolveVersion++;
        if (_activeResolveCts is not null)
        {
            try
            {
                _activeResolveCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            _activeResolveCts.Dispose();
            _activeResolveCts = null;
        }
    }

    private void MarshalToUi(Action callback)
    {
        if (_mountedScheduler is { } sched && !sched.CheckAccess())
        {
            sched.PostToFrame(callback);
        }
        else
        {
            callback();
        }
    }

    private void EnsureLocalItemsIndexed()
    {
        var items = Items;
        if (!ReferenceEquals(items, _lastObservedLocalItems))
        {
            _lastObservedLocalItems = items;
            IndexItems(items);
        }
    }

    private void IndexItems(IReadOnlyList<ArcLookupItem>? items)
    {
        if (items is null) return;
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            _knownItemsByKey[item.Key] = item;
            if (item.IsFavorite)
            {
                _favoriteKeys.Add(item.Key);
            }
        }
    }

    private List<ArcLookupItem> BuildFilteredLocalItems()
    {
        var src = Items;
        if (src is null || src.Count == 0) return [];

        var tab = _activeTab.Value;
        var query = _committedSearchQuery.Value.Trim();
        var hasQuery = query.Length > 0;
        var cols = EffectiveColumns;

        if (tab == ArcLookupFilterTab.Recent)
        {
            var recentItems = new List<ArcLookupItem>(_recentKeys.Count);
            var byKey = new Dictionary<string, ArcLookupItem>(src.Count, StringComparer.Ordinal);
            for (var i = 0; i < src.Count; i++) byKey[src[i].Key] = src[i];

            for (var i = 0; i < _recentKeys.Count; i++)
            {
                if (byKey.TryGetValue(_recentKeys[i], out var item)
                    && MatchesLocalContext(item)
                    && (!hasQuery || MatchesLocalSearch(query, item, cols)))
                {
                    recentItems.Add(item);
                }
            }
            return recentItems;
        }

        var result = new List<ArcLookupItem>(src.Count);
        for (var i = 0; i < src.Count; i++)
        {
            var item = src[i];
            if (tab == ArcLookupFilterTab.Favorites && !_favoriteKeys.Contains(item.Key))
            {
                continue;
            }
            if (!MatchesLocalContext(item))
            {
                continue;
            }
            if (hasQuery && !MatchesLocalSearch(query, item, cols))
            {
                continue;
            }
            result.Add(item);
        }
        return result;
    }

    private ArcLookupItem[] BuildLocalPageItems()
    {
        var filtered = BuildFilteredLocalItems();
        if (filtered.Count == 0) return [];

        var pageSize = EffectivePageSize;
        var maxPage = Math.Max(1, (filtered.Count + pageSize - 1) / pageSize);
        var page = Math.Clamp(_currentPage.Value, 1, maxPage);
        var start = (page - 1) * pageSize;
        if (start >= filtered.Count) return [];

        var count = Math.Min(pageSize, filtered.Count - start);
        var slice = new ArcLookupItem[count];
        for (var i = 0; i < count; i++)
        {
            slice[i] = filtered[start + i];
        }
        return slice;
    }

    private bool MatchesLocalContext(ArcLookupItem item)
    {
        if (_contextFilters is null || _contextFilters.Count == 0) return true;
        if (LocalContextPredicate is not null)
        {
            return LocalContextPredicate(item, _contextFilters);
        }

        foreach (var kv in _contextFilters)
        {
            if (string.IsNullOrEmpty(kv.Value)) continue;
            var actual = item.GetField(kv.Key);
            if (!string.Equals(actual, kv.Value, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        return true;
    }

    private bool MatchesLocalSearch(string query, ArcLookupItem item, IReadOnlyList<ArcLookupColumn> cols)
    {
        if (LocalSearchPredicate is not null)
        {
            return LocalSearchPredicate(query, item);
        }

        if (item.Code.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrEmpty(item.ShortCode) && item.ShortCode.Contains(query, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrEmpty(item.Description) && item.Description.Contains(query, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        for (var c = 0; c < cols.Count; c++)
        {
            if (!cols[c].Searchable) continue;
            var text = item.GetField(cols[c].Key);
            if (!string.IsNullOrEmpty(text) && text.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private string FormatItemLabel(ArcLookupItem item)
        => DisplayFormatter is not null ? (DisplayFormatter(item) ?? string.Empty) : item.FormatDisplayLabel(ShowCodeInLabel);

    private HashSet<string> BuildSelectedKeySet()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (Multiple)
        {
            if (Values is { Count: > 0 } vs)
            {
                for (var i = 0; i < vs.Count; i++)
                {
                    if (!string.IsNullOrEmpty(vs[i])) set.Add(vs[i]);
                }
            }
        }
        else if (!string.IsNullOrEmpty(Value))
        {
            set.Add(Value);
        }
        return set;
    }

    private bool ToggleMultiKey(string key)
    {
        var next = new List<string>(Values?.Count ?? 4);
        var removed = false;
        if (Values is { Count: > 0 } existing)
        {
            for (var i = 0; i < existing.Count; i++)
            {
                if (string.Equals(existing[i], key, StringComparison.Ordinal))
                {
                    removed = true;
                }
                else if (!string.IsNullOrEmpty(existing[i]))
                {
                    next.Add(existing[i]);
                }
            }
        }

        if (!removed)
        {
            next.Add(key);
            RecordRecentKey(key);
        }

        var nextArr = next.ToArray();
        Values = nextArr;
        _revision.Value = _revision.Peek() + 1;
        OnValuesChange?.Invoke(nextArr);
        OnSelectItems?.Invoke(SelectedItems);
        return true;
    }

    private void ClearSelectionInternal(bool notifyCallbacks)
    {
        if (Multiple)
        {
            string[] empty = [];
            Values = empty;
            _revision.Value = _revision.Peek() + 1;
            if (notifyCallbacks)
            {
                OnValuesChange?.Invoke(empty);
                OnSelectItems?.Invoke([]);
            }
        }
        else
        {
            Value = null;
            _revision.Value = _revision.Peek() + 1;
            if (notifyCallbacks)
            {
                OnChange?.Invoke(null);
                OnSelectItem?.Invoke(null);
            }
        }
    }

    private void RecordRecentKey(string key)
    {
        _recentKeys.Remove(key);
        _recentKeys.Insert(0, key);
        if (_recentKeys.Count > _maxRecentCount)
        {
            _recentKeys.RemoveRange(_maxRecentCount, _recentKeys.Count - _maxRecentCount);
        }
    }

    private static string ComputeContextFingerprint(IReadOnlyDictionary<string, string>? filters)
    {
        if (filters is null || filters.Count == 0) return string.Empty;
        var pairs = new List<(string Key, string Val)>(filters.Count);
        foreach (var kv in filters)
        {
            pairs.Add((kv.Key ?? string.Empty, kv.Value ?? string.Empty));
        }
        pairs.Sort(static (a, b) => string.Compare(a.Key, b.Key, StringComparison.Ordinal));

        var parts = new string[pairs.Count];
        for (var i = 0; i < pairs.Count; i++)
        {
            parts[i] = $"{pairs[i].Key}={pairs[i].Val}";
        }
        return string.Join('\u001E', parts);
    }

    private int FindInitialHighlightIndex()
    {
        var rows = VisibleRows;
        for (var i = 0; i < rows.Length; i++)
        {
            if (rows[i].IsSelected && !rows[i].Item.Disabled) return i;
        }
        for (var i = 0; i < rows.Length; i++)
        {
            if (!rows[i].Item.Disabled) return i;
        }
        return -1;
    }

    private static int FindFirstEnabledIndex(IReadOnlyList<ArcLookupItem> items)
    {
        for (var i = 0; i < items.Count; i++)
        {
            if (!items[i].Disabled) return i;
        }
        return -1;
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // UI EVENT HANDLERS
    // ═══════════════════════════════════════════════════════════════════════════

    private void HandleTriggerClick(RoutedEvent evt)
    {
        if (Disabled || ReadOnly) return;
        evt.StopPropagation();
        ToggleOpen();
    }

    private void HandleClearClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Clear();
    }

    private void HandleClearSearchClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        SetSearchQuery(string.Empty, immediate: true);
    }

    private void HandleCloseClick() => CloseLookup();

    private void HandleRetryClick() => RetryLoad();

    private void HandleTabAllClick() => SetActiveTab(ArcLookupFilterTab.All);

    private void HandleTabRecentClick() => SetActiveTab(ArcLookupFilterTab.Recent);

    private void HandleTabFavoritesClick() => SetActiveTab(ArcLookupFilterTab.Favorites);

    private void HandlePrevPageClick() => _ = PreviousPage();

    private void HandleNextPageClick() => _ = NextPage();

    private void HandleQuickCreateClick() => OnQuickCreate?.Invoke(_searchInputText.Peek());

    private void HandleFavoriteClick(RoutedEvent evt, string key)
    {
        evt.StopPropagation();
        _ = ToggleFavorite(key);
    }

    private void HandleRowClick(int rowIndex)
    {
        if (Disabled || ReadOnly) return;
        var rows = VisibleRows;
        if (rowIndex < 0 || rowIndex >= rows.Length) return;
        var target = rows[rowIndex].Item;
        if (target.Disabled) return;

        _highlightedIndex.Value = rowIndex;
        _ = SelectKey(target.Key);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        var isCtrl = (evt.Modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;

        if (!Open)
        {
            if (ReadOnly) return;
            if (key is VirtualKey.F7 or VirtualKey.Down or VirtualKey.Enter or VirtualKey.Space)
            {
                OpenLookup();
                evt.PreventDefault();
            }
            else if (key is VirtualKey.Delete or VirtualKey.Backspace && AllowClear && HasSelection)
            {
                Clear();
                evt.PreventDefault();
            }
            return;
        }

        switch (key)
        {
            case VirtualKey.Escape:
                CloseLookup();
                evt.PreventDefault();
                break;

            case VirtualKey.Down:
                MoveHighlight(+1);
                evt.PreventDefault();
                break;

            case VirtualKey.Up:
                MoveHighlight(-1);
                evt.PreventDefault();
                break;

            case VirtualKey.PageDown:
                if (NextPage()) evt.PreventDefault();
                break;

            case VirtualKey.PageUp:
                if (PreviousPage()) evt.PreventDefault();
                break;

            case VirtualKey.Home when !_searchInputNode.IsNone && evt.Target != _searchInputNode:
                MoveHighlightToEdge(first: true);
                evt.PreventDefault();
                break;

            case VirtualKey.End when !_searchInputNode.IsNone && evt.Target != _searchInputNode:
                MoveHighlightToEdge(first: false);
                evt.PreventDefault();
                break;

            case VirtualKey.Enter:
            {
                if (_debouncePending)
                {
                    FlushPendingSearch();
                }
                else if (Multiple && isCtrl)
                {
                    CloseLookup();
                }
                else if (_highlightedIndex.Peek() >= 0)
                {
                    HandleRowClick(_highlightedIndex.Peek());
                }
                evt.PreventDefault();
                break;
            }

            case VirtualKey.Space:
            {
                var isSearchTarget = !_searchInputNode.IsNone && evt.Target == _searchInputNode;
                if (isSearchTarget && !isCtrl)
                {
                    break;
                }
                if (_highlightedIndex.Peek() >= 0)
                {
                    HandleRowClick(_highlightedIndex.Peek());
                    evt.PreventDefault();
                }
                break;
            }
        }
    }

    private void MoveHighlight(int delta)
    {
        var rows = VisibleRows;
        if (rows.Length == 0)
        {
            _highlightedIndex.Value = -1;
            return;
        }

        var current = _highlightedIndex.Peek();
        var start = current < 0 ? (delta > 0 ? -1 : rows.Length) : current;
        for (var step = 1; step <= rows.Length; step++)
        {
            var idx = (start + (delta * step) + (rows.Length * 2)) % rows.Length;
            if (!rows[idx].Item.Disabled)
            {
                _highlightedIndex.Value = idx;
                return;
            }
        }
    }

    private void MoveHighlightToEdge(bool first)
    {
        var rows = VisibleRows;
        if (first)
        {
            for (var i = 0; i < rows.Length; i++)
            {
                if (!rows[i].Item.Disabled)
                {
                    _highlightedIndex.Value = i;
                    return;
                }
            }
        }
        else
        {
            for (var i = rows.Length - 1; i >= 0; i--)
            {
                if (!rows[i].Item.Disabled)
                {
                    _highlightedIndex.Value = i;
                    return;
                }
            }
        }
    }
}

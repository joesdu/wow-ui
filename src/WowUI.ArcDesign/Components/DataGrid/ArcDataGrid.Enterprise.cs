using System.Globalization;
using System.Text;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

public partial class ArcDataGrid
{
    private readonly record struct FlatVirtualDescriptor(
        bool IsGroupHeader,
        string GroupKey,
        string GroupTitle,
        string GroupSummary,
        int GroupDepth,
        int GroupCount,
        bool IsCollapsed,
        TrackedRow? Row,
        int DataRowIndex,
        float HeightPx);

    private sealed class LazyRowDetailSlot : IDisposable
    {
        public bool IsLoading;
        public string? Error;
        public WowComponent? Component;
        public CancellationTokenSource? Cts;
        public int Generation;

        public void CancelInFlight()
        {
            if (Cts is not null)
            {
                try
                {
                    Cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
                Cts.Dispose();
                Cts = null;
            }
            IsLoading = false;
        }

        public void Dispose() => CancelInFlight();
    }

    private readonly Dictionary<string, float> _columnWidthOverrides = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _columnVisibilityOverrides = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ArcDataGridColumnPin> _columnPinOverrides = new(StringComparer.Ordinal);
    private readonly List<ArcDataGridSortDescriptor> _multiSorts = [];
    private readonly List<ArcDataGridFilterClause> _filters = [];
    private readonly Dictionary<string, string> _quickRowFilterTexts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pinnedTopRowIds = [with(StringComparer.Ordinal)];
    private readonly HashSet<string> _expandedDetailRowIds = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, LazyRowDetailSlot> _lazyDetails = new(StringComparer.Ordinal);

    private readonly ArcScopedState<float> _scrollY = new(0f);
    private readonly ArcScopedState<float> _scrollX = new(0f);
    private readonly ArcScopedState<string?> _openFilterColumnKey = new(null);
    private readonly ArcScopedState<string> _filterPopupSearch = new(string.Empty);
    private readonly ArcScopedState<string> _filterPopupValue = new(string.Empty);
    private readonly ArcScopedState<ArcDataGridFilterOperator> _filterPopupOperator = new(ArcDataGridFilterOperator.Contains);
    private readonly HashSet<string> _filterPopupSelectedValues = [with(StringComparer.Ordinal)];

    private readonly ArcScopedState<int> _remotePage = new(1);
    private readonly ArcScopedState<int> _remoteTotalCount = new(0);
    private readonly ArcScopedState<bool> _isRemoteLoading = new(false);
    private readonly ArcScopedState<string?> _remoteError = new(null);
    private IReadOnlyDictionary<string, string>? _remoteSummaryTotals;
    private CancellationTokenSource? _remoteLoadCts;
    private int _remoteRequestVersion;

    private readonly ArcPopupPortalHost _filterPopupHost = new("ArcDataGridFilterPopup")
    {
        MatchAnchorWidth = false,
        AutoSizeWidth = true,
        AutoSizeHeight = true,
        MinPopupWidth = 220f,
        EstimatedWidth = 240f,
        EstimatedHeight = 260f
    };

    private NodeId _bodyScrollNode = NodeId.None;
    private NodeId _filterPopupNode = NodeId.None;
    private NodeId _activeFilterAnchorNode = NodeId.None;
    private readonly Dictionary<string, NodeId> _headerNodesByKey = new(StringComparer.Ordinal);
    private string? _resizingColumnKey;
    private float _resizeStartPointerX;
    private float _resizeStartWidth;
    private int _lastMountedVirtualCount;
    private int _lastTotalFlatCount;
    private float _topVirtualSpacerPx;
    private float _bottomVirtualSpacerPx;

    // ═══════════════════════════════════════════════════════════════════════════
    // ENTERPRISE CONFIGURATION & STATE PROPERTIES (ISSUE #49)
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>Enables viewport row virtualization so 1,000+ / 10,000+ row tables mount only visible rows (default <see langword="true"/>).</summary>
    public bool VirtualizeRows { get; set; } = true;

    /// <summary>Logical viewport height in pixels used for virtual row windowing and <c>max-height</c> of the scroll body (default <c>360</c>).</summary>
    public float ViewportHeightPx
    {
        get => _viewportHeightPx;
        set
        {
            var clamped = float.IsFinite(value) && value >= 80f ? value : 360f;
            if (MathF.Abs(_viewportHeightPx - clamped) > 0.5f)
            {
                _viewportHeightPx = clamped;
                _revision.Value = _revision.Peek() + 1;
            }
        }
    }
    private float _viewportHeightPx = 360f;

    /// <summary>Number of extra rows mounted above and below the active viewport during virtualization (default <c>4</c>).</summary>
    public int OverscanRows
    {
        get => _overscanRows;
        set => _overscanRows = Math.Max(0, value);
    }
    private int _overscanRows = 4;

    /// <summary>Number of rows currently materialized inside the virtualized DOM window.</summary>
    public int MountedVisualRowCount
    {
        get
        {
            _ = VirtualizedBodyRows;
            return _lastMountedVirtualCount;
        }
    }

    /// <summary>Total number of flattened visual rows (group headers + non-pinned data rows) before virtual slicing.</summary>
    public int TotalVisualRowCount
    {
        get
        {
            _ = VirtualizedBodyRows;
            return _lastTotalFlatCount;
        }
    }

    /// <summary>Current vertical scroll offset in logical pixels.</summary>
    public float VerticalScrollOffset => _scrollY.Value;

    /// <summary>Current horizontal scroll offset in logical pixels.</summary>
    public float HorizontalScrollOffset => _scrollX.Value;

    /// <summary>Shows an inline quick-filter input bar directly beneath the column headers.</summary>
    public bool ShowFilterRow { get; set; }

    /// <summary>Shows a compact column visibility chooser strip above the header.</summary>
    public bool ShowColumnChooser { get; set; }

    /// <summary>Logical operator combining active <see cref="Filters"/> (<see cref="ArcDataGridFilterLogic.And"/> or <see cref="ArcDataGridFilterLogic.Or"/>).</summary>
    public ArcDataGridFilterLogic FilterLogic
    {
        get => _filterLogic;
        set
        {
            if (_filterLogic == value) return;
            _filterLogic = value;
            OnQueryStructureChanged();
        }
    }
    private ArcDataGridFilterLogic _filterLogic = ArcDataGridFilterLogic.And;

    /// <summary>Active column filter clauses.</summary>
    public IReadOnlyList<ArcDataGridFilterClause> Filters => _filters;

    /// <summary>Active multi-column sort descriptors in priority order.</summary>
    public IReadOnlyList<ArcDataGridSortDescriptor> SortDescriptors => _multiSorts;

    /// <summary>Multi-column grouping hierarchy keys (takes precedence over single <see cref="GroupByColumnKey"/> when non-empty).</summary>
    public IReadOnlyList<string>? GroupByColumnKeys
    {
        get => _groupByColumnKeys;
        set
        {
            _groupByColumnKeys = value;
            _collapsedGroups.Clear();
            OnQueryStructureChanged();
        }
    }
    private IReadOnlyList<string>? _groupByColumnKeys;

    /// <summary>Declarative column aggregations rendered inside group headers and the bottom summary footer row.</summary>
    public IReadOnlyList<ArcDataGridAggregation>? Aggregations
    {
        get => _aggregations;
        set
        {
            _aggregations = value;
            _revision.Value = _revision.Peek() + 1;
        }
    }
    private IReadOnlyList<ArcDataGridAggregation>? _aggregations;

    /// <summary>Row IDs frozen to the top of the grid viewport (unaffected by vertical scrolling).</summary>
    public IReadOnlyCollection<string> PinnedTopRowIds => _pinnedTopRowIds;

    /// <summary>Optional server-side paginated data source.</summary>
    public IArcDataGridRemoteSource? RemoteSource { get; set; }

    /// <summary>Optional delegate-based server-side paginated loader.</summary>
    public Func<ArcDataGridRemoteQuery, CancellationToken, Task<ArcDataGridRemoteResult>>? RemoteLoadAsync { get; set; }

    /// <summary>True when operating in server-side remote pagination mode.</summary>
    public bool IsRemoteMode => RemoteSource is not null || RemoteLoadAsync is not null;

    /// <summary>Active 1-based page index in remote mode.</summary>
    public int RemotePage => _remotePage.Value;

    /// <summary>Page size requested in remote mode (default <c>50</c>).</summary>
    public int RemotePageSize
    {
        get => _remotePageSize;
        set => _remotePageSize = Math.Max(1, value);
    }
    private int _remotePageSize = 50;

    /// <summary>Total server-side row count reported by the latest remote response.</summary>
    public int RemoteTotalCount => _remoteTotalCount.Value;

    /// <summary>Total number of remote pages (at least 1).</summary>
    public int RemoteTotalPages => (int)Math.Max(1L, ((long)Math.Max(0, RemoteTotalCount) + RemotePageSize - 1L) / RemotePageSize);

    /// <summary>True while a remote server request is in flight.</summary>
    public bool IsRemoteLoading => _isRemoteLoading.Value;

    /// <summary>Error message from the latest failed remote request, or <see langword="null"/>.</summary>
    public string? RemoteError => _remoteError.Value;

    /// <summary>Optional synchronous row detail component factory.</summary>
    public Func<ArcDataGridRowDetailContext, WowComponent>? RowDetailTemplate { get; set; }

    /// <summary>Optional asynchronous lazy row detail loader invoked on first row expansion.</summary>
    public Func<ArcDataGridRowDetailContext, CancellationToken, Task<WowComponent>>? LoadRowDetailAsync { get; set; }

    /// <summary>Estimated height in logical pixels reserved for an expanded row detail panel during virtualization (default <c>88</c>).</summary>
    public float RowDetailHeightPx { get; set; } = 88f;

    /// <summary>True when rows support expandable detail sub-views.</summary>
    public bool HasRowDetails => RowDetailTemplate is not null || LoadRowDetailAsync is not null;

    /// <summary>Optional portal manager for the column header filter popup.</summary>
    public PortalOverlayManager? OverlayManager { get; set; }

    // ═══════════════════════════════════════════════════════════════════════════
    // PUBLIC METHODS: VIRTUAL SCROLL, PINNING, RESIZE, VISIBILITY & LAYOUT JSON
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>Programmatically updates the vertical scroll offset (driving row virtualization in headless and live environments).</summary>
    public void SetVerticalScrollOffset(float scrollY)
    {
        var clamped = float.IsFinite(scrollY) && scrollY > 0f ? scrollY : 0f;
        if (MathF.Abs(_scrollY.Peek() - clamped) < 0.5f) return;
        _scrollY.Value = clamped;
        if (MountedArena is { } arena && !_bodyScrollNode.IsNone && arena.IsAlive(_bodyScrollNode))
        {
            LayoutStyleTable.SetScrollOffset(arena, _bodyScrollNode, _scrollX.Peek(), clamped);
        }
    }

    /// <summary>Programmatically updates the horizontal scroll offset while keeping left/right pinned columns anchored.</summary>
    public void SetHorizontalScrollOffset(float scrollX)
    {
        var clamped = float.IsFinite(scrollX) && scrollX > 0f ? scrollX : 0f;
        if (MathF.Abs(_scrollX.Peek() - clamped) < 0.5f) return;
        _scrollX.Value = clamped;
        if (MountedArena is { } arena && !_bodyScrollNode.IsNone && arena.IsAlive(_bodyScrollNode))
        {
            LayoutStyleTable.SetScrollOffset(arena, _bodyScrollNode, clamped, _scrollY.Peek());
        }
    }

    /// <summary>Scrolls the virtualized viewport so ordered data row <paramref name="dataRowIndex"/> is visible.</summary>
    public void ScrollToRow(int dataRowIndex)
    {
        var flat = BuildFlatVirtualDescriptors(out var prefixY, out _);
        for (var i = 0; i < flat.Count; i++)
        {
            if (!flat[i].IsGroupHeader && flat[i].DataRowIndex == dataRowIndex)
            {
                SetVerticalScrollOffset(prefixY[i]);
                return;
            }
        }
    }

    /// <summary>Pins <paramref name="rowId"/> to the frozen top strip above the vertical scroll body.</summary>
    public bool PinRowTop(string rowId)
    {
        if (string.IsNullOrEmpty(rowId) || !_pinnedTopRowIds.Add(rowId)) return false;
        _revision.Value = _revision.Peek() + 1;
        return true;
    }

    /// <summary>Unpins <paramref name="rowId"/> from the frozen top strip.</summary>
    public bool UnpinRowTop(string rowId)
    {
        if (string.IsNullOrEmpty(rowId) || !_pinnedTopRowIds.Remove(rowId)) return false;
        _revision.Value = _revision.Peek() + 1;
        return true;
    }

    /// <summary>Clears all frozen top rows.</summary>
    public void ClearPinnedRows()
    {
        if (_pinnedTopRowIds.Count == 0) return;
        _pinnedTopRowIds.Clear();
        _revision.Value = _revision.Peek() + 1;
    }

    /// <summary>Sets the horizontal pin zone (<c>Left</c>, <c>None</c>, <c>Right</c>) for <paramref name="columnKey"/>.</summary>
    public bool SetColumnPin(string columnKey, ArcDataGridColumnPin pin)
    {
        if (string.IsNullOrEmpty(columnKey) || FindRawColumn(columnKey) is null) return false;
        _columnPinOverrides[columnKey] = pin;
        _revision.Value = _revision.Peek() + 1;
        return true;
    }

    /// <summary>Resizes <paramref name="columnKey"/> clamped to [<see cref="ArcDataGridColumn.MinWidthPx"/>, <see cref="ArcDataGridColumn.MaxWidthPx"/>].</summary>
    public bool ResizeColumn(string columnKey, float widthPx)
    {
        var col = FindRawColumn(columnKey);
        if (col is null || !col.Resizable || !float.IsFinite(widthPx)) return false;

        var minW = MathF.Max(36f, col.MinWidthPx);
        var maxW = MathF.Max(minW, col.MaxWidthPx);
        var clamped = Math.Clamp(widthPx, minW, maxW);
        _columnWidthOverrides[columnKey] = clamped;
        _revision.Value = _revision.Peek() + 1;
        return true;
    }

    /// <summary>Returns the effective width in logical pixels for <paramref name="columnKey"/>.</summary>
    public float GetColumnWidth(string columnKey)
    {
        var col = FindRawColumn(columnKey);
        if (col is null) return 0f;
        return ResolveEffectiveColumnWidth(col);
    }

    /// <summary>Shows or hides <paramref name="columnKey"/>.</summary>
    public bool SetColumnVisible(string columnKey, bool visible)
    {
        if (string.IsNullOrEmpty(columnKey) || FindRawColumn(columnKey) is null) return false;
        _columnVisibilityOverrides[columnKey] = visible;
        _revision.Value = _revision.Peek() + 1;
        return true;
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="columnKey"/> is currently visible.</summary>
    public bool IsColumnVisible(string columnKey)
    {
        var col = FindRawColumn(columnKey);
        return col is not null && ResolveEffectiveColumnVisible(col);
    }

    /// <summary>Returns the effective horizontal pin zone for <paramref name="columnKey"/>.</summary>
    public ArcDataGridColumnPin GetColumnPin(string columnKey)
    {
        var col = FindRawColumn(columnKey);
        return col is not null ? ResolveEffectiveColumnPin(col) : ArcDataGridColumnPin.None;
    }

    /// <summary>Returns all currently visible columns ordered across Left Pinned, Center, and Right Pinned zones.</summary>
    public IReadOnlyList<ArcDataGridColumn> GetVisibleColumns()
    {
        var vis = GetEffectiveVisibleColumns(out _);
        var arr = new ArcDataGridColumn[vis.Count];
        for (var i = 0; i < vis.Count; i++) arr[i] = vis[i].Col;
        return arr;
    }

    /// <summary>Returns the ordered row IDs currently rendered in the frozen top strip.</summary>
    public IReadOnlyList<string> GetFrozenTopRowIds()
    {
        var frozen = FrozenTopRows;
        var ids = new string[frozen.Length];
        for (var i = 0; i < frozen.Length; i++) ids[i] = frozen[i].RowId;
        return ids;
    }

    /// <summary>Returns the latest lazy row-detail error message for <paramref name="rowId"/>, or <see langword="null"/>.</summary>
    public string? GetRowDetailError(string rowId)
        => !string.IsNullOrEmpty(rowId) && _lazyDetails.TryGetValue(rowId, out var slot) ? slot.Error : null;

    /// <summary>Returns the loaded row-detail <see cref="WowComponent"/> for <paramref name="rowId"/>, or <see langword="null"/>.</summary>
    public WowComponent? GetRowDetailComponent(string rowId)
        => !string.IsNullOrEmpty(rowId) && _lazyDetails.TryGetValue(rowId, out var slot) ? slot.Component : null;

    /// <summary>Serializes column order, widths, visibility, pin zones, multi-sort, and grouping to Native-AOT-safe JSON.</summary>
    public string SaveLayoutJson()
    {
        var cols = Columns ?? [];
        var colStates = new ArcDataGridColumnLayoutState[cols.Count];
        for (var i = 0; i < cols.Count; i++)
        {
            var c = cols[i];
            colStates[i] = new ArcDataGridColumnLayoutState
            {
                Key = c.Key,
                WidthPx = ResolveEffectiveColumnWidth(c),
                Visible = ResolveEffectiveColumnVisible(c),
                Pin = ResolveEffectiveColumnPin(c)
            };
        }

        var sorts = GetEffectiveSortDescriptors();
        var sortStates = new ArcDataGridSortLayoutState[sorts.Length];
        for (var i = 0; i < sorts.Length; i++)
        {
            sortStates[i] = new ArcDataGridSortLayoutState
            {
                ColumnKey = sorts[i].ColumnKey,
                Direction = sorts[i].Direction
            };
        }

        var snap = new ArcDataGridLayoutSnapshot
        {
            Columns = colStates,
            Sorts = sortStates.Length > 0 ? sortStates : null,
            GroupByKeys = ResolveEffectiveGroupKeys().ToArray()
        };
        return snap.ToJson();
    }

    /// <summary>Restores column order, widths, visibility, pin zones, multi-sort, and grouping from JSON.</summary>
    public bool LoadLayoutJson(string json)
    {
        if (!ArcDataGridLayoutSnapshot.TryFromJson(json, out var snap) || snap is null)
        {
            return false;
        }

        var cols = Columns;
        if (cols is { Count: > 0 } && snap.Columns.Length > 0)
        {
            var byKey = new Dictionary<string, ArcDataGridColumn>(cols.Count, StringComparer.Ordinal);
            for (var i = 0; i < cols.Count; i++) byKey[cols[i].Key] = cols[i];

            var reordered = new List<ArcDataGridColumn>(cols.Count);
            var placed = new HashSet<string>(StringComparer.Ordinal);

            for (var i = 0; i < snap.Columns.Length; i++)
            {
                var st = snap.Columns[i];
                if (byKey.TryGetValue(st.Key, out var col) && placed.Add(st.Key))
                {
                    reordered.Add(col);
                    _columnWidthOverrides[st.Key] = Math.Clamp(st.WidthPx, MathF.Max(36f, col.MinWidthPx), MathF.Max(48f, col.MaxWidthPx));
                    _columnVisibilityOverrides[st.Key] = st.Visible;
                    _columnPinOverrides[st.Key] = st.Pin;
                }
            }

            for (var i = 0; i < cols.Count; i++)
            {
                if (placed.Add(cols[i].Key))
                {
                    reordered.Add(cols[i]);
                }
            }

            var arr = reordered.ToArray();
            _syncedColumnsSource = arr;
            Columns = arr;
        }

        _multiSorts.Clear();
        if (snap.Sorts is { Length: > 0 })
        {
            for (var i = 0; i < snap.Sorts.Length; i++)
            {
                if (snap.Sorts[i].Direction != ArcDataGridSortDirection.None && !string.IsNullOrEmpty(snap.Sorts[i].ColumnKey))
                {
                    _multiSorts.Add(new ArcDataGridSortDescriptor(snap.Sorts[i].ColumnKey, snap.Sorts[i].Direction));
                }
            }
        }

        ReactiveScheduler.Current.Batch(() =>
        {
            if (_multiSorts.Count > 0)
            {
                _sortColumnKey.Value = _multiSorts[0].ColumnKey;
                _sortDirection.Value = _multiSorts[0].Direction;
            }
            else
            {
                _sortColumnKey.Value = null;
                _sortDirection.Value = ArcDataGridSortDirection.None;
            }
        });

        _groupByColumnKeys = snap.GroupByKeys is { Length: > 0 } gk ? gk : null;
        _collapsedGroups.Clear();
        OnQueryStructureChanged();
        return true;
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // PUBLIC METHODS: MULTI-SORT, FILTERING, REMOTE PAGINATION & ROW DETAILS
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>Sets an explicit multi-column sort priority list.</summary>
    public void SetSorts(IReadOnlyList<ArcDataGridSortDescriptor>? sorts)
    {
        CancelEdit();
        _multiSorts.Clear();
        if (sorts is not null)
        {
            for (var i = 0; i < sorts.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(sorts[i].ColumnKey) && sorts[i].Direction != ArcDataGridSortDirection.None)
                {
                    _multiSorts.Add(sorts[i]);
                }
            }
        }

        ReactiveScheduler.Current.Batch(() =>
        {
            if (_multiSorts.Count > 0)
            {
                _sortColumnKey.Value = _multiSorts[0].ColumnKey;
                _sortDirection.Value = _multiSorts[0].Direction;
            }
            else
            {
                _sortColumnKey.Value = null;
                _sortDirection.Value = ArcDataGridSortDirection.None;
            }
        });

        OnQueryStructureChanged();
    }

    /// <summary>Replaces any existing filter on <paramref name="clause"/>'s column with <paramref name="clause"/>.</summary>
    public void SetColumnFilter(ArcDataGridFilterClause clause)
    {
        ArgumentNullException.ThrowIfNull(clause);
        CancelEdit();
        for (var i = _filters.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_filters[i].ColumnKey, clause.ColumnKey, StringComparison.Ordinal))
            {
                _filters.RemoveAt(i);
            }
        }
        _filters.Add(clause);
        OnQueryStructureChanged();
    }

    /// <summary>Appends an additional filter clause (allowing multiple clauses on the same or different columns).</summary>
    public void AddFilter(ArcDataGridFilterClause clause)
    {
        ArgumentNullException.ThrowIfNull(clause);
        CancelEdit();
        _filters.Add(clause);
        OnQueryStructureChanged();
    }

    /// <summary>Removes all filter clauses targeting <paramref name="columnKey"/>.</summary>
    public bool RemoveColumnFilter(string columnKey)
    {
        if (string.IsNullOrEmpty(columnKey)) return false;
        var removed = false;
        for (var i = _filters.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_filters[i].ColumnKey, columnKey, StringComparison.Ordinal))
            {
                _filters.RemoveAt(i);
                removed = true;
            }
        }
        if (_quickRowFilterTexts.Remove(columnKey))
        {
            removed = true;
        }
        if (removed)
        {
            OnQueryStructureChanged();
        }
        return removed;
    }

    /// <summary>Clears all active header and quick-row filter conditions.</summary>
    public void ClearAllFilters()
    {
        if (_filters.Count == 0 && _quickRowFilterTexts.Count == 0) return;
        CancelEdit();
        _filters.Clear();
        _quickRowFilterTexts.Clear();
        CloseColumnFilterPopup();
        OnQueryStructureChanged();
    }

    /// <summary>Opens the floating filter popup anchored to <paramref name="columnKey"/>.</summary>
    public void OpenColumnFilterPopup(string columnKey)
    {
        var col = FindRawColumn(columnKey);
        if (col is null || !col.Filterable) return;

        _filterPopupSearch.Value = string.Empty;
        _filterPopupSelectedValues.Clear();
        ArcDataGridFilterClause? existing = null;
        for (var i = 0; i < _filters.Count; i++)
        {
            if (string.Equals(_filters[i].ColumnKey, columnKey, StringComparison.Ordinal))
            {
                existing = _filters[i];
                break;
            }
        }

        if (existing is not null)
        {
            _filterPopupOperator.Value = existing.Operator;
            _filterPopupValue.Value = existing.Value ?? string.Empty;
            if (existing.SelectedValues is { Count: > 0 } sv)
            {
                for (var i = 0; i < sv.Count; i++) _filterPopupSelectedValues.Add(sv[i]);
            }
        }
        else
        {
            _filterPopupOperator.Value = col.IsEffectivelyNumeric ? ArcDataGridFilterOperator.GreaterOrEqual : ArcDataGridFilterOperator.Contains;
            _filterPopupValue.Value = string.Empty;
        }

        _activeFilterAnchorNode = _headerNodesByKey.TryGetValue(columnKey, out var hNode) ? hNode : _gridNode;
        _openFilterColumnKey.Value = columnKey;
    }

    /// <summary>Closes any open column filter popup.</summary>
    public void CloseColumnFilterPopup()
    {
        _filterPopupHost.CloseOverlayProgrammatically();
        _openFilterColumnKey.Value = null;
    }

    /// <summary>Returns the computed bottom summary text for <paramref name="columnKey"/>, or <see cref="string.Empty"/>.</summary>
    public string GetColumnSummaryText(string columnKey)
    {
        if (string.IsNullOrEmpty(columnKey)) return string.Empty;
        if (IsRemoteMode && _remoteSummaryTotals is not null && _remoteSummaryTotals.TryGetValue(columnKey, out var srv))
        {
            return srv ?? string.Empty;
        }

        var aggs = _aggregations;
        if (aggs is null || aggs.Count == 0) return string.Empty;

        var rows = BuildOrderedRows();
        return FormatAggregationsForColumn(rows, columnKey, aggs);
    }

    /// <summary>Requests or refreshes the active page from <see cref="RemoteSource"/> / <see cref="RemoteLoadAsync"/>.</summary>
    public Task RefreshRemoteAsync()
        => TriggerRemoteLoadCoreAsync(_remotePage.Peek());

    /// <summary>Navigates to 1-based server page <paramref name="page"/> in remote mode.</summary>
    public Task<bool> GoToRemotePageAsync(int page)
    {
        if (!IsRemoteMode) return Task.FromResult(false);
        var clamped = Math.Clamp(page, 1, Math.Max(1, RemoteTotalPages));
        return RunGoToRemotePageAsync(clamped);
    }

    /// <summary>Advances to the next remote page when available.</summary>
    public Task<bool> NextRemotePageAsync()
        => RemotePage < RemoteTotalPages ? GoToRemotePageAsync(RemotePage + 1) : Task.FromResult(false);

    /// <summary>Moves to the previous remote page when available.</summary>
    public Task<bool> PreviousRemotePageAsync()
        => RemotePage > 1 ? GoToRemotePageAsync(RemotePage - 1) : Task.FromResult(false);

    /// <summary>Retries the failed remote request for the current page.</summary>
    public Task RetryRemoteLoadAsync()
        => TriggerRemoteLoadCoreAsync(_remotePage.Peek());

    /// <summary>True when row detail is expanded for <paramref name="rowId"/>.</summary>
    public bool IsRowDetailExpanded(string rowId)
        => !string.IsNullOrEmpty(rowId) && _expandedDetailRowIds.Contains(rowId);

    /// <summary>Expands the detail sub-view for <paramref name="rowId"/> (triggering <see cref="LoadRowDetailAsync"/> on first expand).</summary>
    public bool ExpandRowDetail(string rowId)
    {
        if (!HasRowDetails || string.IsNullOrEmpty(rowId)) return false;
        EnsureBaselineSynced();
        if (!_trackedRowById.TryGetValue(rowId, out var row) || row.IsDeleted) return false;

        _expandedDetailRowIds.Add(rowId);
        EnsureRowDetailLoaded(row);
        _revision.Value = _revision.Peek() + 1;
        return true;
    }

    /// <summary>Collapses the detail sub-view for <paramref name="rowId"/>.</summary>
    public bool CollapseRowDetail(string rowId)
    {
        if (string.IsNullOrEmpty(rowId) || !_expandedDetailRowIds.Remove(rowId)) return false;
        _revision.Value = _revision.Peek() + 1;
        return true;
    }

    /// <summary>Toggles the detail sub-view for <paramref name="rowId"/>.</summary>
    public bool ToggleRowDetail(string rowId)
        => IsRowDetailExpanded(rowId) ? !CollapseRowDetail(rowId) : ExpandRowDetail(rowId);

    /// <summary>Retries lazy loading a failed row detail for <paramref name="rowId"/>.</summary>
    public void RetryRowDetail(string rowId)
    {
        if (string.IsNullOrEmpty(rowId)) return;
        EnsureBaselineSynced();
        if (!_trackedRowById.TryGetValue(rowId, out var row) || row.IsDeleted) return;
        if (_lazyDetails.TryGetValue(rowId, out var slot))
        {
            slot.CancelInFlight();
            slot.Error = null;
            slot.Component = null;
        }
        _expandedDetailRowIds.Add(rowId);
        EnsureRowDetailLoaded(row);
        _revision.Value = _revision.Peek() + 1;
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // INTERNAL ENTERPRISE PIPELINE: EFFECTIVE COLUMNS, FILTERS, GROUPING, VIRTUALIZATION
    // ═══════════════════════════════════════════════════════════════════════════

    private ArcDataGridColumn? FindRawColumn(string columnKey)
    {
        var cols = Columns;
        if (cols is null) return null;
        for (var i = 0; i < cols.Count; i++)
        {
            if (string.Equals(cols[i].Key, columnKey, StringComparison.Ordinal))
            {
                return cols[i];
            }
        }
        return null;
    }

    private float ResolveEffectiveColumnWidth(ArcDataGridColumn col)
    {
        if (_columnWidthOverrides.TryGetValue(col.Key, out var ov) && float.IsFinite(ov) && ov >= 36f)
        {
            return ov;
        }
        return float.IsFinite(col.WidthPx) && col.WidthPx >= 40f ? col.WidthPx : 128f;
    }

    private bool ResolveEffectiveColumnVisible(ArcDataGridColumn col)
        => _columnVisibilityOverrides.TryGetValue(col.Key, out var vis) ? vis : col.Visible;

    private ArcDataGridColumnPin ResolveEffectiveColumnPin(ArcDataGridColumn col)
        => _columnPinOverrides.TryGetValue(col.Key, out var pin) ? pin : col.Pin;

    /// <summary>
    /// Returns visible columns ordered into <c>[Left Pinned, Center Scrollable, Right Pinned]</c> zones
    /// together with their raw index in <see cref="Columns"/>.
    /// </summary>
    private List<(ArcDataGridColumn Col, int RawIndex, ArcDataGridColumnPin Pin, float WidthPx)> GetEffectiveVisibleColumns(out bool hasAnyPinnedColumns)
    {
        hasAnyPinnedColumns = false;
        var cols = Columns;
        if (cols is null || cols.Count == 0) return [];

        var left = new List<(ArcDataGridColumn, int, ArcDataGridColumnPin, float)>();
        var center = new List<(ArcDataGridColumn, int, ArcDataGridColumnPin, float)>(cols.Count);
        var right = new List<(ArcDataGridColumn, int, ArcDataGridColumnPin, float)>();

        for (var i = 0; i < cols.Count; i++)
        {
            var c = cols[i];
            if (!ResolveEffectiveColumnVisible(c)) continue;
            var pin = ResolveEffectiveColumnPin(c);
            var w = ResolveEffectiveColumnWidth(c);
            switch (pin)
            {
                case ArcDataGridColumnPin.Left:
                    hasAnyPinnedColumns = true;
                    left.Add((c, i, pin, w));
                    break;
                case ArcDataGridColumnPin.Right:
                    hasAnyPinnedColumns = true;
                    right.Add((c, i, pin, w));
                    break;
                default:
                    center.Add((c, i, ArcDataGridColumnPin.None, w));
                    break;
            }
        }

        if (!hasAnyPinnedColumns)
        {
            return center;
        }

        var combined = new List<(ArcDataGridColumn, int, ArcDataGridColumnPin, float)>(left.Count + center.Count + right.Count);
        combined.AddRange(left);
        combined.AddRange(center);
        combined.AddRange(right);
        return combined;
    }

    private ArcDataGridSortDescriptor[] GetEffectiveSortDescriptors()
    {
        if (_multiSorts.Count > 0)
        {
            return _multiSorts.ToArray();
        }
        var singleKey = _sortColumnKey.Peek();
        var singleDir = _sortDirection.Peek();
        if (!string.IsNullOrEmpty(singleKey) && singleDir != ArcDataGridSortDirection.None)
        {
            return [new ArcDataGridSortDescriptor(singleKey, singleDir)];
        }
        return [];
    }

    private List<string> ResolveEffectiveGroupKeys()
    {
        var cols = Columns;
        if (cols is null || cols.Count == 0) return [];

        var validSet = new HashSet<string>(cols.Count, StringComparer.Ordinal);
        for (var i = 0; i < cols.Count; i++) validSet.Add(cols[i].Key);

        var result = new List<string>(4);
        if (_groupByColumnKeys is { Count: > 0 } multi)
        {
            for (var i = 0; i < multi.Count; i++)
            {
                var k = multi[i];
                if (!string.IsNullOrWhiteSpace(k) && validSet.Contains(k) && !result.Contains(k, StringComparer.Ordinal))
                {
                    result.Add(k);
                }
            }
            return result;
        }

        if (!string.IsNullOrWhiteSpace(GroupByColumnKey) && validSet.Contains(GroupByColumnKey))
        {
            result.Add(GroupByColumnKey);
        }
        return result;
    }

    private bool RowMatchesAllActiveFilters(TrackedRow row)
    {
        if (IsRemoteMode)
        {
            // Server already filtered the remote page; apply only client quick-row text if typed locally without remote reload.
            return true;
        }

        // 1. Quick inline filter row (always AND across typed columns)
        if (_quickRowFilterTexts.Count > 0)
        {
            foreach (var kv in _quickRowFilterTexts)
            {
                if (string.IsNullOrWhiteSpace(kv.Value)) continue;
                var cellText = ResolveCellText(row, kv.Key);
                if (!cellText.Contains(kv.Value.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
        }

        // 2. Structured filter clauses combined by FilterLogic (AND / OR)
        if (_filters.Count == 0) return true;

        var isAnd = _filterLogic == ArcDataGridFilterLogic.And;
        for (var i = 0; i < _filters.Count; i++)
        {
            var clause = _filters[i];
            var col = FindRawColumn(clause.ColumnKey);
            var slot = ResolveCellSlot(row, clause.ColumnKey);
            var matched = EvaluateFilterClause(clause, col, slot);

            if (isAnd && !matched) return false;
            if (!isAnd && matched) return true;
        }

        return isAnd;
    }

    private bool EvaluateFilterClause(ArcDataGridFilterClause clause, ArcDataGridColumn? col, in CellValueSlot slot)
    {
        var text = slot.Text ?? string.Empty;
        var target = clause.Value ?? string.Empty;

        switch (clause.Operator)
        {
            case ArcDataGridFilterOperator.IsEmpty:
                return slot.Typed.IsNull || string.IsNullOrWhiteSpace(text);

            case ArcDataGridFilterOperator.IsNotEmpty:
                return !slot.Typed.IsNull && !string.IsNullOrWhiteSpace(text);

            case ArcDataGridFilterOperator.InValues:
                if (clause.SelectedValues is not { Count: > 0 } selected) return true;
                for (var i = 0; i < selected.Count; i++)
                {
                    if (string.Equals(text, selected[i], StringComparison.OrdinalIgnoreCase)
                        || string.Equals(slot.Typed.ToInvariantString(), selected[i], StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                return false;

            case ArcDataGridFilterOperator.Contains:
                return target.Length == 0 || text.Contains(target, StringComparison.OrdinalIgnoreCase);

            case ArcDataGridFilterOperator.StartsWith:
                return target.Length == 0 || text.StartsWith(target, StringComparison.OrdinalIgnoreCase);

            case ArcDataGridFilterOperator.EndsWith:
                return target.Length == 0 || text.EndsWith(target, StringComparison.OrdinalIgnoreCase);

            case ArcDataGridFilterOperator.Equals:
                if (col is not null && TryCompareFilterTyped(col, slot, target, out var eqCmp))
                {
                    return eqCmp == 0;
                }
                return string.Equals(text.Trim(), target.Trim(), StringComparison.OrdinalIgnoreCase);

            case ArcDataGridFilterOperator.NotEquals:
                if (col is not null && TryCompareFilterTyped(col, slot, target, out var neqCmp))
                {
                    return neqCmp != 0;
                }
                return !string.Equals(text.Trim(), target.Trim(), StringComparison.OrdinalIgnoreCase);

            case ArcDataGridFilterOperator.GreaterThan:
                return col is not null && TryCompareFilterTyped(col, slot, target, out var gt) && gt > 0;

            case ArcDataGridFilterOperator.GreaterOrEqual:
                return col is not null && TryCompareFilterTyped(col, slot, target, out var ge) && ge >= 0;

            case ArcDataGridFilterOperator.LessThan:
                return col is not null && TryCompareFilterTyped(col, slot, target, out var lt) && lt < 0;

            case ArcDataGridFilterOperator.LessOrEqual:
                return col is not null && TryCompareFilterTyped(col, slot, target, out var le) && le <= 0;

            case ArcDataGridFilterOperator.Between:
                if (col is null) return false;
                var lowOk = string.IsNullOrWhiteSpace(target) || (TryCompareFilterTyped(col, slot, target, out var lo) && lo >= 0);
                var highOk = string.IsNullOrWhiteSpace(clause.SecondValue) || (TryCompareFilterTyped(col, slot, clause.SecondValue!, out var hi) && hi <= 0);
                return lowOk && highOk;

            default:
                return true;
        }
    }

    private bool TryCompareFilterTyped(ArcDataGridColumn col, in CellValueSlot slot, string rawTarget, out int cmp)
    {
        if (col.IsEffectivelyNumeric)
        {
            decimal leftDec;
            if (!slot.Typed.TryGetDecimal(out leftDec)
                && !decimal.TryParse(slot.Text, NumberStyles.Number, Culture, out leftDec)
                && !decimal.TryParse(slot.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out leftDec))
            {
                cmp = 0;
                return false;
            }
            if (decimal.TryParse(rawTarget.Trim(), NumberStyles.Number, Culture, out var rightDec)
                || decimal.TryParse(rawTarget.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out rightDec))
            {
                cmp = leftDec.CompareTo(rightDec);
                return true;
            }
        }
        else if (ArcDataGridValueParser.TryParseDisplayOrInput(col, rawTarget, Culture, out var parsedTarget, out var parsedText, out _))
        {
            cmp = ArcDataGridValueParser.CompareValues(col, slot.Typed, slot.Text, parsedTarget, parsedText);
            return true;
        }

        cmp = 0;
        return false;
    }

    private string FormatAggregationsForRows(IReadOnlyList<TrackedRow> rows, IReadOnlyList<ArcDataGridAggregation>? aggs)
    {
        if (aggs is null || aggs.Count == 0 || rows.Count == 0) return string.Empty;
        var sb = new StringBuilder(64);

        for (var a = 0; a < aggs.Count; a++)
        {
            var agg = aggs[a];
            var col = FindRawColumn(agg.ColumnKey);
            var title = agg.Label ?? col?.Title ?? agg.ColumnKey;
            var typedList = new ArcDataGridCellValue[rows.Count];
            var textList = new string[rows.Count];
            for (var r = 0; r < rows.Count; r++)
            {
                var slot = ResolveCellSlot(rows[r], agg.ColumnKey);
                typedList[r] = slot.Typed;
                textList[r] = slot.Text;
            }

            var val = (agg with { Label = null }).EvaluateFormatted(typedList, textList, Culture);
            if (sb.Length > 0) sb.Append(" · ");
            sb.Append(title).Append(' ').Append(agg.Kind).Append(": ").Append(val);
        }

        return sb.ToString();
    }

    private string FormatAggregationsForColumn(IReadOnlyList<TrackedRow> rows, string columnKey, IReadOnlyList<ArcDataGridAggregation> aggs)
    {
        StringBuilder? sb = null;
        for (var a = 0; a < aggs.Count; a++)
        {
            var agg = aggs[a];
            if (!string.Equals(agg.ColumnKey, columnKey, StringComparison.Ordinal)) continue;

            var typedList = new ArcDataGridCellValue[rows.Count];
            var textList = new string[rows.Count];
            for (var r = 0; r < rows.Count; r++)
            {
                var slot = ResolveCellSlot(rows[r], columnKey);
                typedList[r] = slot.Typed;
                textList[r] = slot.Text;
            }

            var defaultLabel = agg.Label ?? agg.Kind.ToString();
            var text = (agg with { Label = defaultLabel }).EvaluateFormatted(typedList, textList, Culture);
            sb ??= new StringBuilder(32);
            if (sb.Length > 0) sb.Append(" | ");
            sb.Append(text);
        }

        return sb?.ToString() ?? string.Empty;
    }

    internal ArcDataGridVisualRow[] FrozenTopRows
    {
        get
        {
            var rev = _revision.Value;
            if (_pinnedTopRowIds.Count == 0) return [];

            var ordered = BuildOrderedRows();
            if (ordered.Count == 0) return [];

            var visCols = GetEffectiveVisibleColumns(out _);
            var selR = _selectedRow.Value;
            var selC = _selectedCol.Value;
            var endR = _selectionEndRow.Value;
            var endC = _selectionEndCol.Value;
            var hasRange = selR >= 0 && selC >= 0 && endR >= 0 && endC >= 0;
            var minR = hasRange ? Math.Min(selR, endR) : -1;
            var maxR = hasRange ? Math.Max(selR, endR) : -1;
            var minC = hasRange ? Math.Min(selC, endC) : -1;
            var maxC = hasRange ? Math.Max(selC, endC) : -1;
            var editR = _editingRow.Value;
            var editC = _editingCol.Value;

            var result = new List<ArcDataGridVisualRow>(_pinnedTopRowIds.Count);
            for (var r = 0; r < ordered.Count; r++)
            {
                if (_pinnedTopRowIds.Contains(ordered[r].Id))
                {
                    result.Add(BuildDataVisualRow(ordered[r], r, visCols, selR, selC, hasRange, minR, maxR, minC, maxC, editR, editC, rev, isPinnedTop: true));
                }
            }
            return result.ToArray();
        }
    }

    internal ArcDataGridVisualRow[] VirtualizedBodyRows
    {
        get
        {
            var rev = _revision.Value;
            if (rev != _lastTemplateCacheRevision)
            {
                _cellTemplateCache.Clear();
                _lastTemplateCacheRevision = rev;
            }

            var flat = BuildFlatVirtualDescriptors(out var prefixY, out var totalHeight);
            _lastTotalFlatCount = flat.Count;
            if (flat.Count == 0)
            {
                _lastMountedVirtualCount = 0;
                _topVirtualSpacerPx = 0f;
                _bottomVirtualSpacerPx = 0f;
                return [];
            }

            var visCols = GetEffectiveVisibleColumns(out _);
            var selR = _selectedRow.Value;
            var selC = _selectedCol.Value;
            var endR = _selectionEndRow.Value;
            var endC = _selectionEndCol.Value;
            var hasRange = selR >= 0 && selC >= 0 && endR >= 0 && endC >= 0;
            var minR = hasRange ? Math.Min(selR, endR) : -1;
            var maxR = hasRange ? Math.Max(selR, endR) : -1;
            var minC = hasRange ? Math.Min(selC, endC) : -1;
            var maxC = hasRange ? Math.Max(selC, endC) : -1;
            var editR = _editingRow.Value;
            var editC = _editingCol.Value;

            int startIdx;
            int endIdx;

            if (!VirtualizeRows)
            {
                startIdx = 0;
                endIdx = flat.Count - 1;
            }
            else
            {
                var scrollTop = Math.Clamp(_scrollY.Value, 0f, MathF.Max(0f, totalHeight - _viewportHeightPx));
                var scrollBottom = scrollTop + _viewportHeightPx;

                startIdx = FindFlatIndexAtOffset(prefixY, flat.Count, scrollTop);
                endIdx = FindFlatIndexAtOffset(prefixY, flat.Count, scrollBottom);

                startIdx = Math.Max(0, startIdx - _overscanRows);
                endIdx = Math.Min(flat.Count - 1, endIdx + _overscanRows);

                // Keep actively edited row inside the materialized slice so its inline <input> never unmounts mid-typing.
                if (editR >= 0)
                {
                    for (var i = 0; i < flat.Count; i++)
                    {
                        if (!flat[i].IsGroupHeader && flat[i].DataRowIndex == editR)
                        {
                            if (i < startIdx) startIdx = i;
                            if (i > endIdx) endIdx = i;
                            break;
                        }
                    }
                }
            }

            _topVirtualSpacerPx = prefixY[startIdx];
            _bottomVirtualSpacerPx = MathF.Max(0f, totalHeight - prefixY[endIdx + 1]);

            var sliceLen = endIdx - startIdx + 1;
            _lastMountedVirtualCount = sliceLen;
            var materialized = new ArcDataGridVisualRow[sliceLen];

            for (var i = 0; i < sliceLen; i++)
            {
                var desc = flat[startIdx + i];
                if (desc.IsGroupHeader)
                {
                    materialized[i] = new ArcDataGridVisualRow(
                        Key: $"grp::{desc.GroupKey}",
                        RowId: string.Empty,
                        IsGroupHeader: true,
                        GroupKey: desc.GroupKey,
                        GroupTitle: desc.GroupTitle,
                        GroupSummaryText: desc.GroupSummary,
                        GroupDepth: desc.GroupDepth,
                        GroupCount: desc.GroupCount,
                        IsCollapsed: desc.IsCollapsed,
                        DataRowIndex: -1,
                        RowNumberText: string.Empty,
                        IsRowSelected: false,
                        IsPinnedTop: false,
                        CanExpandDetail: false,
                        IsDetailExpanded: false,
                        IsDetailLoading: false,
                        DetailErrorText: null,
                        DetailComponent: null,
                        RowState: ArcDataGridRowState.Unchanged,
                        Cells: []);
                }
                else
                {
                    materialized[i] = BuildDataVisualRow(
                        desc.Row!,
                        desc.DataRowIndex,
                        visCols,
                        selR,
                        selC,
                        hasRange,
                        minR,
                        maxR,
                        minC,
                        maxC,
                        editR,
                        editC,
                        rev,
                        isPinnedTop: false);
                }
            }

            return materialized;
        }
    }

    internal float TopVirtualSpacerHeight => _topVirtualSpacerPx;
    internal float BottomVirtualSpacerHeight => _bottomVirtualSpacerPx;
    private CssLength ViewportHeightCss => CssLength.Px(_viewportHeightPx);
    private CssLength TopVirtualSpacerCss => CssLength.Px(_topVirtualSpacerPx);
    private CssLength BottomVirtualSpacerCss => CssLength.Px(_bottomVirtualSpacerPx);
    internal string? OpenFilterColumnKey => _openFilterColumnKey.Value;

    internal readonly record struct FilterChipView(string ColumnKey, string Label);

    internal FilterChipView[] ActiveFilterChips
    {
        get
        {
            _ = _revision.Value;
            if (_filters.Count == 0 && _quickRowFilterTexts.Count == 0) return [];
            var chips = new List<FilterChipView>(_filters.Count + _quickRowFilterTexts.Count);

            for (var i = 0; i < _filters.Count; i++)
            {
                var f = _filters[i];
                var title = FindRawColumn(f.ColumnKey)?.Title ?? f.ColumnKey;
                var desc = f.Operator switch
                {
                    ArcDataGridFilterOperator.InValues when f.SelectedValues is { Count: > 0 } sv => $"{title} in [{string.Join(", ", sv)}]",
                    ArcDataGridFilterOperator.IsEmpty => $"{title} is empty",
                    ArcDataGridFilterOperator.IsNotEmpty => $"{title} not empty",
                    ArcDataGridFilterOperator.Between => $"{title}: {f.Value}..{f.SecondValue}",
                    _ => $"{title} {f.Operator} '{f.Value}'"
                };
                chips.Add(new FilterChipView(f.ColumnKey, desc));
            }

            foreach (var kv in _quickRowFilterTexts)
            {
                if (string.IsNullOrWhiteSpace(kv.Value)) continue;
                var title = FindRawColumn(kv.Key)?.Title ?? kv.Key;
                chips.Add(new FilterChipView(kv.Key, $"{title} ~ '{kv.Value}'"));
            }

            return chips.ToArray();
        }
    }

    private string FilterPopupSearchText
    {
        get => _filterPopupSearch.Value;
        set => _filterPopupSearch.Value = value ?? string.Empty;
    }

    private string FilterPopupConditionValue
    {
        get => _filterPopupValue.Value;
        set => _filterPopupValue.Value = value ?? string.Empty;
    }

    private string RemotePaginationSummaryText
        => string.Format(CultureInfo.InvariantCulture, "Page {0} / {1} ({2} total)", RemotePage, RemoteTotalPages, RemoteTotalCount);

    /// <summary>Toggles or appends <paramref name="columnKey"/> inside the multi-column sort list.</summary>
    public void ToggleMultiSort(string columnKey)
    {
        var col = FindRawColumn(columnKey);
        if (col is null || !col.Sortable) return;

        CancelEdit();
        if (_multiSorts.Count == 0 && !string.IsNullOrEmpty(_sortColumnKey.Peek()) && _sortDirection.Peek() != ArcDataGridSortDirection.None)
        {
            _multiSorts.Add(new ArcDataGridSortDescriptor(_sortColumnKey.Peek()!, _sortDirection.Peek()));
        }

        var existingIdx = -1;
        for (var i = 0; i < _multiSorts.Count; i++)
        {
            if (string.Equals(_multiSorts[i].ColumnKey, columnKey, StringComparison.Ordinal))
            {
                existingIdx = i;
                break;
            }
        }

        if (existingIdx < 0)
        {
            _multiSorts.Add(new ArcDataGridSortDescriptor(columnKey, ArcDataGridSortDirection.Ascending));
        }
        else
        {
            var cur = _multiSorts[existingIdx].Direction;
            if (cur == ArcDataGridSortDirection.Ascending)
            {
                _multiSorts[existingIdx] = new ArcDataGridSortDescriptor(columnKey, ArcDataGridSortDirection.Descending);
            }
            else
            {
                _multiSorts.RemoveAt(existingIdx);
            }
        }

        ReactiveScheduler.Current.Batch(() =>
        {
            if (_multiSorts.Count > 0)
            {
                _sortColumnKey.Value = _multiSorts[0].ColumnKey;
                _sortDirection.Value = _multiSorts[0].Direction;
            }
            else
            {
                _sortColumnKey.Value = null;
                _sortDirection.Value = ArcDataGridSortDirection.None;
            }
        });

        OnQueryStructureChanged();
    }

    private void HandleHeaderSortClick(RoutedEvent evt, string columnKey)
    {
        if ((evt.Modifiers & KeyModifiers.Shift) != 0)
        {
            ToggleMultiSort(columnKey);
        }
        else
        {
            SortBy(columnKey);
        }
    }

    private void OnBodyScrollChanged(float scrollX, float scrollY)
    {
        var nx = float.IsFinite(scrollX) && scrollX > 0f ? scrollX : 0f;
        var ny = float.IsFinite(scrollY) && scrollY > 0f ? scrollY : 0f;
        var dx = MathF.Abs(_scrollX.Peek() - nx) > 0.5f;
        var dy = MathF.Abs(_scrollY.Peek() - ny) > 0.5f;
        if (!dx && !dy) return;

        ReactiveScheduler.Current.Batch(() =>
        {
            if (dx) _scrollX.Value = nx;
            if (dy) _scrollY.Value = ny;
        });
    }

    private void ApplyFilterPopupStyles(NodeArena arena, NodeId popup)
    {
        var theme = CurrentTheme;
        var globalToken = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
        var token = ArcDataGridToken.FromGlobal(in globalToken);
        ApplyExtendedLayoutTree(arena, popup, in token);
        StyleResolver.ResolveTree(arena, popup);
    }

    private void HandleRemotePrevClick() => _ = PreviousRemotePageAsync();
    private void HandleRemoteNextClick() => _ = NextRemotePageAsync();
    private void HandleRemoteRetryClick() => _ = RetryRemoteLoadAsync();
    private void HandleClearAllFiltersClick() => ClearAllFilters();
    private void HandleApplyFilterPopupClick() => ApplyFilterPopup();
    private void HandleClearFilterPopupClick() => ClearActivePopupColumnFilter();

    internal ArcDataGridSummaryCellView[] FooterSummaryCells
    {
        get
        {
            _ = _revision.Value;
            var hasAggs = (_aggregations is { Count: > 0 }) || (IsRemoteMode && _remoteSummaryTotals is { Count: > 0 });
            if (!hasAggs) return [];

            var visCols = GetEffectiveVisibleColumns(out _);
            if (visCols.Count == 0) return [];

            var rows = BuildOrderedRows();
            var cells = new ArcDataGridSummaryCellView[visCols.Count];
            for (var i = 0; i < visCols.Count; i++)
            {
                var (col, _, pin, width) = visCols[i];
                string summary;
                if (IsRemoteMode && _remoteSummaryTotals is not null && _remoteSummaryTotals.TryGetValue(col.Key, out var srv))
                {
                    summary = srv ?? string.Empty;
                }
                else if (_aggregations is { Count: > 0 } aggs)
                {
                    summary = FormatAggregationsForColumn(rows, col.Key, aggs);
                }
                else
                {
                    summary = string.Empty;
                }

                var alignRight = col.Align == ArcDataGridColumnAlign.Right || (col.IsEffectivelyNumeric && col.Align == ArcDataGridColumnAlign.Left);
                var alignCenter = col.Align == ArcDataGridColumnAlign.Center;

                cells[i] = new ArcDataGridSummaryCellView(
                    Key: $"sum::{col.Key}",
                    Text: summary,
                    WidthPx: width,
                    Pin: pin,
                    AlignRight: alignRight,
                    AlignCenter: alignCenter);
            }
            return cells;
        }
    }

    private List<FlatVirtualDescriptor> BuildFlatVirtualDescriptors(out float[] prefixY, out float totalHeight)
    {
        var ordered = BuildOrderedRows();
        if (ordered.Count == 0)
        {
            prefixY = [0f];
            totalHeight = 0f;
            return [];
        }

        var rowH = Compact ? 32f : 42f;
        var grpH = Compact ? 28f : 34f;
        var hasDetails = HasRowDetails;
        var groupKeys = ResolveEffectiveGroupKeys();
        var list = new List<FlatVirtualDescriptor>(ordered.Count + 16);

        if (groupKeys.Count > 0)
        {
            AppendGroupedDescriptorsRecursive(ordered, groupKeys, depth: 0, parentPath: string.Empty, rowH, grpH, hasDetails, list);
        }
        else
        {
            for (var r = 0; r < ordered.Count; r++)
            {
                var row = ordered[r];
                if (_pinnedTopRowIds.Contains(row.Id)) continue;
                var h = rowH + (hasDetails && _expandedDetailRowIds.Contains(row.Id) ? RowDetailHeightPx : 0f);
                list.Add(new FlatVirtualDescriptor(false, string.Empty, string.Empty, string.Empty, 0, 0, false, row, r, h));
            }
        }

        prefixY = new float[list.Count + 1];
        var acc = 0f;
        for (var i = 0; i < list.Count; i++)
        {
            prefixY[i] = acc;
            acc += list[i].HeightPx;
        }
        prefixY[list.Count] = acc;
        totalHeight = acc;
        return list;
    }

    private void AppendGroupedDescriptorsRecursive(
        List<TrackedRow> orderedAll,
        List<string> groupKeys,
        int depth,
        string parentPath,
        float rowH,
        float grpH,
        bool hasDetails,
        List<FlatVirtualDescriptor> output,
        List<int>? subsetIndices = null)
    {
        var colKey = groupKeys[depth];
        var colTitle = FindRawColumn(colKey)?.Title ?? colKey;
        var groupOrder = new List<string>(8);
        var buckets = new Dictionary<string, List<int>>(StringComparer.Ordinal);

        var count = subsetIndices?.Count ?? orderedAll.Count;
        for (var i = 0; i < count; i++)
        {
            var rIdx = subsetIndices is not null ? subsetIndices[i] : i;
            var row = orderedAll[rIdx];
            if (_pinnedTopRowIds.Contains(row.Id)) continue;

            var label = NormalizeGroupLabel(ResolveCellText(row, colKey));
            if (!buckets.TryGetValue(label, out var bucket))
            {
                bucket = [with(4)];
                buckets[label] = bucket;
                groupOrder.Add(label);
            }
            bucket.Add(rIdx);
        }

        for (var g = 0; g < groupOrder.Count; g++)
        {
            var label = groupOrder[g];
            var indices = buckets[label];
            var compositeKey = depth == 0 && groupKeys.Count == 1
                ? label
                : (string.IsNullOrEmpty(parentPath) ? $"{colKey}={label}" : $"{parentPath}/{colKey}={label}");

            var isCollapsed = _collapsedGroups.Contains(compositeKey);
            var bucketRows = new TrackedRow[indices.Count];
            for (var b = 0; b < indices.Count; b++) bucketRows[b] = orderedAll[indices[b]];
            var summary = FormatAggregationsForRows(bucketRows, _aggregations);
            var displayTitle = groupKeys.Count > 1 ? $"{colTitle}: {label}" : label;

            output.Add(new FlatVirtualDescriptor(
                IsGroupHeader: true,
                GroupKey: compositeKey,
                GroupTitle: displayTitle,
                GroupSummary: summary,
                GroupDepth: depth,
                GroupCount: indices.Count,
                IsCollapsed: isCollapsed,
                Row: null,
                DataRowIndex: -1,
                HeightPx: grpH));

            if (isCollapsed) continue;

            if (depth + 1 < groupKeys.Count)
            {
                AppendGroupedDescriptorsRecursive(orderedAll, groupKeys, depth + 1, compositeKey, rowH, grpH, hasDetails, output, indices);
            }
            else
            {
                for (var b = 0; b < indices.Count; b++)
                {
                    var rIdx = indices[b];
                    var row = orderedAll[rIdx];
                    var h = rowH + (hasDetails && _expandedDetailRowIds.Contains(row.Id) ? RowDetailHeightPx : 0f);
                    output.Add(new FlatVirtualDescriptor(false, string.Empty, string.Empty, string.Empty, depth + 1, 0, false, row, rIdx, h));
                }
            }
        }
    }

    private static int FindFlatIndexAtOffset(float[] prefixY, int count, float targetY)
    {
        if (count <= 1 || targetY <= 0f) return 0;
        var lo = 0;
        var hi = count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >> 1;
            if (prefixY[mid + 1] <= targetY)
            {
                lo = mid + 1;
            }
            else if (prefixY[mid] > targetY)
            {
                hi = mid - 1;
            }
            else
            {
                return mid;
            }
        }
        return Math.Clamp(lo, 0, count - 1);
    }

    private void OnQueryStructureChanged()
    {
        if (IsRemoteMode)
        {
            _remotePage.Value = 1;
            _ = TriggerRemoteLoadCoreAsync(1);
        }
        else
        {
            _revision.Value = _revision.Peek() + 1;
        }
    }

    private async Task<bool> RunGoToRemotePageAsync(int page)
    {
        _remotePage.Value = page;
        await TriggerRemoteLoadCoreAsync(page).ConfigureAwait(false);
        return _remoteError.Peek() is null;
    }

    private async Task TriggerRemoteLoadCoreAsync(int page)
    {
        if (!IsRemoteMode) return;

        CancelRemoteLoad(incrementVersion: true);
        var cts = new CancellationTokenSource();
        _remoteLoadCts = cts;
        var version = _remoteRequestVersion;

        _remotePage.Value = Math.Max(1, page);
        _isRemoteLoading.Value = true;
        _remoteError.Value = null;
        _revision.Value = _revision.Peek() + 1;

        var query = new ArcDataGridRemoteQuery(
            Page: _remotePage.Peek(),
            PageSize: _remotePageSize,
            Sorts: GetEffectiveSortDescriptors(),
            Filters: _filters.ToArray(),
            FilterLogic: _filterLogic,
            GroupByColumnKeys: ResolveEffectiveGroupKeys().ToArray(),
            Aggregations: _aggregations?.ToArray() ?? []);

        ArcDataGridRemoteResult? response = null;
        string? err = null;
        var canceled = false;

        try
        {
            if (RemoteSource is not null)
            {
                response = await RemoteSource.LoadPageAsync(query, cts.Token).ConfigureAwait(false);
            }
            else if (RemoteLoadAsync is not null)
            {
                response = await RemoteLoadAsync(query, cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }
        catch (Exception ex)
        {
            err = string.IsNullOrWhiteSpace(ex.Message) ? "Remote data request failed." : ex.Message;
        }

        MarshalEnterpriseToUi(() =>
        {
            if (version != _remoteRequestVersion)
            {
                return;
            }

            if (ReferenceEquals(_remoteLoadCts, cts))
            {
                _remoteLoadCts = null;
                cts.Dispose();
            }

            if (canceled)
            {
                _isRemoteLoading.Value = false;
                _revision.Value = _revision.Peek() + 1;
                return;
            }

            if (err is not null)
            {
                _isRemoteLoading.Value = false;
                _remoteError.Value = err;
                _revision.Value = _revision.Peek() + 1;
                return;
            }

            var pageRows = response?.Rows ?? [];
            ResetBaselineFromSource(pageRows);
            _syncedRowsSource = pageRows;
            Rows = pageRows;
            _remoteSummaryTotals = response?.ServerSummaryTotals;
            _remoteTotalCount.Value = Math.Max(pageRows.Count, response?.TotalCount ?? pageRows.Count);
            _isRemoteLoading.Value = false;
            _remoteError.Value = null;
            _scrollY.Value = 0f;
            _revision.Value = _revision.Peek() + 1;
        });
    }

    private void CancelRemoteLoad(bool incrementVersion)
    {
        if (incrementVersion)
        {
            _remoteRequestVersion++;
        }
        if (_remoteLoadCts is not null)
        {
            try
            {
                _remoteLoadCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            _remoteLoadCts.Dispose();
            _remoteLoadCts = null;
        }
        _isRemoteLoading.Value = false;
    }

    private void EnsureRowDetailLoaded(TrackedRow row)
    {
        var ordered = BuildOrderedRows();
        var rIdx = Math.Max(0, ordered.IndexOf(row));
        var snap = ExportRowSnapshot(row);
        var ctx = new ArcDataGridRowDetailContext(row.Id, rIdx, snap);

        if (RowDetailTemplate is not null)
        {
            if (!_lazyDetails.TryGetValue(row.Id, out var syncSlot))
            {
                syncSlot = new LazyRowDetailSlot();
                _lazyDetails[row.Id] = syncSlot;
            }
            syncSlot.Component ??= RowDetailTemplate(ctx);
            return;
        }

        if (LoadRowDetailAsync is not { } asyncLoader) return;

        if (!_lazyDetails.TryGetValue(row.Id, out var slot))
        {
            slot = new LazyRowDetailSlot();
            _lazyDetails[row.Id] = slot;
        }

        if (slot.Component is not null || slot.IsLoading || slot.Error is not null)
        {
            return;
        }

        slot.CancelInFlight();
        var cts = new CancellationTokenSource();
        slot.Cts = cts;
        slot.IsLoading = true;
        slot.Error = null;
        var gen = ++slot.Generation;

        _ = RunLazyRowDetailAsync(row.Id, slot, gen, ctx, asyncLoader, cts.Token);
    }

    private async Task RunLazyRowDetailAsync(
        string rowId,
        LazyRowDetailSlot slot,
        int generation,
        ArcDataGridRowDetailContext ctx,
        Func<ArcDataGridRowDetailContext, CancellationToken, Task<WowComponent>> loader,
        CancellationToken ct)
    {
        WowComponent? comp = null;
        string? err = null;
        var canceled = false;

        try
        {
            comp = await loader(ctx, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }
        catch (Exception ex)
        {
            err = string.IsNullOrWhiteSpace(ex.Message) ? "Failed to load detail." : ex.Message;
        }

        MarshalEnterpriseToUi(() =>
        {
            if (!_lazyDetails.TryGetValue(rowId, out var active) || !ReferenceEquals(active, slot) || slot.Generation != generation)
            {
                return;
            }

            slot.IsLoading = false;
            slot.Cts?.Dispose();
            slot.Cts = null;

            if (canceled)
            {
                _revision.Value = _revision.Peek() + 1;
                return;
            }

            slot.Error = err;
            slot.Component = err is null ? comp : null;
            _revision.Value = _revision.Peek() + 1;
        });
    }

    private void ClearAllLazyDetails()
    {
        foreach (var kv in _lazyDetails)
        {
            kv.Value.Dispose();
        }
        _lazyDetails.Clear();
        _expandedDetailRowIds.Clear();
    }

    private void MarshalEnterpriseToUi(Action callback)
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

    // ═══════════════════════════════════════════════════════════════════════════
    // COLUMN RESIZE POINTER HANDLERS & FILTER POPUP UI HELPERS
    // ═══════════════════════════════════════════════════════════════════════════

    private void HandleColResizePointerDown(RoutedEvent evt, string columnKey)
    {
        var col = FindRawColumn(columnKey);
        if (col is null || !col.Resizable) return;

        evt.PreventDefault();
        evt.StopPropagation();
        _resizingColumnKey = columnKey;
        _resizeStartPointerX = evt.PointerX;
        _resizeStartWidth = ResolveEffectiveColumnWidth(col);

        if (MountedArena is { } arena && !evt.Target.IsNone && arena.IsAlive(evt.Target))
        {
            arena.SetPointerCapture(evt.Target, evt.PointerId);
        }
    }

    private void HandleColResizePointerMove(RoutedEvent evt)
    {
        if (_resizingColumnKey is null) return;
        evt.PreventDefault();
        evt.StopPropagation();
        var delta = evt.PointerX - _resizeStartPointerX;
        _ = ResizeColumn(_resizingColumnKey, _resizeStartWidth + delta);
    }

    private void HandleColResizePointerUp(RoutedEvent evt)
    {
        if (_resizingColumnKey is null) return;
        evt.PreventDefault();
        evt.StopPropagation();
        if (MountedArena is { } arena && !evt.Target.IsNone && arena.IsAlive(evt.Target))
        {
            arena.ReleasePointerCapture(evt.Target, evt.PointerId);
        }
        _resizingColumnKey = null;
    }

    private void HandleHeaderFilterButtonClick(RoutedEvent evt, string columnKey)
    {
        evt.StopPropagation();
        if (string.Equals(_openFilterColumnKey.Peek(), columnKey, StringComparison.Ordinal))
        {
            CloseColumnFilterPopup();
        }
        else
        {
            OpenColumnFilterPopup(columnKey);
        }
    }

    internal string[] DistinctFilterPopupValues
    {
        get
        {
            _ = _revision.Value;
            var colKey = _openFilterColumnKey.Value;
            if (string.IsNullOrEmpty(colKey)) return [];

            EnsureBaselineSynced();
            var search = _filterPopupSearch.Value.Trim();
            var set = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < _trackedRows.Count; i++)
            {
                if (_trackedRows[i].IsDeleted) continue;
                var val = ResolveCellText(_trackedRows[i], colKey);
                if (val.Length == 0) continue;
                if (search.Length == 0 || val.Contains(search, StringComparison.OrdinalIgnoreCase))
                {
                    set.Add(val);
                    if (set.Count >= 40) break;
                }
            }

            var arr = set.ToArray();
            Array.Sort(arr, StringComparer.OrdinalIgnoreCase);
            return arr;
        }
    }

    private bool IsPopupValueChecked(string val) => _filterPopupSelectedValues.Contains(val);

    private void ToggleFilterPopupValue(string val)
    {
        if (!_filterPopupSelectedValues.Remove(val))
        {
            _filterPopupSelectedValues.Add(val);
        }
        _revision.Value = _revision.Peek() + 1;
    }

    private void ApplyFilterPopup()
    {
        var colKey = _openFilterColumnKey.Peek();
        if (string.IsNullOrEmpty(colKey)) return;

        if (_filterPopupSelectedValues.Count > 0)
        {
            SetColumnFilter(new ArcDataGridFilterClause(colKey, ArcDataGridFilterOperator.InValues, SelectedValues: _filterPopupSelectedValues.ToArray()));
        }
        else if (!string.IsNullOrWhiteSpace(_filterPopupValue.Peek()))
        {
            SetColumnFilter(new ArcDataGridFilterClause(colKey, _filterPopupOperator.Peek(), Value: _filterPopupValue.Peek().Trim()));
        }
        else
        {
            _ = RemoveColumnFilter(colKey);
        }

        CloseColumnFilterPopup();
    }

    private void ClearActivePopupColumnFilter()
    {
        var colKey = _openFilterColumnKey.Peek();
        if (!string.IsNullOrEmpty(colKey))
        {
            _ = RemoveColumnFilter(colKey);
        }
        CloseColumnFilterPopup();
    }

    private string GetQuickFilterValue(string columnKey)
        => _quickRowFilterTexts.TryGetValue(columnKey, out var v) ? v : string.Empty;

    private void SetQuickFilterValue(string columnKey, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            if (!_quickRowFilterTexts.Remove(columnKey)) return;
        }
        else
        {
            _quickRowFilterTexts[columnKey] = text;
        }
        OnQueryStructureChanged();
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // MULTI-FORMAT EXPORT & PRINT PAGINATION (XLSX, PDF, HTML, CSV, PRINT PAYLOAD)
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Extracts a typed <see cref="TabularExportSheet"/> from this grid according to <paramref name="scope"/>
    /// (<see cref="ExportRowScope.All"/>, <see cref="ExportRowScope.Filtered"/>, or <see cref="ExportRowScope.Selected"/>)
    /// and <paramref name="visibleColumnsOnly"/>, preserving numeric/boolean types and active summary aggregations.
    /// </summary>
    public TabularExportSheet BuildExportSheet(
        ExportRowScope scope = ExportRowScope.Filtered,
        bool visibleColumnsOnly = true,
        string sheetName = "Data",
        string? title = null)
    {
        EnsureBaselineSynced();
        var rawCols = Columns;
        if (rawCols is null || rawCols.Count == 0)
        {
            return new TabularExportSheet(sheetName, [], [], title);
        }

        var selectedColumns = new List<ArcDataGridColumn>(rawCols.Count);
        if (visibleColumnsOnly)
        {
            var vis = GetEffectiveVisibleColumns(out _);
            for (var i = 0; i < vis.Count; i++) selectedColumns.Add(vis[i].Col);
        }
        else
        {
            for (var i = 0; i < rawCols.Count; i++) selectedColumns.Add(rawCols[i]);
        }

        var exportCols = new TabularExportColumn[selectedColumns.Count];
        for (var i = 0; i < selectedColumns.Count; i++)
        {
            var c = selectedColumns[i];
            var align = c.Align switch
            {
                ArcDataGridColumnAlign.Center => PrintableTextAlign.Center,
                ArcDataGridColumnAlign.Right => PrintableTextAlign.Right,
                _ => c.IsEffectivelyNumeric ? PrintableTextAlign.Right : PrintableTextAlign.Left
            };
            exportCols[i] = new TabularExportColumn(
                c.Key,
                c.Title,
                ResolveEffectiveColumnWidth(c),
                align,
                c.IsEffectivelyNumeric);
        }

        List<TrackedRow> sourceRows;
        switch (scope)
        {
            case ExportRowScope.All:
                sourceRows = new List<TrackedRow>(_trackedRows.Count);
                for (var i = 0; i < _trackedRows.Count; i++)
                {
                    if (!_trackedRows[i].IsDeleted) sourceRows.Add(_trackedRows[i]);
                }
                break;

            case ExportRowScope.Selected:
            {
                var ordered = BuildOrderedRows();
                var rStart = _selectedRow.Peek();
                var rEnd = _selectionEndRow.Peek();
                sourceRows = [];
                if (rStart >= 0 && ordered.Count > 0)
                {
                    var lo = Math.Clamp(Math.Min(rStart, rEnd < 0 ? rStart : rEnd), 0, ordered.Count - 1);
                    var hi = Math.Clamp(Math.Max(rStart, rEnd < 0 ? rStart : rEnd), lo, ordered.Count - 1);
                    for (var r = lo; r <= hi; r++)
                    {
                        sourceRows.Add(ordered[r]);
                    }
                }
                break;
            }

            default:
                sourceRows = BuildOrderedRows();
                break;
        }

        var exportRows = new List<IReadOnlyList<TabularExportCell>>(sourceRows.Count);
        for (var r = 0; r < sourceRows.Count; r++)
        {
            var row = sourceRows[r];
            var rowCells = new TabularExportCell[selectedColumns.Count];
            for (var c = 0; c < selectedColumns.Count; c++)
            {
                var col = selectedColumns[c];
                var slot = ResolveCellSlot(row, col.Key);
                var text = ResolveCellText(row, col.Key);
                if (slot.Typed.TryGetDecimal(out var dec))
                {
                    rowCells[c] = TabularExportCell.Number((double)dec, text);
                }
                else if (slot.Typed.TryGetBoolean(out var bv))
                {
                    rowCells[c] = TabularExportCell.Boolean(bv, text);
                }
                else if (col.IsEffectivelyNumeric && double.TryParse(text, NumberStyles.Any, Culture, out var parsedNum))
                {
                    rowCells[c] = TabularExportCell.Number(parsedNum, text);
                }
                else
                {
                    rowCells[c] = TabularExportCell.Text(text);
                }
            }
            exportRows.Add(rowCells);
        }

        TabularExportCell[]? summaryRow = null;
        if (_aggregations is { Count: > 0 } aggs)
        {
            summaryRow = new TabularExportCell[selectedColumns.Count];
            for (var c = 0; c < selectedColumns.Count; c++)
            {
                var summaryText = FormatAggregationsForColumn(sourceRows, selectedColumns[c].Key, aggs);
                summaryRow[c] = TabularExportCell.Text(summaryText);
            }
        }

        return new TabularExportSheet(sheetName, exportCols, exportRows, title, summaryRow);
    }

    /// <summary>Exports this grid as an ECMA-376 OpenXML (<c>.xlsx</c>) workbook byte array.</summary>
    public byte[] ExportXlsx(
        ExportRowScope scope = ExportRowScope.Filtered,
        bool visibleColumnsOnly = true,
        string sheetName = "Data")
        => XlsxExporter.ExportSheet(BuildExportSheet(scope, visibleColumnsOnly, sheetName));

    /// <summary>Exports this grid as a multi-page ISO 32000 PDF 1.4 document byte array.</summary>
    public byte[] ExportPdf(
        ExportRowScope scope = ExportRowScope.Filtered,
        bool visibleColumnsOnly = true,
        PrintOptions? options = null)
        => PdfExporter.ExportTable(BuildExportSheet(scope, visibleColumnsOnly, title: options?.DocumentTitle), options);

    /// <summary>Exports this grid as a standalone print-ready UTF-8 HTML5 document.</summary>
    public string ExportHtml(
        ExportRowScope scope = ExportRowScope.Filtered,
        bool visibleColumnsOnly = true,
        PrintOptions? options = null)
        => HtmlExporter.ExportTable(BuildExportSheet(scope, visibleColumnsOnly, title: options?.DocumentTitle), options);

    /// <summary>Exports this grid as RFC 4180 CSV honoring <paramref name="scope"/> and <paramref name="visibleColumnsOnly"/>.</summary>
    public string ExportCsv(ExportRowScope scope, bool visibleColumnsOnly = true)
        => CsvExporter.ExportTable(BuildExportSheet(scope, visibleColumnsOnly));

    /// <summary>Builds a paginated <see cref="PrintDocumentPayload"/> ready for <c>ArcPrintPreview</c> or <see cref="IPrintService"/>.</summary>
    public PrintDocumentPayload CreatePrintPayload(
        ExportRowScope scope = ExportRowScope.Filtered,
        bool visibleColumnsOnly = true,
        PrintOptions? options = null)
    {
        var opts = options ?? new PrintOptions { DocumentTitle = "DataGrid Report" };
        var sheet = BuildExportSheet(scope, visibleColumnsOnly, title: opts.DocumentTitle);
        var pages = WowUiPrintPaginator.PaginateTable(sheet, opts);
        return PrintDocumentPayload.FromPages(opts.DocumentTitle, pages);
    }
}

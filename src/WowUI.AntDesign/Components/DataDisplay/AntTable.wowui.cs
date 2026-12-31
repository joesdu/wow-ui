using System.Collections.Specialized;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Sort direction for a column in <see cref="AntTable{TRow, TKey}"/>.</summary>
public enum AntTableSortOrder : byte
{
    /// <summary>Unsorted (preserves source row order).</summary>
    None = 0,
    /// <summary>Ascending order according to the column comparer.</summary>
    Ascend = 1,
    /// <summary>Descending order according to the column comparer.</summary>
    Descend = 2
}

/// <summary>Cell density variant for <see cref="AntTable{TRow, TKey}"/>.</summary>
public enum AntTableSize : byte
{
    /// <summary>Standard Ant Design table density.</summary>
    Large = 0,
    /// <summary>Medium table density.</summary>
    Middle = 1,
    /// <summary>Compact small table density.</summary>
    Small = 2
}

/// <summary>
/// Zero-reflection strongly-typed column descriptor for <see cref="AntTable{TRow, TKey}"/>.
/// </summary>
public sealed class AntTableColumn<TRow>
{
    /// <summary>Unique identifier for this column.</summary>
    public required string Key { get; init; }

    /// <summary>Header label text rendered in the fixed header row.</summary>
    public required string Title { get; init; }

    /// <summary>Fixed column width in logical pixels, or <c>0</c> to flex-grow proportionally.</summary>
    public float Width { get; init; }

    /// <summary>Zero-reflection cell text extractor invoked for each materialized row.</summary>
    public required Func<TRow, string> TextSelector { get; init; }

    /// <summary>Optional comparer enabling three-state sorting (<see cref="AntTableSortOrder.Ascend"/> / <see cref="AntTableSortOrder.Descend"/> / <see cref="AntTableSortOrder.None"/>).</summary>
    public IComparer<TRow>? Comparer { get; init; }

    /// <summary>Optional row filter predicate associated with this column.</summary>
    public Func<TRow, bool>? FilterPredicate { get; init; }

    /// <summary>Whether <see cref="FilterPredicate"/> is currently enabled (default <see langword="true"/>).</summary>
    public bool FilterEnabled { get; set; } = true;

    /// <summary>True when this column supports interactive sorting.</summary>
    public bool IsSortable => Comparer is not null;
}

/// <summary>
/// Ant Design v5 CSS-in-C# style generator for <see cref="AntTable{TRow, TKey}"/>.
/// </summary>
public static class TableStyles
{
    /// <summary>Registered component style scope key for <see cref="AntTable{TRow, TKey}"/>.</summary>
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntTable");

    public static readonly ushort ClassTable = CssAtomRegistry.Intern("ant-table");
    public static readonly ushort ClassBordered = CssAtomRegistry.Intern("ant-table-bordered");
    public static readonly ushort ClassMiddle = CssAtomRegistry.Intern("ant-table-middle");
    public static readonly ushort ClassSmall = CssAtomRegistry.Intern("ant-table-small");
    public static readonly ushort ClassThead = CssAtomRegistry.Intern("ant-table-thead");
    public static readonly ushort ClassTheadDivider = CssAtomRegistry.Intern("ant-table-thead-divider");
    public static readonly ushort ClassTh = CssAtomRegistry.Intern("ant-table-th");
    public static readonly ushort ClassThSortable = CssAtomRegistry.Intern("ant-table-th-sortable");
    public static readonly ushort ClassThSorted = CssAtomRegistry.Intern("ant-table-th-sorted");
    public static readonly ushort ClassBody = CssAtomRegistry.Intern("ant-table-body");
    public static readonly ushort ClassRow = CssAtomRegistry.Intern("ant-table-row");
    public static readonly ushort ClassRowZebra = CssAtomRegistry.Intern("ant-table-row-zebra");
    public static readonly ushort ClassRowSelected = CssAtomRegistry.Intern("ant-table-row-selected");
    public static readonly ushort ClassCell = CssAtomRegistry.Intern("ant-table-cell");
    public static readonly ushort ClassColFlex = CssAtomRegistry.Intern("ant-table-col-flex");
    public static readonly ushort ClassEmpty = CssAtomRegistry.Intern("ant-table-empty");

    private static readonly StyleSelector SelMiddleTh = StyleSelector.Parse(".ant-table-middle .ant-table-th");
    private static readonly StyleSelector SelSmallTh = StyleSelector.Parse(".ant-table-small .ant-table-th");
    private static readonly StyleSelector SelMiddleCell = StyleSelector.Parse(".ant-table-middle .ant-table-cell");
    private static readonly StyleSelector SelSmallCell = StyleSelector.Parse(".ant-table-small .ant-table-cell");

    /// <summary>Generates a scoped Ant Design v5 stylesheet for <see cref="AntTable{TRow, TKey}"/>.</summary>
    public static ResolvedStyleSheet Generate(in TableToken token)
    {
        var t = token;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassTable)
            .FlexColumn()
            .Background(t.BodyBg)
            .Color(t.Alias.ColorText)
            .FontSize(t.CellFontSize)
            .LineHeight(t.Alias.LineHeight)
            .BorderRadius(t.HeaderBorderRadius);

        css.Rule(ClassTable, ClassBordered)
            .Border(t.Alias.LineWidth, t.BorderColor);

        css.Rule(ClassThead)
            .FlexRow()
            .AlignCenter()
            .Background(t.HeaderBg)
            .Color(t.HeaderColor)
            .FontWeight(t.Alias.FontWeightStrong)
            .Height(t.RowHeight);

        css.Rule(ClassTheadDivider)
            .Height(t.Alias.LineWidth)
            .Background(t.BorderColor);

        css.Rule(ClassTh)
            .FlexRow()
            .AlignCenter()
            .Padding(0f, t.CellPaddingInline)
            .Height(t.RowHeight)
            .Background(t.HeaderBg)
            .Color(t.HeaderColor)
            .FontSize(t.CellFontSize)
            .FontWeight(t.Alias.FontWeightStrong)
            .WhiteSpaceNoWrap()
            .TextOverflowEllipsis();

        css.Rule(ClassTh, ClassThSortable)
            .When(ElementStateFlags.Hover, r => r.Background(t.HeaderSortHoverBg));

        css.Rule(ClassTh, ClassThSorted)
            .Background(t.HeaderSortActiveBg)
            .Color(t.Alias.ColorPrimary);

        css.Rule(SelMiddleTh)
            .Padding(0f, t.CellPaddingInlineMD)
            .FontSize(t.CellFontSizeMD);

        css.Rule(SelSmallTh)
            .Padding(0f, t.CellPaddingInlineSM)
            .FontSize(t.CellFontSizeSM);

        css.Rule(ClassBody)
            .FlexColumn()
            .Background(t.BodyBg);

        css.Rule(ClassRow)
            .FlexRow()
            .AlignCenter()
            .Height(t.RowHeight)
            .Background(t.BodyBg)
            .Color(t.Alias.ColorText)
            .When(ElementStateFlags.Hover, r => r.Background(t.RowHoverBg));

        css.Rule(ClassRow, ClassRowZebra)
            .Background(t.RowZebraBg)
            .When(ElementStateFlags.Hover, r => r.Background(t.RowHoverBg));

        css.Rule(ClassRow, ClassRowSelected)
            .Background(t.RowSelectedBg)
            .When(ElementStateFlags.Hover, r => r.Background(t.RowSelectedHoverBg));

        css.Rule(ClassCell)
            .FlexRow()
            .AlignCenter()
            .Padding(0f, t.CellPaddingInline)
            .FontSize(t.CellFontSize)
            .WhiteSpaceNoWrap()
            .TextOverflowEllipsis();

        css.Rule(ClassColFlex)
            .FlexGrow(1f);

        css.Rule(SelMiddleCell)
            .Padding(0f, t.CellPaddingInlineMD)
            .FontSize(t.CellFontSizeMD);

        css.Rule(SelSmallCell)
            .Padding(0f, t.CellPaddingInlineSM)
            .FontSize(t.CellFontSizeSM);

        css.Rule(ClassEmpty)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Padding(t.Alias.PaddingXL, t.Alias.Padding)
            .Color(t.Alias.ColorTextDisabled);

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 virtualized data Table with zero-reflection typed <see cref="AntTableColumn{TRow}"/> columns,
/// fixed header row, three-state sorting (Asc/Desc/None), column and table filtering, zebra/hover/selected row states,
/// empty state, and O(visible) row virtualization backed directly by <see cref="VirtualListHost{TItem, TKey}"/>.
/// </summary>
public sealed partial class AntTable<TRow, TKey> : IAntdThemedComponent
    where TKey : notnull
{
    private sealed class MountedRowBinding(NodeId rowNode, NodeId[] cellTextNodes, TRow row, int index)
    {
        public NodeId RowNode { get; } = rowNode;
        public NodeId[] CellTextNodes { get; } = cellTextNodes;
        public TRow Row { get; set; } = row;
        public int Index { get; set; } = index;
    }

    private IReadOnlyList<AntTableColumn<TRow>> _columns = [];
    private IReadOnlyList<TRow> _dataSource = [];
    private Func<TRow, TKey>? _keySelector;
    private Func<TRow, bool>? _rowFilter;
    private bool _bordered = true;
    private bool _zebra = true;
    private AntTableSize _size = AntTableSize.Large;
    private string _emptyText = "No Data";
    private bool _hasExplicitEmptyText;
    private string? _sortColumnKey;
    private NodeArena? _mountedArena;
    private IDisposable? _themeSubscription;
    private AntTableSortOrder _sortOrder = AntTableSortOrder.None;
    private Signal<IReadOnlyList<AntTableColumn<TRow>>>? _columnsSignal;
    private Signal<IReadOnlyList<TRow>>? _dataSourceSignal;
    private Signal<Func<TRow, bool>?>? _rowFilterSignal;
    private Signal<bool>? _borderedSignal;
    private Signal<bool>? _zebraSignal;
    private Signal<AntTableSize>? _sizeSignal;
    private Signal<string>? _emptyTextSignal;
    private Signal<string?>? _sortColumnSignal;
    private Signal<AntTableSortOrder>? _sortOrderSignal;
    private Signal<int>? _dataRevisionSignal;
    private Signal<int>? _selectionRevisionSignal;

    private readonly List<TRow> _processedRows = [];
    private readonly Dictionary<string, NodeId> _headerCellNodes = [with(StringComparer.Ordinal)];
    private Dictionary<TKey, MountedRowBinding>? _mountedRows;

    /// <summary>Most recently applied scoped stylesheet.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet { get; private set; }

    /// <summary>Fixed header row container node.</summary>
    public NodeId HeaderRowNode { get; private set; } = NodeId.None;

    /// <summary>Scrollable body viewport node hosting <see cref="VirtualList"/>.</summary>
    public NodeId BodyViewportNode { get; private set; } = NodeId.None;

    /// <summary>Empty state placeholder node when <see cref="ProcessedRows"/> is empty, or <see cref="NodeId.None"/>.</summary>
    public NodeId EmptyNode { get; private set; } = NodeId.None;

    /// <summary>Underlying <see cref="VirtualListHost{TItem, TKey}"/> driving virtualized row rendering and scrolling.</summary>
    public VirtualListHost<TRow, TKey>? VirtualList { get; private set; }

    /// <summary>Filtered and sorted row view currently bound to <see cref="VirtualList"/>.</summary>
    public IReadOnlyList<TRow> ProcessedRows => _processedRows;

    /// <summary>Typed column descriptors.</summary>
    public IReadOnlyList<AntTableColumn<TRow>> Columns
    {
        get => _columnsSignal is not null ? _columnsSignal.Value : _columns;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _columns = value;
            if (_columnsSignal is not null)
            {
                _columnsSignal.Value = value;
            }
        }
    }

    /// <summary>Source rows to filter, sort, and virtualize.</summary>
    public IReadOnlyList<TRow> DataSource
    {
        get => _dataSourceSignal is not null ? _dataSourceSignal.Value : _dataSource;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _dataSource = value;
            if (_dataSourceSignal is not null)
            {
                _dataSourceSignal.Value = value;
            }
        }
    }

    /// <summary>Stable key extractor for each row.</summary>
    public required Func<TRow, TKey> KeySelector
    {
        get => _keySelector!;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _keySelector = value;
        }
    }

    /// <summary>Optional equality comparer for row keys.</summary>
    public IEqualityComparer<TKey>? KeyComparer { get; init; }

    /// <summary>Optional table-level row filter predicate combined with active column filters.</summary>
    public Func<TRow, bool>? RowFilter
    {
        get => _rowFilterSignal is not null ? _rowFilterSignal.Value : _rowFilter;
        set
        {
            _rowFilter = value;
            if (_rowFilterSignal is not null)
            {
                _rowFilterSignal.Value = value;
            }
        }
    }

    /// <summary>Whether the table renders an outer border frame (default <see langword="true"/>).</summary>
    public bool Bordered
    {
        get => _borderedSignal is not null ? _borderedSignal.Value : _bordered;
        set
        {
            _bordered = value;
            if (_borderedSignal is not null)
            {
                _borderedSignal.Value = value;
            }
        }
    }

    /// <summary>Whether odd rows render with zebra stripe tinting (default <see langword="true"/>).</summary>
    public bool Zebra
    {
        get => _zebraSignal is not null ? _zebraSignal.Value : _zebra;
        set
        {
            _zebra = value;
            if (_zebraSignal is not null)
            {
                _zebraSignal.Value = value;
            }
        }
    }

    /// <summary>Table cell density variant (<see cref="AntTableSize.Large"/>, <see cref="AntTableSize.Middle"/>, or <see cref="AntTableSize.Small"/>).</summary>
    public AntTableSize Size
    {
        get => _sizeSignal is not null ? _sizeSignal.Value : _size;
        set
        {
            _size = value;
            if (_sizeSignal is not null)
            {
                _sizeSignal.Value = value;
            }
        }
    }

    /// <summary>Fixed virtualized row height in logical pixels (default <c>48</c>).</summary>
    public float RowHeight { get; init => field = float.IsFinite(value) && value > 0f ? value : 48f; } = 48f;

    /// <summary>Visible scrollport height for the virtualized body in logical pixels (default <c>320</c>).</summary>
    public float BodyHeight { get; init => field = float.IsFinite(value) && value > 0f ? value : 320f; } = 320f;

    /// <summary>Extra rows mounted above and below the visible scrollport (default <c>3</c>).</summary>
    public int Overscan { get; init => field = Math.Max(0, value); } = 3;

    /// <summary>Placeholder text displayed when zero rows match.</summary>
    public string EmptyText
    {
        get => _emptyTextSignal is not null ? _emptyTextSignal.Value : _emptyText;
        set
        {
            var replacesLocaleDefault = !_hasExplicitEmptyText;
            _hasExplicitEmptyText = true;
            _emptyText = value ?? string.Empty;
            if (_emptyTextSignal is not null)
            {
                _emptyTextSignal.Value = _emptyText;
            }
            if (replacesLocaleDefault && _mountedArena is { } arena && !EmptyNode.IsNone && arena.IsAlive(EmptyNode))
            {
                // The signal already holds this text when it equals the built-in default, so no effect would run.
                arena.SetText(EmptyNode, _emptyText);
            }
        }
    }

    /// <summary>Key of the currently sorted column, or <see langword="null"/> when unsorted.</summary>
    public string? SortColumnKey => _sortColumnSignal is not null ? _sortColumnSignal.Value : _sortColumnKey;

    /// <summary>Current sort direction.</summary>
    public AntTableSortOrder SortOrder => _sortOrderSignal is not null ? _sortOrderSignal.Value : _sortOrder;

    /// <summary>Currently selected row key (when <see cref="HasSelectedRow"/> is <see langword="true"/>).</summary>
    public TKey? SelectedRowKey { get; private set; }

    /// <summary>Whether a row is currently selected.</summary>
    public bool HasSelectedRow { get; private set; }

    /// <summary>Callback raised whenever sort column or order changes.</summary>
    public Action<string?, AntTableSortOrder>? OnSortChange { get; set; }

    /// <summary>Callback raised when a materialized row is clicked.</summary>
    public Action<TRow, int>? OnRowClick { get; set; }

    /// <summary>Returns the fixed header cell <see cref="NodeId"/> for <paramref name="columnKey"/>, or <see cref="NodeId.None"/>.</summary>
    public NodeId GetHeaderCellNode(string columnKey)
        => columnKey is not null && _headerCellNodes.TryGetValue(columnKey, out var node) ? node : NodeId.None;

    /// <summary>Attempts to look up the mounted row <see cref="NodeId"/> for a 0-based processed row index.</summary>
    public bool TryGetMountedRowNode(int processedRowIndex, out NodeId rowNode)
    {
        if (VirtualList is not null && VirtualList.TryGetMountedItemNode(processedRowIndex, out rowNode))
        {
            return true;
        }
        rowNode = NodeId.None;
        return false;
    }

    /// <summary>Sets the active sort column and direction explicitly.</summary>
    public void SetSort(string? columnKey, AntTableSortOrder order)
    {
        var effectiveKey = order == AntTableSortOrder.None ? null : columnKey;
        var effectiveOrder = effectiveKey is null ? AntTableSortOrder.None : order;
        _sortColumnKey = effectiveKey;
        _sortOrder = effectiveOrder;
        if (_sortColumnSignal is not null && _sortOrderSignal is not null)
        {
            ReactiveScheduler.Current.Batch(() =>
            {
                _sortColumnSignal.Value = effectiveKey;
                _sortOrderSignal.Value = effectiveOrder;
            });
        }
        OnSortChange?.Invoke(effectiveKey, effectiveOrder);
    }

    /// <summary>Cycles sorting on a sortable column through <c>None -&gt; Ascend -&gt; Descend -&gt; None</c>.</summary>
    public void ToggleSort(string columnKey)
    {
        var cols = _columnsSignal?.Peek() ?? _columns;
        AntTableColumn<TRow>? target = null;
        for (var i = 0; i < cols.Count; i++)
        {
            if (string.Equals(cols[i].Key, columnKey, StringComparison.Ordinal))
            {
                target = cols[i];
                break;
            }
        }

        if (target is null || !target.IsSortable)
        {
            return;
        }

        var currentKey = _sortColumnSignal?.Peek() ?? _sortColumnKey;
        var currentOrder = _sortOrderSignal?.Peek() ?? _sortOrder;

        var nextOrder = !string.Equals(currentKey, columnKey, StringComparison.Ordinal)
            ? AntTableSortOrder.Ascend
            : currentOrder switch
            {
                AntTableSortOrder.None => AntTableSortOrder.Ascend,
                AntTableSortOrder.Ascend => AntTableSortOrder.Descend,
                _ => AntTableSortOrder.None
            };

        SetSort(nextOrder == AntTableSortOrder.None ? null : columnKey, nextOrder);
    }

    /// <summary>Enables or disables a column's <see cref="AntTableColumn{TRow}.FilterPredicate"/> and refreshes rows.</summary>
    public void SetColumnFilterEnabled(string columnKey, bool enabled)
    {
        var cols = _columnsSignal?.Peek() ?? _columns;
        var changed = false;
        for (var i = 0; i < cols.Count; i++)
        {
            if (string.Equals(cols[i].Key, columnKey, StringComparison.Ordinal))
            {
                if (cols[i].FilterEnabled != enabled)
                {
                    cols[i].FilterEnabled = enabled;
                    changed = true;
                }
                break;
            }
        }

        if (changed)
        {
            RefreshData();
        }
    }

    /// <summary>Selects a row by key (highlighting it with <see cref="TableToken.RowSelectedBg"/>).</summary>
    public void SelectRow(TKey key)
    {
        SelectedRowKey = key;
        HasSelectedRow = true;
        if (_selectionRevisionSignal is not null)
        {
            _selectionRevisionSignal.Value = _selectionRevisionSignal.Peek() + 1;
        }
    }

    /// <summary>Clears the active row selection.</summary>
    public void ClearSelection()
    {
        SelectedRowKey = default;
        HasSelectedRow = false;
        if (_selectionRevisionSignal is not null)
        {
            _selectionRevisionSignal.Value = _selectionRevisionSignal.Peek() + 1;
        }
    }

    /// <summary>Forces re-evaluation of column filters, table filters, and sorting.</summary>
    public void RefreshData()
    {
        if (_dataRevisionSignal is not null)
        {
            _dataRevisionSignal.Value = _dataRevisionSignal.Peek() + 1;
        }
    }

    /// <summary>Scrolls the virtualized table body to bring <paramref name="processedRowIndex"/> into view.</summary>
    public void ScrollToRow(int processedRowIndex, ScrollAlignment alignment = ScrollAlignment.Start, bool animated = false)
        => VirtualList?.ScrollToIndex(processedRowIndex, alignment, animated);

    /// <summary>Synchronizes the underlying <see cref="VirtualListHost{TItem, TKey}"/> with the latest layout bounds.</summary>
    public void SyncWithLayout()
        => VirtualList?.SyncWithLayout();

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
        => ApplyTheme(arena, in theme, cache, default);

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = AntComponentBase.PeekConfigTheme(config);
        ApplyTheme(arena, in theme, config.StyleCache, default);
    }

    /// <summary>Resolves and applies the <see cref="TableToken"/> stylesheet to this table's subtree.</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in TableTokenPatch patch)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = TableToken.FromAlias(theme.Alias, in patch);
        var handle = cache.GetOrCreate(in theme, TableStyles.StyleKey, in token, patch.GetHash(), TableStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            if (!RootNode.IsNone && arena.IsAlive(RootNode))
            {
                StyleResolver.ResolveTree(arena, RootNode);
            }
        }
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var root = rootNode;
        var arena = ctx.Arena;
        _mountedArena = arena;
        var scheduler = ReactiveScheduler.Current;
        var scopeId = TableStyles.StyleKey.ScopeId;
        var keySelector = _keySelector ?? throw new InvalidOperationException("AntTable.KeySelector must be set before mounting.");
        SemanticsTree.SetSemantics(arena, root, role: SemanticsRole.List, name: "Table");
        var keyComparer = KeyComparer ?? EqualityComparer<TKey>.Default;

        _headerCellNodes.Clear();
        var mountedRows = new Dictionary<TKey, MountedRowBinding>(32, keyComparer);
        _mountedRows = mountedRows;

        _columnsSignal = new Signal<IReadOnlyList<AntTableColumn<TRow>>>(_columns, scheduler);
        _dataSourceSignal = new Signal<IReadOnlyList<TRow>>(_dataSource, scheduler);
        _rowFilterSignal = new Signal<Func<TRow, bool>?>(_rowFilter, scheduler);
        _borderedSignal = new Signal<bool>(_bordered, scheduler);
        _zebraSignal = new Signal<bool>(_zebra, scheduler);
        _sizeSignal = new Signal<AntTableSize>(_size, scheduler);
        _emptyTextSignal = new Signal<string>(_emptyText, scheduler);
        _sortColumnSignal = new Signal<string?>(_sortColumnKey, scheduler);
        _sortOrderSignal = new Signal<AntTableSortOrder>(_sortOrder, scheduler);
        _dataRevisionSignal = new Signal<int>(0, scheduler);
        _selectionRevisionSignal = new Signal<int>(0, scheduler);

        // Subscribe if DataSource is an ObservableCollection so mutations trigger re-filter/re-sort.
        INotifyCollectionChanged? trackedNotify = null;
        NotifyCollectionChangedEventHandler onSourceChanged = (_, _) =>
        {
            if (scheduler.CheckAccess())
            {
                RefreshData();
            }
            else
            {
                scheduler.PostToFrame(RefreshData);
            }
        };

        disposables.Add(new ActionDisposable(() =>
        {
            if (trackedNotify is not null)
            {
                trackedNotify.CollectionChanged -= onSourceChanged;
                trackedNotify = null;
            }
        }));

        disposables.Add(new ReactiveEffect(() =>
        {
            var next = _dataSourceSignal.Value as INotifyCollectionChanged;
            if (!ReferenceEquals(trackedNotify, next))
            {
                if (trackedNotify is not null)
                {
                    trackedNotify.CollectionChanged -= onSourceChanged;
                }
                trackedNotify = next;
                if (trackedNotify is not null)
                {
                    trackedNotify.CollectionChanged += onSourceChanged;
                }
            }
        }, scheduler));

        ref var rootExt = ref LayoutStyleTable.Edit(arena, root);
        rootExt.SetOverflow(OverflowMode.Hidden);

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(root))
            {
                return;
            }
            arena.ToggleClass(root, TableStyles.ClassBordered, _borderedSignal.Value);
            var size = _sizeSignal.Value;
            arena.ToggleClass(root, TableStyles.ClassMiddle, size == AntTableSize.Middle);
            arena.ToggleClass(root, TableStyles.ClassSmall, size == AntTableSize.Small);
        }, scheduler));

        // 1. Fixed Header Row
        var thead = ctx.CreateElement(ElementTag.Div, "AntTableHead");
        StyleResolver.SetNodeScope(arena, thead, scopeId);
        arena.ToggleClass(thead, TableStyles.ClassThead, true);
        ctx.AttachChild(root, thead);
        HeaderRowNode = thead;

        ref var theadExt = ref LayoutStyleTable.Edit(arena, thead);
        theadExt.HasFlexShrink = true;
        theadExt.FlexShrink = 0f;

        var headerColumnSignals = new Dictionary<string, Signal<AntTableColumn<TRow>>>(StringComparer.Ordinal);
        _ = ReactiveSlotBindings.BindKeyedList<AntTableColumn<TRow>, string>(
            arena,
            thead,
            ref disposables,
            itemsGetter: () => _columnsSignal.Value,
            keySelector: static col => col.Key,
            mountItem: (col, _, ref hctx, parent, insertBefore, ref hdisp) =>
            {
                var colKey = col.Key;
                var colSig = new Signal<AntTableColumn<TRow>>(col, scheduler);
                headerColumnSignals[colKey] = colSig;
                var th = hctx.CreateElement(col.IsSortable ? ElementTag.Button : ElementTag.Div, $"AntTableTh:{colKey}");
                StyleResolver.SetNodeScope(arena, th, scopeId);
                arena.ToggleClass(th, TableStyles.ClassTh, true);
                arena.ToggleClass(th, TableStyles.ClassThSortable, col.IsSortable);
                if (col.IsSortable)
                {
                    arena.SetTabIndex(th, 0);
                }

                ApplyColumnLayout(arena, th, col.Width);
                hctx.AttachChild(parent, th, insertBefore);
                _headerCellNodes[colKey] = th;

                hdisp.Add(new ReactiveEffect(() =>
                {
                    if (!arena.IsAlive(th))
                    {
                        return;
                    }

                    var currentCol = colSig.Value;
                    ApplyColumnLayout(arena, th, currentCol.Width);
                    arena.ToggleClass(th, TableStyles.ClassThSortable, currentCol.IsSortable);
                    arena.SetTabIndex(th, currentCol.IsSortable ? 0 : null);

                    var activeSortKey = _sortColumnSignal.Value;
                    var activeOrder = _sortOrderSignal.Value;
                    var isSorted = currentCol.IsSortable
                        && activeOrder != AntTableSortOrder.None
                        && string.Equals(activeSortKey, colKey, StringComparison.Ordinal);

                    arena.ToggleClass(th, TableStyles.ClassThSorted, isSorted);
                    var suffix = !currentCol.IsSortable
                        ? string.Empty
                        : isSorted
                            ? (activeOrder == AntTableSortOrder.Ascend ? " ▲" : " ▼")
                            : " ⇅";
                    arena.SetText(th, currentCol.Title + suffix);
                }, scheduler));

                arena.AddEventListener(th, EventKind.Click, _ => ToggleSort(colKey));
                arena.AddEventListener(th, EventKind.KeyDown, e =>
                {
                    if (colSig.Peek().IsSortable
                        && e.KeyCode is ((ushort)VirtualKey.Enter) or ((ushort)VirtualKey.Space))
                    {
                        e.PreventDefault();
                        ToggleSort(colKey);
                    }
                });

                hdisp.Add(new ActionDisposable(() =>
                {
                    headerColumnSignals.Remove(colKey);
                    if (_headerCellNodes.TryGetValue(colKey, out var cur) && cur == th)
                    {
                        _headerCellNodes.Remove(colKey);
                    }
                }));
            },
            updateItem: (col, _, _) =>
            {
                if (headerColumnSignals.TryGetValue(col.Key, out var sig))
                {
                    sig.Value = col;
                }
            },
            keyComparer: StringComparer.Ordinal,
            scheduler: scheduler);

        var headDivider = ctx.CreateElement(ElementTag.Div, "AntTableHeadDivider");
        StyleResolver.SetNodeScope(arena, headDivider, scopeId);
        arena.ToggleClass(headDivider, TableStyles.ClassTheadDivider, true);
        ctx.AttachChild(root, headDivider);

        ref var divExt = ref LayoutStyleTable.Edit(arena, headDivider);
        divExt.HasFlexShrink = true;
        divExt.FlexShrink = 0f;

        // 2. Virtualized Scrollable Body backed by VirtualListHost
        var bodyViewport = ctx.CreateElement(ElementTag.VirtualList, "AntTableBody");
        StyleResolver.SetNodeScope(arena, bodyViewport, scopeId);
        arena.ToggleClass(bodyViewport, TableStyles.ClassBody, true);
        ctx.AttachChild(root, bodyViewport);
        BodyViewportNode = bodyViewport;

        ref var bodyExt = ref LayoutStyleTable.Edit(arena, bodyViewport);
        bodyExt.Height = LayoutLength.Px(BodyHeight);
        bodyExt.HasFlexShrink = true;
        bodyExt.FlexShrink = 0f;
        bodyExt.SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);

        var virtualList = new VirtualListHost<TRow, TKey>(
            arena,
            bodyViewport,
            keySelector,
            mountItem: (row, globalIndex, ref rctx, parent, insertBefore, ref rdisp) =>
            {
                var key = keySelector(row);
                var cols = _columnsSignal.Peek();

                var rowNode = rctx.CreateElement(ElementTag.Div, $"AntTableRow:{key}");
                StyleResolver.SetNodeScope(arena, rowNode, scopeId);
                arena.ToggleClass(rowNode, TableStyles.ClassRow, true);
                arena.ToggleClass(rowNode, TableStyles.ClassRowZebra, _zebraSignal.Peek() && (globalIndex & 1) == 1);
                arena.ToggleClass(rowNode, TableStyles.ClassRowSelected, HasSelectedRow && keyComparer.Equals(SelectedRowKey!, key));

                ref var rowExt = ref LayoutStyleTable.Edit(arena, rowNode);
                rowExt.Height = LayoutLength.Px(RowHeight);
                rowExt.HasFlexShrink = true;
                rowExt.FlexShrink = 0f;

                rctx.AttachChild(parent, rowNode, insertBefore);

                var cellTextNodes = new NodeId[cols.Count];
                for (var c = 0; c < cols.Count; c++)
                {
                    var col = cols[c];
                    var cell = rctx.CreateElement(ElementTag.Div, $"AntTableCell:{col.Key}");
                    StyleResolver.SetNodeScope(arena, cell, scopeId);
                    arena.ToggleClass(cell, TableStyles.ClassCell, true);
                    ApplyColumnLayout(arena, cell, col.Width);
                    rctx.AttachChild(rowNode, cell);

                    var text = rctx.CreateElement(ElementTag.Text, $"AntTableCellText:{col.Key}");
                    StyleResolver.SetNodeScope(arena, text, scopeId);
                    arena.SetText(text, col.TextSelector(row));
                    rctx.AttachChild(cell, text);
                    cellTextNodes[c] = text;
                }

                var binding = new MountedRowBinding(rowNode, cellTextNodes, row, globalIndex);
                mountedRows[key] = binding;

                arena.AddEventListener(rowNode, EventKind.Click, _ =>
                {
                    OnRowClick?.Invoke(binding.Row, binding.Index);
                });

                StyleResolver.ResolveTree(arena, rowNode);

                rdisp.Add(new ActionDisposable(() =>
                {
                    if (mountedRows.TryGetValue(key, out var cur) && ReferenceEquals(cur, binding))
                    {
                        mountedRows.Remove(key);
                    }
                }));
            },
            options: new VirtualListOptions
            {
                FixedItemHeight = RowHeight,
                Overscan = Overscan,
                FallbackViewportHeight = BodyHeight,
                OverflowX = OverflowMode.Hidden,
                PhysicsProfile = ScrollPhysicsProfile.DesktopSmooth
            },
            updateItem: (row, globalIndex, _) =>
            {
                var key = keySelector(row);
                if (!mountedRows.TryGetValue(key, out var binding) || !arena.IsAlive(binding.RowNode))
                {
                    return;
                }

                binding.Row = row;
                binding.Index = globalIndex;
                arena.ToggleClass(binding.RowNode, TableStyles.ClassRowZebra, _zebraSignal.Peek() && (globalIndex & 1) == 1);
                arena.ToggleClass(binding.RowNode, TableStyles.ClassRowSelected, HasSelectedRow && keyComparer.Equals(SelectedRowKey!, key));

                var cols = _columnsSignal.Peek();
                var cellCount = Math.Min(cols.Count, binding.CellTextNodes.Length);
                for (var c = 0; c < cellCount; c++)
                {
                    var textNode = binding.CellTextNodes[c];
                    if (arena.IsAlive(textNode))
                    {
                        arena.SetText(textNode, cols[c].TextSelector(row));
                    }
                }
            },
            scheduler: scheduler,
            keyComparer: keyComparer);

        VirtualList = virtualList;
        disposables.Add(virtualList);

        // 3. Empty state shown when ProcessedRows.Count == 0
        var emptyCountSignal = new Signal<bool>(true, scheduler);
        IReadOnlyList<AntTableColumn<TRow>>? appliedColumns = null;

        // Recompute filtered + sorted rows whenever source, columns, filters, or sort change
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = _dataRevisionSignal.Value;
            var source = _dataSourceSignal.Value;
            var cols = _columnsSignal.Value;
            var rowFilter = _rowFilterSignal.Value;
            var sortKey = _sortColumnSignal.Value;
            var sortOrder = _sortOrderSignal.Value;

            var columnsChanged = appliedColumns is not null && !ReferenceEquals(appliedColumns, cols);
            appliedColumns = cols;

            RebuildProcessedRows(source, cols, rowFilter, sortKey, sortOrder);
            var preservedScrollY = columnsChanged ? virtualList.ScrollController.ScrollOffsetY : 0f;
            if (columnsChanged)
            {
                virtualList.SetItems([]);
            }
            virtualList.SetItems(_processedRows);
            if (columnsChanged && preservedScrollY > 0f)
            {
                virtualList.ScrollController.ScrollTo(0f, preservedScrollY, animated: false);
            }
            emptyCountSignal.Value = _processedRows.Count == 0;
        }, scheduler));

        // Update zebra & selection styling on currently mounted virtual rows without remounting
        disposables.Add(new ReactiveEffect(() =>
        {
            var zebra = _zebraSignal.Value;
            _ = _selectionRevisionSignal.Value;
            foreach (var kv in mountedRows)
            {
                var b = kv.Value;
                if (!arena.IsAlive(b.RowNode))
                {
                    continue;
                }
                arena.ToggleClass(b.RowNode, TableStyles.ClassRowZebra, zebra && (b.Index & 1) == 1);
                arena.ToggleClass(b.RowNode, TableStyles.ClassRowSelected, HasSelectedRow && keyComparer.Equals(SelectedRowKey!, kv.Key));
            }
        }, scheduler));

        _ = ReactiveSlotBindings.BindConditional(
            arena,
            bodyViewport,
            ref disposables,
            branchSelector: () => emptyCountSignal.Value ? 0 : ConditionalSlot.NoBranch,
            branchFactory: _branch => (ref ComponentMountContext ectx, NodeId parent, NodeId insertBefore, ref DisposableBag edisp) =>
            {
                var empty = ectx.CreateElement(ElementTag.Text, "AntTableEmpty");
                StyleResolver.SetNodeScope(arena, empty, scopeId);
                arena.ToggleClass(empty, TableStyles.ClassEmpty, true);
                ectx.AttachChild(parent, empty, insertBefore);
                EmptyNode = empty;

                edisp.Add(new ReactiveEffect(() =>
                {
                    if (arena.IsAlive(empty))
                    {
                        // Read unconditionally: the dependency must exist while the locale default is showing, or a later EmptyText is ignored.
                        var explicitText = _emptyTextSignal.Value;
                        var text = _hasExplicitEmptyText
                            ? explicitText
                            : AntConfigContext.GetLocale(arena, root).EmptyDescription;
                        arena.SetText(empty, text);
                    }
                }, scheduler));

                edisp.Add(new ActionDisposable(() => EmptyNode = NodeId.None));
            },
            scheduler: scheduler);
    }

    /// <inheritdoc />
    protected override void OnMounted()
    {
        base.OnMounted();
        if (_mountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            _themeSubscription?.Dispose();
            _themeSubscription = AntComponentBase.BindStandaloneTheme(arena, RootNode, this, ActiveStyleSheet is not null);
            if (!EmptyNode.IsNone && arena.IsAlive(EmptyNode) && !_hasExplicitEmptyText)
            {
                arena.SetText(EmptyNode, AntConfigContext.GetLocale(arena, RootNode).EmptyDescription);
            }
        }
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        _themeSubscription?.Dispose();
        _themeSubscription = null;
        _mountedArena = null;
        HeaderRowNode = NodeId.None;
        BodyViewportNode = NodeId.None;
        EmptyNode = NodeId.None;
        VirtualList = null;
        _headerCellNodes.Clear();
        _mountedRows?.Clear();
        _mountedRows = null;
        _processedRows.Clear();
        _columnsSignal = null;
        _dataSourceSignal = null;
        _rowFilterSignal = null;
        _borderedSignal = null;
        _zebraSignal = null;
        _sizeSignal = null;
        _emptyTextSignal = null;
        _sortColumnSignal = null;
        _sortOrderSignal = null;
        _dataRevisionSignal = null;
        _selectionRevisionSignal = null;
        base.OnUnmounting();
    }

    private void RebuildProcessedRows(
        IReadOnlyList<TRow> source,
        IReadOnlyList<AntTableColumn<TRow>> cols,
        Func<TRow, bool>? rowFilter,
        string? sortKey,
        AntTableSortOrder sortOrder)
    {
        _processedRows.Clear();
        if (source.Count == 0)
        {
            return;
        }

        // Collect active column filters without LINQ allocations.
        List<Func<TRow, bool>>? activeColumnFilters = null;
        IComparer<TRow>? activeComparer = null;
        for (var i = 0; i < cols.Count; i++)
        {
            var col = cols[i];
            if (col.FilterEnabled && col.FilterPredicate is not null)
            {
                activeColumnFilters ??= [with(2)];
                activeColumnFilters.Add(col.FilterPredicate);
            }
            if (sortOrder != AntTableSortOrder.None &&
                activeComparer is null &&
                string.Equals(col.Key, sortKey, StringComparison.Ordinal))
            {
                activeComparer = col.Comparer;
            }
        }

        if (_processedRows.Capacity < source.Count)
        {
            _processedRows.Capacity = source.Count;
        }

        for (var i = 0; i < source.Count; i++)
        {
            var row = source[i];
            if (rowFilter is not null && !rowFilter(row))
            {
                continue;
            }

            if (activeColumnFilters is not null)
            {
                var passed = true;
                for (var f = 0; f < activeColumnFilters.Count; f++)
                {
                    if (!activeColumnFilters[f](row))
                    {
                        passed = false;
                        break;
                    }
                }
                if (!passed)
                {
                    continue;
                }
            }

            _processedRows.Add(row);
        }

        if (activeComparer is not null && _processedRows.Count > 1)
        {
            var descending = sortOrder == AntTableSortOrder.Descend;
            _processedRows.Sort((a, b) =>
            {
                var cmp = activeComparer.Compare(a, b);
                return descending ? -cmp : cmp;
            });
        }
    }

    private static void ApplyColumnLayout(NodeArena arena, NodeId node, float width)
    {
        ref var ext = ref LayoutStyleTable.Edit(arena, node);
        ext.SetOverflow(OverflowMode.Hidden);
        if (float.IsFinite(width) && width > 0f)
        {
            arena.ToggleClass(node, TableStyles.ClassColFlex, false);
            ext.Width = LayoutLength.Px(width);
            ext.HasFlexShrink = true;
            ext.FlexShrink = 0f;
        }
        else
        {
            ext.Width = LayoutLength.Auto;
            arena.ToggleClass(node, TableStyles.ClassColFlex, true);
            ext.HasFlexShrink = true;
            ext.FlexShrink = 1f;
            ext.MinWidth = LayoutLength.Px(0f);
        }
    }
}

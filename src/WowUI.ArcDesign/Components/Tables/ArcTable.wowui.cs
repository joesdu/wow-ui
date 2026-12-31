using System.Collections.Specialized;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Three-state sort direction for a column in <see cref="ArcTable{TRow, TKey}"/>.</summary>
public enum ArcTableSortDirection : byte
{
    /// <summary>Unsorted (preserves source order).</summary>
    None = 0,

    /// <summary>Ascending order according to the column comparer.</summary>
    Ascending = 1,

    /// <summary>Descending order according to the column comparer.</summary>
    Descending = 2
}

/// <summary>
/// Zero-reflection typed column descriptor for <see cref="ArcTable{TRow, TKey}"/>.
/// </summary>
public sealed class ArcTableColumn<TRow>
{
    /// <summary>Unique identifier for this column.</summary>
    public required string Key { get; init; }

    /// <summary>Header label displayed in the table header row.</summary>
    public required string Title { get; init; }

    /// <summary>Fixed width in logical pixels, or <c>0</c> to flex-grow proportionally.</summary>
    public float Width { get; init; }

    /// <summary>Zero-reflection cell value extractor invoked per materialized row.</summary>
    public required Func<TRow, string> ValueSelector { get; init; }

    /// <summary>Optional comparer enabling three-state sorting (<c>None -&gt; Ascending -&gt; Descending -&gt; None</c>).</summary>
    public IComparer<TRow>? Comparer { get; init; }

    /// <summary>Optional column-level row filter predicate.</summary>
    public Func<TRow, bool>? FilterPredicate { get; init; }

    /// <summary>Whether <see cref="FilterPredicate"/> is active (default <see langword="true"/>).</summary>
    public bool FilterEnabled { get; set; } = true;

    /// <summary>When <see langword="true"/>, right-aligns header and cell content (ideal for numeric columns).</summary>
    public bool AlignRight { get; init; }

    /// <summary>True when this column has a <see cref="Comparer"/> and can be sorted.</summary>
    public bool IsSortable => Comparer is not null;
}

/// <summary>
/// Zero-reflection generic virtualized data table (<c>ArcTable.wowui</c> + <c>ArcTable.wowui.cs</c>)
/// supporting typed <see cref="ArcTableColumn{TRow}"/> columns, 3-state column sorting, row selection,
/// AntD-calibrated compact row heights (<c>42px</c> default / <c>32px</c> compact), striped/bordered surfaces,
/// empty state, and <see cref="VirtualListHost{TItem, TKey}"/> windowing.
/// </summary>
public partial class ArcTable<TRow, TKey>
    where TKey : notnull
{
    private static readonly ushort ClassHead = CssAtomRegistry.Intern("arc-table-head");
    private static readonly ushort ClassHeadDivider = CssAtomRegistry.Intern("arc-table-head-divider");
    private static readonly ushort ClassTh = CssAtomRegistry.Intern("arc-table-th");
    private static readonly ushort ClassThSortable = CssAtomRegistry.Intern("arc-table-th-sortable");
    private static readonly ushort ClassThSorted = CssAtomRegistry.Intern("arc-table-th-sorted");
    private static readonly ushort ClassThRight = CssAtomRegistry.Intern("arc-table-th-right");
    private static readonly ushort ClassBody = CssAtomRegistry.Intern("arc-table-body");
    private static readonly ushort ClassRow = CssAtomRegistry.Intern("arc-table-row");
    private static readonly ushort ClassRowStriped = CssAtomRegistry.Intern("arc-table-row-striped");
    private static readonly ushort ClassRowSelected = CssAtomRegistry.Intern("arc-table-row-selected");
    private static readonly ushort ClassCell = CssAtomRegistry.Intern("arc-table-cell");
    private static readonly ushort ClassCellRight = CssAtomRegistry.Intern("arc-table-cell-right");
    private static readonly ushort ClassCellText = CssAtomRegistry.Intern("arc-table-cell-text");
    private static readonly ushort ClassColFlex = CssAtomRegistry.Intern("arc-table-col-flex");
    private static readonly ushort ClassEmpty = CssAtomRegistry.Intern("arc-table-empty");

    private sealed class MountedRowBinding(NodeId rowNode, NodeId[] cellTextNodes, TRow row, int index)
    {
        public NodeId RowNode { get; } = rowNode;
        public NodeId[] CellTextNodes { get; } = cellTextNodes;
        public TRow Row { get; set; } = row;
        public int Index { get; set; } = index;
    }

    private readonly ArcScopedState<IReadOnlyList<ArcTableColumn<TRow>>> _columns = new([]);
    private readonly ArcScopedState<IReadOnlyList<TRow>> _rows = new([]);
    private readonly ArcScopedState<Func<TRow, bool>?> _rowFilter = new(null);
    private readonly ArcScopedState<string?> _sortColumnKey = new(null);
    private readonly ArcScopedState<ArcTableSortDirection> _sortDirection = new(ArcTableSortDirection.None);
    private readonly ArcScopedState<int> _dataRevision = new(0);
    private readonly ArcScopedState<int> _selectionRevision = new(0);

    private readonly List<TRow> _processedRows = [];
    private readonly Dictionary<string, NodeId> _headerCellNodes = [with(StringComparer.Ordinal)];
    private Dictionary<TKey, MountedRowBinding>? _mountedRows;

    /// <summary>Typed column descriptors.</summary>
    public IReadOnlyList<ArcTableColumn<TRow>> Columns
    {
        get => _columns.Value;
        set => _columns.Value = value ?? [];
    }

    /// <summary>Source rows to filter, sort, and virtualize.</summary>
    public IReadOnlyList<TRow> Rows
    {
        get => _rows.Value;
        set => _rows.Value = value ?? [];
    }

    /// <summary>Alias for <see cref="Rows"/> for data-source compatibility.</summary>
    public IReadOnlyList<TRow> DataSource
    {
        get => Rows;
        set => Rows = value;
    }

    /// <summary>Stable key selector invoked for every row.</summary>
    public Func<TRow, TKey>? KeySelector { get; set; }

    /// <summary>Optional equality comparer for row keys.</summary>
    public IEqualityComparer<TKey>? KeyComparer { get; set; }

    /// <summary>Optional table-level row filter predicate combined with column filters.</summary>
    public Func<TRow, bool>? RowFilter
    {
        get => _rowFilter.Value;
        set => _rowFilter.Value = value;
    }

    /// <summary>Extra rows buffered above and below the visible viewport (default <c>3</c>).</summary>
    public int Overscan { get; set => field = Math.Max(0, value); } = 3;

    /// <summary>Callback raised when row selection changes.</summary>
    public Action<TKey?, TRow?>? OnSelectionChange { get; set; }

    /// <summary>Currently active sort column key, or <see langword="null"/> when unsorted.</summary>
    public string? SortColumnKey => _sortColumnKey.Value;

    /// <summary>Current 3-state sort direction.</summary>
    public ArcTableSortDirection SortDirection => _sortDirection.Value;

    /// <summary>Currently selected row key when <see cref="HasSelectedRow"/> is <see langword="true"/>.</summary>
    public TKey? SelectedRowKey { get; private set; }

    /// <summary>True when a row is currently selected.</summary>
    public bool HasSelectedRow { get; private set; }

    /// <summary>Filtered and sorted row snapshot currently displayed.</summary>
    public IReadOnlyList<TRow> ProcessedRows => _processedRows;

    /// <summary>Fixed header row container node.</summary>
    public NodeId HeaderRowNode { get; private set; } = NodeId.None;

    /// <summary>Virtualized body viewport node.</summary>
    public NodeId BodyViewportNode { get; private set; } = NodeId.None;

    /// <summary>Empty state node shown when <see cref="ProcessedRows"/> is empty.</summary>
    public NodeId EmptyNode { get; private set; } = NodeId.None;

    /// <summary>Underlying <see cref="VirtualListHost{TItem, TKey}"/> driving virtual windowing.</summary>
    public VirtualListHost<TRow, TKey>? VirtualList { get; private set; }

    /// <summary>Returns the header cell node for <paramref name="columnKey"/>, or <see cref="NodeId.None"/>.</summary>
    public NodeId GetHeaderCellNode(string columnKey)
        => columnKey is not null && _headerCellNodes.TryGetValue(columnKey, out var node) ? node : NodeId.None;

    /// <summary>Attempts to retrieve the mounted row node for a processed row index.</summary>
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
    public void SetSort(string? columnKey, ArcTableSortDirection direction)
    {
        var effectiveKey = direction == ArcTableSortDirection.None ? null : columnKey;
        var effectiveDir = effectiveKey is null ? ArcTableSortDirection.None : direction;

        ReactiveScheduler.Current.Batch(() =>
        {
            _sortColumnKey.Value = effectiveKey;
            _sortDirection.Value = effectiveDir;
        });

        OnSortChange?.Invoke(effectiveKey, effectiveDir);
    }

    /// <summary>Cycles sorting on a sortable column: <c>None -&gt; Ascending -&gt; Descending -&gt; None</c>.</summary>
    public void ToggleSort(string columnKey)
    {
        var cols = _columns.Peek();
        ArcTableColumn<TRow>? target = null;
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

        var currentKey = _sortColumnKey.Peek();
        var currentDir = _sortDirection.Peek();

        var nextDir = !string.Equals(currentKey, columnKey, StringComparison.Ordinal)
            ? ArcTableSortDirection.Ascending
            : currentDir switch
            {
                ArcTableSortDirection.None => ArcTableSortDirection.Ascending,
                ArcTableSortDirection.Ascending => ArcTableSortDirection.Descending,
                _ => ArcTableSortDirection.None
            };

        SetSort(nextDir == ArcTableSortDirection.None ? null : columnKey, nextDir);
    }

    /// <summary>Selects the row matching <paramref name="key"/>.</summary>
    public void SelectRow(TKey key)
    {
        SelectedRowKey = key;
        HasSelectedRow = true;
        _selectionRevision.Value = _selectionRevision.Peek() + 1;

        TRow? matched = default;
        var found = false;
        if (_mountedRows is not null && _mountedRows.TryGetValue(key, out var binding))
        {
            matched = binding.Row;
            found = true;
        }
        else if (KeySelector is { } keySel)
        {
            var cmp = KeyComparer ?? EqualityComparer<TKey>.Default;
            for (var i = 0; i < _processedRows.Count; i++)
            {
                var candidate = _processedRows[i];
                if (cmp.Equals(keySel(candidate), key))
                {
                    matched = candidate;
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                var rawRows = _rows.Peek();
                for (var i = 0; i < rawRows.Count; i++)
                {
                    var candidate = rawRows[i];
                    if (cmp.Equals(keySel(candidate), key))
                    {
                        matched = candidate;
                        break;
                    }
                }
            }
        }
        OnSelectionChange?.Invoke(key, matched);
    }

    /// <summary>Clears any active row selection.</summary>
    public void ClearSelection()
    {
        if (!HasSelectedRow) return;
        SelectedRowKey = default;
        HasSelectedRow = false;
        _selectionRevision.Value = _selectionRevision.Peek() + 1;
        OnSelectionChange?.Invoke(default, default);
    }

    /// <summary>Forces re-evaluation of filtering and sorting.</summary>
    public void RefreshData()
    {
        _dataRevision.Value = _dataRevision.Peek() + 1;
    }

    /// <summary>Scrolls the virtualized table body to bring <paramref name="processedRowIndex"/> into view.</summary>
    public void ScrollToRow(int processedRowIndex, ScrollAlignment alignment = ScrollAlignment.Start, bool animated = false)
        => VirtualList?.ScrollToIndex(processedRowIndex, alignment, animated);

    /// <summary>Synchronizes the underlying virtual window with the latest layout bounds.</summary>
    public void SyncWithLayout()
        => VirtualList?.SyncWithLayout();

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _columns.Attach(ref disposables);
        _rows.Attach(ref disposables);
        _rowFilter.Attach(ref disposables);
        _sortColumnKey.Attach(ref disposables);
        _sortDirection.Attach(ref disposables);
        _dataRevision.Attach(ref disposables);
        _selectionRevision.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        var scopeId = ArcTableStyles.StyleKey.ScopeId;
        var keyComparer = KeyComparer ?? EqualityComparer<TKey>.Default;

        _headerCellNodes.Clear();
        var mountedRows = new Dictionary<TKey, MountedRowBinding>(32, keyComparer);
        _mountedRows = mountedRows;

        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.List, name: "Data Table");

        // Observe ObservableCollection / INotifyCollectionChanged row mutations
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
            var next = _rows.Value as INotifyCollectionChanged;
            if (!ReferenceEquals(trackedNotify, next))
            {
                if (trackedNotify is not null) trackedNotify.CollectionChanged -= onSourceChanged;
                trackedNotify = next;
                if (trackedNotify is not null) trackedNotify.CollectionChanged += onSourceChanged;
            }
        }, scheduler));

        // 1. Header Row
        var headNode = ctx.CreateElement(ElementTag.Div, "ArcTableHead");
        StyleResolver.SetNodeScope(arena, headNode, scopeId);
        arena.ToggleClass(headNode, ClassHead, true);
        ctx.AttachChild(rootNode, headNode);
        HeaderRowNode = headNode;

        var headerColumnSignals = new Dictionary<string, Signal<ArcTableColumn<TRow>>>(8, StringComparer.Ordinal);
        disposables.Add(new ActionDisposable(() => headerColumnSignals.Clear()));

        _ = ReactiveSlotBindings.BindKeyedList<ArcTableColumn<TRow>, string>(
            arena,
            headNode,
            ref disposables,
            itemsGetter: () => _columns.Value,
            keySelector: static col => col.Key,
            mountItem: (col, _, ref hctx, parent, insertBefore, ref hdisp) =>
            {
                var colKey = col.Key;
                var colSignal = new Signal<ArcTableColumn<TRow>>(col, scheduler);
                headerColumnSignals[colKey] = colSignal;

                var th = hctx.CreateElement(col.IsSortable ? ElementTag.Button : ElementTag.Div, $"ArcTableTh:{colKey}");
                StyleResolver.SetNodeScope(arena, th, scopeId);
                arena.ToggleClass(th, ClassTh, true);

                hctx.AttachChild(parent, th, insertBefore);
                _headerCellNodes[colKey] = th;

                hdisp.Add(new ReactiveEffect(() =>
                {
                    if (!arena.IsAlive(th)) return;
                    var currentCol = colSignal.Value;
                    var activeKey = _sortColumnKey.Value;
                    var activeDir = _sortDirection.Value;
                    var isSorted = currentCol.IsSortable
                        && activeDir != ArcTableSortDirection.None
                        && string.Equals(activeKey, colKey, StringComparison.Ordinal);

                    arena.ToggleClass(th, ClassThSortable, currentCol.IsSortable);
                    arena.ToggleClass(th, ClassThRight, currentCol.AlignRight);
                    arena.ToggleClass(th, ClassThSorted, isSorted);
                    arena.SetTabIndex(th, currentCol.IsSortable ? 0 : null);
                    ApplyColumnLayout(arena, th, currentCol.Width);

                    var indicator = !currentCol.IsSortable
                        ? string.Empty
                        : isSorted
                            ? (activeDir == ArcTableSortDirection.Ascending ? " ▲" : " ▼")
                            : " ⇅";
                    arena.SetText(th, currentCol.Title + indicator);
                }, scheduler));

                arena.AddEventListener(th, EventKind.Click, _ =>
                {
                    if (colSignal.Peek().IsSortable)
                    {
                        ToggleSort(colKey);
                    }
                });
                arena.AddEventListener(th, EventKind.KeyDown, evt =>
                {
                    if (colSignal.Peek().IsSortable
                        && evt.KeyCode is ((ushort)VirtualKey.Enter) or ((ushort)VirtualKey.Space))
                    {
                        evt.PreventDefault();
                        ToggleSort(colKey);
                    }
                });

                hdisp.Add(new ActionDisposable(() =>
                {
                    if (_headerCellNodes.TryGetValue(colKey, out var cur) && cur == th)
                    {
                        _headerCellNodes.Remove(colKey);
                    }
                    if (headerColumnSignals.TryGetValue(colKey, out var curSig) && ReferenceEquals(curSig, colSignal))
                    {
                        headerColumnSignals.Remove(colKey);
                    }
                }));
            },
            updateItem: (updatedCol, _, _) =>
            {
                if (headerColumnSignals.TryGetValue(updatedCol.Key, out var sig))
                {
                    sig.Value = updatedCol;
                }
            },
            keyComparer: StringComparer.Ordinal,
            scheduler: scheduler);

        var divider = ctx.CreateElement(ElementTag.Div, "ArcTableHeadDivider");
        StyleResolver.SetNodeScope(arena, divider, scopeId);
        arena.ToggleClass(divider, ClassHeadDivider, true);
        ctx.AttachChild(rootNode, divider);

        // 2. Virtualized Scrollable Body
        var bodyNode = ctx.CreateElement(ElementTag.VirtualList, "ArcTableBody");
        StyleResolver.SetNodeScope(arena, bodyNode, scopeId);
        arena.ToggleClass(bodyNode, ClassBody, true);
        ctx.AttachChild(rootNode, bodyNode);
        BodyViewportNode = bodyNode;

        var emptyNode = ctx.CreateElement(ElementTag.Div, "ArcTableEmpty");
        StyleResolver.SetNodeScope(arena, emptyNode, scopeId);
        arena.ToggleClass(emptyNode, ClassEmpty, true);
        ctx.AttachChild(rootNode, emptyNode);
        EmptyNode = emptyNode;

        var initialRowHeight = ResolveRowHeight();
        var effectiveViewportHeight = float.IsFinite(ViewportHeight) && ViewportHeight > 0f ? ViewportHeight : 320f;

        TKey ResolveKey(TRow row)
        {
            if (KeySelector is not null)
            {
                return KeySelector(row);
            }
            throw new InvalidOperationException("ArcTable.KeySelector must be set when binding non-empty Rows.");
        }

        var virtualList = new VirtualListHost<TRow, TKey>(
            arena,
            bodyNode,
            ResolveKey,
            mountItem: (row, globalIndex, ref rctx, parent, insertBefore, ref rdisp) =>
            {
                var key = ResolveKey(row);
                var cols = _columns.Peek();
                var rowH = ResolveRowHeight();

                var rowNode = rctx.CreateElement(ElementTag.Div, $"ArcTableRow:{key}");
                StyleResolver.SetNodeScope(arena, rowNode, scopeId);
                arena.ToggleClass(rowNode, ClassRow, true);
                arena.ToggleClass(rowNode, ClassRowStriped, Striped && (globalIndex & 1) == 1);
                arena.ToggleClass(rowNode, ClassRowSelected, HasSelectedRow && keyComparer.Equals(SelectedRowKey!, key));

                ref var rowExt = ref LayoutStyleTable.Edit(arena, rowNode);
                rowExt.Height = LayoutLength.Px(rowH);
                rowExt.HasFlexShrink = true;
                rowExt.FlexShrink = 0f;

                rctx.AttachChild(parent, rowNode, insertBefore);

                var cellTexts = new NodeId[cols.Count];
                for (var c = 0; c < cols.Count; c++)
                {
                    var col = cols[c];
                    var cell = rctx.CreateElement(ElementTag.Div, $"ArcTableCell:{col.Key}");
                    StyleResolver.SetNodeScope(arena, cell, scopeId);
                    arena.ToggleClass(cell, ClassCell, true);
                    arena.ToggleClass(cell, ClassCellRight, col.AlignRight);
                    ApplyColumnLayout(arena, cell, col.Width);
                    rctx.AttachChild(rowNode, cell);

                    var text = rctx.CreateElement(ElementTag.Text, $"ArcTableCellText:{col.Key}");
                    StyleResolver.SetNodeScope(arena, text, scopeId);
                    arena.ToggleClass(text, ClassCellText, true);
                    arena.SetText(text, col.ValueSelector(row));
                    rctx.AttachChild(cell, text);
                    cellTexts[c] = text;
                }

                var binding = new MountedRowBinding(rowNode, cellTexts, row, globalIndex);
                mountedRows[key] = binding;

                void HandleRowClick(RoutedEvent _)
                {
                    SelectRow(key);
                    OnRowClick?.Invoke(binding.Row, binding.Index);
                }

                arena.AddEventListener(rowNode, EventKind.Click, HandleRowClick);
                rdisp.Add(new ActionDisposable(() =>
                {
                    if (arena.IsAlive(rowNode))
                    {
                        arena.RemoveEventListener(rowNode, EventKind.Click, HandleRowClick);
                    }
                    if (mountedRows.TryGetValue(key, out var cur) && ReferenceEquals(cur, binding))
                    {
                        mountedRows.Remove(key);
                    }
                }));
            },
            options: new VirtualListOptions
            {
                FixedItemHeight = initialRowHeight,
                Overscan = Overscan,
                FallbackViewportHeight = effectiveViewportHeight
            },
            updateItem: (row, globalIndex, _) =>
            {
                var key = ResolveKey(row);
                if (!mountedRows.TryGetValue(key, out var binding)) return;
                binding.Row = row;
                binding.Index = globalIndex;

                if (arena.IsAlive(binding.RowNode))
                {
                    arena.ToggleClass(binding.RowNode, ClassRowStriped, Striped && (globalIndex & 1) == 1);
                    arena.ToggleClass(binding.RowNode, ClassRowSelected, HasSelectedRow && keyComparer.Equals(SelectedRowKey!, key));
                }

                var cols = _columns.Peek();
                var limit = Math.Min(cols.Count, binding.CellTextNodes.Length);
                for (var c = 0; c < limit; c++)
                {
                    var textNode = binding.CellTextNodes[c];
                    if (arena.IsAlive(textNode))
                    {
                        arena.SetText(textNode, cols[c].ValueSelector(row));
                    }
                }
            },
            scheduler: scheduler,
            keyComparer: keyComparer);

        VirtualList = virtualList;
        disposables.Add(new ActionDisposable(() =>
        {
            VirtualList = null;
            _mountedRows = null;
            mountedRows.Clear();
            _headerCellNodes.Clear();
            virtualList.Dispose();
        }));

        // React to ViewportHeight & ScrollOffset changes
        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(bodyNode)) return;
            var vh = float.IsFinite(ViewportHeight) && ViewportHeight > 0f ? ViewportHeight : 320f;
            var hasRows = _processedRows.Count > 0;
            ref var bExt = ref LayoutStyleTable.Edit(arena, bodyNode);
            bExt.Height = hasRows ? LayoutLength.Px(vh) : LayoutLength.Px(0f);
            bExt.HasFlexShrink = true;
            bExt.FlexShrink = 0f;
            arena.MarkDirty(bodyNode, DirtyFlags.Layout);
            virtualList.UpdateViewportHeight(vh);

            var offset = float.IsFinite(ScrollOffset) ? MathF.Max(0f, ScrollOffset) : 0f;
            _ = virtualList.ScrollController.ScrollTo(0f, offset, animated: false);
        }, scheduler));

        // React to data / sort / filter / empty state / compact changes
        IReadOnlyList<ArcTableColumn<TRow>>? lastMountedCols = null;
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = _dataRevision.Value;
            var cols = _columns.Value;
            var src = _rows.Value;
            var tableFilter = _rowFilter.Value;
            var sortKey = _sortColumnKey.Value;
            var sortDir = _sortDirection.Value;
            var emptyLabel = EmptyText;
            var isCompact = Compact;
            var isStriped = Striped;

            RebuildProcessedRows(src, cols, tableFilter, sortKey, sortDir);

            var hasRows = _processedRows.Count > 0;
            if (arena.IsAlive(emptyNode))
            {
                arena.SetText(emptyNode, hasRows ? string.Empty : (string.IsNullOrEmpty(emptyLabel) ? "No data" : emptyLabel));
                ref var eExt = ref LayoutStyleTable.Edit(arena, emptyNode);
                eExt.Height = hasRows ? LayoutLength.Px(0f) : LayoutLength.Auto;
                eExt.MinHeight = hasRows ? LayoutLength.Px(0f) : LayoutLength.Px(72f);
                arena.MarkDirty(emptyNode, DirtyFlags.Layout);
            }

            if (arena.IsAlive(bodyNode))
            {
                var vh = float.IsFinite(ViewportHeight) && ViewportHeight > 0f ? ViewportHeight : 320f;
                ref var bExt = ref LayoutStyleTable.Edit(arena, bodyNode);
                bExt.Height = hasRows ? LayoutLength.Px(vh) : LayoutLength.Px(0f);
                arena.MarkDirty(bodyNode, DirtyFlags.Layout);
            }

            var rowH = isCompact ? 32f : ResolveRowHeight();
            virtualList.UpdateFixedItemHeight(rowH);

            var restoreOffsetY = 0f;
            if (!ReferenceEquals(lastMountedCols, cols))
            {
                if (lastMountedCols is not null)
                {
                    // Emptying the list forces every row to rebuild its cells, but it also clamps the scroll offset to 0.
                    restoreOffsetY = virtualList.ScrollController.ScrollOffsetY;
                    virtualList.SetItems([]);
                }
                lastMountedCols = cols;
            }

            virtualList.SetItems(_processedRows);
            if (restoreOffsetY > 0f)
            {
                _ = virtualList.ScrollController.ScrollTo(virtualList.ScrollController.ScrollOffsetX, restoreOffsetY, animated: false);
            }

            foreach (var entry in mountedRows.Values)
            {
                if (!arena.IsAlive(entry.RowNode)) continue;
                arena.ToggleClass(entry.RowNode, ClassRowStriped, isStriped && (entry.Index & 1) == 1);
                ref var rExt = ref LayoutStyleTable.Edit(arena, entry.RowNode);
                rExt.Height = LayoutLength.Px(rowH);
            }
        }, scheduler));

        // React to selection / striping updates without full rebuild
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = _selectionRevision.Value;
            var isStriped = Striped;
            foreach (var kv in mountedRows)
            {
                var rowNode = kv.Value.RowNode;
                if (!arena.IsAlive(rowNode)) continue;
                arena.ToggleClass(rowNode, ClassRowStriped, isStriped && (kv.Value.Index & 1) == 1);
                arena.ToggleClass(rowNode, ClassRowSelected, HasSelectedRow && keyComparer.Equals(SelectedRowKey!, kv.Key));
            }
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcTableToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        ReapplyDynamicLayoutOverrides(arena);
    }

    private void ReapplyDynamicLayoutOverrides(NodeArena arena)
    {
        var hasRows = _processedRows.Count > 0;
        var vh = float.IsFinite(ViewportHeight) && ViewportHeight > 0f ? ViewportHeight : 320f;
        var rowH = ResolveRowHeight();

        if (!BodyViewportNode.IsNone && arena.IsAlive(BodyViewportNode))
        {
            ref var bExt = ref LayoutStyleTable.Edit(arena, BodyViewportNode);
            bExt.Height = hasRows ? LayoutLength.Px(vh) : LayoutLength.Px(0f);
            bExt.HasFlexShrink = true;
            bExt.FlexShrink = 0f;
            arena.MarkDirty(BodyViewportNode, DirtyFlags.Layout);
        }

        if (!EmptyNode.IsNone && arena.IsAlive(EmptyNode))
        {
            ref var eExt = ref LayoutStyleTable.Edit(arena, EmptyNode);
            eExt.Height = hasRows ? LayoutLength.Px(0f) : LayoutLength.Auto;
            eExt.MinHeight = hasRows ? LayoutLength.Px(0f) : LayoutLength.Px(72f);
            arena.MarkDirty(EmptyNode, DirtyFlags.Layout);
        }

        var cols = _columns.Peek();
        for (var c = 0; c < cols.Count; c++)
        {
            var col = cols[c];
            if (_headerCellNodes.TryGetValue(col.Key, out var th) && arena.IsAlive(th))
            {
                ApplyColumnLayout(arena, th, col.Width);
            }
        }

        if (_mountedRows is not null)
        {
            foreach (var binding in _mountedRows.Values)
            {
                if (!arena.IsAlive(binding.RowNode)) continue;
                ref var rowExt = ref LayoutStyleTable.Edit(arena, binding.RowNode);
                rowExt.Height = LayoutLength.Px(rowH);
                rowExt.HasFlexShrink = true;
                rowExt.FlexShrink = 0f;

                var child = arena.GetTopology(binding.RowNode).FirstChild;
                var colIdx = 0;
                while (!child.IsNone && colIdx < cols.Count)
                {
                    if (arena.IsAlive(child))
                    {
                        ApplyColumnLayout(arena, child, cols[colIdx].Width);
                    }
                    child = arena.GetTopology(child).NextSibling;
                    colIdx++;
                }
            }
        }
    }

    private float ResolveRowHeight()
    {
        if (Compact) return 32f;
        return CurrentArcToken.TableRowHeight;
    }

    private void RebuildProcessedRows(
        IReadOnlyList<TRow> source,
        IReadOnlyList<ArcTableColumn<TRow>> cols,
        Func<TRow, bool>? tableFilter,
        string? sortKey,
        ArcTableSortDirection sortDir)
    {
        _processedRows.Clear();
        for (var i = 0; i < source.Count; i++)
        {
            var item = source[i];
            if (tableFilter is not null && !tableFilter(item)) continue;

            var matched = true;
            for (var c = 0; c < cols.Count; c++)
            {
                var col = cols[c];
                if (col.FilterEnabled && col.FilterPredicate is not null && !col.FilterPredicate(item))
                {
                    matched = false;
                    break;
                }
            }

            if (matched)
            {
                _processedRows.Add(item);
            }
        }

        if (sortDir != ArcTableSortDirection.None && !string.IsNullOrEmpty(sortKey) && _processedRows.Count > 1)
        {
            IComparer<TRow>? comparer = null;
            for (var c = 0; c < cols.Count; c++)
            {
                if (string.Equals(cols[c].Key, sortKey, StringComparison.Ordinal))
                {
                    comparer = cols[c].Comparer;
                    break;
                }
            }

            if (comparer is not null)
            {
                if (sortDir == ArcTableSortDirection.Ascending)
                {
                    _processedRows.Sort(comparer);
                }
                else
                {
                    _processedRows.Sort((a, b) => -comparer.Compare(a, b));
                }
            }
        }
    }

    private static void ApplyColumnLayout(NodeArena arena, NodeId node, float width)
    {
        if (width > 0f && float.IsFinite(width))
        {
            arena.ToggleClass(node, ClassColFlex, false);
            ref var ext = ref LayoutStyleTable.Edit(arena, node);
            ext.Width = LayoutLength.Px(width);
            ext.HasFlexShrink = true;
            ext.FlexShrink = 0f;
        }
        else
        {
            arena.ToggleClass(node, ClassColFlex, true);
            ref var ext = ref LayoutStyleTable.Edit(arena, node);
            ext.Width = LayoutLength.Auto;
            ext.HasFlexShrink = false;
            ext.FlexShrink = 1f;
        }
        arena.MarkDirty(node, DirtyFlags.Style | DirtyFlags.Layout | DirtyFlags.Paint);
    }
}

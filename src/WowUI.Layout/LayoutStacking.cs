using System.Buffers;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.Layout;

/// <summary>
/// Pure C# zero-allocation CSS 2.2 Appendix E / CSS Flexbox §5.4 stacking-order resolver and
/// stacking-aware hit-testing engine. Correctly honors <c>z-index</c>, nested stacking contexts,
/// <c>z-index: auto</c> positioned layers, flex <c>order</c>, and overflowing <c>absolute</c>/<c>fixed</c> subtrees.
/// </summary>
public static class LayoutStacking
{
    private readonly struct OrderedChild(NodeId Node, int Order, int SourceIndex)
    {
        public readonly NodeId Node = Node;
        public readonly int Order = Order;
        public readonly int SourceIndex = SourceIndex;
    }

    private readonly struct OrderedChildComparer : IComparer<OrderedChild>
    {
        public int Compare(OrderedChild x, OrderedChild y)
        {
            var cmp = x.Order.CompareTo(y.Order);
            return cmp != 0 ? cmp : x.SourceIndex.CompareTo(y.SourceIndex);
        }
    }

    private readonly struct ZContextEntry(NodeId Node, int ZIndex, int Sequence)
    {
        public readonly NodeId Node = Node;
        public readonly int ZIndex = ZIndex;
        public readonly int Sequence = Sequence;
    }

    private readonly struct ZContextComparer : IComparer<ZContextEntry>
    {
        public int Compare(ZContextEntry x, ZContextEntry y)
        {
            var cmp = x.ZIndex.CompareTo(y.ZIndex);
            return cmp != 0 ? cmp : x.Sequence.CompareTo(y.Sequence);
        }
    }

    private readonly struct PositionedEntry(NodeId Node, bool IsStackingContext)
    {
        public readonly NodeId Node = Node;
        public readonly bool IsStackingContext = IsStackingContext;
    }

    private readonly struct HitZContextEntry(NodeId Node, int ZIndex, int Sequence, float InX, float InY, bool ClippedOut)
    {
        public readonly NodeId Node = Node;
        public readonly int ZIndex = ZIndex;
        public readonly int Sequence = Sequence;
        public readonly float InX = InX;
        public readonly float InY = InY;
        public readonly bool ClippedOut = ClippedOut;
    }

    private readonly struct HitZContextComparer : IComparer<HitZContextEntry>
    {
        public int Compare(HitZContextEntry x, HitZContextEntry y)
        {
            var cmp = x.ZIndex.CompareTo(y.ZIndex);
            return cmp != 0 ? cmp : x.Sequence.CompareTo(y.Sequence);
        }
    }

    private readonly struct HitPositionedEntry(NodeId Node, bool IsStackingContext, float InX, float InY, bool ClippedOut)
    {
        public readonly NodeId Node = Node;
        public readonly bool IsStackingContext = IsStackingContext;
        public readonly float InX = InX;
        public readonly float InY = InY;
        public readonly bool ClippedOut = ClippedOut;
    }

    /// <summary>Lightweight ArrayPool-backed unmanaged value buffer (zero steady-state GC allocation).</summary>
    private struct PooledBuffer<T> : IDisposable where T : unmanaged
    {
        private T[]? _array;

        public int Count { get; private set; }
        public readonly Span<T> Span => _array is null ? [] : _array.AsSpan(0, Count);
        public readonly T this[int index] => _array![index];

        public void Add(T item)
        {
            if (_array is null)
            {
                _array = ArrayPool<T>.Shared.Rent(16);
            }
            else if (Count >= _array.Length)
            {
                var next = ArrayPool<T>.Shared.Rent(_array.Length * 2);
                _array.AsSpan(0, Count).CopyTo(next);
                ArrayPool<T>.Shared.Return(_array, clearArray: false);
                _array = next;
            }
            _array[Count++] = item;
        }

        public void Dispose()
        {
            if (_array is not null)
            {
                ArrayPool<T>.Shared.Return(_array, clearArray: false);
                _array = null;
                Count = 0;
            }
        }
    }

    /// <summary>
    /// Returns true if <paramref name="node"/> establishes a CSS stacking context
    /// (the root node, or any node with an explicit non-auto <c>z-index</c> per CSS 2.2 Appendix E &amp; CSS Flexbox §5.4).
    /// </summary>
    public static bool CreatesStackingContext(NodeArena arena, NodeId node, bool isRoot = false)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (!arena.IsAlive(node)) return false;
        if (isRoot) return true;
        if (!LayoutStyleTable.TryGetTable(arena, out var extTable) || extTable is null) return false;
        return extTable.GetUnchecked(node).HasZIndex;
    }

    /// <summary>
    /// Appends all alive nodes in the subtree rooted at <paramref name="root"/> into <paramref name="destination"/>
    /// in CSS 2.2 Appendix E paint order (back-to-front: index 0 is bottommost, last index is topmost).
    /// </summary>
    public static void CollectPaintOrder(NodeArena arena, NodeId root, List<NodeId> destination)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(destination);
        if (!arena.IsAlive(root)) return;

        LayoutStyleTable.TryGetTable(arena, out var extTable);
        var paintOrder = new PooledBuffer<NodeId>();
        var anyClipOrScroll = false;
        try
        {
            CollectStackingContext(arena, extTable, root, ref paintOrder, ref anyClipOrScroll);
            for (var i = 0; i < paintOrder.Count; i++)
            {
                destination.Add(paintOrder[i]);
            }
        }
        finally
        {
            paintOrder.Dispose();
        }
    }

    /// <summary>
    /// Performs CSS stacking-order-aware hit-testing at logical coordinates (<paramref name="x"/>, <paramref name="y"/>),
    /// returning the topmost alive node (reverse CSS paint order) whose <see cref="NodeBoxModel.BorderBox"/> contains
    /// the point. Honors ancestor <c>overflow: hidden | scroll</c> padding-box clip rects (including inner border radius),
    /// ancestor scroll offsets (including nested scroll containers), and <c>position: fixed</c> subtrees escaping scroll.
    /// </summary>
    public static NodeId HitTest(NodeArena arena, NodeId root, float x, float y)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (!arena.IsAlive(root)) return NodeId.None;

        // Zero-allocation fast path when no extended positioning, z-index, overflow, flex order, or compositor transform exists.
        var hasExtTable = LayoutStyleTable.TryGetTable(arena, out var extTable) && extTable is not null;
        var hasCompositorTransforms = StyleResolver.HasAnyCompositorTransforms(arena);
        var hasVisibilityHidden = StyleResolver.HasAnyVisibilityHidden(arena);
        if (!hasExtTable && !hasCompositorTransforms && !hasVisibilityHidden)
        {
            return arena.HitTest(root, x, y);
        }

        return HitTestStackingContext(
            arena,
            extTable,
            root,
            contextRoot: root,
            viewportX: x,
            viewportY: y,
            inX: x,
            inY: y,
            clippedOut: false,
            hasCompositorTransforms,
            hasVisibilityHidden);
    }

    /// <summary>
    /// Collects all hit nodes at logical viewport coordinates (<paramref name="x"/>, <paramref name="y"/>) ordered from
    /// topmost (index 0, front-most painted hit) to bottommost (deepest ancestor/background container).
    /// Clears <paramref name="results"/> before populating.
    /// </summary>
    public static void HitTestStack(
        NodeArena arena,
        NodeId root,
        float x,
        float y,
        List<NodeId> results,
        bool includeHitTestInvisible = false,
        NodeId excludedSubtreeRoot = default)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(results);
        results.Clear();

        if (!arena.IsAlive(root) || (!excludedSubtreeRoot.IsNone && root == excludedSubtreeRoot))
        {
            return;
        }

        var hasExtTable = LayoutStyleTable.TryGetTable(arena, out var extTable) && extTable is not null;
        var hasCompositorTransforms = StyleResolver.HasAnyCompositorTransforms(arena);
        var hasVisibilityHidden = StyleResolver.HasAnyVisibilityHidden(arena);
        if (!hasExtTable && !hasCompositorTransforms && !hasVisibilityHidden)
        {
            HitTestStackSimple(arena, root, x, y, results, includeHitTestInvisible, excludedSubtreeRoot);
            return;
        }

        CollectHitTestStackingContext(
            arena,
            extTable,
            root,
            contextRoot: root,
            viewportX: x,
            viewportY: y,
            inX: x,
            inY: y,
            clippedOut: false,
            hasCompositorTransforms,
            hasVisibilityHidden,
            includeHitTestInvisible,
            excludedSubtreeRoot,
            results);
    }

    /// <summary>
    /// Collects every alive node under <paramref name="root"/> hit at logical coordinates (<paramref name="x"/>, <paramref name="y"/>),
    /// respecting ancestor overflow clip rects, scroll offsets, and <c>position: fixed</c> scroll escape,
    /// ordered from topmost to bottommost (reverse CSS paint order).
    /// </summary>
    public static void HitTestAll(NodeArena arena, NodeId root, float x, float y, List<NodeId> destination)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(destination);
        if (!arena.IsAlive(root)) return;

        LayoutStyleTable.TryGetTable(arena, out var extTable);
        var paintOrder = new PooledBuffer<NodeId>();
        var anyClipScrollOrTransform = false;
        try
        {
            CollectStackingContext(arena, extTable, root, ref paintOrder, ref anyClipScrollOrTransform);
            for (var i = paintOrder.Count - 1; i >= 0; i--)
            {
                var candidate = paintOrder[i];
                if (IsIgnoredForHitTest(arena, root, candidate) || StyleResolver.IsVisibilityHidden(arena, candidate))
                {
                    continue;
                }
                if (!anyClipScrollOrTransform)
                {
                    if (arena.GetBoxModel(candidate).BorderBox.Contains(x, y))
                    {
                        destination.Add(candidate);
                    }
                }
                else if (TestPointHitsNode(arena, extTable, root, candidate, x, y))
                {
                    destination.Add(candidate);
                }
            }
        }
        finally
        {
            paintOrder.Dispose();
        }
    }

    private static bool IsIgnoredForHitTest(NodeArena arena, NodeId root, NodeId candidate)
    {
        var current = candidate;
        while (!current.IsNone && arena.IsAlive(current))
        {
            if ((arena.GetBoundaries(current) & NodeBoundaryFlags.IgnoreHitTest) != 0)
            {
                return true;
            }
            if (current == root)
            {
                break;
            }
            current = arena.GetTopology(current).Parent;
        }
        return false;
    }

    private static bool TestPointHitsNode(
        NodeArena arena,
        LayoutStyleTable? extTable,
        NodeId root,
        NodeId candidate,
        float x,
        float y)
    {
        Span<NodeId> stackChain = stackalloc NodeId[64];
        NodeId[]? rentedChain = null;
        try
        {
            var count = 0;
            var current = candidate;
            while (!current.IsNone && arena.IsAlive(current))
            {
                if (rentedChain is null)
                {
                    if (count < stackChain.Length)
                    {
                        stackChain[count++] = current;
                    }
                    else
                    {
                        rentedChain = ArrayPool<NodeId>.Shared.Rent(stackChain.Length * 2);
                        stackChain.CopyTo(rentedChain);
                        rentedChain[count++] = current;
                    }
                }
                else
                {
                    if (count >= rentedChain.Length)
                    {
                        var next = ArrayPool<NodeId>.Shared.Rent(rentedChain.Length * 2);
                        rentedChain.AsSpan(0, count).CopyTo(next);
                        ArrayPool<NodeId>.Shared.Return(rentedChain, clearArray: false);
                        rentedChain = next;
                    }
                    rentedChain[count++] = current;
                }

                // position: fixed anchors to the viewport, escaping all ancestor clip rects and scroll offsets
                // for both the fixed element itself and its entire descendant subtree.
                if (extTable is not null && extTable.GetUnchecked(current).Position == PositionType.Fixed)
                {
                    break;
                }

                if (current == root)
                {
                    break;
                }

                current = arena.GetTopology(current).Parent;
            }

            var chain = rentedChain is not null ? rentedChain.AsSpan(0, count) : stackChain[..count];
            var localX = x;
            var localY = y;

            // Walk top-down across strict ancestors, undoing visual translations, checking each clipping
            // container in its own layout space, and translating into its scrolled content space for descendants.
            for (var i = count - 1; i >= 1; i--)
            {
                var ancestor = chain[i];
                ref var ancVisual = ref arena.GetVisualStyle(ancestor);
                localX -= ancVisual.TranslateX;
                localY -= ancVisual.TranslateY;
                if (StyleResolver.TryGetCompositorTransform(arena, ancestor, out var ancTr) && !ancTr.IsIdentity)
                {
                    if (!TryInverseTransformPoint(arena.GetBoxModel(ancestor).BorderBox, in ancTr, ref localX, ref localY))
                    {
                        return false;
                    }
                }

                if (extTable is not null)
                {
                    var ancExt = extTable.GetUnchecked(ancestor);
                    if (ancExt.Position == PositionType.Sticky)
                    {
                        ComputeStickyOffset(arena, ancestor, in ancExt, in arena.GetBoxModel(ancestor).BorderBox, out var ancStickyDx, out var ancStickyDy);
                        localX -= ancStickyDx;
                        localY -= ancStickyDy;
                    }

                    if (ancExt.ClipsOverflow)
                    {
                        if (extTable.TryGetClipRectUnchecked(arena, ancestor, out var clipRect, out var innerRadius)
                            && !ContainsRoundedRect(clipRect, innerRadius, localX, localY))
                        {
                            return false;
                        }
                    }

                    if (ancExt.IsScrollContainer)
                    {
                        var scroll = extTable.GetEffectiveScrollUnchecked(ancestor);
                        localX += scroll.ScrollOffsetX;
                        localY += scroll.ScrollOffsetY;
                    }
                }
            }

            ref var candVisual = ref arena.GetVisualStyle(candidate);
            localX -= candVisual.TranslateX;
            localY -= candVisual.TranslateY;
            var candBox = arena.GetBoxModel(candidate).BorderBox;
            if (extTable is not null)
            {
                var candExt = extTable.GetUnchecked(candidate);
                if (candExt.Position == PositionType.Sticky)
                {
                    ComputeStickyOffset(arena, candidate, in candExt, in candBox, out var candStickyDx, out var candStickyDy);
                    localX -= candStickyDx;
                    localY -= candStickyDy;
                }
            }
            if (StyleResolver.TryGetCompositorTransform(arena, candidate, out var candTr) && !candTr.IsIdentity)
            {
                if (!TryInverseTransformPoint(candBox, in candTr, ref localX, ref localY))
                {
                    return false;
                }
            }
            return candBox.Contains(localX, localY);
        }
        finally
        {
            if (rentedChain is not null)
            {
                ArrayPool<NodeId>.Shared.Return(rentedChain, clearArray: false);
            }
        }
    }

    private static bool TryInverseTransformPoint(
        in LayoutRect bounds,
        in NodeCompositorTransform transform,
        ref float x,
        ref float y)
    {
        var pivotX = bounds.X + (bounds.Width * transform.OriginXRatio);
        var pivotY = bounds.Y + (bounds.Height * transform.OriginYRatio);
        var m = System.Numerics.Matrix3x2.CreateTranslation(-pivotX, -pivotY)
            * transform.ToMatrix3x2()
            * System.Numerics.Matrix3x2.CreateTranslation(pivotX, pivotY);
        if (!System.Numerics.Matrix3x2.Invert(m, out var inv))
        {
            return false;
        }
        var pt = System.Numerics.Vector2.Transform(new System.Numerics.Vector2(x, y), inv);
        x = pt.X;
        y = pt.Y;
        return true;
    }

    private static bool ContainsRoundedRect(LayoutRect rect, float radius, float x, float y)
    {
        if (!rect.Contains(x, y)) return false;
        if (radius <= 0f) return true;

        var r = MathF.Min(radius, MathF.Min(rect.Width, rect.Height) * 0.5f);
        var innerLeft = rect.X + r;
        var innerRight = rect.Right - r;
        var innerTop = rect.Y + r;
        var innerBottom = rect.Bottom - r;

        float cx;
        if (x < innerLeft) cx = innerLeft;
        else if (x > innerRight) cx = innerRight;
        else return true;

        float cy;
        if (y < innerTop) cy = innerTop;
        else if (y > innerBottom) cy = innerBottom;
        else return true;

        var dx = x - cx;
        var dy = y - cy;
        return (dx * dx) + (dy * dy) <= (r * r) + 0.001f;
    }

    private static void CollectStackingContext(
        NodeArena arena,
        LayoutStyleTable? extTable,
        NodeId contextRoot,
        ref PooledBuffer<NodeId> output,
        ref bool anyClipOrScroll)
    {
        if (!arena.IsAlive(contextRoot)) return;
        if (extTable is not null && extTable.IsDisplayNone(contextRoot)) return;

        if (extTable is not null && extTable.GetUnchecked(contextRoot).ClipsOverflow)
        {
            anyClipOrScroll = true;
        }
        else
        {
            ref var rootVis = ref arena.GetVisualStyle(contextRoot);
            if (rootVis.TranslateX != 0f || rootVis.TranslateY != 0f)
            {
                anyClipOrScroll = true;
            }
        }

        // Layer 1: Background & borders of the stacking context root itself.
        output.Add(contextRoot);

        var top = arena.GetTopology(contextRoot);
        if (top.ChildCount == 0)
        {
            return;
        }

        var negativeContexts = new PooledBuffer<ZContextEntry>();
        var normalFlow = new PooledBuffer<NodeId>();
        var positionedAndZero = new PooledBuffer<PositionedEntry>();
        var positiveContexts = new PooledBuffer<ZContextEntry>();

        try
        {
            var seq = 0;
            WalkNonContextDescendants(
                arena,
                extTable,
                contextRoot,
                inPositionedLayer: false,
                ref seq,
                ref negativeContexts,
                ref normalFlow,
                ref positionedAndZero,
                ref positiveContexts,
                ref anyClipOrScroll);

            // Layer 2: Child stacking contexts with negative z-index (sorted ascending, ties by tree order).
            if (negativeContexts.Count > 1)
            {
                negativeContexts.Span.Sort(default(ZContextComparer));
            }
            for (var i = 0; i < negativeContexts.Count; i++)
            {
                CollectStackingContext(arena, extTable, negativeContexts[i].Node, ref output, ref anyClipOrScroll);
            }

            // Layer 3: In-flow non-positioned descendants in tree / flex-order order.
            for (var i = 0; i < normalFlow.Count; i++)
            {
                output.Add(normalFlow[i]);
            }

            // Layer 4: Positioned z-index: auto descendants and z-index: 0 stacking contexts in tree order.
            for (var i = 0; i < positionedAndZero.Count; i++)
            {
                var entry = positionedAndZero[i];
                if (entry.IsStackingContext)
                {
                    CollectStackingContext(arena, extTable, entry.Node, ref output, ref anyClipOrScroll);
                }
                else
                {
                    output.Add(entry.Node);
                }
            }

            // Layer 5: Child stacking contexts with positive z-index (sorted ascending, ties by tree order).
            if (positiveContexts.Count > 1)
            {
                positiveContexts.Span.Sort(default(ZContextComparer));
            }
            for (var i = 0; i < positiveContexts.Count; i++)
            {
                CollectStackingContext(arena, extTable, positiveContexts[i].Node, ref output, ref anyClipOrScroll);
            }
        }
        finally
        {
            negativeContexts.Dispose();
            normalFlow.Dispose();
            positionedAndZero.Dispose();
            positiveContexts.Dispose();
        }
    }

    private static void WalkNonContextDescendants(
        NodeArena arena,
        LayoutStyleTable? extTable,
        NodeId parent,
        bool inPositionedLayer,
        ref int seq,
        ref PooledBuffer<ZContextEntry> negativeContexts,
        ref PooledBuffer<NodeId> normalFlow,
        ref PooledBuffer<PositionedEntry> positionedAndZero,
        ref PooledBuffer<ZContextEntry> positiveContexts,
        ref bool anyClipOrScroll)
    {
        var top = arena.GetTopology(parent);
        if (top.ChildCount == 0)
        {
            return;
        }

        // Check whether children have non-monotonic CSS `order`; avoid renting/sorting in the common all-zero case.
        var needsOrderSort = false;
        if (extTable is not null && top.ChildCount > 1)
        {
            var prevOrder = int.MinValue;
            var scan = top.FirstChild;
            var index = 0;
            while (!scan.IsNone)
            {
                var order = extTable.GetUnchecked(scan).Order;
                if (index > 0 && order < prevOrder)
                {
                    needsOrderSort = true;
                    break;
                }
                prevOrder = order;
                index++;
                scan = arena.GetTopology(scan).NextSibling;
            }
        }

        if (!needsOrderSort)
        {
            var child = top.FirstChild;
            while (!child.IsNone)
            {
                VisitChild(
                    arena,
                    extTable,
                    child,
                    inPositionedLayer,
                    ref seq,
                    ref negativeContexts,
                    ref normalFlow,
                    ref positionedAndZero,
                    ref positiveContexts,
                    ref anyClipOrScroll);
                child = arena.GetTopology(child).NextSibling;
            }
            return;
        }

        var ordered = ArrayPool<OrderedChild>.Shared.Rent(top.ChildCount);
        try
        {
            var count = 0;
            var child = top.FirstChild;
            while (!child.IsNone && count < top.ChildCount)
            {
                var order = extTable!.GetUnchecked(child).Order;
                ordered[count] = new OrderedChild(child, order, count);
                count++;
                child = arena.GetTopology(child).NextSibling;
            }

            ordered.AsSpan(0, count).Sort(default(OrderedChildComparer));

            for (var i = 0; i < count; i++)
            {
                VisitChild(
                    arena,
                    extTable,
                    ordered[i].Node,
                    inPositionedLayer,
                    ref seq,
                    ref negativeContexts,
                    ref normalFlow,
                    ref positionedAndZero,
                    ref positiveContexts,
                    ref anyClipOrScroll);
            }
        }
        finally
        {
            ArrayPool<OrderedChild>.Shared.Return(ordered, clearArray: false);
        }
    }

    private static void VisitChild(
        NodeArena arena,
        LayoutStyleTable? extTable,
        NodeId child,
        bool inPositionedLayer,
        ref int seq,
        ref PooledBuffer<ZContextEntry> negativeContexts,
        ref PooledBuffer<NodeId> normalFlow,
        ref PooledBuffer<PositionedEntry> positionedAndZero,
        ref PooledBuffer<ZContextEntry> positiveContexts,
        ref bool anyClipOrScroll)
    {
        if (!arena.IsAlive(child)) return;

        var ext = extTable is not null ? extTable.GetUnchecked(child) : default;
        if (ext.Display == LayoutDisplayMode.None) return;
        if (ext.ClipsOverflow)
        {
            anyClipOrScroll = true;
        }
        else
        {
            ref var childVis = ref arena.GetVisualStyle(child);
            if (childVis.TranslateX != 0f || childVis.TranslateY != 0f)
            {
                anyClipOrScroll = true;
            }
        }

        if (ext.HasZIndex)
        {
            // Explicit z-index establishes a nested stacking context; do not flatten its children into the parent context.
            if (ext.ZIndex < 0)
            {
                negativeContexts.Add(new ZContextEntry(child, ext.ZIndex, seq++));
            }
            else if (ext.ZIndex == 0)
            {
                positionedAndZero.Add(new PositionedEntry(child, IsStackingContext: true));
                seq++;
            }
            else
            {
                positiveContexts.Add(new ZContextEntry(child, ext.ZIndex, seq++));
            }
            return;
        }

        if (ext.Position != PositionType.Static)
        {
            // Positioned element with z-index: auto paints in Layer 4 without trapping its explicit z-index descendants.
            positionedAndZero.Add(new PositionedEntry(child, IsStackingContext: false));
            seq++;
            WalkNonContextDescendants(
                arena,
                extTable,
                child,
                inPositionedLayer: true,
                ref seq,
                ref negativeContexts,
                ref normalFlow,
                ref positionedAndZero,
                ref positiveContexts,
                ref anyClipOrScroll);
            return;
        }

        if (inPositionedLayer)
        {
            positionedAndZero.Add(new PositionedEntry(child, IsStackingContext: false));
            seq++;
        }
        else
        {
            normalFlow.Add(child);
            seq++;
        }

        WalkNonContextDescendants(
            arena,
            extTable,
            child,
            inPositionedLayer,
            ref seq,
            ref negativeContexts,
            ref normalFlow,
            ref positionedAndZero,
            ref positiveContexts,
            ref anyClipOrScroll);
    }

    private static NodeId HitTestStackingContext(
        NodeArena arena,
        LayoutStyleTable? extTable,
        NodeId root,
        NodeId contextRoot,
        float viewportX,
        float viewportY,
        float inX,
        float inY,
        bool clippedOut,
        bool hasCompositorTransforms,
        bool hasVisibilityHidden)
    {
        if (!arena.IsAlive(contextRoot)) return NodeId.None;
        if ((arena.GetBoundaries(contextRoot) & NodeBoundaryFlags.IgnoreHitTest) != 0) return NodeId.None;

        var ext = extTable is not null ? extTable.GetUnchecked(contextRoot) : default;
        if (ext.Display == LayoutDisplayMode.None) return NodeId.None;

        if (contextRoot != root && ext.Position == PositionType.Fixed)
        {
            inX = viewportX;
            inY = viewportY;
            clippedOut = false;
        }

        ref var rootVis = ref arena.GetVisualStyle(contextRoot);
        var selfX = inX - rootVis.TranslateX;
        var selfY = inY - rootVis.TranslateY;

        var top = arena.GetTopology(contextRoot);
        if (top.ChildCount > 0)
        {
            var childClippedOut = clippedOut;
            if (!hasCompositorTransforms && !childClippedOut && extTable is not null && ext.ClipsOverflow)
            {
                if (extTable.TryGetClipRectUnchecked(arena, contextRoot, out var clipRect, out var innerRadius)
                    && !ContainsRoundedRect(clipRect, innerRadius, selfX, selfY))
                {
                    childClippedOut = true;
                }
            }

            var childInX = selfX;
            var childInY = selfY;
            if (!hasCompositorTransforms && extTable is not null && ext.IsScrollContainer)
            {
                var scroll = extTable.GetEffectiveScrollUnchecked(contextRoot);
                childInX += scroll.ScrollOffsetX;
                childInY += scroll.ScrollOffsetY;
            }

            var negativeContexts = new PooledBuffer<HitZContextEntry>();
            var normalFlowHits = new PooledBuffer<NodeId>();
            var positionedAndZero = new PooledBuffer<HitPositionedEntry>();
            var positiveContexts = new PooledBuffer<HitZContextEntry>();

            try
            {
                var seq = 0;
                WalkHitTestDescendants(
                    arena,
                    extTable,
                    root,
                    contextRoot,
                    inPositionedLayer: false,
                    viewportX,
                    viewportY,
                    childInX,
                    childInY,
                    childClippedOut,
                    hasCompositorTransforms,
                    hasVisibilityHidden,
                    ref seq,
                    ref negativeContexts,
                    ref normalFlowHits,
                    ref positionedAndZero,
                    ref positiveContexts);

                // Layer 5 (reverse): positive z-index child stacking contexts, highest z-index / latest tree order first.
                if (positiveContexts.Count > 1)
                {
                    positiveContexts.Span.Sort(default(HitZContextComparer));
                }
                for (var i = positiveContexts.Count - 1; i >= 0; i--)
                {
                    var entry = positiveContexts[i];
                    var hit = HitTestStackingContext(
                        arena, extTable, root, entry.Node,
                        viewportX, viewportY, entry.InX, entry.InY, entry.ClippedOut,
                        hasCompositorTransforms, hasVisibilityHidden);
                    if (!hit.IsNone) return hit;
                }

                // Layer 4 (reverse): positioned z-index:auto hits and z-index:0 child stacking contexts.
                for (var i = positionedAndZero.Count - 1; i >= 0; i--)
                {
                    var entry = positionedAndZero[i];
                    if (entry.IsStackingContext)
                    {
                        var hit = HitTestStackingContext(
                            arena, extTable, root, entry.Node,
                            viewportX, viewportY, entry.InX, entry.InY, entry.ClippedOut,
                            hasCompositorTransforms, hasVisibilityHidden);
                        if (!hit.IsNone) return hit;
                    }
                    else
                    {
                        return entry.Node;
                    }
                }

                // Layer 3 (reverse): normal-flow descendants that already matched the hit point.
                if (normalFlowHits.Count > 0)
                {
                    return normalFlowHits[^1];
                }

                // Layer 2 (reverse): negative z-index child stacking contexts.
                if (negativeContexts.Count > 1)
                {
                    negativeContexts.Span.Sort(default(HitZContextComparer));
                }
                for (var i = negativeContexts.Count - 1; i >= 0; i--)
                {
                    var entry = negativeContexts[i];
                    var hit = HitTestStackingContext(
                        arena, extTable, root, entry.Node,
                        viewportX, viewportY, entry.InX, entry.InY, entry.ClippedOut,
                        hasCompositorTransforms, hasVisibilityHidden);
                    if (!hit.IsNone) return hit;
                }
            }
            finally
            {
                negativeContexts.Dispose();
                normalFlowHits.Dispose();
                positionedAndZero.Dispose();
                positiveContexts.Dispose();
            }
        }

        // Layer 1: background & borders of the stacking context root itself.
        if (hasVisibilityHidden && StyleResolver.IsVisibilityHidden(arena, contextRoot))
        {
            return NodeId.None;
        }
        if (!hasCompositorTransforms)
        {
            return !clippedOut && arena.GetBoxModel(contextRoot).BorderBox.Contains(selfX, selfY)
                ? contextRoot
                : NodeId.None;
        }
        return TestPointHitsNode(arena, extTable, root, contextRoot, viewportX, viewportY)
            ? contextRoot
            : NodeId.None;
    }

    private static void WalkHitTestDescendants(
        NodeArena arena,
        LayoutStyleTable? extTable,
        NodeId root,
        NodeId parent,
        bool inPositionedLayer,
        float viewportX,
        float viewportY,
        float inX,
        float inY,
        bool clippedOut,
        bool hasCompositorTransforms,
        bool hasVisibilityHidden,
        ref int seq,
        ref PooledBuffer<HitZContextEntry> negativeContexts,
        ref PooledBuffer<NodeId> normalFlowHits,
        ref PooledBuffer<HitPositionedEntry> positionedAndZero,
        ref PooledBuffer<HitZContextEntry> positiveContexts)
    {
        var top = arena.GetTopology(parent);
        if (top.ChildCount == 0)
        {
            return;
        }

        var needsOrderSort = false;
        if (extTable is not null && top.ChildCount > 1)
        {
            var prevOrder = int.MinValue;
            var scan = top.FirstChild;
            var index = 0;
            while (!scan.IsNone)
            {
                var order = extTable.GetUnchecked(scan).Order;
                if (index > 0 && order < prevOrder)
                {
                    needsOrderSort = true;
                    break;
                }
                prevOrder = order;
                index++;
                scan = arena.GetTopology(scan).NextSibling;
            }
        }

        if (!needsOrderSort)
        {
            var child = top.FirstChild;
            while (!child.IsNone)
            {
                VisitHitTestChild(
                    arena, extTable, root, child, inPositionedLayer,
                    viewportX, viewportY, inX, inY, clippedOut,
                    hasCompositorTransforms, hasVisibilityHidden,
                    ref seq, ref negativeContexts, ref normalFlowHits, ref positionedAndZero, ref positiveContexts);
                child = arena.GetTopology(child).NextSibling;
            }
            return;
        }

        var ordered = ArrayPool<OrderedChild>.Shared.Rent(top.ChildCount);
        try
        {
            var count = 0;
            var child = top.FirstChild;
            while (!child.IsNone && count < top.ChildCount)
            {
                var order = extTable!.GetUnchecked(child).Order;
                ordered[count] = new OrderedChild(child, order, count);
                count++;
                child = arena.GetTopology(child).NextSibling;
            }

            ordered.AsSpan(0, count).Sort(default(OrderedChildComparer));

            for (var i = 0; i < count; i++)
            {
                VisitHitTestChild(
                    arena, extTable, root, ordered[i].Node, inPositionedLayer,
                    viewportX, viewportY, inX, inY, clippedOut,
                    hasCompositorTransforms, hasVisibilityHidden,
                    ref seq, ref negativeContexts, ref normalFlowHits, ref positionedAndZero, ref positiveContexts);
            }
        }
        finally
        {
            ArrayPool<OrderedChild>.Shared.Return(ordered, clearArray: false);
        }
    }

    private static void VisitHitTestChild(
        NodeArena arena,
        LayoutStyleTable? extTable,
        NodeId root,
        NodeId child,
        bool inPositionedLayer,
        float viewportX,
        float viewportY,
        float inX,
        float inY,
        bool clippedOut,
        bool hasCompositorTransforms,
        bool hasVisibilityHidden,
        ref int seq,
        ref PooledBuffer<HitZContextEntry> negativeContexts,
        ref PooledBuffer<NodeId> normalFlowHits,
        ref PooledBuffer<HitPositionedEntry> positionedAndZero,
        ref PooledBuffer<HitZContextEntry> positiveContexts)
    {
        if (!arena.IsAlive(child)) return;
        if ((arena.GetBoundaries(child) & NodeBoundaryFlags.IgnoreHitTest) != 0) return;

        var ext = extTable is not null ? extTable.GetUnchecked(child) : default;
        if (ext.Display == LayoutDisplayMode.None) return;

        if (ext.HasZIndex)
        {
            if (ext.ZIndex < 0)
            {
                negativeContexts.Add(new HitZContextEntry(child, ext.ZIndex, seq++, inX, inY, clippedOut));
            }
            else if (ext.ZIndex == 0)
            {
                positionedAndZero.Add(new HitPositionedEntry(child, IsStackingContext: true, inX, inY, clippedOut));
                seq++;
            }
            else
            {
                positiveContexts.Add(new HitZContextEntry(child, ext.ZIndex, seq++, inX, inY, clippedOut));
            }
            return;
        }

        if (ext.Position == PositionType.Fixed)
        {
            inX = viewportX;
            inY = viewportY;
            clippedOut = false;
        }

        ref var childVis = ref arena.GetVisualStyle(child);
        var selfX = inX - childVis.TranslateX;
        var selfY = inY - childVis.TranslateY;
        if (ext.Position == PositionType.Sticky)
        {
            ComputeStickyOffset(arena, child, in ext, in arena.GetBoxModel(child).BorderBox, out var stickyDx, out var stickyDy);
            selfX -= stickyDx;
            selfY -= stickyDy;
        }

        var selfHit = !(hasVisibilityHidden && StyleResolver.IsVisibilityHidden(arena, child))
            && (!hasCompositorTransforms
                ? (!clippedOut && arena.GetBoxModel(child).BorderBox.Contains(selfX, selfY))
                : TestPointHitsNode(arena, extTable, root, child, viewportX, viewportY));

        var nextPositionedLayer = inPositionedLayer || ext.Position != PositionType.Static;
        if (selfHit)
        {
            if (nextPositionedLayer)
            {
                positionedAndZero.Add(new HitPositionedEntry(child, IsStackingContext: false, 0f, 0f, false));
            }
            else
            {
                normalFlowHits.Add(child);
            }
        }
        seq++;

        if (arena.GetTopology(child).ChildCount == 0)
        {
            return;
        }

        var childClippedOut = clippedOut;
        if (!hasCompositorTransforms && !childClippedOut && extTable is not null && ext.ClipsOverflow)
        {
            if (extTable.TryGetClipRectUnchecked(arena, child, out var clipRect, out var innerRadius)
                && !ContainsRoundedRect(clipRect, innerRadius, selfX, selfY))
            {
                childClippedOut = true;
            }
        }

        var childInX = selfX;
        var childInY = selfY;
        if (!hasCompositorTransforms && extTable is not null && ext.IsScrollContainer)
        {
            var scroll = extTable.GetEffectiveScrollUnchecked(child);
            childInX += scroll.ScrollOffsetX;
            childInY += scroll.ScrollOffsetY;
        }

        WalkHitTestDescendants(
            arena, extTable, root, child, nextPositionedLayer,
            viewportX, viewportY, childInX, childInY, childClippedOut,
            hasCompositorTransforms, hasVisibilityHidden,
            ref seq, ref negativeContexts, ref normalFlowHits, ref positionedAndZero, ref positiveContexts);
    }

    private static void HitTestStackSimple(
        NodeArena arena,
        NodeId node,
        float x,
        float y,
        List<NodeId> results,
        bool includeHitTestInvisible,
        NodeId excludedSubtreeRoot)
    {
        if (!arena.IsAlive(node)) return;
        if (!excludedSubtreeRoot.IsNone && node == excludedSubtreeRoot) return;
        if (!includeHitTestInvisible && (arena.GetBoundaries(node) & NodeBoundaryFlags.IgnoreHitTest) != 0) return;

        ref var vis = ref arena.GetVisualStyle(node);
        var localX = x - vis.TranslateX;
        var localY = y - vis.TranslateY;
        if (!arena.GetBoxModel(node).BorderBox.Contains(localX, localY)) return;

        var child = arena.GetTopology(node).LastChild;
        while (!child.IsNone)
        {
            HitTestStackSimple(arena, child, localX, localY, results, includeHitTestInvisible, excludedSubtreeRoot);
            child = arena.GetTopology(child).PrevSibling;
        }

        results.Add(node);
    }

    private static void CollectHitTestStackingContext(
        NodeArena arena,
        LayoutStyleTable? extTable,
        NodeId root,
        NodeId contextRoot,
        float viewportX,
        float viewportY,
        float inX,
        float inY,
        bool clippedOut,
        bool hasCompositorTransforms,
        bool hasVisibilityHidden,
        bool includeHitTestInvisible,
        NodeId excludedSubtreeRoot,
        List<NodeId> results)
    {
        if (!arena.IsAlive(contextRoot)) return;
        if (!excludedSubtreeRoot.IsNone && contextRoot == excludedSubtreeRoot) return;
        if (!includeHitTestInvisible && (arena.GetBoundaries(contextRoot) & NodeBoundaryFlags.IgnoreHitTest) != 0) return;

        var ext = extTable is not null ? extTable.GetUnchecked(contextRoot) : default;
        if (ext.Display == LayoutDisplayMode.None) return;

        if (contextRoot != root && ext.Position == PositionType.Fixed)
        {
            inX = viewportX;
            inY = viewportY;
            clippedOut = false;
        }

        ref var rootVis = ref arena.GetVisualStyle(contextRoot);
        var selfX = inX - rootVis.TranslateX;
        var selfY = inY - rootVis.TranslateY;

        var top = arena.GetTopology(contextRoot);
        if (top.ChildCount > 0)
        {
            var childClippedOut = clippedOut;
            if (!hasCompositorTransforms && !childClippedOut && extTable is not null && ext.ClipsOverflow)
            {
                if (extTable.TryGetClipRectUnchecked(arena, contextRoot, out var clipRect, out var innerRadius)
                    && !ContainsRoundedRect(clipRect, innerRadius, selfX, selfY))
                {
                    childClippedOut = true;
                }
            }

            var childInX = selfX;
            var childInY = selfY;
            if (!hasCompositorTransforms && extTable is not null && ext.IsScrollContainer)
            {
                var scroll = extTable.GetEffectiveScrollUnchecked(contextRoot);
                childInX += scroll.ScrollOffsetX;
                childInY += scroll.ScrollOffsetY;
            }

            var negativeContexts = new PooledBuffer<HitZContextEntry>();
            var normalFlowHits = new PooledBuffer<NodeId>();
            var positionedAndZero = new PooledBuffer<HitPositionedEntry>();
            var positiveContexts = new PooledBuffer<HitZContextEntry>();

            try
            {
                var seq = 0;
                WalkHitTestStackDescendants(
                    arena,
                    extTable,
                    root,
                    contextRoot,
                    inPositionedLayer: false,
                    viewportX,
                    viewportY,
                    childInX,
                    childInY,
                    childClippedOut,
                    hasCompositorTransforms,
                    hasVisibilityHidden,
                    includeHitTestInvisible,
                    excludedSubtreeRoot,
                    ref seq,
                    ref negativeContexts,
                    ref normalFlowHits,
                    ref positionedAndZero,
                    ref positiveContexts);

                // Layer 5 (reverse): positive z-index child stacking contexts, highest z-index / latest tree order first.
                if (positiveContexts.Count > 1)
                {
                    positiveContexts.Span.Sort(default(HitZContextComparer));
                }
                for (var i = positiveContexts.Count - 1; i >= 0; i--)
                {
                    var entry = positiveContexts[i];
                    CollectHitTestStackingContext(
                        arena, extTable, root, entry.Node,
                        viewportX, viewportY, entry.InX, entry.InY, entry.ClippedOut,
                        hasCompositorTransforms, hasVisibilityHidden,
                        includeHitTestInvisible, excludedSubtreeRoot, results);
                }

                // Layer 4 (reverse): positioned z-index:auto hits and z-index:0 child stacking contexts.
                for (var i = positionedAndZero.Count - 1; i >= 0; i--)
                {
                    var entry = positionedAndZero[i];
                    if (entry.IsStackingContext)
                    {
                        CollectHitTestStackingContext(
                            arena, extTable, root, entry.Node,
                            viewportX, viewportY, entry.InX, entry.InY, entry.ClippedOut,
                            hasCompositorTransforms, hasVisibilityHidden,
                            includeHitTestInvisible, excludedSubtreeRoot, results);
                    }
                    else
                    {
                        results.Add(entry.Node);
                    }
                }

                // Layer 3 (reverse): normal-flow descendants that matched the hit point.
                for (var i = normalFlowHits.Count - 1; i >= 0; i--)
                {
                    results.Add(normalFlowHits[i]);
                }

                // Layer 2 (reverse): negative z-index child stacking contexts.
                if (negativeContexts.Count > 1)
                {
                    negativeContexts.Span.Sort(default(HitZContextComparer));
                }
                for (var i = negativeContexts.Count - 1; i >= 0; i--)
                {
                    var entry = negativeContexts[i];
                    CollectHitTestStackingContext(
                        arena, extTable, root, entry.Node,
                        viewportX, viewportY, entry.InX, entry.InY, entry.ClippedOut,
                        hasCompositorTransforms, hasVisibilityHidden,
                        includeHitTestInvisible, excludedSubtreeRoot, results);
                }
            }
            finally
            {
                negativeContexts.Dispose();
                normalFlowHits.Dispose();
                positionedAndZero.Dispose();
                positiveContexts.Dispose();
            }
        }

        // Layer 1: background & borders of the stacking context root itself.
        if (hasVisibilityHidden && StyleResolver.IsVisibilityHidden(arena, contextRoot))
        {
            return;
        }
        var rootHit = !hasCompositorTransforms
            ? (!clippedOut && arena.GetBoxModel(contextRoot).BorderBox.Contains(selfX, selfY))
            : TestPointHitsNode(arena, extTable, root, contextRoot, viewportX, viewportY);
        if (rootHit)
        {
            results.Add(contextRoot);
        }
    }

    private static void WalkHitTestStackDescendants(
        NodeArena arena,
        LayoutStyleTable? extTable,
        NodeId root,
        NodeId parent,
        bool inPositionedLayer,
        float viewportX,
        float viewportY,
        float inX,
        float inY,
        bool clippedOut,
        bool hasCompositorTransforms,
        bool hasVisibilityHidden,
        bool includeHitTestInvisible,
        NodeId excludedSubtreeRoot,
        ref int seq,
        ref PooledBuffer<HitZContextEntry> negativeContexts,
        ref PooledBuffer<NodeId> normalFlowHits,
        ref PooledBuffer<HitPositionedEntry> positionedAndZero,
        ref PooledBuffer<HitZContextEntry> positiveContexts)
    {
        var top = arena.GetTopology(parent);
        if (top.ChildCount == 0)
        {
            return;
        }

        var needsOrderSort = false;
        if (extTable is not null && top.ChildCount > 1)
        {
            var prevOrder = int.MinValue;
            var scan = top.FirstChild;
            var index = 0;
            while (!scan.IsNone)
            {
                var order = extTable.GetUnchecked(scan).Order;
                if (index > 0 && order < prevOrder)
                {
                    needsOrderSort = true;
                    break;
                }
                prevOrder = order;
                index++;
                scan = arena.GetTopology(scan).NextSibling;
            }
        }

        if (!needsOrderSort)
        {
            var child = top.FirstChild;
            while (!child.IsNone)
            {
                VisitHitTestStackChild(
                    arena, extTable, root, child, inPositionedLayer,
                    viewportX, viewportY, inX, inY, clippedOut,
                    hasCompositorTransforms, hasVisibilityHidden,
                    includeHitTestInvisible, excludedSubtreeRoot,
                    ref seq, ref negativeContexts, ref normalFlowHits, ref positionedAndZero, ref positiveContexts);
                child = arena.GetTopology(child).NextSibling;
            }
            return;
        }

        var ordered = ArrayPool<OrderedChild>.Shared.Rent(top.ChildCount);
        try
        {
            var count = 0;
            var child = top.FirstChild;
            while (!child.IsNone && count < top.ChildCount)
            {
                var order = extTable!.GetUnchecked(child).Order;
                ordered[count] = new OrderedChild(child, order, count);
                count++;
                child = arena.GetTopology(child).NextSibling;
            }

            ordered.AsSpan(0, count).Sort(default(OrderedChildComparer));

            for (var i = 0; i < count; i++)
            {
                VisitHitTestStackChild(
                    arena, extTable, root, ordered[i].Node, inPositionedLayer,
                    viewportX, viewportY, inX, inY, clippedOut,
                    hasCompositorTransforms, hasVisibilityHidden,
                    includeHitTestInvisible, excludedSubtreeRoot,
                    ref seq, ref negativeContexts, ref normalFlowHits, ref positionedAndZero, ref positiveContexts);
            }
        }
        finally
        {
            ArrayPool<OrderedChild>.Shared.Return(ordered, clearArray: false);
        }
    }

    private static void VisitHitTestStackChild(
        NodeArena arena,
        LayoutStyleTable? extTable,
        NodeId root,
        NodeId child,
        bool inPositionedLayer,
        float viewportX,
        float viewportY,
        float inX,
        float inY,
        bool clippedOut,
        bool hasCompositorTransforms,
        bool hasVisibilityHidden,
        bool includeHitTestInvisible,
        NodeId excludedSubtreeRoot,
        ref int seq,
        ref PooledBuffer<HitZContextEntry> negativeContexts,
        ref PooledBuffer<NodeId> normalFlowHits,
        ref PooledBuffer<HitPositionedEntry> positionedAndZero,
        ref PooledBuffer<HitZContextEntry> positiveContexts)
    {
        if (!arena.IsAlive(child)) return;
        if (!excludedSubtreeRoot.IsNone && child == excludedSubtreeRoot) return;
        if (!includeHitTestInvisible && (arena.GetBoundaries(child) & NodeBoundaryFlags.IgnoreHitTest) != 0) return;

        var ext = extTable is not null ? extTable.GetUnchecked(child) : default;
        if (ext.Display == LayoutDisplayMode.None) return;

        if (ext.HasZIndex)
        {
            if (ext.ZIndex < 0)
            {
                negativeContexts.Add(new HitZContextEntry(child, ext.ZIndex, seq++, inX, inY, clippedOut));
            }
            else if (ext.ZIndex == 0)
            {
                positionedAndZero.Add(new HitPositionedEntry(child, IsStackingContext: true, inX, inY, clippedOut));
                seq++;
            }
            else
            {
                positiveContexts.Add(new HitZContextEntry(child, ext.ZIndex, seq++, inX, inY, clippedOut));
            }
            return;
        }

        if (ext.Position == PositionType.Fixed)
        {
            inX = viewportX;
            inY = viewportY;
            clippedOut = false;
        }

        ref var childVis = ref arena.GetVisualStyle(child);
        var selfX = inX - childVis.TranslateX;
        var selfY = inY - childVis.TranslateY;
        if (ext.Position == PositionType.Sticky)
        {
            ComputeStickyOffset(arena, child, in ext, in arena.GetBoxModel(child).BorderBox, out var stickyDx, out var stickyDy);
            selfX -= stickyDx;
            selfY -= stickyDy;
        }

        var selfHit = !(hasVisibilityHidden && StyleResolver.IsVisibilityHidden(arena, child))
            && (!hasCompositorTransforms
                ? (!clippedOut && arena.GetBoxModel(child).BorderBox.Contains(selfX, selfY))
                : TestPointHitsNode(arena, extTable, root, child, viewportX, viewportY));

        var nextPositionedLayer = inPositionedLayer || ext.Position != PositionType.Static;
        if (selfHit)
        {
            if (nextPositionedLayer)
            {
                positionedAndZero.Add(new HitPositionedEntry(child, IsStackingContext: false, 0f, 0f, false));
            }
            else
            {
                normalFlowHits.Add(child);
            }
        }
        seq++;

        if (arena.GetTopology(child).ChildCount == 0)
        {
            return;
        }

        var childClippedOut = clippedOut;
        if (!hasCompositorTransforms && !childClippedOut && extTable is not null && ext.ClipsOverflow)
        {
            if (extTable.TryGetClipRectUnchecked(arena, child, out var clipRect, out var innerRadius)
                && !ContainsRoundedRect(clipRect, innerRadius, selfX, selfY))
            {
                childClippedOut = true;
            }
        }

        var childInX = selfX;
        var childInY = selfY;
        if (!hasCompositorTransforms && extTable is not null && ext.IsScrollContainer)
        {
            var scroll = extTable.GetEffectiveScrollUnchecked(child);
            childInX += scroll.ScrollOffsetX;
            childInY += scroll.ScrollOffsetY;
        }

        WalkHitTestStackDescendants(
            arena, extTable, root, child, nextPositionedLayer,
            viewportX, viewportY, childInX, childInY, childClippedOut,
            hasCompositorTransforms, hasVisibilityHidden,
            includeHitTestInvisible, excludedSubtreeRoot,
            ref seq, ref negativeContexts, ref normalFlowHits, ref positionedAndZero, ref positiveContexts);
    }

    /// <summary>
    /// Computes the CSS <c>position: sticky</c> clamping offset <c>(dx, dy)</c> relative to the nearest scrolling ancestor
    /// and immediate containing block so rendering, hit-testing, and anchored overlay positioning share identical coordinates.
    /// </summary>
    public static void ComputeStickyOffset(
        NodeArena arena,
        NodeId node,
        in ExtendedLayoutStyle ext,
        in LayoutRect nodeBorderBox,
        out float dx,
        out float dy)
    {
        dx = 0f;
        dy = 0f;
        if (ext.Position != PositionType.Sticky)
        {
            return;
        }

        var parent = arena.GetTopology(node).Parent;
        if (parent.IsNone || !arena.IsAlive(parent))
        {
            return;
        }

        var scrollAnc = parent;
        while (!scrollAnc.IsNone && arena.IsAlive(scrollAnc))
        {
            var ancExt = LayoutStyleTable.GetStyle(arena, scrollAnc);
            if (ancExt.IsScrollContainer)
            {
                var scroll = LayoutStyleTable.GetScrollState(arena, scrollAnc);
                var ancContent = arena.GetBoxModel(scrollAnc).ContentBox;
                var containing = arena.GetBoxModel(parent).ContentBox;
                var containBottom = parent == scrollAnc
                    ? ancContent.Bottom + MathF.Max(0f, scroll.MaxScrollY)
                    : containing.Bottom;
                var containRight = parent == scrollAnc
                    ? ancContent.Right + MathF.Max(0f, scroll.MaxScrollX)
                    : containing.Right;

                if (!ext.InsetTop.IsAuto && ext.InsetTop.TryResolve(ancContent.Height, out var topPx))
                {
                    var minY = ancContent.Y + scroll.ScrollOffsetY + topPx;
                    var maxY = containBottom - nodeBorderBox.Height;
                    var clampedY = MathF.Min(MathF.Max(nodeBorderBox.Y, minY), MathF.Max(nodeBorderBox.Y, maxY));
                    dy = clampedY - nodeBorderBox.Y;
                }
                if (!ext.InsetLeft.IsAuto && ext.InsetLeft.TryResolve(ancContent.Width, out var leftPx))
                {
                    var minX = ancContent.X + scroll.ScrollOffsetX + leftPx;
                    var maxX = containRight - nodeBorderBox.Width;
                    var clampedX = MathF.Min(MathF.Max(nodeBorderBox.X, minX), MathF.Max(nodeBorderBox.X, maxX));
                    dx = clampedX - nodeBorderBox.X;
                }
                return;
            }
            scrollAnc = arena.GetTopology(scrollAnc).Parent;
        }
    }
}

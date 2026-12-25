using System.Buffers;
using System.Runtime.CompilerServices;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.Layout;

/// <summary>Telemetry counters returned by <see cref="FlexLayoutEngine.ComputeLayout"/>.</summary>
public readonly record struct LayoutPassStats(int NodesLaidOut, int RelayoutBoundariesHit);

/// <summary>
/// Pure C# zero-FFI CSS Flexbox Level 1 &amp; Positioned Layout engine operating directly on <see cref="NodeArena"/>'s
/// contiguous SoA arrays, generation-validated <see cref="LayoutStyleTable"/>, Taffy-style 9-slot
/// per-node measurement cache, and true <see cref="NodeBoundaryFlags.RelayoutBoundary"/> incremental cutoff.
/// Compiles cleanly across all 6 platforms (Win/Mac/Linux/Android/iOS/WebAssembly) without native FFI ping-pong.
/// </summary>
public sealed class FlexLayoutEngine
{
    private const float FloatEpsilon = 0.001f;

    internal enum RunMode : byte
    {
        PerformLayout = 0,
        ComputeSize = 1
    }

    internal enum AvailableSpaceKind : byte
    {
        Definite = 0,
        MinContent = 1,
        MaxContent = 2
    }

    internal readonly struct AvailableSpace(AvailableSpaceKind kind, float value)
    {
        public AvailableSpaceKind Kind { get; } = kind;
        public float Value { get; } = value;
        public static AvailableSpace Definite(float value) => new(AvailableSpaceKind.Definite, MathF.Max(0f, value));
        public static AvailableSpace MinContent => new(AvailableSpaceKind.MinContent, 0f);
        public static AvailableSpace MaxContent => new(AvailableSpaceKind.MaxContent, float.PositiveInfinity);
        public bool IsDefinite => Kind == AvailableSpaceKind.Definite;
    }

    internal readonly struct Size2F(float width, float height)
    {
        public float Width { get; } = width;
        public float Height { get; } = height;
    }

    private struct FlexItem
    {
        public NodeId Node;
        public int SourceIndex;
        public int Order;
        public PositionType Position;
        public float RelOffsetX;
        public float RelOffsetY;

        public float FlexGrow;
        public float FlexShrink;
        public float FlexBaseSize;
        public float HypotheticalMainSize;
        public float TargetMainSize;
        public float HypotheticalCrossSize;
        public float UsedCrossSize;

        public float MinMain;
        public float MaxMain;
        public float MinCross;
        public float MaxCross;

        public float MarginTop;
        public float MarginRight;
        public float MarginBottom;
        public float MarginLeft;

        public float MarginMainStart;
        public float MarginMainEnd;
        public float MarginCrossBefore;
        public float MarginCrossAfter;

        public AutoMarginEdges AutoMargins;
        public AlignItems EffectiveAlign;
        public bool HasDefiniteMain;
        public bool HasDefiniteCross;
        public bool Frozen;
        public float Violation;

        public float MainPos;
        public float CrossPos;
        public float FirstBaseline;

        public readonly float MarginMain => MarginMainStart + MarginMainEnd;
        public readonly float MarginCross => MarginCrossBefore + MarginCrossAfter;
    }

    private struct FlexLine
    {
        public int StartIndex;
        public int Count;
        public float CrossSize;
        public float CrossPos;
        public float MaxBaseline;
    }

    private readonly struct FlexItemOrderComparer : IComparer<FlexItem>
    {
        public int Compare(FlexItem x, FlexItem y)
        {
            var cmp = x.Order.CompareTo(y.Order);
            return cmp != 0 ? cmp : x.SourceIndex.CompareTo(y.SourceIndex);
        }
    }

    private readonly ConditionalWeakTable<NodeArena, ArenaLayoutCache> _caches = new();
    private ITextMeasurer _textMeasurer;
    private INodeTextMeasurer? _nodeTextMeasurer;
    private uint _passId;
    private uint _measurerEpoch = 1;
    private StylePercentDimensionTable? _activePercentDims;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal StylePercentDimensions GetStylePercentDims(NodeId node)
        => _activePercentDims is not null ? _activePercentDims.GetUnchecked(node) : default;

    public FlexLayoutEngine(ITextMeasurer? textMeasurer = null)
    {
        _textMeasurer = textMeasurer ?? EstimatedTextMeasurer.Instance;
    }

    /// <summary>Text measurer used for intrinsic text sizing and width-constrained wrapping.</summary>
    public ITextMeasurer TextMeasurer
    {
        get => _textMeasurer;
        set
        {
            var next = value ?? EstimatedTextMeasurer.Instance;
            if (!ReferenceEquals(_textMeasurer, next))
            {
                _textMeasurer = next;
                if (++_measurerEpoch == 0) _measurerEpoch = 1;
            }
        }
    }

    /// <summary>Optional node-aware measurer used when a node carries per-node rich typography (e.g. multi-span Markdown).</summary>
    public INodeTextMeasurer? NodeTextMeasurer
    {
        get => _nodeTextMeasurer;
        set
        {
            if (!ReferenceEquals(_nodeTextMeasurer, value))
            {
                _nodeTextMeasurer = value;
                if (++_measurerEpoch == 0) _measurerEpoch = 1;
            }
        }
    }

    /// <summary>
    /// Enables or disables the per-node 9-slot measurement cache (enabled by default).
    /// Disabling is primarily intended for parity testing and uncached vs cached benchmarking.
    /// </summary>
    public bool EnableMeasureCache { get; set; } = true;

    /// <summary>Cache hit/miss and <see cref="NodeBoundaryFlags.RelayoutBoundary"/> cutoff telemetry from the most recent <see cref="ComputeLayout"/> call.</summary>
    public LayoutCacheStats LastPassCacheStats { get; private set; }

    /// <summary>Clears all cached layout measurements and final layout snapshots associated with <paramref name="arena"/>.</summary>
    public void ClearCache(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (_caches.TryGetValue(arena, out var cache))
        {
            cache.ClearAll();
        }
    }

    /// <summary>
    /// Performs CSS stacking-order-aware hit-testing (honoring <c>z-index</c>, stacking contexts,
    /// positioned layers, flex <c>order</c>, <c>overflow: hidden | scroll</c> clip rects, ancestor scroll offsets,
    /// and overflowing <c>absolute</c>/<c>fixed</c> subtrees).
    /// </summary>
    public NodeId HitTest(NodeArena arena, NodeId root, float x, float y)
        => LayoutStacking.HitTest(arena, root, x, y);

    /// <summary>Returns the padding-box clip rectangle for <paramref name="node"/> if it clips overflow, or <see langword="null"/>.</summary>
    public LayoutRect? GetClipRect(NodeArena arena, NodeId node)
        => LayoutStyleTable.GetClipRect(arena, node);

    /// <summary>Computes the padding-box clip rectangle and inner border radius for <paramref name="node"/> if it clips overflow.</summary>
    public bool TryGetClipRect(NodeArena arena, NodeId node, out LayoutRect clipRect, out float innerBorderRadius)
        => LayoutStyleTable.TryGetClipRect(arena, node, out clipRect, out innerBorderRadius);

    /// <summary>Returns the computed scrollport, scrollable content extent, and active scroll offsets for <paramref name="node"/>.</summary>
    public ScrollBounds GetScrollBounds(NodeArena arena, NodeId node)
        => LayoutStyleTable.GetScrollBounds(arena, node);

    /// <summary>Sets <paramref name="node"/>'s scroll offset with automatic clamping to <c>[0, MaxScroll]</c>.</summary>
    public bool SetScrollOffset(NodeArena arena, NodeId node, float offsetX, float offsetY)
        => LayoutStyleTable.SetScrollOffset(arena, node, offsetX, offsetY);

    /// <summary>Adjusts <paramref name="node"/>'s scroll offset by (<paramref name="deltaX"/>, <paramref name="deltaY"/>) with automatic clamping.</summary>
    public bool ScrollBy(NodeArena arena, NodeId node, float deltaX, float deltaY)
        => LayoutStyleTable.ScrollBy(arena, node, deltaX, deltaY);

    /// <summary>Runs a CSS Flexbox + Positioned layout pass rooted at <paramref name="root"/> within the given viewport.</summary>
    public LayoutPassStats ComputeLayout(NodeArena arena, NodeId root, float viewportWidth, float viewportHeight)
    {
        ArgumentNullException.ThrowIfNull(arena);

        if (++_passId == 0) _passId = 1;

        var laidOut = 0;
        var boundariesHit = 0;
        var cacheStats = default(LayoutCacheStatsAccumulator);

        LayoutStyleTable.TryGetTable(arena, out var extTable);
        var prevPercentDims = _activePercentDims;
        StyleResolver.TryGetPercentDimensionTable(arena, out _activePercentDims);
        viewportWidth = float.IsFinite(viewportWidth) && viewportWidth > 0f ? viewportWidth : 0f;
        viewportHeight = float.IsFinite(viewportHeight) && viewportHeight > 0f ? viewportHeight : 0f;
        var rootFs = StyleResolver.GetRootFontSize(arena);
        var rootElemFs = arena.GetVisualStyle(root).FontSize;
        var prevLenCtx = LayoutLength.PushResolutionContext(viewportWidth, viewportHeight, rootFs, rootElemFs);
        try
        {
        if (!_caches.TryGetValue(arena, out var cache))
        {
            cache = new ArenaLayoutCache(arena.Capacity);
            _caches.Add(arena, cache);
        }

        cache.UpdatePassContext(viewportWidth, viewportHeight, rootFs);
        var viewportRect = new LayoutRect(0f, 0f, viewportWidth, viewportHeight);

        ref var spec = ref arena.GetLayoutSpec(root);
        var ext = extTable is not null ? extTable.GetUnchecked(root) : default;
        var rootPct = GetStylePercentDims(root);

        var insetsH = spec.Padding.Horizontal + spec.Border.Horizontal;
        var insetsV = spec.Padding.Vertical + spec.Border.Vertical;

        var autoL = (ext.AutoMargins & AutoMarginEdges.Left) != 0;
        var autoR = (ext.AutoMargins & AutoMarginEdges.Right) != 0;
        var autoT = (ext.AutoMargins & AutoMarginEdges.Top) != 0;
        var autoB = (ext.AutoMargins & AutoMarginEdges.Bottom) != 0;

        var marginL = autoL ? 0f : spec.Margin.Left;
        var marginR = autoR ? 0f : spec.Margin.Right;
        var marginT = autoT ? 0f : spec.Margin.Top;
        var marginB = autoB ? 0f : spec.Margin.Bottom;

        var minW = MathF.Max(insetsH, ResolveMin(ext.MinWidth, spec.MinWidth, viewportWidth));
        var maxW = ResolveMax(ext.MaxWidth, viewportWidth);
        var minH = MathF.Max(insetsV, ResolveMin(ext.MinHeight, spec.MinHeight, viewportHeight));
        var maxH = ResolveMax(ext.MaxHeight, viewportHeight);

        var explicitW = ResolveWidthDimension(ext.Width, spec.HasExplicitWidth, spec.Width, viewportWidth, in rootPct);
        var explicitH = ResolveHeightDimension(ext.Height, spec.HasExplicitHeight, spec.Height, viewportHeight, in rootPct);

        var rootW = float.IsFinite(explicitW)
            ? ClampMinMax(explicitW, minW, maxW)
            : ClampMinMax(MathF.Max(0f, viewportWidth - marginL - marginR), minW, maxW);
        var rootH = float.IsFinite(explicitH)
            ? ClampMinMax(explicitH, minH, maxH)
            : ClampMinMax(MathF.Max(0f, viewportHeight - marginT - marginB), minH, maxH);

        var freeW = viewportWidth - rootW - marginL - marginR;
        if (freeW > 0f)
        {
            if (autoL && autoR)
            {
                marginL = freeW * 0.5f;
                marginR = freeW * 0.5f;
            }
            else if (autoL)
            {
                marginL = freeW;
            }
            else if (autoR)
            {
                marginR = freeW;
            }
        }

        var freeH = viewportHeight - rootH - marginT - marginB;
        if (freeH > 0f)
        {
            if (autoT && autoB)
            {
                marginT = freeH * 0.5f;
                marginB = freeH * 0.5f;
            }
            else if (autoT)
            {
                marginT = freeH;
            }
            else if (autoB)
            {
                marginB = freeH;
            }
        }

        var relOffsetX = 0f;
        var relOffsetY = 0f;
        if (ext.Position == PositionType.Relative)
        {
            ComputeRelativeOffset(in ext, viewportWidth, viewportHeight, out relOffsetX, out relOffsetY, spec.Direction == LayoutDirection.Rtl);
        }

        var resolvedMargin = new EdgeInsets(marginT, marginR, marginB, marginL);
        var trackScrollBounds = extTable is { HasScrollBoundsListeners: true };
        const int maxStabilizationPasses = 2;
        for (var pass = 0; ; pass++)
        {
            if (pass > 0 && ++_passId == 0)
            {
                _passId = 1;
            }

            if (trackScrollBounds)
            {
                extTable!.BeginLayoutPass();
            }

            PerformNodeLayout(
                arena,
                extTable,
                cache,
                root,
                borderX: marginL + relOffsetX,
                borderY: marginT + relOffsetY,
                borderWidth: rootW,
                borderHeight: rootH,
                parentContentWidth: viewportWidth,
                parentContentHeight: viewportHeight,
                viewportRect: viewportRect,
                absContainingBlock: viewportRect,
                position: ext.Position,
                relativeOffsetX: relOffsetX,
                relativeOffsetY: relOffsetY,
                hasDefiniteWidthForPercent: true,
                hasDefiniteHeightForPercent: true,
                resolvedMargin: resolvedMargin,
                ref laidOut,
                ref boundariesHit,
                ref cacheStats);

            if (!trackScrollBounds
                || extTable!.EndLayoutPassAndFlush(arena) == 0
                || pass == maxStabilizationPasses
                || !arena.IsAlive(root)
                || (arena.GetDirty(root) & (DirtyFlags.Layout | DirtyFlags.SubtreeDirty)) == 0)
            {
                break;
            }
        }

        LastPassCacheStats = cacheStats.ToStats();
        return new LayoutPassStats(laidOut, boundariesHit);
        }
        finally
        {
            LayoutLength.PopResolutionContext(prevLenCtx);
            _activePercentDims = prevPercentDims;
        }
    }

    internal void PerformNodeLayout(
        NodeArena arena,
        LayoutStyleTable? extTable,
        ArenaLayoutCache cache,
        NodeId node,
        float borderX,
        float borderY,
        float borderWidth,
        float borderHeight,
        float parentContentWidth,
        float parentContentHeight,
        LayoutRect viewportRect,
        LayoutRect absContainingBlock,
        PositionType position,
        float relativeOffsetX,
        float relativeOffsetY,
        bool hasDefiniteWidthForPercent,
        bool hasDefiniteHeightForPercent,
        EdgeInsets resolvedMargin,
        ref int laidOut,
        ref int boundariesHit,
        ref LayoutCacheStatsAccumulator cacheStats)
    {
        ref var spec = ref arena.GetLayoutSpec(node);
        ref var box = ref arena.GetBoxModel(node);

        var nextBorderBox = new LayoutRect(
            borderX,
            borderY,
            MathF.Max(0f, borderWidth),
            MathF.Max(0f, borderHeight));

        var dirty = arena.GetDirty(node);
        var boxChanged = box.BorderBox != nextBorderBox
            || box.Margin != resolvedMargin
            || box.Border != spec.Border
            || box.Padding != spec.Padding;

        var selfNeedsLayout = (dirty & DirtyFlags.Layout) != 0 || boxChanged;
        var subtreeDirty = (dirty & DirtyFlags.SubtreeDirty) != 0;

        if (!selfNeedsLayout && !subtreeDirty)
        {
            // When viewportRect, root font-size, or an inherited absolute containing block changes,
            // descendants may contain position:fixed/absolute elements or vw/vh/rem LayoutLengths that need relayout.
            var containingContextChanged = (arena.GetTopology(node).ChildCount > 0 || cache.RootFontSizeChangedThisPass)
                && cache.TryGetFinal(node, _measurerEpoch, out var cachedFinal)
                && (cache.RootFontSizeChangedThisPass
                    || cachedFinal.ViewportRect != viewportRect
                    || (position == PositionType.Static && cachedFinal.AbsContainingBlock != absContainingBlock));
            if (!containingContextChanged)
            {
                cacheStats.CleanSubtreesSkipped++;
                return;
            }
            selfNeedsLayout = true;
        }

        if (!selfNeedsLayout && subtreeDirty)
        {
            // True RelayoutBoundary incremental cutoff: this container's own layout is clean and unchanged,
            // so descend directly to dirty descendant RelayoutBoundaries without laying out this node or siblings.
            if (TryVisitDirtySubtree(arena, extTable, cache, node, viewportRect, ref laidOut, ref boundariesHit, ref cacheStats))
            {
                if (extTable is not null)
                {
                    var cutoffExt = extTable.GetUnchecked(node);
                    if (cutoffExt.ClipsOverflow)
                    {
                        UpdateNodeScrollBounds(arena, extTable, node, in spec, in cutoffExt, in box.BorderBox);
                    }
                }
                arena.ClearDirty(node, DirtyFlags.SubtreeDirty);
                return;
            }
            // A RelayoutBoundary child changed its own outer dimensions or topology changed -> fall through and relayout.
        }

        if ((arena.GetBoundaries(node) & NodeBoundaryFlags.RelayoutBoundary) != 0)
        {
            boundariesHit++;
        }

        var ext = extTable is not null ? extTable.GetUnchecked(node) : default;
        if (ext.Display == LayoutDisplayMode.None)
        {
            box.Margin = default;
            box.Border = default;
            box.Padding = default;
            box.BorderBox = default;
            arena.ClearDirty(node, DirtyFlags.Layout | DirtyFlags.SubtreeDirty);
            return;
        }
        var pctDims = GetStylePercentDims(node);
        var prevNodeFs = LayoutLength.SetElementFontSize(arena.GetVisualStyle(node).FontSize);
        bool hadExplicitW;
        bool hadExplicitH;
        try
        {
            hadExplicitW = float.IsFinite(ResolveWidthDimension(ext.Width, spec.HasExplicitWidth, spec.Width, parentContentWidth, in pctDims));
            hadExplicitH = float.IsFinite(ResolveHeightDimension(ext.Height, spec.HasExplicitHeight, spec.Height, parentContentHeight, in pctDims));
        }
        finally
        {
            LayoutLength.SetElementFontSize(prevNodeFs);
        }

        box.Margin = resolvedMargin;
        box.Border = spec.Border;
        box.Padding = spec.Padding;
        box.BorderBox = nextBorderBox;
        laidOut++;

        var topology = arena.GetTopology(node);
        if (topology.ChildCount > 0)
        {
            if (ext.Display == LayoutDisplayMode.Grid)
            {
                _ = GridLayoutEngine.ComputeGridContainer(
                    this,
                    arena,
                    extTable,
                    cache,
                    node,
                    in spec,
                    in ext,
                    RunMode.PerformLayout,
                    knownWidth: nextBorderBox.Width,
                    knownHeight: nextBorderBox.Height,
                    hasDefiniteWidthForPercent: hasDefiniteWidthForPercent,
                    hasDefiniteHeightForPercent: hasDefiniteHeightForPercent,
                    availWidth: AvailableSpace.Definite(nextBorderBox.Width),
                    availHeight: AvailableSpace.Definite(nextBorderBox.Height),
                    minWidth: 0f,
                    maxWidth: float.PositiveInfinity,
                    minHeight: 0f,
                    maxHeight: float.PositiveInfinity,
                    originX: nextBorderBox.X,
                    originY: nextBorderBox.Y,
                    viewportRect: viewportRect,
                    absContainingBlock: absContainingBlock,
                    ref laidOut,
                    ref boundariesHit,
                    ref cacheStats);
            }
            else
            {
                _ = ComputeFlexContainer(
                    arena,
                    extTable,
                    cache,
                    node,
                    in spec,
                    in ext,
                    RunMode.PerformLayout,
                    knownWidth: nextBorderBox.Width,
                    knownHeight: nextBorderBox.Height,
                    hasDefiniteWidthForPercent: hasDefiniteWidthForPercent,
                    hasDefiniteHeightForPercent: hasDefiniteHeightForPercent,
                    availWidth: AvailableSpace.Definite(nextBorderBox.Width),
                    availHeight: AvailableSpace.Definite(nextBorderBox.Height),
                    minWidth: 0f,
                    maxWidth: float.PositiveInfinity,
                    minHeight: 0f,
                    maxHeight: float.PositiveInfinity,
                    originX: nextBorderBox.X,
                    originY: nextBorderBox.Y,
                    viewportRect: viewportRect,
                    absContainingBlock: absContainingBlock,
                    ref laidOut,
                    ref boundariesHit,
                    ref cacheStats);
            }
        }

        if (extTable is not null)
        {
            if (ext.ClipsOverflow)
            {
                UpdateNodeScrollBounds(arena, extTable, node, in spec, in ext, in nextBorderBox);
            }
            else
            {
                extTable.ResetScrollStateIfPresent(arena, node);
            }
        }

        var insetMask = ComputeInsetPresenceMask(in ext, parentContentWidth, parentContentHeight);
        cache.StoreFinalLayout(
            arena,
            node,
            _measurerEpoch,
            nextBorderBox.X,
            nextBorderBox.Y,
            nextBorderBox.Width,
            nextBorderBox.Height,
            parentContentWidth,
            parentContentHeight,
            absContainingBlock,
            viewportRect,
            position,
            ext.AutoMargins,
            insetMask,
            relativeOffsetX,
            relativeOffsetY,
            spec.FlexGrow,
            spec.FlexShrink,
            ext.FlexBasis,
            hasDefiniteWidthForPercent,
            hasDefiniteHeightForPercent,
            hadExplicitW,
            hadExplicitH,
            resolvedMargin,
            ext.GridPlacement,
            ext.AlignSelf,
            ext.JustifySelf,
            ext.Order,
            ext.Display,
            ext.BoxSizing,
            ext.AspectRatio);

        arena.ClearDirty(node, DirtyFlags.Layout | DirtyFlags.SubtreeDirty);
    }

    private bool TryVisitDirtySubtree(
        NodeArena arena,
        LayoutStyleTable? extTable,
        ArenaLayoutCache cache,
        NodeId parent,
        LayoutRect viewportRect,
        ref int laidOut,
        ref int boundariesHit,
        ref LayoutCacheStatsAccumulator cacheStats)
    {
        var top = arena.GetTopology(parent);
        if (cache.HasTopologyChanged(parent, _measurerEpoch, in top))
        {
            return false;
        }

        var child = top.FirstChild;
        while (!child.IsNone)
        {
            var childDirty = arena.GetDirty(child);
            if ((childDirty & (DirtyFlags.Layout | DirtyFlags.SubtreeDirty)) == 0)
            {
                cacheStats.CleanSubtreesSkipped++;
                child = arena.GetTopology(child).NextSibling;
                continue;
            }

            if ((childDirty & DirtyFlags.Layout) != 0)
            {
                // Only a RelayoutBoundary can have DirtyFlags.Layout while its parent does not.
                if ((arena.GetBoundaries(child) & NodeBoundaryFlags.RelayoutBoundary) == 0)
                {
                    return false;
                }

                if (!CanCutoffAtRelayoutBoundary(arena, extTable, cache, child, viewportRect, out var final))
                {
                    return false;
                }

                cacheStats.RelayoutBoundaryCutoffs++;
                PerformNodeLayout(
                    arena,
                    extTable,
                    cache,
                    child,
                    borderX: final.BorderX,
                    borderY: final.BorderY,
                    borderWidth: final.BorderWidth,
                    borderHeight: final.BorderHeight,
                    parentContentWidth: final.ParentContentWidth,
                    parentContentHeight: final.ParentContentHeight,
                    viewportRect: viewportRect,
                    absContainingBlock: final.AbsContainingBlock,
                    position: final.Position,
                    relativeOffsetX: final.RelativeOffsetX,
                    relativeOffsetY: final.RelativeOffsetY,
                    hasDefiniteWidthForPercent: (final.Flags & FinalLayoutEntry.FlagDefiniteW) != 0,
                    hasDefiniteHeightForPercent: (final.Flags & FinalLayoutEntry.FlagDefiniteH) != 0,
                    resolvedMargin: final.ResolvedMargin,
                    ref laidOut,
                    ref boundariesHit,
                    ref cacheStats);
            }
            else
            {
                if (!TryVisitDirtySubtree(arena, extTable, cache, child, viewportRect, ref laidOut, ref boundariesHit, ref cacheStats))
                {
                    if ((arena.GetBoundaries(child) & NodeBoundaryFlags.RelayoutBoundary) != 0
                        && CanCutoffAtRelayoutBoundary(arena, extTable, cache, child, viewportRect, out var childFinal))
                    {
                        cacheStats.RelayoutBoundaryCutoffs++;
                        arena.MarkDirty(child, DirtyFlags.Layout);
                        PerformNodeLayout(
                            arena,
                            extTable,
                            cache,
                            child,
                            borderX: childFinal.BorderX,
                            borderY: childFinal.BorderY,
                            borderWidth: childFinal.BorderWidth,
                            borderHeight: childFinal.BorderHeight,
                            parentContentWidth: childFinal.ParentContentWidth,
                            parentContentHeight: childFinal.ParentContentHeight,
                            viewportRect: viewportRect,
                            absContainingBlock: childFinal.AbsContainingBlock,
                            position: childFinal.Position,
                            relativeOffsetX: childFinal.RelativeOffsetX,
                            relativeOffsetY: childFinal.RelativeOffsetY,
                            hasDefiniteWidthForPercent: (childFinal.Flags & FinalLayoutEntry.FlagDefiniteW) != 0,
                            hasDefiniteHeightForPercent: (childFinal.Flags & FinalLayoutEntry.FlagDefiniteH) != 0,
                            resolvedMargin: childFinal.ResolvedMargin,
                            ref laidOut,
                            ref boundariesHit,
                            ref cacheStats);
                    }
                    else
                    {
                        return false;
                    }
                }
                else
                {
                    if (extTable is not null)
                    {
                        var childExt = extTable.GetUnchecked(child);
                        if (childExt.ClipsOverflow)
                        {
                            ref var childSpec = ref arena.GetLayoutSpec(child);
                            ref var childBox = ref arena.GetBoxModel(child);
                            UpdateNodeScrollBounds(arena, extTable, child, in childSpec, in childExt, in childBox.BorderBox);
                        }
                    }
                    arena.ClearDirty(child, DirtyFlags.SubtreeDirty);
                }
            }

            child = arena.GetTopology(child).NextSibling;
        }

        return true;
    }

    private bool CanCutoffAtRelayoutBoundary(
        NodeArena arena,
        LayoutStyleTable? extTable,
        ArenaLayoutCache cache,
        NodeId node,
        LayoutRect viewportRect,
        out FinalLayoutEntry final)
    {
        if (!cache.TryGetFinal(node, _measurerEpoch, out final))
        {
            return false;
        }

        ref var spec = ref arena.GetLayoutSpec(node);
        var ext = extTable is not null ? extTable.GetUnchecked(node) : default;

        if (ext.Display != final.Display
            || ext.BoxSizing != final.BoxSizing
            || MathF.Abs(ext.AspectRatio - final.AspectRatio) > FloatEpsilon
            || ext.Position != final.Position
            || ext.AutoMargins != final.AutoMargins
            || ext.GridPlacement != final.GridPlacement
            || ext.AlignSelf != final.AlignSelf
            || ext.JustifySelf != final.JustifySelf
            || ext.Order != final.Order
            || MathF.Abs(spec.FlexGrow - final.FlexGrow) > FloatEpsilon
            || MathF.Abs(spec.FlexShrink - final.FlexShrink) > FloatEpsilon
            || ext.FlexBasis != final.FlexBasis)
        {
            return false;
        }

        // A RelayoutBoundary whose outer width or height is content-driven (non-definite on either axis)
        // can change its outer size when internal descendants mutate; fall back to ancestor relayout.
        if ((final.Flags & (FinalLayoutEntry.FlagDefiniteW | FinalLayoutEntry.FlagDefiniteH))
            != (FinalLayoutEntry.FlagDefiniteW | FinalLayoutEntry.FlagDefiniteH))
        {
            return false;
        }

        var prevCutoffFs = LayoutLength.SetElementFontSize(arena.GetVisualStyle(node).FontSize);
        try
        {
        var pctDims = GetStylePercentDims(node);
        if (ext.Position == PositionType.Relative)
        {
            var parent = arena.GetTopology(node).Parent;
            var cbIsRtl = (!parent.IsNone && arena.IsAlive(parent) ? arena.GetLayoutSpec(parent).Direction : spec.Direction) == LayoutDirection.Rtl;
            ComputeRelativeOffset(in ext, final.ParentContentWidth, final.ParentContentHeight, out var relDx, out var relDy, cbIsRtl);
            if (MathF.Abs(relDx - final.RelativeOffsetX) > FloatEpsilon
                || MathF.Abs(relDy - final.RelativeOffsetY) > FloatEpsilon)
            {
                return false;
            }
        }
        else if (ext.Position is PositionType.Absolute or PositionType.Fixed)
        {
            var cb = ext.Position == PositionType.Fixed ? viewportRect : final.AbsContainingBlock;
            var cbIsRtl = ResolvePositionedContainingBlockIsRtl(arena, extTable, node, ext.Position);
            if (!MatchesPositionedOuterBox(in spec, in ext, in pctDims, cb, cbIsRtl, in final))
            {
                return false;
            }
        }

        // Check every non-auto margin edge individually (even when another edge is auto).
        if (((ext.AutoMargins & AutoMarginEdges.Left) == 0 && MathF.Abs(spec.Margin.Left - final.ResolvedMargin.Left) > FloatEpsilon)
            || ((ext.AutoMargins & AutoMarginEdges.Right) == 0 && MathF.Abs(spec.Margin.Right - final.ResolvedMargin.Right) > FloatEpsilon)
            || ((ext.AutoMargins & AutoMarginEdges.Top) == 0 && MathF.Abs(spec.Margin.Top - final.ResolvedMargin.Top) > FloatEpsilon)
            || ((ext.AutoMargins & AutoMarginEdges.Bottom) == 0 && MathF.Abs(spec.Margin.Bottom - final.ResolvedMargin.Bottom) > FloatEpsilon))
        {
            return false;
        }

        var insetsH = spec.Padding.Horizontal + spec.Border.Horizontal;
        var insetsV = spec.Padding.Vertical + spec.Border.Vertical;

        var explicitW = ResolveWidthDimension(ext.Width, spec.HasExplicitWidth, spec.Width, final.ParentContentWidth, in pctDims);
        var hadExplicitW = (final.Flags & FinalLayoutEntry.FlagHadExplicitW) != 0;
        if (float.IsFinite(explicitW) != hadExplicitW)
        {
            return false;
        }
        var minW = MathF.Max(insetsH, ResolveMin(ext.MinWidth, spec.MinWidth, final.ParentContentWidth));
        var maxW = ResolveMax(ext.MaxWidth, final.ParentContentWidth);
        if (float.IsFinite(explicitW))
        {
            var expectedW = ClampMinMax(explicitW, minW, maxW);
            if (MathF.Abs(expectedW - final.BorderWidth) > FloatEpsilon)
            {
                return false;
            }
        }
        else if (MathF.Abs(ClampMinMax(final.BorderWidth, minW, maxW) - final.BorderWidth) > FloatEpsilon)
        {
            return false;
        }

        var explicitH = ResolveHeightDimension(ext.Height, spec.HasExplicitHeight, spec.Height, final.ParentContentHeight, in pctDims);
        var hadExplicitH = (final.Flags & FinalLayoutEntry.FlagHadExplicitH) != 0;
        if (float.IsFinite(explicitH) != hadExplicitH)
        {
            return false;
        }
        var minH = MathF.Max(insetsV, ResolveMin(ext.MinHeight, spec.MinHeight, final.ParentContentHeight));
        var maxH = ResolveMax(ext.MaxHeight, final.ParentContentHeight);
        if (float.IsFinite(explicitH))
        {
            var expectedH = ClampMinMax(explicitH, minH, maxH);
            if (MathF.Abs(expectedH - final.BorderHeight) > FloatEpsilon)
            {
                return false;
            }
        }
        else if (MathF.Abs(ClampMinMax(final.BorderHeight, minH, maxH) - final.BorderHeight) > FloatEpsilon)
        {
            return false;
        }

        return true;
        }
        finally
        {
            LayoutLength.SetElementFontSize(prevCutoffFs);
        }
    }

    private static byte ComputeInsetPresenceMask(in ExtendedLayoutStyle ext, float basisW, float basisH)
    {
        byte mask = 0;
        if (ext.InsetLeft.TryResolve(basisW, out _)) mask |= FinalLayoutEntry.InsetMaskLeft;
        if (ext.InsetRight.TryResolve(basisW, out _)) mask |= FinalLayoutEntry.InsetMaskRight;
        if (ext.InsetTop.TryResolve(basisH, out _)) mask |= FinalLayoutEntry.InsetMaskTop;
        if (ext.InsetBottom.TryResolve(basisH, out _)) mask |= FinalLayoutEntry.InsetMaskBottom;
        return mask;
    }

    private static bool MatchesPositionedOuterBox(
        in NodeLayoutSpec spec,
        in ExtendedLayoutStyle ext,
        in StylePercentDimensions pctDims,
        LayoutRect cb,
        bool cbIsRtl,
        in FinalLayoutEntry final)
    {
        var hasLeft = ext.InsetLeft.TryResolve(cb.Width, out var insetLeft);
        var hasRight = ext.InsetRight.TryResolve(cb.Width, out var insetRight);
        var hasTop = ext.InsetTop.TryResolve(cb.Height, out var insetTop);
        var hasBottom = ext.InsetBottom.TryResolve(cb.Height, out var insetBottom);

        byte currentInsetMask = 0;
        if (hasLeft) currentInsetMask |= FinalLayoutEntry.InsetMaskLeft;
        if (hasRight) currentInsetMask |= FinalLayoutEntry.InsetMaskRight;
        if (hasTop) currentInsetMask |= FinalLayoutEntry.InsetMaskTop;
        if (hasBottom) currentInsetMask |= FinalLayoutEntry.InsetMaskBottom;

        // Any inset added or cleared to Auto (e.g. leaving/entering static position or inset-stretch) must escape cutoff.
        if (currentInsetMask != final.InsetPresenceMask)
        {
            return false;
        }

        var autoL = (ext.AutoMargins & AutoMarginEdges.Left) != 0;
        var autoR = (ext.AutoMargins & AutoMarginEdges.Right) != 0;
        var autoT = (ext.AutoMargins & AutoMarginEdges.Top) != 0;
        var autoB = (ext.AutoMargins & AutoMarginEdges.Bottom) != 0;

        var mL = autoL ? 0f : spec.Margin.Left;
        var mR = autoR ? 0f : spec.Margin.Right;
        var mT = autoT ? 0f : spec.Margin.Top;
        var mB = autoB ? 0f : spec.Margin.Bottom;

        var insetsH = spec.Padding.Horizontal + spec.Border.Horizontal;
        var insetsV = spec.Padding.Vertical + spec.Border.Vertical;

        var explicitW = ResolveWidthDimension(ext.Width, spec.HasExplicitWidth, spec.Width, cb.Width, in pctDims);
        var explicitH = ResolveHeightDimension(ext.Height, spec.HasExplicitHeight, spec.Height, cb.Height, in pctDims);
        var hasExplicitW = float.IsFinite(explicitW);
        var hasExplicitH = float.IsFinite(explicitH);

        // Verify inset-stretched width/height mutations (e.g. changing right/bottom on an inset-stretched backdrop).
        if (!hasExplicitW && hasLeft && hasRight)
        {
            var minW = MathF.Max(insetsH, ResolveMin(ext.MinWidth, spec.MinWidth, cb.Width));
            var maxW = ResolveMax(ext.MaxWidth, cb.Width);
            var stretchedW = ClampMinMax(MathF.Max(0f, cb.Width - insetLeft - insetRight - mL - mR), minW, maxW);
            if (MathF.Abs(stretchedW - final.BorderWidth) > FloatEpsilon)
            {
                return false;
            }
        }

        if (!hasExplicitH && hasTop && hasBottom)
        {
            var minH = MathF.Max(insetsV, ResolveMin(ext.MinHeight, spec.MinHeight, cb.Height));
            var maxH = ResolveMax(ext.MaxHeight, cb.Height);
            var stretchedH = ClampMinMax(MathF.Max(0f, cb.Height - insetTop - insetBottom - mT - mB), minH, maxH);
            if (MathF.Abs(stretchedH - final.BorderHeight) > FloatEpsilon)
            {
                return false;
            }
        }

        if (hasLeft && hasRight)
        {
            var expectedX = SolvePositionedAxis(cb.X, cb.Width, true, insetLeft, true, insetRight, final.BorderWidth, autoL, autoR, ref mL, ref mR, final.BorderX, preferEnd: cbIsRtl);
            if (MathF.Abs(expectedX - final.BorderX) > FloatEpsilon) return false;
        }
        else if (hasLeft)
        {
            if (MathF.Abs((cb.X + insetLeft + mL) - final.BorderX) > FloatEpsilon) return false;
        }
        else if (hasRight)
        {
            if (MathF.Abs((cb.X + cb.Width - insetRight - mR - final.BorderWidth) - final.BorderX) > FloatEpsilon) return false;
        }

        if (hasTop && hasBottom)
        {
            var expectedY = SolvePositionedAxis(cb.Y, cb.Height, true, insetTop, true, insetBottom, final.BorderHeight, autoT, autoB, ref mT, ref mB, final.BorderY);
            if (MathF.Abs(expectedY - final.BorderY) > FloatEpsilon) return false;
        }
        else if (hasTop)
        {
            if (MathF.Abs((cb.Y + insetTop + mT) - final.BorderY) > FloatEpsilon) return false;
        }
        else if (hasBottom)
        {
            if (MathF.Abs((cb.Y + cb.Height - insetBottom - mB - final.BorderHeight) - final.BorderY) > FloatEpsilon) return false;
        }

        return true;
    }

    internal Size2F ComputeNodeSize(
        NodeArena arena,
        LayoutStyleTable? extTable,
        ArenaLayoutCache cache,
        NodeId node,
        float knownWidth,
        float knownHeight,
        float parentContentWidth,
        float parentContentHeight,
        AvailableSpace availWidth,
        AvailableSpace availHeight,
        ref LayoutCacheStatsAccumulator cacheStats,
        bool clampWidth = true,
        bool clampHeight = true)
    {
        ref var spec = ref arena.GetLayoutSpec(node);
        var ext = extTable is not null ? extTable.GetUnchecked(node) : default;
        if (ext.Display == LayoutDisplayMode.None)
        {
            return default;
        }

        var insetsH = spec.Padding.Horizontal + spec.Border.Horizontal;
        var insetsV = spec.Padding.Vertical + spec.Border.Vertical;
        var isContentBox = ext.BoxSizing == LayoutBoxSizing.ContentBox;

        var prevSizeFs = LayoutLength.SetElementFontSize(arena.GetVisualStyle(node).FontSize);
        float rawMinW, rawMaxW, rawMinH, rawMaxH;
        float resolvedMinW, resolvedMaxW, resolvedMinH, resolvedMaxH;
        float minW, maxW, minH, maxH;
        StylePercentDimensions pctDims;
        try
        {
            rawMinW = ResolveMin(ext.MinWidth, spec.MinWidth, parentContentWidth);
            rawMaxW = ResolveMax(ext.MaxWidth, parentContentWidth);
            rawMinH = ResolveMin(ext.MinHeight, spec.MinHeight, parentContentHeight);
            rawMaxH = ResolveMax(ext.MaxHeight, parentContentHeight);
            if (isContentBox)
            {
                if (rawMinW > 0f) rawMinW += insetsH;
                if (float.IsFinite(rawMaxW)) rawMaxW += insetsH;
                if (rawMinH > 0f) rawMinH += insetsV;
                if (float.IsFinite(rawMaxH)) rawMaxH += insetsV;
            }

            resolvedMinW = MathF.Max(insetsH, rawMinW);
            resolvedMaxW = rawMaxW;
            resolvedMinH = MathF.Max(insetsV, rawMinH);
            resolvedMaxH = rawMaxH;

            minW = clampWidth ? resolvedMinW : insetsH;
            maxW = clampWidth ? resolvedMaxW : float.PositiveInfinity;
            minH = clampHeight ? resolvedMinH : insetsV;
            maxH = clampHeight ? resolvedMaxH : float.PositiveInfinity;

            pctDims = GetStylePercentDims(node);

            if (!float.IsFinite(knownWidth))
            {
                var explicitW = ResolveWidthDimension(ext.Width, spec.HasExplicitWidth, spec.Width, parentContentWidth, in pctDims);
                if (float.IsFinite(explicitW))
                {
                    if (isContentBox) explicitW += insetsH;
                    knownWidth = ClampMinMax(explicitW, minW, maxW);
                }
            }

            if (!float.IsFinite(knownHeight))
            {
                var explicitH = ResolveHeightDimension(ext.Height, spec.HasExplicitHeight, spec.Height, parentContentHeight, in pctDims);
                if (float.IsFinite(explicitH))
                {
                    if (isContentBox) explicitH += insetsV;
                    knownHeight = ClampMinMax(explicitH, minH, maxH);
                }
            }
        }
        finally
        {
            LayoutLength.SetElementFontSize(prevSizeFs);
        }

        // CSS aspect-ratio: derive missing definite dimension from the other definite dimension
        if (ext.AspectRatio > 0f && float.IsFinite(ext.AspectRatio))
        {
            if (float.IsFinite(knownWidth) && !float.IsFinite(knownHeight))
            {
                var derivedH = isContentBox
                    ? MathF.Max(0f, knownWidth - insetsH) / ext.AspectRatio + insetsV
                    : knownWidth / ext.AspectRatio;
                knownHeight = ClampMinMax(derivedH, minH, maxH);
            }
            else if (float.IsFinite(knownHeight) && !float.IsFinite(knownWidth))
            {
                var derivedW = isContentBox
                    ? MathF.Max(0f, knownHeight - insetsV) * ext.AspectRatio + insetsH
                    : knownHeight * ext.AspectRatio;
                knownWidth = ClampMinMax(derivedW, minW, maxW);
            }
        }

        if (float.IsFinite(knownWidth) && float.IsFinite(knownHeight))
        {
            return new Size2F(MathF.Max(0f, knownWidth), MathF.Max(0f, knownHeight));
        }

        // Normalize percentage parent keys: nodes without %/css dimensions are independent of parentContentW/H,
        // preventing spurious cache misses across deep nested auto-sized flex trees (O(2^n) -> O(n)).
        var usesPercentW = ext.Width.IsPercent || ext.MinWidth.IsPercent || ext.MaxWidth.IsPercent
            || ext.Width.IsCss || ext.MinWidth.IsCss || ext.MaxWidth.IsCss || pctDims.HasWidthPercent;
        var usesPercentH = ext.Height.IsPercent || ext.MinHeight.IsPercent || ext.MaxHeight.IsPercent
            || ext.Height.IsCss || ext.MinHeight.IsCss || ext.MaxHeight.IsCss || pctDims.HasHeightPercent;
        var keyParentW = usesPercentW ? parentContentWidth : float.NaN;
        var keyParentH = usesPercentH ? parentContentHeight : float.NaN;

        var effectiveClampW = clampWidth && (resolvedMinW > insetsH || float.IsFinite(resolvedMaxW));
        var effectiveClampH = clampHeight && (resolvedMinH > insetsV || float.IsFinite(resolvedMaxH));
        var availWKind = (byte)availWidth.Kind;
        var availHKind = (byte)availHeight.Kind;
        var slotIndex = ArenaLayoutCache.ComputeMeasureSlot(knownWidth, knownHeight, availWKind, availHKind);

        if (EnableMeasureCache
            && cache.TryGetMeasure(
                arena,
                node,
                _passId,
                _measurerEpoch,
                slotIndex,
                knownWidth,
                knownHeight,
                keyParentW,
                keyParentH,
                availWKind,
                availWidth.Value,
                availHKind,
                availHeight.Value,
                effectiveClampW,
                effectiveClampH,
                out var cachedW,
                out var cachedH))
        {
            cacheStats.MeasureHits++;
            return new Size2F(cachedW, cachedH);
        }

        cacheStats.MeasureMisses++;

        Size2F result;
        var topology = arena.GetTopology(node);
        if (ext.Display == LayoutDisplayMode.None)
        {
            return default;
        }
        if (ext.Display == LayoutDisplayMode.Grid)
        {
            var dummyLaidOut = 0;
            var dummyBoundaries = 0;
            result = GridLayoutEngine.ComputeGridContainer(
                this,
                arena,
                extTable,
                cache,
                node,
                in spec,
                in ext,
                RunMode.ComputeSize,
                knownWidth: knownWidth,
                knownHeight: knownHeight,
                hasDefiniteWidthForPercent: float.IsFinite(knownWidth),
                hasDefiniteHeightForPercent: float.IsFinite(knownHeight),
                availWidth: availWidth,
                availHeight: availHeight,
                minWidth: minW,
                maxWidth: maxW,
                minHeight: minH,
                maxHeight: maxH,
                originX: 0f,
                originY: 0f,
                viewportRect: default,
                absContainingBlock: default,
                ref dummyLaidOut,
                ref dummyBoundaries,
                ref cacheStats);
        }
        else if (topology.ChildCount > 0)
        {
            var dummyLaidOut = 0;
            var dummyBoundaries = 0;
            result = ComputeFlexContainer(
                arena,
                extTable,
                cache,
                node,
                in spec,
                in ext,
                RunMode.ComputeSize,
                knownWidth: knownWidth,
                knownHeight: knownHeight,
                hasDefiniteWidthForPercent: float.IsFinite(knownWidth),
                hasDefiniteHeightForPercent: float.IsFinite(knownHeight),
                availWidth: availWidth,
                availHeight: availHeight,
                minWidth: minW,
                maxWidth: maxW,
                minHeight: minH,
                maxHeight: maxH,
                originX: 0f,
                originY: 0f,
                viewportRect: default,
                absContainingBlock: default,
                ref dummyLaidOut,
                ref dummyBoundaries,
                ref cacheStats);
        }
        else
        {
            result = MeasureLeafNode(arena, node, knownWidth, knownHeight, availWidth, availHeight, insetsH, insetsV, minW, maxW, minH, maxH);
        }

        if (EnableMeasureCache)
        {
            cache.StoreMeasure(
                arena,
                node,
                _passId,
                _measurerEpoch,
                slotIndex,
                knownWidth,
                knownHeight,
                keyParentW,
                keyParentH,
                availWKind,
                availWidth.Value,
                availHKind,
                availHeight.Value,
                effectiveClampW,
                effectiveClampH,
                result.Width,
                result.Height);
        }

        return result;
    }

    private Size2F MeasureLeafNode(
        NodeArena arena,
        NodeId node,
        float knownWidth,
        float knownHeight,
        AvailableSpace availWidth,
        AvailableSpace availHeight,
        float insetsH,
        float insetsV,
        float minW,
        float maxW,
        float minH,
        float maxH)
    {
        var isText = arena.GetTag(node) is ElementTag.Text or ElementTag.Input || arena.GetText(node) is { Length: > 0 };
        if (!isText)
        {
            var w = float.IsFinite(knownWidth) ? MathF.Max(0f, knownWidth) : ClampMinMax(insetsH, minW, maxW);
            var h = float.IsFinite(knownHeight) ? MathF.Max(0f, knownHeight) : ClampMinMax(insetsV, minH, maxH);
            return new Size2F(w, h);
        }

        float innerMaxW;
        if (float.IsFinite(knownWidth))
        {
            innerMaxW = MathF.Max(0f, knownWidth - insetsH);
        }
        else if (availWidth.Kind == AvailableSpaceKind.Definite)
        {
            var capW = float.IsFinite(maxW) ? MathF.Min(availWidth.Value, maxW) : availWidth.Value;
            innerMaxW = MathF.Max(0f, capW - insetsH);
        }
        else if (availWidth.Kind == AvailableSpaceKind.MinContent)
        {
            innerMaxW = 0f;
        }
        else
        {
            innerMaxW = float.IsFinite(maxW) ? MathF.Max(0f, maxW - insetsH) : float.PositiveInfinity;
        }

        var metrics = MeasureNodeText(arena, node, innerMaxW);
        var rawTextW = availWidth.Kind == AvailableSpaceKind.MinContent && !float.IsFinite(knownWidth)
            ? metrics.MinIntrinsicWidth
            : metrics.Width;

        var finalW = float.IsFinite(knownWidth)
            ? MathF.Max(0f, knownWidth)
            : ClampMinMax(MathF.Ceiling(rawTextW) + insetsH, minW, maxW);

        // If clamping width changed the wrapping width from what we measured at, re-measure height once.
        if (!float.IsFinite(knownHeight) && !float.IsFinite(knownWidth))
        {
            var finalInnerW = MathF.Max(0f, finalW - insetsH);
            if (float.IsFinite(innerMaxW) && MathF.Abs(finalInnerW - innerMaxW) > 0.5f && finalInnerW > innerMaxW)
            {
                metrics = MeasureNodeText(arena, node, finalInnerW);
            }
        }

        var finalH = float.IsFinite(knownHeight)
            ? MathF.Max(0f, knownHeight)
            : ClampMinMax(metrics.Height + insetsV, minH, maxH);

        return new Size2F(finalW, finalH);
    }

    private Size2F ComputeFlexContainer(
        NodeArena arena,
        LayoutStyleTable? extTable,
        ArenaLayoutCache cache,
        NodeId node,
        in NodeLayoutSpec spec,
        in ExtendedLayoutStyle ext,
        RunMode mode,
        float knownWidth,
        float knownHeight,
        bool hasDefiniteWidthForPercent,
        bool hasDefiniteHeightForPercent,
        AvailableSpace availWidth,
        AvailableSpace availHeight,
        float minWidth,
        float maxWidth,
        float minHeight,
        float maxHeight,
        float originX,
        float originY,
        LayoutRect viewportRect,
        LayoutRect absContainingBlock,
        ref int laidOut,
        ref int boundariesHit,
        ref LayoutCacheStatsAccumulator cacheStats)
    {
        var isRtl = spec.Direction == LayoutDirection.Rtl;
        var direction = ext.HasFlexDirection
            ? ext.FlexDirection
            : (spec.IsFlexRow ? FlexDirection.Row : FlexDirection.Column);
        var isRow = direction is FlexDirection.Row or FlexDirection.RowReverse;
        var isMainReverse = isRow ? ((direction == FlexDirection.RowReverse) ^ isRtl) : (direction == FlexDirection.ColumnReverse);
        var isWrap = ext.FlexWrap != FlexWrap.NoWrap;
        var isWrapReverse = ext.FlexWrap == FlexWrap.WrapReverse;
        var isCrossReverse = isRow ? isWrapReverse : (isWrapReverse ^ isRtl);

        var justifyContent = ext.HasJustifyContent ? ext.JustifyContent : (JustifyContent)spec.JustifyContent;
        var alignItems = ext.HasAlignItems ? ext.AlignItems : (AlignItems)spec.AlignItems;
        var alignContent = ext.AlignContent;

        var colGap = MathF.Max(0f, ext.HasColumnGap ? ext.ColumnGap : spec.Gap);
        var rowGap = MathF.Max(0f, ext.HasRowGap ? ext.RowGap : spec.Gap);
        var mainGap = isRow ? colGap : rowGap;
        var crossGap = isRow ? rowGap : colGap;

        var padBorderL = spec.Padding.Left + spec.Border.Left;
        var padBorderR = spec.Padding.Right + spec.Border.Right;
        var padBorderT = spec.Padding.Top + spec.Border.Top;
        var padBorderB = spec.Padding.Bottom + spec.Border.Bottom;
        var insetsH = padBorderL + padBorderR;
        var insetsV = padBorderT + padBorderB;
        var mainInsets = isRow ? insetsH : insetsV;
        var crossInsets = isRow ? insetsV : insetsH;

        var containerContentW = float.IsFinite(knownWidth) ? MathF.Max(0f, knownWidth - insetsH) : float.NaN;
        var containerContentH = float.IsFinite(knownHeight) ? MathF.Max(0f, knownHeight - insetsV) : float.NaN;
        // W3C CSS Flexbox §9.8: an auto-sized container's intrinsic size does not become a definite percentage basis.
        var percentBasisW = hasDefiniteWidthForPercent ? containerContentW : float.NaN;
        var percentBasisH = hasDefiniteHeightForPercent ? containerContentH : float.NaN;
        var percentBasisMain = isRow ? percentBasisW : percentBasisH;

        var innerAvailW = ComputeInnerAvailableSpace(knownWidth, availWidth, maxWidth, insetsH);
        var innerAvailH = ComputeInnerAvailableSpace(knownHeight, availHeight, maxHeight, insetsV);

        var mainAvail = isRow ? innerAvailW : innerAvailH;
        var crossAvail = isRow ? innerAvailH : innerAvailW;
        var mainScrollable = isRow ? ext.IsScrollableX : ext.IsScrollableY;
        var containerMainDefinite = isRow ? containerContentW : containerContentH;
        var containerCrossDefinite = isRow ? containerContentH : containerContentW;

        var containerMinMain = isRow ? minWidth : minHeight;
        var containerMaxMain = isRow ? maxWidth : maxHeight;
        var containerMinCross = isRow ? minHeight : minWidth;
        var containerMaxCross = isRow ? maxHeight : maxWidth;

        var topology = arena.GetTopology(node);
        var itemCount = topology.ChildCount;
        var items = ArrayPool<FlexItem>.Shared.Rent(itemCount);
        var lines = ArrayPool<FlexLine>.Shared.Rent(Math.Max(1, itemCount));
        NodeId[]? outOfFlow = null;
        var outOfFlowCount = 0;

        try
        {
            // Step 1: Collect in-flow flex items (excluding position: absolute/fixed) & record out-of-flow nodes.
            var collected = 0;
            var needsSort = false;
            var prevOrder = int.MinValue;
            var child = topology.FirstChild;
            while (!child.IsNone)
            {
                var ce = extTable is not null ? extTable.GetUnchecked(child) : default;
                if (ce.Display == LayoutDisplayMode.None)
                {
                    if (mode == RunMode.PerformLayout)
                    {
                        ref var hiddenBox = ref arena.GetBoxModel(child);
                        hiddenBox.Margin = default;
                        hiddenBox.Border = default;
                        hiddenBox.Padding = default;
                        hiddenBox.BorderBox = default;
                        arena.ClearDirty(child, DirtyFlags.Layout | DirtyFlags.SubtreeDirty);
                    }
                    child = arena.GetTopology(child).NextSibling;
                    continue;
                }
                if (ce.Position is PositionType.Absolute or PositionType.Fixed)
                {
                    if (mode == RunMode.PerformLayout)
                    {
                        outOfFlow ??= ArrayPool<NodeId>.Shared.Rent(itemCount);
                        outOfFlow[outOfFlowCount++] = child;
                    }
                    child = arena.GetTopology(child).NextSibling;
                    continue;
                }

                ref var cs = ref arena.GetLayoutSpec(child);
                var order = ce.Order;
                if (collected > 0 && order < prevOrder)
                {
                    needsSort = true;
                }
                prevOrder = order;

                ref var item = ref items[collected];
                item = default;
                item.Node = child;
                item.SourceIndex = collected;
                item.Order = order;
                item.Position = ce.Position;
                var prevChildFs = LayoutLength.SetElementFontSize(arena.GetVisualStyle(child).FontSize);
                try
                {
                if (ce.Position == PositionType.Relative)
                {
                    ComputeRelativeOffset(in ce, percentBasisW, percentBasisH, out item.RelOffsetX, out item.RelOffsetY, isRtl);
                }

                item.FlexGrow = MathF.Max(0f, cs.FlexGrow);
                // Inside a scroll container along its scrollable main axis, items without an explicit flex-shrink
                // preserve their natural content size so the container overflows and becomes scrollable instead of squishing children.
                item.FlexShrink = (mainScrollable && !ce.HasFlexShrink)
                    ? 0f
                    : MathF.Max(0f, ce.HasFlexShrink ? ce.FlexShrink : cs.FlexShrink);
                item.AutoMargins = ce.AutoMargins;
                item.EffectiveAlign = ResolveAlignSelf(ce.AlignSelf, alignItems);

                item.MarginTop = (ce.AutoMargins & AutoMarginEdges.Top) != 0 ? 0f : cs.Margin.Top;
                item.MarginRight = (ce.AutoMargins & AutoMarginEdges.Right) != 0 ? 0f : cs.Margin.Right;
                item.MarginBottom = (ce.AutoMargins & AutoMarginEdges.Bottom) != 0 ? 0f : cs.Margin.Bottom;
                item.MarginLeft = (ce.AutoMargins & AutoMarginEdges.Left) != 0 ? 0f : cs.Margin.Left;

                if (isRow)
                {
                    item.MarginMainStart = isMainReverse ? item.MarginRight : item.MarginLeft;
                    item.MarginMainEnd = isMainReverse ? item.MarginLeft : item.MarginRight;
                    item.MarginCrossBefore = item.MarginTop;
                    item.MarginCrossAfter = item.MarginBottom;
                }
                else
                {
                    item.MarginMainStart = isMainReverse ? item.MarginBottom : item.MarginTop;
                    item.MarginMainEnd = isMainReverse ? item.MarginTop : item.MarginBottom;
                    item.MarginCrossBefore = item.MarginLeft;
                    item.MarginCrossAfter = item.MarginRight;
                }

                // Step 3 (inline): Resolve item min/max, box-sizing, aspect-ratio, flex-basis, and hypothetical main size.
                var itemInsetsH = cs.Padding.Horizontal + cs.Border.Horizontal;
                var itemInsetsV = cs.Padding.Vertical + cs.Border.Vertical;
                var itemContentBox = ce.BoxSizing == LayoutBoxSizing.ContentBox;
                var rawItemMinW = ResolveMin(ce.MinWidth, cs.MinWidth, percentBasisW);
                var rawItemMaxW = ResolveMax(ce.MaxWidth, percentBasisW);
                var rawItemMinH = ResolveMin(ce.MinHeight, cs.MinHeight, percentBasisH);
                var rawItemMaxH = ResolveMax(ce.MaxHeight, percentBasisH);
                if (itemContentBox)
                {
                    if (rawItemMinW > 0f) rawItemMinW += itemInsetsH;
                    if (float.IsFinite(rawItemMaxW)) rawItemMaxW += itemInsetsH;
                    if (rawItemMinH > 0f) rawItemMinH += itemInsetsV;
                    if (float.IsFinite(rawItemMaxH)) rawItemMaxH += itemInsetsV;
                }
                var itemMinW = MathF.Max(itemInsetsH, rawItemMinW);
                var itemMaxW = rawItemMaxW;
                var itemMinH = MathF.Max(itemInsetsV, rawItemMinH);
                var itemMaxH = rawItemMaxH;

                item.MinMain = isRow ? itemMinW : itemMinH;
                item.MaxMain = isRow ? itemMaxW : itemMaxH;
                item.MinCross = isRow ? itemMinH : itemMinW;
                item.MaxCross = isRow ? itemMaxH : itemMaxW;

                var itemPct = GetStylePercentDims(item.Node);
                var itemExplicitW = ResolveWidthDimension(ce.Width, cs.HasExplicitWidth, cs.Width, percentBasisW, in itemPct);
                var itemExplicitH = ResolveHeightDimension(ce.Height, cs.HasExplicitHeight, cs.Height, percentBasisH, in itemPct);
                if (itemContentBox)
                {
                    if (float.IsFinite(itemExplicitW)) itemExplicitW += itemInsetsH;
                    if (float.IsFinite(itemExplicitH)) itemExplicitH += itemInsetsV;
                }
                if (ce.AspectRatio > 0f && float.IsFinite(ce.AspectRatio))
                {
                    if (float.IsFinite(itemExplicitW) && !float.IsFinite(itemExplicitH))
                    {
                        var clampedW = ClampMinMax(itemExplicitW, itemMinW, itemMaxW);
                        itemExplicitH = itemContentBox
                            ? MathF.Max(0f, clampedW - itemInsetsH) / ce.AspectRatio + itemInsetsV
                            : clampedW / ce.AspectRatio;
                    }
                    else if (float.IsFinite(itemExplicitH) && !float.IsFinite(itemExplicitW))
                    {
                        var clampedH = ClampMinMax(itemExplicitH, itemMinH, itemMaxH);
                        itemExplicitW = itemContentBox
                            ? MathF.Max(0f, clampedH - itemInsetsV) * ce.AspectRatio + itemInsetsH
                            : clampedH * ce.AspectRatio;
                    }
                }
                var itemExplicitMain = isRow ? itemExplicitW : itemExplicitH;
                var itemExplicitCross = isRow ? itemExplicitH : itemExplicitW;
                item.HasDefiniteCross = float.IsFinite(itemExplicitCross);

                float flexBase;
                if (!ce.FlexBasis.IsAuto && ce.FlexBasis.TryResolve(percentBasisMain, out var resolvedBasis))
                {
                    flexBase = MathF.Max(0f, resolvedBasis);
                    item.HasDefiniteMain = true;
                }
                else if (float.IsFinite(itemExplicitMain))
                {
                    flexBase = MathF.Max(0f, itemExplicitMain);
                    item.HasDefiniteMain = true;
                }
                else
                {
                    item.HasDefiniteMain = false;
                    // Measure intrinsic main size via ComputeNodeSize (backed by 9-slot cache).
                    var childKnownCross = float.NaN;
                    if (item.HasDefiniteCross)
                    {
                        childKnownCross = ClampMinMax(itemExplicitCross, item.MinCross, item.MaxCross);
                    }
                    else if (!isWrap
                        && float.IsFinite(containerCrossDefinite)
                        && item.EffectiveAlign == AlignItems.Stretch
                        && !HasCrossAutoMargins(item.AutoMargins, isRow))
                    {
                        childKnownCross = ClampMinMax(containerCrossDefinite - item.MarginCross, item.MinCross, item.MaxCross);
                    }

                    var childAvailMain = mainAvail.Kind == AvailableSpaceKind.MinContent
                        ? AvailableSpace.MinContent
                        : AvailableSpace.MaxContent;
                    var childAvailCross = crossAvail.IsDefinite
                        ? AvailableSpace.Definite(MathF.Max(0f, crossAvail.Value - item.MarginCross))
                        : crossAvail;

                    var measured = isRow
                        ? ComputeNodeSize(
                            arena, extTable, cache, child,
                            knownWidth: float.NaN,
                            knownHeight: childKnownCross,
                            parentContentWidth: percentBasisW,
                            parentContentHeight: percentBasisH,
                            availWidth: childAvailMain,
                            availHeight: childAvailCross,
                            ref cacheStats,
                            clampWidth: false,
                            clampHeight: true)
                        : ComputeNodeSize(
                            arena, extTable, cache, child,
                            knownWidth: childKnownCross,
                            knownHeight: float.NaN,
                            parentContentWidth: percentBasisW,
                            parentContentHeight: percentBasisH,
                            availWidth: childAvailCross,
                            availHeight: childAvailMain,
                            ref cacheStats,
                            clampWidth: true,
                            clampHeight: false);

                    flexBase = isRow ? measured.Width : measured.Height;
                }

                item.FlexBaseSize = flexBase;
                item.HypotheticalMainSize = ClampMinMax(flexBase, item.MinMain, item.MaxMain);
                }
                finally
                {
                    LayoutLength.SetElementFontSize(prevChildFs);
                }

                collected++;
                child = arena.GetTopology(child).NextSibling;
            }

            if (collected == 0)
            {
                if (mode == RunMode.ComputeSize)
                {
                    var emptyW = float.IsFinite(knownWidth) ? knownWidth : ClampMinMax(insetsH, minWidth, maxWidth);
                    var emptyH = float.IsFinite(knownHeight) ? knownHeight : ClampMinMax(insetsV, minHeight, maxHeight);
                    return new Size2F(emptyW, emptyH);
                }

                // Still lay out out-of-flow (absolute/fixed) children even when there are no in-flow children.
                if (outOfFlowCount > 0)
                {
                    var emptyContentBox = new LayoutRect(originX + padBorderL, originY + padBorderT, containerContentW, containerContentH);
                    var nextAbsCB = ComputeNextAbsContainingBlock(in spec, in ext, originX, originY, knownWidth, knownHeight, absContainingBlock);
                    for (var i = 0; i < outOfFlowCount; i++)
                    {
                        LayoutOutOfFlowChild(
                            arena, extTable!, cache, outOfFlow![i],
                            emptyContentBox, isRow, isMainReverse, isCrossReverse, justifyContent, alignItems,
                            viewportRect, nextAbsCB, ref laidOut, ref boundariesHit, ref cacheStats);
                    }
                }
                return new Size2F(knownWidth, knownHeight);
            }

            if (needsSort)
            {
                items.AsSpan(0, collected).Sort(default(FlexItemOrderComparer));
            }

            // Step 4: Collect flex items into flex lines (NoWrap / Wrap / WrapReverse).
            var lineCount = 0;
            if (!isWrap || !mainAvail.IsDefinite)
            {
                lines[0] = new FlexLine { StartIndex = 0, Count = collected };
                lineCount = 1;
            }
            else
            {
                var maxLineMain = mainAvail.Value;
                var lineStart = 0;
                var lineMain = 0f;
                var lineItemCount = 0;

                for (var i = 0; i < collected; i++)
                {
                    var itemOuter = items[i].HypotheticalMainSize + items[i].MarginMain;
                    var gapBefore = lineItemCount > 0 ? mainGap : 0f;
                    if (lineItemCount > 0 && lineMain + gapBefore + itemOuter > maxLineMain + FloatEpsilon)
                    {
                        lines[lineCount++] = new FlexLine { StartIndex = lineStart, Count = lineItemCount };
                        lineStart = i;
                        lineMain = itemOuter;
                        lineItemCount = 1;
                    }
                    else
                    {
                        lineMain += gapBefore + itemOuter;
                        lineItemCount++;
                    }
                }

                if (lineItemCount > 0)
                {
                    lines[lineCount++] = new FlexLine { StartIndex = lineStart, Count = lineItemCount };
                }
            }

            // Determine container used inner main size.
            float containerMainSize;
            if (float.IsFinite(containerMainDefinite))
            {
                containerMainSize = containerMainDefinite;
            }
            else
            {
                var widestLine = 0f;
                for (var l = 0; l < lineCount; l++)
                {
                    ref var line = ref lines[l];
                    var lineSum = mainGap * Math.Max(0, line.Count - 1);
                    for (var i = 0; i < line.Count; i++)
                    {
                        ref var item = ref items[line.StartIndex + i];
                        lineSum += item.HypotheticalMainSize + item.MarginMain;
                    }
                    if (lineSum > widestLine) widestLine = lineSum;
                }
                var borderMain = ClampMinMax(widestLine + mainInsets, containerMinMain, containerMaxMain);
                containerMainSize = MathF.Max(0f, borderMain - mainInsets);
            }

            // Step 5: Resolve flexible lengths per line (W3C CSS Flexbox §9.7).
            for (var l = 0; l < lineCount; l++)
            {
                ref var line = ref lines[l];
                ResolveLineFlexibleLengths(items, line.StartIndex, line.Count, containerMainSize, mainGap);
            }

            // Step 6: Determine hypothetical cross size of each item and cross size of each line.
            var totalCrossGaps = crossGap * Math.Max(0, lineCount - 1);
            var sumLineCross = totalCrossGaps;

            for (var l = 0; l < lineCount; l++)
            {
                ref var line = ref lines[l];
                var singleLineDefiniteCross = !isWrap && float.IsFinite(containerCrossDefinite);
                var maxItemCross = 0f;
                var maxBaselineAscent = 0f;
                var maxBaselineDescent = 0f;
                var hasBaselineItem = false;

                for (var i = 0; i < line.Count; i++)
                {
                    ref var item = ref items[line.StartIndex + i];
                    if (item.HasDefiniteCross)
                    {
                        ref var cs = ref arena.GetLayoutSpec(item.Node);
                        var ce = extTable is not null ? extTable.GetUnchecked(item.Node) : default;
                        var itemPct = GetStylePercentDims(item.Node);
                        var isCb = ce.BoxSizing == LayoutBoxSizing.ContentBox;
                        var prevCrossFs = LayoutLength.SetElementFontSize(arena.GetVisualStyle(item.Node).FontSize);
                        float rawW, rawH;
                        try
                        {
                            rawW = ResolveWidthDimension(ce.Width, cs.HasExplicitWidth, cs.Width, percentBasisW, in itemPct);
                            rawH = ResolveHeightDimension(ce.Height, cs.HasExplicitHeight, cs.Height, percentBasisH, in itemPct);
                        }
                        finally
                        {
                            LayoutLength.SetElementFontSize(prevCrossFs);
                        }
                        if (isCb)
                        {
                            if (float.IsFinite(rawW)) rawW += cs.Padding.Horizontal + cs.Border.Horizontal;
                            if (float.IsFinite(rawH)) rawH += cs.Padding.Vertical + cs.Border.Vertical;
                        }
                        if (ce.AspectRatio > 0f && float.IsFinite(ce.AspectRatio))
                        {
                            if (isRow && !float.IsFinite(rawH))
                            {
                                rawH = isCb
                                    ? MathF.Max(0f, item.TargetMainSize - (cs.Padding.Horizontal + cs.Border.Horizontal)) / ce.AspectRatio + (cs.Padding.Vertical + cs.Border.Vertical)
                                    : item.TargetMainSize / ce.AspectRatio;
                            }
                            else if (!isRow && !float.IsFinite(rawW))
                            {
                                rawW = isCb
                                    ? MathF.Max(0f, item.TargetMainSize - (cs.Padding.Vertical + cs.Border.Vertical)) * ce.AspectRatio + (cs.Padding.Horizontal + cs.Border.Horizontal)
                                    : item.TargetMainSize * ce.AspectRatio;
                            }
                        }
                        var rawCross = isRow ? rawH : rawW;
                        item.HypotheticalCrossSize = ClampMinMax(rawCross, item.MinCross, item.MaxCross);
                    }
                    else if (singleLineDefiniteCross
                        && item.EffectiveAlign == AlignItems.Stretch
                        && !HasCrossAutoMargins(item.AutoMargins, isRow))
                    {
                        item.HypotheticalCrossSize = ClampMinMax(containerCrossDefinite - item.MarginCross, item.MinCross, item.MaxCross);
                    }
                    else
                    {
                        var childAvailCross = crossAvail.IsDefinite
                            ? AvailableSpace.Definite(MathF.Max(0f, crossAvail.Value - item.MarginCross))
                            : crossAvail;

                        var measured = isRow
                            ? ComputeNodeSize(
                                arena, extTable, cache, item.Node,
                                knownWidth: item.TargetMainSize,
                                knownHeight: float.NaN,
                                parentContentWidth: percentBasisW,
                                parentContentHeight: percentBasisH,
                                availWidth: AvailableSpace.Definite(item.TargetMainSize),
                                availHeight: childAvailCross,
                                ref cacheStats)
                            : ComputeNodeSize(
                                arena, extTable, cache, item.Node,
                                knownWidth: float.NaN,
                                knownHeight: item.TargetMainSize,
                                parentContentWidth: percentBasisW,
                                parentContentHeight: percentBasisH,
                                availWidth: childAvailCross,
                                availHeight: AvailableSpace.Definite(item.TargetMainSize),
                                ref cacheStats);

                        var rawCross = isRow ? measured.Height : measured.Width;
                        item.HypotheticalCrossSize = ClampMinMax(rawCross, item.MinCross, item.MaxCross);
                    }

                    var outerCross = item.HypotheticalCrossSize + item.MarginCross;
                    if (outerCross > maxItemCross) maxItemCross = outerCross;

                    // W3C CSS Flexbox §9.4: collect first-baseline ascent/descent for baseline-aligned row items.
                    if (isRow && !isCrossReverse && item.EffectiveAlign == AlignItems.Baseline && !HasCrossAutoMargins(item.AutoMargins, isRow))
                    {
                        var bl = ComputeFirstBaselineFromBorderTop(arena, extTable, item.Node, item.TargetMainSize, item.HypotheticalCrossSize, item.MarginBottom);
                        item.FirstBaseline = bl;
                        var ascent = item.MarginTop + bl;
                        var descent = MathF.Max(0f, (item.HypotheticalCrossSize + item.MarginBottom) - bl);
                        if (ascent > maxBaselineAscent) maxBaselineAscent = ascent;
                        if (descent > maxBaselineDescent) maxBaselineDescent = descent;
                        hasBaselineItem = true;
                    }
                }

                if (hasBaselineItem)
                {
                    line.MaxBaseline = maxBaselineAscent;
                    var baselineLineCross = maxBaselineAscent + maxBaselineDescent;
                    if (baselineLineCross > maxItemCross) maxItemCross = baselineLineCross;
                }

                line.CrossSize = singleLineDefiniteCross ? containerCrossDefinite : maxItemCross;
                sumLineCross += line.CrossSize;
            }

            // Determine container used inner cross size.
            float containerCrossSize;
            if (float.IsFinite(containerCrossDefinite))
            {
                containerCrossSize = containerCrossDefinite;
            }
            else
            {
                var borderCross = ClampMinMax(sumLineCross + crossInsets, containerMinCross, containerMaxCross);
                containerCrossSize = MathF.Max(0f, borderCross - crossInsets);
                if (!isWrap && lineCount == 1)
                {
                    lines[0].CrossSize = containerCrossSize;
                    sumLineCross = containerCrossSize;
                }
            }

            // Short-circuit for ComputeSize mode: we now have exact container dimensions.
            if (mode == RunMode.ComputeSize)
            {
                var resultW = isRow ? (containerMainSize + mainInsets) : (containerCrossSize + crossInsets);
                var resultH = isRow ? (containerCrossSize + crossInsets) : (containerMainSize + mainInsets);
                return new Size2F(MathF.Max(0f, resultW), MathF.Max(0f, resultH));
            }

            // Multi-line align-content: stretch distributes remaining positive cross space across lines.
            if (isWrap && alignContent == AlignContent.Stretch && lineCount > 0)
            {
                var leftoverCross = containerCrossSize - sumLineCross;
                if (leftoverCross > 0f)
                {
                    var extraPerLine = leftoverCross / lineCount;
                    for (var l = 0; l < lineCount; l++)
                    {
                        lines[l].CrossSize += extraPerLine;
                    }
                    sumLineCross += leftoverCross;
                }
            }

            // Resolve used cross size per item (stretch auto cross-size items to line cross size).
            for (var l = 0; l < lineCount; l++)
            {
                ref var line = ref lines[l];
                for (var i = 0; i < line.Count; i++)
                {
                    ref var item = ref items[line.StartIndex + i];
                    if (!item.HasDefiniteCross
                        && item.EffectiveAlign == AlignItems.Stretch
                        && !HasCrossAutoMargins(item.AutoMargins, isRow))
                    {
                        item.UsedCrossSize = ClampMinMax(line.CrossSize - item.MarginCross, item.MinCross, item.MaxCross);
                    }
                    else
                    {
                        item.UsedCrossSize = item.HypotheticalCrossSize;
                    }
                }
            }

            // Step 7: Main-axis alignment (margin: auto takes priority over justify-content).
            var autoMainStartFlag = GetMainStartAutoFlag(isRow, isMainReverse);
            var autoMainEndFlag = GetMainEndAutoFlag(isRow, isMainReverse);

            for (var l = 0; l < lineCount; l++)
            {
                ref var line = ref lines[l];
                var lineGaps = mainGap * Math.Max(0, line.Count - 1);
                var usedMain = lineGaps;
                var autoMainCount = 0;

                for (var i = 0; i < line.Count; i++)
                {
                    ref var item = ref items[line.StartIndex + i];
                    usedMain += item.TargetMainSize + item.MarginMain;
                    if ((item.AutoMargins & autoMainStartFlag) != 0) autoMainCount++;
                    if ((item.AutoMargins & autoMainEndFlag) != 0) autoMainCount++;
                }

                var freeMain = containerMainSize - usedMain;
                var cursorMain = 0f;
                var extraGap = 0f;

                if (freeMain > 0f && autoMainCount > 0)
                {
                    var perAuto = freeMain / autoMainCount;
                    for (var i = 0; i < line.Count; i++)
                    {
                        ref var item = ref items[line.StartIndex + i];
                        if ((item.AutoMargins & autoMainStartFlag) != 0)
                        {
                            item.MarginMainStart = perAuto;
                            SetPhysicalMargin(ref item, autoMainStartFlag, perAuto);
                        }
                        if ((item.AutoMargins & autoMainEndFlag) != 0)
                        {
                            item.MarginMainEnd = perAuto;
                            SetPhysicalMargin(ref item, autoMainEndFlag, perAuto);
                        }
                    }
                }
                else
                {
                    ComputeDistribution(justifyContent, freeMain, line.Count, out cursorMain, out extraGap);
                }

                for (var i = 0; i < line.Count; i++)
                {
                    ref var item = ref items[line.StartIndex + i];
                    if (!isMainReverse)
                    {
                        item.MainPos = cursorMain + item.MarginMainStart;
                    }
                    else
                    {
                        item.MainPos = containerMainSize - (cursorMain + item.MarginMainStart + item.TargetMainSize);
                    }
                    cursorMain += item.MarginMainStart + item.TargetMainSize + item.MarginMainEnd + mainGap + extraGap;
                }
            }

            // Step 8: Cross-axis alignment (align-content, wrap-reverse, auto cross margins, align-self/align-items).
            var freeCross = containerCrossSize - sumLineCross;
            float cursorCross;
            float extraCrossGap;
            if (!isWrap)
            {
                cursorCross = 0f;
                extraCrossGap = 0f;
            }
            else
            {
                ComputeAlignContentDistribution(alignContent, freeCross, lineCount, out cursorCross, out extraCrossGap);
            }

            for (var l = 0; l < lineCount; l++)
            {
                ref var line = ref lines[l];
                if (!isCrossReverse)
                {
                    line.CrossPos = cursorCross;
                }
                else
                {
                    line.CrossPos = containerCrossSize - (cursorCross + line.CrossSize);
                }
                cursorCross += line.CrossSize + crossGap + extraCrossGap;
            }

            var autoCrossBeforeFlag = isRow ? AutoMarginEdges.Top : AutoMarginEdges.Left;
            var autoCrossAfterFlag = isRow ? AutoMarginEdges.Bottom : AutoMarginEdges.Right;

            for (var l = 0; l < lineCount; l++)
            {
                ref var line = ref lines[l];
                for (var i = 0; i < line.Count; i++)
                {
                    ref var item = ref items[line.StartIndex + i];
                    var autoBefore = (item.AutoMargins & autoCrossBeforeFlag) != 0;
                    var autoAfter = (item.AutoMargins & autoCrossAfterFlag) != 0;
                    var itemCrossFree = line.CrossSize - (item.UsedCrossSize + item.MarginCross);

                    float borderOffsetInLine;
                    if (autoBefore && autoAfter)
                    {
                        if (itemCrossFree > 0f)
                        {
                            var half = itemCrossFree * 0.5f;
                            item.MarginCrossBefore = half;
                            item.MarginCrossAfter = half;
                            SetPhysicalMargin(ref item, autoCrossBeforeFlag, half);
                            SetPhysicalMargin(ref item, autoCrossAfterFlag, half);
                            borderOffsetInLine = half;
                        }
                        else
                        {
                            borderOffsetInLine = isCrossReverse ? itemCrossFree : 0f;
                        }
                    }
                    else if (autoBefore)
                    {
                        var autoVal = MathF.Max(0f, itemCrossFree);
                        item.MarginCrossBefore = autoVal;
                        SetPhysicalMargin(ref item, autoCrossBeforeFlag, autoVal);
                        borderOffsetInLine = autoVal;
                    }
                    else if (autoAfter)
                    {
                        var autoVal = MathF.Max(0f, itemCrossFree);
                        item.MarginCrossAfter = autoVal;
                        SetPhysicalMargin(ref item, autoCrossAfterFlag, autoVal);
                        borderOffsetInLine = item.MarginCrossBefore;
                    }
                    else
                    {
                        borderOffsetInLine = item.EffectiveAlign switch
                        {
                            AlignItems.Center => item.MarginCrossBefore + (line.CrossSize - item.UsedCrossSize - item.MarginCross) * 0.5f,
                            AlignItems.End => !isCrossReverse
                                ? (line.CrossSize - item.MarginCrossAfter - item.UsedCrossSize)
                                : item.MarginCrossBefore,
                            AlignItems.Baseline when isRow && !isCrossReverse => line.MaxBaseline - item.FirstBaseline,
                            _ => !isCrossReverse
                                ? item.MarginCrossBefore
                                : (line.CrossSize - item.MarginCrossAfter - item.UsedCrossSize)
                        };
                    }

                    item.CrossPos = line.CrossPos + borderOffsetInLine;
                }
            }

            // Step 9a: Recursively lay out each in-flow child (applying relative offset when Position == Relative).
            var contentX = originX + padBorderL;
            var contentY = originY + padBorderT;
            var containerHasDefiniteMain = isRow ? hasDefiniteWidthForPercent : hasDefiniteHeightForPercent;
            var containerHasDefiniteCross = isRow ? hasDefiniteHeightForPercent : hasDefiniteWidthForPercent;
            var nextAbsContainingBlock = ComputeNextAbsContainingBlock(in spec, in ext, originX, originY, knownWidth, knownHeight, absContainingBlock);

            for (var i = 0; i < collected; i++)
            {
                ref var item = ref items[i];
                var childX = contentX + (isRow ? item.MainPos : item.CrossPos) + item.RelOffsetX;
                var childY = contentY + (isRow ? item.CrossPos : item.MainPos) + item.RelOffsetY;
                var childW = isRow ? item.TargetMainSize : item.UsedCrossSize;
                var childH = isRow ? item.UsedCrossSize : item.TargetMainSize;
                var childMargin = new EdgeInsets(item.MarginTop, item.MarginRight, item.MarginBottom, item.MarginLeft);

                var childDefiniteMain = item.HasDefiniteMain
                    || (containerHasDefiniteMain && (item.FlexGrow > 0f || (item.FlexShrink > 0f && item.TargetMainSize < item.HypotheticalMainSize)));
                var childStretchedCross = !item.HasDefiniteCross
                    && item.EffectiveAlign == AlignItems.Stretch
                    && !HasCrossAutoMargins(item.AutoMargins, isRow)
                    && (!isWrap ? containerHasDefiniteCross : (alignContent == AlignContent.Stretch && containerHasDefiniteCross));
                var childDefiniteCross = item.HasDefiniteCross || childStretchedCross;

                var childDefiniteW = isRow ? childDefiniteMain : childDefiniteCross;
                var childDefiniteH = isRow ? childDefiniteCross : childDefiniteMain;

                PerformNodeLayout(
                    arena,
                    extTable,
                    cache,
                    item.Node,
                    borderX: childX,
                    borderY: childY,
                    borderWidth: childW,
                    borderHeight: childH,
                    parentContentWidth: percentBasisW,
                    parentContentHeight: percentBasisH,
                    viewportRect: viewportRect,
                    absContainingBlock: nextAbsContainingBlock,
                    position: item.Position,
                    relativeOffsetX: item.RelOffsetX,
                    relativeOffsetY: item.RelOffsetY,
                    hasDefiniteWidthForPercent: childDefiniteW,
                    hasDefiniteHeightForPercent: childDefiniteH,
                    resolvedMargin: childMargin,
                    ref laidOut,
                    ref boundariesHit,
                    ref cacheStats);
            }

            // Step 9b: Lay out out-of-flow (position: absolute | fixed) children against their containing blocks.
            if (outOfFlowCount > 0)
            {
                var parentContentBox = new LayoutRect(contentX, contentY, containerContentW, containerContentH);
                for (var i = 0; i < outOfFlowCount; i++)
                {
                    LayoutOutOfFlowChild(
                        arena,
                        extTable!,
                        cache,
                        outOfFlow![i],
                        parentContentBox,
                        isRow,
                        isMainReverse,
                        isCrossReverse,
                        justifyContent,
                        alignItems,
                        viewportRect,
                        nextAbsContainingBlock,
                        ref laidOut,
                        ref boundariesHit,
                        ref cacheStats);
                }
            }

            return new Size2F(knownWidth, knownHeight);
        }
        finally
        {
            ArrayPool<FlexItem>.Shared.Return(items, clearArray: false);
            ArrayPool<FlexLine>.Shared.Return(lines, clearArray: false);
            if (outOfFlow is not null)
            {
                ArrayPool<NodeId>.Shared.Return(outOfFlow, clearArray: false);
            }
        }
    }

    internal void LayoutOutOfFlowChild(
        NodeArena arena,
        LayoutStyleTable extTable,
        ArenaLayoutCache cache,
        NodeId absNode,
        LayoutRect parentContentBox,
        bool parentIsRow,
        bool parentIsMainReverse,
        bool parentIsCrossReverse,
        JustifyContent parentJustify,
        AlignItems parentAlignItems,
        LayoutRect viewportRect,
        LayoutRect nextAbsContainingBlock,
        ref int laidOut,
        ref int boundariesHit,
        ref LayoutCacheStatsAccumulator cacheStats)
    {
        ref var cs = ref arena.GetLayoutSpec(absNode);
        var ce = extTable.GetUnchecked(absNode);

        // position: fixed anchors to viewport; position: absolute anchors to nearest positioned ancestor's padding box.
        var cb = ce.Position == PositionType.Fixed ? viewportRect : nextAbsContainingBlock;

        var insetsH = cs.Padding.Horizontal + cs.Border.Horizontal;
        var insetsV = cs.Padding.Vertical + cs.Border.Vertical;

        var prevAbsFs = LayoutLength.SetElementFontSize(arena.GetVisualStyle(absNode).FontSize);
        float minW, maxW, minH, maxH;
        bool hasLeft, hasRight, hasTop, hasBottom;
        float insetLeft, insetRight, insetTop, insetBottom;
        float explicitW, explicitH;
        try
        {
            minW = MathF.Max(insetsH, ResolveMin(ce.MinWidth, cs.MinWidth, cb.Width));
            maxW = ResolveMax(ce.MaxWidth, cb.Width);
            minH = MathF.Max(insetsV, ResolveMin(ce.MinHeight, cs.MinHeight, cb.Height));
            maxH = ResolveMax(ce.MaxHeight, cb.Height);

            hasLeft = ce.InsetLeft.TryResolve(cb.Width, out insetLeft);
            hasRight = ce.InsetRight.TryResolve(cb.Width, out insetRight);
            hasTop = ce.InsetTop.TryResolve(cb.Height, out insetTop);
            hasBottom = ce.InsetBottom.TryResolve(cb.Height, out insetBottom);

            var absPct = GetStylePercentDims(absNode);
            explicitW = ResolveWidthDimension(ce.Width, cs.HasExplicitWidth, cs.Width, cb.Width, in absPct);
            explicitH = ResolveHeightDimension(ce.Height, cs.HasExplicitHeight, cs.Height, cb.Height, in absPct);
        }
        finally
        {
            LayoutLength.SetElementFontSize(prevAbsFs);
        }

        var autoL = (ce.AutoMargins & AutoMarginEdges.Left) != 0;
        var autoR = (ce.AutoMargins & AutoMarginEdges.Right) != 0;
        var autoT = (ce.AutoMargins & AutoMarginEdges.Top) != 0;
        var autoB = (ce.AutoMargins & AutoMarginEdges.Bottom) != 0;

        var mL = autoL ? 0f : cs.Margin.Left;
        var mR = autoR ? 0f : cs.Margin.Right;
        var mT = autoT ? 0f : cs.Margin.Top;
        var mB = autoB ? 0f : cs.Margin.Bottom;

        var hasExplicitW = float.IsFinite(explicitW);
        var hasExplicitH = float.IsFinite(explicitH);

        var knownW = hasExplicitW
            ? ClampMinMax(explicitW, minW, maxW)
            : (hasLeft && hasRight
                ? ClampMinMax(MathF.Max(0f, cb.Width - insetLeft - insetRight - mL - mR), minW, maxW)
                : float.NaN);
        var knownH = hasExplicitH
            ? ClampMinMax(explicitH, minH, maxH)
            : (hasTop && hasBottom
                ? ClampMinMax(MathF.Max(0f, cb.Height - insetTop - insetBottom - mT - mB), minH, maxH)
                : float.NaN);

        var definiteW = float.IsFinite(knownW);
        var definiteH = float.IsFinite(knownH);

        float usedW;
        float usedH;
        if (definiteW && definiteH)
        {
            usedW = knownW;
            usedH = knownH;
        }
        else
        {
            var availW = definiteW
                ? AvailableSpace.Definite(knownW)
                : AvailableSpace.Definite(MathF.Max(0f, cb.Width - (hasLeft ? insetLeft : 0f) - (hasRight ? insetRight : 0f) - mL - mR));
            var availH = definiteH
                ? AvailableSpace.Definite(knownH)
                : AvailableSpace.Definite(MathF.Max(0f, cb.Height - (hasTop ? insetTop : 0f) - (hasBottom ? insetBottom : 0f) - mT - mB));

            var measured = ComputeNodeSize(
                arena, extTable, cache, absNode,
                knownWidth: knownW,
                knownHeight: knownH,
                parentContentWidth: cb.Width,
                parentContentHeight: cb.Height,
                availWidth: availW,
                availHeight: availH,
                ref cacheStats);

            usedW = definiteW ? knownW : ClampMinMax(measured.Width, minW, maxW);
            usedH = definiteH ? knownH : ClampMinMax(measured.Height, minH, maxH);
        }

        // W3C CSS Flexbox §4.1 static position (used only when both insets on an axis are auto).
        var staticX = parentContentBox.X + mL;
        var staticY = parentContentBox.Y + mT;
        if ((!hasLeft && !hasRight) || (!hasTop && !hasBottom))
        {
            var mainContainer = parentIsRow ? parentContentBox.Width : parentContentBox.Height;
            var crossContainer = parentIsRow ? parentContentBox.Height : parentContentBox.Width;
            var itemMainOuter = parentIsRow ? (usedW + mL + mR) : (usedH + mT + mB);
            var itemCrossOuter = parentIsRow ? (usedH + mT + mB) : (usedW + mL + mR);

            ComputeDistribution(parentJustify, mainContainer - itemMainOuter, count: 1, out var staticMainOffset, out _);
            var staticMainPos = !parentIsMainReverse
                ? (staticMainOffset + (parentIsRow ? mL : mT))
                : (mainContainer - staticMainOffset - (parentIsRow ? mR : mB) - (parentIsRow ? usedW : usedH));

            var effectiveAlign = ResolveAlignSelf(ce.AlignSelf, parentAlignItems);
            var staticCrossPos = effectiveAlign switch
            {
                AlignItems.Center => (parentIsRow ? mT : mL) + (crossContainer - itemCrossOuter) * 0.5f,
                AlignItems.End => !parentIsCrossReverse
                    ? (crossContainer - (parentIsRow ? mB : mR) - (parentIsRow ? usedH : usedW))
                    : (parentIsRow ? mT : mL),
                _ => !parentIsCrossReverse
                    ? (parentIsRow ? mT : mL)
                    : (crossContainer - (parentIsRow ? mB : mR) - (parentIsRow ? usedH : usedW))
            };

            staticX = parentContentBox.X + (parentIsRow ? staticMainPos : staticCrossPos);
            staticY = parentContentBox.Y + (parentIsRow ? staticCrossPos : staticMainPos);
        }

        var cbIsRtl = ResolvePositionedContainingBlockIsRtl(arena, extTable, absNode, ce.Position);
        var absX = SolvePositionedAxis(cb.X, cb.Width, hasLeft, insetLeft, hasRight, insetRight, usedW, autoL, autoR, ref mL, ref mR, staticX, preferEnd: cbIsRtl);
        var absY = SolvePositionedAxis(cb.Y, cb.Height, hasTop, insetTop, hasBottom, insetBottom, usedH, autoT, autoB, ref mT, ref mB, staticY);

        PerformNodeLayout(
            arena,
            extTable,
            cache,
            absNode,
            borderX: absX,
            borderY: absY,
            borderWidth: usedW,
            borderHeight: usedH,
            parentContentWidth: cb.Width,
            parentContentHeight: cb.Height,
            viewportRect: viewportRect,
            absContainingBlock: nextAbsContainingBlock,
            position: ce.Position,
            relativeOffsetX: 0f,
            relativeOffsetY: 0f,
            hasDefiniteWidthForPercent: definiteW,
            hasDefiniteHeightForPercent: definiteH,
            resolvedMargin: new EdgeInsets(mT, mR, mB, mL),
            ref laidOut,
            ref boundariesHit,
            ref cacheStats);
    }

    internal static LayoutRect ComputeNextAbsContainingBlock(
        in NodeLayoutSpec spec,
        in ExtendedLayoutStyle ext,
        float originX,
        float originY,
        float borderWidth,
        float borderHeight,
        LayoutRect inheritedContainingBlock)
    {
        if (ext.Position == PositionType.Static)
        {
            return inheritedContainingBlock;
        }

        // CSS Positioned Layout §2.1: a positioned box's padding box is the containing block for absolute descendants.
        return new LayoutRect(
            originX + spec.Border.Left,
            originY + spec.Border.Top,
            MathF.Max(0f, borderWidth - spec.Border.Horizontal),
            MathF.Max(0f, borderHeight - spec.Border.Vertical));
    }

    private static bool ResolvePositionedContainingBlockIsRtl(
        NodeArena arena,
        LayoutStyleTable? extTable,
        NodeId node,
        PositionType position)
    {
        var cur = arena.GetTopology(node).Parent;
        var lastAlive = node;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            lastAlive = cur;
            if (position == PositionType.Absolute
                && extTable is not null
                && extTable.GetUnchecked(cur).Position != PositionType.Static)
            {
                return arena.GetLayoutSpec(cur).Direction == LayoutDirection.Rtl;
            }
            cur = arena.GetTopology(cur).Parent;
        }
        return arena.GetLayoutSpec(lastAlive).Direction == LayoutDirection.Rtl;
    }

    internal static void ComputeRelativeOffset(
        in ExtendedLayoutStyle ext,
        float parentContentWidth,
        float parentContentHeight,
        out float offsetX,
        out float offsetY,
        bool isRtl = false)
    {
        offsetX = 0f;
        offsetY = 0f;

        // Per CSS Positioned Layout L3: over-constrained `left`+`right` honors `left` in LTR and `right` in RTL;
        // `top` always takes precedence over `bottom`.
        if (isRtl)
        {
            if (!ext.InsetRight.IsAuto && ext.InsetRight.TryResolve(parentContentWidth, out var right))
            {
                offsetX = -right;
            }
            else if (!ext.InsetLeft.IsAuto && ext.InsetLeft.TryResolve(parentContentWidth, out var left))
            {
                offsetX = left;
            }
        }
        else
        {
            if (!ext.InsetLeft.IsAuto && ext.InsetLeft.TryResolve(parentContentWidth, out var left))
            {
                offsetX = left;
            }
            else if (!ext.InsetRight.IsAuto && ext.InsetRight.TryResolve(parentContentWidth, out var right))
            {
                offsetX = -right;
            }
        }

        if (!ext.InsetTop.IsAuto && ext.InsetTop.TryResolve(parentContentHeight, out var top))
        {
            offsetY = top;
        }
        else if (!ext.InsetBottom.IsAuto && ext.InsetBottom.TryResolve(parentContentHeight, out var bottom))
        {
            offsetY = -bottom;
        }
    }

    private static float SolvePositionedAxis(
        float cbOrigin,
        float cbSize,
        bool hasStart,
        float insetStart,
        bool hasEnd,
        float insetEnd,
        float usedSize,
        bool autoMarginStart,
        bool autoMarginEnd,
        ref float marginStart,
        ref float marginEnd,
        float staticPos,
        bool preferEnd = false)
    {
        if (hasStart && hasEnd)
        {
            var remaining = cbSize - insetStart - insetEnd - usedSize - marginStart - marginEnd;
            if (autoMarginStart && autoMarginEnd)
            {
                if (remaining >= 0f)
                {
                    marginStart = remaining * 0.5f;
                    marginEnd = remaining * 0.5f;
                }
                else if (preferEnd)
                {
                    marginStart = remaining;
                    marginEnd = 0f;
                }
                else
                {
                    marginStart = 0f;
                    marginEnd = remaining;
                }
            }
            else if (autoMarginStart)
            {
                marginStart = remaining;
            }
            else if (autoMarginEnd)
            {
                marginEnd = remaining;
            }
            else if (preferEnd)
            {
                return cbOrigin + cbSize - insetEnd - marginEnd - usedSize;
            }

            return cbOrigin + insetStart + marginStart;
        }

        if (hasStart)
        {
            return cbOrigin + insetStart + marginStart;
        }

        if (hasEnd)
        {
            return cbOrigin + cbSize - insetEnd - marginEnd - usedSize;
        }

        return staticPos;
    }

    private static void ResolveLineFlexibleLengths(
        FlexItem[] items,
        int startIndex,
        int count,
        float containerMainSize,
        float mainGap)
    {
        var lineGaps = mainGap * Math.Max(0, count - 1);
        var sumHypothetical = lineGaps;
        for (var i = 0; i < count; i++)
        {
            ref var item = ref items[startIndex + i];
            sumHypothetical += item.HypotheticalMainSize + item.MarginMain;
        }

        var growing = sumHypothetical < containerMainSize;
        var initialUsed = lineGaps;
        var unfrozenCount = 0;

        for (var i = 0; i < count; i++)
        {
            ref var item = ref items[startIndex + i];
            item.TargetMainSize = item.HypotheticalMainSize;
            var inflexible = growing
                ? (item.FlexGrow <= 0f || item.FlexBaseSize > item.HypotheticalMainSize)
                : (item.FlexShrink <= 0f || item.FlexBaseSize < item.HypotheticalMainSize);
            item.Frozen = inflexible;

            if (inflexible)
            {
                initialUsed += item.TargetMainSize + item.MarginMain;
            }
            else
            {
                initialUsed += item.FlexBaseSize + item.MarginMain;
                unfrozenCount++;
            }
        }

        if (unfrozenCount == 0)
        {
            return;
        }

        var initialFreeSpace = containerMainSize - initialUsed;

        // Guaranteed to terminate in at most count + 1 passes because each pass freezes >= 1 item.
        for (var pass = 0; pass <= count && unfrozenCount > 0; pass++)
        {
            var used = lineGaps;
            var sumFlexFactor = 0f;
            var sumScaledShrink = 0f;

            for (var i = 0; i < count; i++)
            {
                ref var item = ref items[startIndex + i];
                if (item.Frozen)
                {
                    used += item.TargetMainSize + item.MarginMain;
                }
                else
                {
                    used += item.FlexBaseSize + item.MarginMain;
                    if (growing)
                    {
                        sumFlexFactor += item.FlexGrow;
                    }
                    else
                    {
                        sumFlexFactor += item.FlexShrink;
                        sumScaledShrink += item.FlexShrink * MathF.Max(0f, item.FlexBaseSize);
                    }
                }
            }

            var remainingFree = containerMainSize - used;
            if (sumFlexFactor < 1f)
            {
                var scaledInitial = initialFreeSpace * sumFlexFactor;
                if (MathF.Abs(scaledInitial) < MathF.Abs(remainingFree))
                {
                    remainingFree = scaledInitial;
                }
            }

            if (growing && remainingFree > 0f && sumFlexFactor > 0f)
            {
                for (var i = 0; i < count; i++)
                {
                    ref var item = ref items[startIndex + i];
                    if (!item.Frozen)
                    {
                        item.TargetMainSize = item.FlexBaseSize + remainingFree * (item.FlexGrow / sumFlexFactor);
                    }
                }
            }
            else if (!growing && remainingFree < 0f)
            {
                for (var i = 0; i < count; i++)
                {
                    ref var item = ref items[startIndex + i];
                    if (!item.Frozen)
                    {
                        if (sumScaledShrink > 0f)
                        {
                            var ratio = (item.FlexShrink * MathF.Max(0f, item.FlexBaseSize)) / sumScaledShrink;
                            item.TargetMainSize = item.FlexBaseSize + remainingFree * ratio;
                        }
                        else
                        {
                            item.TargetMainSize = 0f;
                        }
                    }
                }
            }
            else
            {
                for (var i = 0; i < count; i++)
                {
                    ref var item = ref items[startIndex + i];
                    if (!item.Frozen)
                    {
                        item.TargetMainSize = item.FlexBaseSize;
                    }
                }
            }

            var totalViolation = 0f;
            for (var i = 0; i < count; i++)
            {
                ref var item = ref items[startIndex + i];
                if (item.Frozen) continue;

                var unclamped = item.TargetMainSize;
                var clamped = ClampMinMax(unclamped, item.MinMain, item.MaxMain);
                item.TargetMainSize = clamped;
                item.Violation = clamped - unclamped;
                totalViolation += item.Violation;
            }

            if (MathF.Abs(totalViolation) < 0.0001f)
            {
                break;
            }

            var freezeMinViolators = totalViolation > 0f;
            var frozenThisPass = 0;
            for (var i = 0; i < count; i++)
            {
                ref var item = ref items[startIndex + i];
                if (item.Frozen) continue;

                if ((freezeMinViolators && item.Violation > 0f)
                    || (!freezeMinViolators && item.Violation < 0f))
                {
                    item.Frozen = true;
                    unfrozenCount--;
                    frozenThisPass++;
                }
            }

            if (frozenThisPass == 0)
            {
                break;
            }
        }
    }

    private void UpdateNodeScrollBounds(
        NodeArena arena,
        LayoutStyleTable extTable,
        NodeId container,
        in NodeLayoutSpec spec,
        in ExtendedLayoutStyle ext,
        in LayoutRect borderBox)
    {
        var padOriginX = borderBox.X + spec.Border.Left;
        var padOriginY = borderBox.Y + spec.Border.Top;
        var viewportW = MathF.Max(0f, borderBox.Width - spec.Border.Horizontal);
        var viewportH = MathF.Max(0f, borderBox.Height - spec.Border.Vertical);

        var maxInFlowRight = padOriginX + spec.Padding.Left;
        var maxInFlowBottom = padOriginY + spec.Padding.Top;
        var maxOverflowRight = padOriginX + viewportW;
        var maxOverflowBottom = padOriginY + viewportH;

        var topology = arena.GetTopology(container);
        if (topology.ChildCount > 0)
        {
            var child = topology.FirstChild;
            while (!child.IsNone)
            {
                AccumulateOverflowBounds(
                    arena,
                    extTable,
                    child,
                    isDirectChild: true,
                    ref maxInFlowRight,
                    ref maxInFlowBottom,
                    ref maxOverflowRight,
                    ref maxOverflowBottom);
                child = arena.GetTopology(child).NextSibling;
            }
        }
        else if (arena.GetTag(container) is ElementTag.Text or ElementTag.Input || arena.GetText(container) is { Length: > 0 })
        {
            var contentW = MathF.Max(0f, viewportW - spec.Padding.Horizontal);
            var maxTextW = ext.IsScrollableX ? float.PositiveInfinity : contentW;
            var metrics = MeasureNodeText(arena, container, maxTextW);
            var textRight = padOriginX + spec.Padding.Left + MathF.Ceiling(metrics.Width);
            var textBottom = padOriginY + spec.Padding.Top + metrics.Height;
            if (textRight > maxInFlowRight) maxInFlowRight = textRight;
            if (textBottom > maxInFlowBottom) maxInFlowBottom = textBottom;
        }

        var finalRight = MathF.Max(maxOverflowRight, maxInFlowRight + spec.Padding.Right);
        var finalBottom = MathF.Max(maxOverflowBottom, maxInFlowBottom + spec.Padding.Bottom);

        var contentWidth = MathF.Max(viewportW, finalRight - padOriginX);
        var contentHeight = MathF.Max(viewportH, finalBottom - padOriginY);

        extTable.UpdateScrollBoundsUnchecked(arena, container, in ext, viewportW, viewportH, contentWidth, contentHeight);
    }

    private static void AccumulateOverflowBounds(
        NodeArena arena,
        LayoutStyleTable extTable,
        NodeId node,
        bool isDirectChild,
        ref float maxInFlowRight,
        ref float maxInFlowBottom,
        ref float maxOverflowRight,
        ref float maxOverflowBottom)
    {
        if (!arena.IsAlive(node)) return;

        var ext = extTable.GetUnchecked(node);

        // display: none nodes (and their subtrees) do not participate in overflow or scroll bounds.
        if (ext.Display == LayoutDisplayMode.None)
        {
            return;
        }

        // position: fixed escapes scroll containers (anchored to viewport) and never inflates scroll bounds.
        if (ext.Position == PositionType.Fixed)
        {
            return;
        }

        ref var box = ref arena.GetBoxModel(node);
        var rightWithMargin = box.BorderBox.Right + MathF.Max(0f, box.Margin.Right);
        var bottomWithMargin = box.BorderBox.Bottom + MathF.Max(0f, box.Margin.Bottom);

        if (isDirectChild && ext.Position is PositionType.Static or PositionType.Relative)
        {
            if (rightWithMargin > maxInFlowRight) maxInFlowRight = rightWithMargin;
            if (bottomWithMargin > maxInFlowBottom) maxInFlowBottom = bottomWithMargin;
        }
        else
        {
            if (rightWithMargin > maxOverflowRight) maxOverflowRight = rightWithMargin;
            if (bottomWithMargin > maxOverflowBottom) maxOverflowBottom = bottomWithMargin;
        }

        // Descendants inside a nested clipping/scrolling container do not expand outer scrollable overflow.
        if (ext.ClipsOverflow)
        {
            return;
        }

        var grandChild = arena.GetTopology(node).FirstChild;
        while (!grandChild.IsNone)
        {
            AccumulateOverflowBounds(
                arena,
                extTable,
                grandChild,
                isDirectChild: false,
                ref maxInFlowRight,
                ref maxInFlowBottom,
                ref maxOverflowRight,
                ref maxOverflowBottom);
            grandChild = arena.GetTopology(grandChild).NextSibling;
        }
    }

    private TextMetrics MeasureNodeText(NodeArena arena, NodeId node, float maxWidth)
    {
        var text = arena.GetText(node) ?? string.Empty;
        ref var visual = ref arena.GetVisualStyle(node);
        var fontFamily = visual.FontFamilyAtom != 0 ? FontFamilyAtomRegistry.Resolve(visual.FontFamilyAtom) : null;
        var effectiveMaxWidth = maxWidth;
        if (StyleResolver.TryGetComputedTextStyle(arena, node, out _, out var whiteSpace, out var textOverflow)
            && (whiteSpace == CssWhiteSpace.NoWrap || textOverflow == CssTextOverflow.Ellipsis))
        {
            effectiveMaxWidth = float.PositiveInfinity;
        }
        var letterSpacing = 0f;
        var wordBreak = CssWordBreak.Normal;
        var overflowWrap = CssOverflowWrap.Normal;
        if (StyleResolver.TryGetComputedTypographyExtras(
                arena,
                node,
                out _,
                out _,
                out _,
                out var textTransform,
                out letterSpacing,
                out wordBreak,
                out overflowWrap,
                out _))
        {
            if (textTransform != CssTextTransform.None && text.Length > 0)
            {
                text = ApplyTextTransformForMeasure(text, textTransform);
            }
        }
        if (_nodeTextMeasurer is { } nodeMeasurer
            && nodeMeasurer.TryMeasureNodeText(
                arena,
                node,
                text,
                visual.FontSize,
                effectiveMaxWidth,
                fontFamily,
                letterSpacing,
                wordBreak,
                overflowWrap,
                out var richMetrics))
        {
            return richMetrics;
        }

        var req = new TextMeasureRequest(
            text,
            visual.FontSize,
            effectiveMaxWidth,
            FontFamily: fontFamily,
            LetterSpacing: letterSpacing,
            WordBreak: wordBreak,
            OverflowWrap: overflowWrap);
        return _textMeasurer.Measure(in req);
    }

    private static string ApplyTextTransformForMeasure(string text, CssTextTransform transform) => transform switch
    {
        CssTextTransform.Uppercase => text.ToUpperInvariant(),
        CssTextTransform.Lowercase => text.ToLowerInvariant(),
        CssTextTransform.Capitalize => CapitalizeWords(text),
        _ => text
    };

    private static string CapitalizeWords(string text)
    {
        var chars = text.ToCharArray();
        var atWordStart = true;
        for (var i = 0; i < chars.Length; i++)
        {
            var c = chars[i];
            if (char.IsWhiteSpace(c))
            {
                atWordStart = true;
            }
            else if (atWordStart)
            {
                chars[i] = char.ToUpperInvariant(c);
                atWordStart = false;
            }
        }
        return new string(chars);
    }

    /// <summary>
    /// Computes the first alphabetic baseline offset measured downward from the node's border-box top edge
    /// per W3C CSS Box Alignment L3 §9.1 / CSS Flexbox §4.4.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal float ComputeFirstBaselineFromBorderTop(
        NodeArena arena,
        LayoutStyleTable? extTable,
        NodeId node,
        float borderBoxWidth,
        float borderBoxHeight,
        float marginBottom,
        int depth = 0)
    {
        ref var spec = ref arena.GetLayoutSpec(node);
        var isText = arena.GetTag(node) is ElementTag.Text or ElementTag.Input || arena.GetText(node) is { Length: > 0 };
        if (isText)
        {
            var insetsH = spec.Padding.Horizontal + spec.Border.Horizontal;
            var innerMaxW = float.IsFinite(borderBoxWidth) && borderBoxWidth > 0f
                ? MathF.Max(0f, borderBoxWidth - insetsH)
                : float.PositiveInfinity;
            var metrics = MeasureNodeText(arena, node, innerMaxW);
            var fontSize = arena.GetVisualStyle(node).FontSize;
            var alpha = metrics.AlphabeticBaseline > 0f
                ? metrics.AlphabeticBaseline
                : (fontSize > 0f ? fontSize * 0.8f : 11.2f);
            return spec.Border.Top + spec.Padding.Top + alpha;
        }

        if (depth < 8)
        {
            var ext = extTable is not null ? extTable.GetUnchecked(node) : default;
            if (!ext.ClipsOverflow)
            {
                var child = arena.GetTopology(node).FirstChild;
                while (!child.IsNone)
                {
                    var ce = extTable is not null ? extTable.GetUnchecked(child) : default;
                    if (ce.Display != LayoutDisplayMode.None
                        && ce.Position is not (PositionType.Absolute or PositionType.Fixed))
                    {
                        ref var cs = ref arena.GetLayoutSpec(child);
                        var childMarginTop = (ce.AutoMargins & AutoMarginEdges.Top) != 0 ? 0f : cs.Margin.Top;
                        var childMarginBottom = (ce.AutoMargins & AutoMarginEdges.Bottom) != 0 ? 0f : cs.Margin.Bottom;
                        var childAvailW = MathF.Max(0f, borderBoxWidth - spec.Padding.Horizontal - spec.Border.Horizontal);
                        var childAvailH = MathF.Max(0f, borderBoxHeight - spec.Padding.Vertical - spec.Border.Vertical);
                        var childBl = ComputeFirstBaselineFromBorderTop(arena, extTable, child, childAvailW, childAvailH, childMarginBottom, depth + 1);
                        return spec.Border.Top + spec.Padding.Top + childMarginTop + childBl;
                    }
                    child = arena.GetTopology(child).NextSibling;
                }
            }
        }

        // Synthesized baseline for replaced/empty/overflow-clipping boxes: margin-box bottom edge.
        return borderBoxHeight + marginBottom;
    }

    internal static AvailableSpace ComputeInnerAvailableSpace(
        float knownOuter,
        AvailableSpace availOuter,
        float maxOuter,
        float insets)
    {
        if (float.IsFinite(knownOuter))
        {
            return AvailableSpace.Definite(MathF.Max(0f, knownOuter - insets));
        }
        if (availOuter.IsDefinite)
        {
            var cap = float.IsFinite(maxOuter) ? MathF.Min(availOuter.Value, maxOuter) : availOuter.Value;
            return AvailableSpace.Definite(MathF.Max(0f, cap - insets));
        }
        if (float.IsFinite(maxOuter))
        {
            return AvailableSpace.Definite(MathF.Max(0f, maxOuter - insets));
        }
        return availOuter;
    }

    internal static float ResolveDimension(LayoutLength extLen, bool hasSpecLen, float specLen, float containingSize)
    {
        if (!extLen.IsAuto)
        {
            return extLen.TryResolve(containingSize, out var resolved) ? resolved : float.NaN;
        }
        return hasSpecLen ? specLen : float.NaN;
    }

    internal static float ResolveWidthDimension(
        LayoutLength extLen,
        bool hasSpecLen,
        float specLen,
        float containingSize,
        in StylePercentDimensions stylePct)
    {
        if (!extLen.IsAuto)
        {
            return extLen.TryResolve(containingSize, out var resolved) ? resolved : float.NaN;
        }
        if (stylePct.TryResolveWidth(containingSize, out var pctResolved))
        {
            return pctResolved;
        }
        return hasSpecLen ? specLen : float.NaN;
    }

    internal static float ResolveHeightDimension(
        LayoutLength extLen,
        bool hasSpecLen,
        float specLen,
        float containingSize,
        in StylePercentDimensions stylePct)
    {
        if (!extLen.IsAuto)
        {
            return extLen.TryResolve(containingSize, out var resolved) ? resolved : float.NaN;
        }
        if (stylePct.TryResolveHeight(containingSize, out var pctResolved))
        {
            return pctResolved;
        }
        return hasSpecLen ? specLen : float.NaN;
    }

    internal static float ResolveMin(LayoutLength extMin, float specMin, float containingSize)
    {
        if (!extMin.IsAuto)
        {
            return extMin.TryResolve(containingSize, out var resolved) ? MathF.Max(0f, resolved) : 0f;
        }
        return MathF.Max(0f, specMin);
    }

    internal static float ResolveMax(LayoutLength extMax, float containingSize)
    {
        if (!extMax.IsAuto)
        {
            return extMax.TryResolve(containingSize, out var resolved) ? MathF.Max(0f, resolved) : float.PositiveInfinity;
        }
        return float.PositiveInfinity;
    }

    internal static float ClampMinMax(float value, float min, float max)
        => MathF.Max(min, MathF.Min(value, max));

    internal static AlignItems ResolveAlignSelf(AlignSelf alignSelf, AlignItems parentAlignItems) => alignSelf switch
    {
        AlignSelf.Stretch => AlignItems.Stretch,
        AlignSelf.Start => AlignItems.Start,
        AlignSelf.Center => AlignItems.Center,
        AlignSelf.End => AlignItems.End,
        AlignSelf.Baseline => AlignItems.Baseline,
        _ => parentAlignItems
    };

    private static bool HasCrossAutoMargins(AutoMarginEdges edges, bool isRow)
        => isRow
            ? (edges & AutoMarginEdges.Vertical) != 0
            : (edges & AutoMarginEdges.Horizontal) != 0;

    private static AutoMarginEdges GetMainStartAutoFlag(bool isRow, bool isMainReverse)
        => isRow
            ? (isMainReverse ? AutoMarginEdges.Right : AutoMarginEdges.Left)
            : (isMainReverse ? AutoMarginEdges.Bottom : AutoMarginEdges.Top);

    private static AutoMarginEdges GetMainEndAutoFlag(bool isRow, bool isMainReverse)
        => isRow
            ? (isMainReverse ? AutoMarginEdges.Left : AutoMarginEdges.Right)
            : (isMainReverse ? AutoMarginEdges.Top : AutoMarginEdges.Bottom);

    private static void SetPhysicalMargin(ref FlexItem item, AutoMarginEdges edge, float value)
    {
        switch (edge)
        {
            case AutoMarginEdges.Top: item.MarginTop = value; break;
            case AutoMarginEdges.Right: item.MarginRight = value; break;
            case AutoMarginEdges.Bottom: item.MarginBottom = value; break;
            case AutoMarginEdges.Left: item.MarginLeft = value; break;
        }
    }

    internal static void ComputeDistribution(
        JustifyContent mode,
        float freeSpace,
        int count,
        out float startOffset,
        out float extraGap)
    {
        switch (mode)
        {
            case JustifyContent.Center:
                startOffset = freeSpace * 0.5f;
                extraGap = 0f;
                return;
            case JustifyContent.End:
                startOffset = freeSpace;
                extraGap = 0f;
                return;
            case JustifyContent.SpaceBetween:
                if (freeSpace > 0f && count > 1)
                {
                    startOffset = 0f;
                    extraGap = freeSpace / (count - 1);
                }
                else
                {
                    startOffset = 0f;
                    extraGap = 0f;
                }
                return;
            case JustifyContent.SpaceAround:
                if (freeSpace > 0f && count > 0)
                {
                    extraGap = freeSpace / count;
                    startOffset = extraGap * 0.5f;
                }
                else
                {
                    startOffset = freeSpace * 0.5f;
                    extraGap = 0f;
                }
                return;
            case JustifyContent.SpaceEvenly:
                if (freeSpace > 0f && count > 0)
                {
                    extraGap = freeSpace / (count + 1);
                    startOffset = extraGap;
                }
                else
                {
                    startOffset = freeSpace * 0.5f;
                    extraGap = 0f;
                }
                return;
            default:
                startOffset = 0f;
                extraGap = 0f;
                return;
        }
    }

    internal static void ComputeAlignContentDistribution(
        AlignContent mode,
        float freeSpace,
        int lineCount,
        out float startOffset,
        out float extraGap)
    {
        switch (mode)
        {
            case AlignContent.Center:
                startOffset = freeSpace * 0.5f;
                extraGap = 0f;
                return;
            case AlignContent.End:
                startOffset = freeSpace;
                extraGap = 0f;
                return;
            case AlignContent.SpaceBetween:
                if (freeSpace > 0f && lineCount > 1)
                {
                    startOffset = 0f;
                    extraGap = freeSpace / (lineCount - 1);
                }
                else
                {
                    startOffset = 0f;
                    extraGap = 0f;
                }
                return;
            case AlignContent.SpaceAround:
                if (freeSpace > 0f && lineCount > 0)
                {
                    extraGap = freeSpace / lineCount;
                    startOffset = extraGap * 0.5f;
                }
                else
                {
                    startOffset = freeSpace * 0.5f;
                    extraGap = 0f;
                }
                return;
            case AlignContent.SpaceEvenly:
                if (freeSpace > 0f && lineCount > 0)
                {
                    extraGap = freeSpace / (lineCount + 1);
                    startOffset = extraGap;
                }
                else
                {
                    startOffset = freeSpace * 0.5f;
                    extraGap = 0f;
                }
                return;
            default:
                startOffset = 0f;
                extraGap = 0f;
                return;
        }
    }
}

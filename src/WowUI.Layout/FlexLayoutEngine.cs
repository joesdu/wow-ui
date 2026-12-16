using System.Buffers;
using System.Runtime.CompilerServices;
using WowUI.Core;

namespace WowUI.Layout;

/// <summary>Telemetry counters returned by <see cref="FlexLayoutEngine.ComputeLayout"/>.</summary>
public readonly record struct LayoutPassStats(int NodesLaidOut, int RelayoutBoundariesHit);

/// <summary>
/// Pure C# zero-FFI CSS Flexbox Level 1 layout engine operating directly on <see cref="NodeArena"/>'s
/// contiguous SoA arrays, generation-validated <see cref="LayoutStyleTable"/>, Taffy-style 9-slot
/// per-node measurement cache, and true <see cref="NodeBoundaryFlags.RelayoutBoundary"/> incremental cutoff.
/// Compiles cleanly across all 6 platforms (Win/Mac/Linux/Android/iOS/WebAssembly) without native FFI ping-pong.
/// </summary>
public sealed class FlexLayoutEngine
{
    private const float FloatEpsilon = 0.001f;

    private enum RunMode : byte
    {
        PerformLayout = 0,
        ComputeSize = 1
    }

    private enum AvailableSpaceKind : byte
    {
        Definite = 0,
        MinContent = 1,
        MaxContent = 2
    }

    private readonly record struct AvailableSpace(AvailableSpaceKind Kind, float Value)
    {
        public static AvailableSpace Definite(float value) => new(AvailableSpaceKind.Definite, MathF.Max(0f, value));
        public static AvailableSpace MinContent => new(AvailableSpaceKind.MinContent, 0f);
        public static AvailableSpace MaxContent => new(AvailableSpaceKind.MaxContent, float.PositiveInfinity);
        public bool IsDefinite => Kind == AvailableSpaceKind.Definite;
    }

    private readonly record struct Size2F(float Width, float Height);

    private struct FlexItem
    {
        public NodeId Node;
        public int SourceIndex;
        public int Order;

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

        public readonly float MarginMain => MarginMainStart + MarginMainEnd;
        public readonly float MarginCross => MarginCrossBefore + MarginCrossAfter;
    }

    private struct FlexLine
    {
        public int StartIndex;
        public int Count;
        public float CrossSize;
        public float CrossPos;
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
    private uint _passId;
    private uint _measurerEpoch = 1;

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

    /// <summary>Runs a CSS Flexbox layout pass rooted at <paramref name="root"/> within the given viewport.</summary>
    public LayoutPassStats ComputeLayout(NodeArena arena, NodeId root, float viewportWidth, float viewportHeight)
    {
        ArgumentNullException.ThrowIfNull(arena);

        if (++_passId == 0) _passId = 1;

        var laidOut = 0;
        var boundariesHit = 0;
        var cacheStats = default(LayoutCacheStatsAccumulator);

        LayoutStyleTable.TryGetTable(arena, out var extTable);
        if (!_caches.TryGetValue(arena, out var cache))
        {
            cache = new ArenaLayoutCache(arena.Capacity);
            _caches.Add(arena, cache);
        }

        ref var spec = ref arena.GetLayoutSpec(root);
        var ext = extTable is not null ? extTable.GetUnchecked(root) : default;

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

        var explicitW = ResolveDimension(ext.Width, spec.HasExplicitWidth, spec.Width, viewportWidth);
        var explicitH = ResolveDimension(ext.Height, spec.HasExplicitHeight, spec.Height, viewportHeight);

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

        var resolvedMargin = new EdgeInsets(marginT, marginR, marginB, marginL);
        PerformNodeLayout(
            arena,
            extTable,
            cache,
            root,
            borderX: marginL,
            borderY: marginT,
            borderWidth: rootW,
            borderHeight: rootH,
            parentContentWidth: viewportWidth,
            parentContentHeight: viewportHeight,
            hasDefiniteWidthForPercent: true,
            hasDefiniteHeightForPercent: true,
            resolvedMargin: resolvedMargin,
            ref laidOut,
            ref boundariesHit,
            ref cacheStats);

        LastPassCacheStats = cacheStats.ToStats();
        return new LayoutPassStats(laidOut, boundariesHit);
    }

    private void PerformNodeLayout(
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
            cacheStats.CleanSubtreesSkipped++;
            return;
        }

        if (!selfNeedsLayout && subtreeDirty)
        {
            // True RelayoutBoundary incremental cutoff: this container's own layout is clean and unchanged,
            // so descend directly to dirty descendant RelayoutBoundaries without laying out this node or siblings.
            if (TryVisitDirtySubtree(arena, extTable, cache, node, ref laidOut, ref boundariesHit, ref cacheStats))
            {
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
        var hadExplicitW = float.IsFinite(ResolveDimension(ext.Width, spec.HasExplicitWidth, spec.Width, parentContentWidth));
        var hadExplicitH = float.IsFinite(ResolveDimension(ext.Height, spec.HasExplicitHeight, spec.Height, parentContentHeight));

        box.Margin = resolvedMargin;
        box.Border = spec.Border;
        box.Padding = spec.Padding;
        box.BorderBox = nextBorderBox;
        laidOut++;

        var topology = arena.GetTopology(node);
        if (topology.ChildCount > 0)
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
                ref laidOut,
                ref boundariesHit,
                ref cacheStats);
        }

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
            hasDefiniteWidthForPercent,
            hasDefiniteHeightForPercent,
            hadExplicitW,
            hadExplicitH,
            resolvedMargin);

        arena.ClearDirty(node, DirtyFlags.Layout | DirtyFlags.SubtreeDirty);
    }

    private bool TryVisitDirtySubtree(
        NodeArena arena,
        LayoutStyleTable? extTable,
        ArenaLayoutCache cache,
        NodeId parent,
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

                if (!CanCutoffAtRelayoutBoundary(arena, extTable, cache, child, out var final))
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
                    hasDefiniteWidthForPercent: (final.Flags & FinalLayoutEntry.FlagDefiniteW) != 0,
                    hasDefiniteHeightForPercent: (final.Flags & FinalLayoutEntry.FlagDefiniteH) != 0,
                    resolvedMargin: final.ResolvedMargin,
                    ref laidOut,
                    ref boundariesHit,
                    ref cacheStats);
            }
            else
            {
                if (!TryVisitDirtySubtree(arena, extTable, cache, child, ref laidOut, ref boundariesHit, ref cacheStats))
                {
                    // A descendant boundary escaped its outer bounds: if child itself is a RelayoutBoundary
                    // whose outer box is still unchanged, contain the relayout at child; otherwise bubble up.
                    if ((arena.GetBoundaries(child) & NodeBoundaryFlags.RelayoutBoundary) != 0
                        && CanCutoffAtRelayoutBoundary(arena, extTable, cache, child, out var childFinal))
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
        out FinalLayoutEntry final)
    {
        if (!cache.TryGetFinal(node, _measurerEpoch, out final))
        {
            return false;
        }

        ref var spec = ref arena.GetLayoutSpec(node);
        var ext = extTable is not null ? extTable.GetUnchecked(node) : default;

        // If non-auto margins changed on the boundary itself, parent positioning needs relayout.
        if (ext.AutoMargins == AutoMarginEdges.None && spec.Margin != final.ResolvedMargin)
        {
            return false;
        }

        var insetsH = spec.Padding.Horizontal + spec.Border.Horizontal;
        var insetsV = spec.Padding.Vertical + spec.Border.Vertical;

        var explicitW = ResolveDimension(ext.Width, spec.HasExplicitWidth, spec.Width, final.ParentContentWidth);
        var hadExplicitW = (final.Flags & FinalLayoutEntry.FlagHadExplicitW) != 0;
        if (float.IsFinite(explicitW) != hadExplicitW)
        {
            return false;
        }
        if (float.IsFinite(explicitW))
        {
            var minW = MathF.Max(insetsH, ResolveMin(ext.MinWidth, spec.MinWidth, final.ParentContentWidth));
            var maxW = ResolveMax(ext.MaxWidth, final.ParentContentWidth);
            var expectedW = ClampMinMax(explicitW, minW, maxW);
            if (MathF.Abs(expectedW - final.BorderWidth) > FloatEpsilon)
            {
                return false;
            }
        }

        var explicitH = ResolveDimension(ext.Height, spec.HasExplicitHeight, spec.Height, final.ParentContentHeight);
        var hadExplicitH = (final.Flags & FinalLayoutEntry.FlagHadExplicitH) != 0;
        if (float.IsFinite(explicitH) != hadExplicitH)
        {
            return false;
        }
        if (float.IsFinite(explicitH))
        {
            var minH = MathF.Max(insetsV, ResolveMin(ext.MinHeight, spec.MinHeight, final.ParentContentHeight));
            var maxH = ResolveMax(ext.MaxHeight, final.ParentContentHeight);
            var expectedH = ClampMinMax(explicitH, minH, maxH);
            if (MathF.Abs(expectedH - final.BorderHeight) > FloatEpsilon)
            {
                return false;
            }
        }

        return true;
    }

    private Size2F ComputeNodeSize(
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

        var insetsH = spec.Padding.Horizontal + spec.Border.Horizontal;
        var insetsV = spec.Padding.Vertical + spec.Border.Vertical;

        var resolvedMinW = MathF.Max(insetsH, ResolveMin(ext.MinWidth, spec.MinWidth, parentContentWidth));
        var resolvedMaxW = ResolveMax(ext.MaxWidth, parentContentWidth);
        var resolvedMinH = MathF.Max(insetsV, ResolveMin(ext.MinHeight, spec.MinHeight, parentContentHeight));
        var resolvedMaxH = ResolveMax(ext.MaxHeight, parentContentHeight);

        var minW = clampWidth ? resolvedMinW : insetsH;
        var maxW = clampWidth ? resolvedMaxW : float.PositiveInfinity;
        var minH = clampHeight ? resolvedMinH : insetsV;
        var maxH = clampHeight ? resolvedMaxH : float.PositiveInfinity;

        if (!float.IsFinite(knownWidth))
        {
            var explicitW = ResolveDimension(ext.Width, spec.HasExplicitWidth, spec.Width, parentContentWidth);
            if (float.IsFinite(explicitW))
            {
                knownWidth = ClampMinMax(explicitW, minW, maxW);
            }
        }

        if (!float.IsFinite(knownHeight))
        {
            var explicitH = ResolveDimension(ext.Height, spec.HasExplicitHeight, spec.Height, parentContentHeight);
            if (float.IsFinite(explicitH))
            {
                knownHeight = ClampMinMax(explicitH, minH, maxH);
            }
        }

        if (float.IsFinite(knownWidth) && float.IsFinite(knownHeight))
        {
            return new Size2F(MathF.Max(0f, knownWidth), MathF.Max(0f, knownHeight));
        }

        // Normalize percentage parent keys: nodes without % dimensions are independent of parentContentW/H,
        // preventing spurious cache misses across deep nested auto-sized flex trees (O(2^n) -> O(n)).
        var usesPercentW = ext.Width.IsPercent || ext.MinWidth.IsPercent || ext.MaxWidth.IsPercent;
        var usesPercentH = ext.Height.IsPercent || ext.MinHeight.IsPercent || ext.MaxHeight.IsPercent;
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
        if (topology.ChildCount > 0)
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
        var isText = arena.GetTag(node) == ElementTag.Text || arena.GetText(node) is { Length: > 0 };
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
        ref int laidOut,
        ref int boundariesHit,
        ref LayoutCacheStatsAccumulator cacheStats)
    {
        var direction = ext.HasFlexDirection
            ? ext.FlexDirection
            : (spec.IsFlexRow ? FlexDirection.Row : FlexDirection.Column);
        var isRow = direction is FlexDirection.Row or FlexDirection.RowReverse;
        var isMainReverse = direction is FlexDirection.RowReverse or FlexDirection.ColumnReverse;
        var isWrap = ext.FlexWrap != FlexWrap.NoWrap;
        var isWrapReverse = ext.FlexWrap == FlexWrap.WrapReverse;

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

        try
        {
            // Step 1: Collect children & stably sort by CSS `order` only when needed.
            var collected = 0;
            var needsSort = false;
            var prevOrder = int.MinValue;
            var child = topology.FirstChild;
            while (!child.IsNone && collected < itemCount)
            {
                ref var cs = ref arena.GetLayoutSpec(child);
                var ce = extTable is not null ? extTable.GetUnchecked(child) : default;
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
                item.FlexGrow = MathF.Max(0f, cs.FlexGrow);
                item.FlexShrink = MathF.Max(0f, ce.HasFlexShrink ? ce.FlexShrink : cs.FlexShrink);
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

                // Step 3 (inline): Resolve item min/max, flex-basis, and hypothetical main size.
                var itemInsetsH = cs.Padding.Horizontal + cs.Border.Horizontal;
                var itemInsetsV = cs.Padding.Vertical + cs.Border.Vertical;
                var itemMinW = MathF.Max(itemInsetsH, ResolveMin(ce.MinWidth, cs.MinWidth, percentBasisW));
                var itemMaxW = ResolveMax(ce.MaxWidth, percentBasisW);
                var itemMinH = MathF.Max(itemInsetsV, ResolveMin(ce.MinHeight, cs.MinHeight, percentBasisH));
                var itemMaxH = ResolveMax(ce.MaxHeight, percentBasisH);

                item.MinMain = isRow ? itemMinW : itemMinH;
                item.MaxMain = isRow ? itemMaxW : itemMaxH;
                item.MinCross = isRow ? itemMinH : itemMinW;
                item.MaxCross = isRow ? itemMaxH : itemMaxW;

                var itemExplicitW = ResolveDimension(ce.Width, cs.HasExplicitWidth, cs.Width, percentBasisW);
                var itemExplicitH = ResolveDimension(ce.Height, cs.HasExplicitHeight, cs.Height, percentBasisH);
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

                collected++;
                child = arena.GetTopology(child).NextSibling;
            }

            if (collected == 0)
            {
                var emptyW = float.IsFinite(knownWidth) ? knownWidth : ClampMinMax(insetsH, minWidth, maxWidth);
                var emptyH = float.IsFinite(knownHeight) ? knownHeight : ClampMinMax(insetsV, minHeight, maxHeight);
                return new Size2F(emptyW, emptyH);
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

                for (var i = 0; i < line.Count; i++)
                {
                    ref var item = ref items[line.StartIndex + i];
                    if (item.HasDefiniteCross)
                    {
                        ref var cs = ref arena.GetLayoutSpec(item.Node);
                        var ce = extTable is not null ? extTable.GetUnchecked(item.Node) : default;
                        var rawCross = isRow
                            ? ResolveDimension(ce.Height, cs.HasExplicitHeight, cs.Height, percentBasisH)
                            : ResolveDimension(ce.Width, cs.HasExplicitWidth, cs.Width, percentBasisW);
                        item.HypotheticalCrossSize = ClampMinMax(rawCross, item.MinCross, item.MaxCross);
                    }
                    else if (singleLineDefiniteCross
                        && item.EffectiveAlign == AlignItems.Stretch
                        && !HasCrossAutoMargins(item.AutoMargins, isRow))
                    {
                        // Single-line definite cross container stretches this item directly without extra measurement.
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
                if (!isWrapReverse)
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
                            borderOffsetInLine = isWrapReverse ? itemCrossFree : 0f;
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
                            AlignItems.End => !isWrapReverse
                                ? (line.CrossSize - item.MarginCrossAfter - item.UsedCrossSize)
                                : item.MarginCrossBefore,
                            _ => !isWrapReverse
                                ? item.MarginCrossBefore
                                : (line.CrossSize - item.MarginCrossAfter - item.UsedCrossSize)
                        };
                    }

                    item.CrossPos = line.CrossPos + borderOffsetInLine;
                }
            }

            // Step 9: Recursively lay out each child at its final viewport-relative coordinates.
            var contentX = originX + padBorderL;
            var contentY = originY + padBorderT;
            var containerHasDefiniteMain = isRow ? hasDefiniteWidthForPercent : hasDefiniteHeightForPercent;
            var containerHasDefiniteCross = isRow ? hasDefiniteHeightForPercent : hasDefiniteWidthForPercent;

            for (var i = 0; i < collected; i++)
            {
                ref var item = ref items[i];
                var childX = contentX + (isRow ? item.MainPos : item.CrossPos);
                var childY = contentY + (isRow ? item.CrossPos : item.MainPos);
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
                    hasDefiniteWidthForPercent: childDefiniteW,
                    hasDefiniteHeightForPercent: childDefiniteH,
                    resolvedMargin: childMargin,
                    ref laidOut,
                    ref boundariesHit,
                    ref cacheStats);
            }

            return new Size2F(knownWidth, knownHeight);
        }
        finally
        {
            ArrayPool<FlexItem>.Shared.Return(items, clearArray: false);
            ArrayPool<FlexLine>.Shared.Return(lines, clearArray: false);
        }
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

    private TextMetrics MeasureNodeText(NodeArena arena, NodeId node, float maxWidth)
    {
        var text = arena.GetText(node) ?? string.Empty;
        var fontSize = arena.GetVisualStyle(node).FontSize;
        var req = new TextMeasureRequest(text, fontSize, maxWidth);
        return _textMeasurer.Measure(in req);
    }

    private static AvailableSpace ComputeInnerAvailableSpace(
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

    private static float ResolveDimension(LayoutLength extLen, bool hasSpecLen, float specLen, float containingSize)
    {
        if (!extLen.IsAuto)
        {
            return extLen.TryResolve(containingSize, out var resolved) ? resolved : float.NaN;
        }
        return hasSpecLen ? specLen : float.NaN;
    }

    private static float ResolveMin(LayoutLength extMin, float specMin, float containingSize)
    {
        if (!extMin.IsAuto)
        {
            return extMin.TryResolve(containingSize, out var resolved) ? MathF.Max(0f, resolved) : 0f;
        }
        return MathF.Max(0f, specMin);
    }

    private static float ResolveMax(LayoutLength extMax, float containingSize)
    {
        if (!extMax.IsAuto)
        {
            return extMax.TryResolve(containingSize, out var resolved) ? MathF.Max(0f, resolved) : float.PositiveInfinity;
        }
        return float.PositiveInfinity;
    }

    private static float ClampMinMax(float value, float min, float max)
        => MathF.Max(min, MathF.Min(value, max));

    private static AlignItems ResolveAlignSelf(AlignSelf alignSelf, AlignItems parentAlignItems) => alignSelf switch
    {
        AlignSelf.Stretch => AlignItems.Stretch,
        AlignSelf.Start => AlignItems.Start,
        AlignSelf.Center => AlignItems.Center,
        AlignSelf.End => AlignItems.End,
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

    private static void ComputeDistribution(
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

    private static void ComputeAlignContentDistribution(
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

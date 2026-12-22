using System.Runtime.CompilerServices;
using WowUI.Core;

namespace WowUI.Layout;

/// <summary>Per-pass measurement cache and <see cref="NodeBoundaryFlags.RelayoutBoundary"/> cutoff telemetry.</summary>
public readonly record struct LayoutCacheStats(
    int MeasureHits,
    int MeasureMisses,
    int RelayoutBoundaryCutoffs,
    int CleanSubtreesSkipped);

internal struct LayoutCacheStatsAccumulator
{
    public int MeasureHits;
    public int MeasureMisses;
    public int RelayoutBoundaryCutoffs;
    public int CleanSubtreesSkipped;

    public readonly LayoutCacheStats ToStats()
        => new(MeasureHits, MeasureMisses, RelayoutBoundaryCutoffs, CleanSubtreesSkipped);
}

internal struct MeasureCacheEntry
{
    public const byte FlagValid = 1 << 0;
    public const byte FlagClampWidth = 1 << 1;
    public const byte FlagClampHeight = 1 << 2;

    public float KnownWidth;
    public float KnownHeight;
    public float ParentContentWidth;
    public float ParentContentHeight;
    public float AvailWidthValue;
    public float AvailHeightValue;
    public float ResultWidth;
    public float ResultHeight;
    public byte AvailWidthKind;
    public byte AvailHeightKind;
    public byte Flags;

    public readonly bool Matches(
        float knownWidth,
        float knownHeight,
        float parentContentWidth,
        float parentContentHeight,
        byte availWidthKind,
        float availWidthValue,
        byte availHeightKind,
        float availHeightValue,
        bool clampWidth,
        bool clampHeight)
    {
        if ((Flags & FlagValid) == 0)
        {
            return false;
        }

        var expectedFlags = (byte)(FlagValid
            | (clampWidth ? FlagClampWidth : 0)
            | (clampHeight ? FlagClampHeight : 0));
        if (Flags != expectedFlags)
        {
            return false;
        }

        if (AvailWidthKind != availWidthKind || AvailHeightKind != availHeightKind)
        {
            return false;
        }

        return FloatKeyEquals(KnownWidth, knownWidth)
            && FloatKeyEquals(KnownHeight, knownHeight)
            && FloatKeyEquals(ParentContentWidth, parentContentWidth)
            && FloatKeyEquals(ParentContentHeight, parentContentHeight)
            && (availWidthKind != 0 || FloatKeyEquals(AvailWidthValue, availWidthValue))
            && (availHeightKind != 0 || FloatKeyEquals(AvailHeightValue, availHeightValue));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool FloatKeyEquals(float a, float b)
        => (float.IsNaN(a) && float.IsNaN(b)) || a == b;
}

/// <summary>
/// Taffy-inspired 9-slot inline measurement cache per measured node (value-type inline array, zero per-node heap objects).
/// Collapses O(2^n) nested flex re-measurement blowup into linear O(n).
/// </summary>
[InlineArray(9)]
internal struct MeasureSlotArray
{
    private MeasureCacheEntry _element0;
}

internal struct FinalLayoutEntry
{
    public const byte FlagValid = 1 << 0;
    public const byte FlagDefiniteW = 1 << 1;
    public const byte FlagDefiniteH = 1 << 2;
    public const byte FlagHadExplicitW = 1 << 3;
    public const byte FlagHadExplicitH = 1 << 4;

    public const byte InsetMaskLeft = 1 << 0;
    public const byte InsetMaskRight = 1 << 1;
    public const byte InsetMaskTop = 1 << 2;
    public const byte InsetMaskBottom = 1 << 3;

    public float BorderX;
    public float BorderY;
    public float BorderWidth;
    public float BorderHeight;
    public float ParentContentWidth;
    public float ParentContentHeight;
    public LayoutRect AbsContainingBlock;
    public LayoutRect ViewportRect;
    public EdgeInsets ResolvedMargin;
    public LayoutDisplayMode Display;
    public PositionType Position;
    public AutoMarginEdges AutoMargins;
    public byte InsetPresenceMask;
    public float RelativeOffsetX;
    public float RelativeOffsetY;
    public float FlexGrow;
    public float FlexShrink;
    public LayoutLength FlexBasis;
    public GridPlacement GridPlacement;
    public AlignSelf AlignSelf;
    public AlignSelf JustifySelf;
    public int Order;
    public LayoutBoxSizing BoxSizing;
    public float AspectRatio;
    public byte Flags;

    public readonly bool IsValid => (Flags & FlagValid) != 0;
}

internal struct NodeCacheHeader
{
    public byte Generation;
    public uint MeasurerEpoch;
    public uint InvalidatedForPassId;
    public int MeasureBucketPlusOne; // 0 = no bucket assigned yet; > 0 => index = MeasureBucketPlusOne - 1
    public int LastChildCount;
    public NodeId LastFirstChild;
    public FinalLayoutEntry Final;
}

/// <summary>
/// Per-arena generation-validated layout cache storing compact per-node final layout snapshots alongside
/// an on-demand SoA pool of 9-slot <see cref="MeasureSlotArray"/> buckets (allocated only for nodes that
/// actually require intrinsic measurement, avoiding LOH pressure on large fixed-size trees).
/// </summary>
internal sealed class ArenaLayoutCache
{
    private NodeCacheHeader[] _headers;
    private MeasureSlotArray[] _measureBuckets;
    private int _measureBucketCount;
    private float _lastViewportWidth = float.NaN;
    private float _lastViewportHeight = float.NaN;
    private float _lastRootFontSize = float.NaN;
    private bool _rootFontSizeChangedThisPass;

    public ArenaLayoutCache(int initialCapacity)
    {
        _headers = new NodeCacheHeader[Math.Max(16, initialCapacity)];
        _measureBuckets = new MeasureSlotArray[16];
    }

    public bool RootFontSizeChangedThisPass => _rootFontSizeChangedThisPass;

    public void UpdatePassContext(float viewportWidth, float viewportHeight, float rootFontSize)
    {
        var vpChanged = !float.IsNaN(_lastViewportWidth)
            && (_lastViewportWidth != viewportWidth || _lastViewportHeight != viewportHeight);
        var rootFsChanged = !float.IsNaN(_lastRootFontSize) && _lastRootFontSize != rootFontSize;
        _rootFontSizeChangedThisPass = rootFsChanged;
        if (vpChanged || rootFsChanged)
        {
            for (var i = 0; i < _measureBucketCount; i++)
            {
                ClearMeasureBucket(i);
            }
        }
        _lastViewportWidth = viewportWidth;
        _lastViewportHeight = viewportHeight;
        _lastRootFontSize = rootFontSize;
    }

    public void ClearAll()
    {
        Array.Clear(_headers, 0, _headers.Length);
        Array.Clear(_measureBuckets, 0, _measureBucketCount);
        _measureBucketCount = 0;
        _lastViewportWidth = float.NaN;
        _lastViewportHeight = float.NaN;
        _lastRootFontSize = float.NaN;
        _rootFontSizeChangedThisPass = false;
    }

    /// <summary>
    /// Computes the Taffy-style 9-slot index (0..8) from known dimensions and available-space modes:
    /// Slot 0: (knownW, knownH)
    /// Slot 1: (knownW, availH=Definite/MinContent), Slot 2: (knownW, availH=MaxContent)
    /// Slot 3: (availW=Definite/MinContent, knownH), Slot 4: (availW=MaxContent, knownH)
    /// Slots 5..8: neither known — 2x2 combinations of (availW == MaxContent, availH == MaxContent).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ComputeMeasureSlot(float knownWidth, float knownHeight, byte availWidthKind, byte availHeightKind)
    {
        const byte maxContentKind = 2;
        var hasKnownW = float.IsFinite(knownWidth);
        var hasKnownH = float.IsFinite(knownHeight);

        if (hasKnownW && hasKnownH) return 0;
        if (hasKnownW) return availHeightKind == maxContentKind ? 2 : 1;
        if (hasKnownH) return availWidthKind == maxContentKind ? 4 : 3;

        var wMax = availWidthKind == maxContentKind;
        var hMax = availHeightKind == maxContentKind;
        if (wMax) return hMax ? 5 : 6;
        return hMax ? 7 : 8;
    }

    public bool TryGetMeasure(
        NodeArena arena,
        NodeId node,
        uint currentPassId,
        uint measurerEpoch,
        int slotIndex,
        float knownWidth,
        float knownHeight,
        float parentContentWidth,
        float parentContentHeight,
        byte availWidthKind,
        float availWidthValue,
        byte availHeightKind,
        float availHeightValue,
        bool clampWidth,
        bool clampHeight,
        out float width,
        out float height)
    {
        ref var header = ref EnsureHeaderFresh(arena, node, currentPassId, measurerEpoch);
        var bucketIdx = header.MeasureBucketPlusOne - 1;
        if (bucketIdx >= 0)
        {
            ref var entry = ref _measureBuckets[bucketIdx][slotIndex];
            if (entry.Matches(
                knownWidth,
                knownHeight,
                parentContentWidth,
                parentContentHeight,
                availWidthKind,
                availWidthValue,
                availHeightKind,
                availHeightValue,
                clampWidth,
                clampHeight))
            {
                width = entry.ResultWidth;
                height = entry.ResultHeight;
                return true;
            }
        }

        width = 0f;
        height = 0f;
        return false;
    }

    public void StoreMeasure(
        NodeArena arena,
        NodeId node,
        uint currentPassId,
        uint measurerEpoch,
        int slotIndex,
        float knownWidth,
        float knownHeight,
        float parentContentWidth,
        float parentContentHeight,
        byte availWidthKind,
        float availWidthValue,
        byte availHeightKind,
        float availHeightValue,
        bool clampWidth,
        bool clampHeight,
        float resultWidth,
        float resultHeight)
    {
        ref var header = ref EnsureHeaderFresh(arena, node, currentPassId, measurerEpoch);
        var bucketIdx = header.MeasureBucketPlusOne - 1;
        if (bucketIdx < 0)
        {
            bucketIdx = AllocateMeasureBucket();
            header.MeasureBucketPlusOne = bucketIdx + 1;
        }

        ref var entry = ref _measureBuckets[bucketIdx][slotIndex];
        entry.KnownWidth = knownWidth;
        entry.KnownHeight = knownHeight;
        entry.ParentContentWidth = parentContentWidth;
        entry.ParentContentHeight = parentContentHeight;
        entry.AvailWidthKind = availWidthKind;
        entry.AvailWidthValue = availWidthValue;
        entry.AvailHeightKind = availHeightKind;
        entry.AvailHeightValue = availHeightValue;
        entry.Flags = (byte)(MeasureCacheEntry.FlagValid
            | (clampWidth ? MeasureCacheEntry.FlagClampWidth : 0)
            | (clampHeight ? MeasureCacheEntry.FlagClampHeight : 0));
        entry.ResultWidth = resultWidth;
        entry.ResultHeight = resultHeight;
    }

    public void StoreFinalLayout(
        NodeArena arena,
        NodeId node,
        uint measurerEpoch,
        float borderX,
        float borderY,
        float borderWidth,
        float borderHeight,
        float parentContentWidth,
        float parentContentHeight,
        LayoutRect absContainingBlock,
        LayoutRect viewportRect,
        PositionType position,
        AutoMarginEdges autoMargins,
        byte insetPresenceMask,
        float relativeOffsetX,
        float relativeOffsetY,
        float flexGrow,
        float flexShrink,
        LayoutLength flexBasis,
        bool definiteW,
        bool definiteH,
        bool hadExplicitW,
        bool hadExplicitH,
        EdgeInsets resolvedMargin,
        GridPlacement gridPlacement,
        AlignSelf alignSelf,
        AlignSelf justifySelf,
        int order,
        LayoutDisplayMode display = LayoutDisplayMode.Flex,
        LayoutBoxSizing boxSizing = LayoutBoxSizing.BorderBox,
        float aspectRatio = 0f)
    {
        var idx = node.Index;
        if (idx >= _headers.Length)
        {
            GrowHeaders(Math.Max(arena.Capacity, idx + 1));
        }

        ref var header = ref _headers[idx];
        if (header.Generation != node.Generation || header.MeasurerEpoch != measurerEpoch)
        {
            ResetHeaderPreservingBucket(ref header, node.Generation, measurerEpoch);
        }

        var top = arena.GetTopology(node);
        header.LastChildCount = top.ChildCount;
        header.LastFirstChild = top.FirstChild;

        header.Final = new FinalLayoutEntry
        {
            BorderX = borderX,
            BorderY = borderY,
            BorderWidth = borderWidth,
            BorderHeight = borderHeight,
            ParentContentWidth = parentContentWidth,
            ParentContentHeight = parentContentHeight,
            AbsContainingBlock = absContainingBlock,
            ViewportRect = viewportRect,
            ResolvedMargin = resolvedMargin,
            Display = display,
            Position = position,
            AutoMargins = autoMargins,
            InsetPresenceMask = insetPresenceMask,
            RelativeOffsetX = relativeOffsetX,
            RelativeOffsetY = relativeOffsetY,
            FlexGrow = flexGrow,
            FlexShrink = flexShrink,
            FlexBasis = flexBasis,
            GridPlacement = gridPlacement,
            AlignSelf = alignSelf,
            JustifySelf = justifySelf,
            Order = order,
            BoxSizing = boxSizing,
            AspectRatio = aspectRatio,
            Flags = (byte)(FinalLayoutEntry.FlagValid
                | (definiteW ? FinalLayoutEntry.FlagDefiniteW : 0)
                | (definiteH ? FinalLayoutEntry.FlagDefiniteH : 0)
                | (hadExplicitW ? FinalLayoutEntry.FlagHadExplicitW : 0)
                | (hadExplicitH ? FinalLayoutEntry.FlagHadExplicitH : 0))
        };
    }

    public bool TryGetFinal(NodeId node, uint measurerEpoch, out FinalLayoutEntry final)
    {
        var idx = node.Index;
        if ((uint)idx < (uint)_headers.Length)
        {
            ref var header = ref _headers[idx];
            if (header.Generation == node.Generation && header.MeasurerEpoch == measurerEpoch && header.Final.IsValid)
            {
                final = header.Final;
                return true;
            }
        }
        final = default;
        return false;
    }

    public bool HasTopologyChanged(NodeId node, uint measurerEpoch, in TreeTopology top)
    {
        var idx = node.Index;
        if ((uint)idx >= (uint)_headers.Length) return true;
        ref var header = ref _headers[idx];
        if (header.Generation != node.Generation || header.MeasurerEpoch != measurerEpoch || !header.Final.IsValid)
        {
            return true;
        }
        return header.LastChildCount != top.ChildCount || header.LastFirstChild != top.FirstChild;
    }

    private ref NodeCacheHeader EnsureHeaderFresh(
        NodeArena arena,
        NodeId node,
        uint currentPassId,
        uint measurerEpoch)
    {
        var idx = node.Index;
        if (idx >= _headers.Length)
        {
            GrowHeaders(Math.Max(arena.Capacity, idx + 1));
        }

        ref var header = ref _headers[idx];
        if (header.Generation != node.Generation || header.MeasurerEpoch != measurerEpoch)
        {
            ResetHeaderPreservingBucket(ref header, node.Generation, measurerEpoch);
        }

        var top = arena.GetTopology(node);
        var topologyChanged = header.Final.IsValid
            && (header.LastChildCount != top.ChildCount || header.LastFirstChild != top.FirstChild);

        if (((arena.GetDirty(node) & (DirtyFlags.Layout | DirtyFlags.SubtreeDirty)) != 0 || topologyChanged)
            && header.InvalidatedForPassId != currentPassId)
        {
            ClearMeasureBucket(header.MeasureBucketPlusOne - 1);
            header.InvalidatedForPassId = currentPassId;
        }

        return ref header;
    }

    private void ResetHeaderPreservingBucket(ref NodeCacheHeader header, byte generation, uint measurerEpoch)
    {
        var existingBucket = header.MeasureBucketPlusOne;
        ClearMeasureBucket(existingBucket - 1);
        header = default;
        header.Generation = generation;
        header.MeasurerEpoch = measurerEpoch;
        header.MeasureBucketPlusOne = existingBucket;
    }

    private void ClearMeasureBucket(int bucketIdx)
    {
        if (bucketIdx < 0) return;
        ref var bucket = ref _measureBuckets[bucketIdx];
        for (var i = 0; i < 9; i++)
        {
            bucket[i].Flags = 0;
        }
    }

    private int AllocateMeasureBucket()
    {
        var idx = _measureBucketCount++;
        if (idx >= _measureBuckets.Length)
        {
            Array.Resize(ref _measureBuckets, _measureBuckets.Length * 2);
        }
        return idx;
    }

    private void GrowHeaders(int requiredCapacity)
    {
        var newCap = _headers.Length;
        while (newCap < requiredCapacity)
        {
            newCap *= 2;
        }
        Array.Resize(ref _headers, newCap);
    }
}

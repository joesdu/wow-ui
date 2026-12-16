using System.Diagnostics;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;

namespace WowUI.Rendering.Abstractions;

/// <summary>
/// 6-stage 120fps on-demand frame pipeline: Input -> ReactiveFlush -> Style -> Layout -> Paint(DisplayList) -> GPU Submit.
/// When no node, overlay, viewport, or animation is dirty, recording and GPU submission are skipped completely.
/// </summary>
public sealed class RenderFramePipeline
{
    private const DirtyFlags ClearAfterRenderMask = DirtyFlags.Style | DirtyFlags.Paint | DirtyFlags.Compositor | DirtyFlags.SubtreeDirty;
    private const DirtyFlags BoundaryInvalidateMask = DirtyFlags.Style | DirtyFlags.Layout | DirtyFlags.Paint | DirtyFlags.SubtreeDirty;

    private sealed class BoundaryCacheEntry
    {
        public NodeId NodeId;
        public DisplayList DisplayList { get; } = new();
        public uint Version;
        public int RecordCount;
        public float LastWidth;
        public float LastHeight;
        public EdgeInsets LastPadding;
        public EdgeInsets LastBorder;
        public int LastSubtreeNodeCount;
        public bool IsDirty = true;
    }

    private readonly NodeArena _arena;
    private readonly ReactiveScheduler _reactive;
    private readonly FlexLayoutEngine _layout;
    private readonly IRenderBackend _backend;
    private readonly DisplayList _displayList = new();
    private readonly Dictionary<uint, BoundaryCacheEntry> _boundaryCache = new();
    private readonly List<uint> _retiredBoundaryIds = new();
    private readonly List<uint> _pruneScratch = new();
    private long _frameNumber;
    private long _skippedFrames;
    private long _repaintBoundaryHits;
    private long _repaintBoundaryMisses;
    private int _frameRequested;
    private uint _clearColorRgba = 0xFFF5F5F5u;
    private Action<DisplayList>? _overlayPaintHook;

    private bool _hasRenderedFrame;
    private NodeId _lastRoot = NodeId.None;
    private float _lastViewportWidth;
    private float _lastViewportHeight;
    private float _lastScaleFactor;
    private int _lastActiveNodes;
    private long _lastSeenReactiveNotifications;

    public FrameMetricsRingBuffer MetricsHistory { get; } = new(240);

    public uint ClearColorRgba
    {
        get => _clearColorRgba;
        set
        {
            if (_clearColorRgba != value)
            {
                _clearColorRgba = value;
                RequestFrame();
            }
        }
    }

    public Action<DisplayList>? OverlayPaintHook
    {
        get => _overlayPaintHook;
        set
        {
            if (_overlayPaintHook != value)
            {
                _overlayPaintHook = value;
                RequestFrame();
            }
        }
    }

    public Action? StyleRecalcHook { get; set; }

    /// <summary>True while an animation or transition requires continuous frame rendering.</summary>
    public bool HasActiveAnimations { get; set; }

    /// <summary>Optional dynamic predicate queried each tick to determine whether animations are running.</summary>
    public Func<bool>? AnimationActivePredicate { get; set; }

    /// <summary>Total number of frames actually recorded and submitted to the render backend.</summary>
    public long RenderedFrames => _frameNumber;

    /// <summary>Total number of ticks skipped because the scene was completely clean (or viewport was empty).</summary>
    public long SkippedFrames => _skippedFrames;

    /// <summary>Number of live <see cref="NodeBoundaryFlags.RepaintBoundary"/> subtrees currently cached.</summary>
    public int RepaintBoundaryCount => _boundaryCache.Count;

    /// <summary>Total number of cached RepaintBoundary subtree reuses (cache hits) across frames.</summary>
    public long RepaintBoundaryCacheHits => _repaintBoundaryHits;

    /// <summary>Total number of RepaintBoundary subtree recordings (initial builds + dirty re-recordings).</summary>
    public long RepaintBoundaryCacheMisses => _repaintBoundaryMisses;

    /// <summary>Ratio of RepaintBoundary cache hits to total boundary lookups (0.0 when none recorded yet).</summary>
    public double RepaintBoundaryHitRate
    {
        get
        {
            var total = _repaintBoundaryHits + _repaintBoundaryMisses;
            return total == 0 ? 0.0 : (double)_repaintBoundaryHits / total;
        }
    }

    /// <summary>Returns how many times the specified RepaintBoundary node's subtree has been recorded.</summary>
    public int GetBoundaryRecordCount(NodeId node)
        => _boundaryCache.TryGetValue(node.RawValue, out var entry) ? entry.RecordCount : 0;

    public RenderFramePipeline(
        NodeArena arena,
        ReactiveScheduler reactive,
        FlexLayoutEngine layout,
        IRenderBackend backend)
    {
        _arena = arena;
        _reactive = reactive;
        _layout = layout;
        _backend = backend;
        _lastSeenReactiveNotifications = reactive.TotalNotifications;

        if (_layout.TextMeasurer is EstimatedTextMeasurer && _backend.TextMeasurer is { } backendMeasurer)
        {
            _layout.TextMeasurer = backendMeasurer;
        }
    }

    /// <summary>Requests a frame render on the next tick (thread-safe). Used for overlay changes, repaint events, or explicit invalidation.</summary>
    public void RequestFrame() => Interlocked.Exchange(ref _frameRequested, 1);

    /// <summary>Returns true if a frame currently has pending reactive updates, dirty nodes, overlay/explicit requests, viewport changes, or active animations.</summary>
    public bool NeedsFrame(NodeId root, float viewportWidth, float viewportHeight, float scaleFactor = 1f)
    {
        if (viewportWidth <= 0f || viewportHeight <= 0f || !_arena.IsAlive(root))
        {
            return false;
        }

        if (Volatile.Read(ref _frameRequested) != 0) return true;
        if (HasActiveAnimations || (AnimationActivePredicate?.Invoke() ?? false)) return true;
        if (_reactive.TotalNotifications != _lastSeenReactiveNotifications) return true;
        if (!_hasRenderedFrame || root != _lastRoot) return true;
        if (viewportWidth != _lastViewportWidth || viewportHeight != _lastViewportHeight || scaleFactor != _lastScaleFactor) return true;
        if (_arena.ActiveCount != _lastActiveNodes) return true;

        return _arena.GetDirty(root) != DirtyFlags.None;
    }

    public FrameMetrics TickFrame(NodeId root, float viewportWidth, float viewportHeight, float scaleFactor = 1f)
    {
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var t0 = Stopwatch.GetTimestamp();

        // 1. Input stage placeholder (processed by Platform host before TickFrame)
        var tInput = Stopwatch.GetTimestamp();

        // 2. Reactive Flush (always drains queued signal effects so newly dirtied nodes are visible immediately)
        _reactive.FlushFrame();
        _lastSeenReactiveNotifications = _reactive.TotalNotifications;
        var tReactive = Stopwatch.GetTimestamp();

        var rootAlive = _arena.IsAlive(root);
        if (!rootAlive || viewportWidth <= 0f || viewportHeight <= 0f)
        {
            _skippedFrames++;
            var tSkip = Stopwatch.GetTimestamp();
            var allocSkip = GC.GetAllocatedBytesForCurrentThread();
            return new FrameMetrics(
                FrameNumber: _frameNumber,
                TotalFrameMs: ElapsedMs(t0, tSkip),
                InputMs: ElapsedMs(t0, tInput),
                ReactiveFlushMs: ElapsedMs(tInput, tReactive),
                StyleMs: 0,
                LayoutMs: 0,
                PaintRecordMs: 0,
                GpuSubmitMs: 0,
                ActiveNodes: _arena.ActiveCount,
                NodesLaidOut: 0,
                DrawCommands: 0,
                ManagedAllocatedBytesDelta: Math.Max(0, allocSkip - allocBefore),
                Skipped: true);
        }

        var viewportChanged = !_hasRenderedFrame
            || root != _lastRoot
            || viewportWidth != _lastViewportWidth
            || viewportHeight != _lastViewportHeight
            || scaleFactor != _lastScaleFactor;
        var treeCountChanged = !_hasRenderedFrame || _arena.ActiveCount != _lastActiveNodes;
        var animationActive = HasActiveAnimations || (AnimationActivePredicate?.Invoke() ?? false);
        var frameRequested = Volatile.Read(ref _frameRequested) != 0;
        var rootDirty = _arena.GetDirty(root);

        if (!viewportChanged && !treeCountChanged && !animationActive && !frameRequested && rootDirty == DirtyFlags.None)
        {
            _skippedFrames++;
            var tSkip = Stopwatch.GetTimestamp();
            var allocSkip = GC.GetAllocatedBytesForCurrentThread();
            return new FrameMetrics(
                FrameNumber: _frameNumber,
                TotalFrameMs: ElapsedMs(t0, tSkip),
                InputMs: ElapsedMs(t0, tInput),
                ReactiveFlushMs: ElapsedMs(tInput, tReactive),
                StyleMs: 0,
                LayoutMs: 0,
                PaintRecordMs: 0,
                GpuSubmitMs: 0,
                ActiveNodes: _arena.ActiveCount,
                NodesLaidOut: 0,
                DrawCommands: 0,
                ManagedAllocatedBytesDelta: Math.Max(0, allocSkip - allocBefore),
                Skipped: true);
        }

        // Consume explicit request before recording so any invalidation triggered during hooks schedules the next frame.
        Interlocked.Exchange(ref _frameRequested, 0);

        if (viewportChanged || treeCountChanged)
        {
            _arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
        }

        // 3. Incremental Style Recalc
        StyleRecalcHook?.Invoke();
        var tStyle = Stopwatch.GetTimestamp();

        // Snapshot RepaintBoundary dirtiness BEFORE layout clears Layout/SubtreeDirty flags.
        PrepareRepaintBoundariesBeforeLayout();

        // 4. Incremental Pure C# Flexbox Layout
        var layoutStats = _layout.ComputeLayout(_arena, root, viewportWidth, viewportHeight);
        var tLayout = Stopwatch.GetTimestamp();

        // Invalidate any RepaintBoundary whose size, box insets, or subtree node count changed during layout/mutation.
        ValidateRepaintBoundariesAfterLayout(treeCountChanged);

        // 5. Paint -> Record platform-agnostic DisplayList IR (reusing clean RepaintBoundary subtrees)
        _displayList.Clear();
        _displayList.ClearColorRgba = _clearColorRgba;
        for (var i = 0; i < _retiredBoundaryIds.Count; i++)
        {
            _displayList.RetireLayer(_retiredBoundaryIds[i]);
        }
        _retiredBoundaryIds.Clear();

        RecordSubtree(root, _displayList, originOffsetX: 0f, originOffsetY: 0f, allowBoundaryCache: true);
        _overlayPaintHook?.Invoke(_displayList);
        var tPaint = Stopwatch.GetTimestamp();

        // 6. Submit to NImpeller (Native) or WebGPU/WebGL2 (WASM)
        _backend.SubmitFrame(_displayList, viewportWidth, viewportHeight, scaleFactor);
        var tSubmit = Stopwatch.GetTimestamp();

        _hasRenderedFrame = true;
        _lastRoot = root;
        _lastViewportWidth = viewportWidth;
        _lastViewportHeight = viewportHeight;
        _lastScaleFactor = scaleFactor;
        _lastActiveNodes = _arena.ActiveCount;

        var allocAfter = GC.GetAllocatedBytesForCurrentThread();
        var metrics = new FrameMetrics(
            FrameNumber: ++_frameNumber,
            TotalFrameMs: ElapsedMs(t0, tSubmit),
            InputMs: ElapsedMs(t0, tInput),
            ReactiveFlushMs: ElapsedMs(tInput, tReactive),
            StyleMs: ElapsedMs(tReactive, tStyle),
            LayoutMs: ElapsedMs(tStyle, tLayout),
            PaintRecordMs: ElapsedMs(tLayout, tPaint),
            GpuSubmitMs: ElapsedMs(tPaint, tSubmit),
            ActiveNodes: _arena.ActiveCount,
            NodesLaidOut: layoutStats.NodesLaidOut,
            DrawCommands: _displayList.CommandCount,
            ManagedAllocatedBytesDelta: Math.Max(0, allocAfter - allocBefore),
            Skipped: false);

        MetricsHistory.Push(in metrics);
        return metrics;
    }

    private void PrepareRepaintBoundariesBeforeLayout()
    {
        if (_boundaryCache.Count == 0) return;

        _pruneScratch.Clear();
        foreach (var kv in _boundaryCache)
        {
            var entry = kv.Value;
            if (!_arena.IsAlive(entry.NodeId)
                || (_arena.GetBoundaries(entry.NodeId) & NodeBoundaryFlags.RepaintBoundary) == 0)
            {
                _pruneScratch.Add(kv.Key);
                continue;
            }

            if ((_arena.GetDirty(entry.NodeId) & BoundaryInvalidateMask) != 0)
            {
                entry.IsDirty = true;
            }
        }

        for (var i = 0; i < _pruneScratch.Count; i++)
        {
            var deadId = _pruneScratch[i];
            _boundaryCache.Remove(deadId);
            _retiredBoundaryIds.Add(deadId);
        }
    }

    private void ValidateRepaintBoundariesAfterLayout(bool treeCountChanged)
    {
        if (_boundaryCache.Count == 0) return;

        foreach (var entry in _boundaryCache.Values)
        {
            if (entry.IsDirty) continue;

            ref var box = ref _arena.GetBoxModel(entry.NodeId);
            if (box.BorderBox.Width != entry.LastWidth
                || box.BorderBox.Height != entry.LastHeight
                || box.Padding != entry.LastPadding
                || box.Border != entry.LastBorder)
            {
                entry.IsDirty = true;
                continue;
            }

            if (treeCountChanged && CountSubtreeNodes(entry.NodeId) != entry.LastSubtreeNodeCount)
            {
                entry.IsDirty = true;
            }
        }
    }

    private int CountSubtreeNodes(NodeId node)
    {
        if (!_arena.IsAlive(node)) return 0;
        var count = 1;
        var child = _arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            count += CountSubtreeNodes(child);
            child = _arena.GetTopology(child).NextSibling;
        }
        return count;
    }

    private void RecordSubtree(NodeId node, DisplayList target, float originOffsetX, float originOffsetY, bool allowBoundaryCache)
    {
        if (!_arena.IsAlive(node)) return;
        ref var box = ref _arena.GetBoxModel(node);
        ref var visual = ref _arena.GetVisualStyle(node);
        var hasTransform = visual.TranslateX != 0f || visual.TranslateY != 0f;

        if (allowBoundaryCache && (_arena.GetBoundaries(node) & NodeBoundaryFlags.RepaintBoundary) != 0)
        {
            var layerId = node.RawValue;
            if (!_boundaryCache.TryGetValue(layerId, out var entry))
            {
                entry = new BoundaryCacheEntry { NodeId = node, IsDirty = true };
                _boundaryCache[layerId] = entry;
            }

            if (entry.IsDirty)
            {
                _repaintBoundaryMisses++;
                entry.Version++;
                entry.RecordCount++;
                entry.DisplayList.Clear();
                RecordNodeContent(node, entry.DisplayList, originOffsetX: box.BorderBox.X, originOffsetY: box.BorderBox.Y, includeSelfTransform: false);
                entry.LastWidth = box.BorderBox.Width;
                entry.LastHeight = box.BorderBox.Height;
                entry.LastPadding = box.Padding;
                entry.LastBorder = box.Border;
                entry.LastSubtreeNodeCount = CountSubtreeNodes(node);
                entry.IsDirty = false;
            }
            else
            {
                _repaintBoundaryHits++;
                _arena.ClearDirty(node, ClearAfterRenderMask);
            }

            // Always register the cached layer IR on the root frame DisplayList so any backend can build/composite it.
            _displayList.RegisterLayer(layerId, entry.DisplayList);

            if (hasTransform) target.PushTransform(visual.TranslateX, visual.TranslateY);
            var localRect = new LayoutRect(
                box.BorderBox.X - originOffsetX,
                box.BorderBox.Y - originOffsetY,
                box.BorderBox.Width,
                box.BorderBox.Height);
            target.DrawLayer(localRect, layerId, entry.Version, visual.Opacity);
            if (hasTransform) target.PopTransform();
            return;
        }

        RecordNodeContent(node, target, originOffsetX, originOffsetY, includeSelfTransform: true);
    }

    private void RecordNodeContent(NodeId node, DisplayList target, float originOffsetX, float originOffsetY, bool includeSelfTransform)
    {
        ref var box = ref _arena.GetBoxModel(node);
        ref var visual = ref _arena.GetVisualStyle(node);
        var hasTransform = includeSelfTransform && (visual.TranslateX != 0f || visual.TranslateY != 0f);

        if (hasTransform) target.PushTransform(visual.TranslateX, visual.TranslateY);

        var borderBox = new LayoutRect(
            box.BorderBox.X - originOffsetX,
            box.BorderBox.Y - originOffsetY,
            box.BorderBox.Width,
            box.BorderBox.Height);

        if ((visual.BackgroundRgba >> 24) != 0)
        {
            if (visual.BorderRadius > 0f)
                target.DrawRRect(borderBox, visual.BorderRadius, visual.BackgroundRgba);
            else
                target.DrawRect(borderBox, visual.BackgroundRgba);
        }

        if ((visual.BorderColorRgba >> 24) != 0 && box.Border.Top > 0f)
        {
            target.DrawBorderRRect(borderBox, visual.BorderRadius, box.Border.Top, visual.BorderColorRgba);
        }

        if (_arena.GetText(node) is { Length: > 0 } text)
        {
            var content = box.ContentBox;
            var contentBox = new LayoutRect(
                content.X - originOffsetX,
                content.Y - originOffsetY,
                content.Width,
                content.Height);
            target.DrawText(contentBox, text, visual.FontSize, visual.TextColorRgba);
        }

        var child = _arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            RecordSubtree(child, target, originOffsetX, originOffsetY, allowBoundaryCache: true);
            child = _arena.GetTopology(child).NextSibling;
        }

        if (hasTransform) target.PopTransform();
        _arena.ClearDirty(node, ClearAfterRenderMask);
    }

    private static double ElapsedMs(long start, long end)
        => (end - start) * 1000.0 / Stopwatch.Frequency;
}

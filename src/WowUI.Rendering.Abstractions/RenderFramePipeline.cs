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

    private readonly NodeArena _arena;
    private readonly ReactiveScheduler _reactive;
    private readonly FlexLayoutEngine _layout;
    private readonly IRenderBackend _backend;
    private readonly DisplayList _displayList = new();
    private long _frameNumber;
    private long _skippedFrames;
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

        // 4. Incremental Pure C# Flexbox Layout
        var layoutStats = _layout.ComputeLayout(_arena, root, viewportWidth, viewportHeight);
        var tLayout = Stopwatch.GetTimestamp();

        // 5. Paint -> Record platform-agnostic DisplayList IR
        _displayList.Clear();
        _displayList.ClearColorRgba = _clearColorRgba;
        RecordSubtree(root);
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

    private void RecordSubtree(NodeId node)
    {
        if (!_arena.IsAlive(node)) return;
        ref var box = ref _arena.GetBoxModel(node);
        ref var visual = ref _arena.GetVisualStyle(node);
        var hasTransform = visual.TranslateX != 0f || visual.TranslateY != 0f;

        if (hasTransform) _displayList.PushTransform(visual.TranslateX, visual.TranslateY);

        if ((visual.BackgroundRgba >> 24) != 0)
        {
            if (visual.BorderRadius > 0f)
                _displayList.DrawRRect(box.BorderBox, visual.BorderRadius, visual.BackgroundRgba);
            else
                _displayList.DrawRect(box.BorderBox, visual.BackgroundRgba);
        }

        if ((visual.BorderColorRgba >> 24) != 0 && box.Border.Top > 0f)
        {
            _displayList.DrawBorderRRect(box.BorderBox, visual.BorderRadius, box.Border.Top, visual.BorderColorRgba);
        }

        if (_arena.GetText(node) is { Length: > 0 } text)
        {
            _displayList.DrawText(box.ContentBox, text, visual.FontSize, visual.TextColorRgba);
        }

        var child = _arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            RecordSubtree(child);
            child = _arena.GetTopology(child).NextSibling;
        }

        if (hasTransform) _displayList.PopTransform();
        _arena.ClearDirty(node, ClearAfterRenderMask);
    }

    private static double ElapsedMs(long start, long end)
        => (end - start) * 1000.0 / Stopwatch.Frequency;
}

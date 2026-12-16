using System.Diagnostics;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;

namespace WowUI.Rendering.Abstractions;

/// <summary>
/// 6-stage 120fps frame pipeline: Input -> ReactiveFlush -> Style -> Layout -> Paint(DisplayList) -> GPU Submit.
/// </summary>
public sealed class RenderFramePipeline
{
    private readonly NodeArena _arena;
    private readonly ReactiveScheduler _reactive;
    private readonly FlexLayoutEngine _layout;
    private readonly IRenderBackend _backend;
    private readonly DisplayList _displayList = new();
    private long _frameNumber;

    public FrameMetricsRingBuffer MetricsHistory { get; } = new(240);
    public uint ClearColorRgba { get; set; } = 0xFFF5F5F5u;
    public Action<DisplayList>? OverlayPaintHook { get; set; }
    public Action? StyleRecalcHook { get; set; }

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
    }

    public FrameMetrics TickFrame(NodeId root, float viewportWidth, float viewportHeight, float scaleFactor = 1f)
    {
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var t0 = Stopwatch.GetTimestamp();

        // 1. Input stage placeholder (processed by Platform host before TickFrame)
        var tInput = Stopwatch.GetTimestamp();

        // 2. Reactive Flush
        _reactive.FlushFrame();
        var tReactive = Stopwatch.GetTimestamp();

        // 3. Incremental Style Recalc
        StyleRecalcHook?.Invoke();
        var tStyle = Stopwatch.GetTimestamp();

        // 4. Incremental Pure C# Flexbox Layout
        var layoutStats = _layout.ComputeLayout(_arena, root, viewportWidth, viewportHeight);
        var tLayout = Stopwatch.GetTimestamp();

        // 5. Paint -> Record platform-agnostic DisplayList IR
        _displayList.Clear();
        _displayList.ClearColorRgba = ClearColorRgba;
        RecordSubtree(root);
        OverlayPaintHook?.Invoke(_displayList);
        var tPaint = Stopwatch.GetTimestamp();

        // 6. Submit to NImpeller (Native) or WebGPU/WebGL2 (WASM)
        _backend.SubmitFrame(_displayList, viewportWidth, viewportHeight, scaleFactor);
        var tSubmit = Stopwatch.GetTimestamp();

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
            ManagedAllocatedBytesDelta: Math.Max(0, allocAfter - allocBefore));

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
        _arena.ClearDirty(node, DirtyFlags.Paint | DirtyFlags.Compositor);
    }

    private static double ElapsedMs(long start, long end)
        => (end - start) * 1000.0 / Stopwatch.Frequency;
}

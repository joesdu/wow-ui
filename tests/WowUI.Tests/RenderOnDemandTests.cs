using WowUI.AntDesign;
using WowUI.Core;
using WowUI.DevTools;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class RenderOnDemandTests
{
    private sealed class CountingRenderBackend : IRenderBackend
    {
        public int SubmitCount { get; private set; }
        public int LastCommandCount { get; private set; }
        public float LastViewportWidth { get; private set; }
        public float LastViewportHeight { get; private set; }
        public float LastScaleFactor { get; private set; }

        public string BackendName => "CountingTestBackend";
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;

        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
        {
            SubmitCount++;
            LastCommandCount = displayList.CommandCount;
            LastViewportWidth = viewportWidth;
            LastViewportHeight = viewportHeight;
            LastScaleFactor = scaleFactor;
        }

        public GpuCacheStats GetCacheStats()
            => new(BackendName, SubmitCount > 0 ? 1 : 0, 0, 0, 0);

        public void Dispose() { }
    }

    private static (NodeArena Arena, ReactiveScheduler Scheduler, RenderFramePipeline Pipeline, CountingRenderBackend Backend, NodeId Root, NodeId Panel, NodeId Label) CreateScene()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        var backend = new CountingRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var panel = arena.CreateNode(ElementTag.Div, "Panel");
        arena.GetLayoutSpec(panel) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 300f,
            Height = 120f,
            Padding = EdgeInsets.All(12f)
        };
        arena.GetVisualStyle(panel).BackgroundRgba = ColorRgba.FromHex("#1677FF").Packed;
        arena.AppendChild(root, panel);

        var label = arena.CreateNode(ElementTag.Text, "Label");
        arena.SetText(label, "Initial");
        arena.AppendChild(panel, label);

        return (arena, scheduler, pipeline, backend, root, panel, label);
    }

    [Fact]
    public void TickFrame_SkipsRecordingAndSubmit_WhenSceneIsClean()
    {
        var (_, _, pipeline, backend, root, _, _) = CreateScene();
        using var _ = backend;

        var first = pipeline.TickFrame(root, 800f, 600f, 1f);
        Assert.False(first.Skipped);
        Assert.Equal(1, backend.SubmitCount);
        Assert.True(first.DrawCommands >= 2);
        Assert.Equal(1, pipeline.RenderedFrames);
        Assert.Equal(0, pipeline.SkippedFrames);
        Assert.Equal(1, pipeline.MetricsHistory.Count);
        Assert.False(pipeline.NeedsFrame(root, 800f, 600f, 1f));

        for (var i = 0; i < 50; i++)
        {
            var idle = pipeline.TickFrame(root, 800f, 600f, 1f);
            Assert.True(idle.Skipped);
            Assert.Equal(0, idle.DrawCommands);
            Assert.Equal(0, idle.NodesLaidOut);
            Assert.Equal(1, idle.FrameNumber);
        }

        Assert.Equal(1, backend.SubmitCount);
        Assert.Equal(1, pipeline.RenderedFrames);
        Assert.Equal(50, pipeline.SkippedFrames);
        Assert.Equal(1, pipeline.MetricsHistory.Count);
    }

    [Fact]
    public void TickFrame_WakesOnReactiveSignalAndNodeStateChange()
    {
        var (arena, scheduler, pipeline, backend, root, panel, label) = CreateScene();
        using var _ = backend;

        var textSignal = new Signal<string>("Initial", scheduler);
        using var effect = new ReactiveEffect(() => arena.SetText(label, textSignal.Value), scheduler);

        var frame1 = pipeline.TickFrame(root, 800f, 600f);
        Assert.False(frame1.Skipped);
        Assert.Equal(1, backend.SubmitCount);

        Assert.True(pipeline.TickFrame(root, 800f, 600f).Skipped);
        Assert.Equal(1, backend.SubmitCount);

        // Mutating reactive state should report NeedsFrame before flush and render on next tick
        textSignal.Value = "Updated";
        Assert.True(pipeline.NeedsFrame(root, 800f, 600f));

        var frame2 = pipeline.TickFrame(root, 800f, 600f);
        Assert.False(frame2.Skipped);
        Assert.Equal(2, backend.SubmitCount);
        Assert.False(pipeline.NeedsFrame(root, 800f, 600f));

        // Setting identical text leaves scene clean
        Assert.True(pipeline.TickFrame(root, 800f, 600f).Skipped);

        // Hover state change marks node dirty and wakes rendering
        arena.SetStateFlag(panel, ElementStateFlags.Hover, true);
        Assert.True(pipeline.NeedsFrame(root, 800f, 600f));
        var frame3 = pipeline.TickFrame(root, 800f, 600f);
        Assert.False(frame3.Skipped);
        Assert.Equal(3, backend.SubmitCount);

        // Clean again on next tick
        Assert.True(pipeline.TickFrame(root, 800f, 600f).Skipped);
        Assert.Equal(3, backend.SubmitCount);
    }

    [Fact]
    public void TickFrame_WakesOnViewportResizeAndScaleChange()
    {
        var (arena, _, pipeline, backend, root, _, _) = CreateScene();
        using var _ = backend;

        Assert.False(pipeline.TickFrame(root, 800f, 600f, 1f).Skipped);
        Assert.Equal(800f, arena.GetBoxModel(root).BorderBox.Width);
        Assert.True(pipeline.TickFrame(root, 800f, 600f, 1f).Skipped);

        // Resize viewport without manually calling MarkDirty
        Assert.True(pipeline.NeedsFrame(root, 1024f, 768f, 1f));
        var resized = pipeline.TickFrame(root, 1024f, 768f, 1f);
        Assert.False(resized.Skipped);
        Assert.Equal(2, backend.SubmitCount);
        Assert.Equal(1024f, arena.GetBoxModel(root).BorderBox.Width);
        Assert.Equal(768f, arena.GetBoxModel(root).BorderBox.Height);

        Assert.True(pipeline.TickFrame(root, 1024f, 768f, 1f).Skipped);

        // Scale factor change (e.g. WM_DPICHANGED)
        Assert.True(pipeline.NeedsFrame(root, 1024f, 768f, 1.5f));
        var rescaled = pipeline.TickFrame(root, 1024f, 768f, 1.5f);
        Assert.False(rescaled.Skipped);
        Assert.Equal(3, backend.SubmitCount);
        Assert.Equal(1.5f, backend.LastScaleFactor);

        Assert.True(pipeline.TickFrame(root, 1024f, 768f, 1.5f).Skipped);
    }

    [Fact]
    public void TickFrame_WakesOnDevToolsOverlayChange_AndSkipsRedundantAssignments()
    {
        var (arena, scheduler, pipeline, backend, root, panel, _) = CreateScene();
        using var _ = backend;
        var config = new ConfigProvider();
        var devTools = new DevToolsAgent(arena, pipeline, backend, scheduler, config.StyleCache, () => config.Theme.Value);
        devTools.AttachOverlay(root);

        Assert.False(pipeline.TickFrame(root, 800f, 600f).Skipped);
        Assert.Equal(1, backend.SubmitCount);
        Assert.True(pipeline.TickFrame(root, 800f, 600f).Skipped);

        // Changing overlay options triggers a single repaint
        devTools.Overlay.ShowLayoutBounds = true;
        Assert.True(pipeline.NeedsFrame(root, 800f, 600f));
        Assert.False(pipeline.TickFrame(root, 800f, 600f).Skipped);
        Assert.Equal(2, backend.SubmitCount);

        // Assigning the same value again must not re-dirty the pipeline
        devTools.Overlay.ShowLayoutBounds = true;
        Assert.False(pipeline.NeedsFrame(root, 800f, 600f));
        Assert.True(pipeline.TickFrame(root, 800f, 600f).Skipped);
        Assert.Equal(2, backend.SubmitCount);

        // Picking a node wakes once and emits box-model highlight commands
        devTools.Overlay.SelectedNode = panel;
        var highlighted = pipeline.TickFrame(root, 800f, 600f);
        Assert.False(highlighted.Skipped);
        Assert.Equal(3, backend.SubmitCount);
        Assert.True(highlighted.DrawCommands >= 4);

        Assert.True(pipeline.TickFrame(root, 800f, 600f).Skipped);
    }

    [Fact]
    public void TickFrame_RendersWhileAnimationsActive_AndStopsWhenFinished()
    {
        var (_, _, pipeline, backend, root, _, _) = CreateScene();
        using var _ = backend;

        Assert.False(pipeline.TickFrame(root, 800f, 600f).Skipped);
        Assert.True(pipeline.TickFrame(root, 800f, 600f).Skipped);

        pipeline.HasActiveAnimations = true;
        for (var i = 0; i < 5; i++)
        {
            Assert.True(pipeline.NeedsFrame(root, 800f, 600f));
            Assert.False(pipeline.TickFrame(root, 800f, 600f).Skipped);
        }
        Assert.Equal(6, backend.SubmitCount);

        pipeline.HasActiveAnimations = false;
        for (var i = 0; i < 5; i++)
        {
            Assert.False(pipeline.NeedsFrame(root, 800f, 600f));
            Assert.True(pipeline.TickFrame(root, 800f, 600f).Skipped);
        }
        Assert.Equal(6, backend.SubmitCount);
    }

    [Fact]
    public void TickFrame_SkipsZeroSizedViewport_PreservesDirty_AndRendersOnRestore()
    {
        var (arena, _, pipeline, backend, root, _, label) = CreateScene();
        using var _ = backend;

        Assert.False(pipeline.TickFrame(root, 800f, 600f).Skipped);
        Assert.Equal(1, backend.SubmitCount);

        // Simulate window minimized while content updates
        arena.SetText(label, "WhileMinimized");
        Assert.False(pipeline.NeedsFrame(root, 0f, 0f));
        var minimized = pipeline.TickFrame(root, 0f, 0f);
        Assert.True(minimized.Skipped);
        Assert.Equal(1, backend.SubmitCount);

        // Restore window: pending update renders immediately
        Assert.True(pipeline.NeedsFrame(root, 800f, 600f));
        var restored = pipeline.TickFrame(root, 800f, 600f);
        Assert.False(restored.Skipped);
        Assert.Equal(2, backend.SubmitCount);
    }

    [Fact]
    public void TickFrame_WakesOnRequestFrame_ClearColorChange_AndNodeDestruction()
    {
        var (arena, _, pipeline, backend, root, panel, _) = CreateScene();
        using var _ = backend;

        Assert.False(pipeline.TickFrame(root, 800f, 600f).Skipped);
        Assert.True(pipeline.TickFrame(root, 800f, 600f).Skipped);

        pipeline.RequestFrame();
        Assert.False(pipeline.TickFrame(root, 800f, 600f).Skipped);
        Assert.Equal(2, backend.SubmitCount);
        Assert.True(pipeline.TickFrame(root, 800f, 600f).Skipped);

        pipeline.ClearColorRgba = 0xFF141414u;
        Assert.False(pipeline.TickFrame(root, 800f, 600f).Skipped);
        Assert.Equal(3, backend.SubmitCount);
        pipeline.ClearColorRgba = 0xFF141414u;
        Assert.True(pipeline.TickFrame(root, 800f, 600f).Skipped);

        arena.DestroySubtree(panel);
        Assert.True(pipeline.NeedsFrame(root, 800f, 600f));
        Assert.False(pipeline.TickFrame(root, 800f, 600f).Skipped);
        Assert.Equal(4, backend.SubmitCount);
    }

    [Fact]
    public void TickFrame_SkipsWithZeroManagedAllocations_WhenIdle()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        Assert.False(pipeline.TickFrame(root, 800f, 600f).Skipped);

        // Warm up JIT for skipped path
        Assert.True(pipeline.TickFrame(root, 800f, 600f).Skipped);

        var idle = pipeline.TickFrame(root, 800f, 600f);
        Assert.True(idle.Skipped);
        Assert.Equal(0, idle.ManagedAllocatedBytesDelta);
        Assert.Equal(1, backend.SubmittedFrames);
    }
}

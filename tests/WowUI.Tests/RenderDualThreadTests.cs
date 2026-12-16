using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using Xunit;

namespace WowUI.Tests;

public sealed class RenderDualThreadTests
{
    [Fact]
    public void DisplayList_CopyFrom_IsolatesCommandsRetiredLayersAndRepaintBoundaryLayers()
    {
        var layerSrc = new DisplayList();
        layerSrc.DrawRect(new LayoutRect(1, 2, 30, 40), 0xFF112233u);

        var frameSrc = new DisplayList { ClearColorRgba = 0xFF141414u };
        frameSrc.RegisterLayer(42u, layerSrc);
        frameSrc.RetireLayer(7u);
        frameSrc.DrawLayer(new LayoutRect(10, 20, 30, 40), layerId: 42u, layerVersion: 3u, opacity: 0.8f);
        frameSrc.DrawText(new LayoutRect(0, 0, 120, 24), "Frame 1", 16f, 0xFFFFFFFFu);

        var snapshot = new DisplayList();
        snapshot.CopyFrom(frameSrc);

        // Mutating & clearing source frame + source layer must NOT affect snapshot
        frameSrc.Clear();
        frameSrc.ClearColorRgba = 0xFFFFFFFFu;
        frameSrc.DrawRect(new LayoutRect(9, 9, 9, 9), 0xFF000000u);
        layerSrc.Clear();
        layerSrc.DrawRect(new LayoutRect(99, 99, 1, 1), 0xFFABCDEFu);

        Assert.Equal(0xFF141414u, snapshot.ClearColorRgba);
        Assert.Equal(2, snapshot.CommandCount);
        Assert.Equal(DisplayListCommandKind.DrawLayer, snapshot.Commands[0].Kind);
        Assert.Equal("Frame 1", snapshot.Commands[1].Text);
        Assert.Single(snapshot.RetiredLayerIds);
        Assert.Equal(7u, snapshot.RetiredLayerIds[0]);
        Assert.True(snapshot.TryGetLayer(42u, out var snapLayer));
        Assert.NotNull(snapLayer);
        Assert.Single(snapLayer!.Commands);
        Assert.Equal(0xFF112233u, snapLayer.Commands[0].ColorRgba);

        // Reusing snapshot buffer via CopyFrom recycles cleanly without affecting borrowed source layers
        var borrowedLayer = new DisplayList();
        borrowedLayer.DrawRect(new LayoutRect(5, 5, 10, 10), 0xFF52C41Au);
        var frame2 = new DisplayList();
        frame2.RegisterLayer(99u, borrowedLayer);
        frame2.DrawLayer(new LayoutRect(0, 0, 10, 10), 99u, 1u);
        snapshot.CopyFrom(frame2);
        frame2.Clear(); // Must NOT wipe borrowedLayer
        Assert.Single(borrowedLayer.Commands);
        Assert.True(snapshot.TryGetLayer(99u, out var snapLayer2));
        Assert.Single(snapLayer2!.Commands);
    }

    [Fact]
    public async Task DualThreadPipelined_ExecutesOnDedicatedRasterThread_EnforcesSingleSlotBackpressure_AndIsolatesSnapshots()
    {
        var uiThreadId = Environment.CurrentManagedThreadId;
        using var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Vulkan, RenderExecutionMode.DualThreadPipelined);

        Assert.Equal(RenderExecutionMode.DualThreadPipelined, backend.ExecutionMode);
        Assert.True(backend.IsDualThreadActive);
        Assert.NotEqual(0, backend.RasterThreadId);
        Assert.NotEqual(uiThreadId, backend.RasterThreadId);

        using var frame1Entered = new ManualResetEventSlim(false);
        using var releaseFrame1 = new ManualResetEventSlim(false);
        var observedTexts = new List<string>();
        var observedThreads = new List<int>();
        var listLock = new object();

        backend.RasterFrameExecuting += dl =>
        {
            var text = dl.Commands.Count > 0 ? dl.Commands[0].Text ?? string.Empty : string.Empty;
            lock (listLock)
            {
                observedTexts.Add(text);
                observedThreads.Add(Environment.CurrentManagedThreadId);
            }

            if (text == "Frame-1")
            {
                frame1Entered.Set();
                Assert.True(releaseFrame1.Wait(TimeSpan.FromSeconds(5)));
            }
        };

        var sharedUiList = new DisplayList();

        // Submit Frame 1 -> picked up by Raster thread and parked on gate
        sharedUiList.Clear();
        sharedUiList.DrawText(new LayoutRect(0, 0, 100, 20), "Frame-1", 14f, 0xFFFFFFFFu);
        backend.SubmitFrame(sharedUiList, 400f, 300f, 1f);
        Assert.True(frame1Entered.Wait(TimeSpan.FromSeconds(5)));

        // Submit Frame 2 while Frame 1 is STILL in-flight on Raster -> fits in single pending slot without blocking UI!
        sharedUiList.Clear();
        sharedUiList.DrawText(new LayoutRect(0, 0, 100, 20), "Frame-2", 14f, 0xFFFFFFFFu);
        backend.SubmitFrame(sharedUiList, 400f, 300f, 1f);

        // Mutate sharedUiList immediately after Frame 2 enqueue to verify snapshot isolation
        sharedUiList.Clear();
        sharedUiList.DrawText(new LayoutRect(0, 0, 100, 20), "Frame-3", 14f, 0xFFFFFFFFu);

        // Submit Frame 3 from a helper task while Frame 1 is in-flight & Frame 2 occupies the 1-slot buffer -> must wait (backpressure)
        using var frame3Done = new ManualResetEventSlim(false);
        var frame3Task = Task.Run(() =>
        {
            backend.SubmitFrame(sharedUiList, 400f, 300f, 1f);
            frame3Done.Set();
        });

        // Deterministically wait until Frame 3 enters bounded 1-slot backpressure (no real-time sleep)
        Assert.True(SpinWait.SpinUntil(() => backend.BackpressureWaitCount >= 1, TimeSpan.FromSeconds(5)));
        Assert.False(frame3Done.IsSet);

        // Release Frame 1 -> Frame 2 dequeues -> Frame 3 unblocks -> all 3 complete in exact order
        releaseFrame1.Set();
        await frame3Task.WaitAsync(TimeSpan.FromSeconds(5));
        backend.Flush();

        Assert.Equal(3, backend.SubmittedFrames);
        Assert.Equal(3, backend.CompletedFrames);
        Assert.Equal(1, backend.MaxObservedQueueDepth);
        Assert.True(backend.BackpressureWaitCount >= 1);
        Assert.Equal(backend.RasterThreadId, backend.LastRasterThreadId);

        lock (listLock)
        {
            Assert.Equal(["Frame-1", "Frame-2", "Frame-3"], observedTexts);
            Assert.All(observedThreads, tid => Assert.Equal(backend.RasterThreadId, tid));
        }
    }

    [Fact]
    public void ExecutionMode_SupportsRuntimeSwitchingBetweenSingleThreadedAndDualThreadPipelined()
    {
        var uiThreadId = Environment.CurrentManagedThreadId;
        using var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Vulkan, RenderExecutionMode.SingleThreaded);

        Assert.Equal(RenderExecutionMode.SingleThreaded, backend.ExecutionMode);
        Assert.False(backend.IsDualThreadActive);
        Assert.Equal(0, backend.RasterThreadId);

        var dl = new DisplayList();
        dl.DrawRect(new LayoutRect(0, 0, 120, 40), 0xFF1677FFu);

        // 1. SingleThreaded executes directly on UI thread
        backend.SubmitFrame(dl, 640f, 360f, 1f);
        Assert.Equal(uiThreadId, backend.LastSubmitThreadId);
        Assert.Equal(uiThreadId, backend.LastRasterThreadId);
        Assert.Equal(1, backend.CompletedFrames);

        // 2. Switch to DualThreadPipelined -> executes on dedicated Raster thread
        backend.SetExecutionMode(RenderExecutionMode.DualThreadPipelined);
        Assert.Equal(RenderExecutionMode.DualThreadPipelined, backend.ExecutionMode);
        Assert.True(backend.IsDualThreadActive);
        Assert.Equal(1, backend.ModeSwitchCount);
        var rasterTid = backend.RasterThreadId;
        Assert.NotEqual(0, rasterTid);
        Assert.NotEqual(uiThreadId, rasterTid);

        for (var i = 0; i < 10; i++)
        {
            backend.SubmitFrame(dl, 640f, 360f, 1f);
        }
        backend.Flush();
        Assert.Equal(11, backend.SubmittedFrames);
        Assert.Equal(11, backend.CompletedFrames);
        Assert.Equal(rasterTid, backend.LastRasterThreadId);

        // 3. Switch back to SingleThreaded -> Raster thread drains and exits cleanly
        backend.SetExecutionMode(RenderExecutionMode.SingleThreaded);
        Assert.Equal(RenderExecutionMode.SingleThreaded, backend.ExecutionMode);
        Assert.False(backend.IsDualThreadActive);
        Assert.Equal(0, backend.RasterThreadId);
        Assert.Equal(2, backend.ModeSwitchCount);

        backend.SubmitFrame(dl, 640f, 360f, 1f);
        Assert.Equal(uiThreadId, backend.LastRasterThreadId);
        Assert.Equal(12, backend.CompletedFrames);
    }

    [Fact]
    public void DualThreadPipelined_SurfaceChangeAndShutdownBarriersDrainCleanlyWithZeroRaces()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Vulkan, RenderExecutionMode.DualThreadPipelined);
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var card = arena.CreateNode(ElementTag.Div, "Card");
        arena.SetBoundaries(card, NodeBoundaryFlags.RepaintBoundary);
        arena.GetVisualStyle(card).BackgroundRgba = 0xFF1677FFu;
        arena.AppendChild(root, card);

        var label = arena.CreateNode(ElementTag.Text, "Label");
        arena.SetText(label, "Dual-thread barrier test");
        arena.AppendChild(card, label);

        // Submit multiple frames interleaved with resize, minimize, restore, and DPI barriers
        backend.OnSurfaceChanged(800, 500, 1f);
        Assert.False(pipeline.TickFrame(root, 800f, 500f, 1f).Skipped);
        Assert.False(backend.SwapchainNeedsRecreate);

        for (var i = 1; i <= 5; i++)
        {
            arena.SetText(label, $"Frame {i}");
            Assert.False(pipeline.TickFrame(root, 800f, 500f, 1f).Skipped);
        }

        // Resize barrier while frames may still be draining
        backend.OnSurfaceChanged(1200, 700, 1.25f);
        Assert.True(backend.SwapchainNeedsRecreate);
        Assert.False(pipeline.TickFrame(root, 960f, 560f, 1.25f).Skipped);
        Assert.False(backend.SwapchainNeedsRecreate);

        // Minimize barrier -> skipped frame
        backend.OnSurfaceChanged(0, 0, 1.25f);
        Assert.True(backend.IsSurfaceMinimized);
        Assert.True(pipeline.TickFrame(root, 0f, 0f, 1.25f).Skipped);

        // Restore barrier -> resumes cleanly
        backend.OnSurfaceChanged(960, 540, 1f);
        Assert.False(backend.IsSurfaceMinimized);
        Assert.False(pipeline.TickFrame(root, 960f, 540f, 1f).Skipped);

        pipeline.Flush();
        Assert.Equal(backend.SubmittedFrames, backend.CompletedFrames);
        Assert.Equal(backend.RasterThreadId, backend.LastRasterThreadId);

        // Dispose barrier shuts down Raster thread cleanly and ignores late surface notifications
        backend.Dispose();
        Assert.True(backend.IsDisposed);
        Assert.False(backend.IsDualThreadActive);
        backend.OnSurfaceChanged(640, 480, 1f);
    }

    [Fact]
    public void RichTextSnapshotIsolation_MutatingCallerSpanAndFallbackListsAfterSubmit_DoesNotCorruptRasterSnapshot()
    {
        using var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Vulkan, RenderExecutionMode.DualThreadPipelined);
        using var frame1Entered = new ManualResetEventSlim(false);
        using var releaseFrame1 = new ManualResetEventSlim(false);

        string? observedSpan0Text = null;
        int observedSpanCount = 0;
        string? observedFallback0 = null;
        int observedFallbackCount = 0;

        backend.RasterFrameExecuting += dl =>
        {
            if (dl.Commands.Count > 0 && dl.Commands[0].Text == "Gate")
            {
                frame1Entered.Set();
                Assert.True(releaseFrame1.Wait(TimeSpan.FromSeconds(5)));
                return;
            }

            if (dl.Commands.Count > 0 && dl.Commands[0].TextStyle is { } st)
            {
                observedSpanCount = st.Spans?.Count ?? 0;
                observedSpan0Text = st.Spans is { Count: > 0 } ? st.Spans[0].Text : null;
                observedFallbackCount = st.FontFallbackChain?.Count ?? 0;
                observedFallback0 = st.FontFallbackChain is { Count: > 0 } ? st.FontFallbackChain[0] : null;
            }
        };

        // Hold Raster thread on Frame 1 so Frame 2 sits in the pending slot while caller mutates its lists
        var gateList = new DisplayList();
        gateList.DrawText(new LayoutRect(0, 0, 100, 20), "Gate", 14f, 0xFFFFFFFFu);
        backend.SubmitFrame(gateList, 400f, 300f, 1f);
        Assert.True(frame1Entered.Wait(TimeSpan.FromSeconds(5)));

        var mutableSpans = new List<TextSpanRun>
        {
            new("ImmutableFirst", ColorRgba: 0xFF4096FFu, FontSize: 18f, FontWeight: 700),
            new("中文第二段", ColorRgba: 0xFFFFFFFFu, FontSize: 16f)
        };
        var mutableFallbacks = new List<string> { "BrandSans", "WowUICjk" };
        var richStyle = new TextParagraphStyle
        {
            FontFallbackChain = mutableFallbacks,
            Spans = mutableSpans
        };

        var richList = new DisplayList();
        richList.DrawText(new LayoutRect(0, 0, 300, 40), "ImmutableFirst中文第二段", 16f, 0xFFFFFFFFu, richStyle);
        backend.SubmitFrame(richList, 400f, 300f, 1f);

        // Immediately corrupt and clear the caller's mutable lists before Frame 2 even starts rasterizing
        mutableSpans[0] = new TextSpanRun("CORRUPTED", ColorRgba: 0xFFFF0000u, FontSize: 99f);
        mutableSpans.Clear();
        mutableFallbacks[0] = "CORRUPTED_FONT";
        mutableFallbacks.Clear();

        releaseFrame1.Set();
        backend.Flush();

        Assert.Equal(2, observedSpanCount);
        Assert.Equal("ImmutableFirst", observedSpan0Text);
        Assert.Equal(2, observedFallbackCount);
        Assert.Equal("BrandSans", observedFallback0);
    }

    [Fact]
    public void GetCacheStats_DoesNotConsumeRasterFault_AndReEntrantLifecycleCallsOnRasterThreadAreRejected()
    {
        using var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Vulkan, RenderExecutionMode.DualThreadPipelined);

        var reentrantRejected = false;
        backend.RasterFrameExecuting += dl =>
        {
            if (dl.Commands.Count > 0 && dl.Commands[0].Text == "CheckReentrant")
            {
                try
                {
                    backend.SetExecutionMode(RenderExecutionMode.SingleThreaded);
                }
                catch (InvalidOperationException)
                {
                    reentrantRejected = true;
                }
                return;
            }

            if (dl.Commands.Count > 0 && dl.Commands[0].Text == "TriggerFault")
            {
                throw new InvalidOperationException("Simulated raster failure");
            }
        };

        var checkList = new DisplayList();
        checkList.DrawText(new LayoutRect(0, 0, 100, 20), "CheckReentrant", 14f, 0xFFFFFFFFu);
        backend.SubmitFrame(checkList, 400f, 300f, 1f);
        backend.Flush();
        Assert.True(reentrantRejected);

        // Trigger a fault on Raster thread
        var faultList = new DisplayList();
        faultList.DrawText(new LayoutRect(0, 0, 100, 20), "TriggerFault", 14f, 0xFFFFFFFFu);
        backend.SubmitFrame(faultList, 400f, 300f, 1f);

        // Wait until Raster finishes the faulted frame via GetCacheStats (simulating HTTP DevTools polling)
        var stats1 = backend.GetCacheStats();
        var stats2 = backend.GetCacheStats();
        Assert.True(stats1.CachedDisplayLists >= 1);
        Assert.Equal(stats1.CachedDisplayLists, stats2.CachedDisplayLists);

        // Fault MUST still be preserved and surfaced on the next UI Flush()
        var ex = Assert.Throws<InvalidOperationException>(() => backend.Flush());
        Assert.Equal("Simulated raster failure", ex.Message);

        // Subsequent Flush succeeds cleanly after the fault was observed
        backend.Flush();
    }
}

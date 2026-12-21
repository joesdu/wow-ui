using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class RenderSwapchainResilienceTests
{
    [Fact]
    public void OnSurfaceChanged_TracksResize_Minimize_Restore_AndDpiInHeadlessMode()
    {
        using var backend = new ImpellerRenderBackend();
        var dl = new DisplayList();
        dl.DrawRect(new LayoutRect(0, 0, 100, 50), ColorRgba.FromHex("#1677FF").Packed);

        // Initial surface setup
        backend.OnSurfaceChanged(960, 540, 1f);
        Assert.False(backend.IsSurfaceMinimized);
        Assert.Equal(960, backend.SurfacePhysicalWidth);
        Assert.Equal(540, backend.SurfacePhysicalHeight);
        Assert.Equal(1f, backend.SurfaceScaleFactor);
        Assert.True(backend.SwapchainNeedsRecreate);

        backend.SubmitFrame(dl, 960f, 540f, 1f);
        Assert.Equal(1, backend.SubmittedFrames);
        Assert.False(backend.SwapchainNeedsRecreate);

        // Identical surface dimensions should not mark swapchain dirty
        backend.OnSurfaceChanged(960, 540, 1f);
        Assert.False(backend.SwapchainNeedsRecreate);

        // Resize larger marks swapchain for recreation
        backend.OnSurfaceChanged(1280, 720, 1f);
        Assert.True(backend.SwapchainNeedsRecreate);
        Assert.Equal(1280, backend.SurfacePhysicalWidth);
        Assert.Equal(720, backend.SurfacePhysicalHeight);

        // Rapid consecutive resize before submit stays coalesced
        backend.OnSurfaceChanged(640, 400, 1f);
        Assert.True(backend.SwapchainNeedsRecreate);
        backend.SubmitFrame(dl, 640f, 400f, 1f);
        Assert.Equal(2, backend.SubmittedFrames);
        Assert.False(backend.SwapchainNeedsRecreate);

        // Minimize (0x0) marks minimized and causes SubmitFrame to skip without incrementing submitted count
        backend.OnSurfaceChanged(0, 0, 1f);
        Assert.True(backend.IsSurfaceMinimized);
        Assert.Equal(0, backend.SurfacePhysicalWidth);
        Assert.Equal(0, backend.SurfacePhysicalHeight);
        Assert.True(backend.SwapchainNeedsRecreate);

        backend.SubmitFrame(dl, 640f, 400f, 1f);
        backend.SubmitFrame(dl, 0f, 0f, 1f);
        Assert.Equal(2, backend.SubmittedFrames);

        // Restore clears minimized state and recreates on next submit
        backend.OnSurfaceChanged(960, 540, 1f);
        Assert.False(backend.IsSurfaceMinimized);
        Assert.True(backend.SwapchainNeedsRecreate);

        backend.SubmitFrame(dl, 960f, 540f, 1f);
        Assert.Equal(3, backend.SubmittedFrames);
        Assert.False(backend.SwapchainNeedsRecreate);

        // DPI change updates scale factor and marks swapchain for recreation
        backend.OnSurfaceChanged(1440, 810, 1.5f);
        Assert.Equal(1.5f, backend.SurfaceScaleFactor);
        Assert.True(backend.SwapchainNeedsRecreate);

        backend.SubmitFrame(dl, 960f, 540f, 1.5f);
        Assert.Equal(4, backend.SubmittedFrames);
        Assert.False(backend.SwapchainNeedsRecreate);
    }

    [Fact]
    public void OnSurfaceChanged_AfterDispose_IsSafeNoOp()
    {
        var backend = new ImpellerRenderBackend();
        backend.Dispose();
        Assert.True(backend.IsDisposed);

        // Late Win32 WM_SIZE during window teardown must not throw
        backend.OnSurfaceChanged(800, 600, 1f);
        backend.OnSurfaceChanged(0, 0, 1f);
    }

    [Fact]
    public void PipelineWithImpellerBackend_SurvivesResize_Minimize_Restore_AndDpiCycle()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var child = arena.CreateNode(ElementTag.Div, "Content");
        arena.GetLayoutSpec(child) = new NodeLayoutSpec { FlexGrow = 1f };
        arena.GetVisualStyle(child).BackgroundRgba = ColorRgba.FromHex("#1677FF").Packed;
        arena.AppendChild(root, child);

        // 1. Initial frame at 960x540 @ 1.0x
        backend.OnSurfaceChanged(960, 540, 1f);
        var f1 = pipeline.TickFrame(root, 960f, 540f, 1f);
        Assert.False(f1.Skipped);
        Assert.Equal(1, backend.SubmittedFrames);
        Assert.Equal(960f, arena.GetBoxModel(child).BorderBox.Width);

        // 2. Resize up to 1200x700 @ 1.0x
        backend.OnSurfaceChanged(1200, 700, 1f);
        var f2 = pipeline.TickFrame(root, 1200f, 700f, 1f);
        Assert.False(f2.Skipped);
        Assert.Equal(2, backend.SubmittedFrames);
        Assert.Equal(1200f, arena.GetBoxModel(child).BorderBox.Width);

        // 3. Minimize to 0x0 and mutate visual state while minimized
        backend.OnSurfaceChanged(0, 0, 1f);
        arena.GetVisualStyle(child).BackgroundRgba = ColorRgba.FromHex("#722ED1").Packed;
        arena.MarkDirty(child, DirtyFlags.Paint);
        var fMin = pipeline.TickFrame(root, 0f, 0f, 1f);
        Assert.True(fMin.Skipped);
        Assert.Equal(2, backend.SubmittedFrames);

        // 4. Restore to 1200x700 @ 1.0x -> pending dirty update renders immediately
        backend.OnSurfaceChanged(1200, 700, 1f);
        var fRestore = pipeline.TickFrame(root, 1200f, 700f, 1f);
        Assert.False(fRestore.Skipped);
        Assert.Equal(3, backend.SubmittedFrames);

        // 5. DPI change to 1.5x (same logical 1200x700, physical 1800x1050)
        backend.OnSurfaceChanged(1800, 1050, 1.5f);
        var fDpi = pipeline.TickFrame(root, 1200f, 700f, 1.5f);
        Assert.False(fDpi.Skipped);
        Assert.Equal(4, backend.SubmittedFrames);
        Assert.Equal(1.5f, backend.SurfaceScaleFactor);

        // 6. Idle again after DPI settle
        Assert.True(pipeline.TickFrame(root, 1200f, 700f, 1.5f).Skipped);
        Assert.Equal(4, backend.SubmittedFrames);
    }

    [Fact]
    public void MinimizeAutoTrim_ClearsAndRestoresCachesCleanly_AndRespectsOptOut()
    {
        var dl = new DisplayList();
        var layer1 = new DisplayList();
        layer1.DrawText(new LayoutRect(0, 0, 160, 24), "Layer Text 1", 14f, 0xFF1F1F1Fu);
        var layer2 = new DisplayList();
        layer2.DrawText(new LayoutRect(0, 0, 160, 24), "Layer Text 2", 14f, 0xFF1F1F1Fu);
        dl.RegisterLayer(1u, layer1);
        dl.RegisterLayer(2u, layer2);
        dl.DrawLayer(new LayoutRect(10, 10, 160, 24), 1u, 1u, 1f);
        dl.DrawLayer(new LayoutRect(180, 10, 160, 24), 2u, 1u, 1f);
        dl.DrawText(new LayoutRect(10, 40, 200, 24), "Top Text", 14f, 0xFF1F1F1Fu);

        // Default: TrimCachesOnMinimize == true clears cached paragraphs/layers on minimize and rebuilds seamlessly on restore
        using (var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Vulkan, RenderExecutionMode.SingleThreaded))
        {
            Assert.True(backend.TrimCachesOnMinimize);
            backend.OnSurfaceChanged(800, 600, 1f);
            backend.SubmitFrame(dl, 800f, 600f, 1f);
            Assert.True(backend.GetCacheStats().CachedParagraphs >= 1);
            Assert.Equal(2, backend.GetCacheStats().CachedDisplayLists);

            backend.OnSurfaceChanged(0, 0, 1f);
            Assert.True(backend.IsSurfaceMinimized);
            Assert.Equal(0, backend.GetCacheStats().CachedParagraphs);
            // Only the root frame display list sentinel (1) remains once all cached layers are cleared
            Assert.Equal(1, backend.GetCacheStats().CachedDisplayLists);

            backend.OnSurfaceChanged(800, 600, 1f);
            backend.SubmitFrame(dl, 800f, 600f, 1f);
            Assert.True(backend.GetCacheStats().CachedParagraphs >= 1);
            Assert.Equal(2, backend.GetCacheStats().CachedDisplayLists);

            // Explicit TrimMemory with clearTextures clears GPU texture cache cleanly
            var img = new DecodedImage(8, 8, new byte[8 * 8 * 4]);
            var imgDl = new DisplayList();
            imgDl.DrawImage(new LayoutRect(0, 0, 8, 8), ImageKey.FromUri("trim://tex"), img);
            backend.SubmitFrame(imgDl, 800f, 600f, 1f);
            Assert.Equal(1, backend.GetCacheStats().CachedTextures);

            backend.TrimMemory(clearDisplayListCaches: true, clearTextures: true);
            Assert.Equal(0, backend.GetCacheStats().CachedTextures);
            Assert.Equal(0, backend.GetCacheStats().CachedParagraphs);
        }

        // Opt-out: TrimCachesOnMinimize == false preserves cached paragraphs across minimize
        using (var optOut = new ImpellerRenderBackend(ImpellerGraphicsApi.Vulkan, RenderExecutionMode.SingleThreaded) { TrimCachesOnMinimize = false })
        {
            optOut.OnSurfaceChanged(800, 600, 1f);
            optOut.SubmitFrame(dl, 800f, 600f, 1f);
            var before = optOut.GetCacheStats().CachedParagraphs;
            Assert.True(before >= 1);

            optOut.OnSurfaceChanged(0, 0, 1f);
            Assert.Equal(before, optOut.GetCacheStats().CachedParagraphs);
        }

        // DesktopSession.TrimMemory & TrimMemoryOnMinimize option round-trip
        var builder = WowUI.Desktop.WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.TrimMemoryOnMinimize = true;
        using var app = builder.Build();
        Assert.Equal(0, app.Run(session =>
        {
            session.TrimMemory(clearGpuTextures: true, trimOsWorkingSet: false);
            return 0;
        }));
    }
}

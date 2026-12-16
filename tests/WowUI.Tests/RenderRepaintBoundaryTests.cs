using WowUI.AntDesign;
using WowUI.Core;
using WowUI.DevTools;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Rendering.Web;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class RenderRepaintBoundaryTests
{
    [Fact]
    public void StaticRepaintBoundary_IsRecordedOnlyOnce_WhileSiblingUpdatesRepeatedly()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var config = new ConfigProvider();
        var devTools = new DevToolsAgent(arena, pipeline, backend, scheduler, config.StyleCache, () => config.Theme.Value);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        arena.GetLayoutSpec(root) = new NodeLayoutSpec { Gap = 8f, Padding = EdgeInsets.All(12f) };

        var staticCard = arena.CreateNode(ElementTag.Div, "StaticCard");
        arena.SetBoundaries(staticCard, NodeBoundaryFlags.RepaintBoundary);
        arena.GetLayoutSpec(staticCard) = new NodeLayoutSpec { HasExplicitHeight = true, Height = 80f };
        arena.GetVisualStyle(staticCard).BackgroundRgba = ColorRgba.FromHex("#1F1F1F").Packed;
        arena.AppendChild(root, staticCard);

        var staticText = arena.CreateNode(ElementTag.Text, "StaticLabel");
        arena.SetText(staticText, "Immutable Header");
        arena.AppendChild(staticCard, staticText);

        var dynamicCard = arena.CreateNode(ElementTag.Div, "DynamicCard");
        arena.SetBoundaries(dynamicCard, NodeBoundaryFlags.RepaintBoundary);
        arena.GetLayoutSpec(dynamicCard) = new NodeLayoutSpec { HasExplicitHeight = true, Height = 80f };
        arena.GetVisualStyle(dynamicCard).BackgroundRgba = ColorRgba.FromHex("#1677FF").Packed;
        arena.AppendChild(root, dynamicCard);

        var dynamicText = arena.CreateNode(ElementTag.Text, "DynamicLabel");
        arena.SetText(dynamicText, "Frame 0");
        arena.AppendChild(dynamicCard, dynamicText);

        // Frame 1: both boundaries miss (initial record)
        Assert.False(pipeline.TickFrame(root, 640f, 400f).Skipped);
        Assert.Equal(1, pipeline.GetBoundaryRecordCount(staticCard));
        Assert.Equal(1, pipeline.GetBoundaryRecordCount(dynamicCard));
        Assert.Equal(0, pipeline.RepaintBoundaryCacheHits);
        Assert.Equal(2, pipeline.RepaintBoundaryCacheMisses);

        // Frames 2..21: mutate ONLY dynamicCard -> staticCard must NEVER re-record
        for (var i = 1; i <= 20; i++)
        {
            arena.SetText(dynamicText, $"Frame {i}");
            var metrics = pipeline.TickFrame(root, 640f, 400f);
            Assert.False(metrics.Skipped);
        }

        Assert.Equal(1, pipeline.GetBoundaryRecordCount(staticCard));
        Assert.Equal(21, pipeline.GetBoundaryRecordCount(dynamicCard));
        Assert.Equal(2, pipeline.RepaintBoundaryCount);
        Assert.Equal(20, pipeline.RepaintBoundaryCacheHits);
        Assert.Equal(22, pipeline.RepaintBoundaryCacheMisses);
        Assert.Equal(20.0 / 42.0, pipeline.RepaintBoundaryHitRate, precision: 6);

        // Backend cache stats track cached layers and hit/miss counters
        var gpuStats = backend.GetCacheStats();
        Assert.Equal(2, gpuStats.CachedDisplayLists);
        Assert.Equal(20, gpuStats.DisplayListCacheHits);
        Assert.Equal(22, gpuStats.DisplayListCacheMisses);

        // DevTools snapshot & AOT-safe JSON expose RepaintBoundary hit-rate metrics
        var snapshot = devTools.CaptureFullSnapshot(root);
        Assert.Equal(2, snapshot.Memory.RepaintBoundaryCount);
        Assert.Equal(20, snapshot.Memory.RepaintBoundaryCacheHits);
        Assert.Equal(22, snapshot.Memory.RepaintBoundaryCacheMisses);
        Assert.Equal(pipeline.RepaintBoundaryHitRate, snapshot.Memory.RepaintBoundaryHitRate, precision: 6);
        Assert.Equal(20, snapshot.Memory.GpuDisplayListCacheHits);

        var json = devTools.CaptureSnapshotJson(root);
        Assert.Contains("\"repaintBoundaryHitRate\":", json);
        Assert.Contains("\"repaintBoundaryCacheHits\": 20", json);
        Assert.Contains("\"repaintBoundaryCacheMisses\": 22", json);
    }

    [Fact]
    public void RepaintBoundary_ReusesCacheOnTranslationAndCompositorOnlyUpdate_AndInvalidatesOnResizeOrChildDirty()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var spacer = arena.CreateNode(ElementTag.Div, "Spacer");
        arena.GetLayoutSpec(spacer) = new NodeLayoutSpec { HasExplicitHeight = true, Height = 20f };
        arena.AppendChild(root, spacer);

        var boundary = arena.CreateNode(ElementTag.Div, "CachedPanel");
        arena.SetBoundaries(boundary, NodeBoundaryFlags.RepaintBoundary);
        arena.GetLayoutSpec(boundary) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 200f,
            Height = 60f
        };
        arena.GetVisualStyle(boundary).BackgroundRgba = ColorRgba.FromHex("#722ED1").Packed;
        arena.AppendChild(root, boundary);

        var child = arena.CreateNode(ElementTag.Text, "ChildText");
        arena.SetText(child, "Hello");
        arena.AppendChild(boundary, child);

        // Frame 1: initial build
        Assert.False(pipeline.TickFrame(root, 600f, 400f).Skipped);
        Assert.Equal(1, pipeline.GetBoundaryRecordCount(boundary));

        // Frame 2: grow sibling spacer above boundary -> boundary shifts Y (translation only), same width/height -> CACHE HIT!
        arena.GetLayoutSpec(spacer).Height = 50f;
        arena.MarkDirty(spacer, DirtyFlags.Layout);
        Assert.False(pipeline.TickFrame(root, 600f, 400f).Skipped);
        Assert.Equal(50f, arena.GetBoxModel(boundary).BorderBox.Y);
        Assert.Equal(1, pipeline.GetBoundaryRecordCount(boundary));
        Assert.Equal(1, pipeline.RepaintBoundaryCacheHits);

        // Frame 3: compositor-only transform + opacity change on boundary itself -> CACHE HIT!
        StyleResolver.SetInlineTransform(arena, boundary, translateX: 12f, translateY: -4f, opacity: 0.75f);
        Assert.False(pipeline.TickFrame(root, 600f, 400f).Skipped);
        Assert.Equal(1, pipeline.GetBoundaryRecordCount(boundary));
        Assert.Equal(2, pipeline.RepaintBoundaryCacheHits);

        // Next idle tick skips cleanly (Compositor dirty flag was cleared on cache hit)
        Assert.True(pipeline.TickFrame(root, 600f, 400f).Skipped);

        // Frame 4: paint-only dirty on descendant inside boundary -> MUST invalidate & re-record
        arena.GetVisualStyle(child).TextColorRgba = ColorRgba.FromHex("#FF4D4F").Packed;
        arena.MarkDirty(child, DirtyFlags.Paint);
        Assert.False(pipeline.TickFrame(root, 600f, 400f).Skipped);
        Assert.Equal(2, pipeline.GetBoundaryRecordCount(boundary));

        // Frame 5: resizing boundary itself -> MUST invalidate & re-record
        arena.GetLayoutSpec(boundary).Width = 260f;
        arena.MarkDirty(boundary, DirtyFlags.Layout);
        Assert.False(pipeline.TickFrame(root, 600f, 400f).Skipped);
        Assert.Equal(3, pipeline.GetBoundaryRecordCount(boundary));
    }

    [Fact]
    public void RepaintBoundary_RetiresCacheEntryOnDestroyOrFlagRemoval_AndEncodesInWebGpuBackend()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var layerA = arena.CreateNode(ElementTag.Div, "LayerA");
        arena.SetBoundaries(layerA, NodeBoundaryFlags.RepaintBoundary);
        arena.GetVisualStyle(layerA).BackgroundRgba = ColorRgba.FromHex("#1677FF").Packed;
        arena.AppendChild(root, layerA);

        var layerB = arena.CreateNode(ElementTag.Div, "LayerB");
        arena.SetBoundaries(layerB, NodeBoundaryFlags.RepaintBoundary);
        arena.GetVisualStyle(layerB).BackgroundRgba = ColorRgba.FromHex("#52C41A").Packed;
        arena.AppendChild(root, layerB);

        Assert.False(pipeline.TickFrame(root, 400f, 300f).Skipped);
        Assert.Equal(2, pipeline.RepaintBoundaryCount);
        Assert.Equal(2, backend.GetCacheStats().CachedDisplayLists);

        // Destroy layerA -> retired from both pipeline and backend caches
        arena.DestroySubtree(layerA);
        Assert.False(pipeline.TickFrame(root, 400f, 300f).Skipped);
        Assert.Equal(1, pipeline.RepaintBoundaryCount);
        Assert.Equal(1, backend.GetCacheStats().CachedDisplayLists);

        // Clearing RepaintBoundary flag on layerB retires its cache entry cleanly
        arena.SetBoundaries(layerB, NodeBoundaryFlags.None);
        arena.MarkDirty(layerB, DirtyFlags.Paint);
        Assert.False(pipeline.TickFrame(root, 400f, 300f).Skipped);
        Assert.Equal(0, pipeline.RepaintBoundaryCount);

        // Verify WebGpuRenderBackend cleanly expands DrawLayer commands into binary stream
        using var webBackend = new WebGpuRenderBackend();
        var webPipeline = new RenderFramePipeline(arena, scheduler, layout, webBackend);
        arena.SetBoundaries(layerB, NodeBoundaryFlags.RepaintBoundary);
        arena.MarkDirty(layerB, DirtyFlags.Paint);
        Assert.False(webPipeline.TickFrame(root, 400f, 300f).Skipped);
        Assert.True(webBackend.LastEncodedFrame.Length > 20);
        Assert.Equal((byte)'W', webBackend.LastEncodedFrame[0]);
    }
}

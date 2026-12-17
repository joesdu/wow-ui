using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Web;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class VectorPathRenderingTests
{
    [Fact]
    public void SvgPathParser_ParsesAll20CommandsAndCompactArcFlags()
    {
        // Compact AntD-style SVG path exercising M/m, L/l, H/h, V/v, C/c, S/s, Q/q, T/t, A/a (with adjacent '11' flags), Z/z
        const string svg = "M10 10L30 10h10v10l-5 5H20V15C20 12 24 12 26 15s6 3 8 0Q38 10 42 15t8 0a4 4 0 110 8A4 4 0 1042 23z";
        var path = VectorPath.ParseSvg(svg);

        Assert.True(path.PathId > 0);
        Assert.True(path.VerbCount >= 14);
        Assert.Equal(VectorPathVerb.MoveTo, path.Verbs[0]);
        Assert.Equal(VectorPathVerb.Close, path.Verbs[^1]);

        var expectedPoints = 0;
        for (var i = 0; i < path.VerbCount; i++)
        {
            expectedPoints += VectorPath.PointsPerVerb(path.Verbs[i]);
        }
        Assert.Equal(expectedPoints, path.PointCount);
    }

    [Fact]
    public void VectorPath_CreateCircleArc_ProducesSmoothCubicSegments()
    {
        var halfArc = VectorPath.CreateCircleArc(50f, 50f, 40f, -90f, 180f);
        Assert.Equal(VectorPathVerb.MoveTo, halfArc.Verbs[0]);
        Assert.Equal(3, halfArc.VerbCount); // MoveTo + 2x 90deg CubicTo
        Assert.Equal(VectorPathVerb.CubicTo, halfArc.Verbs[1]);
        Assert.Equal(VectorPathVerb.CubicTo, halfArc.Verbs[2]);

        var fullCircle = VectorPath.CreateCircleArc(50f, 50f, 40f, -90f, 360f);
        Assert.Equal(6, fullCircle.VerbCount); // MoveTo + 4x CubicTo + Close
        Assert.Equal(VectorPathVerb.Close, fullCircle.Verbs[^1]);
    }

    [Fact]
    public void RenderFramePipeline_RecordsDrawPath_WithCurrentColorInheritanceAndGenerationalSafety()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        var backend = new CapturingRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "root");
        var icon = arena.CreateNode(ElementTag.Path, "ant-icon");
        arena.AppendChild(root, icon);

        ref var rootLayout = ref arena.GetLayoutSpec(root);
        rootLayout.Width = 100f;
        rootLayout.Height = 100f;
        rootLayout.HasExplicitWidth = true;
        rootLayout.HasExplicitHeight = true;

        ref var iconLayout = ref arena.GetLayoutSpec(icon);
        iconLayout.Width = 24f;
        iconLayout.Height = 24f;
        iconLayout.HasExplicitWidth = true;
        iconLayout.HasExplicitHeight = true;

        var primaryColor = ColorRgba.FromHex("#1677FF").Packed;
        arena.GetVisualStyle(icon).TextColorRgba = primaryColor;

        var checkPath = VectorPath.ParseSvg("M200 500 L420 720 L820 300");
        VectorPathTable.For(arena).SetLayer(arena, icon, VectorPathLayer.FilledIcon(checkPath, 1024f));

        pipeline.TickFrame(root, 100f, 100f, 1f);

        Assert.NotNull(backend.LastSubmittedList);
        var drawPathCmd = Assert.Single(backend.LastSubmittedList!.Commands, c => c.Kind == DisplayListCommandKind.DrawPath);
        Assert.Equal(primaryColor, drawPathCmd.VectorPath.FillRgba);
        Assert.False(drawPathCmd.VectorPath.UseCurrentColorForFill);
        Assert.Equal(24f, drawPathCmd.Rect.Width);
        Assert.Equal(24f, drawPathCmd.Rect.Height);

        // Generational safety: destroy and recreate node reusing slot must NOT inherit stale path
        arena.DestroySubtree(icon);
        var reused = arena.CreateNode(ElementTag.Div, "reused");
        Assert.False(VectorPathTable.For(arena).TryGet(arena, reused, out _));
    }

    [Fact]
    public void SkiaWasmAndWebGpu_DrawPath_RasterizesPixelsAndRoundTripsBinary()
    {
        var dl = new DisplayList { ClearColorRgba = 0xFFFFFFFFu };
        var diamond = VectorPath.ParseSvg("M50 10 L90 50 L50 90 L10 50 Z");
        var fillLayer = new VectorPathLayer(
            diamond,
            ViewBoxWidth: 100f,
            ViewBoxHeight: 100f,
            FillRgba: 0xFF1677FFu,
            UseCurrentColorForFill: false);
        var ring = VectorPath.CreateCircleArc(50f, 50f, 40f, -90f, 270f);
        var strokeLayer = VectorPathLayer.Stroked(
            ring,
            viewBoxSize: 100f,
            strokeRgba: 0xFF52C41Au,
            strokeWidth: 8f,
            strokeCap: VectorStrokeCap.Round,
            strokeJoin: VectorStrokeJoin.Round);

        dl.DrawPath(new LayoutRect(0f, 0f, 64f, 64f), in fillLayer);
        dl.DrawPath(new LayoutRect(64f, 0f, 64f, 64f), in strokeLayer);

        // 1. WebGPU v2 binary encoder/decoder round-trip
        var webGpu = new WebGpuRenderBackend();
        _ = webGpu.EncodeDisplayList(dl, 128f, 64f, 1f);
        var decoded = WebGpuRenderBackend.DecodeDisplayList(webGpu.LastEncodedFrame);
        Assert.Equal(2, decoded.Commands.Length);
        Assert.Equal(DisplayListCommandKind.DrawPath, decoded.Commands[0].Kind);
        Assert.Equal(0xFF1677FFu, decoded.Commands[0].VectorPath.FillRgba);
        Assert.Equal(diamond.VerbCount, decoded.Commands[0].VectorPath.Path.VerbCount);
        Assert.Equal(DisplayListCommandKind.DrawPath, decoded.Commands[1].Kind);
        Assert.Equal(0xFF52C41Au, decoded.Commands[1].VectorPath.StrokeRgba);
        Assert.Equal(VectorStrokeCap.Round, decoded.Commands[1].VectorPath.StrokeCap);

        // 2. SkiaWasm software rasterization produces colored pixels inside both vector shapes
        using var skia = new SkiaWasmRenderBackend();
        skia.OnSurfaceChanged(128, 64, 1f);
        skia.SubmitFrame(dl, 128f, 64f, 1f);

        // Center of filled blue diamond at (32, 32)
        var centerPx = skia.SamplePixelRgba(32, 32);
        Assert.True(centerPx.B > 200 && centerPx.R < 60,
            $"Expected blue diamond center pixel, got RGBA=({centerPx.R},{centerPx.G},{centerPx.B},{centerPx.A})");

        // Top point of green arc at x=96, y=4..10
        var greenHits = 0;
        for (var y = 4; y <= 10; y++)
        {
            var px = skia.SamplePixelRgba(96, y);
            if (px.G > 150 && px.R < 130) greenHits++;
        }
        Assert.True(greenHits > 0, "Expected green stroked arc pixels at top of ring.");
    }

    private sealed class CapturingRenderBackend : IRenderBackend
    {
        public string BackendName => "Capturing";
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
        public DisplayList? LastSubmittedList { get; private set; }

        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
        {
            var copy = new DisplayList();
            copy.CopyFrom(displayList);
            LastSubmittedList = copy;
        }

        public GpuCacheStats GetCacheStats() => default;
        public void Dispose() { }
    }
}

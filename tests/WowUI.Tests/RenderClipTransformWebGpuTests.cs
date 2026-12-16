using System.Numerics;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Web;
using Xunit;

namespace WowUI.Tests;

public sealed class RenderClipTransformWebGpuTests
{
    private sealed class CapturingBackend : IRenderBackend
    {
        public DisplayList LastDisplayList { get; } = new();
        public string BackendName => "CapturingBackend";
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;

        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
            => LastDisplayList.CopyFrom(displayList);

        public GpuCacheStats GetCacheStats() => new(BackendName, 1, 0, 0, 0);
        public void Dispose() { }
    }

    [Fact]
    public void RenderFramePipeline_EmitsClipRectClipRRectSaveLayerAndPivotTransformMatrix()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new CapturingBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        arena.GetLayoutSpec(root) = new NodeLayoutSpec { Padding = EdgeInsets.All(10f), Gap = 10f };

        // 1. Node with explicit rect clip + group opacity < 1f + rotation transform around center pivot
        var card = arena.CreateNode(ElementTag.Div, "TransformedClippedOpacityCard");
        arena.GetLayoutSpec(card) = new NodeLayoutSpec { HasExplicitWidth = true, Width = 200f, HasExplicitHeight = true, Height = 100f };
        arena.GetVisualStyle(card).BackgroundRgba = 0xFF1F1F1Fu;
        arena.GetVisualStyle(card).Opacity = 0.5f;
        arena.AppendChild(root, card);

        var inner = arena.CreateNode(ElementTag.Div, "InnerChild");
        arena.GetLayoutSpec(inner) = new NodeLayoutSpec { HasExplicitWidth = true, Width = 260f, HasExplicitHeight = true, Height = 40f };
        arena.GetVisualStyle(inner).BackgroundRgba = 0xFF1677FFu;
        arena.AppendChild(card, inner);

        var rotation = Matrix3x2.CreateRotation(MathF.PI / 6f);
        pipeline.SetNodeClip(card, enabled: true, radius: 0f, ClipOperation.Intersect);
        pipeline.SetNodeTransform(card, rotation, originXRatio: 0.5f, originYRatio: 0.5f);

        // 2. Node with rounded clip inheriting BorderRadius + Difference clip op
        var rounded = arena.CreateNode(ElementTag.Div, "RoundedClippedCard");
        arena.GetLayoutSpec(rounded) = new NodeLayoutSpec { HasExplicitWidth = true, Width = 180f, HasExplicitHeight = true, Height = 80f };
        arena.GetVisualStyle(rounded).BackgroundRgba = 0xFF262626u;
        arena.GetVisualStyle(rounded).BorderRadius = 16f;
        arena.AppendChild(root, rounded);
        pipeline.SetNodeClip(rounded, enabled: true, radius: -1f, ClipOperation.Difference);

        // 3. RepaintBoundary with Matrix3x2 transform -> changing angle must be a 100% cache hit
        var boundary = arena.CreateNode(ElementTag.Div, "RotatedBoundary");
        arena.SetBoundaries(boundary, NodeBoundaryFlags.RepaintBoundary);
        arena.GetLayoutSpec(boundary) = new NodeLayoutSpec { HasExplicitWidth = true, Width = 120f, HasExplicitHeight = true, Height = 60f };
        arena.GetVisualStyle(boundary).BackgroundRgba = 0xFF722ED1u;
        arena.AppendChild(root, boundary);
        pipeline.SetNodeTransform(boundary, Matrix3x2.CreateRotation(0.1f));

        Assert.False(pipeline.TickFrame(root, 600f, 400f).Skipped);
        Assert.Equal(1, pipeline.GetBoundaryRecordCount(boundary));

        var cmds = backend.LastDisplayList.Commands;
        // Verify balanced stacks across all Push/Pop pairs
        Assert.Equal(
            cmds.Count(c => c.Kind is DisplayListCommandKind.PushClipRect or DisplayListCommandKind.PushClipRRect),
            cmds.Count(c => c.Kind == DisplayListCommandKind.PopClip));
        Assert.Equal(
            cmds.Count(c => c.Kind == DisplayListCommandKind.PushSaveLayer),
            cmds.Count(c => c.Kind == DisplayListCommandKind.PopSaveLayer));
        Assert.Equal(
            cmds.Count(c => c.Kind is DisplayListCommandKind.PushTransform or DisplayListCommandKind.PushTransformMatrix),
            cmds.Count(c => c.Kind == DisplayListCommandKind.PopTransform));

        // Verify card emitted PushTransformMatrix (pivot fixed point preserved), PushSaveLayer(0.5), and PushClipRect
        var cardBox = arena.GetBoxModel(card).BorderBox;
        var cardPivot = new Vector2(cardBox.X + cardBox.Width * 0.5f, cardBox.Y + cardBox.Height * 0.5f);
        var cardTransform = cmds.First(c => c.Kind == DisplayListCommandKind.PushTransformMatrix);
        var transformedPivot = Vector2.Transform(cardPivot, cardTransform.Transform);
        Assert.Equal(cardPivot.X, transformedPivot.X, precision: 3);
        Assert.Equal(cardPivot.Y, transformedPivot.Y, precision: 3);

        var saveLayer = cmds.Single(c => c.Kind == DisplayListCommandKind.PushSaveLayer);
        Assert.Equal(0.5f, saveLayer.Opacity, precision: 4);
        Assert.Contains(cmds, c => c.Kind == DisplayListCommandKind.PushClipRect && c.ClipOp == ClipOperation.Intersect);
        Assert.Contains(cmds, c => c.Kind == DisplayListCommandKind.PushClipRRect && c.Radius == 16f && c.ClipOp == ClipOperation.Difference);

        // Rotating the RepaintBoundary must reuse the cached DisplayList (0 re-records!)
        pipeline.SetNodeTransform(boundary, Matrix3x2.CreateRotation(0.35f));
        Assert.False(pipeline.TickFrame(root, 600f, 400f).Skipped);
        Assert.Equal(1, pipeline.GetBoundaryRecordCount(boundary));
        Assert.Equal(1, pipeline.RepaintBoundaryCacheHits);

        // Destroying nodes prunes clip & transform metadata cleanly
        arena.DestroySubtree(card);
        Assert.False(pipeline.TickFrame(root, 600f, 400f).Skipped);
        Assert.Null(pipeline.GetNodeClip(card));
        Assert.Null(pipeline.GetNodeTransform(card));
    }

    [Fact]
    public void WebGpuRenderBackend_RoundTripsAllDisplayListCommandsLosslessly()
    {
        var dl = new DisplayList { ClearColorRgba = 0xFF141414u };
        var affine = Matrix3x2.CreateScale(1.25f, 0.8f)
            * Matrix3x2.CreateSkew(-0.2f, 0.1f)
            * Matrix3x2.CreateRotation(0.42f)
            * Matrix3x2.CreateTranslation(120.5f, 64.25f);

        dl.PushTransform(12.5f, -4.5f);
        dl.DrawRect(new LayoutRect(10, 20, 100, 50), 0xFF1677FFu);
        dl.PushClipRect(new LayoutRect(15, 25, 90, 40), ClipOperation.Intersect);
        dl.DrawRRect(new LayoutRect(15, 25, 90, 40), 12f, 0xFF52C41Au);
        dl.DrawBorderRRect(new LayoutRect(15, 25, 90, 40), 12f, 2.5f, 0xFFFFFFFFu);
        dl.PopClip();

        dl.PushClipRRect(new LayoutRect(20, 30, 80, 30), 14f, ClipOperation.Difference);
        dl.PushSaveLayer(new LayoutRect(20, 30, 80, 30), 0.65f);
        dl.PushTransform(affine);

        // Plain DrawText
        dl.DrawText(new LayoutRect(24, 34, 200, 24), "Plain WASM Text", 15f, 0xFFE6F4FFu);

        // Full Rich Multi-Style DrawText (CJK + Latin spans, ellipsis, maxLines, fallback chain, baseline, decorations)
        var richStyle = new TextParagraphStyle
        {
            FontWeight = 600,
            FontStyle = TextFontStyle.Italic,
            LineHeight = 1.45f,
            MaxLines = 2,
            Ellipsis = "...",
            FontFamily = "WowUISans",
            FontFallbackChain = ["WowUISans", "WowUICjk", "WowUIMono"],
            Alignment = TextAlignment.Center,
            BaselineAlignment = TextBaselineAlignment.Alphabetic,
            TargetBaselineOffset = 22.5f,
            Decorations = TextDecorations.Underline,
            DecorationColorRgba = 0xFF4096FFu,
            Spans =
            [
                new TextSpanRun("WowUI ", 0xFF4096FFu, 22f, 700, TextFontStyle.Normal, "WowUISans", 0x331677FFu, 1.3f, TextDecorations.None, 0u),
                new TextSpanRun("WebGPU 双向编解码验证", 0xFFFFFFFFu, 16f, 400, TextFontStyle.Italic, "WowUICjk", 0u, 0f, TextDecorations.LineThrough, 0xFFFF4D4Fu)
            ]
        };
        dl.DrawText(new LayoutRect(24, 62, 300, 48), "WowUI WebGPU 双向编解码验证", 16f, 0xFFFFFFFFu, richStyle);

        dl.PopTransform();
        dl.PopSaveLayer();
        dl.PopClip();
        dl.PopTransform();

        // Also include a registered DrawLayer to verify raw preservation (expandLayers: false)
        var rawLayer = new DisplayList();
        rawLayer.DrawRect(new LayoutRect(0, 0, 20, 20), 0xFF00FF00u);
        dl.RegisterLayer(99u, rawLayer);
        dl.DrawLayer(new LayoutRect(5, 6, 70, 80), layerId: 99u, layerVersion: 7u, opacity: 0.4f);

        using var webBackend = new WebGpuRenderBackend();
        var len = webBackend.EncodeDisplayList(dl, 1280f, 720f, 1.5f, expandLayers: false);
        Assert.Equal(len, webBackend.LastEncodedFrame.Length);

        var decoded = WebGpuRenderBackend.DecodeDisplayList(webBackend.LastEncodedFrame);

        Assert.Equal(WebGpuRenderBackend.ProtocolVersion, decoded.ProtocolVersion);
        Assert.Equal(1280f, decoded.ViewportWidth);
        Assert.Equal(720f, decoded.ViewportHeight);
        Assert.Equal(1.5f, decoded.ScaleFactor);
        Assert.Equal(0xFF141414u, decoded.ClearColorRgba);
        Assert.Equal(dl.CommandCount, decoded.Commands.Length);

        for (var i = 0; i < dl.CommandCount; i++)
        {
            var expected = dl.Commands[i];
            var actual = decoded.Commands[i];
            Assert.Equal(expected.Kind, actual.Kind);
            Assert.Equal(expected.Rect, actual.Rect);
            Assert.Equal(expected.ColorRgba, actual.ColorRgba);
            Assert.Equal(expected.Radius, actual.Radius);
            Assert.Equal(expected.StrokeWidth, actual.StrokeWidth);
            Assert.Equal(expected.FontSize, actual.FontSize);
            Assert.Equal(expected.Text, actual.Text);
            Assert.Equal(expected.LayerId, actual.LayerId);
            Assert.Equal(expected.LayerVersion, actual.LayerVersion);
            Assert.Equal(expected.Opacity, actual.Opacity);
            Assert.Equal(expected.Transform, actual.Transform);
            Assert.Equal(expected.ClipOp, actual.ClipOp);

            if (expected.TextStyle is null)
            {
                Assert.Null(actual.TextStyle);
            }
            else
            {
                Assert.NotNull(actual.TextStyle);
                Assert.Equal(expected.TextStyle.FontWeight, actual.TextStyle!.FontWeight);
                Assert.Equal(expected.TextStyle.FontStyle, actual.TextStyle.FontStyle);
                Assert.Equal(expected.TextStyle.LineHeight, actual.TextStyle.LineHeight);
                Assert.Equal(expected.TextStyle.MaxLines, actual.TextStyle.MaxLines);
                Assert.Equal(expected.TextStyle.Ellipsis, actual.TextStyle.Ellipsis);
                Assert.Equal(expected.TextStyle.FontFamily, actual.TextStyle.FontFamily);
                Assert.Equal(expected.TextStyle.Alignment, actual.TextStyle.Alignment);
                Assert.Equal(expected.TextStyle.BaselineAlignment, actual.TextStyle.BaselineAlignment);
                Assert.Equal(expected.TextStyle.TargetBaselineOffset, actual.TextStyle.TargetBaselineOffset);
                Assert.Equal(expected.TextStyle.Decorations, actual.TextStyle.Decorations);
                Assert.Equal(expected.TextStyle.DecorationColorRgba, actual.TextStyle.DecorationColorRgba);
                Assert.Equal(expected.TextStyle.FontFallbackChain, actual.TextStyle.FontFallbackChain);
                Assert.Equal(expected.TextStyle.Spans, actual.TextStyle.Spans);
            }
        }
    }

    [Fact]
    public void WebGpuRenderBackend_ExpandsRegisteredDrawLayerWithOpacityIntoTransformAndSaveLayer()
    {
        var layer = new DisplayList();
        layer.DrawRRect(new LayoutRect(0, 0, 120, 60), 8f, 0xFF722ED1u);

        var root = new DisplayList { ClearColorRgba = 0xFF101010u };
        root.RegisterLayer(7u, layer);
        root.DrawLayer(new LayoutRect(40, 50, 120, 60), layerId: 7u, layerVersion: 1u, opacity: 0.5f);

        using var webBackend = new WebGpuRenderBackend();
        webBackend.SubmitFrame(root, 800f, 600f, 1f);
        var decoded = WebGpuRenderBackend.DecodeDisplayList(webBackend.LastEncodedFrame);

        // DrawLayer with opacity < 1 expands to: PushTransform -> PushSaveLayer -> DrawRRect -> PopSaveLayer -> PopTransform
        Assert.Equal(5, decoded.Commands.Length);
        Assert.Equal(DisplayListCommandKind.PushTransform, decoded.Commands[0].Kind);
        Assert.Equal(40f, decoded.Commands[0].Rect.X);
        Assert.Equal(50f, decoded.Commands[0].Rect.Y);
        Assert.Equal(DisplayListCommandKind.PushSaveLayer, decoded.Commands[1].Kind);
        Assert.Equal(0.5f, decoded.Commands[1].Opacity);
        Assert.Equal(DisplayListCommandKind.DrawRRect, decoded.Commands[2].Kind);
        Assert.Equal(0xFF722ED1u, decoded.Commands[2].ColorRgba);
        Assert.Equal(DisplayListCommandKind.PopSaveLayer, decoded.Commands[3].Kind);
        Assert.Equal(DisplayListCommandKind.PopTransform, decoded.Commands[4].Kind);
    }

    [Fact]
    public void WebGpuRenderBackend_DecodeRejectsTruncatedCorruptAndUnsupportedPayloads()
    {
        // Short buffer
        Assert.Throws<InvalidDataException>(() => WebGpuRenderBackend.DecodeDisplayList(new byte[10]));

        // Build a valid encoded frame, then test corrupt variants
        var dl = new DisplayList();
        dl.DrawRect(new LayoutRect(1, 2, 30, 40), 0xFF112233u);
        using var webBackend = new WebGpuRenderBackend();
        webBackend.SubmitFrame(dl, 640f, 480f, 1f);
        var valid = webBackend.LastEncodedFrame.ToArray();

        // Wrong magic
        var badMagic = (byte[])valid.Clone();
        badMagic[0] = (byte)'X';
        Assert.Throws<InvalidDataException>(() => WebGpuRenderBackend.DecodeDisplayList(badMagic));

        // Unsupported protocol version (v1)
        var oldVersion = (byte[])valid.Clone();
        oldVersion[3] = 1;
        Assert.Throws<InvalidDataException>(() => WebGpuRenderBackend.DecodeDisplayList(oldVersion));

        // Truncated body
        Assert.Throws<InvalidDataException>(() => WebGpuRenderBackend.DecodeDisplayList(valid.AsSpan(0, valid.Length - 3)));

        // Trailing garbage byte
        var extraByte = new byte[valid.Length + 1];
        valid.CopyTo(extraByte, 0);
        Assert.Throws<InvalidDataException>(() => WebGpuRenderBackend.DecodeDisplayList(extraByte));

        // Unknown opcode
        var badOpcode = (byte[])valid.Clone();
        badOpcode[24] = 250;
        Assert.Throws<InvalidDataException>(() => WebGpuRenderBackend.DecodeDisplayList(badOpcode));
    }
}

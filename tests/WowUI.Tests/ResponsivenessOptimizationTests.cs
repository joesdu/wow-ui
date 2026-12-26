using System.Numerics;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class ResponsivenessOptimizationTests
{
    [Fact]
    public void LayoutStacking_HitTest_MatchesTopmostHitTestAll_AcrossClipsScrollFixedZIndexOrderTransformsAndIgnoreHitTest()
    {
        var arena = new NodeArena(512);
        var layout = new FlexLayoutEngine();

        var root = arena.CreateNode(ElementTag.Root, "Root");
        LayoutStyleTable.Edit(arena, root).Position = PositionType.Relative;
        LayoutStyleTable.Edit(arena, root).SetOverflow(OverflowMode.Hidden);
        StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration { Width = 600f, Height = 400f, IsFlexRow = true });

        // Scrolled + rounded-clipped sidebar
        var scroller = arena.CreateNode(ElementTag.Div, "Scroller");
        LayoutStyleTable.Edit(arena, scroller).SetOverflow(OverflowMode.Scroll);
        StyleResolver.SetInlineStyle(arena, scroller, new StyleDeclaration { Width = 200f, Height = 300f, BorderRadius = 16f });
        arena.AppendChild(root, scroller);

        for (var i = 0; i < 20; i++)
        {
            var row = arena.CreateNode(ElementTag.Div, $"Row_{i}");
            LayoutStyleTable.Edit(arena, row).Order = (i % 3 == 0) ? -1 : 0;
            StyleResolver.SetInlineStyle(arena, row, new StyleDeclaration { Width = 180f, Height = 30f });
            arena.AppendChild(scroller, row);
        }

        // Fixed badge nested inside clipped scroller (must escape scroller clip & scroll offset)
        var fixedBadge = arena.CreateNode(ElementTag.Button, "FixedBadge");
        ref var fixedExt = ref LayoutStyleTable.Edit(arena, fixedBadge);
        fixedExt.Position = PositionType.Fixed;
        fixedExt.InsetLeft = LayoutLength.Px(460f);
        fixedExt.InsetTop = LayoutLength.Px(320f);
        fixedExt.Width = LayoutLength.Px(100f);
        fixedExt.Height = LayoutLength.Px(40f);
        fixedExt.SetZIndex(50);
        arena.AppendChild(scroller, fixedBadge);

        // Main stage with IgnoreHitTest subtree (including high z-index descendants that must be pruned)
        var stage = arena.CreateNode(ElementTag.Div, "Stage");
        LayoutStyleTable.Edit(arena, stage).Position = PositionType.Relative;
        StyleResolver.SetInlineStyle(arena, stage, new StyleDeclaration { Width = 400f, Height = 400f });
        arena.AppendChild(root, stage);

        var ignoredOverlay = arena.CreateNode(ElementTag.Div, "IgnoredOverlay");
        arena.SetBoundaries(ignoredOverlay, NodeBoundaryFlags.IgnoreHitTest);
        ref var ignExt = ref LayoutStyleTable.Edit(arena, ignoredOverlay);
        ignExt.Position = PositionType.Absolute;
        ignExt.SetInset(LayoutLength.Px(0f));
        ignExt.SetZIndex(999);
        arena.AppendChild(stage, ignoredOverlay);

        var ignoredDeepChild = arena.CreateNode(ElementTag.Div, "IgnoredDeepChild");
        ref var ignChildExt = ref LayoutStyleTable.Edit(arena, ignoredDeepChild);
        ignChildExt.Position = PositionType.Fixed;
        ignChildExt.SetInset(LayoutLength.Px(0f));
        ignChildExt.SetZIndex(1000);
        arena.AppendChild(ignoredOverlay, ignoredDeepChild);

        // Negative, zero, auto-positioned, positive z-index, and visibility:hidden siblings
        var negCard = arena.CreateNode(ElementTag.Div, "NegZ");
        ref var negExt = ref LayoutStyleTable.Edit(arena, negCard);
        negExt.Position = PositionType.Absolute;
        negExt.InsetLeft = LayoutLength.Px(40f);
        negExt.InsetTop = LayoutLength.Px(40f);
        negExt.Width = LayoutLength.Px(140f);
        negExt.Height = LayoutLength.Px(140f);
        negExt.SetZIndex(-2);
        arena.AppendChild(stage, negCard);

        var autoPosCard = arena.CreateNode(ElementTag.Div, "AutoPos");
        ref var autoExt = ref LayoutStyleTable.Edit(arena, autoPosCard);
        autoExt.Position = PositionType.Absolute;
        autoExt.InsetLeft = LayoutLength.Px(80f);
        autoExt.InsetTop = LayoutLength.Px(80f);
        autoExt.Width = LayoutLength.Px(140f);
        autoExt.Height = LayoutLength.Px(140f);
        arena.AppendChild(stage, autoPosCard);

        var posCard = arena.CreateNode(ElementTag.Div, "PosZ");
        ref var posExt = ref LayoutStyleTable.Edit(arena, posCard);
        posExt.Position = PositionType.Absolute;
        posExt.InsetLeft = LayoutLength.Px(100f);
        posExt.InsetTop = LayoutLength.Px(100f);
        posExt.Width = LayoutLength.Px(120f);
        posExt.Height = LayoutLength.Px(120f);
        posExt.SetZIndex(5);
        StyleResolver.SetInlineTransform(arena, posCard, 12f, -8f);
        arena.AppendChild(stage, posCard);

        var hiddenTop = arena.CreateNode(ElementTag.Div, "HiddenTop");
        ref var hidExt = ref LayoutStyleTable.Edit(arena, hiddenTop);
        hidExt.Position = PositionType.Absolute;
        hidExt.InsetLeft = LayoutLength.Px(100f);
        hidExt.InsetTop = LayoutLength.Px(100f);
        hidExt.Width = LayoutLength.Px(120f);
        hidExt.Height = LayoutLength.Px(120f);
        hidExt.SetZIndex(99);
        StyleResolver.SetInlineStyle(arena, hiddenTop, new StyleDeclaration { Visibility = CssVisibility.Hidden });
        arena.AppendChild(stage, hiddenTop);

        layout.ComputeLayout(arena, root, 600f, 400f);
        layout.SetScrollOffset(arena, scroller, 0f, 75f);

        var allHits = new List<NodeId>();
        for (var y = 2f; y < 398f; y += 19f)
        {
            for (var x = 2f; x < 598f; x += 23f)
            {
                allHits.Clear();
                LayoutStacking.HitTestAll(arena, root, x, y, allHits);
                var expected = allHits.Count > 0 ? allHits[0] : NodeId.None;
                var actual = LayoutStacking.HitTest(arena, root, x, y);
                Assert.Equal(expected, actual);
                Assert.NotEqual(ignoredOverlay, actual);
                Assert.NotEqual(ignoredDeepChild, actual);
                Assert.NotEqual(hiddenTop, actual);
            }
        }

        // Also verify parity when a 2D compositor scale/rotation transform is active
        StyleResolver.SetCompositorTransform(arena, autoPosCard, new NodeCompositorTransform(ScaleX: 1.15f, ScaleY: 0.9f, RotationDeg: 18f));
        for (var y = 40f; y < 280f; y += 21f)
        {
            for (var x = 220f; x < 520f; x += 23f)
            {
                allHits.Clear();
                LayoutStacking.HitTestAll(arena, root, x, y, allHits);
                var expected = allHits.Count > 0 ? allHits[0] : NodeId.None;
                var actual = LayoutStacking.HitTest(arena, root, x, y);
                Assert.Equal(expected, actual);
            }
        }
    }

    [Fact]
    public void RenderFramePipeline_SetNodeTextStyle_DeduplicatesEqualStyles_AndDoesNotScheduleBogusSecondFrameInPrePaintHook()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        var backend = new HeadlessRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration { Width = 640f, Height = 360f });

        var boundary = arena.CreateNode(ElementTag.Div, "Boundary");
        arena.SetBoundaries(boundary, NodeBoundaryFlags.RepaintBoundary);
        StyleResolver.SetInlineStyle(arena, boundary, new StyleDeclaration { Width = 640f, Height = 40f });
        arena.AppendChild(root, boundary);

        var textNode = arena.CreateNode(ElementTag.Text, "RowText");
        StyleResolver.SetInlineStyle(arena, textNode, new StyleDeclaration { Width = 640f, Height = 20f });
        arena.SetText(textNode, "user@host:~$ echo ok");
        arena.AppendChild(boundary, textNode);

        var hookVersion = 1;
        pipeline.StyleRecalcHook = () =>
        {
            StyleResolver.ResolveDirtyTree(arena, root);
            var style = new TextParagraphStyle
            {
                FontFamily = "Consolas",
                FontFallbackChain = ["Segoe UI"],
                MaxLines = 1,
                BaselineAlignment = TextBaselineAlignment.Middle,
                Spans =
                [
                    new TextSpanRun("user@host:~$ ", hookVersion == 1 ? 0xFF50FA7Bu : 0xFFFF5555u, 14f, 700),
                    new TextSpanRun("echo ok", 0xFFF8F8F2u, 14f, 400)
                ]
            }.CreateImmutableSnapshot();
            pipeline.SetNodeTextStyle(textNode, style);
        };

        var frame1 = pipeline.TickFrame(root, 640f, 360f, 1f);
        Assert.False(frame1.Skipped);
        // Must NOT leave a bogus extra frame pending after pre-paint SetNodeTextStyle was already laid out & painted!
        Assert.False(pipeline.NeedsFrame(root, 640f, 360f, 1f));
        Assert.Equal(1, pipeline.GetBoundaryRecordCount(boundary));

        // Setting a structurally identical TextParagraphStyle instance outside TickFrame must be a true no-op.
        var duplicateStyle = new TextParagraphStyle
        {
            FontFamily = "Consolas",
            FontFallbackChain = ["Segoe UI"],
            MaxLines = 1,
            BaselineAlignment = TextBaselineAlignment.Middle,
            Spans =
            [
                new TextSpanRun("user@host:~$ ", 0xFF50FA7Bu, 14f, 700),
                new TextSpanRun("echo ok", 0xFFF8F8F2u, 14f, 400)
            ]
        }.CreateImmutableSnapshot();
        Assert.True(pipeline.GetNodeTextStyle(textNode)!.ValueEquals(duplicateStyle));

        pipeline.SetNodeTextStyle(textNode, duplicateStyle);
        Assert.Equal(DirtyFlags.None, arena.GetDirty(textNode));
        Assert.False(pipeline.NeedsFrame(root, 640f, 360f, 1f));

        // Changing span color outside TickFrame schedules exactly one frame and invalidates the boundary once.
        hookVersion = 2;
        var changedStyle = new TextParagraphStyle
        {
            FontFamily = "Consolas",
            FontFallbackChain = ["Segoe UI"],
            MaxLines = 1,
            BaselineAlignment = TextBaselineAlignment.Middle,
            Spans =
            [
                new TextSpanRun("user@host:~$ ", 0xFFFF5555u, 14f, 700),
                new TextSpanRun("echo ok", 0xFFF8F8F2u, 14f, 400)
            ]
        }.CreateImmutableSnapshot();
        pipeline.SetNodeTextStyle(textNode, changedStyle);
        Assert.True(pipeline.NeedsFrame(root, 640f, 360f, 1f));

        var frame2 = pipeline.TickFrame(root, 640f, 360f, 1f);
        Assert.False(frame2.Skipped);
        Assert.False(pipeline.NeedsFrame(root, 640f, 360f, 1f));
        Assert.Equal(2, pipeline.GetBoundaryRecordCount(boundary));
    }

    [Fact]
    public void ImpellerRenderBackend_MeasureRichText_ReturnsConsistentHeadlessMetrics()
    {
        using var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Vulkan, RenderExecutionMode.SingleThreaded);
        var style = new TextParagraphStyle
        {
            FontFamily = "Consolas",
            LineHeight = 1.4f,
            MaxLines = 1,
            Spans =
            [
                new TextSpanRun("prompt$ ", 0xFF00FF00u, 14f, 700),
                new TextSpanRun("ls -la", 0xFFFFFFFFu, 14f, 400)
            ]
        }.CreateImmutableSnapshot();

        var m1 = backend.MeasureRichText("prompt$ ls -la", 14f, 600f, style);
        var m2 = backend.MeasureRichText("prompt$ ls -la", 14f, 600f, style);
        Assert.Equal(m1, m2);
        Assert.True(m1.Width > 0f);
        Assert.True(m1.Height > 0f);
    }

    [Fact]
    public void FixedPortalInsideScrolledOverflowContainer_EscapesScrollTransformAndClip_AndSyncActiveAnchorsTracksScroll()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        var backend = new CaptureDisplayListBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration { Width = 800f, Height = 600f });

        var scroller = arena.CreateNode(ElementTag.ScrollView, "Scroller");
        LayoutStyleTable.Edit(arena, scroller).SetOverflow(OverflowMode.Scroll);
        StyleResolver.SetInlineStyle(arena, scroller, new StyleDeclaration { Width = 800f, Height = 500f, Margin = new EdgeInsets(80f, 0f, 0f, 0f) });
        arena.AppendChild(root, scroller);

        var formContent = arena.CreateNode(ElementTag.Div, "FormContent");
        StyleResolver.SetInlineStyle(arena, formContent, new StyleDeclaration { Width = 760f, Height = 1200f });
        arena.AppendChild(scroller, formContent);

        var pickerHost = arena.CreateNode(ElementTag.Div, "PickerHost");
        StyleResolver.SetInlineStyle(arena, pickerHost, new StyleDeclaration { Width = 300f, Height = 32f, Margin = new EdgeInsets(520f, 0f, 0f, 40f) });
        arena.AppendChild(formContent, pickerHost);

        var trigger = arena.CreateNode(ElementTag.Button, "Trigger");
        StyleResolver.SetInlineStyle(arena, trigger, new StyleDeclaration { Width = 300f, Height = 32f });
        arena.AppendChild(pickerHost, trigger);

        // Mount an owned PortalOverlayManager inside the non-stacking pickerHost inside the scrolled container.
        var ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "OwnedPortal");
        arena.AppendChild(pickerHost, ownedPortalRoot);
        using var localOverlays = new PortalOverlayManager(arena, ownedPortalRoot);

        StyleResolver.ResolveDirtyTree(arena, root);
        _ = pipeline.TickFrame(root, 800f, 600f, 1f);

        // Scroll down 150px before opening the anchored popup.
        Assert.True(LayoutStyleTable.SetScrollOffset(arena, scroller, 0f, 150f));
        _ = pipeline.TickFrame(root, 800f, 600f, 1f);

        var viewport = new LayoutRect(0f, 0f, 800f, 600f);
        var entry = localOverlays.OpenAnchored(
            OverlayKind.Popover,
            trigger,
            viewport,
            popupWidth: 248f,
            popupHeight: 340f,
            placement: OverlayPlacement.BottomLeft,
            offset: 6f);

        StyleResolver.ResolveDirtyTree(arena, root);
        _ = pipeline.TickFrame(root, 800f, 600f, 1f);

        // Verify the fixed portal layer is drawn at root clipDepth==0 and transformDepth==0 (never inside scroller's -150px scroll transform or clip!).
        var clipDepth = 0;
        var transformDepth = 0;
        var foundPortalLayer = false;
        foreach (var cmd in backend.LastFrame.Commands)
        {
            switch (cmd.Kind)
            {
                case DisplayListCommandKind.PushClipRect:
                case DisplayListCommandKind.PushClipRRect:
                    clipDepth++;
                    break;
                case DisplayListCommandKind.PopClip:
                    clipDepth--;
                    break;
                case DisplayListCommandKind.PushTransform:
                    transformDepth++;
                    break;
                case DisplayListCommandKind.PopTransform:
                    transformDepth--;
                    break;
                case DisplayListCommandKind.DrawLayer when cmd.LayerId == ownedPortalRoot.RawValue:
                    foundPortalLayer = true;
                    Assert.Equal(0, clipDepth);
                    Assert.Equal(0, transformDepth);
                    break;
            }
        }
        Assert.True(foundPortalLayer, "Expected deferred fixed portal layer to be drawn at top-level viewport coordinates.");

        // Scroll further by +60px while open and verify SyncActiveAnchors tracks the anchor immediately.
        var beforeY = entry.AssignedRect!.Value.Y;
        Assert.True(LayoutStyleTable.SetScrollOffset(arena, scroller, 0f, 210f));
        Assert.Equal(1, localOverlays.SyncActiveAnchors(viewport));
        Assert.Equal(beforeY - 60f, entry.AssignedRect!.Value.Y, precision: 1);
    }

    private sealed class CaptureDisplayListBackend : IRenderBackend
    {
        public DisplayList LastFrame { get; } = new();
        public string BackendName => "Capture";
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
            => LastFrame.CopyFrom(displayList);
        public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
        public void Dispose() { }
    }
}

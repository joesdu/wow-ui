using System.Diagnostics;
using System.Numerics;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.HotReload;
using WowUI.Layout;
using WowUI.Platform.Desktop;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Verifies animation + visual style compositing compatibility across:
/// SaveLayer opacity + outer box-shadow / overflowing transformed children,
/// AnimationController @keyframes easing curves + PaintOnly transitions,
/// gradients (linear/radial/repeating), inset/outer shadows, rounded clips,
/// decoded RGBA images, z-index stacking, rich ellipsis, and PerfLabApp.wowui LESS evaluation.
/// </summary>
public sealed class AnimationAndStyleCompatibilityTests
{
    private sealed class CapturingBackend : IRenderBackend
    {
        public DisplayList LastDisplayList { get; } = new();
        public string BackendName => nameof(CapturingBackend);
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;

        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
            => LastDisplayList.CopyFrom(displayList);

        public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
        public void Dispose() { }
    }

    [Fact]
    public void PushSaveLayer_WithOuterBoxShadow_ExpandsLayerBoundsToEncloseShadow()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var layout = new FlexLayoutEngine();
        using var backend = new CapturingBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var plainNode = arena.CreateNode(ElementTag.Div, "PlainFade");
        var shadowNode = arena.CreateNode(ElementTag.Div, "ShadowFade");

        arena.GetLayoutSpec(plainNode) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 120f, Height = 60f };
        arena.GetLayoutSpec(shadowNode) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 120f, Height = 60f };
        arena.GetVisualStyle(plainNode).BackgroundRgba = ColorRgba.FromHex("#1677FF").Packed;
        arena.GetVisualStyle(plainNode).Opacity = 0.55f;
        arena.GetVisualStyle(shadowNode).BackgroundRgba = ColorRgba.FromHex("#722ED1").Packed;
        arena.GetVisualStyle(shadowNode).Opacity = 0.55f;

        pipeline.SetNodeBoxShadow(shadowNode, new BoxShadowEffect(0f, 8f, 16f, 4f, ColorRgba.FromHex("#000000").Packed));
        arena.AppendChild(root, plainNode);
        arena.AppendChild(root, shadowNode);

        _ = pipeline.TickFrame(root, 640f, 480f);

        var saveLayers = backend.LastDisplayList.Commands
            .Where(c => c.Kind == DisplayListCommandKind.PushSaveLayer)
            .ToArray();
        Assert.Equal(2, saveLayers.Length);

        var plainBox = arena.GetBoxModel(plainNode).BorderBox;
        var shadowBox = arena.GetBoxModel(shadowNode).BorderBox;

        // Plain node without shadows or overflow keeps exact borderBox bounds
        Assert.Equal(plainBox.X, saveLayers[0].Rect.X, precision: 2);
        Assert.Equal(plainBox.Y, saveLayers[0].Rect.Y, precision: 2);
        Assert.Equal(plainBox.Width, saveLayers[0].Rect.Width, precision: 2);
        Assert.Equal(plainBox.Height, saveLayers[0].Rect.Height, precision: 2);

        // Node with outer shadow expands SaveLayer bounds to fully enclose blur + spread + offset
        Assert.True(saveLayers[1].Rect.X < shadowBox.X - 20f);
        Assert.True(saveLayers[1].Rect.X + saveLayers[1].Rect.Width > shadowBox.X + shadowBox.Width + 20f);
        Assert.True(saveLayers[1].Rect.Y + saveLayers[1].Rect.Height > shadowBox.Y + shadowBox.Height + 28f);
    }

    [Fact]
    public void PushSaveLayer_WithOverflowingTranslatedChild_ExpandsBoundsUnlessClipped()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var layout = new FlexLayoutEngine();
        using var backend = new CapturingBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var parent = arena.CreateNode(ElementTag.Div, "FadeGroup");
        var child = arena.CreateNode(ElementTag.Div, "ProtrudingChild");

        arena.GetLayoutSpec(parent) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 80f };
        arena.GetLayoutSpec(child) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 60f, Height = 40f };
        arena.GetVisualStyle(parent).BackgroundRgba = ColorRgba.FromHex("#141414").Packed;
        arena.GetVisualStyle(parent).Opacity = 0.50f;
        arena.GetVisualStyle(child).BackgroundRgba = ColorRgba.FromHex("#52C41A").Packed;
        arena.GetVisualStyle(child).TranslateX = 95f; // Protrudes 55px past parent's right edge!

        arena.AppendChild(root, parent);
        arena.AppendChild(parent, child);

        _ = pipeline.TickFrame(root, 640f, 480f);

        var parentBox = arena.GetBoxModel(parent).BorderBox;
        var unclippedLayer = backend.LastDisplayList.Commands.Single(c => c.Kind == DisplayListCommandKind.PushSaveLayer);
        Assert.True(unclippedLayer.Rect.X + unclippedLayer.Rect.Width >= parentBox.X + 150f);

        // Once parent clips overflow, SaveLayer stays tight to parent borderBox
        pipeline.SetNodeClip(parent, enabled: true, radius: 12f, ClipOperation.Intersect);
        _ = pipeline.TickFrame(root, 640f, 480f);

        var clippedLayer = backend.LastDisplayList.Commands.Single(c => c.Kind == DisplayListCommandKind.PushSaveLayer);
        Assert.Equal(parentBox.Width, clippedLayer.Rect.Width, precision: 2);
    }

    [Fact]
    public void MultiEffectCompatibility_KeyframesTransitionsGradientsShadowsClipImageZIndex_ComposeCleanly()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var layout = new FlexLayoutEngine();
        using var backend = new CapturingBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var animations = new AnimationController { TransformSink = pipeline };
        animations.AttachToArena(arena);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var stage = arena.CreateNode(ElementTag.Div, "Stage");
        arena.GetLayoutSpec(stage) = new NodeLayoutSpec { IsFlexRow = true, HasExplicitWidth = true, HasExplicitHeight = true, Width = 600f, Height = 300f, Gap = 10f };
        arena.AppendChild(root, stage);

        // 1. 6 easing curve runners via AnimationController
        animations.Registry.Register(new KeyframeAnimation("race", [new KeyframeStop(0f) { TranslateX = 0f }, new KeyframeStop(1f) { TranslateX = 100f }]));
        CssEasing[] easings = [CssEasing.Linear, CssEasing.EaseInOut, CssEasing.MotionEaseOutBack, CssEasing.MotionEaseInBack, CssEasing.MotionEaseOutCirc, CssEasing.Steps(5)];
        var runners = new NodeId[easings.Length];
        for (var i = 0; i < easings.Length; i++)
        {
            runners[i] = arena.CreateNode(ElementTag.Div, $"Runner_{i}");
            arena.GetLayoutSpec(runners[i]) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 20f, Height = 12f };
            arena.GetVisualStyle(runners[i]).BackgroundRgba = ColorRgba.FromHex("#1677FF").Packed;
            arena.AppendChild(stage, runners[i]);
            Assert.True(animations.StartAnimation(arena, runners[i], new AnimationSpec("race", durationMs: 1000f, easing: easings[i], iterationCount: float.PositiveInfinity, direction: AnimationDirection.Alternate)));
        }

        // 2. Clipped container + radial & repeating gradients + outer/inset shadow + decoded image + PaintOnly transition
        var compatCard = arena.CreateNode(ElementTag.Div, "CompatCard");
        arena.GetLayoutSpec(compatCard) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 140f, Height = 120f };
        arena.GetVisualStyle(compatCard).BackgroundRgba = ColorRgba.FromHex("#153459").Packed;
        arena.GetVisualStyle(compatCard).BorderRadius = 16f;
        arena.GetVisualStyle(compatCard).Opacity = 0.85f;
        pipeline.SetNodeBackgroundGradient(compatCard, GradientBrush.Parse("radial-gradient(circle, #69B1FF, #1677FF)"));
        pipeline.SetNodeBoxShadows(compatCard, [
            new BoxShadowEffect(0f, 6f, 16f, 0f, ColorRgba.FromHex("#000000").Packed, Inset: false),
            new BoxShadowEffect(0f, 3f, 8f, 0f, ColorRgba.FromHex("#000000").Packed, Inset: true)
        ]);
        pipeline.SetNodeClip(compatCard, enabled: true, radius: 16f, ClipOperation.Intersect);
        arena.AppendChild(stage, compatCard);

        var imgNode = arena.CreateNode(ElementTag.Image, "EmblemImg");
        arena.GetLayoutSpec(imgNode) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 64f, Height = 64f };
        arena.GetVisualStyle(imgNode).BorderRadius = 16f;
        var rgba = new byte[16 * 16 * 4];
        Array.Fill(rgba, (byte)255);
        pipeline.SetNodeImage(imgNode, ImageKey.FromUri("test:emblem"), new DecodedImage(16, 16, rgba, isPremultiplied: true), ImageFit.Cover);
        pipeline.SetNodeTransform(imgNode, Matrix3x2.CreateRotation(0.5f));
        arena.AppendChild(compatCard, imgNode);

        Assert.True(animations.StartTransition(arena, compatCard, AnimatableProperty.Background, ColorRgba.FromHex("#52C41A"), 500f, CssEasing.MotionEaseInOut));

        // Initial layout + advance 350ms
        _ = pipeline.TickFrame(root, 640f, 480f);
        _ = animations.Advance(arena, 350.0, pipeline);
        var midMetrics = pipeline.TickFrame(root, 640f, 480f);

        // PaintOnly transition + compositor keyframes must NOT trigger relayout!
        Assert.Equal(0, midMetrics.NodesLaidOut);

        // Distinct easing curves produce distinct horizontal positions mid-animation
        var txLinear = arena.GetVisualStyle(runners[0]).TranslateX;
        var txOutBack = arena.GetVisualStyle(runners[2]).TranslateX;
        var txInBack = arena.GetVisualStyle(runners[3]).TranslateX;
        Assert.True(txOutBack > txLinear + 5f, $"Expected MotionEaseOutBack ({txOutBack}) ahead of Linear ({txLinear}).");
        Assert.True(txInBack < txLinear - 5f, $"Expected MotionEaseInBack ({txInBack}) behind Linear ({txLinear}).");

        // All combined visual IR commands must coexist in the recorded frame DisplayList
        var cmds = backend.LastDisplayList.Commands;
        Assert.Contains(cmds, c => c.Kind == DisplayListCommandKind.PushSaveLayer);
        Assert.Contains(cmds, c => c.Kind == DisplayListCommandKind.DrawBoxShadow && !c.BoxShadow.Inset);
        Assert.Contains(cmds, c => c.Kind == DisplayListCommandKind.DrawBoxShadow && c.BoxShadow.Inset);
        Assert.Contains(cmds, c => c.Kind == DisplayListCommandKind.DrawRadialGradientRRect);
        Assert.Contains(cmds, c => c.Kind == DisplayListCommandKind.PushClipRRect);
        Assert.Contains(cmds, c => c.Kind == DisplayListCommandKind.DrawImage);
        Assert.Contains(cmds, c => c.Kind == DisplayListCommandKind.PushTransformMatrix);
    }

    [Fact]
    public void PerfLabApp_WowUiLessStylesheet_ParsesAndEvaluatesWithZeroDiagnosticsInLightAndDarkThemes()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "samples", "WowUI.Demo.Desktop", "PerfLabApp.wowui"));
        Assert.True(File.Exists(path), $"Expected PerfLabApp.wowui at {path}");

        var source = File.ReadAllText(path);
        var doc = WowUiParser.Parse(path, source);
        Assert.Equal("less", doc.StyleLang);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == WowDiagnosticSeverity.Error);
        Assert.True(doc.CssRules.Count >= 40, $"Expected rich LESS-compiled rules, got {doc.CssRules.Count}");

        var light = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] });
        var dark = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });

        var scopeId = CssAtomRegistry.Intern("scope:PerfLabAppTest");
        var lightEval = HotReloadStyleEvaluator.EvaluateDocument(doc, scopeId, in light);
        var darkEval = HotReloadStyleEvaluator.EvaluateDocument(doc, scopeId, in dark);

        Assert.True(lightEval.Succeeded, string.Join("; ", lightEval.Diagnostics));
        Assert.True(darkEval.Succeeded, string.Join("; ", darkEval.Diagnostics));
        Assert.Empty(lightEval.Diagnostics);
        Assert.Empty(darkEval.Diagnostics);
    }

    [Fact]
    public void Win32NativeWindow_SizeMoveModalLoopAndHighRefreshFramePacer_FireModalTicksWithoutFreezing()
    {
        if (!OperatingSystem.IsWindows()) return;

        using var window = new Win32NativeWindow("WowUI ModalTick Regression", logicalWidth: 640, logicalHeight: 400);
        var modalTicks = 0;
        var resizeCount = 0;
        window.ModalTickRequested += () => modalTicks++;
        window.Resized += (_, _, _) => resizeCount++;

        Assert.False(window.IsInSizeMoveModalLoop);
        Assert.True(window.SimulateSizeMoveCycle(720, 460));
        Assert.False(window.IsInSizeMoveModalLoop);

        Assert.True(resizeCount >= 1, $"Expected live resize during modal loop, observed {resizeCount}.");
        Assert.True(modalTicks >= 3, $"Expected continuous ModalTickRequested callbacks during drag/resize, observed {modalTicks}.");

        // Stationary modal hold (mimicking holding Close/Max/Min/TitleBar without moving mouse while WM_TIMER is filtered out).
        // Wait for the expected wake count under a generous ceiling rather than asserting a rate over a fixed 140ms
        // window, which flakes when the full suite saturates the machine.
        var ticksBeforeHold = modalTicks;
        Assert.True(window.SimulateStationaryModalHold(durationMs: 5000, stopWhen: () => modalTicks - ticksBeforeHold >= 6));
        var holdTicks = modalTicks - ticksBeforeHold;
        Assert.True(holdTicks >= 6, $"Expected >= 6 inter-thread WM_APP_MODAL_TICK wakes during stationary hold, observed {holdTicks}.");
        Assert.False(window.IsInModalLoop);

        // Verify high-resolution frame pacer supports Uncapped and 240Hz smoothly.
        // Allow best-of-3 bursts so a single OS quantum preemption on shared 2-vCPU CI VMs does not cause a false stall failure.
        long uncappedMs = long.MaxValue;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            long paceTs = Stopwatch.GetTimestamp();
            window.WaitForFramePace(FramePaceMode.Uncapped, ref paceTs);
            var swUncapped = Stopwatch.StartNew();
            for (var i = 0; i < 10; i++)
            {
                window.WaitForFramePace(FramePaceMode.Uncapped, ref paceTs);
            }
            swUncapped.Stop();
            uncappedMs = Math.Min(uncappedMs, swUncapped.ElapsedMilliseconds);
            if (uncappedMs < 25)
            {
                break;
            }
        }
        Assert.True(uncappedMs < 25, $"Uncapped pacer unexpectedly stalled across 3 bursts: min={uncappedMs}ms");

        long pacer240Ms = long.MaxValue;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            long paceTs = Stopwatch.GetTimestamp();
            var sw240 = Stopwatch.StartNew();
            for (var i = 0; i < 6; i++)
            {
                window.WaitForFramePace(FramePaceMode.Fps240, ref paceTs);
            }
            sw240.Stop();
            pacer240Ms = sw240.ElapsedMilliseconds;
            if (pacer240Ms is >= 18 and < 120)
            {
                break;
            }
        }
        Assert.True(pacer240Ms is >= 18 and < 120,
            $"240Hz pacer elapsed {pacer240Ms}ms for 6 frames across 3 bursts (expected ~25ms).");
    }

    [Fact]
    public void Win32DirectCompositionSurface_ComputeBucketDimensions_ZeroRebuildInsideBucketAndShrinksOnlyOnExit()
    {
        // Startup / settled allocation (allowShrink: true) matches exact host dimensions (zero idle headroom waste)
        var (bw, bh, initChanged) = Win32DirectCompositionSurface.ComputeBucketDimensions(1280, 780, 0, 0, allowShrink: true);
        Assert.True(initChanged);
        Assert.Equal(1280, bw);
        Assert.Equal(780, bh);

        // Live drag shrinking and expanding within current backing size produces ZERO bucket changes
        var bucketChanges = 0;
        for (var step = 0; step < 24; step++)
        {
            var w = 1040 + (step * 10); // 1040..1270 <= 1280
            var h = 660 + (step * 5);   // 660..775 <= 780
            var (nextW, nextH, changed) = Win32DirectCompositionSurface.ComputeBucketDimensions(w, h, bw, bh, allowShrink: false);
            if (changed) bucketChanges++;
            bw = nextW;
            bh = nextH;
        }
        Assert.Equal(0, bucketChanges);
        Assert.Equal(1280, bw);
        Assert.Equal(780, bh);

        // Dragging past initial width/height triggers a single quantized bucket expansion (+256px headroom -> 2048x1280)
        var (growW, growH, grew) = Win32DirectCompositionSurface.ComputeBucketDimensions(1600, 900, bw, bh, allowShrink: false);
        Assert.True(grew);
        Assert.Equal(2048, growW);
        Assert.Equal(1280, growH);

        // Continued live dragging inside the expanded bucket produces ZERO additional rebuilds
        var (insideW, insideH, insideChanged) = Win32DirectCompositionSurface.ComputeBucketDimensions(1820, 1050, growW, growH, allowShrink: false);
        Assert.False(insideChanged);
        Assert.Equal(2048, insideW);
        Assert.Equal(1280, insideH);

        // Shrinking host well below bucket during live drag (allowShrink: false) must NOT shrink yet
        var (holdW, holdH, shrunkDuringDrag) = Win32DirectCompositionSurface.ComputeBucketDimensions(900, 540, growW, growH, allowShrink: false);
        Assert.False(shrunkDuringDrag);
        Assert.Equal(2048, holdW);
        Assert.Equal(1280, holdH);

        // On WM_EXITSIZEMOVE (allowShrink: true), immediately reclaims all headroom back to exact host dimensions
        var (shrunkW, shrunkH, shrunkOnExit) = Win32DirectCompositionSurface.ComputeBucketDimensions(900, 540, growW, growH, allowShrink: true);
        Assert.True(shrunkOnExit);
        Assert.Equal(900, shrunkW);
        Assert.Equal(540, shrunkH);

        // Minimize (0x0) reports zero bucket cleanly
        var (minW, minH, minChanged) = Win32DirectCompositionSurface.ComputeBucketDimensions(0, 0, shrunkW, shrunkH, allowShrink: false);
        Assert.True(minChanged);
        Assert.Equal(0, minW);
        Assert.Equal(0, minH);
    }

    [Fact]
    public void Win32NativeWindow_DirectCompositionSurface_UsesOversizedChildHwndWithZeroBucketRebuildsDuringLiveResize()
    {
        if (!OperatingSystem.IsWindows()) return;

        using var dcompWin = new Win32NativeWindow("WowUI DComp Regression", logicalWidth: 960, logicalHeight: 540, enableDirectComposition: true);
        Assert.True(dcompWin.IsDirectCompositionActive);
        Assert.NotEqual(0, dcompWin.PresentationHwnd);
        Assert.NotEqual(dcompWin.Hwnd, dcompWin.PresentationHwnd);
        // Idle startup matches exact physical dimensions (zero D3D11 + zero static swapchain headroom waste)
        Assert.Equal(dcompWin.PhysicalWidth, dcompWin.BackingPhysicalWidth);
        Assert.Equal(dcompWin.PhysicalHeight, dcompWin.BackingPhysicalHeight);

        var initialW = dcompWin.PhysicalWidth;
        var initialH = dcompWin.PhysicalHeight;

        // Live resize expanding past initial size grows once into a quantized bucket, then stabilizes for remaining steps
        _ = dcompWin.SendNativeMessage(0x0231, 0, 0); // WM_ENTERSIZEMOVE
        var bucketRebuilds = 0;
        var prevBucketW = dcompWin.BackingPhysicalWidth;
        var prevBucketH = dcompWin.BackingPhysicalHeight;
        try
        {
            for (var i = 0; i < 6; i++)
            {
                Assert.True(dcompWin.SetClientSize(900 + (i * 30), 500 + (i * 20)));
                _ = dcompWin.PollEvents();
                if (dcompWin.BackingPhysicalWidth != prevBucketW || dcompWin.BackingPhysicalHeight != prevBucketH)
                {
                    bucketRebuilds++;
                    prevBucketW = dcompWin.BackingPhysicalWidth;
                    prevBucketH = dcompWin.BackingPhysicalHeight;
                }
            }
            Assert.True(bucketRebuilds <= 1, $"Expected at most 1 quantized bucket grow during 6 drag steps, saw {bucketRebuilds}.");
            Assert.True(dcompWin.BackingPhysicalWidth >= dcompWin.PhysicalWidth);
            Assert.True(dcompWin.BackingPhysicalHeight >= dcompWin.PhysicalHeight);
            Assert.True(dcompWin.BackingPhysicalWidth > initialW || dcompWin.BackingPhysicalHeight > initialH);
        }
        finally
        {
            _ = dcompWin.SendNativeMessage(0x0232, 0, 0); // WM_EXITSIZEMOVE
        }

        // After WM_EXITSIZEMOVE, backing surface reclaims headroom and snaps back to exact host dimensions
        Assert.Equal(dcompWin.PhysicalWidth, dcompWin.BackingPhysicalWidth);
        Assert.Equal(dcompWin.PhysicalHeight, dcompWin.BackingPhysicalHeight);

        // Direct HWND fallback mode (enableDirectComposition: false) binds PresentationHwnd directly to Hwnd
        using var directWin = new Win32NativeWindow("WowUI Direct Fallback", logicalWidth: 640, logicalHeight: 400, enableDirectComposition: false);
        Assert.False(directWin.IsDirectCompositionActive);
        Assert.Equal(directWin.Hwnd, directWin.PresentationHwnd);
        Assert.Equal(directWin.PhysicalWidth, directWin.BackingPhysicalWidth);
        Assert.Equal(directWin.PhysicalHeight, directWin.BackingPhysicalHeight);
    }

    [Fact]
    public void ImpellerRenderBackend_SaveLayerAndDrawLayerWithBlurredShadows_SubmitCleanlyWithoutErrors()
    {
        using var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Auto, RenderExecutionMode.SingleThreaded);
        var dl = new DisplayList { ClearColorRgba = ColorRgba.FromHex("#141414").Packed };

        // Outer blurred shadow inside translucent SaveLayer
        dl.PushSaveLayer(new LayoutRect(0f, 0f, 220f, 220f), 0.5f);
        dl.DrawBoxShadow(new LayoutRect(40f, 40f, 100f, 100f), 14f, new BoxShadowEffect(0f, 10f, 24f, 2f, ColorRgba.FromHex("#1677FF").Packed, Inset: false));
        dl.PopSaveLayer();

        // Inset blurred shadow inside translucent SaveLayer
        dl.PushSaveLayer(new LayoutRect(240f, 0f, 160f, 160f), 0.5f);
        dl.DrawBoxShadow(new LayoutRect(260f, 20f, 100f, 100f), 14f, new BoxShadowEffect(0f, 6f, 16f, 2f, ColorRgba.FromHex("#000000").Packed, Inset: true));
        dl.PopSaveLayer();

        // RepaintBoundary DrawLayer with blurred shadow rendered at translucent opacity
        var layer = new DisplayList();
        layer.DrawBoxShadow(new LayoutRect(0f, 0f, 100f, 80f), 10f, new BoxShadowEffect(0f, 4f, 12f, 0f, ColorRgba.FromHex("#000000").Packed, Inset: false));
        layer.DrawRRect(new LayoutRect(0f, 0f, 100f, 80f), 10f, ColorRgba.FromHex("#1677FF").Packed);
        dl.RegisterLayer(77u, layer);
        dl.DrawLayer(new LayoutRect(420f, 20f, 100f, 80f), 77u, 1u, 0.55f);

        backend.SubmitFrame(dl, 640f, 400f, 1f);
        backend.Flush();

        Assert.Equal(1, backend.SubmittedFrames);
        Assert.Equal(1, backend.CompletedFrames);
    }
}

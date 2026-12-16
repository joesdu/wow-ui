using System.Numerics;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Xunit;
using Xunit.Abstractions;

namespace WowUI.Tests;

public sealed class StyleAnimationTests
{
    private sealed class DeterministicTimeProvider : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public void AdvanceMs(double milliseconds)
            => _ticks += (long)Math.Round(milliseconds * TimeSpan.TicksPerMillisecond);
    }

    private sealed class CountingBackend : IRenderBackend
    {
        public int Submissions { get; private set; }
        public int LastDrawCommands { get; private set; }
        public string BackendName => nameof(CountingBackend);
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;

        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
        {
            Submissions++;
            LastDrawCommands = displayList.CommandCount;
        }

        public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
        public void Dispose() { }
    }

    [Fact]
    public void CssEasing_PresetsCubicBezierOvershootAndSteps_EvaluateAccurately()
    {
        // Linear
        Assert.Equal(0f, CssEasing.Linear.Evaluate(0f), precision: 5);
        Assert.Equal(0.37f, CssEasing.Linear.Evaluate(0.37f), precision: 5);
        Assert.Equal(1f, CssEasing.Linear.Evaluate(1f), precision: 5);

        // Standard CSS ease (0.25, 0.1, 0.25, 1.0): rises faster than linear near midpoint (~0.802 at t=0.5)
        var easeMid = CssEasing.Ease.Evaluate(0.5f);
        Assert.InRange(easeMid, 0.79f, 0.815f);
        Assert.Equal(0f, CssEasing.Ease.Evaluate(0f), precision: 5);
        Assert.Equal(1f, CssEasing.Ease.Evaluate(1f), precision: 5);

        // EaseIn starts slow (< 0.5 at t=0.5); EaseOut starts fast (> 0.5 at t=0.5); EaseInOut is symmetric (0.5 at t=0.5)
        Assert.True(CssEasing.EaseIn.Evaluate(0.5f) < 0.35f);
        Assert.True(CssEasing.EaseOut.Evaluate(0.5f) > 0.65f);
        Assert.InRange(CssEasing.EaseInOut.Evaluate(0.5f), 0.499f, 0.501f);

        // AntD MotionEaseInOut (0.645, 0.045, 0.355, 1.0): at u=0.5, Bx(0.5)=0.5 and By(0.5)=0.375*(0.045+1.0)+0.125=0.516875
        Assert.InRange(CssEasing.MotionEaseInOut.Evaluate(0.5f), 0.516f, 0.5175f);
        Assert.True(CssEasing.MotionEaseInOut.Evaluate(0.25f) < 0.12f);
        Assert.True(CssEasing.MotionEaseInOut.Evaluate(0.75f) > 0.88f);

        // AntD MotionEaseOutBack (0.12, 0.4, 0.29, 1.46) cleanly overshoots > 1.0 without clamping!
        var outBackPeak = CssEasing.MotionEaseOutBack.Evaluate(0.55f);
        Assert.True(outBackPeak > 1.04f, $"Expected MotionEaseOutBack overshoot > 1.04 at t=0.55, got {outBackPeak}.");
        Assert.Equal(1f, CssEasing.MotionEaseOutBack.Evaluate(1f), precision: 5);

        // AntD MotionEaseInBack (0.71, -0.46, 0.88, 0.6) cleanly anticipates < 0.0 without clamping!
        var inBackDip = CssEasing.MotionEaseInBack.Evaluate(0.35f);
        Assert.True(inBackDip < -0.05f, $"Expected MotionEaseInBack anticipation < -0.05 at t=0.35, got {inBackDip}.");

        // Zero-slope endpoint cubic bezier curves exercise bisection fallback cleanly (no NaN/divergence)
        var steepOut = CssEasing.CubicBezier(0f, 0f, 0f, 1f);
        var steepIn = CssEasing.CubicBezier(1f, 0f, 1f, 1f);
        Assert.True(float.IsFinite(steepOut.Evaluate(0.01f)) && steepOut.Evaluate(0.01f) > 0.1f);
        Assert.True(float.IsFinite(steepIn.Evaluate(0.99f)) && steepIn.Evaluate(0.99f) < 0.9f);

        // Steps(4, jumpStart: false) -> 0, 0, 0.25, 0.5, 0.75, 1.0
        var stepsEnd = CssEasing.Steps(4, jumpStart: false);
        Assert.Equal(0f, stepsEnd.Evaluate(0f), precision: 5);
        Assert.Equal(0f, stepsEnd.Evaluate(0.24f), precision: 5);
        Assert.Equal(0.25f, stepsEnd.Evaluate(0.25f), precision: 5);
        Assert.Equal(0.50f, stepsEnd.Evaluate(0.50f), precision: 5);
        Assert.Equal(0.75f, stepsEnd.Evaluate(0.99f), precision: 5);
        Assert.Equal(1f, stepsEnd.Evaluate(1f), precision: 5);

        // Steps(4, jumpStart: true) -> 0.25 at t=0 (0 when beforeFlag=true), 0.50 at t=0.25, 1.0 at t=0.75
        var stepsStart = CssEasing.Steps(4, jumpStart: true);
        Assert.Equal(0f, stepsStart.Evaluate(0f, beforeFlag: true), precision: 5);
        Assert.Equal(0.25f, stepsStart.Evaluate(0f), precision: 5);
        Assert.Equal(0.25f, stepsStart.Evaluate(0.24f), precision: 5);
        Assert.Equal(0.50f, stepsStart.Evaluate(0.25f), precision: 5);
        Assert.Equal(1f, stepsStart.Evaluate(0.75f), precision: 5);
        Assert.Equal(1f, stepsStart.Evaluate(1f), precision: 5);
    }

    [Fact]
    public void CssEasing_TryParse_ParsesValidAndRejectsInvalid()
    {
        Assert.True(CssEasing.TryParse("linear", out var lin));
        Assert.Equal(CssEasing.Linear, lin);

        Assert.True(CssEasing.TryParse("EASE", out var ease));
        Assert.Equal(CssEasing.Ease, ease);

        Assert.True(CssEasing.TryParse("ease-in-out", out var eio));
        Assert.Equal(CssEasing.EaseInOut, eio);

        Assert.True(CssEasing.TryParse("cubic-bezier(0.12, 0.4, 0.29, 1.46)", out var outBack));
        Assert.Equal(CssEasing.MotionEaseOutBack, outBack);

        Assert.True(CssEasing.TryParse("steps(5, start)", out var stepStart));
        Assert.Equal(CssEasing.Steps(5, jumpStart: true), stepStart);

        Assert.True(CssEasing.TryParse("steps(4, jump-end)", out var stepEnd));
        Assert.Equal(CssEasing.Steps(4, jumpStart: false), stepEnd);

        Assert.True(CssEasing.TryParse("steps(3, jump-none)", out var stepNone));
        Assert.Equal(0f, stepNone.Evaluate(0.1f), precision: 5);
        Assert.Equal(0.5f, stepNone.Evaluate(0.4f), precision: 5);
        Assert.Equal(1f, stepNone.Evaluate(0.8f), precision: 5);

        Assert.True(CssEasing.TryParse("step-start", out var ss));
        Assert.Equal(CssEasing.StepStart, ss);

        // Invalid syntax / out-of-range x1/x2 / invalid step counts
        Assert.False(CssEasing.TryParse("", out _));
        Assert.False(CssEasing.TryParse("cubic-bezier(-0.1, 0, 0.5, 1)", out _));
        Assert.False(CssEasing.TryParse("cubic-bezier(0.1, 0, 1.2, 1)", out _));
        Assert.False(CssEasing.TryParse("cubic-bezier(0.1, 0, 0.5)", out _));
        Assert.False(CssEasing.TryParse("steps(0, end)", out _));
        Assert.False(CssEasing.TryParse("steps(1, jump-none)", out _));
        Assert.False(CssEasing.TryParse("spring(100, 10)", out _));
    }

    [Fact]
    public void CssTransitionParser_ParsesComplexCommaSeparatedList_AndRejectsMalformed()
    {
        const string css = "background 150ms ease, transform 180ms cubic-bezier(0.2, 0, 0, 1), opacity 200ms 50ms linear";
        Assert.True(CssTransitionParser.TryParseList(css, out var list));
        Assert.Equal(3, list.Length);

        Assert.Equal(AnimatableProperty.Background, list[0].Property);
        Assert.Equal(150f, list[0].DurationMs);
        Assert.Equal(0f, list[0].DelayMs);
        Assert.Equal(CssEasing.Ease, list[0].Easing);

        Assert.Equal(AnimatableProperty.Transform, list[1].Property);
        Assert.Equal(180f, list[1].DurationMs);
        Assert.Equal(0f, list[1].DelayMs);
        Assert.Equal(CssEasing.CubicBezier(0.2f, 0f, 0f, 1f), list[1].Easing);

        Assert.Equal(AnimatableProperty.Opacity, list[2].Property);
        Assert.Equal(200f, list[2].DurationMs);
        Assert.Equal(50f, list[2].DelayMs);
        Assert.Equal(CssEasing.Linear, list[2].Easing);

        // Seconds, negative delay, implicit "all", and "none"
        Assert.True(CssTransitionParser.TryParseList("0.25s -50ms ease-out", out var implicitAll));
        Assert.Single(implicitAll);
        Assert.Equal(AnimatableProperty.All, implicitAll[0].Property);
        Assert.Equal(250f, implicitAll[0].DurationMs);
        Assert.Equal(-50f, implicitAll[0].DelayMs);
        Assert.Equal(CssEasing.EaseOut, implicitAll[0].Easing);

        Assert.True(CssTransitionParser.TryParseList("none", out var noneList));
        Assert.Empty(noneList);

        // Invalid lists
        Assert.False(CssTransitionParser.TryParseList("", out _));
        Assert.False(CssTransitionParser.TryParseList("opacity -100ms linear", out _));
        Assert.False(CssTransitionParser.TryParseList("opacity 100ms 20ms 30ms", out _));
        Assert.False(CssTransitionParser.TryParseList("unknown-prop 100ms", out _));
        Assert.False(CssTransitionParser.TryParseList("opacity 100ms,", out _));
        Assert.False(CssTransitionParser.TryParseList("transform 100ms cubic-bezier(0.2, 0, 0, 1", out _));
    }

    [Fact]
    public void Transition_DelayMidFlightRetargetingAndCompletion_AreDeterministic()
    {
        var arena = new NodeArena(16);
        var node = arena.CreateNode(ElementTag.Div, "Box");
        arena.GetVisualStyle(node).Opacity = 0f;
        arena.ClearDirty(node, DirtyFlags.All);

        var anim = new AnimationController();

        // 1. Delay holds initial value until delay elapses
        Assert.True(anim.StartTransition(arena, node, AnimatableProperty.Opacity, from: 0f, to: 1f, durationMs: 200f, easing: CssEasing.Linear, delayMs: 50f));
        Assert.True(anim.HasActiveAnimations);
        Assert.Equal(0f, arena.GetVisualStyle(node).Opacity, precision: 5);

        anim.Advance(arena, 25.0);
        Assert.Equal(0f, arena.GetVisualStyle(node).Opacity, precision: 5);
        Assert.True(anim.HasActiveAnimations);

        anim.Advance(arena, 25.0); // elapsed=50ms -> active=0ms
        Assert.Equal(0f, arena.GetVisualStyle(node).Opacity, precision: 5);

        anim.Advance(arena, 100.0); // elapsed=150ms -> active=100ms -> 0.5
        Assert.Equal(0.5f, arena.GetVisualStyle(node).Opacity, precision: 5);

        // 2. Mid-flight retargeting: interrupt toward 0.2 over 100ms -> starts smoothly from 0.5 (no jump to 1.0 or 0.0!)
        Assert.True(anim.StartTransition(arena, node, AnimatableProperty.Opacity, from: 1f, to: 0.2f, durationMs: 100f, easing: CssEasing.Linear));
        Assert.Equal(0.5f, arena.GetVisualStyle(node).Opacity, precision: 5);

        anim.Advance(arena, 50.0); // halfway between 0.5 and 0.2 => 0.35
        Assert.Equal(0.35f, arena.GetVisualStyle(node).Opacity, precision: 5);
        Assert.True(anim.HasActiveAnimations);

        var endStats = anim.Advance(arena, 50.0); // reaches exact 0.2 and finishes
        Assert.Equal(0.2f, arena.GetVisualStyle(node).Opacity, precision: 5);
        Assert.False(anim.HasActiveAnimations);
        Assert.Equal(1, endStats.CompletedCount);
        Assert.Equal(0, endStats.TotalActive);
    }

    [Fact]
    public void DeclarativeStyleSheetTransitions_DriveHoverAndRetargetWithoutClobbering()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var btn = arena.CreateNode(ElementTag.Button, "Btn");
        var clsBtn = CssAtomRegistry.Intern("m210-btn");
        var clsExtra = CssAtomRegistry.Intern("m210-extra");
        arena.ToggleClass(btn, clsBtn, true);
        arena.AppendChild(root, btn);

        var baseBg = ColorRgba.FromHex("#000000");
        var hoverBg = ColorRgba.FromHex("#FFFFFF");

        var sheet = new StyleSheetBuilder(scopeId: 0);
        sheet.Rule(clsBtn)
            .Background(baseBg)
            .Opacity(1f)
            .Transition("background 200ms linear, opacity 200ms linear")
            .When(ElementStateFlags.Hover, r => r.Background(hoverBg).Opacity(0.5f));
        var resolved = sheet.Build();

        var anim = new AnimationController();
        anim.AttachToArena(arena);

        // Initial resolve snaps cleanly without starting transitions from default transparent
        StyleResolver.ApplyStyleSheet(arena, btn, resolved);
        Assert.False(anim.HasActiveAnimations);
        Assert.Equal(baseBg.Packed, arena.GetVisualStyle(btn).BackgroundRgba);
        Assert.Equal(1f, arena.GetVisualStyle(btn).Opacity, precision: 5);

        // Hover ON -> starts background + opacity transitions
        arena.SetStateFlag(btn, ElementStateFlags.Hover, true);
        StyleResolver.ApplyStyleSheet(arena, btn, resolved);
        Assert.True(anim.HasActiveAnimations);
        Assert.Equal(2, anim.ActiveTransitionCount);
        Assert.Equal(baseBg.Packed, arena.GetVisualStyle(btn).BackgroundRgba);

        // Advance halfway (100ms): bg = (128,128,128), opacity = 0.75
        anim.Advance(arena, 100.0);
        var midBg = ColorRgba.FromPacked(arena.GetVisualStyle(btn).BackgroundRgba);
        Assert.InRange(midBg.R, (byte)126, (byte)129);
        Assert.Equal(0.75f, arena.GetVisualStyle(btn).Opacity, precision: 4);

        // Unrelated class toggle + style resolve while still hovered MUST NOT clobber in-flight values
        arena.ToggleClass(btn, clsExtra, true);
        StyleResolver.ApplyStyleSheet(arena, btn, resolved);
        Assert.Equal(midBg.Packed, arena.GetVisualStyle(btn).BackgroundRgba);
        Assert.Equal(0.75f, arena.GetVisualStyle(btn).Opacity, precision: 4);

        // Hover OFF mid-flight -> smoothly retargets from 0.75 back to 1.0 (NOT jumping to 0.5!)
        arena.SetStateFlag(btn, ElementStateFlags.Hover, false);
        StyleResolver.ApplyStyleSheet(arena, btn, resolved);
        Assert.Equal(0.75f, arena.GetVisualStyle(btn).Opacity, precision: 4);

        anim.Advance(arena, 100.0); // halfway from 0.75 -> 1.0 => 0.875
        Assert.Equal(0.875f, arena.GetVisualStyle(btn).Opacity, precision: 4);

        anim.Advance(arena, 100.0); // finishes at exact base values
        Assert.Equal(1f, arena.GetVisualStyle(btn).Opacity, precision: 5);
        Assert.Equal(baseBg.Packed, arena.GetVisualStyle(btn).BackgroundRgba);
        Assert.False(anim.HasActiveAnimations);
    }

    [Fact]
    public void Keyframes_MultiStopAlternateIterationsFillModesAndMotionOffSnap()
    {
        var arena = new NodeArena(16);
        var node = arena.CreateNode(ElementTag.Div, "AnimTarget");
        arena.GetVisualStyle(node).Opacity = 0.2f;
        arena.GetVisualStyle(node).TranslateX = 10f;

        var anim = new AnimationController();
        var kf = new KeyframeAnimation(
            "slideFade",
            [
                new KeyframeStop(0f) { Opacity = 0.4f, TranslateX = 0f },
                new KeyframeStop(0.5f) { Opacity = 1.0f },
                new KeyframeStop(1f) { Opacity = 0.6f, TranslateX = 100f }
            ]);
        anim.Registry.Register(kf);
        Assert.Equal(StyleChangeImpact.CompositorOnly, kf.Impact);

        // 1. Alternate + 2 iterations + Delay + FillMode.Both
        var spec = new AnimationSpec(
            name: "slideFade",
            durationMs: 200f,
            delayMs: 50f,
            easing: CssEasing.Linear,
            iterationCount: 2f,
            direction: AnimationDirection.Alternate,
            fillMode: AnimationFillMode.Both);

        Assert.True(anim.StartAnimation(arena, node, spec));
        // FillMode.Both applies 0% stop immediately during delay!
        Assert.Equal(0.4f, arena.GetVisualStyle(node).Opacity, precision: 4);
        Assert.Equal(0f, arena.GetVisualStyle(node).TranslateX, precision: 4);

        // Advance past delay (50ms) + 50ms into iter 0 (progress = 0.25):
        // Opacity: 0% (0.4) -> 50% (1.0), halfway = 0.7; TranslateX: 0% (0) -> 100% (100), quarter = 25
        anim.Advance(arena, 100.0);
        Assert.Equal(0.7f, arena.GetVisualStyle(node).Opacity, precision: 4);
        Assert.Equal(25f, arena.GetVisualStyle(node).TranslateX, precision: 4);

        // Advance to 150ms of iter 0 (progress = 0.75):
        // Opacity: 50% (1.0) -> 100% (0.6), halfway = 0.8; TranslateX = 75
        anim.Advance(arena, 100.0);
        Assert.Equal(0.8f, arena.GetVisualStyle(node).Opacity, precision: 4);
        Assert.Equal(75f, arena.GetVisualStyle(node).TranslateX, precision: 4);

        // Advance to iter 1 (reversed!), 50ms into iter 1 => directedProgress = 1.0 - 0.25 = 0.75
        anim.Advance(arena, 100.0);
        Assert.Equal(0.8f, arena.GetVisualStyle(node).Opacity, precision: 4);
        Assert.Equal(75f, arena.GetVisualStyle(node).TranslateX, precision: 4);

        // Advance to completion (elapsed = 450ms): iter 1 reversed ends at 0% stop, held by FillMode.Both!
        anim.Advance(arena, 150.0);
        Assert.False(anim.HasActiveAnimations);
        Assert.Equal(0.4f, arena.GetVisualStyle(node).Opacity, precision: 4);
        Assert.Equal(0f, arena.GetVisualStyle(node).TranslateX, precision: 4);

        // 2. FillMode.None reverts to captured base values on completion (and does not apply during delay)
        arena.GetVisualStyle(node).Opacity = 0.2f;
        arena.GetVisualStyle(node).TranslateX = 10f;
        var noneSpec = new AnimationSpec("slideFade", durationMs: 100f, delayMs: 40f, easing: CssEasing.Linear, iterationCount: 1f, fillMode: AnimationFillMode.None);
        Assert.True(anim.StartAnimation(arena, node, noneSpec));
        // During delay: base values untouched!
        Assert.Equal(0.2f, arena.GetVisualStyle(node).Opacity, precision: 4);
        Assert.Equal(10f, arena.GetVisualStyle(node).TranslateX, precision: 4);
        anim.Advance(arena, 90.0); // 50ms active => progress 0.5
        Assert.Equal(1.0f, arena.GetVisualStyle(node).Opacity, precision: 4);
        Assert.Equal(50f, arena.GetVisualStyle(node).TranslateX, precision: 4);
        anim.Advance(arena, 50.0); // complete => reverts to base (0.2, 10)!
        Assert.False(anim.HasActiveAnimations);
        Assert.Equal(0.2f, arena.GetVisualStyle(node).Opacity, precision: 4);
        Assert.Equal(10f, arena.GetVisualStyle(node).TranslateX, precision: 4);

        // 3. Global motion-off switch (MotionEnabled = false / SeedToken.Motion = false) snaps immediately in 0 frames!
        var noMotionTheme = ThemeEngine.Resolve(new ThemeConfig { Token = new SeedTokenPatch { Motion = false } });
        anim.ApplyThemeMotion(in noMotionTheme);
        Assert.False(anim.MotionEnabled);

        var forwardsSpec = new AnimationSpec("slideFade", durationMs: 300f, easing: CssEasing.Ease, iterationCount: 1f, fillMode: AnimationFillMode.Forwards);
        Assert.False(anim.StartAnimation(arena, node, forwardsSpec));
        Assert.False(anim.HasActiveAnimations);
        Assert.Equal(0.6f, arena.GetVisualStyle(node).Opacity, precision: 4);
        Assert.Equal(100f, arena.GetVisualStyle(node).TranslateX, precision: 4);

        Assert.False(anim.StartTransition(arena, node, AnimatableProperty.TranslateX, from: 0f, to: 250f, durationMs: 500f, delayMs: 100f));
        Assert.False(anim.HasActiveAnimations);
        Assert.Equal(250f, arena.GetVisualStyle(node).TranslateX, precision: 4);
    }

    [Fact]
    public void CompositorOnlyAnimation_OnRepaintBoundary_ZeroLayoutZeroCacheMissAndReturnsToIdle()
    {
        var arena = new NodeArena(32);
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new CountingBackend();
        var animations = new AnimationController();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend, animations: animations);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var card = arena.CreateNode(ElementTag.Div, "CachedAnimatedCard");
        arena.SetBoundaries(card, NodeBoundaryFlags.RepaintBoundary);
        arena.GetLayoutSpec(card) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            Width = 200f,
            HasExplicitHeight = true,
            Height = 100f
        };
        arena.GetVisualStyle(card).BackgroundRgba = ColorRgba.FromHex("#1677FF").Packed;
        arena.AppendChild(root, card);

        var label = arena.CreateNode(ElementTag.Text, "CardLabel");
        arena.SetText(label, "Cached Layer Content");
        arena.AppendChild(card, label);

        // Frame 1: initial layout + initial RepaintBoundary recording
        var frame1 = pipeline.TickFrame(root, 800f, 600f, 1f, deltaMs: 0.0);
        Assert.False(frame1.Skipped);
        Assert.True(frame1.NodesLaidOut > 0);
        Assert.Equal(1, pipeline.GetBoundaryRecordCount(card));
        Assert.Equal(1, pipeline.RepaintBoundaryCacheMisses);
        Assert.Equal(0, pipeline.RepaintBoundaryCacheHits);

        // Idle when no animation running
        Assert.False(pipeline.HasActiveAnimations);
        Assert.False(pipeline.NeedsFrame(root, 800f, 600f));
        Assert.True(pipeline.TickFrame(root, 800f, 600f, 1f, deltaMs: 16.0).Skipped);

        // Start CompositorOnly @keyframes (TranslateX + ScaleX + ScaleY + RotationDeg + Opacity)
        var pulse = new KeyframeAnimation(
            "compositorPulse",
            [
                new KeyframeStop(0f) { TranslateX = 0f, ScaleX = 1f, ScaleY = 1f, RotationDeg = 0f, Opacity = 1f },
                new KeyframeStop(0.5f) { TranslateX = 40f, ScaleX = 1.15f, ScaleY = 1.15f, RotationDeg = 12f, Opacity = 0.7f },
                new KeyframeStop(1f) { TranslateX = 0f, ScaleX = 1f, ScaleY = 1f, RotationDeg = 0f, Opacity = 1f }
            ]);
        animations.Registry.Register(pulse);
        Assert.True(animations.StartAnimation(arena, card, new AnimationSpec("compositorPulse", durationMs: 200f, easing: CssEasing.Linear, fillMode: AnimationFillMode.Forwards)));
        Assert.True(pipeline.HasActiveAnimations);
        Assert.True(pipeline.NeedsFrame(root, 800f, 600f));

        // 10 deterministic frames x 20ms = 200ms
        var missesBefore = pipeline.RepaintBoundaryCacheMisses;
        var hitsBefore = pipeline.RepaintBoundaryCacheHits;
        var sawNonIdentityMatrix = false;

        for (var i = 1; i <= 10; i++)
        {
            var m = pipeline.TickFrame(root, 800f, 600f, 1f, deltaMs: 20.0);
            Assert.False(m.Skipped);
            Assert.Equal(0, m.NodesLaidOut); // ZERO relayout!
            Assert.Equal(missesBefore, pipeline.RepaintBoundaryCacheMisses); // ZERO RepaintBoundary re-records!
            Assert.Equal(1, pipeline.GetBoundaryRecordCount(card));

            if (i == 5)
            {
                Assert.Equal(40f, arena.GetVisualStyle(card).TranslateX, precision: 3);
                Assert.Equal(0.7f, arena.GetVisualStyle(card).Opacity, precision: 3);
                var tr = pipeline.GetNodeTransform(card);
                Assert.True(tr.HasValue);
                Assert.NotEqual(Matrix3x2.Identity, tr.Value.Matrix);
                sawNonIdentityMatrix = true;
            }
        }

        Assert.True(sawNonIdentityMatrix);
        Assert.Equal(10, pipeline.RepaintBoundaryCacheHits - hitsBefore);
        Assert.Null(pipeline.GetNodeTransform(card)); // Returned cleanly to identity

        // The exact instant the animation completes -> 0% idle CPU!
        Assert.False(pipeline.HasActiveAnimations);
        Assert.False(pipeline.NeedsFrame(root, 800f, 600f));
        var idleAfter = pipeline.TickFrame(root, 800f, 600f, 1f, deltaMs: 16.0);
        Assert.True(idleAfter.Skipped);
    }

    [Fact]
    public void PaintOnlyColorAndRadiusTransition_SkipsLayoutCompletely_WithControllableTimeProvider()
    {
        var arena = new NodeArena(16);
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new CountingBackend();
        var clock = new DeterministicTimeProvider();
        var animations = new AnimationController();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend, animations: animations)
        {
            AnimationClock = clock
        };

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var box = arena.CreateNode(ElementTag.Div, "Box");
        arena.GetLayoutSpec(box) = new NodeLayoutSpec { HasExplicitWidth = true, Width = 180f, HasExplicitHeight = true, Height = 64f };
        arena.GetVisualStyle(box).BackgroundRgba = ColorRgba.FromHex("#000000").Packed;
        arena.GetVisualStyle(box).BorderRadius = 4f;
        arena.AppendChild(root, box);

        // Initial layout frame
        var f1 = pipeline.TickFrame(root, 640f, 480f);
        Assert.False(f1.Skipped);
        Assert.True(f1.NodesLaidOut > 0);

        Assert.True(animations.StartTransition(arena, box, AnimatableProperty.Background, ColorRgba.FromHex("#FFFFFF"), 200f, CssEasing.Linear));
        Assert.True(animations.StartTransition(arena, box, AnimatableProperty.BorderRadius, 24f, 200f, CssEasing.Linear));

        // Advance controllable clock by 100ms -> midpoint, ZERO layout!
        clock.AdvanceMs(100.0);
        var mid = pipeline.TickFrame(root, 640f, 480f);
        Assert.False(mid.Skipped);
        Assert.Equal(0, mid.NodesLaidOut);
        var midBg = ColorRgba.FromPacked(arena.GetVisualStyle(box).BackgroundRgba);
        Assert.InRange(midBg.R, (byte)126, (byte)129);
        Assert.Equal(14f, arena.GetVisualStyle(box).BorderRadius, precision: 3);

        // Advance controllable clock by 100ms -> completion, ZERO layout!
        clock.AdvanceMs(100.0);
        var end = pipeline.TickFrame(root, 640f, 480f);
        Assert.False(end.Skipped);
        Assert.Equal(0, end.NodesLaidOut);
        Assert.Equal(ColorRgba.FromHex("#FFFFFF").Packed, arena.GetVisualStyle(box).BackgroundRgba);
        Assert.Equal(24f, arena.GetVisualStyle(box).BorderRadius, precision: 3);
        Assert.False(pipeline.HasActiveAnimations);

        // Next tick skips cleanly
        clock.AdvanceMs(16.0);
        Assert.True(pipeline.TickFrame(root, 640f, 480f).Skipped);
    }

    [Fact]
    public void ThemeSwitchCoordinator_D04_InstantDefaultVsOptInSmoothPaintOnlyTransition()
    {
        var arena = new NodeArena(32);
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new CountingBackend();
        var animations = new AnimationController();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend, animations: animations);
        var cache = new StyleSheetCache();
        var coordinator = new ThemeSwitchCoordinator();

        var key = ComponentStyleKey.Register("M210D04Card");
        var clsCard = CssAtomRegistry.Intern("m210-d04-card");
        var clsText = CssAtomRegistry.Intern("m210-d04-text");

        coordinator.RegisterComponentType(key, (in AliasToken t) =>
        {
            var css = new StyleSheetBuilder(key.ScopeId);
            css.Rule(clsCard)
                .Width(260f)
                .Height(100f)
                .Background(t.ColorBgContainer)
                .Border(1f, t.ColorBorder)
                .Color(t.ColorText);
            css.Rule(clsText).Color(t.ColorTextSecondary);
            return css.Build();
        });
        coordinator.MountComponentType(key);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var card = arena.CreateNode(ElementTag.Div, "Card");
        var text = arena.CreateNode(ElementTag.Text, "Label");
        StyleResolver.SetNodeScope(arena, card, key.ScopeId);
        StyleResolver.SetNodeScope(arena, text, key.ScopeId);
        arena.ToggleClass(card, clsCard, true);
        arena.ToggleClass(text, clsText, true);
        arena.SetText(text, "Theme D-04");
        arena.AppendChild(root, card);
        arena.AppendChild(card, text);

        var light = ThemeEngine.Resolve();
        var dark = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        var darkNoMotion = ThemeEngine.Resolve(new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Dark],
            Token = new SeedTokenPatch { Motion = false }
        });

        // 1. Default SwitchTheme is instant single-frame (0 active animations)
        var sLight = coordinator.SwitchTheme(arena, root, in light, cache);
        Assert.False(animations.HasActiveAnimations);
        Assert.Equal(light.Alias.ColorBgContainer.Packed, arena.GetVisualStyle(card).BackgroundRgba);
        Assert.False(pipeline.TickFrame(root, 640f, 480f, 1f, 0.0).Skipped);

        // 2. Opt-in smooth PaintOnly transition Light -> Dark (200ms linear)
        var sDark = coordinator.SwitchTheme(
            arena, root, in dark, cache, animations,
            ThemeTransitionOptions.Smooth(durationMs: 200f, easing: CssEasing.Linear));
        Assert.False(sDark.LayoutRequired);
        Assert.Equal(StyleChangeImpact.PaintOnly, sDark.Impact);
        Assert.True(animations.HasActiveAnimations);
        // Starts seamlessly from Light color (no 1-frame flash!)
        Assert.Equal(light.Alias.ColorBgContainer.Packed, arena.GetVisualStyle(card).BackgroundRgba);

        // Midpoint at 100ms: smooth intermediate RGB & ZERO relayout!
        var midFrame = pipeline.TickFrame(root, 640f, 480f, 1f, deltaMs: 100.0);
        Assert.False(midFrame.Skipped);
        Assert.Equal(0, midFrame.NodesLaidOut);
        var midBg = ColorRgba.FromPacked(arena.GetVisualStyle(card).BackgroundRgba);
        Assert.InRange(midBg.R, (byte)130, (byte)145); // Midpoint between #FFFFFF (255) and #141414 (20) is ~138

        // Mid-flight reversal back to Light starts from midpoint (138), NOT jumping to Dark (20)!
        _ = coordinator.SwitchTheme(
            arena, root, in light, cache, animations,
            ThemeTransitionOptions.Smooth(durationMs: 200f, easing: CssEasing.Linear));
        Assert.Equal(midBg.Packed, arena.GetVisualStyle(card).BackgroundRgba);

        var revEnd = pipeline.TickFrame(root, 640f, 480f, 1f, deltaMs: 200.0);
        Assert.False(revEnd.Skipped);
        Assert.Equal(0, revEnd.NodesLaidOut);
        Assert.Equal(light.Alias.ColorBgContainer.Packed, arena.GetVisualStyle(card).BackgroundRgba);
        Assert.False(pipeline.HasActiveAnimations);
        Assert.True(pipeline.TickFrame(root, 640f, 480f, 1f, deltaMs: 16.0).Skipped);

        // 3. RespectSeedMotion=true with SeedToken.Motion=false snaps instantaneously in 0 frames
        _ = coordinator.SwitchTheme(
            arena, root, in darkNoMotion, cache, animations,
            ThemeTransitionOptions.Smooth(durationMs: 200f, easing: CssEasing.Ease, respectSeedMotion: true));
        Assert.False(animations.HasActiveAnimations);
        Assert.Equal(darkNoMotion.Alias.ColorBgContainer.Packed, arena.GetVisualStyle(card).BackgroundRgba);

        // 4. Disabled option snaps instantaneously and cancels any active color transitions
        _ = coordinator.SwitchTheme(
            arena, root, in light, cache, animations,
            ThemeTransitionOptions.Smooth(durationMs: 200f, easing: CssEasing.Linear));
        Assert.True(animations.HasActiveAnimations);
        _ = coordinator.SwitchTheme(
            arena, root, in dark, cache, animations,
            ThemeTransitionOptions.Disabled);
        Assert.False(animations.HasActiveAnimations);
        Assert.Equal(dark.Alias.ColorBgContainer.Packed, arena.GetVisualStyle(card).BackgroundRgba);
    }

    [Fact]
    public void DeadNodeAutoCleanup_PrunesDestroyedAndRecycledSlotsSafely()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var ephemeral = arena.CreateNode(ElementTag.Div, "Ephemeral");
        arena.AppendChild(root, ephemeral);

        var anim = new AnimationController();
        var infiniteKf = new KeyframeAnimation(
            "spinForever",
            [
                new KeyframeStop(0f) { RotationDeg = 0f, Opacity = 0.5f },
                new KeyframeStop(1f) { RotationDeg = 360f, Opacity = 1f }
            ]);
        anim.Registry.Register(infiniteKf);

        Assert.True(anim.StartTransition(arena, ephemeral, AnimatableProperty.Opacity, 0f, 1f, 500f));
        Assert.True(anim.StartAnimation(arena, ephemeral, new AnimationSpec("spinForever", 1000f, iterationCount: float.PositiveInfinity)));
        Assert.True(anim.HasActiveAnimations);
        Assert.Equal(1, anim.ActiveTransitionCount);
        Assert.Equal(1, anim.ActiveKeyframeCount);

        // Destroy node and immediately recycle its slot with a brand-new node!
        arena.DestroySubtree(ephemeral);
        var recycled = arena.CreateNode(ElementTag.Div, "Recycled");
        arena.GetVisualStyle(recycled).Opacity = 0.88f;
        arena.AppendChild(root, recycled);
        Assert.Equal(ephemeral.Index, recycled.Index);
        Assert.NotEqual(ephemeral.Generation, recycled.Generation);

        // Advance prunes dead transition + dead keyframe cleanly and NEVER mutates the recycled node!
        var stats = anim.Advance(arena, 16.0);
        Assert.Equal(2, stats.PrunedDeadNodes);
        Assert.False(anim.HasActiveAnimations);
        Assert.Equal(0, anim.ActiveTransitionCount);
        Assert.Equal(0, anim.ActiveKeyframeCount);
        Assert.Equal(0.88f, arena.GetVisualStyle(recycled).Opacity, precision: 5);
        Assert.Equal(NodeCompositorTransform.Identity, StyleResolver.GetCompositorTransform(arena, recycled));
    }

    [Fact]
    public void LayoutAffectingTransitions_MarkLayoutAndPaintDirtyAndDriveFlexLayout()
    {
        var arena = new NodeArena(16);
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new CountingBackend();
        var anim = new AnimationController();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend, animations: anim);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var box = arena.CreateNode(ElementTag.Div, "Resizable");
        arena.GetLayoutSpec(box) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            Width = 100f,
            HasExplicitHeight = true,
            Height = 40f,
            Padding = EdgeInsets.All(4f),
            Margin = EdgeInsets.All(0f)
        };
        arena.GetVisualStyle(box).FontSize = 14f;
        arena.AppendChild(root, box);

        Assert.False(pipeline.TickFrame(root, 600f, 400f, 1f, 0.0).Skipped);
        Assert.Equal(100f, arena.GetBoxModel(box).BorderBox.Width, precision: 2);
        Assert.Equal(40f, arena.GetBoxModel(box).BorderBox.Height, precision: 2);

        Assert.True(anim.StartTransition(arena, box, AnimatableProperty.Width, 100f, 200f, 100f, CssEasing.Linear));
        Assert.True(anim.StartTransition(arena, box, AnimatableProperty.Height, 40f, 80f, 100f, CssEasing.Linear));
        Assert.True(anim.StartTransition(arena, box, AnimatableProperty.FontSize, 14f, 22f, 100f, CssEasing.Linear));
        Assert.True(anim.StartTransition(arena, box, AnimatableProperty.Padding, EdgeInsets.All(4f), EdgeInsets.All(12f), 100f, CssEasing.Linear));
        Assert.True(anim.StartTransition(arena, box, AnimatableProperty.Margin, EdgeInsets.All(0f), EdgeInsets.All(10f), 100f, CssEasing.Linear));

        // Midpoint (50ms) triggers relayout and produces exact interpolated layout geometry
        var mid = pipeline.TickFrame(root, 600f, 400f, 1f, deltaMs: 50.0);
        Assert.False(mid.Skipped);
        Assert.True(mid.NodesLaidOut > 0);
        Assert.Equal(150f, arena.GetBoxModel(box).BorderBox.Width, precision: 2);
        Assert.Equal(60f, arena.GetBoxModel(box).BorderBox.Height, precision: 2);
        Assert.Equal(18f, arena.GetVisualStyle(box).FontSize, precision: 2);
        Assert.Equal(8f, arena.GetLayoutSpec(box).Padding.Left, precision: 2);
        Assert.Equal(5f, arena.GetLayoutSpec(box).Margin.Top, precision: 2);

        // Completion (100ms)
        var end = pipeline.TickFrame(root, 600f, 400f, 1f, deltaMs: 50.0);
        Assert.False(end.Skipped);
        Assert.Equal(200f, arena.GetBoxModel(box).BorderBox.Width, precision: 2);
        Assert.Equal(80f, arena.GetBoxModel(box).BorderBox.Height, precision: 2);
        Assert.Equal(22f, arena.GetVisualStyle(box).FontSize, precision: 2);
        Assert.Equal(12f, arena.GetLayoutSpec(box).Padding.Right, precision: 2);
        Assert.Equal(10f, arena.GetLayoutSpec(box).Margin.Bottom, precision: 2);
        Assert.False(pipeline.HasActiveAnimations);
        Assert.True(pipeline.TickFrame(root, 600f, 400f, 1f, deltaMs: 16.0).Skipped);
    }

    [Fact]
    public void Keyframes_ReverseAlternateReverseFractionalImplicitStopsAndDeclarativeRuleAnimation()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var box = arena.CreateNode(ElementTag.Div, "Box");
        var clsSpin = CssAtomRegistry.Intern("m210-spin");
        arena.AppendChild(root, box);
        arena.GetVisualStyle(box).TranslateY = 20f;

        var anim = new AnimationController();
        // Missing 0% stop -> implicitly starts from captured base TranslateY (20f)!
        anim.Registry.Register(new KeyframeAnimation(
            "dropIn",
            [
                new KeyframeStop(1f) { TranslateY = 120f }
            ]));

        // Reverse + Fractional 1.5 iterations + FillMode.Forwards -> iter 0 reversed (120->20), iter 1 reversed (120->70)
        var spec = new AnimationSpec("dropIn", durationMs: 100f, easing: CssEasing.Linear, iterationCount: 1.5f, direction: AnimationDirection.Reverse, fillMode: AnimationFillMode.Forwards);
        Assert.True(anim.StartAnimation(arena, box, spec));
        Assert.Equal(120f, arena.GetVisualStyle(box).TranslateY, precision: 3);

        anim.Advance(arena, 50.0); // mid iter 0 -> 70
        Assert.Equal(70f, arena.GetVisualStyle(box).TranslateY, precision: 3);

        anim.Advance(arena, 100.0); // finished at 1.5 iterations (reversed 0.5 -> 70), held by Forwards
        Assert.False(anim.HasActiveAnimations);
        Assert.Equal(70f, arena.GetVisualStyle(box).TranslateY, precision: 3);

        // AlternateReverse + 2 iterations + Backwards during delay (starts at 100% = 120f, ends iter 1 at 100% = 120f, Backwards reverts to base 70f!)
        var altRevSpec = new AnimationSpec("dropIn", durationMs: 100f, delayMs: 30f, easing: CssEasing.Linear, iterationCount: 2f, direction: AnimationDirection.AlternateReverse, fillMode: AnimationFillMode.Backwards);
        Assert.True(anim.StartAnimation(arena, box, altRevSpec));
        Assert.Equal(120f, arena.GetVisualStyle(box).TranslateY, precision: 3); // Backwards fills 100% stop during delay!
        anim.Advance(arena, 230.0); // finishes -> Backwards reverts to base 70f
        Assert.False(anim.HasActiveAnimations);
        Assert.Equal(70f, arena.GetVisualStyle(box).TranslateY, precision: 3);

        // Declarative StyleSheetBuilder .Animation(...) auto-starts on class match, preserves live value across
        // unrelated style recalcs, and restores RotationDeg == 0 + clears RenderFramePipeline transform on removal!
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new CountingBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend, animations: anim);

        var clsHighlight = CssAtomRegistry.Intern("m210-highlight");
        anim.Registry.Register(new KeyframeAnimation(
            "cssSpin",
            [
                new KeyframeStop(0f) { RotationDeg = 0f },
                new KeyframeStop(1f) { RotationDeg = 360f }
            ]));
        var sheet = new StyleSheetBuilder(scopeId: 0);
        sheet.Rule(clsSpin).Animation("cssSpin", durationMs: 400f, iterationCount: float.PositiveInfinity, easing: CssEasing.Linear);
        sheet.Rule(clsHighlight).Background(ColorRgba.FromHex("#1677FF"));
        var resolved = sheet.Build();

        anim.AttachToArena(arena);
        arena.ToggleClass(box, clsSpin, true);
        StyleResolver.ApplyStyleSheet(arena, box, resolved);
        Assert.True(anim.HasActiveKeyframeAnimation(box, "cssSpin"));
        anim.Advance(arena, 100.0);
        Assert.Equal(90f, StyleResolver.GetCompositorTransform(arena, box).RotationDeg, precision: 2);
        Assert.NotNull(pipeline.GetNodeTransform(box));

        // Unrelated style recalc while cssSpin stays active MUST NOT clobber live 90deg rotation!
        arena.ToggleClass(box, clsHighlight, true);
        StyleResolver.ApplyStyleSheet(arena, box, resolved);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena.GetVisualStyle(box).BackgroundRgba);
        Assert.True(anim.HasActiveKeyframeAnimation(box, "cssSpin"));
        Assert.Equal(90f, StyleResolver.GetCompositorTransform(arena, box).RotationDeg, precision: 2);
        Assert.NotNull(pipeline.GetNodeTransform(box));

        // Removing .m210-spin cancels cssSpin AND restores RotationDeg == 0 + clears RenderFramePipeline._nodeTransforms!
        arena.ToggleClass(box, clsSpin, false);
        StyleResolver.ApplyStyleSheet(arena, box, resolved);
        Assert.False(anim.HasActiveKeyframeAnimation(box, "cssSpin"));
        Assert.False(anim.HasActiveAnimations);
        Assert.Equal(0f, StyleResolver.GetCompositorTransform(arena, box).RotationDeg, precision: 3);
        Assert.Null(pipeline.GetNodeTransform(box));
    }

    [Fact]
    public void InlineStyleMotion_ClearAndReplace_CancelInlineAnimationAndRestoreRuleMotion()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var box = arena.CreateNode(ElementTag.Div, "InlineAnimBox");
        var clsBase = CssAtomRegistry.Intern("m210-inline-base");
        arena.ToggleClass(box, clsBase, true);
        arena.AppendChild(root, box);

        var anim = new AnimationController();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new CountingBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend, animations: anim);
        anim.AttachToArena(arena);

        anim.Registry.Register(new KeyframeAnimation(
            "inlineSpin",
            [
                new KeyframeStop(0f) { RotationDeg = 0f },
                new KeyframeStop(1f) { RotationDeg = 360f }
            ]));
        anim.Registry.Register(new KeyframeAnimation(
            "rulePulse",
            [
                new KeyframeStop(0f) { Opacity = 0.5f },
                new KeyframeStop(1f) { Opacity = 1.0f }
            ]));

        var sheet = new StyleSheetBuilder(scopeId: 0);
        sheet.Rule(clsBase)
            .Background(ColorRgba.FromHex("#111111"))
            .Transition("opacity 150ms linear")
            .Animation("rulePulse", durationMs: 200f, iterationCount: float.PositiveInfinity, easing: CssEasing.Linear);
        StyleResolver.ApplyStyleSheet(arena, box, sheet.Build());
        Assert.True(anim.HasActiveKeyframeAnimation(box, "rulePulse"));

        // Inline style overrides animation & transitions
        StyleResolver.SetInlineStyle(arena, box, new StyleDeclaration
        {
            Transitions = [new TransitionSpec(AnimatableProperty.Background, 300f, easing: CssEasing.Linear)],
            Animation = new AnimationSpec("inlineSpin", durationMs: 400f, iterationCount: float.PositiveInfinity, easing: CssEasing.Linear)
        });
        Assert.False(anim.HasActiveKeyframeAnimation(box, "rulePulse"));
        Assert.True(anim.HasActiveKeyframeAnimation(box, "inlineSpin"));
        anim.Advance(arena, 100.0);
        Assert.Equal(90f, StyleResolver.GetCompositorTransform(arena, box).RotationDeg, precision: 2);
        Assert.NotNull(pipeline.GetNodeTransform(box));

        // Replacing inline style with one that has NO motion cancels inlineSpin, restores RotationDeg==0, and restores rule motion!
        StyleResolver.SetInlineStyle(arena, box, new StyleDeclaration { BorderRadius = 8f });
        Assert.False(anim.HasActiveKeyframeAnimation(box, "inlineSpin"));
        Assert.Equal(0f, StyleResolver.GetCompositorTransform(arena, box).RotationDeg, precision: 3);
        Assert.Null(pipeline.GetNodeTransform(box));
        Assert.True(anim.HasActiveKeyframeAnimation(box, "rulePulse"));
        var restoredTransitions = StyleResolver.GetComputedTransitions(arena, box);
        Assert.NotNull(restoredTransitions);
        Assert.Single(restoredTransitions);
        Assert.Equal(AnimatableProperty.Opacity, restoredTransitions[0].Property);

        // Node with NO rule motion: inline animation + ClearInlineStyle cancels cleanly and clears computed motion!
        var plain = arena.CreateNode(ElementTag.Div, "PlainBox");
        arena.AppendChild(root, plain);
        StyleResolver.SetInlineStyle(arena, plain, new StyleDeclaration
        {
            Animation = new AnimationSpec("inlineSpin", durationMs: 400f, iterationCount: float.PositiveInfinity, easing: CssEasing.Linear)
        });
        Assert.True(anim.HasActiveKeyframeAnimation(plain, "inlineSpin"));
        anim.Advance(arena, 100.0);
        Assert.Equal(90f, StyleResolver.GetCompositorTransform(arena, plain).RotationDeg, precision: 2);

        StyleResolver.ClearInlineStyle(arena, plain);
        Assert.False(anim.HasActiveKeyframeAnimation(plain, "inlineSpin"));
        Assert.Null(StyleResolver.GetComputedAnimation(arena, plain));
        Assert.Null(StyleResolver.GetComputedTransitions(arena, plain));
        Assert.Equal(0f, StyleResolver.GetCompositorTransform(arena, plain).RotationDeg, precision: 3);
        Assert.Null(pipeline.GetNodeTransform(plain));
    }

    [Fact]
    public void ThemeSwitchCoordinator_D04_SameFrameLightToDarkToLightReversal_CancelsStaleTransition()
    {
        var arena = new NodeArena(16);
        var cache = new StyleSheetCache();
        var coordinator = new ThemeSwitchCoordinator();
        var animations = new AnimationController();

        var key = ComponentStyleKey.Register("M210D04ReversalCard");
        var clsCard = CssAtomRegistry.Intern("m210-d04-rev-card");
        coordinator.RegisterComponentType(key, (in AliasToken t) =>
        {
            var css = new StyleSheetBuilder(key.ScopeId);
            css.Rule(clsCard)
                .Background(t.ColorBgContainer)
                .Border(1f, t.ColorBorder)
                .Color(t.ColorText);
            return css.Build();
        });
        coordinator.MountComponentType(key);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var card = arena.CreateNode(ElementTag.Div, "Card");
        StyleResolver.SetNodeScope(arena, card, key.ScopeId);
        arena.ToggleClass(card, clsCard, true);
        arena.AppendChild(root, card);

        var light = ThemeEngine.Resolve();
        var dark = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });

        _ = coordinator.SwitchTheme(arena, root, in light, cache);
        Assert.Equal(light.Alias.ColorBgContainer.Packed, arena.GetVisualStyle(card).BackgroundRgba);

        // Start Smooth Light -> Dark transition (live color is still #FFFFFF on frame 0)
        _ = coordinator.SwitchTheme(arena, root, in dark, cache, animations, ThemeTransitionOptions.Smooth(200f, CssEasing.Linear));
        Assert.True(animations.HasActiveAnimations);
        Assert.Equal(light.Alias.ColorBgContainer.Packed, arena.GetVisualStyle(card).BackgroundRgba);

        // Immediately reverse Dark -> Light BEFORE advancing a single frame:
        // live color (#FFFFFF) already equals Light target -> MUST cancel stale #FFFFFF->#141414 transition!
        _ = coordinator.SwitchTheme(arena, root, in light, cache, animations, ThemeTransitionOptions.Smooth(200f, CssEasing.Linear));
        Assert.False(animations.HasActiveAnimations);
        Assert.Equal(0, animations.ActiveTransitionCount);

        // Advancing time MUST keep the Light colors (never drifting toward Dark)!
        animations.Advance(arena, 200.0);
        Assert.Equal(light.Alias.ColorBgContainer.Packed, arena.GetVisualStyle(card).BackgroundRgba);
        Assert.Equal(light.Alias.ColorText.Packed, arena.GetVisualStyle(card).TextColorRgba);
        Assert.Equal(light.Alias.ColorBorder.Packed, arena.GetVisualStyle(card).BorderColorRgba);
    }

    [Fact]
    public void NonFiniteAndNegativeDeltaMs_AreRejected_AndDeadNodePruningNotifiesTransformSink()
    {
        var arena = new NodeArena(16);
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new CountingBackend();
        var anim = new AnimationController();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend, animations: anim);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var node = arena.CreateNode(ElementTag.Div, "DeadTransformNode");
        arena.AppendChild(root, node);

        // Reject NaN, PositiveInfinity, NegativeInfinity, and negative deltaMs on BOTH Advance and TickFrame
        Assert.Throws<ArgumentOutOfRangeException>(() => anim.Advance(arena, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => anim.Advance(arena, double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => anim.Advance(arena, double.NegativeInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => anim.Advance(arena, -1.0));

        Assert.Throws<ArgumentOutOfRangeException>(() => pipeline.TickFrame(root, 400f, 300f, 1f, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => pipeline.TickFrame(root, 400f, 300f, 1f, double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => pipeline.TickFrame(root, 400f, 300f, 1f, double.NegativeInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => pipeline.TickFrame(root, 400f, 300f, 1f, -0.5));

        // Verify dead-node pruning immediately notifies TransformSink with Identity even when ActiveCount stays constant
        var clearedNodes = new List<NodeId>();
        var spySink = new RecordingTransformSink(clearedNodes);

        Assert.True(anim.StartTransition(arena, node, AnimatableProperty.RotationDeg, 0f, 180f, 200f, CssEasing.Linear));
        anim.Advance(arena, 100.0); // notifies pipeline (default TransformSink)
        Assert.NotNull(pipeline.GetNodeTransform(node));

        arena.DestroySubtree(node);
        _ = arena.CreateNode(ElementTag.Div, "ReplacementKeepingActiveCountConstant");

        var stats = anim.Advance(arena, 16.0, spySink);
        Assert.Equal(1, stats.PrunedDeadNodes);
        Assert.Contains(node, clearedNodes);
        Assert.False(anim.HasActiveAnimations);
    }

    private sealed class RecordingTransformSink(List<NodeId> identityClearedNodes) : IAnimationTransformSink
    {
        public void OnCompositorTransformChanged(NodeId node, in NodeCompositorTransform transform)
        {
            if (transform.IsIdentity)
            {
                identityClearedNodes.Add(node);
            }
        }
    }
}

/// <summary>
/// Non-parallel steady-state allocation verification proving active frame-driven animations
/// (both CompositorOnly RepaintBoundary transforms/opacity and PaintOnly color transitions)
/// allocate literally 0 B / 0 GC per frame.
/// </summary>
[Collection(nameof(AllocationTestGroup))]
public sealed class StyleAnimationZeroAllocTests(ITestOutputHelper output)
{
    private sealed class ZeroAllocCountingBackend : IRenderBackend
    {
        public int Submissions { get; private set; }
        public string BackendName => nameof(ZeroAllocCountingBackend);
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;

        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
            => Submissions++;

        public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
        public void Dispose() { }
    }

    [Fact]
    public void ActiveCompositorAndPaintAnimations_SteadyState200Frames_AllocateZeroBytesAndZeroGc()
    {
        var arena = new NodeArena(32);
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new ZeroAllocCountingBackend();
        var animations = new AnimationController(initialCapacity: 16);
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend, animations: animations);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var rbCard = arena.CreateNode(ElementTag.Div, "RbCard");
        arena.SetBoundaries(rbCard, NodeBoundaryFlags.RepaintBoundary);
        arena.GetLayoutSpec(rbCard) = new NodeLayoutSpec { HasExplicitWidth = true, Width = 220f, HasExplicitHeight = true, Height = 96f };
        arena.GetVisualStyle(rbCard).BackgroundRgba = ColorRgba.FromHex("#1677FF").Packed;
        arena.AppendChild(root, rbCard);

        var colorBox = arena.CreateNode(ElementTag.Div, "ColorBox");
        arena.GetLayoutSpec(colorBox) = new NodeLayoutSpec { HasExplicitWidth = true, Width = 220f, HasExplicitHeight = true, Height = 96f };
        arena.GetVisualStyle(colorBox).BackgroundRgba = ColorRgba.FromHex("#FFFFFF").Packed;
        arena.AppendChild(root, colorBox);

        var pulseKf = new KeyframeAnimation(
            "steadyPulse",
            [
                new KeyframeStop(0f) { TranslateX = 0f, ScaleX = 1f, ScaleY = 1f, RotationDeg = 0f, Opacity = 0.85f },
                new KeyframeStop(0.5f) { TranslateX = 24f, ScaleX = 1.08f, ScaleY = 1.08f, RotationDeg = 8f, Opacity = 1.0f },
                new KeyframeStop(1f) { TranslateX = 0f, ScaleX = 1f, ScaleY = 1f, RotationDeg = 0f, Opacity = 0.85f }
            ]);
        animations.Registry.Register(pulseKf);

        // Initial layout & RepaintBoundary record
        Assert.False(pipeline.TickFrame(root, 800f, 600f, 1f, 0.0).Skipped);
        Assert.Equal(1, pipeline.GetBoundaryRecordCount(rbCard));

        // Start infinite CompositorOnly @keyframes + long PaintOnly color transition
        Assert.True(animations.StartAnimation(arena, rbCard, new AnimationSpec("steadyPulse", durationMs: 1000f, easing: CssEasing.MotionEaseOutBack, iterationCount: float.PositiveInfinity)));
        Assert.True(animations.StartTransition(arena, colorBox, AnimatableProperty.Background, ColorRgba.FromHex("#FFFFFF"), ColorRgba.FromHex("#141414"), durationMs: 60_000f, easing: CssEasing.MotionEaseInOut));

        // Warmup JIT & dictionaries (128 frames)
        for (var i = 0; i < 128; i++)
        {
            Assert.False(pipeline.TickFrame(root, 800f, 600f, 1f, deltaMs: 16.0).Skipped);
        }

        const int frames = 200;
        var rbMissesBefore = pipeline.RepaintBoundaryCacheMisses;
        var rbHitsBefore = pipeline.RepaintBoundaryCacheHits;
        var gen0Before = GC.CollectionCount(0);
        var gen1Before = GC.CollectionCount(1);
        var gen2Before = GC.CollectionCount(2);
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();

        long totalFrameBytes = 0;
        long peakFrameBytes = 0;
        var totalLaidOut = 0;

        for (var i = 0; i < frames; i++)
        {
            var m = pipeline.TickFrame(root, 800f, 600f, 1f, deltaMs: 16.0);
            Assert.False(m.Skipped);
            totalLaidOut += m.NodesLaidOut;
            totalFrameBytes += m.ManagedAllocatedBytesDelta;
            peakFrameBytes = Math.Max(peakFrameBytes, m.ManagedAllocatedBytesDelta);
        }

        var totalCallerBytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        var gen0 = GC.CollectionCount(0) - gen0Before;
        var gen1 = GC.CollectionCount(1) - gen1Before;
        var gen2 = GC.CollectionCount(2) - gen2Before;
        var rbMissesDelta = pipeline.RepaintBoundaryCacheMisses - rbMissesBefore;
        var rbHitsDelta = pipeline.RepaintBoundaryCacheHits - rbHitsBefore;

        output.WriteLine(FormattableString.Invariant(
            $"[M2-10 ZeroAlloc] frames={frames}, callerAlloc={totalCallerBytes} B, frameMetricsTotal={totalFrameBytes} B, peak={peakFrameBytes} B, GC=({gen0}/{gen1}/{gen2}), NodesLaidOut={totalLaidOut}, RBHits={rbHitsDelta}/{frames}, RBMisses={rbMissesDelta}"));

        Assert.Equal(0L, totalCallerBytes);
        Assert.Equal(0L, totalFrameBytes);
        Assert.Equal(0L, peakFrameBytes);
        Assert.Equal(0, gen0);
        Assert.Equal(0, gen1);
        Assert.Equal(0, gen2);
        Assert.Equal(0, totalLaidOut);
        Assert.Equal(0, rbMissesDelta);
        Assert.Equal(frames, rbHitsDelta);
        Assert.Equal(1, pipeline.GetBoundaryRecordCount(rbCard));
    }
}

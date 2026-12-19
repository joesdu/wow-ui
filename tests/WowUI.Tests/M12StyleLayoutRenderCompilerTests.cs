extern alias WowUiCompiler;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using WowUI.AntDesign;
using WowUI.Compiler.Core;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Web;
using WowUI.Style;
using Xunit;
using WowUiSourceGenerator = WowUiCompiler::WowUI.Compiler.WowUiSourceGenerator;

namespace WowUI.Tests;

/// <summary>
/// Regression tests for M12-02 (P0 style/animation/layout-cache/DrawPath/compiler/input-binding fixes).
/// </summary>
public sealed class M12StyleLayoutRenderCompilerTests
{
    private sealed class InMemoryAdditionalText(string path, string content) : AdditionalText
    {
        public override string Path => path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(content);
    }

    [Fact]
    public void StyleRelativeUnits_InlineFontSizeRecomputesRuleEm_RootRemUsesOwnFontSize_AndRemPercentInvalidate()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var parent = arena.CreateNode(ElementTag.Div, "Parent");
        var child = arena.CreateNode(ElementTag.Div, "Child");

        arena.ToggleClass(root, CssAtomRegistry.Intern("root-rem"), true);
        arena.ToggleClass(parent, CssAtomRegistry.Intern("parent-box"), true);
        arena.ToggleClass(child, CssAtomRegistry.Intern("child-rel"), true);
        arena.AppendChild(root, parent);
        arena.AppendChild(parent, child);

        var sb = new StyleSheetBuilder(scopeId: 0);
        sb.Rule(".root-rem")
            .FontSize(20f)
            .Padding(CssEdgeInsets.All(CssLength.Rem(2f)));
        sb.Rule(".parent-box")
            .Width(CssLength.Px(200f))
            .Height(CssLength.Px(100f))
            .FontSize(16f);
        sb.Rule(".child-rel")
            .Width(CssLength.Percent(50f))
            .Padding(CssEdgeInsets.All(CssLength.Em(2f)))
            .Margin(CssEdgeInsets.All(CssLength.Rem(1f)));

        StyleResolver.AddGlobalStyleSheet(arena, sb.Build());
        StyleResolver.ResolveTree(arena, root);

        // 1. Root's own 2rem padding must resolve against root's own 20px font-size -> 40px (not default 14px -> 28px).
        Assert.Equal(40f, arena.GetLayoutSpec(root).Padding.Left, precision: 2);
        Assert.Equal(100f, arena.GetLayoutSpec(child).Width, precision: 2);
        Assert.Equal(32f, arena.GetLayoutSpec(child).Padding.Left, precision: 2);
        Assert.Equal(20f, arena.GetLayoutSpec(child).Margin.Left, precision: 2);

        // 2. SetInlineStyle changing child's font-size must recompute rule-level 2em padding immediately.
        StyleResolver.SetInlineStyle(arena, child, new StyleDeclaration { FontSize = 24f });
        Assert.Equal(48f, arena.GetLayoutSpec(child).Padding.Left, precision: 2);

        // 3. Changing explicit root font size invalidates UsesRem descendants on ResolveDirtyTree.
        StyleResolver.SetRootFontSize(arena, 30f);
        _ = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(30f, arena.GetLayoutSpec(child).Margin.Left, precision: 2);

        // 4. Changing parent's explicit width invalidates UsesPercent child on ResolveDirtyTree.
        arena.ToggleClass(parent, CssAtomRegistry.Intern("wide"), true);
        var sbWide = new StyleSheetBuilder(scopeId: 0);
        sbWide.Rule(".parent-box.wide").Width(CssLength.Px(400f));
        StyleResolver.AddGlobalStyleSheet(arena, sbWide.Build());
        arena.MarkDirty(parent, DirtyFlags.Style);
        _ = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(200f, arena.GetLayoutSpec(child).Width, precision: 2);
    }

    [Fact]
    public void ThemeSwitchCoordinator_SmoothSwitch_PreservesConcurrentAnimationsAndAvoidsSameTargetFlash()
    {
        var arena = new NodeArena();
        var cache = new StyleSheetCache();
        var anim = new AnimationController();
        anim.AttachToArena(arena);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var card = arena.CreateNode(ElementTag.Div, "Card");
        var scopeKey = ComponentStyleKey.Register("M12SmoothCard");
        arena.ToggleClass(card, CssAtomRegistry.Intern("smooth-card"), true);
        arena.AppendChild(root, card);
        StyleResolver.SetSubtreeScope(arena, card, scopeKey.ScopeId);

        var coordinator = new ThemeSwitchCoordinator();
        coordinator.RegisterComponentType(scopeKey, static (in AliasToken a) =>
        {
            var b = new StyleSheetBuilder(ComponentStyleKey.Register("M12SmoothCard").ScopeId);
            b.Rule(".smooth-card")
                .Background(a.ColorBgContainer)
                .BorderColor(a.ColorPrimary)
                .Color(a.ColorText)
                .Opacity(1f);
            return b.Build();
        });
        coordinator.MountComponentType(scopeKey);

        var light = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] });
        var darkBlue = ThemeEngine.Resolve(new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Dark],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
        });
        var darkPurple = ThemeEngine.Resolve(new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Dark],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#722ED1") }
        });

        coordinator.SwitchTheme(arena, root, in light, cache);

        // Start a concurrent non-theme opacity transition AND a smooth theme color transition.
        anim.StartTransition(arena, card, AnimatableProperty.Opacity, 0f, 1f, 200f, CssEasing.Linear);
        anim.Advance(arena, 100.0); // opacity now 0.5
        Assert.Equal(0.5f, arena.GetVisualStyle(card).Opacity, precision: 2);

        coordinator.SwitchTheme(arena, root, in darkBlue, cache, anim, new ThemeTransitionOptions(enabled: true, durationMs: 200f, easing: CssEasing.Linear));
        // Concurrent opacity transition must NOT have been clobbered back to 1.0!
        Assert.Equal(0.5f, arena.GetVisualStyle(card).Opacity, precision: 2);

        anim.Advance(arena, 100.0); // halfway through light -> dark background transition
        var midBg = arena.GetVisualStyle(card).BackgroundRgba;
        Assert.NotEqual(light.Alias.ColorBgContainer.Packed, midBg);
        Assert.NotEqual(darkBlue.Alias.ColorBgContainer.Packed, midBg);

        // Switch smoothly to darkPurple (same dark background, different primary border):
        // background must stay at midBg (no 1-frame flash to final darkBg).
        coordinator.SwitchTheme(arena, root, in darkPurple, cache, anim, new ThemeTransitionOptions(enabled: true, durationMs: 200f, easing: CssEasing.Linear));
        Assert.Equal(midBg, arena.GetVisualStyle(card).BackgroundRgba);
    }

    [Fact]
    public void AnimationController_HandlesInfinityZeroDuration_StepsAtZero_AndFreshBaseValuesOnFillNone()
    {
        var arena = new NodeArena();
        var anim = new AnimationController();
        anim.AttachToArena(arena);
        var node = arena.CreateNode(ElementTag.Div, "AnimNode");

        // 1. PositiveInfinity + DurationMs=0 + DelayMs>0 + FillMode.Forwards must never produce NaN.
        var fadeAnim = new KeyframeAnimation("m12-inf", [
            new KeyframeStop(0f) { Opacity = 0.2f },
            new KeyframeStop(1f) { Opacity = 0.9f }
        ]);
        anim.StartAnimation(arena, node, fadeAnim, new AnimationSpec(
            "m12-inf", durationMs: 0f, delayMs: 10f, iterationCount: float.PositiveInfinity,
            fillMode: AnimationFillMode.Forwards));
        anim.Advance(arena, 20.0);
        Assert.True(float.IsFinite(arena.GetVisualStyle(node).Opacity));
        Assert.Equal(0.9f, arena.GetVisualStyle(node).Opacity, precision: 2);

        // 2. steps(4, jump-start) with 0%/100% stops: active t=0 must jump to 0.25 (not 0), backwards delay stays 0.
        var stepAnim = new KeyframeAnimation("m12-steps", [
            new KeyframeStop(0f) { Opacity = 0f },
            new KeyframeStop(1f) { Opacity = 1f }
        ]);
        anim.StartAnimation(arena, node, stepAnim, new AnimationSpec(
            "m12-steps", durationMs: 100f, delayMs: 10f, easing: CssEasing.Steps(4, CssStepPosition.JumpStart),
            fillMode: AnimationFillMode.Both));
        Assert.Equal(0f, arena.GetVisualStyle(node).Opacity, precision: 3); // delay phase (beforeFlag=true)
        anim.Advance(arena, 10.0); // activeTime == 0ms (beforeFlag=false) -> first jump 1/4
        Assert.Equal(0.25f, arena.GetVisualStyle(node).Opacity, precision: 3);
        anim.Clear();

        // 3. FillMode.None restores the latest style committed during animation rather than stale pre-animation snapshot.
        var sb = new StyleSheetBuilder(scopeId: 0);
        sb.Rule(".box").Background(ColorRgba.FromHex("#FFFFFF"));
        sb.Rule(".box.dark").Background(ColorRgba.FromHex("#141414"));
        arena.ToggleClass(node, CssAtomRegistry.Intern("box"), true);
        StyleResolver.AddGlobalStyleSheet(arena, sb.Build());
        StyleResolver.ResolveTree(arena, node);

        var bgAnim = new KeyframeAnimation("m12-bg", [
            new KeyframeStop(0f) { Background = ColorRgba.FromHex("#1677FF") },
            new KeyframeStop(1f) { Background = ColorRgba.FromHex("#722ED1") }
        ]);
        anim.StartAnimation(arena, node, bgAnim, new AnimationSpec("m12-bg", durationMs: 100f, fillMode: AnimationFillMode.None));
        anim.Advance(arena, 50.0);

        // Theme/class changes to .dark mid-animation.
        arena.ToggleClass(node, CssAtomRegistry.Intern("dark"), true);
        StyleResolver.ResolveDirtyTree(arena, node);

        // Animation finishes with FillMode.None -> must restore #141414, NOT stale #FFFFFF!
        anim.Advance(arena, 60.0);
        Assert.Equal(ColorRgba.FromHex("#141414").Packed, arena.GetVisualStyle(node).BackgroundRgba);

        // 4. CssEasing.Steps infinity & int.MaxValue safety.
        Assert.Equal(0f, CssEasing.Steps(4, CssStepPosition.JumpEnd).Evaluate(float.NegativeInfinity));
        Assert.Equal(1f, CssEasing.Steps(4, CssStepPosition.JumpEnd).Evaluate(float.PositiveInfinity));
        Assert.True(float.IsFinite(CssEasing.Steps(int.MaxValue, CssStepPosition.JumpBoth).Evaluate(0.5f)));
    }

    [Fact]
    public void StyleSheetCache_EnforcesMaxCapacity_AndReadOnlyDataAttrDoesNotLeakAtoms()
    {
        var cache = new StyleSheetCache { MaxCachedSheets = 3 };
        var key = ComponentStyleKey.Register("M12BoundedCache");
        for (var i = 0; i < 8; i++)
        {
            var theme = ThemeEngine.Resolve(new ThemeConfig
            {
                Token = new SeedTokenPatch { ColorPrimary = new ColorRgba((byte)(i * 20), 100, 200, 255) }
            });
            var alias = theme.Alias;
            _ = cache.GetOrCreate(in theme, key, in alias, (uint)i, static (in AliasToken _) => new StyleSheetBuilder(0).Build());
        }
        Assert.True(cache.CachedSheetCount <= 3);

        var arena = new NodeArena();
        var node = arena.CreateNode(ElementTag.Div, "Probe");
        const string uniqueAttr = "m12-never-interned-probe-94821";
        Assert.Null(StyleResolver.GetDataAttribute(arena, node, uniqueAttr));
        StyleResolver.RemoveDataAttribute(arena, node, uniqueAttr);
        Assert.False(CssAtomRegistry.TryGetId("data-" + uniqueAttr, out _));
    }

    [Fact]
    public void LayoutCache_InvalidatesSubtreeDirtyAncestor_AutoHeightBoundaryEscapes_AndFixedUpdatesOnViewportResize()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();

        // 1. Root -> Wrapper(auto height) -> Boundary(RelayoutBoundary, height: 100 -> 200)
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var wrapper = arena.CreateNode(ElementTag.Div, "Wrapper");
        var boundary = arena.CreateNode(ElementTag.Div, "Boundary");
        arena.SetBoundaries(boundary, NodeBoundaryFlags.RelayoutBoundary);
        arena.GetLayoutSpec(boundary) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 200f, Height = 100f };
        arena.AppendChild(root, wrapper);
        arena.AppendChild(wrapper, boundary);

        engine.ComputeLayout(arena, root, 400f, 600f);
        Assert.Equal(100f, arena.GetBoxModel(wrapper).BorderBox.Height, precision: 2);

        arena.GetLayoutSpec(boundary).Height = 200f;
        arena.MarkDirty(boundary, DirtyFlags.Layout);
        engine.ComputeLayout(arena, root, 400f, 600f);
        Assert.Equal(200f, arena.GetBoxModel(boundary).BorderBox.Height, precision: 2);
        Assert.Equal(200f, arena.GetBoxModel(wrapper).BorderBox.Height, precision: 2);

        // 2. Auto-height RelayoutBoundary must NOT lock its height when inner child grows.
        var autoBoundary = arena.CreateNode(ElementTag.Div, "AutoBoundary");
        arena.SetBoundaries(autoBoundary, NodeBoundaryFlags.RelayoutBoundary);
        var inner = arena.CreateNode(ElementTag.Div, "Inner");
        arena.GetLayoutSpec(inner) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 40f };
        arena.AppendChild(root, autoBoundary);
        arena.AppendChild(autoBoundary, inner);

        engine.ComputeLayout(arena, root, 400f, 600f);
        Assert.Equal(40f, arena.GetBoxModel(autoBoundary).BorderBox.Height, precision: 2);

        arena.GetLayoutSpec(inner).Height = 120f;
        arena.MarkDirty(inner, DirtyFlags.Layout);
        engine.ComputeLayout(arena, root, 400f, 600f);
        Assert.Equal(120f, arena.GetBoxModel(autoBoundary).BorderBox.Height, precision: 2);

        // 3. Clean fixed-size static container must still reposition position:fixed child on viewport resize.
        var fixedHost = arena.CreateNode(ElementTag.Div, "CleanFixedSizeHost");
        arena.GetLayoutSpec(fixedHost) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 200f, Height = 100f };
        var pinned = arena.CreateNode(ElementTag.Div, "PinnedFixed");
        arena.GetLayoutSpec(pinned) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 40f, Height = 40f };
        LayoutStyleTable.SetStyle(arena, pinned, new ExtendedLayoutStyle
        {
            Position = PositionType.Fixed,
            InsetRight = LayoutLength.Px(10f),
            InsetBottom = LayoutLength.Px(10f)
        });
        arena.AppendChild(root, fixedHost);
        arena.AppendChild(fixedHost, pinned);

        engine.ComputeLayout(arena, root, 400f, 600f);
        Assert.Equal(350f, arena.GetBoxModel(pinned).BorderBox.X, precision: 2);
        Assert.Equal(550f, arena.GetBoxModel(pinned).BorderBox.Y, precision: 2);

        // Resize viewport without dirtying fixedHost or pinned.
        engine.ComputeLayout(arena, root, 800f, 500f);
        Assert.Equal(750f, arena.GetBoxModel(pinned).BorderBox.X, precision: 2);
        Assert.Equal(450f, arena.GetBoxModel(pinned).BorderBox.Y, precision: 2);
    }

    [Fact]
    public void DrawPath_DoesNotSquareOpacity_AndWebGpuRoundTripPreservesLinearAlpha()
    {
        var dl = new DisplayList { ClearColorRgba = 0xFFFFFFFFu };
        var sq = VectorPath.ParseSvg("M0 0 L100 0 L100 100 L0 100 Z");
        var halfRed = new VectorPathLayer(
            sq,
            ViewBoxWidth: 100f,
            ViewBoxHeight: 100f,
            FillRgba: 0xFFFF0000u,
            UseCurrentColorForFill: false,
            Opacity: 0.5f);

        dl.DrawPath(new LayoutRect(0f, 0f, 32f, 32f), in halfRed);
        Assert.Equal(1f, dl.Commands[0].Opacity, precision: 3);
        Assert.Equal(0.5f, dl.Commands[0].VectorPath.Opacity, precision: 3);

        using var skia = new SkiaWasmRenderBackend();
        skia.OnSurfaceChanged(32, 32, 1f);
        skia.SubmitFrame(dl, 32f, 32f, 1f);
        var px = skia.SamplePixelRgba(16, 16);
        // White (255,255,255) blended with 50% red (255,0,0) => G/B ≈ 128 (squared 0.25 would be ~191).
        Assert.InRange(px.G, 115, 140);
        Assert.InRange(px.B, 115, 140);

        var webGpu = new WebGpuRenderBackend();
        _ = webGpu.EncodeDisplayList(dl, 32f, 32f, 1f);
        var decoded = WebGpuRenderBackend.DecodeDisplayList(webGpu.LastEncodedFrame);
        Assert.Equal(1f, decoded.Commands[0].Opacity, precision: 3);
        Assert.Equal(0.5f, decoded.Commands[0].VectorPath.Opacity, precision: 3);
    }

    [Fact]
    public void Compiler_EmitsExtendedLayoutForDynamicNodesAndState_AndGeneratesUniqueHintNamesForSameFileNames()
    {
        const string source = """
            @namespace Demo.Dyn
            <script>
            public bool Show { get; set; } = true;
            public bool Selected { get; set; } = false;
            </script>
            <template>
              <div class="root">
                @if (Show) {
                  <div class="grid-box" state:selected={Selected} />
                }
              </div>
            </template>
            <style scoped>
            .grid-box { display: grid; grid-template-columns: 1fr 1fr; }
            .grid-box:selected { position: absolute; z-index: 5; }
            </style>
            """;

        var doc = WowUiParser.Parse("Pages/DynGrid.wowui", source);
        var emitted = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains("ApplyExtendedLayoutNode", emitted, StringComparison.Ordinal);
        Assert.Contains("SetStateFlag(", emitted, StringComparison.Ordinal);
        Assert.Contains("if (__hasExtToken) ApplyExtendedLayoutNode(", emitted, StringComparison.Ordinal);

        // Two identically named .wowui files in different directories must not collide in HintName.
        const string cardA = "@namespace App.Pages\n<template><div class=\"a\" /></template>";
        const string cardB = "@namespace App.Widgets\n<template><div class=\"b\" /></template>";
        var generator = new WowUiSourceGenerator();
        var compilation = CSharpCompilation.Create("DuplicateNameCheck");
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: [
                new InMemoryAdditionalText("Pages/Card.wowui", cardA),
                new InMemoryAdditionalText("Widgets/Card.wowui", cardB)
            ]);
        driver = driver.RunGenerators(compilation);
        var runResult = driver.GetRunResult();
        Assert.Empty(runResult.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Equal(2, runResult.GeneratedTrees.Length);
        Assert.NotEqual(runResult.GeneratedTrees[0].FilePath, runResult.GeneratedTrees[1].FilePath);
    }

    [Fact]
    public void BindTwoWayText_WindowTitleBar_AndVirtualListHost_FixIncrementalInputLeakAndBounds()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        // 1. bind:value incremental typing + Backspace + surrogate pair + legacy full-replace compatibility.
        var input = arena.CreateNode(ElementTag.Input, "BindInput");
        var model = new Signal<string>(string.Empty, scheduler);
        var bag = new WowUI.Core.DisposableBag();
        ReactiveSlotBindings.BindTextInputValue(arena, input, ref bag, () => model.Value, v => model.Value = v, scheduler);

        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, input) { Text = "1", IsIncrementalTextInput = true });
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, input) { Text = "2", IsIncrementalTextInput = true });
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, input) { Text = "😀", IsIncrementalTextInput = true });
        Assert.Equal("12😀", model.Value);

        // Backspace removes full surrogate pair cleanly, then '2'.
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, input) { KeyCode = (ushort)VirtualKey.Backspace });
        Assert.Equal("12", model.Value);
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, input) { KeyCode = (ushort)VirtualKey.Backspace });
        Assert.Equal("1", model.Value);

        // Legacy full-value replacement (IsIncrementalTextInput == false) still works.
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, input) { Text = "Replaced" });
        Assert.Equal("Replaced", model.Value);
        bag.Dispose();

        // 2. AntWindowTitleBar with WindowController set via object initializer subscribes once & unsubscribes cleanly.
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var ctrl = new InMemoryWindowChromeController();
        var titleBar = new AntWindowTitleBar { Title = "Test", WindowController = ctrl };
        titleBar.Mount(arena, root);
        ctrl.ToggleMaximize();
        Assert.True(titleBar.IsWindowMaximized);
        titleBar.Unmount(arena);
        // After unmount, controller state changes must not crash or touch unmounted component.
        ctrl.ToggleMaximize();
        Assert.Equal(WindowVisualState.Normal, ctrl.WindowState);
        Assert.True(titleBar.IsWindowMaximized); // stayed frozen because listener was cleanly detached

        // 3. VirtualListHost variable heights survive external List<T> shrink & grow without out-of-range crash.
        var scrollNode = arena.CreateNode(ElementTag.Div, "Scroll");
        arena.GetLayoutSpec(scrollNode) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 300f, Height = 200f };
        arena.AppendChild(root, scrollNode);
        var backingList = new List<string> { "A", "B", "C", "D", "E", "F" };
        using var vhost = new VirtualListHost<string, string>(
            arena,
            scrollNode,
            keySelector: static s => s,
            mountItem: static (string item, int _, ref ComponentMountContext ctx, NodeId parent, NodeId before, ref WowUI.Core.DisposableBag _) =>
            {
                var n = ctx.Arena.CreateNode(ElementTag.Div, item);
                ctx.Arena.InsertBefore(parent, n, before);
            },
            options: new VirtualListOptions
            {
                FallbackViewportHeight = 200f,
                ItemHeightProvider = i => 40f + (i % 3) * 10f
            },
            scheduler: scheduler);
        vhost.SetItems(backingList);

        // Shrink external list without calling SetItems again -> Refresh / GetItemOffset must auto-resync instead of throwing.
        backingList.RemoveRange(2, 4);
        vhost.Refresh();
        Assert.Equal(2, vhost.ItemCount);
        Assert.Equal(40f, vhost.GetItemOffset(1), precision: 2);

        // Grow external list -> NotifyItemHeightChanged / GetItemOffset must auto-resync cleanly.
        backingList.AddRange(["X", "Y", "Z"]);
        vhost.NotifyItemHeightChanged(4);
        Assert.Equal(5, vhost.ItemCount);
        Assert.True(vhost.GetItemOffset(4) > 0f);
    }

    [Fact]
    public void DeferredStylePercentDimensions_ResolveInsideFlexAndGridOnFirstSinglePassAndClearOnOverride()
    {
        var arena = new NodeArena();
        var layout = new FlexLayoutEngine();

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var shell = arena.CreateNode(ElementTag.Div, "FlexShell");
        var flexHost = arena.CreateNode(ElementTag.Div, "FlexGrowHost");
        var pctBar = arena.CreateNode(ElementTag.Div, "PercentBar");
        var nestedPct = arena.CreateNode(ElementTag.Div, "NestedPercent");
        var gridHost = arena.CreateNode(ElementTag.Div, "GridHost");
        var gridItem = arena.CreateNode(ElementTag.Div, "GridItem");
        var gridInner = arena.CreateNode(ElementTag.Div, "GridInner");

        arena.AppendChild(root, shell);
        arena.AppendChild(shell, flexHost);
        arena.AppendChild(flexHost, pctBar);
        arena.AppendChild(pctBar, nestedPct);
        arena.AppendChild(flexHost, gridHost);
        arena.AppendChild(gridHost, gridItem);
        arena.AppendChild(gridItem, gridInner);

        var clsPct100 = CssAtomRegistry.Intern("p0-pct-100");
        var clsPct50Calc = CssAtomRegistry.Intern("p0-pct-50-calc");
        var clsGrid = CssAtomRegistry.Intern("p0-grid-2col");
        arena.ToggleClass(pctBar, clsPct100, true);
        arena.ToggleClass(nestedPct, clsPct50Calc, true);
        arena.ToggleClass(gridHost, clsPct100, true);
        arena.ToggleClass(gridHost, clsGrid, true);
        arena.ToggleClass(gridInner, clsPct100, true);

        var sb = new StyleSheetBuilder(scopeId: 0);
        sb.Rule(".p0-pct-100").Width(CssLength.Percent(100f)).Height(20f);
        sb.Rule(".p0-pct-50-calc").Width(CssLength.Parse("calc(50% - 10px)")).Height(CssLength.Percent(100f));
        sb.Rule(".p0-grid-2col").Height(40f);
        StyleResolver.AddGlobalStyleSheet(arena, sb.Build());

        StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration { Width = 600f, Height = 300f });
        StyleResolver.SetInlineStyle(arena, shell, new StyleDeclaration { IsFlexRow = true, FlexGrow = 1f });
        StyleResolver.SetInlineStyle(arena, flexHost, new StyleDeclaration { IsFlexRow = false, FlexGrow = 1f });
        ref var gridExt = ref LayoutStyleTable.Edit(arena, gridHost);
        gridExt.Display = LayoutDisplayMode.Grid;
        gridExt.GridTemplateColumns = GridTemplateTracks.From(GridTrackSize.Fr(1f), GridTrackSize.Fr(1f));

        // Single-pass ResolveTree + ComputeLayout (no second ResolveTree hack!):
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 600f, 300f);

        Assert.Equal(600f, arena.GetBoxModel(pctBar).BorderBox.Width, precision: 1);
        Assert.Equal(290f, arena.GetBoxModel(nestedPct).BorderBox.Width, precision: 1);
        Assert.Equal(20f, arena.GetBoxModel(nestedPct).BorderBox.Height, precision: 1);
        Assert.Equal(600f, arena.GetBoxModel(gridHost).BorderBox.Width, precision: 1);
        Assert.Equal(300f, arena.GetBoxModel(gridItem).BorderBox.Width, precision: 1);
        Assert.Equal(300f, arena.GetBoxModel(gridInner).BorderBox.Width, precision: 1);

        // Overriding percentage rule with fixed inline px clears deferred percent cleanly.
        StyleResolver.SetInlineStyle(arena, pctBar, new StyleDeclaration { Width = 180f, Height = 20f });
        layout.ComputeLayout(arena, root, 600f, 300f);
        Assert.Equal(180f, arena.GetBoxModel(pctBar).BorderBox.Width, precision: 1);
        Assert.Equal(80f, arena.GetBoxModel(nestedPct).BorderBox.Width, precision: 1);

        // Clearing inline override restores 100% cleanly.
        StyleResolver.ClearInlineStyle(arena, pctBar);
        layout.ComputeLayout(arena, root, 600f, 300f);
        Assert.Equal(600f, arena.GetBoxModel(pctBar).BorderBox.Width, precision: 1);
    }
}

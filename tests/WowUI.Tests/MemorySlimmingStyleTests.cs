using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WowUI.AntDesign;
using WowUI.ArcDesign;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Web;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Headless verification suite for <c>MEM-01</c>:
/// (1) <see cref="StyleDeclaration"/> hot/cold split, zero-allocation cold reads/None-writes, deep <see cref="StyleDeclaration.Clone"/>, and &lt; 300 KB footprint per 1,000 rules,
/// (2) bounded <see cref="StyleSheetCache"/> theme-generation eviction and <see cref="StyleSheetCache.TrimInactiveThemes"/>,
/// (3) sparse <c>PendingLengthValues</c> dictionary in <c>ArenaStyleState</c> with <c>DestroyNode</c> cleanup, and
/// (4) on-demand component stylesheet registration in <c>UseArcDesign()</c> and <c>UseAntDesign()</c>.
/// </summary>
public sealed class MemorySlimmingStyleTests
{
    private static WowUIDesktopApplicationBuilder CreateHeadlessBuilder()
    {
        var builder = WowUIDesktopApplication.CreateBuilder(["--headless"]);
        builder.Logging.ClearProviders();
        builder.Window.Width = 640;
        builder.Window.Height = 480;
        return builder;
    }

    [Fact]
    public void StyleDeclaration_HotAndColdProperties_RoundTripWithoutEagerColdAlloc_AndDeepClone()
    {
        var hot = new StyleDeclaration
        {
            IsFlexRow = true,
            Width = 120f,
            Height = 40f,
            Gap = 8f,
            FlexGrow = 1f,
            Padding = EdgeInsets.Symmetric(6f, 12f),
            Margin = EdgeInsets.All(4f),
            Border = EdgeInsets.All(1f),
            Background = new ColorRgba(22, 119, 255, 255),
            BorderColor = new ColorRgba(10, 20, 30, 255),
            Color = new ColorRgba(255, 255, 255, 255),
            BorderRadius = 6f,
            FontSize = 14f,
            FontWeight = 600,
            LineHeight = 1.5f,
            FontFamily = "Inter",
            Opacity = 0.9f,
            JustifyContent = 1,
            AlignItems = 2
        };

        // Warm up JIT for cold getters and None setters before checking zero-allocation invariant.
        _ = TouchColdReadsAndNoneWrites(hot);
        var coldHasAny = false;
        var sample = SteadyAllocationMeasure.Sample(() =>
        {
            coldHasAny = TouchColdReadsAndNoneWrites(hot);
        });

        Assert.False(coldHasAny);
        Assert.Equal(0L, sample.Bytes);

        Assert.True(hot.IsFlexRow.Value);
        Assert.Equal(120f, hot.Width.Value);
        Assert.Equal(40f, hot.Height.Value);
        Assert.Equal(8f, hot.Gap.Value);
        Assert.Equal(1f, hot.FlexGrow.Value);
        Assert.Equal(EdgeInsets.Symmetric(6f, 12f), hot.Padding.Value);
        Assert.Equal(EdgeInsets.All(4f), hot.Margin.Value);
        Assert.Equal(EdgeInsets.All(1f), hot.Border.Value);
        Assert.Equal(new ColorRgba(22, 119, 255, 255), hot.Background.Value);
        Assert.Equal(6f, hot.BorderRadius.Value);
        Assert.Equal(14f, hot.FontSize.Value);
        Assert.Equal(600, hot.FontWeight.Value);
        Assert.Equal(1.5f, hot.LineHeight.Value);
        Assert.Equal("Inter", hot.FontFamily);
        Assert.Equal(0.9f, hot.Opacity.Value);
        Assert.Equal((byte)1, hot.JustifyContent.Value);
        Assert.Equal((byte)2, hot.AlignItems.Value);

        // Populate cold properties on a second declaration and verify round-trip + deep Clone() + inline resolution.
        var rich = hot.Clone();
        rich.TranslateX = 10f;
        rich.TranslateY = -5f;
        rich.ScaleX = 1.25f;
        rich.ScaleY = 0.75f;
        rich.RotationDeg = 15f;
        rich.SkewXDeg = 5f;
        rich.OriginXRatio = 0.25f;
        rich.OriginYRatio = 0.75f;
        rich.Direction = LayoutDirection.Rtl;
        rich.PaddingTop = 18f;
        rich.MarginBottom = 22f;
        rich.BorderTop = 3f;
        rich.BorderTopColor = new ColorRgba(250, 80, 80, 255);
        rich.BorderStyle = CssBorderStyle.Dashed;
        rich.TextAlign = CssTextAlign.Center;
        rich.WhiteSpace = CssWhiteSpace.NoWrap;
        rich.TextOverflow = CssTextOverflow.Ellipsis;
        rich.BackgroundGradientCss = "linear-gradient(90deg, #1677ff, #52c41a)";
        rich.FontStyle = CssFontStyle.Italic;
        rich.TextDecorationLine = CssTextDecorationLine.Underline;
        rich.TextTransform = CssTextTransform.Uppercase;
        rich.LetterSpacing = 1.5f;
        rich.WordBreak = CssWordBreak.BreakAll;
        rich.OverflowWrap = CssOverflowWrap.BreakWord;
        rich.TextShadow = new TextShadowToken(1f, 2f, 3f, new ColorRgba(0, 0, 0, 128));
        rich.Visibility = CssVisibility.Hidden;
        rich.PointerEvents = CssPointerEvents.None;
        rich.Cursor = CssCursor.Pointer;
        rich.OutlineWidth = 2f;
        rich.OutlineStyle = CssBorderStyle.Dotted;
        rich.OutlineColor = new ColorRgba(255, 0, 128, 255);
        rich.OutlineOffset = 3f;
        rich.BorderTopLeftRadius = 12f;
        rich.TransformMatrix = new Matrix3x2(1f, 0.1f, -0.1f, 1f, 0f, 0f);
        rich.Transitions = [new TransitionSpec(AnimatableProperty.Opacity, 180f, 0f, CssEasing.EaseInOut)];
        rich.Animation = new AnimationSpec("fade-in", 240f);
        rich.SetCustomProperty("--accent", "#1677ff");
        rich.AddVarBinding("color", "var(--accent)");

        var cloned = rich.Clone();

        // Mutate rich after Clone() to verify deep isolation of _ext reference collections.
        rich.PaddingTop = 99f;
        rich.Transitions = [new TransitionSpec(AnimatableProperty.Background, 500f, 10f, CssEasing.Linear)];
        rich.SetCustomProperty("--accent", "#ff0000");
        rich.AddVarBinding("background", "var(--other)");

        Assert.Equal(18f, cloned.PaddingTop.Value);
        Assert.Single(cloned.Transitions!);
        Assert.Equal(AnimatableProperty.Opacity, cloned.Transitions![0].Property);
        Assert.Equal(180f, cloned.Transitions[0].DurationMs);
        Assert.Equal("fade-in", cloned.Animation.Value.Name);
        Assert.Equal(LayoutDirection.Rtl, cloned.Direction.Value);
        Assert.Equal(CssBorderStyle.Dashed, cloned.BorderStyle.Value);
        Assert.Equal(CssCursor.Pointer, cloned.Cursor.Value);
        Assert.Equal(12f, cloned.BorderTopLeftRadius.Value);

        var arena = new NodeArena();
        var node = arena.CreateNode(ElementTag.Div, "cold-probe");
        StyleResolver.SetInlineStyle(arena, node, cloned);
        var computed = StyleResolver.GetComputedStyle(arena, node);

        Assert.Equal(18f, computed.Padding.Top);
        Assert.Equal(12f, computed.Padding.Left);
        Assert.Equal(22f, computed.Margin.Bottom);
        Assert.Equal(3f, computed.Border.Top);
        Assert.Equal(LayoutDirection.Rtl, computed.Direction);
        Assert.Equal(CssBorderStyle.Dashed, computed.BorderStyle);
        Assert.Equal(CssTextAlign.Center, computed.TextAlign);
        Assert.Equal(CssWhiteSpace.NoWrap, computed.WhiteSpace);
        Assert.Equal(CssTextOverflow.Ellipsis, computed.TextOverflow);
        Assert.Equal(CssFontStyle.Italic, computed.FontStyle);
        Assert.Equal(CssTextDecorationLine.Underline, computed.TextDecorationLine);
        Assert.Equal(CssTextTransform.Uppercase, computed.TextTransform);
        Assert.Equal(1.5f, computed.LetterSpacing);
        Assert.Equal(CssVisibility.Hidden, computed.Visibility);
        Assert.Equal(CssPointerEvents.None, computed.PointerEvents);
        Assert.Equal(CssCursor.Pointer, computed.Cursor);
        Assert.Equal(10f, computed.TranslateX);
        Assert.Equal(-5f, computed.TranslateY);
        Assert.True(computed.HasTransformMatrix);

        // CopyFrom(hot) clears extended cold fields cleanly.
        cloned.CopyFrom(hot);
        Assert.False(cloned.PaddingTop.HasValue);
        Assert.Null(cloned.Transitions);
        Assert.False(cloned.Direction.HasValue);
    }

    private static bool TouchColdReadsAndNoneWrites(StyleDeclaration decl)
    {
        decl.WidthLength = Optional<CssLength>.None;
        decl.HeightLength = Optional<CssLength>.None;
        decl.GapLength = Optional<CssLength>.None;
        decl.PaddingLength = Optional<CssEdgeInsets>.None;
        decl.MarginLength = Optional<CssEdgeInsets>.None;
        decl.BorderLength = Optional<CssEdgeInsets>.None;
        decl.BorderRadiusLength = Optional<CssLength>.None;
        decl.FontSizeLength = Optional<CssLength>.None;
        decl.PaddingTop = Optional<float>.None;
        decl.MarginLeft = Optional<float>.None;
        decl.BackgroundGradientCss = Optional<string?>.None;
        decl.BorderTopLeftRadius = Optional<float>.None;
        decl.Transitions = null;
        decl.Animation = Optional<AnimationSpec>.None;

        return decl.WidthLength.HasValue
            || decl.TranslateX.HasValue
            || decl.ScaleX.HasValue
            || decl.RotationDeg.HasValue
            || decl.Direction.HasValue
            || decl.BoxShadow.HasValue
            || decl.BorderTop.HasValue
            || decl.TextAlign.HasValue
            || decl.WhiteSpace.HasValue
            || decl.TextOverflow.HasValue
            || decl.PaddingTop.HasValue
            || decl.BorderStyle.HasValue
            || decl.FontStyle.HasValue
            || decl.Visibility.HasValue
            || decl.Cursor.HasValue
            || decl.OutlineWidth.HasValue
            || decl.BorderTopLeftRadius.HasValue
            || decl.Transitions is not null
            || decl.Animation.HasValue;
    }

    [Fact]
    public void StyleDeclaration_OneThousandSimpleRules_FootprintUnder300KB()
    {
        var cls = CssAtomRegistry.Intern("mem01-simple-rule");
        var selector = StyleSelector.ForClass(cls);
        var bg = new ColorRgba(22, 119, 255, 255);
        var fg = new ColorRgba(255, 255, 255, 255);
        var border = new ColorRgba(217, 217, 217, 255);

        // JIT warmup
        for (var w = 0; w < 4; w++)
        {
            _ = CreateSimpleHotRule(selector, bg, fg, border, w);
        }

        const int ruleCount = 1_000;
        var rules = new StyleRule[ruleCount];
        var beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < ruleCount; i++)
        {
            rules[i] = CreateSimpleHotRule(selector, bg, fg, border, i);
        }
        var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        GC.KeepAlive(rules);

        Assert.True(
            allocatedBytes < 300 * 1024,
            $"Expected 1,000 simple hot StyleRules to allocate < 300 KB (vs ~1.7 MB pre-MEM-01), actual: {allocatedBytes} bytes.");
    }

    private static StyleRule CreateSimpleHotRule(
        StyleSelector selector,
        ColorRgba bg,
        ColorRgba fg,
        ColorRgba border,
        int order)
    {
        var decl = new StyleDeclaration
        {
            IsFlexRow = true,
            Width = 120f,
            WidthLength = Optional<CssLength>.None,
            Height = 36f,
            HeightLength = Optional<CssLength>.None,
            Padding = EdgeInsets.Symmetric(4f, 12f),
            PaddingLength = Optional<CssEdgeInsets>.None,
            Border = EdgeInsets.All(1f),
            Background = bg,
            BorderColor = border,
            Color = fg,
            BorderRadius = 6f,
            FontSize = 14f,
            Opacity = 1f
        };
        return new StyleRule(selector, decl, order);
    }

    [Fact]
    public void StyleSheetCache_TwentyThemeSwitches_StaysBounded_AndTrimInactiveThemesPreservesActive()
    {
        var cache = new StyleSheetCache();
        const int componentCount = 12;
        var keys = new ComponentStyleKey[componentCount];
        var classes = new ushort[componentCount];
        for (var c = 0; c < componentCount; c++)
        {
            keys[c] = ComponentStyleKey.Register($"MEM01.CacheScope.{c}");
            classes[c] = CssAtomRegistry.Intern($"mem01-cache-cls-{c}");
        }

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "cache-root");
        var probe = arena.CreateNode(ElementTag.Div, "cache-probe");
        arena.AppendChild(root, probe);
        StyleResolver.SetNodeScope(arena, probe, keys[0].ScopeId);
        arena.ToggleClass(probe, classes[0], true);

        ResolvedTheme firstTheme = default;
        ResolvedTheme lastTheme = default;
        StyleSheetHandle firstHandle = default;

        for (var t = 0; t < 20; t++)
        {
            var theme = ThemeEngine.Resolve(new ThemeConfig
            {
                Algorithms = (t & 1) == 0 ? [ThemeAlgorithm.Default] : [ThemeAlgorithm.Dark],
                Token = new SeedTokenPatch
                {
                    ColorPrimary = new ColorRgba((byte)(15 + (t * 11)), (byte)(90 + (t * 7)), (byte)(240 - (t * 9)), 255)
                }
            });
            if (t == 0) firstTheme = theme;
            lastTheme = theme;

            var alias = theme.Alias;
            for (var c = 0; c < componentCount; c++)
            {
                var scopeKey = keys[c];
                var cls = classes[c];
                var handle = cache.GetOrCreate(in theme, scopeKey, in alias, 0u, (in AliasToken tok) =>
                {
                    var css = new StyleSheetBuilder(scopeKey.ScopeId);
                    css.Rule(cls).Background(tok.ColorPrimary).Color(tok.ColorTextLightSolid);
                    return css.Build();
                });

                if (t == 0 && c == 0)
                {
                    firstHandle = handle;
                    Assert.True(cache.TryGetSheet(handle, out var earlySheet) && earlySheet is not null);
                    // Registering in arena keeps the sheet reference alive directly on ArenaStyleState even after cache eviction.
                    StyleResolver.RegisterScopedStyleSheet(arena, earlySheet!);
                }
            }
        }

        // Across 20 * 12 = 240 total sheets, retention is strictly bounded by MaxRetainedThemes and MaxCachedSheets.
        Assert.True(cache.CachedSheetCount <= cache.MaxRetainedThemes * componentCount);
        Assert.True(cache.CachedSheetCount <= cache.MaxCachedSheets);
        Assert.False(cache.TryGetSheet(firstHandle, out _));

        // Arena still holds the ResolvedStyleSheet reference directly and resolves against it without error.
        StyleResolver.ResolveTree(arena, root);
        Assert.Equal(firstTheme.Alias.ColorPrimary.Packed, arena.GetVisualStyle(probe).BackgroundRgba);

        // TrimInactiveThemes evicts all historical generations except the active theme.
        cache.TrimInactiveThemes(lastTheme.ThemeHash);
        Assert.Equal(componentCount, cache.CachedSheetCount);

        cache.Clear();
        Assert.Equal(0, cache.CachedSheetCount);
    }

    [Fact]
    public void ArenaStyleState_SparsePendingLengths_ResolvesRelativeUnits_AndCleansUpOnDestroyNode()
    {
        var arena = new NodeArena(initialCapacity: 2048);
        StyleResolver.SetRootFontSize(arena, 16f);

        var clsRoot = CssAtomRegistry.Intern("mem01-rel-root");
        var clsFixed = CssAtomRegistry.Intern("mem01-rel-fixed");
        var clsPercent = CssAtomRegistry.Intern("mem01-rel-pct");
        var clsEmRem = CssAtomRegistry.Intern("mem01-rel-emrem");
        var clsCalc = CssAtomRegistry.Intern("mem01-rel-calc");

        var builder = new StyleSheetBuilder(0);
        builder.Rule(clsRoot).Width(400f).Height(300f).FontSize(20f);
        builder.Rule(clsFixed).Width(80f).Height(24f).Padding(4f);
        builder.Rule(clsPercent).Width(CssLength.Percent(50f)).Height(CssLength.Percent(25f));
        builder.Rule(clsEmRem).Padding(CssLength.Em(2f)).Gap(CssLength.Rem(1.5f));
        builder.Rule(clsCalc).Width(CssLength.Calc(px: -20f, percent: 100f));
        StyleResolver.AddGlobalStyleSheet(arena, builder.Build());

        var root = arena.CreateNode(ElementTag.Root, "root");
        arena.ToggleClass(root, clsRoot, true);

        for (var i = 0; i < 256; i++)
        {
            var fixedNode = arena.CreateNode(ElementTag.Div);
            arena.ToggleClass(fixedNode, clsFixed, true);
            arena.AppendChild(root, fixedNode);
        }

        StyleResolver.ResolveTree(arena, root);
        Assert.Equal(0, StyleResolver.GetPendingLengthNodeCount(arena));

        var pctNode = arena.CreateNode(ElementTag.Div, "pct");
        arena.ToggleClass(pctNode, clsPercent, true);
        arena.AppendChild(root, pctNode);

        var emRemNode = arena.CreateNode(ElementTag.Div, "em-rem");
        arena.ToggleClass(emRemNode, clsEmRem, true);
        arena.AppendChild(root, emRemNode);

        var calcNode = arena.CreateNode(ElementTag.Div, "calc");
        arena.ToggleClass(calcNode, clsCalc, true);
        arena.AppendChild(root, calcNode);

        StyleResolver.ResolveTree(arena, root);
        Assert.Equal(3, StyleResolver.GetPendingLengthNodeCount(arena));
        Assert.Equal(200f, arena.GetLayoutSpec(pctNode).Width, precision: 2);
        Assert.Equal(75f, arena.GetLayoutSpec(pctNode).Height, precision: 2);
        Assert.Equal(40f, arena.GetLayoutSpec(emRemNode).Padding.Left, precision: 2);
        Assert.Equal(24f, arena.GetLayoutSpec(emRemNode).Gap, precision: 2);
        Assert.Equal(380f, arena.GetLayoutSpec(calcNode).Width, precision: 2);

        // Root font-size update re-resolves rem node via sparse pending dictionary.
        StyleResolver.SetRootFontSize(arena, 20f);
        _ = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(30f, arena.GetLayoutSpec(emRemNode).Gap, precision: 2);

        // Switching pctNode to fixed px removes its sparse dictionary entry.
        arena.ToggleClass(pctNode, clsPercent, false);
        arena.ToggleClass(pctNode, clsFixed, true);
        _ = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(2, StyleResolver.GetPendingLengthNodeCount(arena));
        Assert.Equal(80f, arena.GetLayoutSpec(pctNode).Width, precision: 2);

        // Destroying the remaining relative-length nodes cleans up all sparse entries.
        arena.DestroySubtree(emRemNode);
        Assert.Equal(1, StyleResolver.GetPendingLengthNodeCount(arena));
        arena.DestroySubtree(calcNode);
        Assert.Equal(0, StyleResolver.GetPendingLengthNodeCount(arena));
    }

    [Fact]
    public void UseArcDesign_DefaultOnDemandMode_RegistersOnlyFoundationAndMountedScopes_AndSwitchesThemes()
    {
        var builder = CreateHeadlessBuilder();
        builder.UseArcDesign(o => o.Theme = ArcThemeConfig.LightDefault);
        using var app = builder.Build();
        using var session = app.CreateSession<SingleArcButtonRoot>();
        var root = Assert.IsType<SingleArcButtonRoot>(session.RootComponent);
        var provider = app.Services.GetRequiredService<ArcConfigProvider>();

        _ = session.RenderFrame(16.0);

        // Only ArcThemeProvider, ArcIcon, and the mounted ArcButton scope are registered (not all 276 components).
        Assert.True(StyleResolver.HasScopedStyleSheet(session.Arena, ArcThemeProvider.StyleKey.ScopeId));
        Assert.True(StyleResolver.HasScopedStyleSheet(session.Arena, ArcIcon.StyleKey.ScopeId));
        Assert.True(StyleResolver.HasScopedStyleSheet(session.Arena, ArcButton.StyleKey.ScopeId));
        Assert.False(StyleResolver.HasScopedStyleSheet(session.Arena, ArcRating.StyleKey.ScopeId));
        Assert.False(StyleResolver.HasScopedStyleSheet(session.Arena, ArcSplitButton.StyleKey.ScopeId));
        Assert.True(StyleResolver.GetRegisteredScopedStyleSheetCount(session.Arena) <= 4);

        var lightClear = session.Pipeline.ClearColorRgba;
        var lightBtnText = StyleResolver.GetComputedStyle(session.Arena, root.Button.RootNode).TextColorRgba;

        provider.SetAppearance(ArcAppearance.Dark);
        _ = session.RenderFrame(16.0);

        Assert.NotEqual(lightClear, session.Pipeline.ClearColorRgba);
        var darkAlias = provider.Theme.Value.Alias;
        Assert.Equal(ArcGlobalToken.FromAlias(in darkAlias).Background.Packed, session.Pipeline.ClearColorRgba);
        Assert.NotEqual(lightBtnText, StyleResolver.GetComputedStyle(session.Arena, root.Button.RootNode).TextColorRgba);
        Assert.False(StyleResolver.HasScopedStyleSheet(session.Arena, ArcRating.StyleKey.ScopeId));
        Assert.True(StyleResolver.GetRegisteredScopedStyleSheetCount(session.Arena) <= 4);
    }

    [Fact]
    public void UseAntDesign_DefaultOnDemandMode_LazilyResolvesMountedScopes_AndUpdatesOnThemeSwitch()
    {
        var builder = CreateHeadlessBuilder();
        builder.UseAntDesign();
        using var app = builder.Build();
        using var session = app.CreateSession<AntButtonAndCardRoot>();
        var root = Assert.IsType<AntButtonAndCardRoot>(session.RootComponent);
        var provider = app.Services.GetRequiredService<ConfigProvider>();

        _ = session.RenderFrame(16.0);

        var light = provider.Theme.Value;
        Assert.True(StyleResolver.HasScopedStyleSheet(session.Arena, ButtonStyles.StyleKey.ScopeId));
        Assert.True(StyleResolver.HasScopedStyleSheet(session.Arena, CardStyles.StyleKey.ScopeId));
        Assert.False(StyleResolver.HasScopedStyleSheet(session.Arena, TableStyles.StyleKey.ScopeId));
        Assert.False(StyleResolver.HasScopedStyleSheet(session.Arena, AntCalendar.StyleKey.ScopeId));
        Assert.True(StyleResolver.GetRegisteredScopedStyleSheetCount(session.Arena) <= 5);

        Assert.Equal(light.Alias.ColorPrimary.Packed, StyleResolver.GetComputedStyle(session.Arena, root.Button.RootNode).BackgroundRgba);
        Assert.Equal(light.Alias.ColorBgContainer.Packed, StyleResolver.GetComputedStyle(session.Arena, root.Card.RootNode).BackgroundRgba);

        provider.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        _ = session.RenderFrame(16.0);
        _ = session.RenderFrame(16.0);

        var dark = provider.Theme.Value;
        Assert.NotEqual(light.Alias.ColorBgContainer.Packed, dark.Alias.ColorBgContainer.Packed);
        Assert.Equal(dark.Alias.ColorPrimary.Packed, StyleResolver.GetComputedStyle(session.Arena, root.Button.RootNode).BackgroundRgba);
        Assert.Equal(dark.Alias.ColorBgContainer.Packed, StyleResolver.GetComputedStyle(session.Arena, root.Card.RootNode).BackgroundRgba);
        Assert.False(StyleResolver.HasScopedStyleSheet(session.Arena, TableStyles.StyleKey.ScopeId));
        Assert.True(StyleResolver.GetRegisteredScopedStyleSheetCount(session.Arena) <= 5);

        // Eager opt-in remains available when explicitly configured.
        var eagerBuilder = CreateHeadlessBuilder();
        eagerBuilder.UseAntDesign(o => o.EagerRegisterAllStyleSheets = true);
        using var eagerApp = eagerBuilder.Build();
        using var eagerSession = eagerApp.CreateSession<AntButtonAndCardRoot>();
        _ = eagerSession.RenderFrame(16.0);
        Assert.True(StyleResolver.GetRegisteredScopedStyleSheetCount(eagerSession.Arena) >= 70);
        Assert.True(StyleResolver.HasScopedStyleSheet(eagerSession.Arena, TableStyles.StyleKey.ScopeId));
    }

    [Fact]
    public async Task Issue78_EqualCountReplacement_ImmediatelyFreesPipelineImageAndScrollMetadata_AndDynamicElementIdsDoNotExhaustCssAtomRegistry()
    {
        // 1. 1:1 equal-count node replacement must cancel in-flight image Cts and prune pipeline/scroll side tables immediately
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new SkiaWasmRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        CancellationToken observedToken = default;
        var inFlightGate = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fetchExited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loader = new AsyncImageLoader(
            pipeline.Images,
            decoder: null,
            dispatcher: null,
            onImageReady: null,
            httpFetcher: async (_, ct) =>
            {
                observedToken = ct;
                try
                {
                    return await inFlightGate.Task.WaitAsync(ct).ConfigureAwait(false);
                }
                finally
                {
                    fetchExited.TrySetResult();
                }
            },
            diskCache: null);

        var (oldChild, callbackOwnerWeak) = AttachTrackedSubtree(arena, root, pipeline, loader);
        _ = pipeline.TickFrame(root, 400f, 300f);
        var activeBefore = arena.ActiveCount;
        Assert.Equal(1, NodeImageBinding.GetActiveBindingCount(arena));
        Assert.Equal(1, LayoutStyleTable.GetScrollOffsetListenerCount(arena));
        Assert.Equal(1, LayoutStyleTable.GetScrollBoundsListenerCount(arena));
        Assert.False(observedToken.IsCancellationRequested);

        // Perform 1:1 equal-count replacement within the same frame (ActiveCount unchanged!)
        arena.DestroySubtree(oldChild);
        var replacement = arena.CreateNode(ElementTag.Div, "replacement");
        arena.AppendChild(root, replacement);
        Assert.Equal(activeBefore, arena.ActiveCount);

        // Even before the next TickFrame, NodeDestroyed hooks immediately canceled the HTTP Cts and cleared side tables
        Assert.True(observedToken.IsCancellationRequested);
        Assert.Equal(0, NodeImageBinding.GetActiveBindingCount(arena));
        Assert.Equal(0, LayoutStyleTable.GetScrollOffsetListenerCount(arena));
        Assert.Equal(0, LayoutStyleTable.GetScrollBoundsListenerCount(arena));
        Assert.True(pipeline.NeedsFrame(root, 400f, 300f));

        _ = pipeline.TickFrame(root, 400f, 300f);
        inFlightGate.TrySetCanceled();
        await fetchExited.Task;
        await Task.Yield();

        for (var gc = 0; gc < 4 && callbackOwnerWeak.IsAlive; gc++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(callbackOwnerWeak.IsAlive);

        // 2. > 70,000 unique dynamic business IDs (> 65,535 ushort limit) must add 0 atoms to CssAtomRegistry
        // while preserving GetElementId, cleanup on destroy, and #id selector matching regardless of registration order
        var idProbe = arena.CreateNode(ElementTag.Div, "id-probe");
        arena.AppendChild(root, idProbe);

        // Set #id BEFORE StyleSelector.Parse("#issue78-late-banner") interns the selector atom
        var lateBanner = arena.CreateNode(ElementTag.Div, "late-banner");
        arena.AppendChild(root, lateBanner);
        StyleResolver.SetElementId(arena, lateBanner, "issue78-late-banner");
        Assert.Equal("issue78-late-banner", StyleResolver.GetElementId(arena, lateBanner));
        Assert.False(CssAtomRegistry.TryGetId("issue78-late-banner", out _));

        for (var i = 0; i < 70_000; i++)
        {
            var dynamicId = $"issue78-msg-row-{i}";
            StyleResolver.SetElementId(arena, idProbe, dynamicId);
            if ((i & 4095) == 0 || i == 69_999)
            {
                Assert.False(CssAtomRegistry.TryGetId(dynamicId, out _));
            }
        }
        Assert.Equal("issue78-msg-row-69999", StyleResolver.GetElementId(arena, idProbe));
        Assert.True(CssAtomRegistry.Count < ushort.MaxValue);

        // Registering a stylesheet with #issue78-late-banner AFTER SetElementId still resolves and matches cleanly
        var idSheet = new StyleSheetBuilder(scopeId: 0);
        idSheet.Rule("#issue78-late-banner").Background(ColorRgba.FromHex("#722ED1"));
        StyleResolver.AddGlobalStyleSheet(arena, idSheet.Build());
        StyleResolver.ResolveTree(arena, root);
        Assert.Equal(ColorRgba.FromHex("#722ED1").Packed, arena.GetVisualStyle(lateBanner).BackgroundRgba);

        arena.DestroySubtree(idProbe);
        Assert.Null(StyleResolver.GetElementId(arena, idProbe));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (NodeId Child, WeakReference OwnerWeak) AttachTrackedSubtree(
        NodeArena arena,
        NodeId root,
        RenderFramePipeline pipeline,
        AsyncImageLoader loader)
    {
        var owner = new object();
        var child = arena.CreateNode(ElementTag.Div, "ephemeral");
        arena.AppendChild(root, child);
        arena.SetBoundaries(child, NodeBoundaryFlags.RepaintBoundary);

        var ext = new ExtendedLayoutStyle();
        ext.SetOverflow(OverflowMode.Scroll);
        LayoutStyleTable.SetStyle(arena, child, in ext);
        LayoutStyleTable.AddScrollOffsetListener(arena, child, (_, _) => GC.KeepAlive(owner));
        LayoutStyleTable.AddScrollBoundsListener(arena, child, (_, _) => GC.KeepAlive(owner));

        pipeline.SetNodeTextStyle(child, new TextParagraphStyle { FontWeight = 600 });
        pipeline.SetNodeClip(child, enabled: true, radius: 4f);
        pipeline.SetNodeTransform(child, Matrix3x2.CreateTranslation(2f, 3f));
        pipeline.SetNodeBoxShadow(child, new BoxShadowEffect(0f, 2f, 6f, 0f, 0x33000000u));
        pipeline.SetNodeBackgroundGradient(child, LinearGradientBrush.FromAngle(90f, [new GradientStop(0f, 0xFF1677FFu), new GradientStop(1f, 0xFF722ED1u)]));

        NodeImageBinding.BindSource(
            arena,
            child,
            "https://example.invalid/issue78-inflight.png",
            ImageFit.Cover,
            fallback: null,
            onLoaded: (_, _) => GC.KeepAlive(owner),
            onError: () => GC.KeepAlive(owner),
            loaderOverride: loader,
            pipelineOverride: pipeline);

        return (child, new WeakReference(owner));
    }

    public sealed class SingleArcButtonRoot : WowComponent
    {
        public ArcButton Button { get; } = new() { Text = "Arc Go" };

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "arc-single-root");
            ctx.MountChild(Button, root, ref disposables);
            return root;
        }
    }

    public sealed class AntButtonAndCardRoot : WowComponent
    {
        public AntButton Button { get; } = new() { Type = AntButtonType.Primary, Text = "Submit" };
        public AntCard Card { get; } = new() { Title = "Summary" };

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "ant-mixed-root");
            ctx.MountChild(Button, root, ref disposables);
            ctx.MountChild(Card, root, ref disposables);
            return root;
        }
    }
}

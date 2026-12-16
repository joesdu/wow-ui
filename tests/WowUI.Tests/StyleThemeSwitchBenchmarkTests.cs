using System.Diagnostics;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Style;
using Xunit;
using Xunit.Abstractions;

namespace WowUI.Tests;

[CollectionDefinition(nameof(ThemeSwitchBenchmarkGroup), DisableParallelization = true)]
public sealed class ThemeSwitchBenchmarkGroup;

[Collection(nameof(ThemeSwitchBenchmarkGroup))]
public sealed class StyleThemeSwitchBenchmarkTests(ITestOutputHelper output)
{
    private const int BenchmarkNodeTarget = 10_000;

    private sealed class TenThousandNodeFixture
    {
        public readonly NodeArena Arena = new(initialCapacity: 12_000);
        public readonly StyleSheetCache Cache = new();
        public readonly ThemeSwitchCoordinator Coordinator = new();
        public readonly NodeId Root;
        public readonly NodeId SampleCard;
        public readonly NodeId SampleButton;
        public readonly NodeId SampleBadge;
        public readonly NodeId SampleLabel;

        public readonly ComponentStyleKey CardKey = ComponentStyleKey.Register("M209BenchCard");
        public readonly ComponentStyleKey ButtonKey = ComponentStyleKey.Register("M209BenchButton");
        public readonly ComponentStyleKey BadgeKey = ComponentStyleKey.Register("M209BenchBadge");
        public readonly ComponentStyleKey TextKey = ComponentStyleKey.Register("M209BenchText");

        public int MountedFactoryCalls;
        public int UnmountedFactoryCalls;
        public int CardFactoryCalls;
        public int ButtonFactoryCalls;
        public int BadgeFactoryCalls;
        public int TextFactoryCalls;

        public TenThousandNodeFixture(int unmountedTypeCount = 20)
        {
            var clsCard = CssAtomRegistry.Intern("m209-card");
            var clsBtn = CssAtomRegistry.Intern("m209-btn");
            var clsPrimary = CssAtomRegistry.Intern("m209-primary");
            var clsBadge = CssAtomRegistry.Intern("m209-badge");
            var clsLabel = CssAtomRegistry.Intern("m209-label");

            Coordinator.RegisterComponentType(CardKey, (in AliasToken token) =>
            {
                var t = token;
                CardFactoryCalls++;
                MountedFactoryCalls++;
                var css = new StyleSheetBuilder(CardKey.ScopeId);
                css.Rule(clsCard)
                    .Background(t.ColorBgContainer)
                    .Border(1f, t.ColorBorderSecondary)
                    .BorderRadius(t.BorderRadiusLG)
                    .Padding(t.PaddingMD)
                    .Color(t.ColorText)
                    .When(ElementStateFlags.Hover, r => r.BorderColor(t.ColorPrimaryBorderHover));
                return css.Build();
            });

            Coordinator.RegisterComponentType<ButtonToken>(ButtonKey, (in ButtonToken token) =>
            {
                var t = token;
                ButtonFactoryCalls++;
                MountedFactoryCalls++;
                var css = new StyleSheetBuilder(ButtonKey.ScopeId);
                css.Rule(clsBtn)
                    .Height(t.ControlHeight)
                    .Padding(0f, t.PaddingInline)
                    .BorderRadius(t.BorderRadius)
                    .Background(t.Alias.ColorBgContainer)
                    .Border(1f, t.Alias.ColorBorder)
                    .Color(t.Alias.ColorText)
                    .When(ElementStateFlags.Hover, r => r.BorderColor(t.Alias.ColorPrimaryHover));
                css.Rule(clsBtn, clsPrimary)
                    .Background(t.Alias.ColorPrimary)
                    .BorderColor(t.Alias.ColorPrimary)
                    .Color(t.PrimaryColor)
                    .When(ElementStateFlags.Hover, r => r.Background(t.Alias.ColorPrimaryHover))
                    .When(ElementStateFlags.Active, r => r.Background(t.Alias.ColorPrimaryActive));
                return css.Build();
            });

            Coordinator.RegisterComponentType(BadgeKey, (in AliasToken t) =>
            {
                BadgeFactoryCalls++;
                MountedFactoryCalls++;
                var css = new StyleSheetBuilder(BadgeKey.ScopeId);
                css.Rule(clsBadge)
                    .Background(t.ColorSuccessBg)
                    .Border(1f, t.ColorSuccessBorder)
                    .BorderRadius(t.BorderRadiusSM)
                    .Color(t.ColorSuccessText)
                    .FontSize(t.FontSizeSM);
                return css.Build();
            });

            Coordinator.RegisterComponentType(TextKey, (in AliasToken t) =>
            {
                TextFactoryCalls++;
                MountedFactoryCalls++;
                var css = new StyleSheetBuilder(TextKey.ScopeId);
                css.Rule(clsLabel)
                    .Color(t.ColorTextSecondary)
                    .FontSize(t.FontSize);
                return css.Build();
            });

            // Register 20 unmounted component types that MUST NEVER be evaluated while unmounted
            for (var u = 0; u < unmountedTypeCount; u++)
            {
                var unmountedKey = ComponentStyleKey.Register($"M209UnmountedType_{u}");
                var clsUnused = CssAtomRegistry.Intern($"m209-unused-{u}");
                Coordinator.RegisterComponentType(unmountedKey, (in AliasToken t) =>
                {
                    UnmountedFactoryCalls++;
                    var css = new StyleSheetBuilder(unmountedKey.ScopeId);
                    css.Rule(clsUnused).Background(t.ColorBgElevated).Color(t.ColorText);
                    return css.Build();
                });
            }

            // Build exact 10,000-node tree:
            // 1 Root + 2,499 composite cards * 4 nodes (card + button + badge + label) = 9,997 + 3 trailing badges = 10,000 nodes
            Root = Arena.CreateNode(ElementTag.Root, "BenchRoot");
            StyleResolver.SetNodeScope(Arena, Root, CardKey.ScopeId);
            Coordinator.MountComponentType(CardKey);

            var compositeCount = (BenchmarkNodeTarget - 4) / 4; // 2,499 * 4 = 9,996 -> + 1 root + 3 extras = 10,000
            NodeId sampleCard = NodeId.None;
            NodeId sampleButton = NodeId.None;
            NodeId sampleBadge = NodeId.None;
            NodeId sampleLabel = NodeId.None;

            for (var i = 0; i < compositeCount; i++)
            {
                var card = Arena.CreateNode(ElementTag.Div);
                StyleResolver.SetNodeScope(Arena, card, CardKey.ScopeId);
                Arena.ToggleClass(card, clsCard, true);
                Arena.AppendChild(Root, card);
                Coordinator.MountComponentType(CardKey);

                var btn = Arena.CreateNode(ElementTag.Button);
                StyleResolver.SetNodeScope(Arena, btn, ButtonKey.ScopeId);
                Arena.ToggleClass(btn, clsBtn, true);
                Arena.ToggleClass(btn, clsPrimary, true);
                Arena.AppendChild(card, btn);
                Coordinator.MountComponentType(ButtonKey);

                var badge = Arena.CreateNode(ElementTag.Span);
                StyleResolver.SetNodeScope(Arena, badge, BadgeKey.ScopeId);
                Arena.ToggleClass(badge, clsBadge, true);
                Arena.AppendChild(card, badge);
                Coordinator.MountComponentType(BadgeKey);

                var label = Arena.CreateNode(ElementTag.Text);
                StyleResolver.SetNodeScope(Arena, label, TextKey.ScopeId);
                Arena.ToggleClass(label, clsLabel, true);
                Arena.AppendChild(card, label);
                Coordinator.MountComponentType(TextKey);

                if (i == compositeCount / 2)
                {
                    sampleCard = card;
                    sampleButton = btn;
                    sampleBadge = badge;
                    sampleLabel = label;
                }
            }

            // 3 extra leaf nodes to hit exact 10,000 active nodes
            for (var e = 0; e < 3; e++)
            {
                var extra = Arena.CreateNode(ElementTag.Span);
                StyleResolver.SetNodeScope(Arena, extra, BadgeKey.ScopeId);
                Arena.ToggleClass(extra, clsBadge, true);
                Arena.AppendChild(Root, extra);
                Coordinator.MountComponentType(BadgeKey);
            }

            SampleCard = sampleCard;
            SampleButton = sampleButton;
            SampleBadge = sampleBadge;
            SampleLabel = sampleLabel;
        }
    }

    [Fact]
    public void SwitchTheme_EvaluatesOnlyMountedComponentTypes_SkipsUnmountedAndUpdatesAll10000Nodes()
    {
        var fx = new TenThousandNodeFixture(unmountedTypeCount: 20);
        Assert.Equal(BenchmarkNodeTarget, fx.Arena.ActiveCount);
        Assert.Equal(24, fx.Coordinator.RegisteredComponentTypeCount);
        Assert.Equal(4, fx.Coordinator.MountedComponentTypeCount);

        var light = ThemeEngine.Resolve();
        var dark = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        var darkCompact = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact] });

        // 1. Initial Light theme mount: evaluates ONLY 4 mounted component types, 0 unmounted!
        var initStats = fx.Coordinator.SwitchTheme(fx.Arena, fx.Root, in light, fx.Cache);
        Assert.Equal(BenchmarkNodeTarget, initStats.NodesResolved);
        Assert.Equal(4, initStats.MountedComponentTypeCount);
        Assert.Equal(20, initStats.UnmountedComponentTypeCount);
        Assert.Equal(4, initStats.StyleSheetsEvaluated);
        Assert.Equal(0, initStats.StyleSheetsReusedFromCache);
        Assert.Equal(4, fx.MountedFactoryCalls);
        Assert.Equal(0, fx.UnmountedFactoryCalls);
        Assert.Equal(light.Alias.ColorBgContainer.Packed, fx.Arena.GetVisualStyle(fx.SampleCard).BackgroundRgba);
        Assert.Equal(light.Alias.ColorPrimary.Packed, fx.Arena.GetVisualStyle(fx.SampleButton).BackgroundRgba);
        Assert.Equal(light.Alias.ColorSuccessBg.Packed, fx.Arena.GetVisualStyle(fx.SampleBadge).BackgroundRgba);
        Assert.Equal(light.Alias.ColorTextSecondary.Packed, fx.Arena.GetVisualStyle(fx.SampleLabel).TextColorRgba);
        Assert.Equal(light.ThemeHash, fx.Arena.GetVisualStyle(fx.SampleCard).ThemeHash);

        // 2. Cold Light -> Dark switch: 4 mounted stylesheets evaluated (NOT 10,000!), 0 unmounted, PaintOnly (skips layout!)
        var darkStats = fx.Coordinator.SwitchTheme(fx.Arena, fx.Root, in dark, fx.Cache);
        Assert.Equal(BenchmarkNodeTarget, darkStats.NodesResolved);
        Assert.Equal(4, darkStats.StyleSheetsEvaluated);
        Assert.Equal(0, darkStats.StyleSheetsReusedFromCache);
        Assert.Equal(8, fx.MountedFactoryCalls);
        Assert.Equal(0, fx.UnmountedFactoryCalls);
        Assert.False(darkStats.LayoutRequired);
        Assert.Equal(StyleChangeImpact.PaintOnly, darkStats.Impact);
        Assert.Equal(dark.Alias.ColorBgContainer.Packed, fx.Arena.GetVisualStyle(fx.SampleCard).BackgroundRgba);
        Assert.Equal(dark.Alias.ColorPrimary.Packed, fx.Arena.GetVisualStyle(fx.SampleButton).BackgroundRgba);
        Assert.Equal(dark.Alias.ColorSuccessBg.Packed, fx.Arena.GetVisualStyle(fx.SampleBadge).BackgroundRgba);
        Assert.Equal(dark.Alias.ColorTextSecondary.Packed, fx.Arena.GetVisualStyle(fx.SampleLabel).TextColorRgba);
        Assert.Equal(dark.ThemeHash, fx.Arena.GetVisualStyle(fx.SampleCard).ThemeHash);

        // 3. Warm Dark -> Light revisit: 0 factory evaluations, all 4 reused from StyleSheetCache, PaintOnly!
        var warmLightStats = fx.Coordinator.SwitchTheme(fx.Arena, fx.Root, in light, fx.Cache);
        Assert.Equal(0, warmLightStats.StyleSheetsEvaluated);
        Assert.Equal(4, warmLightStats.StyleSheetsReusedFromCache);
        Assert.Equal(8, fx.MountedFactoryCalls);
        Assert.False(warmLightStats.LayoutRequired);
        Assert.Equal(light.Alias.ColorBgContainer.Packed, fx.Arena.GetVisualStyle(fx.SampleCard).BackgroundRgba);

        // 4. Unmount all instances of TextKey -> next brand-new theme evaluates ONLY 3 remaining mounted types!
        var textInstances = fx.Coordinator.GetMountedInstanceCount(fx.TextKey.ScopeId);
        for (var i = 0; i < textInstances; i++)
        {
            fx.Coordinator.UnmountComponentType(fx.TextKey);
        }
        Assert.Equal(0, fx.Coordinator.GetMountedInstanceCount(fx.TextKey.ScopeId));
        Assert.Equal(3, fx.Coordinator.MountedComponentTypeCount);

        var textCallsBefore = fx.TextFactoryCalls;
        var purple = ThemeEngine.Resolve(new ThemeConfig
        {
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#722ED1") }
        });
        var purpleStats = fx.Coordinator.SwitchTheme(fx.Arena, fx.Root, in purple, fx.Cache);
        Assert.Equal(3, purpleStats.MountedComponentTypeCount);
        Assert.Equal(21, purpleStats.UnmountedComponentTypeCount);
        Assert.Equal(3, purpleStats.StyleSheetsEvaluated);
        Assert.Equal(textCallsBefore, fx.TextFactoryCalls);
        Assert.Equal(0, fx.UnmountedFactoryCalls);

        // 5. Compact theme switch accurately reports LayoutRequired = true
        var compactStats = fx.Coordinator.SwitchTheme(fx.Arena, fx.Root, in darkCompact, fx.Cache);
        Assert.True(compactStats.LayoutRequired);
        Assert.Equal(12f, fx.Arena.GetLayoutSpec(fx.SampleCard).Padding.Left);
        Assert.Equal(28f, fx.Arena.GetLayoutSpec(fx.SampleButton).Height);
    }

    [Fact]
    public void Benchmark_10000Nodes_ThemeSwitch_ReportsLatencyAndAllocationBytes()
    {
        var fx = new TenThousandNodeFixture(unmountedTypeCount: 20);
        Assert.Equal(BenchmarkNodeTarget, fx.Arena.ActiveCount);

        var light = ThemeEngine.Resolve();
        var dark = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        var darkCompact = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact] });

        // Warmup JIT (Tier-0 -> Tier-1) & caches (Light, Dark, Dark+Compact)
        fx.Coordinator.SwitchTheme(fx.Arena, fx.Root, in light, fx.Cache);
        fx.Coordinator.SwitchTheme(fx.Arena, fx.Root, in dark, fx.Cache);
        fx.Coordinator.SwitchTheme(fx.Arena, fx.Root, in darkCompact, fx.Cache);
        fx.Coordinator.SwitchTheme(fx.Arena, fx.Root, in light, fx.Cache);
        fx.Coordinator.SwitchTheme(fx.Arena, fx.Root, in dark, fx.Cache);
        fx.Coordinator.SwitchTheme(fx.Arena, fx.Root, in light, fx.Cache);

        // --- Benchmark 1: Warm cached Light <-> Dark theme switch across 10,000 nodes (10 iterations) ---
        const int warmIterations = 10;
        var warmTimesMs = new double[warmIterations];
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var warmStats = new ThemeSwitchStats[warmIterations];
        var gen0Before = GC.CollectionCount(0);
        var gen1Before = GC.CollectionCount(1);
        var gen2Before = GC.CollectionCount(2);
        var warmAllocBefore = GC.GetAllocatedBytesForCurrentThread();

        for (var i = 0; i < warmIterations; i++)
        {
            var target = (i & 1) == 0 ? dark : light;
            var t0 = Stopwatch.GetTimestamp();
            var stats = fx.Coordinator.SwitchTheme(fx.Arena, fx.Root, in target, fx.Cache);
            var t1 = Stopwatch.GetTimestamp();

            warmTimesMs[i] = (t1 - t0) * 1000.0 / Stopwatch.Frequency;
            warmStats[i] = stats;
        }

        var warmAllocBytes = GC.GetAllocatedBytesForCurrentThread() - warmAllocBefore;
        var warmGen0 = GC.CollectionCount(0) - gen0Before;
        var warmGen1 = GC.CollectionCount(1) - gen1Before;
        var warmGen2 = GC.CollectionCount(2) - gen2Before;

        for (var i = 0; i < warmIterations; i++)
        {
            Assert.Equal(BenchmarkNodeTarget, warmStats[i].NodesResolved);
            Assert.Equal(0, warmStats[i].StyleSheetsEvaluated);
            Assert.Equal(4, warmStats[i].StyleSheetsReusedFromCache);
            Assert.False(warmStats[i].LayoutRequired);
        }

        Array.Sort(warmTimesMs);
        var warmMedianMs = (warmTimesMs[warmIterations / 2 - 1] + warmTimesMs[warmIterations / 2]) * 0.5;
        var warmMeanMs = 0.0;
        for (var i = 0; i < warmIterations; i++) warmMeanMs += warmTimesMs[i];
        warmMeanMs /= warmIterations;

        // --- Benchmark 2: Cold brand-new theme switch (evaluates 4 mounted component sheets, skips 20 unmounted) ---
        const int coldIterations = 5;
        var coldThemes = new ResolvedTheme[coldIterations];
        for (var i = 0; i < coldIterations; i++)
        {
            coldThemes[i] = ThemeEngine.Resolve(new ThemeConfig
            {
                Algorithms = (i & 1) == 0 ? [ThemeAlgorithm.Dark] : [ThemeAlgorithm.Default],
                Token = new SeedTokenPatch { ColorPrimary = new ColorRgba((byte)(30 + i * 40), (byte)(110 + i * 20), 240) }
            });
        }

        var coldTimesMs = new double[coldIterations];
        var coldStats = new ThemeSwitchStats[coldIterations];
        var coldAllocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < coldIterations; i++)
        {
            var t0 = Stopwatch.GetTimestamp();
            var stats = fx.Coordinator.SwitchTheme(fx.Arena, fx.Root, in coldThemes[i], fx.Cache);
            var t1 = Stopwatch.GetTimestamp();

            coldTimesMs[i] = (t1 - t0) * 1000.0 / Stopwatch.Frequency;
            coldStats[i] = stats;
        }
        var coldAllocBytesTotal = GC.GetAllocatedBytesForCurrentThread() - coldAllocBefore;
        var coldAllocPerSwitch = coldAllocBytesTotal / coldIterations;

        for (var i = 0; i < coldIterations; i++)
        {
            Assert.Equal(BenchmarkNodeTarget, coldStats[i].NodesResolved);
            Assert.Equal(4, coldStats[i].StyleSheetsEvaluated);
            Assert.Equal(0, coldStats[i].StyleSheetsReusedFromCache);
            Assert.Equal(20, coldStats[i].UnmountedComponentTypeCount);
            Assert.False(coldStats[i].LayoutRequired);
        }

        Array.Sort(coldTimesMs);
        var coldMedianMs = coldTimesMs[coldIterations / 2];

        // --- Benchmark 3: Warm Light -> Dark+Compact switch (layout-affecting) ---
        fx.Coordinator.SwitchTheme(fx.Arena, fx.Root, in light, fx.Cache);
        var compactAllocBefore = GC.GetAllocatedBytesForCurrentThread();
        var tc0 = Stopwatch.GetTimestamp();
        var compactStats = fx.Coordinator.SwitchTheme(fx.Arena, fx.Root, in darkCompact, fx.Cache);
        var tc1 = Stopwatch.GetTimestamp();
        var compactAllocBytes = GC.GetAllocatedBytesForCurrentThread() - compactAllocBefore;
        var compactMs = (tc1 - tc0) * 1000.0 / Stopwatch.Frequency;
        Assert.True(compactStats.LayoutRequired);

        output.WriteLine(
            $"[M2-09 Benchmark | 10,000 nodes | 4 mounted types / 20 unmounted types] " +
            $"Warm Light<->Dark: median={warmMedianMs:F3} ms, mean={warmMeanMs:F3} ms, alloc={warmAllocBytes} B total ({warmAllocBytes / warmIterations} B/switch), GC=({warmGen0}/{warmGen1}/{warmGen2}) | " +
            $"Cold unseen theme: median={coldMedianMs:F3} ms, alloc={coldAllocPerSwitch} B/switch (4 sheets evaluated, 0 unmounted) | " +
            $"Warm Light->Dark+Compact: {compactMs:F3} ms, alloc={compactAllocBytes} B (LayoutRequired={compactStats.LayoutRequired})");

        // Warm 10,000-node theme switch must allocate literally 0 bytes and trigger 0 GCs!
        Assert.Equal(0L, warmAllocBytes);
        Assert.Equal(0L, compactAllocBytes);
        Assert.Equal(0, warmGen0);
        Assert.Equal(0, warmGen1);
        Assert.Equal(0, warmGen2);
        // Cold theme switch allocates strictly O(K) for the 4 stylesheets (well under 32 KB, never O(N) for 10,000 nodes!)
        Assert.True(coldAllocPerSwitch < 32_768, $"Expected O(K) cold switch allocation < 32 KB, got {coldAllocPerSwitch} B.");
        Assert.Equal(0, fx.UnmountedFactoryCalls);
    }

    [Fact]
    public void SwitchTheme_GlobalSheet_ReplacesOldSheetAndRemovesWhenUnmounted()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root);
        var child = arena.CreateNode(ElementTag.Div);
        var clsRoot = CssAtomRegistry.Intern("m209-global-root");
        var clsBanner = CssAtomRegistry.Intern("m209-global-banner");
        arena.ToggleClass(root, clsRoot, true);
        arena.ToggleClass(child, clsBanner, true);
        arena.AppendChild(root, child);

        var cache = new StyleSheetCache();
        var coordinator = new ThemeSwitchCoordinator();
        var rootGlobalKey = ComponentStyleKey.Register("M209.GlobalRoot");
        var bannerGlobalKey = ComponentStyleKey.Register("M209.GlobalBanner");
        var bannerEvalCount = 0;

        coordinator.RegisterComponentType(rootGlobalKey, (in AliasToken alias) =>
        {
            var builder = new StyleSheetBuilder(scopeId: 0);
            builder.Rule(clsRoot).Background(alias.ColorBgLayout);
            return builder.Build();
        });

        coordinator.RegisterComponentType(bannerGlobalKey, (in AliasToken alias) =>
        {
            bannerEvalCount++;
            var builder = new StyleSheetBuilder(scopeId: 0);
            builder.Rule(clsBanner)
                .Background(alias.ColorBgElevated)
                .Color(alias.ColorText);
            return builder.Build();
        });

        coordinator.MountComponentType(rootGlobalKey);
        coordinator.MountComponentType(bannerGlobalKey);

        var light = ThemeEngine.Resolve();
        var dark = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });

        var s1 = coordinator.SwitchTheme(arena, root, in light, cache);
        Assert.Equal(2, s1.StyleSheetsEvaluated);
        Assert.Equal(1, bannerEvalCount);
        Assert.Equal(light.Alias.ColorBgLayout.Packed, arena.GetVisualStyle(root).BackgroundRgba);
        Assert.Equal(light.Alias.ColorBgElevated.Packed, arena.GetVisualStyle(child).BackgroundRgba);

        var s2 = coordinator.SwitchTheme(arena, root, in dark, cache);
        Assert.Equal(2, s2.StyleSheetsEvaluated);
        Assert.Equal(2, bannerEvalCount);
        Assert.Equal(dark.Alias.ColorBgLayout.Packed, arena.GetVisualStyle(root).BackgroundRgba);
        Assert.Equal(dark.Alias.ColorBgElevated.Packed, arena.GetVisualStyle(child).BackgroundRgba);

        // Unmount the banner global type -> next switch skips its factory AND removes its stale global sheet from arena
        coordinator.UnmountComponentType(bannerGlobalKey);
        var purple = ThemeEngine.Resolve(new ThemeConfig
        {
            Token = new SeedTokenPatch { ColorBgBase = ColorRgba.FromHex("#F5F0FF") }
        });
        var s3 = coordinator.SwitchTheme(arena, root, in purple, cache);
        Assert.Equal(1, s3.MountedComponentTypeCount);
        Assert.Equal(1, s3.UnmountedComponentTypeCount);
        Assert.Equal(1, s3.StyleSheetsEvaluated);
        Assert.Equal(2, bannerEvalCount);
        Assert.Equal(purple.Alias.ColorBgLayout.Packed, arena.GetVisualStyle(root).BackgroundRgba);
        Assert.Equal(0u, arena.GetVisualStyle(child).BackgroundRgba);
    }
}

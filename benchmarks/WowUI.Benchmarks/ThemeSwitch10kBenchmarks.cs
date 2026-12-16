using BenchmarkDotNet.Attributes;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.Benchmarks;

/// <summary>
/// Benchmarks for M10-01 theme switching across 10,000 active nodes:
/// warm Light&lt;-&gt;Dark (<see cref="StyleChangeImpact.PaintOnly"/>) versus
/// warm Light&lt;-&gt;Dark+Compact (<see cref="StyleChangeImpact.LayoutAffecting"/>),
/// verifying zero allocations and O(K) mounted-component stylesheet reuse.
/// </summary>
[MemoryDiagnoser]
public class ThemeSwitch10kBenchmarks
{
    private const int TargetNodeCount = 10_000;
    private const int UnmountedComponentTypes = 20;

    private NodeArena _paintArena = null!;
    private StyleSheetCache _paintCache = null!;
    private ThemeSwitchCoordinator _paintCoordinator = null!;
    private NodeId _paintRoot;
    private bool _paintDarkToggle;

    private NodeArena _layoutArena = null!;
    private StyleSheetCache _layoutCache = null!;
    private ThemeSwitchCoordinator _layoutCoordinator = null!;
    private NodeId _layoutRoot;
    private bool _layoutCompactToggle;

    private ResolvedTheme _lightTheme;
    private ResolvedTheme _darkTheme;
    private ResolvedTheme _darkCompactTheme;

    /// <summary>Builds 10,000-node trees and pre-warms Light, Dark, and Dark+Compact stylesheet caches.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _lightTheme = ThemeEngine.Resolve();
        _darkTheme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        _darkCompactTheme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact] });

        (_paintArena, _paintCache, _paintCoordinator, _paintRoot) = BuildThemeFixture();
        _ = _paintCoordinator.SwitchTheme(_paintArena, _paintRoot, in _lightTheme, _paintCache);
        _ = _paintCoordinator.SwitchTheme(_paintArena, _paintRoot, in _darkTheme, _paintCache);
        var paintWarm = _paintCoordinator.SwitchTheme(_paintArena, _paintRoot, in _lightTheme, _paintCache);
        if (_paintArena.ActiveCount != TargetNodeCount
            || paintWarm.NodesResolved != TargetNodeCount
            || paintWarm.StyleSheetsEvaluated != 0
            || paintWarm.StyleSheetsReusedFromCache != 4
            || paintWarm.LayoutRequired)
        {
            throw new InvalidOperationException(
                $"Theme PaintOnly invariant failed: active={_paintArena.ActiveCount}, resolved={paintWarm.NodesResolved}, eval={paintWarm.StyleSheetsEvaluated}, reuse={paintWarm.StyleSheetsReusedFromCache}, layout={paintWarm.LayoutRequired}.");
        }

        (_layoutArena, _layoutCache, _layoutCoordinator, _layoutRoot) = BuildThemeFixture();
        _ = _layoutCoordinator.SwitchTheme(_layoutArena, _layoutRoot, in _lightTheme, _layoutCache);
        _ = _layoutCoordinator.SwitchTheme(_layoutArena, _layoutRoot, in _darkCompactTheme, _layoutCache);
        var layoutBackToLight = _layoutCoordinator.SwitchTheme(_layoutArena, _layoutRoot, in _lightTheme, _layoutCache);
        var layoutToCompact = _layoutCoordinator.SwitchTheme(_layoutArena, _layoutRoot, in _darkCompactTheme, _layoutCache);
        _ = _layoutCoordinator.SwitchTheme(_layoutArena, _layoutRoot, in _lightTheme, _layoutCache);
        if (_layoutArena.ActiveCount != TargetNodeCount
            || layoutBackToLight.NodesResolved != TargetNodeCount
            || layoutToCompact.NodesResolved != TargetNodeCount
            || !layoutBackToLight.LayoutRequired
            || !layoutToCompact.LayoutRequired
            || layoutToCompact.StyleSheetsEvaluated != 0)
        {
            throw new InvalidOperationException(
                $"Theme LayoutAffecting invariant failed: active={_layoutArena.ActiveCount}, backLayout={layoutBackToLight.LayoutRequired}, toCompactLayout={layoutToCompact.LayoutRequired}.");
        }
    }

    /// <summary>Warm Light&lt;-&gt;Dark theme switch across 10,000 nodes (<see cref="StyleChangeImpact.PaintOnly"/>).</summary>
    [Benchmark(Description = "Theme Warm Light<->Dark PaintOnly (10,000 nodes)")]
    public int WarmSwitchLightDarkPaintOnly10k()
    {
        _paintDarkToggle = !_paintDarkToggle;
        ref readonly var target = ref (_paintDarkToggle ? ref _darkTheme : ref _lightTheme);
        return _paintCoordinator.SwitchTheme(_paintArena, _paintRoot, in target, _paintCache).NodesResolved;
    }

    /// <summary>Warm Light&lt;-&gt;Dark+Compact theme switch across 10,000 nodes (<see cref="StyleChangeImpact.LayoutAffecting"/>).</summary>
    [Benchmark(Description = "Theme Warm Light<->Dark+Compact Layout (10,000 nodes)")]
    public int WarmSwitchLightDarkCompactLayout10k()
    {
        _layoutCompactToggle = !_layoutCompactToggle;
        ref readonly var target = ref (_layoutCompactToggle ? ref _darkCompactTheme : ref _lightTheme);
        return _layoutCoordinator.SwitchTheme(_layoutArena, _layoutRoot, in target, _layoutCache).NodesResolved;
    }

    private static (NodeArena Arena, StyleSheetCache Cache, ThemeSwitchCoordinator Coordinator, NodeId Root) BuildThemeFixture()
    {
        var arena = new NodeArena(initialCapacity: 10_240);
        var cache = new StyleSheetCache();
        var coordinator = new ThemeSwitchCoordinator();

        var cardKey = ComponentStyleKey.Register("M1001.ThemeBench.Card");
        var buttonKey = ComponentStyleKey.Register("M1001.ThemeBench.Button");
        var badgeKey = ComponentStyleKey.Register("M1001.ThemeBench.Badge");
        var labelKey = ComponentStyleKey.Register("M1001.ThemeBench.Label");

        var clsCard = CssAtomRegistry.Intern("m1001-t-card");
        var clsBtn = CssAtomRegistry.Intern("m1001-t-btn");
        var clsPrimary = CssAtomRegistry.Intern("m1001-t-primary");
        var clsBadge = CssAtomRegistry.Intern("m1001-t-badge");
        var clsLabel = CssAtomRegistry.Intern("m1001-t-label");

        coordinator.RegisterComponentType(cardKey, (in AliasToken token) =>
        {
            var t = token;
            var css = new StyleSheetBuilder(cardKey.ScopeId);
            css.Rule(clsCard)
                .Background(t.ColorBgContainer)
                .Border(1f, t.ColorBorderSecondary)
                .BorderRadius(t.BorderRadiusLG)
                .Padding(t.PaddingMD)
                .Color(t.ColorText)
                .When(ElementStateFlags.Hover, r => r.BorderColor(t.ColorPrimaryBorderHover));
            return css.Build();
        });

        coordinator.RegisterComponentType<ButtonToken>(buttonKey, (in ButtonToken token) =>
        {
            var t = token;
            var css = new StyleSheetBuilder(buttonKey.ScopeId);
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

        coordinator.RegisterComponentType(badgeKey, (in AliasToken t) =>
        {
            var css = new StyleSheetBuilder(badgeKey.ScopeId);
            css.Rule(clsBadge)
                .Background(t.ColorSuccessBg)
                .Border(1f, t.ColorSuccessBorder)
                .BorderRadius(t.BorderRadiusSM)
                .Color(t.ColorSuccessText)
                .FontSize(t.FontSizeSM);
            return css.Build();
        });

        coordinator.RegisterComponentType(labelKey, (in AliasToken t) =>
        {
            var css = new StyleSheetBuilder(labelKey.ScopeId);
            css.Rule(clsLabel)
                .Color(t.ColorTextSecondary)
                .FontSize(t.FontSize);
            return css.Build();
        });

        for (var u = 0; u < UnmountedComponentTypes; u++)
        {
            var unmountedKey = ComponentStyleKey.Register($"M1001.ThemeBench.Unmounted_{u}");
            var clsUnused = CssAtomRegistry.Intern($"m1001-t-unused-{u}");
            coordinator.RegisterComponentType(unmountedKey, (in AliasToken t) =>
            {
                var css = new StyleSheetBuilder(unmountedKey.ScopeId);
                css.Rule(clsUnused).Background(t.ColorBgElevated).Color(t.ColorText);
                return css.Build();
            });
        }

        // Exact 10,000 nodes: 1 root + 2,499 * 4 + 3 trailing badges = 10,000.
        var root = arena.CreateNode(ElementTag.Root, "ThemeBenchRoot");
        StyleResolver.SetNodeScope(arena, root, cardKey.ScopeId);
        coordinator.MountComponentType(cardKey);

        const int compositeCount = (TargetNodeCount - 4) / 4;
        for (var i = 0; i < compositeCount; i++)
        {
            var card = arena.CreateNode(ElementTag.Div);
            StyleResolver.SetNodeScope(arena, card, cardKey.ScopeId);
            arena.ToggleClass(card, clsCard, true);
            arena.AppendChild(root, card);
            coordinator.MountComponentType(cardKey);

            var btn = arena.CreateNode(ElementTag.Button);
            StyleResolver.SetNodeScope(arena, btn, buttonKey.ScopeId);
            arena.ToggleClass(btn, clsBtn, true);
            arena.ToggleClass(btn, clsPrimary, true);
            arena.AppendChild(card, btn);
            coordinator.MountComponentType(buttonKey);

            var badge = arena.CreateNode(ElementTag.Span);
            StyleResolver.SetNodeScope(arena, badge, badgeKey.ScopeId);
            arena.ToggleClass(badge, clsBadge, true);
            arena.AppendChild(card, badge);
            coordinator.MountComponentType(badgeKey);

            var label = arena.CreateNode(ElementTag.Text);
            StyleResolver.SetNodeScope(arena, label, labelKey.ScopeId);
            arena.ToggleClass(label, clsLabel, true);
            arena.AppendChild(card, label);
            coordinator.MountComponentType(labelKey);
        }

        for (var e = 0; e < 3; e++)
        {
            var extra = arena.CreateNode(ElementTag.Span);
            StyleResolver.SetNodeScope(arena, extra, badgeKey.ScopeId);
            arena.ToggleClass(extra, clsBadge, true);
            arena.AppendChild(root, extra);
            coordinator.MountComponentType(badgeKey);
        }

        return (arena, cache, coordinator, root);
    }
}

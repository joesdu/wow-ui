using BenchmarkDotNet.Attributes;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.Benchmarks;

/// <summary>
/// Benchmarks for M10-01 style resolution: 10,000-node full <see cref="StyleResolver.ResolveTree(NodeArena, NodeId, out int)"/>
/// versus single-node dirty incremental <see cref="StyleResolver.ResolveDirtyTree(NodeArena, NodeId)"/>.
/// </summary>
[MemoryDiagnoser]
public class StyleRecalc10kBenchmarks
{
    private const int TargetNodeCount = 10_000;
    private const int SectionCount = 20;

    private NodeArena _fullArena = null!;
    private NodeId _fullRoot;

    private NodeArena _incArena = null!;
    private NodeId _incRoot;
    private NodeId _incTargetSection;
    private NodeId _incTargetCard;
    private NodeId _incTargetButton;
    private bool _hoverOn;

    /// <summary>Builds two 10,000-node hierarchically structured scoped component trees.</summary>
    [GlobalSetup]
    public void Setup()
    {
        var theme = ThemeEngine.Resolve();

        (_fullArena, _fullRoot, _, _, _) = BuildStyledTenThousandNodeTree(in theme);
        StyleResolver.ResolveTree(_fullArena, _fullRoot, out var fullResolved);
        if (_fullArena.ActiveCount != TargetNodeCount || fullResolved != TargetNodeCount)
        {
            throw new InvalidOperationException(
                $"Full style resolve invariant failed: active={_fullArena.ActiveCount}, resolved={fullResolved}.");
        }

        (_incArena, _incRoot, _incTargetSection, _incTargetCard, _incTargetButton) = BuildStyledTenThousandNodeTree(in theme);
        StyleResolver.ResolveTree(_incArena, _incRoot, out var incInit);
        ClearAllDirtyRecursive(_incArena, _incRoot);

        _incArena.SetStateFlag(_incTargetButton, ElementStateFlags.Hover, true);
        var probe = StyleResolver.ResolveDirtyTree(_incArena, _incRoot);
        ClearTargetPathDirty();
        _incArena.SetStateFlag(_incTargetButton, ElementStateFlags.Hover, false);
        _ = StyleResolver.ResolveDirtyTree(_incArena, _incRoot);
        ClearTargetPathDirty();

        if (_incArena.ActiveCount != TargetNodeCount || incInit != TargetNodeCount || probe.NodesRecomputed != 1)
        {
            throw new InvalidOperationException(
                $"Incremental style resolve invariant failed: active={_incArena.ActiveCount}, init={incInit}, recomputed={probe.NodesRecomputed}.");
        }
    }

    /// <summary>Resolves styles across the entire 10,000-node tree.</summary>
    [Benchmark(Description = "Style Full ResolveTree (10,000 nodes)")]
    public int FullResolveTree10kNodes()
    {
        _ = StyleResolver.ResolveTree(_fullArena, _fullRoot, out var resolved);
        return resolved;
    }

    /// <summary>Toggles <c>:hover</c> on a single button inside a 10,000-node tree and resolves only dirty nodes.</summary>
    [Benchmark(Description = "Style Incremental ResolveDirtyTree (1 dirty / 10,000)")]
    public int IncrementalResolveDirtySingleNode10k()
    {
        _hoverOn = !_hoverOn;
        _incArena.SetStateFlag(_incTargetButton, ElementStateFlags.Hover, _hoverOn);
        var stats = StyleResolver.ResolveDirtyTree(_incArena, _incRoot);
        ClearTargetPathDirty();
        return stats.NodesRecomputed;
    }

    private void ClearTargetPathDirty()
    {
        const DirtyFlags clearMask = DirtyFlags.Paint | DirtyFlags.SubtreeDirty;
        _incArena.ClearDirty(_incTargetButton, clearMask);
        _incArena.ClearDirty(_incTargetCard, clearMask);
        _incArena.ClearDirty(_incTargetSection, clearMask);
        _incArena.ClearDirty(_incRoot, clearMask);
    }

    private static (NodeArena Arena, NodeId Root, NodeId TargetSection, NodeId TargetCard, NodeId TargetButton)
        BuildStyledTenThousandNodeTree(in ResolvedTheme theme)
    {
        var arena = new NodeArena(initialCapacity: 10_240);

        var sectionKey = ComponentStyleKey.Register("M1001.StyleBench.Section");
        var cardKey = ComponentStyleKey.Register("M1001.StyleBench.Card");
        var buttonKey = ComponentStyleKey.Register("M1001.StyleBench.Button");
        var badgeKey = ComponentStyleKey.Register("M1001.StyleBench.Badge");
        var labelKey = ComponentStyleKey.Register("M1001.StyleBench.Label");

        var clsSection = CssAtomRegistry.Intern("m1001-section");
        var clsCard = CssAtomRegistry.Intern("m1001-card");
        var clsBtn = CssAtomRegistry.Intern("m1001-btn");
        var clsPrimary = CssAtomRegistry.Intern("m1001-primary");
        var clsBadge = CssAtomRegistry.Intern("m1001-badge");
        var clsLabel = CssAtomRegistry.Intern("m1001-label");

        var alias = theme.Alias;
        var btnToken = ButtonToken.FromAlias(in alias);

        var sectionBuilder = new StyleSheetBuilder(sectionKey.ScopeId);
        sectionBuilder.Rule(clsSection)
            .Padding(alias.PaddingSM)
            .Gap(alias.PaddingXS)
            .Background(alias.ColorBgLayout);
        StyleResolver.RegisterScopedStyleSheet(arena, sectionBuilder.Build());

        var cardBuilder = new StyleSheetBuilder(cardKey.ScopeId);
        cardBuilder.Rule(clsCard)
            .Background(alias.ColorBgContainer)
            .Border(1f, alias.ColorBorderSecondary)
            .BorderRadius(alias.BorderRadiusLG)
            .Padding(alias.PaddingMD)
            .Color(alias.ColorText)
            .When(ElementStateFlags.Hover, r => r.BorderColor(alias.ColorPrimaryBorderHover));
        StyleResolver.RegisterScopedStyleSheet(arena, cardBuilder.Build());

        var buttonBuilder = new StyleSheetBuilder(buttonKey.ScopeId);
        buttonBuilder.Rule(clsBtn)
            .Height(btnToken.ControlHeight)
            .Padding(0f, btnToken.PaddingInline)
            .BorderRadius(btnToken.BorderRadius)
            .Background(alias.ColorBgContainer)
            .Border(1f, alias.ColorBorder)
            .Color(alias.ColorText)
            .When(ElementStateFlags.Hover, r => r.BorderColor(alias.ColorPrimaryHover));
        buttonBuilder.Rule(clsBtn, clsPrimary)
            .Background(alias.ColorPrimary)
            .BorderColor(alias.ColorPrimary)
            .Color(btnToken.PrimaryColor)
            .When(ElementStateFlags.Hover, r => r.Background(alias.ColorPrimaryHover))
            .When(ElementStateFlags.Active, r => r.Background(alias.ColorPrimaryActive));
        StyleResolver.RegisterScopedStyleSheet(arena, buttonBuilder.Build());

        var badgeBuilder = new StyleSheetBuilder(badgeKey.ScopeId);
        badgeBuilder.Rule(clsBadge)
            .Background(alias.ColorSuccessBg)
            .Border(1f, alias.ColorSuccessBorder)
            .BorderRadius(alias.BorderRadiusSM)
            .Color(alias.ColorSuccessText)
            .FontSize(alias.FontSizeSM);
        StyleResolver.RegisterScopedStyleSheet(arena, badgeBuilder.Build());

        var labelBuilder = new StyleSheetBuilder(labelKey.ScopeId);
        labelBuilder.Rule(clsLabel)
            .Color(alias.ColorTextSecondary)
            .FontSize(alias.FontSize);
        StyleResolver.RegisterScopedStyleSheet(arena, labelBuilder.Build());

        // Exact 10,000-node hierarchy:
        // 1 Root + 20 Sections + 19 * (125 cards * 4) + 1 * (119 cards * 4 + 3 trailing badges)
        // = 1 + 20 + 9,500 + 476 + 3 = 10,000 nodes.
        var root = arena.CreateNode(ElementTag.Root, "StyleBenchRoot");
        StyleResolver.SetNodeScope(arena, root, sectionKey.ScopeId);

        var targetSection = NodeId.None;
        var targetCard = NodeId.None;
        var targetButton = NodeId.None;

        for (var s = 0; s < SectionCount; s++)
        {
            var section = arena.CreateNode(ElementTag.Div);
            StyleResolver.SetNodeScope(arena, section, sectionKey.ScopeId);
            arena.ToggleClass(section, clsSection, true);
            arena.AppendChild(root, section);

            var cardsInSection = s < SectionCount - 1 ? 125 : 119;
            for (var c = 0; c < cardsInSection; c++)
            {
                var card = arena.CreateNode(ElementTag.Div);
                StyleResolver.SetNodeScope(arena, card, cardKey.ScopeId);
                arena.ToggleClass(card, clsCard, true);
                arena.AppendChild(section, card);

                var btn = arena.CreateNode(ElementTag.Button);
                StyleResolver.SetNodeScope(arena, btn, buttonKey.ScopeId);
                arena.ToggleClass(btn, clsBtn, true);
                arena.ToggleClass(btn, clsPrimary, true);
                arena.AppendChild(card, btn);

                var badge = arena.CreateNode(ElementTag.Span);
                StyleResolver.SetNodeScope(arena, badge, badgeKey.ScopeId);
                arena.ToggleClass(badge, clsBadge, true);
                arena.AppendChild(card, badge);

                var label = arena.CreateNode(ElementTag.Text);
                StyleResolver.SetNodeScope(arena, label, labelKey.ScopeId);
                arena.ToggleClass(label, clsLabel, true);
                arena.AppendChild(card, label);

                if (s == 10 && c == 62)
                {
                    targetSection = section;
                    targetCard = card;
                    targetButton = btn;
                }
            }

            if (s == SectionCount - 1)
            {
                for (var e = 0; e < 3; e++)
                {
                    var extra = arena.CreateNode(ElementTag.Span);
                    StyleResolver.SetNodeScope(arena, extra, badgeKey.ScopeId);
                    arena.ToggleClass(extra, clsBadge, true);
                    arena.AppendChild(section, extra);
                }
            }
        }

        return (arena, root, targetSection, targetCard, targetButton);
    }

    private static void ClearAllDirtyRecursive(NodeArena arena, NodeId node)
    {
        if (!arena.IsAlive(node)) return;
        arena.ClearDirty(node, DirtyFlags.All | DirtyFlags.SubtreeDirty);
        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            ClearAllDirtyRecursive(arena, child);
            child = arena.GetTopology(child).NextSibling;
        }
    }
}

using WowUI.Core;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class StyleIncrementalRecalcTests
{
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

    [Fact]
    public void ResolveDirtyTree_OnCleanTree_RecomputesZeroNodesAndPrunesInO1()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Div, "Root");
        var clsItem = CssAtomRegistry.Intern("m205-clean-item");

        for (var i = 0; i < 50; i++)
        {
            var branch = arena.CreateNode(ElementTag.Div, $"Branch{i}");
            arena.ToggleClass(branch, clsItem, true);
            arena.AppendChild(root, branch);
            for (var j = 0; j < 4; j++)
            {
                var leaf = arena.CreateNode(ElementTag.Text, $"Leaf{i}_{j}");
                arena.ToggleClass(leaf, clsItem, true);
                arena.AppendChild(branch, leaf);
            }
        }

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(clsItem).Background(ColorRgba.FromHex("#FFFFFF"));
        var sheet = builder.Build();
        StyleResolver.AddGlobalStyleSheet(arena, sheet);

        // Initial dirty resolve touches all 251 nodes
        var initial = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(251, initial.NodesRecomputed);

        // Immediate second pass with no mutations recomputes 0 nodes
        var second = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(0, second.NodesRecomputed);

        // After layout/paint clears all flags, clean root prunes entire tree at visit count 1
        ClearAllDirtyRecursive(arena, root);
        var pruned = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(0, pruned.NodesRecomputed);
        Assert.Equal(1, pruned.NodesVisited);
        Assert.Equal(0, pruned.SubtreeExpansions);
    }

    [Fact]
    public void StateClassAndDataChanges_WithoutMatchingCombinators_RecomputeOnlyMutatedNode()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Div, "Root");
        var clsPanel = CssAtomRegistry.Intern("m205-panel");
        var clsBtn = CssAtomRegistry.Intern("m205-btn");
        var clsActive = CssAtomRegistry.Intern("m205-active");

        // Build 4 panels x 25 children = 105 nodes
        var targetBtn = NodeId.None;
        for (var p = 0; p < 4; p++)
        {
            var panel = arena.CreateNode(ElementTag.Div, $"Panel{p}");
            arena.ToggleClass(panel, clsPanel, true);
            arena.AppendChild(root, panel);

            for (var c = 0; c < 25; c++)
            {
                var btn = arena.CreateNode(ElementTag.Button, $"Btn{p}_{c}");
                arena.ToggleClass(btn, clsBtn, true);
                arena.AppendChild(panel, btn);
                if (p == 2 && c == 10)
                {
                    targetBtn = btn;
                }
            }
        }

        // Attach 10 children directly under targetBtn too, proving children are NOT recomputed without combinators
        for (var k = 0; k < 10; k++)
        {
            var sub = arena.CreateNode(ElementTag.Span, $"Sub{k}");
            arena.AppendChild(targetBtn, sub);
        }

        var baseBg = ColorRgba.FromHex("#EEEEEE");
        var hoverBg = ColorRgba.FromHex("#4096FF");
        var activeClassBg = ColorRgba.FromHex("#0958D9");
        var dangerBg = ColorRgba.FromHex("#FF4D4F");

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(clsBtn)
            .Background(baseBg)
            .When(ElementStateFlags.Hover, r => r.Background(hoverBg));
        builder.Rule(clsBtn, clsActive).Background(activeClassBg);
        builder.Rule(".m205-btn[data-variant=\"danger\"]").Background(dangerBg);
        var sheet = builder.Build();
        StyleResolver.AddGlobalStyleSheet(arena, sheet);

        StyleResolver.ResolveTree(arena, root);
        ClearAllDirtyRecursive(arena, root);

        // 1. :hover on targetBtn -> ONLY 1 node recomputed, sibling panels pruned!
        arena.SetStateFlag(targetBtn, ElementStateFlags.Hover, true);
        var hoverStats = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(1, hoverStats.NodesRecomputed);
        Assert.Equal(0, hoverStats.SubtreeExpansions);
        Assert.True(hoverStats.NodesVisited < 35, $"Expected clean sibling subtrees to be pruned, visited {hoverStats.NodesVisited}.");
        Assert.Equal(hoverBg.Packed, arena.GetVisualStyle(targetBtn).BackgroundRgba);

        // 2. Class toggle on targetBtn -> ONLY 1 node recomputed
        ClearAllDirtyRecursive(arena, root);
        arena.ToggleClass(targetBtn, clsActive, true);
        var classStats = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(1, classStats.NodesRecomputed);
        Assert.Equal(0, classStats.SubtreeExpansions);
        Assert.Equal(activeClassBg.Packed, arena.GetVisualStyle(targetBtn).BackgroundRgba);

        // 3. data-* attribute change on targetBtn -> ONLY 1 node recomputed
        ClearAllDirtyRecursive(arena, root);
        StyleResolver.SetDataAttribute(arena, targetBtn, "data-variant", "danger");
        var attrStats = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(1, attrStats.NodesRecomputed);
        Assert.Equal(0, attrStats.SubtreeExpansions);
        Assert.Equal(dangerBg.Packed, arena.GetVisualStyle(targetBtn).BackgroundRgba);

        // 4. Clearing hover/class/data -> ONLY 1 node recomputed and reverts cleanly
        ClearAllDirtyRecursive(arena, root);
        arena.SetStateFlag(targetBtn, ElementStateFlags.Hover, false);
        arena.ToggleClass(targetBtn, clsActive, false);
        StyleResolver.RemoveDataAttribute(arena, targetBtn, "data-variant");
        var revertStats = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(1, revertStats.NodesRecomputed);
        Assert.Equal(0, revertStats.SubtreeExpansions);
        Assert.Equal(baseBg.Packed, arena.GetVisualStyle(targetBtn).BackgroundRgba);
    }

    [Fact]
    public void DescendantCombinator_ExpandsPreciselyToAffectedSubtree_OnAddAndRemove_AndSkipsUnrelatedNodes()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Div, "Root");

        // Large unrelated sidebar (40 nodes)
        var sidebar = arena.CreateNode(ElementTag.Div, "Sidebar");
        arena.AppendChild(root, sidebar);
        for (var i = 0; i < 40; i++)
        {
            var nav = arena.CreateNode(ElementTag.Div, $"Nav{i}");
            arena.AppendChild(sidebar, nav);
        }

        // Card A (4 nodes total: cardA + header + deepTitle + directBadge)
        var cardA = arena.CreateNode(ElementTag.Div, "CardA");
        var headerA = arena.CreateNode(ElementTag.Div, "HeaderA");
        var deepTitleA = arena.CreateNode(ElementTag.Text, "DeepTitleA");
        var directBadgeA = arena.CreateNode(ElementTag.Span, "DirectBadgeA");
        arena.AppendChild(root, cardA);
        arena.AppendChild(cardA, headerA);
        arena.AppendChild(headerA, deepTitleA);
        arena.AppendChild(cardA, directBadgeA);

        // Card B (sibling card with 2 nodes, must stay untouched when Card A changes)
        var cardB = arena.CreateNode(ElementTag.Div, "CardB");
        var titleB = arena.CreateNode(ElementTag.Text, "TitleB");
        arena.AppendChild(root, cardB);
        arena.AppendChild(cardB, titleB);

        var clsCard = CssAtomRegistry.Intern("m205-card");
        var clsTitle = CssAtomRegistry.Intern("m205-title");
        var clsOpen = CssAtomRegistry.Intern("m205-open");
        var clsUnrelated = CssAtomRegistry.Intern("m205-unrelated");
        var clsSidebar = CssAtomRegistry.Intern("m205-sidebar");

        arena.ToggleClass(sidebar, clsSidebar, true);
        arena.ToggleClass(cardA, clsCard, true);
        arena.ToggleClass(deepTitleA, clsTitle, true);
        arena.ToggleClass(cardB, clsCard, true);
        arena.ToggleClass(titleB, clsTitle, true);

        var baseTitleBg = ColorRgba.FromHex("#F5F5F5");
        var hoverTitleBg = ColorRgba.FromHex("#1677FF");
        var openTitleBg = ColorRgba.FromHex("#52C41A");
        var dangerTitleBg = ColorRgba.FromHex("#FF4D4F");
        var cardHoverBg = ColorRgba.FromHex("#FAFAFA");

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(clsTitle).Background(baseTitleBg);
        builder.Rule(".m205-card .m205-title").BorderRadius(4f);
        builder.Rule(".m205-card:hover").Background(cardHoverBg);
        builder.Rule(".m205-card:hover .m205-title").Background(hoverTitleBg);
        builder.Rule(".m205-card.m205-open .m205-title").Background(openTitleBg);
        builder.Rule(".m205-card[data-variant=\"danger\"] .m205-title").Background(dangerTitleBg);
        var sheet = builder.Build();
        StyleResolver.AddGlobalStyleSheet(arena, sheet);

        StyleResolver.ResolveTree(arena, root);
        ClearAllDirtyRecursive(arena, root);

        // 1. Hovering sidebar (which does NOT have .m205-card) must NOT expand sidebar's 40 children!
        arena.SetStateFlag(sidebar, ElementStateFlags.Hover, true);
        var sidebarStats = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(1, sidebarStats.NodesRecomputed);
        Assert.Equal(0, sidebarStats.SubtreeExpansions);

        // 2. Toggling unrelated class on cardA must NOT expand cardA's children!
        ClearAllDirtyRecursive(arena, root);
        arena.ToggleClass(cardA, clsUnrelated, true);
        var unrelatedClassStats = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(1, unrelatedClassStats.NodesRecomputed);
        Assert.Equal(0, unrelatedClassStats.SubtreeExpansions);

        // 3. Setting unrelated data-note on cardA must NOT expand cardA's children!
        ClearAllDirtyRecursive(arena, root);
        StyleResolver.SetDataAttribute(arena, cardA, "data-note", "hello");
        var unrelatedAttrStats = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(1, unrelatedAttrStats.NodesRecomputed);
        Assert.Equal(0, unrelatedAttrStats.SubtreeExpansions);

        // 4. Hovering cardA ON -> expands ONLY cardA's 4-node subtree (NOT sidebar or cardB!)
        ClearAllDirtyRecursive(arena, root);
        arena.SetStateFlag(cardA, ElementStateFlags.Hover, true);
        var hoverOn = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(4, hoverOn.NodesRecomputed);
        Assert.Equal(1, hoverOn.SubtreeExpansions);
        Assert.Equal(hoverTitleBg.Packed, arena.GetVisualStyle(deepTitleA).BackgroundRgba);
        Assert.Equal(baseTitleBg.Packed, arena.GetVisualStyle(titleB).BackgroundRgba);

        // 5. Hovering cardA OFF -> expands cardA's 4-node subtree and REVERTS deepTitleA!
        ClearAllDirtyRecursive(arena, root);
        arena.SetStateFlag(cardA, ElementStateFlags.Hover, false);
        var hoverOff = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(4, hoverOff.NodesRecomputed);
        Assert.Equal(1, hoverOff.SubtreeExpansions);
        Assert.Equal(baseTitleBg.Packed, arena.GetVisualStyle(deepTitleA).BackgroundRgba);

        // 6. Adding .m205-open on cardA -> expands cardA subtree; removing .m205-open -> reverts!
        ClearAllDirtyRecursive(arena, root);
        arena.ToggleClass(cardA, clsOpen, true);
        var openOn = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(4, openOn.NodesRecomputed);
        Assert.Equal(openTitleBg.Packed, arena.GetVisualStyle(deepTitleA).BackgroundRgba);

        ClearAllDirtyRecursive(arena, root);
        arena.ToggleClass(cardA, clsOpen, false);
        var openOff = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(4, openOff.NodesRecomputed);
        Assert.Equal(baseTitleBg.Packed, arena.GetVisualStyle(deepTitleA).BackgroundRgba);

        // 7. Setting data-variant="danger" on cardA -> expands; changing to "info" -> reverts!
        ClearAllDirtyRecursive(arena, root);
        StyleResolver.SetDataAttribute(arena, cardA, "data-variant", "danger");
        var dangerOn = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(4, dangerOn.NodesRecomputed);
        Assert.Equal(dangerTitleBg.Packed, arena.GetVisualStyle(deepTitleA).BackgroundRgba);

        ClearAllDirtyRecursive(arena, root);
        StyleResolver.SetDataAttribute(arena, cardA, "data-variant", "info");
        var dangerOff = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(4, dangerOff.NodesRecomputed);
        Assert.Equal(baseTitleBg.Packed, arena.GetVisualStyle(deepTitleA).BackgroundRgba);
    }

    [Fact]
    public void NonHoverCombinator_DoesNotExpandWhenAncestorOnlyChangesHover()
    {
        var arena = new NodeArena();
        var card = arena.CreateNode(ElementTag.Div, "Card");
        var clsCard = CssAtomRegistry.Intern("m205-static-card");
        var clsChild = CssAtomRegistry.Intern("m205-static-child");
        arena.ToggleClass(card, clsCard, true);

        for (var i = 0; i < 30; i++)
        {
            var child = arena.CreateNode(ElementTag.Text, $"Child{i}");
            arena.ToggleClass(child, clsChild, true);
            arena.AppendChild(card, child);
        }

        // Combinator '.m205-static-card .m205-static-child' does NOT depend on :hover!
        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(".m205-static-card")
            .Background(ColorRgba.FromHex("#FFFFFF"))
            .When(ElementStateFlags.Hover, r => r.Background(ColorRgba.FromHex("#E6F4FF")));
        builder.Rule(".m205-static-card .m205-static-child").BorderRadius(6f);
        var sheet = builder.Build();

        StyleResolver.ApplyStyleTree(arena, card, sheet);
        ClearAllDirtyRecursive(arena, card);

        arena.SetStateFlag(card, ElementStateFlags.Hover, true);
        var stats = StyleResolver.ResolveDirtyTree(arena, card, sheet);
        Assert.Equal(1, stats.NodesRecomputed);
        Assert.Equal(0, stats.SubtreeExpansions);
        Assert.Equal(ColorRgba.FromHex("#E6F4FF").Packed, arena.GetVisualStyle(card).BackgroundRgba);
    }

    [Fact]
    public void ChildCombinator_ExpandsOnlyToDirectChildren_NotGrandchildren()
    {
        var arena = new NodeArena();
        var card = arena.CreateNode(ElementTag.Div, "Card");
        var directTitle = arena.CreateNode(ElementTag.Text, "DirectTitle");
        var body = arena.CreateNode(ElementTag.Div, "Body");
        arena.AppendChild(card, directTitle);
        arena.AppendChild(card, body);

        // 20 grandchildren under body must NOT be recomputed for '.card:hover > .title'!
        for (var i = 0; i < 20; i++)
        {
            var grand = arena.CreateNode(ElementTag.Text, $"Grand{i}");
            arena.AppendChild(body, grand);
        }

        var clsCard = CssAtomRegistry.Intern("m205-child-card");
        var clsTitle = CssAtomRegistry.Intern("m205-child-title");
        arena.ToggleClass(card, clsCard, true);
        arena.ToggleClass(directTitle, clsTitle, true);

        var baseBg = ColorRgba.FromHex("#111111");
        var hoverBg = ColorRgba.FromHex("#1677FF");

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(clsTitle).Background(baseBg);
        builder.Rule(".m205-child-card:hover > .m205-child-title").Background(hoverBg);
        var sheet = builder.Build();

        StyleResolver.ApplyStyleTree(arena, card, sheet);
        ClearAllDirtyRecursive(arena, card);

        // Hover ON: card + 2 direct children (directTitle, body) = 3 nodes; 20 grandchildren untouched!
        arena.SetStateFlag(card, ElementStateFlags.Hover, true);
        var onStats = StyleResolver.ResolveDirtyTree(arena, card, sheet);
        Assert.Equal(3, onStats.NodesRecomputed);
        Assert.Equal(1, onStats.SubtreeExpansions);
        Assert.Equal(hoverBg.Packed, arena.GetVisualStyle(directTitle).BackgroundRgba);

        // Hover OFF: still only 3 nodes recomputed and directTitle reverts
        ClearAllDirtyRecursive(arena, card);
        arena.SetStateFlag(card, ElementStateFlags.Hover, false);
        var offStats = StyleResolver.ResolveDirtyTree(arena, card, sheet);
        Assert.Equal(3, offStats.NodesRecomputed);
        Assert.Equal(baseBg.Packed, arena.GetVisualStyle(directTitle).BackgroundRgba);
    }

    [Fact]
    public void ChainedChildCombinator_ExpandsOnlyToExactTargetDepth()
    {
        var arena = new NodeArena();
        var card = arena.CreateNode(ElementTag.Div, "Card");
        var body = arena.CreateNode(ElementTag.Div, "Body");
        var deep = arena.CreateNode(ElementTag.Text, "Deep");
        arena.AppendChild(card, body);
        arena.AppendChild(body, deep);

        // 15 great-grandchildren under deep must NOT be recomputed!
        for (var i = 0; i < 15; i++)
        {
            arena.AppendChild(deep, arena.CreateNode(ElementTag.Span, $"GG{i}"));
        }

        arena.ToggleClass(card, CssAtomRegistry.Intern("m205-ch-card"), true);
        arena.ToggleClass(body, CssAtomRegistry.Intern("m205-ch-body"), true);
        arena.ToggleClass(deep, CssAtomRegistry.Intern("m205-ch-deep"), true);

        var baseBg = ColorRgba.FromHex("#222222");
        var hoverBg = ColorRgba.FromHex("#722ED1");

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(".m205-ch-deep").Background(baseBg);
        builder.Rule(".m205-ch-card:hover > .m205-ch-body > .m205-ch-deep").Background(hoverBg);
        var sheet = builder.Build();

        StyleResolver.ApplyStyleTree(arena, card, sheet);
        ClearAllDirtyRecursive(arena, card);

        // Only card (depth 0, dirty) + deep (depth 2, exact target) = 2 nodes recomputed!
        // body (depth 1) is traversed without recompute; 15 great-grandchildren (depth 3) are never visited!
        arena.SetStateFlag(card, ElementStateFlags.Hover, true);
        var onStats = StyleResolver.ResolveDirtyTree(arena, card, sheet);
        Assert.Equal(2, onStats.NodesRecomputed);
        Assert.Equal(3, onStats.NodesVisited);
        Assert.Equal(hoverBg.Packed, arena.GetVisualStyle(deep).BackgroundRgba);

        ClearAllDirtyRecursive(arena, card);
        arena.SetStateFlag(card, ElementStateFlags.Hover, false);
        var offStats = StyleResolver.ResolveDirtyTree(arena, card, sheet);
        Assert.Equal(2, offStats.NodesRecomputed);
        Assert.Equal(baseBg.Packed, arena.GetVisualStyle(deep).BackgroundRgba);
    }

    [Fact]
    public void ScopedCombinator_ExpandsOnlySameScopeNodes_IncludingSlottedDescendants_AndSkipsForeignScope()
    {
        var arena = new NodeArena();
        var scopeParent = ComponentStyleKey.Register("M205ScopedParent").ScopeId;
        var scopeChild = ComponentStyleKey.Register("M205ScopedChild").ScopeId;

        var parentPanel = arena.CreateNode(ElementTag.Div, "ParentPanel");
        var foreignShell = arena.CreateNode(ElementTag.Div, "ForeignShell");
        var slottedLabel = arena.CreateNode(ElementTag.Text, "SlottedLabel");
        arena.AppendChild(parentPanel, foreignShell);
        arena.AppendChild(foreignShell, slottedLabel);

        // Add 10 foreign-scoped children inside foreignShell
        for (var i = 0; i < 10; i++)
        {
            var foreignItem = arena.CreateNode(ElementTag.Span, $"Foreign{i}");
            StyleResolver.SetNodeScope(arena, foreignItem, scopeChild);
            arena.AppendChild(foreignShell, foreignItem);
        }

        StyleResolver.SetNodeScope(arena, parentPanel, scopeParent);
        StyleResolver.SetNodeScope(arena, foreignShell, scopeChild);
        StyleResolver.SetNodeScope(arena, slottedLabel, scopeParent);

        arena.ToggleClass(parentPanel, CssAtomRegistry.Intern("m205-sp-panel"), true);
        arena.ToggleClass(slottedLabel, CssAtomRegistry.Intern("m205-sp-slot"), true);
        arena.ToggleClass(foreignShell, CssAtomRegistry.Intern("m205-sp-slot"), true);

        var baseBg = ColorRgba.FromHex("#333333");
        var hoverBg = ColorRgba.FromHex("#FA8C16");
        var foreignBg = ColorRgba.FromHex("#52C41A");

        var parentBuilder = new StyleSheetBuilder(scopeParent);
        parentBuilder.Rule(".m205-sp-slot").Background(baseBg);
        parentBuilder.Rule(".m205-sp-panel:hover .m205-sp-slot").Background(hoverBg);
        var parentSheet = parentBuilder.Build();

        var childBuilder = new StyleSheetBuilder(scopeChild);
        childBuilder.Rule(".m205-sp-slot").Background(foreignBg);
        var childSheet = childBuilder.Build();

        StyleResolver.RegisterScopedStyleSheet(arena, parentSheet);
        StyleResolver.RegisterScopedStyleSheet(arena, childSheet);
        StyleResolver.ResolveTree(arena, parentPanel);
        ClearAllDirtyRecursive(arena, parentPanel);

        // Hovering parentPanel expands ONLY scopeParent nodes (parentPanel + slottedLabel = 2),
        // skipping foreignShell and all 10 foreignItem nodes!
        arena.SetStateFlag(parentPanel, ElementStateFlags.Hover, true);
        var stats = StyleResolver.ResolveDirtyTree(arena, parentPanel);
        Assert.Equal(2, stats.NodesRecomputed);
        Assert.Equal(1, stats.SubtreeExpansions);
        Assert.Equal(hoverBg.Packed, arena.GetVisualStyle(slottedLabel).BackgroundRgba);
        Assert.Equal(foreignBg.Packed, arena.GetVisualStyle(foreignShell).BackgroundRgba);

        // Hovering foreignShell (scopeChild has NO combinator rules) recomputes ONLY foreignShell (1 node)
        ClearAllDirtyRecursive(arena, parentPanel);
        arena.SetStateFlag(foreignShell, ElementStateFlags.Hover, true);
        var foreignStats = StyleResolver.ResolveDirtyTree(arena, parentPanel);
        Assert.Equal(1, foreignStats.NodesRecomputed);
        Assert.Equal(0, foreignStats.SubtreeExpansions);
    }

    [Fact]
    public void InheritedPropertyChange_PropagatesToCleanDescendants_WhileRecomputingOnlyDirtyParent()
    {
        var arena = new NodeArena();
        var parent = arena.CreateNode(ElementTag.Div, "Parent");
        var inheritingChild = arena.CreateNode(ElementTag.Div, "InheritingChild");
        var inheritingGrand = arena.CreateNode(ElementTag.Text, "InheritingGrand");
        var fixedChild = arena.CreateNode(ElementTag.Div, "FixedChild");
        var underFixed = arena.CreateNode(ElementTag.Text, "UnderFixed");

        arena.AppendChild(parent, inheritingChild);
        arena.AppendChild(inheritingChild, inheritingGrand);
        arena.AppendChild(parent, fixedChild);
        arena.AppendChild(fixedChild, underFixed);

        var clsParent = CssAtomRegistry.Intern("m205-inh-parent");
        var clsFixed = CssAtomRegistry.Intern("m205-inh-fixed");
        arena.ToggleClass(parent, clsParent, true);
        arena.ToggleClass(fixedChild, clsFixed, true);

        var baseColor = ColorRgba.FromHex("#222222");
        var hoverColor = ColorRgba.FromHex("#1677FF");
        var fixedColor = ColorRgba.FromHex("#FAAD14");

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(clsParent)
            .Color(baseColor)
            .When(ElementStateFlags.Hover, r => r.Color(hoverColor));
        builder.Rule(clsFixed).Color(fixedColor);
        var sheet = builder.Build();
        StyleResolver.AddGlobalStyleSheet(arena, sheet);

        StyleResolver.ResolveTree(arena, parent);
        ClearAllDirtyRecursive(arena, parent);

        arena.SetStateFlag(parent, ElementStateFlags.Hover, true);
        var stats = StyleResolver.ResolveDirtyTree(arena, parent);

        // Only parent ran full selector/rule recomputation; clean descendants received fast inherited update
        Assert.Equal(1, stats.NodesRecomputed);
        Assert.Equal(0, stats.SubtreeExpansions);
        Assert.Equal(StyleChangeImpact.PaintOnly, stats.Impact);
        Assert.Equal(hoverColor.Packed, arena.GetVisualStyle(inheritingChild).TextColorRgba);
        Assert.Equal(hoverColor.Packed, arena.GetVisualStyle(inheritingGrand).TextColorRgba);
        Assert.Equal(fixedColor.Packed, arena.GetVisualStyle(fixedChild).TextColorRgba);
        Assert.Equal(fixedColor.Packed, arena.GetVisualStyle(underFixed).TextColorRgba);
    }

    [Fact]
    public void AppendingNewChildToCleanSubtree_RecomputesOnlyNewChild()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Div, "Root");
        var list = arena.CreateNode(ElementTag.Div, "List");
        arena.AppendChild(root, list);

        var clsItem = CssAtomRegistry.Intern("m205-list-item");
        for (var i = 0; i < 20; i++)
        {
            var existing = arena.CreateNode(ElementTag.Div, $"Existing{i}");
            arena.ToggleClass(existing, clsItem, true);
            arena.AppendChild(list, existing);
        }

        var itemBg = ColorRgba.FromHex("#13C2C2");
        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(clsItem).Background(itemBg);
        var sheet = builder.Build();
        StyleResolver.AddGlobalStyleSheet(arena, sheet);

        StyleResolver.ResolveTree(arena, root);
        ClearAllDirtyRecursive(arena, root);

        // Create and configure a brand-new child BEFORE appending to clean list
        var added = arena.CreateNode(ElementTag.Div, "Added");
        arena.ToggleClass(added, clsItem, true);
        arena.AppendChild(list, added);

        var stats = StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(1, stats.NodesRecomputed);
        Assert.Equal(itemBg.Packed, arena.GetVisualStyle(added).BackgroundRgba);
    }

    [Fact]
    public void SingleNodeResolveNodeAndApplyStyleSheet_AutomaticallyExpandMatchedCombinators()
    {
        var arena = new NodeArena();
        var card = arena.CreateNode(ElementTag.Div, "Card");
        var title = arena.CreateNode(ElementTag.Text, "Title");
        arena.AppendChild(card, title);

        arena.ToggleClass(card, CssAtomRegistry.Intern("m205-sn-card"), true);
        arena.ToggleClass(title, CssAtomRegistry.Intern("m205-sn-title"), true);

        var baseBg = ColorRgba.FromHex("#F0F0F0");
        var hoverBg = ColorRgba.FromHex("#EB2F96");

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(".m205-sn-title").Background(baseBg);
        builder.Rule(".m205-sn-card:hover .m205-sn-title").Background(hoverBg);
        var sheet = builder.Build();
        StyleResolver.AddGlobalStyleSheet(arena, sheet);

        StyleResolver.ResolveTree(arena, card);
        Assert.Equal(baseBg.Packed, arena.GetVisualStyle(title).BackgroundRgba);

        // Single-node ResolveNode expands to .m205-sn-title on hover ON and OFF
        arena.SetStateFlag(card, ElementStateFlags.Hover, true);
        StyleResolver.ResolveNode(arena, card);
        Assert.Equal(hoverBg.Packed, arena.GetVisualStyle(title).BackgroundRgba);

        arena.SetStateFlag(card, ElementStateFlags.Hover, false);
        StyleResolver.ResolveNode(arena, card);
        Assert.Equal(baseBg.Packed, arena.GetVisualStyle(title).BackgroundRgba);

        // Single-node ApplyStyleSheet also expands to .m205-sn-title on hover ON and OFF
        arena.SetStateFlag(card, ElementStateFlags.Hover, true);
        StyleResolver.ApplyStyleSheet(arena, card, sheet);
        Assert.Equal(hoverBg.Packed, arena.GetVisualStyle(title).BackgroundRgba);

        arena.SetStateFlag(card, ElementStateFlags.Hover, false);
        StyleResolver.ApplyStyleSheet(arena, card, sheet);
        Assert.Equal(baseBg.Packed, arena.GetVisualStyle(title).BackgroundRgba);
    }

    [Fact]
    public void NodeWithMoreThanFourClasses_AccuratelyExpandsAndRevertsCombinatorOnFifthClassToggle()
    {
        var arena = new NodeArena();
        var card = arena.CreateNode(ElementTag.Div, "ManyClassCard");
        var title = arena.CreateNode(ElementTag.Text, "ManyClassTitle");
        arena.AppendChild(card, title);

        var c1 = CssAtomRegistry.Intern("m205-mc-1");
        var c2 = CssAtomRegistry.Intern("m205-mc-2");
        var c3 = CssAtomRegistry.Intern("m205-mc-3");
        var c4 = CssAtomRegistry.Intern("m205-mc-4");
        var c5 = CssAtomRegistry.Intern("m205-mc-5");
        var cTitle = CssAtomRegistry.Intern("m205-mc-title");

        arena.ToggleClass(card, c1, true);
        arena.ToggleClass(card, c2, true);
        arena.ToggleClass(card, c3, true);
        arena.ToggleClass(card, c4, true);
        arena.ToggleClass(card, c5, true);
        arena.ToggleClass(title, cTitle, true);

        var baseBg = ColorRgba.FromHex("#EEEEEE");
        var activeBg = ColorRgba.FromHex("#2F54EB");

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(cTitle).Background(baseBg);
        builder.Rule(".m205-mc-5 .m205-mc-title").Background(activeBg);
        var sheet = builder.Build();

        StyleResolver.ApplyStyleTree(arena, card, sheet);
        Assert.Equal(activeBg.Packed, arena.GetVisualStyle(title).BackgroundRgba);

        ClearAllDirtyRecursive(arena, card);
        arena.ToggleClass(card, c5, false);
        var removeStats = StyleResolver.ResolveDirtyTree(arena, card, sheet);
        Assert.Equal(2, removeStats.NodesRecomputed);
        Assert.Equal(baseBg.Packed, arena.GetVisualStyle(title).BackgroundRgba);

        ClearAllDirtyRecursive(arena, card);
        arena.ToggleClass(card, c5, true);
        var addStats = StyleResolver.ResolveDirtyTree(arena, card, sheet);
        Assert.Equal(2, addStats.NodesRecomputed);
        Assert.Equal(activeBg.Packed, arena.GetVisualStyle(title).BackgroundRgba);
    }

    [Fact]
    public void BloomMod64CollisionClass_DoesNotFalselyExpandCombinator()
    {
        // Intern enough distinct class names to guarantee two atoms share the exact same mod-64 Bloom bit.
        var clsAnchor = CssAtomRegistry.Intern("m205-bloom-anchor");
        ushort clsCollider = 0;
        for (var i = 0; i < 128; i++)
        {
            var candidate = CssAtomRegistry.Intern($"m205-bloom-probe-{i}");
            if (candidate != clsAnchor && (candidate & 63) == (clsAnchor & 63))
            {
                clsCollider = candidate;
                break;
            }
        }
        Assert.NotEqual((ushort)0, clsCollider);

        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Div, "Host");
        var child = arena.CreateNode(ElementTag.Text, "Child");
        arena.AppendChild(host, child);

        var clsTarget = CssAtomRegistry.Intern("m205-bloom-target");
        arena.ToggleClass(child, clsTarget, true);

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(clsTarget).Background(ColorRgba.FromHex("#FFFFFF"));
        builder.Rule(".m205-bloom-anchor .m205-bloom-target").Background(ColorRgba.FromHex("#FF4D4F"));
        var sheet = builder.Build();

        StyleResolver.ApplyStyleTree(arena, host, sheet);
        ClearAllDirtyRecursive(arena, host);

        // Toggling clsCollider (same mod-64 bit as clsAnchor!) on host must NOT expand to child!
        arena.ToggleClass(host, clsCollider, true);
        var stats = StyleResolver.ResolveDirtyTree(arena, host, sheet);
        Assert.Equal(1, stats.NodesRecomputed);
        Assert.Equal(0, stats.SubtreeExpansions);
        Assert.Equal(ColorRgba.FromHex("#FFFFFF").Packed, arena.GetVisualStyle(child).BackgroundRgba);
    }
}

using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class StyleScopeIsolationTests
{
    [Fact]
    public void NestedCompiledComponents_WithIdenticalClassNames_NeverBleedStylesAcrossScopes()
    {
        var arena = new NodeArena();
        var config = new ConfigProvider();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        using var parent = new ScopedParentCard();
        parent.Mount(arena, root);
        var parentTitle = arena.GetTopology(parent.RootNode).FirstChild;
        var slotHost = arena.GetTopology(parentTitle).NextSibling;

        // Mount child component INSIDE parent's DOM subtree (same class names: '.card' and '.title')
        using var child = new ScopedChildBadge();
        child.Mount(arena, slotHost);
        var childTitle = arena.GetTopology(child.RootNode).FirstChild;
        var childInherited = arena.GetTopology(childTitle).NextSibling;

        // Distinct scopes stamped by WowUiSourceGenerator
        Assert.NotEqual((ushort)0, StyleResolver.GetNodeScope(arena, parent.RootNode));
        Assert.NotEqual((ushort)0, StyleResolver.GetNodeScope(arena, child.RootNode));
        Assert.NotEqual(
            StyleResolver.GetNodeScope(arena, parent.RootNode),
            StyleResolver.GetNodeScope(arena, child.RootNode));

        // Apply child theme first, then parent theme (previously TD-04 caused parent.ApplyTheme to clobber child!)
        child.ApplyTheme(arena, config.Theme.Value, config.StyleCache);
        parent.ApplyTheme(arena, config.Theme.Value, config.StyleCache);

        // Parent keeps its own '.card' and '.card .title' styles
        Assert.Equal(ColorRgba.FromHex("#FF4D4F").Packed, arena.GetVisualStyle(parent.RootNode).BackgroundRgba);
        Assert.Equal(EdgeInsets.All(24f), arena.GetLayoutSpec(parent.RootNode).Padding);
        Assert.False(arena.GetLayoutSpec(parent.RootNode).IsFlexRow);
        Assert.Equal(ColorRgba.FromHex("#FAAD14").Packed, arena.GetVisualStyle(parentTitle).TextColorRgba);
        Assert.Equal(24f, arena.GetVisualStyle(parentTitle).FontSize);

        // Child keeps its own '.card' and '.title' styles — zero bleed from parent's '.card' or '.card .title'!
        Assert.Equal(ColorRgba.FromHex("#52C41A").Packed, arena.GetVisualStyle(child.RootNode).BackgroundRgba);
        Assert.Equal(EdgeInsets.All(8f), arena.GetLayoutSpec(child.RootNode).Padding);
        Assert.True(arena.GetLayoutSpec(child.RootNode).IsFlexRow);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena.GetVisualStyle(childTitle).TextColorRgba);
        Assert.Equal(13f, arena.GetVisualStyle(childTitle).FontSize);

        // Unstyled text inside child still receives CSS inherited properties ('color' & 'font-size') from parent!
        Assert.Equal(ColorRgba.FromHex("#FFFFFF").Packed, arena.GetVisualStyle(childInherited).TextColorRgba);
        Assert.Equal(20f, arena.GetVisualStyle(childInherited).FontSize);

        // Calling parent.ApplyTheme again after a theme update still never pollutes child
        config.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        parent.ApplyTheme(arena, config.Theme.Value, config.StyleCache);
        Assert.Equal(ColorRgba.FromHex("#52C41A").Packed, arena.GetVisualStyle(child.RootNode).BackgroundRgba);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena.GetVisualStyle(childTitle).TextColorRgba);
    }

    [Fact]
    public void ScopedDescendantAndChildCombinators_DoNotMatchAncestorsInForeignScope()
    {
        var arena = new NodeArena();
        var scopeParent = ComponentStyleKey.Register("M204CombinatorParent").ScopeId;
        var scopeChild = ComponentStyleKey.Register("M204CombinatorChild").ScopeId;

        var parentCard = arena.CreateNode(ElementTag.Div, "ParentCard");
        var childTitle = arena.CreateNode(ElementTag.Text, "ChildTitle");
        arena.AppendChild(parentCard, childTitle);

        var clsCard = CssAtomRegistry.Intern("m204-card");
        var clsTitle = CssAtomRegistry.Intern("m204-title");
        arena.ToggleClass(parentCard, clsCard, true);
        arena.ToggleClass(childTitle, clsTitle, true);
        StyleResolver.SetNodeScope(arena, parentCard, scopeParent);
        StyleResolver.SetNodeScope(arena, childTitle, scopeChild);

        // Child's scoped stylesheet tries to match '.m204-card .m204-title' and '.m204-card > .m204-title'
        // Even though parentCard has '.m204-card', it belongs to scopeParent, NOT scopeChild!
        var childBuilder = new StyleSheetBuilder(scopeChild);
        childBuilder.Rule(".m204-title").Color(ColorRgba.FromHex("#1677FF"));
        childBuilder.Rule(".m204-card .m204-title").Color(ColorRgba.FromHex("#FF0000"));
        childBuilder.Rule(".m204-card > .m204-title").FontSize(30f);
        var childSheet = childBuilder.Build();

        StyleResolver.ApplyStyleTree(arena, parentCard, childSheet);

        // Only child's own '.m204-title' matched; cross-scope ancestor combinators did NOT match!
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena.GetVisualStyle(childTitle).TextColorRgba);
        Assert.Equal(NodeVisualStyle.Default.FontSize, arena.GetVisualStyle(childTitle).FontSize);

        // Now place a same-scope ancestor with '.m204-card' inside scopeChild -> combinators DO match!
        var childCard = arena.CreateNode(ElementTag.Div, "ChildCard");
        var innerTitle = arena.CreateNode(ElementTag.Text, "InnerTitle");
        arena.AppendChild(parentCard, childCard);
        arena.AppendChild(childCard, innerTitle);
        arena.ToggleClass(childCard, clsCard, true);
        arena.ToggleClass(innerTitle, clsTitle, true);
        StyleResolver.SetNodeScope(arena, childCard, scopeChild);
        StyleResolver.SetNodeScope(arena, innerTitle, scopeChild);

        StyleResolver.ApplyStyleTree(arena, parentCard, childSheet);

        Assert.Equal(ColorRgba.FromHex("#FF0000").Packed, arena.GetVisualStyle(innerTitle).TextColorRgba);
        Assert.Equal(30f, arena.GetVisualStyle(innerTitle).FontSize);
    }

    [Fact]
    public void SlottedParentChildInsideForeignChildComponent_StillMatchesParentScope()
    {
        var arena = new NodeArena();
        var scopeParent = ComponentStyleKey.Register("M204SlotParent").ScopeId;
        var scopeChild = ComponentStyleKey.Register("M204SlotChild").ScopeId;

        // Parent renders Child, and projects a Parent-owned slotted node inside Child's DOM!
        var parentRoot = arena.CreateNode(ElementTag.Div, "ParentRoot");
        var childShell = arena.CreateNode(ElementTag.Div, "ChildShell");
        var slottedParentItem = arena.CreateNode(ElementTag.Text, "SlottedParentItem");
        arena.AppendChild(parentRoot, childShell);
        arena.AppendChild(childShell, slottedParentItem);

        var clsItem = CssAtomRegistry.Intern("m204-slot-item");
        arena.ToggleClass(childShell, clsItem, true);
        arena.ToggleClass(slottedParentItem, clsItem, true);

        StyleResolver.SetNodeScope(arena, parentRoot, scopeParent);
        StyleResolver.SetNodeScope(arena, childShell, scopeChild);
        StyleResolver.SetNodeScope(arena, slottedParentItem, scopeParent);

        var parentBuilder = new StyleSheetBuilder(scopeParent);
        parentBuilder.Rule(clsItem).Color(ColorRgba.FromHex("#722ED1")).FontSize(22f);
        var parentSheet = parentBuilder.Build();

        var childBuilder = new StyleSheetBuilder(scopeChild);
        childBuilder.Rule(clsItem).Background(ColorRgba.FromHex("#52C41A"));
        var childSheet = childBuilder.Build();

        StyleResolver.ApplyStyleTree(arena, parentRoot, [parentSheet, childSheet]);

        // childShell gets ONLY childSheet
        Assert.Equal(ColorRgba.FromHex("#52C41A").Packed, arena.GetVisualStyle(childShell).BackgroundRgba);
        Assert.Equal(NodeVisualStyle.Default.FontSize, arena.GetVisualStyle(childShell).FontSize);

        // slottedParentItem (nested inside childShell) gets ONLY parentSheet!
        Assert.Equal(0x00000000u, arena.GetVisualStyle(slottedParentItem).BackgroundRgba);
        Assert.Equal(ColorRgba.FromHex("#722ED1").Packed, arena.GetVisualStyle(slottedParentItem).TextColorRgba);
        Assert.Equal(22f, arena.GetVisualStyle(slottedParentItem).FontSize);
    }

    [Fact]
    public void MultiStyleSheetCascade_OrdersBySpecificityThenSheetOrder_AndIsolatesScopedSheets()
    {
        var arena = new NodeArena();
        var scopeA = ComponentStyleKey.Register("M204CascadeA").ScopeId;
        var scopeB = ComponentStyleKey.Register("M204CascadeB").ScopeId;

        var root = arena.CreateNode(ElementTag.Div, "Root");
        var nodeA = arena.CreateNode(ElementTag.Button, "NodeA");
        var nodeB = arena.CreateNode(ElementTag.Button, "NodeB");
        arena.AppendChild(root, nodeA);
        arena.AppendChild(root, nodeB);

        var clsBtn = CssAtomRegistry.Intern("m204-btn");
        var clsStrong = CssAtomRegistry.Intern("m204-strong");
        arena.ToggleClass(nodeA, clsBtn, true);
        arena.ToggleClass(nodeA, clsStrong, true);
        arena.ToggleClass(nodeB, clsBtn, true);
        StyleResolver.SetNodeScope(arena, nodeA, scopeA);
        StyleResolver.SetNodeScope(arena, nodeB, scopeB);

        // Global sheet (ScopeId == 0)
        var globalBuilder = new StyleSheetBuilder(scopeId: 0);
        globalBuilder.Rule(".m204-btn").BorderRadius(4f).Background(ColorRgba.FromHex("#CCCCCC"));          // (0,1,0)
        globalBuilder.Rule(".m204-btn.m204-strong").Color(ColorRgba.FromHex("#FF4D4F"));                      // (0,2,0) beats scoped (0,1,0)!
        var globalSheet = globalBuilder.Build();

        // Scoped sheet A (wins equal-specificity tie over global sheet)
        var scopedABuilder = new StyleSheetBuilder(scopeA);
        scopedABuilder.Rule(".m204-btn").Background(ColorRgba.FromHex("#1677FF")).Color(ColorRgba.FromHex("#000000")); // (0,1,0)
        var scopedASheet = scopedABuilder.Build();

        // Scoped sheet B
        var scopedBBuilder = new StyleSheetBuilder(scopeB);
        scopedBBuilder.Rule(".m204-btn").Background(ColorRgba.FromHex("#52C41A"));
        var scopedBSheet = scopedBBuilder.Build();

        StyleResolver.AddGlobalStyleSheet(arena, globalSheet);
        StyleResolver.RegisterScopedStyleSheet(arena, scopedASheet);
        StyleResolver.RegisterScopedStyleSheet(arena, scopedBSheet);

        StyleResolver.ResolveTree(arena, root);

        // NodeA: gets BorderRadius from global, Background from scopedA (tie -> later sheet wins),
        // and Color from global '.m204-btn.m204-strong' (higher specificity (0,2,0) beats scopedA's (0,1,0)!)
        Assert.Equal(4f, arena.GetVisualStyle(nodeA).BorderRadius);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena.GetVisualStyle(nodeA).BackgroundRgba);
        Assert.Equal(ColorRgba.FromHex("#FF4D4F").Packed, arena.GetVisualStyle(nodeA).TextColorRgba);

        // NodeB: gets BorderRadius from global and Background from scopedB (isolated from scopedA)
        Assert.Equal(4f, arena.GetVisualStyle(nodeB).BorderRadius);
        Assert.Equal(ColorRgba.FromHex("#52C41A").Packed, arena.GetVisualStyle(nodeB).BackgroundRgba);

        // ResolveNode also honors global + own scope for single-node updates (e.g. hover)
        var resolveImpact = StyleResolver.ResolveNode(arena, nodeB);
        Assert.Equal(StyleChangeImpact.None, resolveImpact);
    }

    [Fact]
    public void SetSubtreeScope_StampsUnscopedNodes_AndStopsAtExistingForeignScopes()
    {
        var arena = new NodeArena();
        var scopeParent = ComponentStyleKey.Register("M204SubtreeParent").ScopeId;
        var scopeChild = ComponentStyleKey.Register("M204SubtreeChild").ScopeId;

        var parent = arena.CreateNode(ElementTag.Div, "Parent");
        var parentChild = arena.CreateNode(ElementTag.Div, "ParentChild");
        var childCompRoot = arena.CreateNode(ElementTag.Div, "ChildCompRoot");
        var childCompLeaf = arena.CreateNode(ElementTag.Text, "ChildCompLeaf");

        arena.AppendChild(parent, parentChild);
        arena.AppendChild(parentChild, childCompRoot);
        arena.AppendChild(childCompRoot, childCompLeaf);

        StyleResolver.SetSubtreeScope(arena, childCompRoot, scopeChild);
        StyleResolver.SetSubtreeScope(arena, parent, scopeParent);

        Assert.Equal(scopeParent, StyleResolver.GetNodeScope(arena, parent));
        Assert.Equal(scopeParent, StyleResolver.GetNodeScope(arena, parentChild));
        Assert.Equal(scopeChild, StyleResolver.GetNodeScope(arena, childCompRoot));
        Assert.Equal(scopeChild, StyleResolver.GetNodeScope(arena, childCompLeaf));
    }

    [Fact]
    public void RecycledNodeSlot_ClearsPreviousScopeId()
    {
        var arena = new NodeArena();
        var scopeA = ComponentStyleKey.Register("M204RecycleScope").ScopeId;

        var first = arena.CreateNode(ElementTag.Div, "First");
        StyleResolver.SetNodeScope(arena, first, scopeA);
        Assert.Equal(scopeA, StyleResolver.GetNodeScope(arena, first));

        var idx = first.Index;
        arena.DestroySubtree(first);
        var second = arena.CreateNode(ElementTag.Div, "Second");
        Assert.Equal(idx, second.Index);
        Assert.Equal((ushort)0, StyleResolver.GetNodeScope(arena, second));
    }
}

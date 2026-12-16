using WowUI.Core;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class StyleComputedResetTests
{
    [Fact]
    public void ApplyStyleSheet_RevertsHoverOnlyProperties_WhenHoverClears()
    {
        var arena = new NodeArena();
        var card = arena.CreateNode(ElementTag.Div, "Card");
        var clsCard = CssAtomRegistry.Intern("m201-card");
        arena.ToggleClass(card, clsCard, true);

        var baseBg = ColorRgba.FromHex("#FFFFFF");
        var hoverBg = ColorRgba.FromHex("#1677FF");
        var hoverBorder = ColorRgba.FromHex("#0958D9");

        var builder = new StyleSheetBuilder(scopeId: 0, themeHash: 1u);
        builder.Rule(clsCard)
            .Background(baseBg)
            .When(ElementStateFlags.Hover, r => r
                .Background(hoverBg)
                .Border(2f, hoverBorder)
                .BorderRadius(12f)
                .Width(240f)
                .Height(80f)
                .Padding(16f)
                .Margin(8f)
                .Gap(10f)
                .FlexRow()
                .FlexGrow(2f)
                .JustifyCenter()
                .AlignCenter()
                .FontSize(18f)
                .Opacity(0.75f)
                .Translate(4f, -3f));
        var sheet = builder.Build();

        // Initial apply (not hovered)
        StyleResolver.ApplyStyleSheet(arena, card, sheet);
        Assert.Equal(baseBg.Packed, arena.GetVisualStyle(card).BackgroundRgba);
        Assert.Equal(0f, arena.GetVisualStyle(card).BorderRadius);
        Assert.Equal(1f, arena.GetVisualStyle(card).Opacity);
        Assert.Equal(0f, arena.GetVisualStyle(card).TranslateY);
        Assert.False(arena.GetLayoutSpec(card).HasExplicitWidth);

        // Hover on
        arena.SetStateFlag(card, ElementStateFlags.Hover, true);
        StyleResolver.ApplyStyleSheet(arena, card, sheet);
        Assert.Equal(hoverBg.Packed, arena.GetVisualStyle(card).BackgroundRgba);
        Assert.Equal(hoverBorder.Packed, arena.GetVisualStyle(card).BorderColorRgba);
        Assert.Equal(12f, arena.GetVisualStyle(card).BorderRadius);
        Assert.Equal(0.75f, arena.GetVisualStyle(card).Opacity);
        Assert.Equal(4f, arena.GetVisualStyle(card).TranslateX);
        Assert.Equal(-3f, arena.GetVisualStyle(card).TranslateY);
        Assert.Equal(18f, arena.GetVisualStyle(card).FontSize);
        Assert.True(arena.GetLayoutSpec(card).HasExplicitWidth);
        Assert.Equal(240f, arena.GetLayoutSpec(card).Width);
        Assert.True(arena.GetLayoutSpec(card).HasExplicitHeight);
        Assert.Equal(80f, arena.GetLayoutSpec(card).Height);
        Assert.Equal(EdgeInsets.All(16f), arena.GetLayoutSpec(card).Padding);
        Assert.Equal(EdgeInsets.All(8f), arena.GetLayoutSpec(card).Margin);
        Assert.Equal(EdgeInsets.All(2f), arena.GetLayoutSpec(card).Border);
        Assert.Equal(10f, arena.GetLayoutSpec(card).Gap);
        Assert.True(arena.GetLayoutSpec(card).IsFlexRow);
        Assert.Equal(2f, arena.GetLayoutSpec(card).FlexGrow);
        Assert.Equal(1, arena.GetLayoutSpec(card).JustifyContent);
        Assert.Equal(2, arena.GetLayoutSpec(card).AlignItems);

        // Hover off -> every hover-only property MUST revert to base rule or default
        arena.SetStateFlag(card, ElementStateFlags.Hover, false);
        var clearImpact = StyleResolver.ApplyStyleSheet(arena, card, sheet);

        Assert.True((clearImpact & StyleChangeImpact.LayoutAffecting) != 0);
        Assert.True((clearImpact & StyleChangeImpact.PaintOnly) != 0);
        Assert.True((clearImpact & StyleChangeImpact.CompositorOnly) != 0);

        ref var visual = ref arena.GetVisualStyle(card);
        ref var layout = ref arena.GetLayoutSpec(card);
        ref var box = ref arena.GetBoxModel(card);

        Assert.Equal(baseBg.Packed, visual.BackgroundRgba);
        Assert.Equal(0x00000000u, visual.BorderColorRgba);
        Assert.Equal(0f, visual.BorderRadius);
        Assert.Equal(NodeVisualStyle.Default.FontSize, visual.FontSize);
        Assert.Equal(NodeVisualStyle.Default.Opacity, visual.Opacity);
        Assert.Equal(0f, visual.TranslateX);
        Assert.Equal(0f, visual.TranslateY);

        Assert.False(layout.HasExplicitWidth);
        Assert.Equal(0f, layout.Width);
        Assert.False(layout.HasExplicitHeight);
        Assert.Equal(0f, layout.Height);
        Assert.Equal(EdgeInsets.Zero, layout.Padding);
        Assert.Equal(EdgeInsets.Zero, layout.Margin);
        Assert.Equal(EdgeInsets.Zero, layout.Border);
        Assert.Equal(EdgeInsets.Zero, box.Padding);
        Assert.Equal(EdgeInsets.Zero, box.Margin);
        Assert.Equal(EdgeInsets.Zero, box.Border);
        Assert.Equal(0f, layout.Gap);
        Assert.False(layout.IsFlexRow);
        Assert.Equal(0f, layout.FlexGrow);
        Assert.Equal(0, layout.JustifyContent);
        Assert.Equal(0, layout.AlignItems);
    }

    [Fact]
    public void ApplyStyleSheet_RevertsActiveStateProperties_AcrossHoverAndActiveTransitions()
    {
        var arena = new NodeArena();
        var btn = arena.CreateNode(ElementTag.Button, "Btn");
        var clsBtn = CssAtomRegistry.Intern("m201-btn");
        arena.ToggleClass(btn, clsBtn, true);

        var baseColor = ColorRgba.FromHex("#1677FF");
        var hoverColor = ColorRgba.FromHex("#4096FF");
        var activeColor = ColorRgba.FromHex("#0958D9");

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(clsBtn)
            .Background(baseColor)
            .When(ElementStateFlags.Hover, r => r
                .Background(hoverColor)
                .Translate(0f, -2f))
            .When(ElementStateFlags.Active, r => r
                .Background(activeColor)
                .Opacity(0.85f)
                .Translate(0f, 1f));
        var sheet = builder.Build();

        StyleResolver.ApplyStyleSheet(arena, btn, sheet);

        arena.SetStateFlag(btn, ElementStateFlags.Hover, true);
        StyleResolver.ApplyStyleSheet(arena, btn, sheet);
        Assert.Equal(hoverColor.Packed, arena.GetVisualStyle(btn).BackgroundRgba);
        Assert.Equal(-2f, arena.GetVisualStyle(btn).TranslateY);
        Assert.Equal(1f, arena.GetVisualStyle(btn).Opacity);

        arena.SetStateFlag(btn, ElementStateFlags.Active, true);
        StyleResolver.ApplyStyleSheet(arena, btn, sheet);
        Assert.Equal(activeColor.Packed, arena.GetVisualStyle(btn).BackgroundRgba);
        Assert.Equal(1f, arena.GetVisualStyle(btn).TranslateY);
        Assert.Equal(0.85f, arena.GetVisualStyle(btn).Opacity);

        // Release active while still hovered -> opacity reverts to default 1f, hover color & translateY return
        arena.SetStateFlag(btn, ElementStateFlags.Active, false);
        StyleResolver.ApplyStyleSheet(arena, btn, sheet);
        Assert.Equal(hoverColor.Packed, arena.GetVisualStyle(btn).BackgroundRgba);
        Assert.Equal(-2f, arena.GetVisualStyle(btn).TranslateY);
        Assert.Equal(1f, arena.GetVisualStyle(btn).Opacity);

        // Release hover -> base color & default translateY
        arena.SetStateFlag(btn, ElementStateFlags.Hover, false);
        StyleResolver.ApplyStyleSheet(arena, btn, sheet);
        Assert.Equal(baseColor.Packed, arena.GetVisualStyle(btn).BackgroundRgba);
        Assert.Equal(0f, arena.GetVisualStyle(btn).TranslateY);
        Assert.Equal(1f, arena.GetVisualStyle(btn).Opacity);
    }

    [Fact]
    public void ApplyStyleSheet_OrdersRulesBySpecificity_ThenSourceOrder()
    {
        var arena = new NodeArena();
        var btn = arena.CreateNode(ElementTag.Button, "Btn");
        var clsBtn = CssAtomRegistry.Intern("m201-spec-btn");
        var clsPrimary = CssAtomRegistry.Intern("m201-spec-primary");
        arena.ToggleClass(btn, clsBtn, true);
        arena.ToggleClass(btn, clsPrimary, true);

        var cUniversal = ColorRgba.FromHex("#111111");
        var cBaseFirst = ColorRgba.FromHex("#222222");
        var cBaseSecond = ColorRgba.FromHex("#333333");
        var cCompound = ColorRgba.FromHex("#444444");
        var cCompoundHover = ColorRgba.FromHex("#555555");

        // Deliberately declare highest specificity FIRST and lowest specificity LAST
        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(clsBtn, clsPrimary, ElementStateFlags.Hover).Background(cCompoundHover); // (0,3,0)
        builder.Rule(clsBtn, clsPrimary).Background(cCompound).BorderRadius(8f);              // (0,2,0)
        builder.Rule(clsBtn).Background(cBaseFirst).Padding(12f);                             // (0,1,0) order 2
        builder.Rule(clsBtn).Background(cBaseSecond);                                         // (0,1,0) order 3
        builder.Rule(0).Background(cUniversal).Gap(4f);                                       // (0,0,0)
        var sheet = builder.Build();

        // Not hovered: compound (0,2,0) wins over later base (0,1,0); non-conflicting properties merge
        StyleResolver.ApplyStyleSheet(arena, btn, sheet);
        Assert.Equal(cCompound.Packed, arena.GetVisualStyle(btn).BackgroundRgba);
        Assert.Equal(8f, arena.GetVisualStyle(btn).BorderRadius);
        Assert.Equal(EdgeInsets.All(12f), arena.GetLayoutSpec(btn).Padding);
        Assert.Equal(4f, arena.GetLayoutSpec(btn).Gap);

        // Hovered: compound+hover (0,3,0) wins despite being declared first
        arena.SetStateFlag(btn, ElementStateFlags.Hover, true);
        StyleResolver.ApplyStyleSheet(arena, btn, sheet);
        Assert.Equal(cCompoundHover.Packed, arena.GetVisualStyle(btn).BackgroundRgba);

        // Remove hover & primary: equal-specificity base rules resolve by source order (order 3 beats order 2)
        arena.SetStateFlag(btn, ElementStateFlags.Hover, false);
        arena.ToggleClass(btn, clsPrimary, false);
        StyleResolver.ApplyStyleSheet(arena, btn, sheet);
        Assert.Equal(cBaseSecond.Packed, arena.GetVisualStyle(btn).BackgroundRgba);
        Assert.Equal(0f, arena.GetVisualStyle(btn).BorderRadius);
        Assert.Equal(EdgeInsets.All(12f), arena.GetLayoutSpec(btn).Padding);
        Assert.Equal(4f, arena.GetLayoutSpec(btn).Gap);
    }

    [Fact]
    public void InlineStyle_OverridesMatchedRules_PersistsAcrossReapply_AndRevertsWhenCleared()
    {
        var arena = new NodeArena();
        var box = arena.CreateNode(ElementTag.Div, "Box");
        var clsBox = CssAtomRegistry.Intern("m201-inline-box");
        arena.ToggleClass(box, clsBox, true);

        var baseBg = ColorRgba.FromHex("#EEEEEE");
        var hoverBg = ColorRgba.FromHex("#1677FF");
        var inlineBg = ColorRgba.FromHex("#FF4D4F");

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(clsBox)
            .Background(baseBg)
            .Width(100f)
            .When(ElementStateFlags.Hover, r => r.Background(hoverBg).Opacity(0.6f));
        var sheet = builder.Build();

        StyleResolver.ApplyStyleSheet(arena, box, sheet);
        Assert.Equal(baseBg.Packed, arena.GetVisualStyle(box).BackgroundRgba);
        Assert.Equal(100f, arena.GetLayoutSpec(box).Width);

        // Apply Layer-2 inline override
        var inlineImpact = StyleResolver.SetInlineStyle(arena, box, new StyleDeclaration
        {
            Background = inlineBg,
            Width = 220f
        });
        Assert.True((inlineImpact & StyleChangeImpact.PaintOnly) != 0);
        Assert.True((inlineImpact & StyleChangeImpact.LayoutAffecting) != 0);
        Assert.Equal(inlineBg.Packed, arena.GetVisualStyle(box).BackgroundRgba);
        Assert.Equal(220f, arena.GetLayoutSpec(box).Width);

        // Hover on & reapply stylesheet: inline Background & Width still win, hover Opacity still applies
        arena.SetStateFlag(box, ElementStateFlags.Hover, true);
        StyleResolver.ApplyStyleSheet(arena, box, sheet);
        Assert.Equal(inlineBg.Packed, arena.GetVisualStyle(box).BackgroundRgba);
        Assert.Equal(220f, arena.GetLayoutSpec(box).Width);
        Assert.Equal(0.6f, arena.GetVisualStyle(box).Opacity);

        // Clear inline style while still hovered: restores hoverBg and base Width 100f
        StyleResolver.ClearInlineStyle(arena, box);
        Assert.Null(StyleResolver.GetInlineStyle(arena, box));
        Assert.Equal(hoverBg.Packed, arena.GetVisualStyle(box).BackgroundRgba);
        Assert.Equal(100f, arena.GetLayoutSpec(box).Width);
        Assert.Equal(0.6f, arena.GetVisualStyle(box).Opacity);

        // Clear hover: restores baseBg and default Opacity 1f
        arena.SetStateFlag(box, ElementStateFlags.Hover, false);
        StyleResolver.ApplyStyleSheet(arena, box, sheet);
        Assert.Equal(baseBg.Packed, arena.GetVisualStyle(box).BackgroundRgba);
        Assert.Equal(1f, arena.GetVisualStyle(box).Opacity);
    }

    [Fact]
    public void SetInlineTransform_SurvivesStyleSheetReapply_AndRevertsOnClear()
    {
        var arena = new NodeArena();
        var node = arena.CreateNode(ElementTag.Div, "AnimNode");
        var cls = CssAtomRegistry.Intern("m201-anim");
        arena.ToggleClass(node, cls, true);

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(cls)
            .Background(ColorRgba.FromHex("#FFFFFF"))
            .When(ElementStateFlags.Hover, r => r.Opacity(0.8f).Translate(0f, -2f));
        var sheet = builder.Build();

        StyleResolver.ApplyStyleSheet(arena, node, sheet);
        arena.ClearDirty(node, DirtyFlags.All);

        StyleResolver.SetInlineTransform(arena, node, 15f, -8f, 0.5f);
        Assert.Equal(DirtyFlags.Compositor, arena.GetDirty(node));

        // Hover on + reapply: inline transform/opacity persist over hover rule
        arena.SetStateFlag(node, ElementStateFlags.Hover, true);
        StyleResolver.ApplyStyleSheet(arena, node, sheet);
        Assert.Equal(15f, arena.GetVisualStyle(node).TranslateX);
        Assert.Equal(-8f, arena.GetVisualStyle(node).TranslateY);
        Assert.Equal(0.5f, arena.GetVisualStyle(node).Opacity);

        // Clear inline while hovered -> hover values take effect
        StyleResolver.ClearInlineStyle(arena, node);
        Assert.Equal(0f, arena.GetVisualStyle(node).TranslateX);
        Assert.Equal(-2f, arena.GetVisualStyle(node).TranslateY);
        Assert.Equal(0.8f, arena.GetVisualStyle(node).Opacity);
    }

    [Fact]
    public void ApplyStyleSheet_ClassifiesImpactPrecisely_WhenRevertingState()
    {
        var arena = new NodeArena();
        var node = arena.CreateNode(ElementTag.Div, "ImpactNode");
        var cls = CssAtomRegistry.Intern("m201-impact");
        arena.ToggleClass(node, cls, true);

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(cls)
            .Background(ColorRgba.FromHex("#111111"))
            .When(ElementStateFlags.Hover, r => r.Opacity(0.5f))
            .When(ElementStateFlags.Active, r => r.Background(ColorRgba.FromHex("#222222")))
            .When(ElementStateFlags.Focus, r => r.Width(150f));
        var sheet = builder.Build();

        // First apply
        StyleResolver.ApplyStyleSheet(arena, node, sheet);

        // Idempotent reapply -> StyleChangeImpact.None
        var noop = StyleResolver.ApplyStyleSheet(arena, node, sheet);
        Assert.Equal(StyleChangeImpact.None, noop);

        // Compositor-only hover revert -> only CompositorOnly impact and DirtyFlags.Compositor
        arena.SetStateFlag(node, ElementStateFlags.Hover, true);
        StyleResolver.ApplyStyleSheet(arena, node, sheet);
        arena.ClearDirty(node, DirtyFlags.All);

        arena.SetStateFlag(node, ElementStateFlags.Hover, false);
        arena.ClearDirty(node, DirtyFlags.All);
        var compImpact = StyleResolver.ApplyStyleSheet(arena, node, sheet);
        Assert.Equal(StyleChangeImpact.CompositorOnly, compImpact);
        Assert.Equal(DirtyFlags.Compositor, arena.GetDirty(node));

        // Paint-only active revert -> only PaintOnly impact (no Layout)
        arena.SetStateFlag(node, ElementStateFlags.Active, true);
        StyleResolver.ApplyStyleSheet(arena, node, sheet);
        arena.SetStateFlag(node, ElementStateFlags.Active, false);
        arena.ClearDirty(node, DirtyFlags.All);
        var paintImpact = StyleResolver.ApplyStyleSheet(arena, node, sheet);
        Assert.Equal(StyleChangeImpact.PaintOnly, paintImpact);
        Assert.Equal(DirtyFlags.Paint, arena.GetDirty(node));

        // Layout-affecting focus revert (removing explicit width) -> LayoutAffecting + Layout|Paint
        arena.SetStateFlag(node, ElementStateFlags.Focus, true);
        StyleResolver.ApplyStyleSheet(arena, node, sheet);
        Assert.True(arena.GetLayoutSpec(node).HasExplicitWidth);
        arena.SetStateFlag(node, ElementStateFlags.Focus, false);
        arena.ClearDirty(node, DirtyFlags.All);
        var layoutImpact = StyleResolver.ApplyStyleSheet(arena, node, sheet);
        Assert.Equal(StyleChangeImpact.LayoutAffecting, layoutImpact);
        Assert.Equal(DirtyFlags.Layout | DirtyFlags.Paint, arena.GetDirty(node));
        Assert.False(arena.GetLayoutSpec(node).HasExplicitWidth);
    }

    [Fact]
    public void RecycledNodeSlot_DoesNotInheritStaleInlineOrComputedStyles()
    {
        var arena = new NodeArena();
        var oldNode = arena.CreateNode(ElementTag.Div, "Old");
        StyleResolver.SetInlineStyle(arena, oldNode, new StyleDeclaration
        {
            Background = ColorRgba.FromHex("#FF0000"),
            Width = 300f
        });
        var oldIndex = oldNode.Index;

        arena.DestroySubtree(oldNode);
        var newNode = arena.CreateNode(ElementTag.Div, "New");
        Assert.Equal(oldIndex, newNode.Index);
        Assert.NotEqual(oldNode.Generation, newNode.Generation);

        Assert.Null(StyleResolver.GetInlineStyle(arena, newNode));

        var emptySheet = new StyleSheetBuilder(scopeId: 0).Build();
        StyleResolver.ApplyStyleSheet(arena, newNode, emptySheet);
        Assert.Equal(0x00000000u, arena.GetVisualStyle(newNode).BackgroundRgba);
        Assert.False(arena.GetLayoutSpec(newNode).HasExplicitWidth);
    }

    [Fact]
    public void StyleSheetCache_InvalidateScopeAndClear_EvictsCachedEntries()
    {
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();
        var keyA = ComponentStyleKey.Register("M201CacheScopeA");
        var keyB = ComponentStyleKey.Register("M201CacheScopeB");

        var hA = cache.GetOrCreate(theme, keyA, theme.Alias, 0u, static (in AliasToken _) => new StyleSheetBuilder(0).Build());
        var hB = cache.GetOrCreate(theme, keyB, theme.Alias, 0u, static (in AliasToken _) => new StyleSheetBuilder(0).Build());
        Assert.Equal(2, cache.CachedSheetCount);

        var removed = cache.InvalidateScope(keyA.ScopeId);
        Assert.Equal(1, removed);
        Assert.Equal(1, cache.CachedSheetCount);
        Assert.False(cache.TryGetSheet(hA, out _));
        Assert.True(cache.TryGetSheet(hB, out _));

        cache.Clear();
        Assert.Equal(0, cache.CachedSheetCount);
        Assert.False(cache.TryGetSheet(hB, out _));
    }
}

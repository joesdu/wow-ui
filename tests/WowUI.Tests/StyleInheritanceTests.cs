using WowUI.Core;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class StyleInheritanceTests
{
    [Fact]
    public void ApplyStyleTree_ChildTextNodeInheritsColorFontSizeFontWeightAndLineHeightFromParent()
    {
        var arena = new NodeArena();
        var parent = arena.CreateNode(ElementTag.Div, "Container");
        var middle = arena.CreateNode(ElementTag.Div, "Wrapper");
        var text = arena.CreateNode(ElementTag.Text, "Label");
        arena.SetText(text, "Inherited text");
        arena.AppendChild(parent, middle);
        arena.AppendChild(middle, text);

        var clsContainer = CssAtomRegistry.Intern("m202-container");
        arena.ToggleClass(parent, clsContainer, true);

        var parentColor = ColorRgba.FromHex("#722ED1");
        var parentBg = ColorRgba.FromHex("#F9F0FF");

        var builder = new StyleSheetBuilder(scopeId: 0, themeHash: 42u);
        builder.Rule(clsContainer)
            .Color(parentColor)
            .FontSize(20f)
            .FontWeight(700)
            .LineHeight(1.8f)
            // Non-inherited properties must NOT leak to descendants
            .Background(parentBg)
            .Border(2f, parentColor)
            .BorderRadius(10f)
            .Padding(16f)
            .Margin(8f)
            .Width(320f)
            .Opacity(0.8f);
        var sheet = builder.Build();

        StyleResolver.ApplyStyleTree(arena, parent, sheet);

        // Child and grandchild text inherit color, font-size, font-weight, line-height
        Assert.Equal(parentColor.Packed, arena.GetVisualStyle(text).TextColorRgba);
        Assert.Equal(20f, arena.GetVisualStyle(text).FontSize);
        var textComputed = StyleResolver.GetComputedStyle(arena, text);
        Assert.Equal(parentColor.Packed, textComputed.TextColorRgba);
        Assert.Equal(20f, textComputed.FontSize);
        Assert.Equal(700, textComputed.FontWeight);
        Assert.Equal(1.8f, textComputed.LineHeight);

        // Non-inherited properties stay at defaults on child and grandchild
        Assert.Equal(0x00000000u, arena.GetVisualStyle(text).BackgroundRgba);
        Assert.Equal(0x00000000u, arena.GetVisualStyle(text).BorderColorRgba);
        Assert.Equal(0f, arena.GetVisualStyle(text).BorderRadius);
        Assert.Equal(1f, arena.GetVisualStyle(text).Opacity);
        Assert.Equal(EdgeInsets.Zero, arena.GetLayoutSpec(text).Padding);
        Assert.Equal(EdgeInsets.Zero, arena.GetLayoutSpec(text).Margin);
        Assert.Equal(EdgeInsets.Zero, arena.GetLayoutSpec(text).Border);
        Assert.False(arena.GetLayoutSpec(text).HasExplicitWidth);
    }

    [Fact]
    public void ChildExplicitOverride_StopsInheritanceForThatProperty_AndPropagatesNewValueToGrandchildren()
    {
        var arena = new NodeArena();
        var grandParent = arena.CreateNode(ElementTag.Div, "GP");
        var parent = arena.CreateNode(ElementTag.Div, "P");
        var childText = arena.CreateNode(ElementTag.Text, "T");
        arena.AppendChild(grandParent, parent);
        arena.AppendChild(parent, childText);

        var clsGp = CssAtomRegistry.Intern("m202-gp");
        var clsParent = CssAtomRegistry.Intern("m202-parent");
        arena.ToggleClass(grandParent, clsGp, true);
        arena.ToggleClass(parent, clsParent, true);

        var gpColor = ColorRgba.FromHex("#FF4D4F");
        var parentColor = ColorRgba.FromHex("#52C41A");

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(clsGp)
            .Color(gpColor)
            .FontSize(18f)
            .FontWeight(600)
            .LineHeight(1.75f);
        builder.Rule(clsParent)
            .Color(parentColor); // Only overrides color; font-size/weight/line-height continue inheriting from GP
        var sheet = builder.Build();

        StyleResolver.ApplyStyleTree(arena, grandParent, sheet);

        var childComputed = StyleResolver.GetComputedStyle(arena, childText);
        Assert.Equal(parentColor.Packed, childComputed.TextColorRgba);
        Assert.Equal(parentColor.Packed, arena.GetVisualStyle(childText).TextColorRgba);
        Assert.Equal(18f, childComputed.FontSize);
        Assert.Equal(600, childComputed.FontWeight);
        Assert.Equal(1.75f, childComputed.LineHeight);
    }

    [Fact]
    public void SingleNodeParentStateChange_PropagatesInheritedChangesToDescendants_AndRevertsWhenCleared()
    {
        var arena = new NodeArena();
        var button = arena.CreateNode(ElementTag.Button, "Btn");
        var inheritedLabel = arena.CreateNode(ElementTag.Text, "InheritedLabel");
        var overriddenLabel = arena.CreateNode(ElementTag.Text, "OverriddenLabel");
        var nestedUnderOverridden = arena.CreateNode(ElementTag.Text, "NestedUnderOverridden");

        arena.AppendChild(button, inheritedLabel);
        arena.AppendChild(button, overriddenLabel);
        arena.AppendChild(overriddenLabel, nestedUnderOverridden);

        var clsBtn = CssAtomRegistry.Intern("m202-hover-btn");
        var clsFixed = CssAtomRegistry.Intern("m202-fixed-color");
        arena.ToggleClass(button, clsBtn, true);
        arena.ToggleClass(overriddenLabel, clsFixed, true);

        var baseColor = ColorRgba.FromHex("#222222");
        var hoverColor = ColorRgba.FromHex("#1677FF");
        var fixedColor = ColorRgba.FromHex("#FAAD14");

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(clsBtn)
            .Color(baseColor)
            .FontSize(14f)
            .FontWeight(400)
            .LineHeight(1.4f)
            .When(ElementStateFlags.Hover, r => r
                .Color(hoverColor)
                .FontSize(16f)
                .FontWeight(700)
                .LineHeight(1.6f));
        builder.Rule(clsFixed)
            .Color(fixedColor);
        var sheet = builder.Build();

        StyleResolver.ApplyStyleTree(arena, button, sheet);
        Assert.Equal(baseColor.Packed, arena.GetVisualStyle(inheritedLabel).TextColorRgba);
        Assert.Equal(fixedColor.Packed, arena.GetVisualStyle(overriddenLabel).TextColorRgba);
        Assert.Equal(fixedColor.Packed, arena.GetVisualStyle(nestedUnderOverridden).TextColorRgba);

        // Hover button and re-resolve ONLY button (matches single-node RefreshNodeStyle path)
        arena.ClearDirty(inheritedLabel, DirtyFlags.All);
        arena.ClearDirty(overriddenLabel, DirtyFlags.All);
        arena.SetStateFlag(button, ElementStateFlags.Hover, true);
        StyleResolver.ApplyStyleSheet(arena, button, sheet);

        // Inherited label receives all 4 updated inherited properties
        Assert.Equal(hoverColor.Packed, arena.GetVisualStyle(inheritedLabel).TextColorRgba);
        Assert.Equal(16f, arena.GetVisualStyle(inheritedLabel).FontSize);
        Assert.Equal(700, StyleResolver.GetComputedStyle(arena, inheritedLabel).FontWeight);
        Assert.Equal(1.6f, StyleResolver.GetComputedStyle(arena, inheritedLabel).LineHeight);
        Assert.True((arena.GetDirty(inheritedLabel) & (DirtyFlags.Layout | DirtyFlags.Paint)) == (DirtyFlags.Layout | DirtyFlags.Paint));

        // Overridden label keeps its explicit color, while still inheriting font-size/weight/line-height
        Assert.Equal(fixedColor.Packed, arena.GetVisualStyle(overriddenLabel).TextColorRgba);
        Assert.Equal(fixedColor.Packed, arena.GetVisualStyle(nestedUnderOverridden).TextColorRgba);
        Assert.Equal(16f, arena.GetVisualStyle(overriddenLabel).FontSize);
        Assert.Equal(700, StyleResolver.GetComputedStyle(arena, nestedUnderOverridden).FontWeight);
        Assert.Equal(1.6f, StyleResolver.GetComputedStyle(arena, nestedUnderOverridden).LineHeight);

        // Hover off on button -> inherited descendants revert cleanly
        arena.SetStateFlag(button, ElementStateFlags.Hover, false);
        StyleResolver.ApplyStyleSheet(arena, button, sheet);

        Assert.Equal(baseColor.Packed, arena.GetVisualStyle(inheritedLabel).TextColorRgba);
        Assert.Equal(14f, arena.GetVisualStyle(inheritedLabel).FontSize);
        Assert.Equal(400, StyleResolver.GetComputedStyle(arena, inheritedLabel).FontWeight);
        Assert.Equal(1.4f, StyleResolver.GetComputedStyle(arena, inheritedLabel).LineHeight);
        Assert.Equal(fixedColor.Packed, arena.GetVisualStyle(overriddenLabel).TextColorRgba);
    }

    [Fact]
    public void InlineInheritedStyleOnParent_PropagatesToChildren_AndRevertsOnClear()
    {
        var arena = new NodeArena();
        var parent = arena.CreateNode(ElementTag.Div, "Parent");
        var child = arena.CreateNode(ElementTag.Text, "Child");
        arena.AppendChild(parent, child);

        var clsParent = CssAtomRegistry.Intern("m202-inline-parent");
        arena.ToggleClass(parent, clsParent, true);

        var ruleColor = ColorRgba.FromHex("#333333");
        var inlineColor = ColorRgba.FromHex("#EB2F96");

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(clsParent).Color(ruleColor).FontWeight(500);
        var sheet = builder.Build();

        StyleResolver.ApplyStyleTree(arena, parent, sheet);
        Assert.Equal(ruleColor.Packed, arena.GetVisualStyle(child).TextColorRgba);
        Assert.Equal(500, StyleResolver.GetComputedStyle(arena, child).FontWeight);

        // Inline color + font-weight on parent propagates immediately to child
        arena.ClearDirty(child, DirtyFlags.All);
        StyleResolver.SetInlineStyle(arena, parent, new StyleDeclaration
        {
            Color = inlineColor,
            FontWeight = 800,
            LineHeight = 2.0f
        });
        Assert.Equal(inlineColor.Packed, arena.GetVisualStyle(child).TextColorRgba);
        Assert.Equal(800, StyleResolver.GetComputedStyle(arena, child).FontWeight);
        Assert.Equal(2.0f, StyleResolver.GetComputedStyle(arena, child).LineHeight);
        Assert.True((arena.GetDirty(child) & (DirtyFlags.Layout | DirtyFlags.Paint)) == (DirtyFlags.Layout | DirtyFlags.Paint));

        // Clear inline style on parent -> child reverts to parent's stylesheet values
        StyleResolver.ClearInlineStyle(arena, parent);
        Assert.Equal(ruleColor.Packed, arena.GetVisualStyle(child).TextColorRgba);
        Assert.Equal(500, StyleResolver.GetComputedStyle(arena, child).FontWeight);
        Assert.Equal(ComputedStyle.DefaultLineHeight, StyleResolver.GetComputedStyle(arena, child).LineHeight);
    }

    [Fact]
    public void RemovingChildInlineOverride_FallsBackToParentsUpdatedInheritedColor()
    {
        var arena = new NodeArena();
        var parent = arena.CreateNode(ElementTag.Div, "Parent");
        var child = arena.CreateNode(ElementTag.Text, "Child");
        arena.AppendChild(parent, child);

        var clsParent = CssAtomRegistry.Intern("m202-fallback-parent");
        arena.ToggleClass(parent, clsParent, true);

        var initialParentColor = ColorRgba.FromHex("#111111");
        var hoverParentColor = ColorRgba.FromHex("#00AAFF");
        var childInlineColor = ColorRgba.FromHex("#FF0000");

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(clsParent)
            .Color(initialParentColor)
            .When(ElementStateFlags.Hover, r => r.Color(hoverParentColor));
        var sheet = builder.Build();

        StyleResolver.ApplyStyleTree(arena, parent, sheet);
        StyleResolver.SetInlineStyle(arena, child, new StyleDeclaration { Color = childInlineColor });
        Assert.Equal(childInlineColor.Packed, arena.GetVisualStyle(child).TextColorRgba);

        // Parent's color changes while child has an explicit inline override
        arena.SetStateFlag(parent, ElementStateFlags.Hover, true);
        StyleResolver.ApplyStyleSheet(arena, parent, sheet);
        Assert.Equal(childInlineColor.Packed, arena.GetVisualStyle(child).TextColorRgba);

        // Clearing child's inline override should reveal parent's CURRENT hover color, not the stale initial color
        StyleResolver.ClearInlineStyle(arena, child);
        Assert.Equal(hoverParentColor.Packed, arena.GetVisualStyle(child).TextColorRgba);
    }

    [Fact]
    public void InheritedColorOnlyPropagation_MarksChildPaintDirtyWithoutLayoutDirty()
    {
        var arena = new NodeArena();
        var parent = arena.CreateNode(ElementTag.Div, "Parent");
        var child = arena.CreateNode(ElementTag.Text, "Child");
        arena.AppendChild(parent, child);

        var clsParent = CssAtomRegistry.Intern("m202-paint-parent");
        arena.ToggleClass(parent, clsParent, true);

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(clsParent)
            .Color(ColorRgba.FromHex("#111111"))
            .When(ElementStateFlags.Hover, r => r.Color(ColorRgba.FromHex("#1677FF")));
        var sheet = builder.Build();

        StyleResolver.ApplyStyleTree(arena, parent, sheet);
        arena.ClearDirty(parent, DirtyFlags.All);
        arena.ClearDirty(child, DirtyFlags.All);

        arena.SetStateFlag(parent, ElementStateFlags.Hover, true);
        arena.ClearDirty(parent, DirtyFlags.All);
        var impact = StyleResolver.ApplyStyleSheet(arena, parent, sheet);

        Assert.Equal(StyleChangeImpact.PaintOnly, impact);
        Assert.Equal(DirtyFlags.Paint, arena.GetDirty(child));
    }

    [Fact]
    public void RootNodeWithoutParent_UsesCssDefaultInheritedValues()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Div, "Root");
        var emptySheet = new StyleSheetBuilder(scopeId: 0).Build();

        StyleResolver.ApplyStyleSheet(arena, root, emptySheet);

        var computed = StyleResolver.GetComputedStyle(arena, root);
        Assert.Equal(NodeVisualStyle.Default.TextColorRgba, computed.TextColorRgba);
        Assert.Equal(NodeVisualStyle.Default.FontSize, computed.FontSize);
        Assert.Equal(ComputedStyle.DefaultFontWeight, computed.FontWeight);
        Assert.Equal(ComputedStyle.DefaultLineHeight, computed.LineHeight);
    }
}

using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class StyleUnitsAndColorsTests
{
    [Theory]
    [InlineData("0", CssLengthUnit.Px, 0f, 0f, 0f, 0f)]
    [InlineData("16px", CssLengthUnit.Px, 16f, 0f, 0f, 0f)]
    [InlineData("-8.5PX", CssLengthUnit.Px, -8.5f, 0f, 0f, 0f)]
    [InlineData("50%", CssLengthUnit.Percent, 0f, 50f, 0f, 0f)]
    [InlineData("1.5em", CssLengthUnit.Em, 0f, 0f, 1.5f, 0f)]
    [InlineData(".25EM", CssLengthUnit.Em, 0f, 0f, 0.25f, 0f)]
    [InlineData("2rem", CssLengthUnit.Rem, 0f, 0f, 0f, 2f)]
    [InlineData("auto", CssLengthUnit.Auto, 0f, 0f, 0f, 0f)]
    [InlineData("AUTO", CssLengthUnit.Auto, 0f, 0f, 0f, 0f)]
    [InlineData("calc(100% - 16px)", CssLengthUnit.Calc, -16f, 100f, 0f, 0f)]
    [InlineData("calc(50% + 1.5em - 0.5rem + 8px)", CssLengthUnit.Calc, 8f, 50f, 1.5f, -0.5f)]
    [InlineData("calc(10px + 2 * 1rem)", CssLengthUnit.Calc, 10f, 0f, 0f, 2f)]
    [InlineData("calc((100% - 24px) / 2)", CssLengthUnit.Calc, -12f, 50f, 0f, 0f)]
    [InlineData("calc(2 * (1rem + 4px))", CssLengthUnit.Calc, 8f, 0f, 0f, 2f)]
    [InlineData("calc(100% - calc(16px + 1em))", CssLengthUnit.Calc, -16f, 100f, -1f, 0f)]
    [InlineData("calc(-(10px + 1em))", CssLengthUnit.Calc, -10f, 0f, -1f, 0f)]
    [InlineData("calc(0)", CssLengthUnit.Calc, 0f, 0f, 0f, 0f)]
    public void CssLength_Parse_ValidUnitsAndCalcExpressions(
        string text,
        CssLengthUnit expectedUnit,
        float px,
        float pct,
        float em,
        float rem)
    {
        Assert.True(CssLength.TryParse(text, out var len));
        Assert.Equal(expectedUnit, len.Unit);
        Assert.Equal(px, len.PxValue, 3);
        Assert.Equal(pct, len.PercentValue, 3);
        Assert.Equal(em, len.EmValue, 3);
        Assert.Equal(rem, len.RemValue, 3);

        // Verify parity with netstandard2.0 compiler parser
        Assert.True(CssValueParser.TryParseLength(text, out var compiled));
        Assert.Equal((byte)expectedUnit, (byte)compiled.Kind);
        Assert.Equal(px, compiled.Px, 3);
        Assert.Equal(pct, compiled.Percent, 3);
        Assert.Equal(em, compiled.Em, 3);
        Assert.Equal(rem, compiled.Rem, 3);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("16")]
    [InlineData("10xyz")]
    [InlineData("calc()")]
    [InlineData("calc(100%-16px)")]
    [InlineData("calc(10px * 20px)")]
    [InlineData("calc(100% / 0)")]
    [InlineData("calc(100% / 10px)")]
    [InlineData("calc(auto + 10px)")]
    [InlineData("calc(10px + 5)")]
    [InlineData("calc(10)")]
    [InlineData("calc((100% - 16px)")]
    [InlineData("calc(100% - 16px))")]
    public void CssLength_TryParse_RejectsInvalidSyntax(string invalid)
    {
        Assert.False(CssLength.TryParse(invalid, out _));
        Assert.False(CssValueParser.TryParseLength(invalid, out _));
    }

    [Fact]
    public void CssLength_ResolvesAgainstContainingBlockElementParentAndRootFontSizes()
    {
        var ctx = new CssLengthContext(
            ContainingBlockSize: 400f,
            ElementFontSize: 20f,
            ParentFontSize: 16f,
            RootFontSize: 12f);

        Assert.Equal(24f, CssLength.Px(24f).Resolve(in ctx), 3);
        Assert.Equal(200f, CssLength.Percent(50f).Resolve(in ctx), 3);
        Assert.Equal(30f, CssLength.Em(1.5f).Resolve(in ctx), 3);
        Assert.Equal(24f, CssLength.Rem(2f).Resolve(in ctx), 3);

        // font-size resolves em & % against ParentFontSize (16px), rem against RootFontSize (12px)
        Assert.Equal(24f, CssLength.Em(1.5f).Resolve(in ctx, forFontSize: true), 3);
        Assert.Equal(24f, CssLength.Percent(150f).Resolve(in ctx, forFontSize: true), 3);
        Assert.Equal(24f, CssLength.Rem(2f).Resolve(in ctx, forFontSize: true), 3);

        // Linear calc: -16px + 50%(400)=200 + 1em(20)=20 + 2rem(12)=24 => 228px
        var calc = CssLength.Parse("calc(50% + 1em + 2rem - 16px)");
        Assert.Equal(228f, calc.Resolve(in ctx), 3);

        // Auto returns false from TryResolve
        Assert.False(CssLength.Auto.TryResolve(in ctx, out _));
        Assert.Equal(-1f, CssLength.Auto.Resolve(in ctx, autoFallback: -1f));
    }

    [Fact]
    public void StyleResolver_ResolvesPercentEmRemCalcAndAutoInTree()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var container = arena.CreateNode(ElementTag.Div, "Container");
        var child = arena.CreateNode(ElementTag.Div, "Child");
        arena.AppendChild(root, container);
        arena.AppendChild(container, child);

        var clsRoot = CssAtomRegistry.Intern("m206-root");
        var clsContainer = CssAtomRegistry.Intern("m206-container");
        var clsChild = CssAtomRegistry.Intern("m206-child");
        arena.ToggleClass(root, clsRoot, true);
        arena.ToggleClass(container, clsContainer, true);
        arena.ToggleClass(child, clsChild, true);

        // Root font-size = 16px -> 1rem = 16px
        // Container: width 500px, height 300px, padding 20px, border 5px -> content box = 450 x 250; font-size 1.25em (= 20px)
        // Child: font-size 1.5em (= 30px from parent 20px), width calc(50% - 1em + 1rem) (= 225 - 30 + 16 = 211px),
        //        height 40% (= 100px of 250), padding 10% 1rem (= 45px vertical of CB width 450, 16px horizontal),
        //        border-radius 0.5em (= 15px from child's OWN 30px font-size!), gap 0.5rem (= 8px)
        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(clsRoot).FontSize(16f);
        builder.Rule(clsContainer)
            .Width(500f)
            .Height(300f)
            .Padding(20f)
            .BorderWidth(5f)
            .FontSize(CssLength.Em(1.25f));
        builder.Rule(clsChild)
            .Width(CssLength.Parse("calc(50% - 1em + 1rem)"))
            .Height(CssLength.Percent(40f))
            .Padding(CssLength.Percent(10f), CssLength.Rem(1f))
            .BorderRadius(CssLength.Em(0.5f))
            .Gap(CssLength.Rem(0.5f))
            .FontSize(CssLength.Em(1.5f))
            .When(ElementStateFlags.Hover, r => r.Width(CssLength.Auto));
        var sheet = builder.Build();

        StyleResolver.ApplyStyleTree(arena, root, sheet);

        Assert.Equal(16f, StyleResolver.GetRootFontSize(arena));
        Assert.Equal(20f, arena.GetVisualStyle(container).FontSize, 3);
        Assert.Equal(30f, arena.GetVisualStyle(child).FontSize, 3);

        ref var childLayout = ref arena.GetLayoutSpec(child);
        ref var childVisual = ref arena.GetVisualStyle(child);
        Assert.True(childLayout.HasExplicitWidth);
        Assert.Equal(211f, childLayout.Width, 3);
        Assert.True(childLayout.HasExplicitHeight);
        Assert.Equal(100f, childLayout.Height, 3);
        Assert.Equal(new EdgeInsets(45f, 16f, 45f, 16f), childLayout.Padding);
        Assert.Equal(8f, childLayout.Gap, 3);
        Assert.Equal(15f, childVisual.BorderRadius, 3);

        // Hover sets width: auto -> resets HasExplicitWidth to false!
        arena.SetStateFlag(child, ElementStateFlags.Hover, true);
        StyleResolver.ResolveDirtyTree(arena, root, sheet);
        Assert.False(arena.GetLayoutSpec(child).HasExplicitWidth);
        Assert.Equal(0f, arena.GetLayoutSpec(child).Width);

        // Clearing hover restores calc(50% - 1em + 1rem) = 211px
        arena.SetStateFlag(child, ElementStateFlags.Hover, false);
        StyleResolver.ResolveDirtyTree(arena, root, sheet);
        Assert.True(arena.GetLayoutSpec(child).HasExplicitWidth);
        Assert.Equal(211f, arena.GetLayoutSpec(child).Width, 3);
    }

    [Fact]
    public void InlineFontSizeOverride_UpdatesEmLengthsFromStylesheetRules_AndParentFontChangeTriggersIncrementalEmRecalc()
    {
        var arena = new NodeArena();
        var parent = arena.CreateNode(ElementTag.Div, "Parent");
        var emChild = arena.CreateNode(ElementTag.Div, "EmChild");
        var fixedSibling = arena.CreateNode(ElementTag.Div, "FixedSibling");
        arena.AppendChild(parent, emChild);
        arena.AppendChild(parent, fixedSibling);

        var clsParent = CssAtomRegistry.Intern("m206-inc-parent");
        var clsEm = CssAtomRegistry.Intern("m206-inc-em");
        var clsFixed = CssAtomRegistry.Intern("m206-inc-fixed");
        arena.ToggleClass(parent, clsParent, true);
        arena.ToggleClass(emChild, clsEm, true);
        arena.ToggleClass(fixedSibling, clsFixed, true);

        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(clsParent)
            .FontSize(14f)
            .When(ElementStateFlags.Hover, r => r.FontSize(20f));
        builder.Rule(clsEm).Width(CssLength.Em(2f));
        builder.Rule(clsFixed).Width(100f);
        var sheet = builder.Build();
        StyleResolver.AddGlobalStyleSheet(arena, sheet);

        StyleResolver.ResolveTree(arena, parent);
        Assert.Equal(28f, arena.GetLayoutSpec(emChild).Width, 3);

        // Parent hovers (font-size 14 -> 20): ResolveDirtyTree recomputes parent + emChild (2), NOT fixedSibling!
        arena.ClearDirty(parent, DirtyFlags.All | DirtyFlags.SubtreeDirty);
        arena.ClearDirty(emChild, DirtyFlags.All | DirtyFlags.SubtreeDirty);
        arena.ClearDirty(fixedSibling, DirtyFlags.All | DirtyFlags.SubtreeDirty);

        arena.SetStateFlag(parent, ElementStateFlags.Hover, true);
        var stats = StyleResolver.ResolveDirtyTree(arena, parent);
        Assert.Equal(2, stats.NodesRecomputed);
        Assert.Equal(40f, arena.GetLayoutSpec(emChild).Width, 3);
        Assert.Equal(100f, arena.GetLayoutSpec(fixedSibling).Width, 3);

        // Inline font-size override on emChild (32px) resolves stylesheet '2em' width to 64px on resolve!
        StyleResolver.SetInlineStyle(arena, emChild, new StyleDeclaration { FontSize = 32f });
        StyleResolver.ResolveNode(arena, emChild);
        Assert.Equal(64f, arena.GetLayoutSpec(emChild).Width, 3);
    }

    [Theory]
    // Hex 3/4/6/8
    [InlineData("#f0a", 255, 0, 170, 255)]
    [InlineData("#f0a8", 255, 0, 170, 136)]
    [InlineData("#1677FF", 22, 119, 255, 255)]
    [InlineData("#1677FF80", 22, 119, 255, 128)]
    // rgb() / rgba() comma syntax
    [InlineData("rgb(22, 119, 255)", 22, 119, 255, 255)]
    [InlineData("rgb(100%, 50%, 0%)", 255, 128, 0, 255)]
    [InlineData("rgba(22, 119, 255, 0.5)", 22, 119, 255, 128)]
    [InlineData("rgba(22, 119, 255, 50%)", 22, 119, 255, 128)]
    [InlineData("rgb(300, -10, 128, 1.5)", 255, 0, 128, 255)]
    // rgb() / rgba() CSS Color 4 space/slash syntax
    [InlineData("rgb(22 119 255)", 22, 119, 255, 255)]
    [InlineData("rgb(22 119 255 / 0.5)", 22, 119, 255, 128)]
    [InlineData("rgba(100% 0% 50% / 25%)", 255, 0, 128, 64)]
    // hsl() / hsla() comma & space/slash syntax & angle units
    [InlineData("hsl(0, 100%, 50%)", 255, 0, 0, 255)]
    [InlineData("hsl(120, 100%, 50%)", 0, 255, 0, 255)]
    [InlineData("hsl(240, 100%, 50%)", 0, 0, 255, 255)]
    [InlineData("hsl(60deg, 100%, 50%)", 255, 255, 0, 255)]
    [InlineData("hsl(180deg, 100%, 50%)", 0, 255, 255, 255)]
    [InlineData("hsl(300deg, 100%, 50%)", 255, 0, 255, 255)]
    [InlineData("hsl(-120deg, 100%, 50%)", 0, 0, 255, 255)]
    [InlineData("hsl(480deg, 100%, 50%)", 0, 255, 0, 255)]
    [InlineData("hsl(0.5turn, 100%, 50%)", 0, 255, 255, 255)]
    [InlineData("hsl(200grad, 100%, 50%)", 0, 255, 255, 255)]
    [InlineData("hsl(3.14159265rad, 100%, 50%)", 0, 255, 255, 255)]
    [InlineData("hsla(215, 100%, 54%, 0.5)", 20, 118, 255, 128)]
    [InlineData("hsl(215deg 100% 54% / 50%)", 20, 118, 255, 128)]
    [InlineData("hsl(0, 0%, 50%)", 128, 128, 128, 255)]
    // Named keywords
    [InlineData("transparent", 0, 0, 0, 0)]
    [InlineData("white", 255, 255, 255, 255)]
    [InlineData("black", 0, 0, 0, 255)]
    [InlineData("orange", 255, 165, 0, 255)]
    public void ColorRgba_Parse_SupportsHexRgbRgbaHslHslaAndNamedColors(
        string css,
        byte r,
        byte g,
        byte b,
        byte a)
    {
        Assert.True(ColorRgba.TryParse(css, out var color));
        Assert.Equal(new ColorRgba(r, g, b, a), color);

        // Verify exact parity with netstandard2.0 compiler parser
        Assert.True(CssValueParser.TryParseColor(css, out var cr, out var cg, out var cb, out var ca));
        Assert.Equal(r, cr);
        Assert.Equal(g, cg);
        Assert.Equal(b, cb);
        Assert.Equal(a, ca);
    }

    [Theory]
    [InlineData("")]
    [InlineData("#12")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    [InlineData("rgb(255, 0)")]
    [InlineData("rgb(255, 0, 0")]
    [InlineData("rgb(255, 0 0)")]
    [InlineData("rgb(255 0, 0)")]
    [InlineData("rgb(255 0 0, 0.5)")]
    [InlineData("rgba(255, 0, 0 / 0.5)")]
    [InlineData("hsl(120, 50, 50)")]
    [InlineData("hsl(120foo, 50%, 50%)")]
    [InlineData("hsla(120, 50%, 50%, 0.5, 1)")]
    [InlineData("notacolor")]
    public void ColorRgba_TryParse_RejectsInvalidColors(string invalid)
    {
        Assert.False(ColorRgba.TryParse(invalid, out _));
        Assert.False(CssValueParser.TryParseColor(invalid, out _, out _, out _, out _));
    }

    [Fact]
    public void WowUiCodeEmitter_EmitsTypedCssLengthsCalcShorthandsAndRgbHslColors()
    {
        const string source = """
            @namespace Snapshot.Units
            <template>
              <div class="box">Hello</div>
            </template>
            <style scoped>
            .box {
              width: calc(100% - 2rem);
              height: auto;
              padding: 0.5em 1rem;
              margin: 4px 8px 12px 16px;
              font-size: 1.25em;
              line-height: 150%;
              border-radius: 50%;
              border-width: 2px;
              background: rgba(22, 119, 255, 0.5);
              color: hsl(120, 100%, 25%);
              border-color: #f0a8;
            }
            </style>
            """;

        var doc = WowUiParser.Parse("UnitBox.wowui", source);
        Assert.Empty(doc.Diagnostics);

        var code = WowUiCodeEmitter.EmitComponentCode(doc);

        Assert.Contains(".Width(CssLength.Calc(0f, 100f, 0f, -2f))", code);
        Assert.Contains(".Height(CssLength.Auto)", code);
        Assert.Contains(".Padding(CssLength.Em(0.5f), CssLength.Rem(1f))", code);
        Assert.Contains(".Margin(new CssEdgeInsets(CssLength.Px(4f), CssLength.Px(8f), CssLength.Px(12f), CssLength.Px(16f)))", code);
        Assert.Contains(".FontSize(CssLength.Em(1.25f))", code);
        Assert.Contains(".LineHeight(1.5f)", code);
        Assert.Contains(".BorderRadius(CssLength.Percent(50f))", code);
        Assert.Contains(".BorderWidth(2f)", code);
        Assert.Contains(".Background(new ColorRgba(22, 119, 255, 128))", code);
        Assert.Contains(".Color(new ColorRgba(0, 128, 0, 255))", code);
        Assert.Contains(".BorderColor(new ColorRgba(255, 0, 170, 136))", code);
    }

    [Fact]
    public void CssEdgeInsets_TryParse_SupportsOneTwoThreeAndFourValuesIncludingCalc()
    {
        Assert.True(CssEdgeInsets.TryParse("1rem", out var one));
        Assert.Equal(CssEdgeInsets.All(CssLength.Rem(1f)), one);

        Assert.True(CssEdgeInsets.TryParse("calc(100% - 16px) 2em", out var two));
        Assert.Equal(CssLength.Calc(-16f, 100f, 0f, 0f), two.Top);
        Assert.Equal(CssLength.Em(2f), two.Right);
        Assert.Equal(two.Top, two.Bottom);
        Assert.Equal(two.Right, two.Left);

        Assert.True(CssEdgeInsets.TryParse("4px 8px 12px", out var three));
        Assert.Equal(new CssEdgeInsets(CssLength.Px(4f), CssLength.Px(8f), CssLength.Px(12f), CssLength.Px(8f)), three);

        Assert.True(CssEdgeInsets.TryParse("1px 2px 3px 4px", out var four));
        Assert.Equal(new CssEdgeInsets(CssLength.Px(1f), CssLength.Px(2f), CssLength.Px(3f), CssLength.Px(4f)), four);

        Assert.False(CssEdgeInsets.TryParse("1px 2px 3px 4px 5px", out _));
    }
}

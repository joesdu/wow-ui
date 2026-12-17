using System.Text.Json;
using WowUI.AntDesign;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.LanguageServer;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class CompilerAstAndLessTests
{
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Lexer_ProducesExactPositionedTokens_AcrossLfAndCrLf(string nl)
    {
        var source = string.Join(nl,
            "@namespace Demo.Lex",
            "@import UI = Demo.Components.AppButton",
            "@param string Title = \"Hi\"",
            "<script>",
            "var marker = \"</script> inside string\";",
            "</script>",
            "<template>",
            "  <Card>",
            "    <template slot=\"footer\">",
            "      <UI Disabled onClick={Save}>{Title}</UI>",
            "    </template>",
            "  </Card>",
            "</template>",
            "<style scoped lang=\"less\">",
            "// comment with </style> ignored",
            ".box { width: 10px; }",
            "</style>");

        var tokens = WowUiLexer.Tokenize(source);

        Assert.Contains(tokens, t => t.Kind == WowTokenKind.DirectiveKeyword && t.Text == "@import");
        Assert.Contains(tokens, t => t.Kind == WowTokenKind.SectionOpen && t.Text == "<style scoped lang=\"less\">");
        Assert.Contains(tokens, t => t.Kind == WowTokenKind.Identifier && t.Text == "UI");
        Assert.Contains(tokens, t => t.Kind == WowTokenKind.BraceExpression && t.Text == "{Save}");
        Assert.Contains(tokens, t => t.Kind == WowTokenKind.BraceExpression && t.Text == "{Title}");
        Assert.Equal(WowTokenKind.EndOfFile, tokens[^1].Kind);

        // Every non-EOF token span must slice back to its exact text in the original source
        foreach (var tok in tokens)
        {
            if (tok.Kind == WowTokenKind.EndOfFile) continue;
            Assert.Equal(tok.Text, source.Substring(tok.StartOffset, tok.Length));
        }

        // Verify nested <template slot="footer"> did NOT prematurely close the outer <template> section
        var doc = WowUiParser.Parse("NestedTemplate.wowui", source);
        Assert.Empty(doc.Diagnostics);
        Assert.NotNull(doc.TemplateRoot);
        Assert.Equal("Card", doc.TemplateRoot!.Tag);
        Assert.True(doc.TemplateRoot.IsCustomComponent);
        var innerTemplate = Assert.Single(doc.TemplateRoot.Children);
        Assert.Equal("template", innerTemplate.Tag);
        Assert.False(innerTemplate.IsCustomComponent);
        Assert.Equal("footer", innerTemplate.Attributes["slot"]);
        var uiBtn = Assert.Single(innerTemplate.Children);
        Assert.Equal("UI", uiBtn.Tag);
        Assert.True(uiBtn.IsCustomComponent);
        Assert.Contains("var marker = \"</script> inside string\";", doc.ScriptCode);
    }

    [Fact]
    public void Parser_ParsesImportsControlFlowSlotsPascalCaseAndTypedAttributes()
    {
        const string source = """
            @namespace Demo.Ast
            @using System.Collections.Generic
            @import Demo.Controls
            @import PrimaryBtn = Demo.Controls.AppButton
            @param Dictionary<string, int> Counts = new()

            <template>
              <div class="root" ref={_root} style:width={WidthPx}>
                @if (IsLoading) {
                  <text>Loading...</text>
                } @else if (HasError) {
                  <text class="err">{ErrorMsg}</text>
                } @else {
                  @for (var item in Items; key: item.Id; index: idx) {
                    <PrimaryBtn Disabled command={Vm.SelectCommand} bind:value={item.Name} onClick={OnSelect} />
                  }
                }

                @switch (Mode) {
                  @case Flag ? 1 : 2:
                    <MyNs.Badge Label="One" />
                  @default:
                    <slot name="empty">
                      <text>Empty Fallback</text>
                    </slot>
                }

                <slot />
              </div>
            </template>
            """;

        var doc = WowUiParser.Parse("FullAst.wowui", source);
        Assert.Empty(doc.Diagnostics);

        // Imports
        Assert.Equal(2, doc.Imports.Count);
        Assert.False(doc.Imports[0].IsAlias);
        Assert.Equal("Demo.Controls", doc.Imports[0].Target);
        Assert.True(doc.Imports[1].IsAlias);
        Assert.Equal("PrimaryBtn", doc.Imports[1].Alias);
        Assert.Equal("Demo.Controls.AppButton", doc.Imports[1].Target);

        // Generic @param with space inside type arguments
        var param = Assert.Single(doc.Params);
        Assert.Equal("Dictionary<string, int>", param.TypeName);
        Assert.Equal("Counts", param.PropertyName);
        Assert.Equal("new()", param.DefaultExpression);

        // Root attributes
        var root = doc.TemplateRoot!;
        Assert.False(root.IsCustomComponent);
        Assert.Contains(root.AttributeNodes, a => a.Name == "ref" && a.Kind == WowAttributeKind.Ref && a.IsExpression);
        Assert.Contains(root.AttributeNodes, a => a.Name == "style:width" && a.Kind == WowAttributeKind.StyleBinding && a.BindingTarget == "width");

        // @if / @else if / @else
        var ifNode = Assert.IsType<WowIfNode>(root.ChildNodes[0]);
        Assert.Equal(3, ifNode.Branches.Count);
        Assert.Equal("IsLoading", ifNode.Branches[0].Condition);
        Assert.Equal("IsLoading", source.Substring(ifNode.Branches[0].ConditionSpan.StartOffset, ifNode.Branches[0].ConditionSpan.Length));
        Assert.Equal("HasError", ifNode.Branches[1].Condition);
        Assert.True(ifNode.Branches[2].IsElse);

        // @for inside @else
        var forNode = Assert.IsType<WowForNode>(Assert.Single(ifNode.Branches[2].Body));
        Assert.Null(forNode.ItemType);
        Assert.Equal("item", forNode.ItemVariable);
        Assert.Equal("Items", forNode.SourceExpression);
        Assert.Equal("Items", source.Substring(forNode.SourceSpan.StartOffset, forNode.SourceSpan.Length));
        Assert.Equal("item.Id", forNode.KeyExpression);
        Assert.Equal("item.Id", source.Substring(forNode.KeySpan.StartOffset, forNode.KeySpan.Length));
        Assert.Equal("idx", forNode.IndexVariable);

        // PascalCase component + boolean shorthand + command + bind:value + onClick
        var btn = Assert.IsType<WowTemplateElement>(Assert.Single(forNode.Body));
        Assert.Equal("PrimaryBtn", btn.Tag);
        Assert.True(btn.IsCustomComponent);
        Assert.True(btn.IsSelfClosing);
        Assert.Contains(btn.AttributeNodes, a => a.Name == "Disabled" && a.Kind == WowAttributeKind.BooleanShorthand && a.IsBooleanShorthand && a.Value == "true");
        Assert.Contains(btn.AttributeNodes, a => a.Name == "command" && a.Kind == WowAttributeKind.Command && a.IsExpression);
        Assert.Contains(btn.AttributeNodes, a => a.Name == "bind:value" && a.Kind == WowAttributeKind.Bind && a.BindingTarget == "value");
        Assert.Contains(btn.AttributeNodes, a => a.Name == "onClick" && a.Kind == WowAttributeKind.Event);

        // @switch with ternary inside @case + qualified PascalCase <MyNs.Badge> + named <slot> with fallback
        var switchNode = Assert.IsType<WowSwitchNode>(root.ChildNodes[1]);
        Assert.Equal("Mode", switchNode.Expression);
        Assert.Equal(2, switchNode.Cases.Count);
        Assert.False(switchNode.Cases[0].IsDefault);
        Assert.Equal("Flag ? 1 : 2", switchNode.Cases[0].CaseExpression);
        var badge = Assert.IsType<WowTemplateElement>(Assert.Single(switchNode.Cases[0].Body));
        Assert.Equal("MyNs.Badge", badge.Tag);
        Assert.True(badge.IsCustomComponent);

        Assert.True(switchNode.Cases[1].IsDefault);
        var emptySlot = Assert.IsType<WowSlotNode>(Assert.Single(switchNode.Cases[1].Body));
        Assert.Equal("empty", emptySlot.Name);
        var fallbackText = Assert.IsType<WowTemplateElement>(Assert.Single(emptySlot.FallbackChildren));
        Assert.Equal("Empty Fallback", fallbackText.TextContent);

        // Default self-closing <slot />
        var defaultSlot = Assert.IsType<WowSlotNode>(root.ChildNodes[2]);
        Assert.Null(defaultSlot.Name);
        Assert.Empty(defaultSlot.FallbackChildren);
    }

    [Fact]
    public void Parser_RecoversAcrossMultipleSyntaxErrorsInSingleFile()
    {
        const string source = """
            @namespace Demo.Recovery
            @import 123Bad =
            @param BrokenParam
            <template>
              <div class="outer">
                <text>Hello</wrong></text>
                <span class="never-closed">Oops
                @for (broken header) {
                  <button>Still Parsed</button>
                }
              </div>
            </template>
            <style scoped lang="less">
              .card {
                color: @missing-color;
                .missing-mixin();
              }
              .bad > {
                width: 10px;
              }
            </style>
            """;

        var doc = WowUiParser.Parse("MultiError.wowui", source);

        Assert.Contains(doc.Diagnostics, d => d.Code == "WOW003" && d.Message.Contains("@import", StringComparison.Ordinal));
        Assert.Contains(doc.Diagnostics, d => d.Code == "WOW003" && d.Message.Contains("@param", StringComparison.Ordinal));
        Assert.Contains(doc.Diagnostics, d => d.Code == "WOW005" && source.Substring(d.StartOffset, d.Length) == "</wrong>");
        Assert.Contains(doc.Diagnostics, d => d.Code == "WOW007" && source.Substring(d.StartOffset, d.Length) == "<span class=\"never-closed\">");
        Assert.Contains(doc.Diagnostics, d => d.Code == "WOW016" && d.Message.Contains("@for", StringComparison.Ordinal));
        Assert.Contains(doc.Diagnostics, d => d.Code == "WOW012" && d.Message.Contains("@missing-color", StringComparison.Ordinal));
        Assert.Contains(doc.Diagnostics, d => d.Code == "WOW013" && d.Message.Contains(".missing-mixin", StringComparison.Ordinal));
        Assert.Contains(doc.Diagnostics, d => d.Code == "WOW009" && source.Substring(d.StartOffset, d.Length) == ".bad >");

        // Despite errors, root element and sibling subtrees were still recovered!
        Assert.NotNull(doc.TemplateRoot);
        Assert.Equal("div", doc.TemplateRoot!.Tag);
        Assert.True(doc.TemplateRoot.Children.Count >= 2);
    }

    [Fact]
    public void LessCompiler_VariablesScopingInterpolationNestingAndCartesianSelectors()
    {
        const string less = """
            // Line comment should be ignored
            @prefix: "wow";
            @pad: 10px;
            @radius: {token.BorderRadius};

            /* Block comment */
            .@{prefix}-card {
              @pad: 18px; // shadowed locally
              padding: @pad;
              border-radius: @radius;

              &-header {
                padding: @pad / 2;
              }

              & > .@{prefix}-item {
                margin: @pad - 6px;
              }

              &:hover {
                opacity: 0.9;
              }
            }

            .sibling {
              // Must still see outer @pad = 10px
              padding: @pad;
            }

            .a, .b {
              .c, .d {
                width: (@pad + 14px) / 2;
              }
              &-x, &:hover {
                height: @pad * 3;
              }
            }
            """;

        var diags = new List<WowDiagnostic>();
        var rules = LessCompiler.Compile(less, diags);
        Assert.Empty(diags);

        var card = Assert.Single(rules, r => r.Selector == ".wow-card");
        Assert.Contains(card.Declarations, d => d.Property == "padding" && d.RawValue == "18px");
        Assert.Contains(card.Declarations, d => d.Property == "border-radius" && d.RawValue == "{token.BorderRadius}");

        var header = Assert.Single(rules, r => r.Selector == ".wow-card-header");
        Assert.Contains(header.Declarations, d => d.Property == "padding" && d.RawValue == "9px");

        var item = Assert.Single(rules, r => r.Selector == ".wow-card > .wow-item");
        Assert.Contains(item.Declarations, d => d.Property == "margin" && d.RawValue == "12px");

        var hover = Assert.Single(rules, r => r.Selector == ".wow-card:hover");
        Assert.Contains(hover.Declarations, d => d.Property == "opacity" && d.RawValue == "0.9");

        var sibling = Assert.Single(rules, r => r.Selector == ".sibling");
        Assert.Contains(sibling.Declarations, d => d.Property == "padding" && d.RawValue == "10px");

        var cartesianDesc = Assert.Single(rules, r => r.Selector == ".a .c, .a .d, .b .c, .b .d");
        Assert.Contains(cartesianDesc.Declarations, d => d.Property == "width" && d.RawValue == "12px");

        var cartesianAmp = Assert.Single(rules, r => r.Selector == ".a-x, .a:hover, .b-x, .b:hover");
        Assert.Contains(cartesianAmp.Declarations, d => d.Property == "height" && d.RawValue == "30px");
    }

    [Fact]
    public void LessCompiler_MixinsWithDefaultArgsNamedArgsNestedRulesAndArithmetic()
    {
        const string less = """
            @base: 12px;

            .flex-center() {
              flex-direction: row;
              justify-content: center;
              align-items: center;
            }

            .box(@w, @h: @w) {
              width: @w;
              height: @h;
              &:hover {
                opacity: 0.85;
              }
            }

            .square {
              .flex-center();
              .box(48px);
              padding: @base (@base * 2);
              margin: 8px -4px;
              width: calc(100% - @base * 2);
            }

            .rect {
              .box(@h: 36px, @w: 120px);
            }
            """;

        var diags = new List<WowDiagnostic>();
        var rules = LessCompiler.Compile(less, diags);
        Assert.Empty(diags);

        // Parametric mixins MUST NOT be emitted as standalone CSS rules
        Assert.DoesNotContain(rules, r => r.Selector.Contains("flex-center", StringComparison.Ordinal));
        Assert.DoesNotContain(rules, r => r.Selector.Contains("box", StringComparison.Ordinal));

        var square = Assert.Single(rules, r => r.Selector == ".square");
        Assert.Contains(square.Declarations, d => d.Property == "flex-direction" && d.RawValue == "row");
        Assert.Contains(square.Declarations, d => d.Property == "height" && d.RawValue == "48px");
        Assert.Contains(square.Declarations, d => d.Property == "padding" && d.RawValue == "12px 24px");
        Assert.Contains(square.Declarations, d => d.Property == "margin" && d.RawValue == "8px -4px");
        Assert.Contains(square.Declarations, d => d.Property == "width" && d.RawValue == "calc(100% - 24px)");

        // Mixin nested rule expanded under caller selector
        var squareHover = Assert.Single(rules, r => r.Selector == ".square:hover");
        Assert.Contains(squareHover.Declarations, d => d.Property == "opacity" && d.RawValue == "0.85");

        var rect = Assert.Single(rules, r => r.Selector == ".rect");
        Assert.Contains(rect.Declarations, d => d.Property == "width" && d.RawValue == "120px");
        Assert.Contains(rect.Declarations, d => d.Property == "height" && d.RawValue == "36px");
    }

    [Fact]
    public void LessCompiler_ColorFunctions_ConstantFoldAndLowerDynamicTokensWithExactParity()
    {
        const string less = """
            @brand: #1677FF;
            @dyn: {token.ColorPrimary};
            @pad: {token.PaddingSM};

            .static-colors {
              color: lighten(@brand, 20%);
              background: darken(@brand, 25%);
              border-color: fade(@brand, 50%);
            }

            .mixed-colors {
              color: mix(#FF0000, #0000FF, 25%);
              background: mix(#FF0000, #0000FF);
            }

            .dynamic-colors {
              color: lighten(@dyn, 15%);
              background: darken(@dyn, 15%);
              border-color: fade(@dyn, 40%);
              padding: @pad * 2;
            }

            .dynamic-mix {
              background: mix(@dyn, #FFFFFF, 80%);
            }
            """;

        var diags = new List<WowDiagnostic>();
        var rules = LessCompiler.Compile(less, diags);
        Assert.Empty(diags);

        var baseColor = ColorRgba.FromHex("#1677FF");
        var expectedLight = FastColor.Lighten(baseColor, 0.2f).ToHex();
        var expectedDark = FastColor.Darken(baseColor, 0.25f).ToHex();
        var expectedFade = baseColor.WithAlpha(0.5f).ToHex();
        var expectedMix25 = FastColor.Mix(ColorRgba.FromHex("#0000FF"), ColorRgba.FromHex("#FF0000"), 0.25f).ToHex();
        var expectedMix50 = FastColor.Mix(ColorRgba.FromHex("#0000FF"), ColorRgba.FromHex("#FF0000"), 0.5f).ToHex();

        var staticRule = Assert.Single(rules, r => r.Selector == ".static-colors");
        Assert.Equal(expectedLight, staticRule.Declarations.Single(d => d.Property == "color").RawValue);
        Assert.Equal(expectedDark, staticRule.Declarations.Single(d => d.Property == "background").RawValue);
        Assert.Equal(expectedFade, staticRule.Declarations.Single(d => d.Property == "border-color").RawValue);

        var mixRule = Assert.Single(rules, r => r.Selector == ".mixed-colors");
        Assert.Equal(expectedMix25, mixRule.Declarations.Single(d => d.Property == "color").RawValue);
        Assert.Equal(expectedMix50, mixRule.Declarations.Single(d => d.Property == "background").RawValue);

        var dynRule = Assert.Single(rules, r => r.Selector == ".dynamic-colors");
        Assert.Equal("{FastColor.Lighten(token.ColorPrimary, 0.15f)}", dynRule.Declarations.Single(d => d.Property == "color").RawValue);
        Assert.Equal("{FastColor.Darken(token.ColorPrimary, 0.15f)}", dynRule.Declarations.Single(d => d.Property == "background").RawValue);
        Assert.Equal("{(token.ColorPrimary).WithAlpha(0.4f)}", dynRule.Declarations.Single(d => d.Property == "border-color").RawValue);
        Assert.Equal("{(token.PaddingSM * 2f)}", dynRule.Declarations.Single(d => d.Property == "padding").RawValue);

        var dynMix = Assert.Single(rules, r => r.Selector == ".dynamic-mix");
        Assert.Equal("{FastColor.Mix(new ColorRgba(255, 255, 255, 255), token.ColorPrimary, 0.8f)}", dynMix.Declarations.Single(d => d.Property == "background").RawValue);
    }

    [Fact]
    public void LessCompiler_EmitsPositionedDiagnostics_ForUndefinedVarUnknownMixinCycleAndMalformedExpr()
    {
        const string source = """
            @namespace Demo.LessDiag
            <template><div class="a" /></template>
            <style scoped lang="less">
            @cycA: @cycB;
            @cycB: @cycA;

            .mA() { .mB(); }
            .mB() { .mA(); }
            .sized(@w) { width: @w; }

            .a {
              color: @nope;
              border-color: @cycA;
              .unknown-mixin();
              .sized(10px, 20px);
              .mA();
              width: 20px / 0;
              height: 10px + 50%;
              background: lighten(not-a-color, 10%);
            }
            </style>
            """;

        var doc = WowUiParser.Parse("LessErrors.wowui", source);

        var undefVar = Assert.Single(doc.Diagnostics, d => d.Code == "WOW012" && d.Message.Contains("@nope", StringComparison.Ordinal));
        Assert.Equal(12, undefVar.Line);
        Assert.Equal("@nope", source.Substring(undefVar.StartOffset, undefVar.Length));

        Assert.Contains(doc.Diagnostics, d => d.Code == "WOW012" && d.Message.Contains("Circular", StringComparison.Ordinal));

        var unknownMixin = Assert.Single(doc.Diagnostics, d => d.Code == "WOW013" && d.Message.Contains(".unknown-mixin", StringComparison.Ordinal));
        Assert.Equal(14, unknownMixin.Line);
        Assert.Equal(".unknown-mixin()", source.Substring(unknownMixin.StartOffset, unknownMixin.Length));

        Assert.Contains(doc.Diagnostics, d => d.Code == "WOW013" && d.Message.Contains(".sized", StringComparison.Ordinal));
        Assert.Contains(doc.Diagnostics, d => d.Code == "WOW014" && d.Message.Contains("Circular", StringComparison.Ordinal));
        Assert.Contains(doc.Diagnostics, d => d.Code == "WOW015" && d.Message.Contains("Division by zero", StringComparison.Ordinal));
        Assert.Contains(doc.Diagnostics, d => d.Code == "WOW015" && d.Message.Contains("Incompatible units", StringComparison.Ordinal));
        Assert.Contains(doc.Diagnostics, d => d.Code == "WOW015" && d.Message.Contains("lighten()", StringComparison.Ordinal));
    }

    [Fact]
    public void Parser_RejectsUnsupportedStyleLangWithWow010()
    {
        const string source = "@namespace Demo\n<template><div /></template>\n<style scoped lang=\"scss\">\n.a { color: #111111; }\n</style>";
        var doc = WowUiParser.Parse("BadLang.wowui", source);

        var diag = Assert.Single(doc.Diagnostics, d => d.Code == "WOW010");
        Assert.Equal(WowDiagnosticSeverity.Error, diag.Severity);
        Assert.Equal("lang=\"scss\"", source.Substring(diag.StartOffset, diag.Length));
    }

    [Fact]
    public void CompiledComponent_LessCardDemo_AppliesCompiledLessAndDynamicTokenColorsEndToEnd()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var provider = new ConfigProvider();
        var theme = provider.Theme.Value;

        using var card = new LessCardDemo { Heading = "Live LESS" };
        card.Mount(arena, root);
        card.ApplyTheme(arena, in theme, provider.StyleCache);

        // .less-card: @inner-pad = 16px, gap = 12px, border-color = fade(ColorPrimary, 40%)
        Assert.Equal(EdgeInsets.All(16f), arena.GetLayoutSpec(card.RootNode).Padding);
        Assert.Equal(12f, arena.GetLayoutSpec(card.RootNode).Gap);
        Assert.Equal(theme.Alias.BorderRadiusLG, arena.GetVisualStyle(card.RootNode).BorderRadius);
        Assert.Equal(theme.Alias.ColorPrimary.WithAlpha(0.4f).Packed, arena.GetVisualStyle(card.RootNode).BorderColorRgba);

        // .less-card > .less-title
        var title = arena.GetTopology(card.RootNode).FirstChild;
        Assert.Equal(theme.Alias.FontSizeLG, arena.GetVisualStyle(title).FontSize);

        // .less-row -> .less-btn.less-btn-primary & .less-badge
        var row = arena.GetTopology(title).NextSibling;
        var btn = arena.GetTopology(row).FirstChild;
        var badge = arena.GetTopology(btn).NextSibling;

        // .pill-box(120px, 36px) -> width 120, height 36, border-radius 18, padding: 4px 16px
        Assert.Equal(120f, arena.GetLayoutSpec(btn).Width);
        Assert.Equal(36f, arena.GetLayoutSpec(btn).Height);
        Assert.Equal(18f, arena.GetVisualStyle(btn).BorderRadius);
        Assert.Equal(EdgeInsets.Symmetric(4f, 16f), arena.GetLayoutSpec(btn).Padding);
        Assert.Equal(theme.Alias.ColorPrimary.Packed, arena.GetVisualStyle(btn).BackgroundRgba);

        // Hover state -> FastColor.Lighten(token.ColorPrimary, 0.15f)
        arena.SetStateFlag(btn, ElementStateFlags.Hover, true);
        StyleResolver.ResolveNode(arena, btn);
        Assert.Equal(FastColor.Lighten(theme.Alias.ColorPrimary, 0.15f).Packed, arena.GetVisualStyle(btn).BackgroundRgba);

        // .less-badge: .pill-box(72px) default @h = 32px -> height 32, radius 16; compile-time folded mix(#1677FF, #FFFFFF, 25%)
        Assert.Equal(72f, arena.GetLayoutSpec(badge).Width);
        Assert.Equal(32f, arena.GetLayoutSpec(badge).Height);
        Assert.Equal(16f, arena.GetVisualStyle(badge).BorderRadius);
        var expectedBadgeBg = FastColor.Mix(ColorRgba.FromHex("#FFFFFF"), ColorRgba.FromHex("#1677FF"), 0.25f);
        Assert.Equal(expectedBadgeBg.Packed, arena.GetVisualStyle(badge).BackgroundRgba);

        // Toggle active -> border-color uses FastColor.Darken(token.ColorPrimary, 0.15f)
        card.Toggle();
        ReactiveScheduler.Current.FlushFrame();
        StyleResolver.ResolveTree(arena, card.RootNode);
        Assert.Equal(FastColor.Darken(theme.Alias.ColorPrimary, 0.15f).Packed, arena.GetVisualStyle(card.RootNode).BorderColorRgba);
    }

    [Fact]
    public void LanguageServer_AndTextMateGrammar_SupportLessImportsComponentsAndSlots()
    {
        var lsp = new WowUiLanguageService();
        const string docText = """
            @namespace Demo.Lsp
            @import FancyBtn = Demo.AppButton
            <template>
              <FancyBtn />
            </template>
            <style scoped lang="less">
            .a { color: lighten(#1677ff, 10%); }
            </style>
            """;

        var diags = lsp.UpdateDocument("file:///LspLess.wowui", docText);
        Assert.Empty(diags);

        // Inside <style lang="less"> -> includes LESS functions + tokens
        var lessCompletions = lsp.GetCompletions("file:///LspLess.wowui", new LspPosition(6, 12));
        Assert.Contains(lessCompletions, c => c.Label == "lighten");
        Assert.Contains(lessCompletions, c => c.Label == "fade");
        Assert.Contains(lessCompletions, c => c.Label == "token.ColorPrimary");

        // Top-level directive completions include @import; template '@' completions include @switch
        var dirCompletions = lsp.GetCompletions("file:///LspLess.wowui", new LspPosition(0, 1));
        Assert.Contains(dirCompletions, c => c.Label == "@import");
        lsp.UpdateDocument("file:///LspLessTmplDir.wowui", "<template>\n  @\n</template>");
        var tmplDirCompletions = lsp.GetCompletions("file:///LspLessTmplDir.wowui", new LspPosition(1, 3));
        Assert.Contains(tmplDirCompletions, c => c.Label == "@switch");

        // Template tag position (`<F|ancyBtn />`) offers tags/components without attributes;
        // attribute position (`<FancyBtn |/>`) offers ref/command attributes.
        var tmplCompletions = lsp.GetCompletions("file:///LspLess.wowui", new LspPosition(3, 4));
        Assert.Contains(tmplCompletions, c => c.Label == "FancyBtn");
        Assert.Contains(tmplCompletions, c => c.Label == "slot");
        var attrCompletions = lsp.GetCompletions("file:///LspLess.wowui", new LspPosition(3, 12));
        Assert.Contains(attrCompletions, c => c.Label == "ref");
        Assert.Contains(attrCompletions, c => c.Label == "command");

        // Hover over lighten() returns LESS documentation
        var hover = lsp.GetHover("file:///LspLess.wowui", new LspPosition(6, 14));
        Assert.NotNull(hover);
        Assert.Contains("LESS", hover!.Contents, StringComparison.Ordinal);

        // Verify canonical grammar and VS Code synced copy are valid JSON and identical
        var repoRoot = FindRepoRoot();
        var canonicalGrammar = File.ReadAllText(Path.Combine(repoRoot, "tooling", "grammars", "wowui.tmLanguage.json"));
        var vscodeGrammar = File.ReadAllText(Path.Combine(repoRoot, "tooling", "vscode-wowui", "syntaxes", "wowui.tmLanguage.json"));
        Assert.Equal(canonicalGrammar, vscodeGrammar);
        using var jsonDoc = JsonDocument.Parse(canonicalGrammar);
        Assert.True(jsonDoc.RootElement.GetProperty("repository").TryGetProperty("style-less-block", out _));
        Assert.True(jsonDoc.RootElement.GetProperty("repository").TryGetProperty("template-component-tags", out _));
        Assert.True(jsonDoc.RootElement.GetProperty("repository").TryGetProperty("template-slot-tags", out _));
    }

    [Theory]
    [InlineData("<template><div>@switch (x) { @oops }</div></template>")]
    [InlineData("<template><div>@switch (x) { @if (a) { <span /> } @case 1: <text>ok</text> }</div></template>")]
    [InlineData("<template><div>@switch (x) { @ }</div></template>")]
    public void Parser_MalformedSwitchBody_RecoversWithoutHanging(string source)
    {
        var doc = WowUiParser.Parse("MalformedSwitch.wowui", source);

        Assert.Contains(doc.Diagnostics, d => d.Code == "WOW016" && d.Severity == WowDiagnosticSeverity.Error);
        Assert.NotNull(doc.TemplateRoot);
        Assert.Equal("div", doc.TemplateRoot!.Tag);
    }

    [Fact]
    public void Parser_SwitchCase_HandlesNullCoalescingNullConditionalAndTernaryOperators()
    {
        const string source = """
            @namespace Demo.SwitchOps
            <template>
              <div>
                @switch (Val) {
                  @case Fallback ?? "a":
                    <text>coalesce</text>
                  @case Item?.Tag:
                    <text>member</text>
                  @case Arr?[0]:
                    <text>index</text>
                  @case Flag ? "x" : "y":
                    <text>ternary</text>
                  @default:
                    <text>other</text>
                }
              </div>
            </template>
            """;

        var doc = WowUiParser.Parse("SwitchOps.wowui", source);
        Assert.Empty(doc.Diagnostics);

        var sw = Assert.IsType<WowSwitchNode>(Assert.Single(doc.TemplateRoot!.ChildNodes));
        Assert.Equal(5, sw.Cases.Count);
        Assert.Equal("Fallback ?? \"a\"", sw.Cases[0].CaseExpression);
        Assert.Equal("Item?.Tag", sw.Cases[1].CaseExpression);
        Assert.Equal("Arr?[0]", sw.Cases[2].CaseExpression);
        Assert.Equal("Flag ? \"x\" : \"y\"", sw.Cases[3].CaseExpression);
        Assert.True(sw.Cases[4].IsDefault);
    }

    [Fact]
    public void LessCompiler_MixinCallerScopeFallback_WorksInBodyAndNestedRules()
    {
        const string less = """
            .apply() {
              padding: @pad;
              &:hover {
                margin: @pad * 2;
              }
            }

            .card {
              @pad: 12px;
              .apply();
            }
            """;

        var diags = new List<WowDiagnostic>();
        var rules = LessCompiler.Compile(less, diags);
        Assert.Empty(diags);

        var card = Assert.Single(rules, r => r.Selector == ".card");
        Assert.Contains(card.Declarations, d => d.Property == "padding" && d.RawValue == "12px");

        var hover = Assert.Single(rules, r => r.Selector == ".card:hover");
        Assert.Contains(hover.Declarations, d => d.Property == "margin" && d.RawValue == "24px");
    }

    [Fact]
    public void LessCompiler_MultiAmpersandCartesianAndQuotedAmpersandPreservation()
    {
        const string less = """
            .a, .b {
              & + & {
                color: #FFFFFF;
              }
            }

            .card {
              &[data-x="a&b"] {
                color: #1677FF;
              }
              [data-y="c&d"] {
                color: #52C41A;
              }
            }
            """;

        var diags = new List<WowDiagnostic>();
        var rules = LessCompiler.Compile(less, diags);
        Assert.Empty(diags);

        Assert.Single(rules, r => r.Selector == ".a + .a, .a + .b, .b + .a, .b + .b");
        Assert.Single(rules, r => r.Selector == ".card[data-x=\"a&b\"]");
        Assert.Single(rules, r => r.Selector == ".card [data-y=\"c&d\"]");
    }

    [Fact]
    public void LessCompiler_DynamicArithmetic_PreservesPrecedenceAndRejectsIncompatibleRelativeUnits()
    {
        const string less = """
            .ok {
              padding: {token.PaddingSM + 2} * 3;
              margin: 3 * {token.MarginSM - 1};
              gap: {token.PaddingSM} + 4px;
            }
            .bad {
              width: {token.PaddingSM} + 50%;
              font-size: {token.FontSize} + 2em;
            }
            """;

        var diags = new List<WowDiagnostic>();
        var rules = LessCompiler.Compile(less, diags);

        var ok = Assert.Single(rules, r => r.Selector == ".ok");
        Assert.Equal("{((token.PaddingSM + 2) * 3f)}", ok.Declarations.Single(d => d.Property == "padding").RawValue);
        Assert.Equal("{(3f * (token.MarginSM - 1))}", ok.Declarations.Single(d => d.Property == "margin").RawValue);
        Assert.Equal("{(token.PaddingSM + 4f)}", ok.Declarations.Single(d => d.Property == "gap").RawValue);

        Assert.Contains(diags, d => d.Code == "WOW015" && d.Message.Contains("'%'", StringComparison.Ordinal));
        Assert.Contains(diags, d => d.Code == "WOW015" && d.Message.Contains("'em'", StringComparison.Ordinal));
    }

    [Fact]
    public void LexerAndLess_HandleCompactTokenDeclarationsUrlProtocolAndVerbatimInterpolatedStrings()
    {
        const string source = """"
            @namespace Demo.Edge
            <script>
            public string Raw1 => $@"text with </script> and ""quoted""";
            public string Raw2 => @$"also </script> safe";
            </script>
            <template>
              <div class="box" data-tip={$@"brace }} inside verbatim"}>
                <text>{@$"hello }} world"}</text>
              </div>
            </template>
            <style scoped lang="less">
            .box {
              padding:8px {token.PaddingSM};
              margin:-4px {token.MarginSM};
              background-image: url(https://example.com/bg.png);
            }
            button:hover {
              color: #1677FF;
            }
            </style>
            """";

        var doc = WowUiParser.Parse("EdgeStrings.wowui", source);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == WowDiagnosticSeverity.Error);
        // background-image is not an implemented WowUI CSS property -> emits WOW011 warning (never silently ignored)
        var unsupportedWarn = Assert.Single(doc.Diagnostics);
        Assert.Equal("WOW011", unsupportedWarn.Code);
        Assert.Equal(WowDiagnosticSeverity.Warning, unsupportedWarn.Severity);
        Assert.Contains("background-image", unsupportedWarn.Message, StringComparison.Ordinal);

        Assert.Contains("Raw2", doc.ScriptCode);
        Assert.Equal("{@$\"hello }} world\"}", doc.TemplateRoot!.Children[0].TextContent);

        var box = Assert.Single(doc.CssRules, r => r.Selector == ".box");
        Assert.Contains(box.Declarations, d => d.Property == "padding" && d.RawValue == "8px {token.PaddingSM}");
        Assert.Contains(box.Declarations, d => d.Property == "margin" && d.RawValue == "-4px {token.MarginSM}");
        Assert.Contains(box.Declarations, d => d.Property == "background-image" && d.RawValue == "url(https://example.com/bg.png)");
        Assert.Single(doc.CssRules, r => r.Selector == "button:hover");
    }

    private static string FindRepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "WowUI.slnx"))) return dir;
            dir = Path.GetDirectoryName(dir);
        }
        throw new InvalidOperationException("Could not locate WowUI.slnx repository root.");
    }
}

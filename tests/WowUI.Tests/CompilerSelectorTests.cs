using WowUI.Compiler.Core;
using Xunit;

namespace WowUI.Tests;

public sealed class CompilerSelectorTests
{
    [Fact]
    public void CssSelectorParser_ParsesDescendantChildCompoundMultiPseudoAndDataAttributes()
    {
        var ok = CssSelectorParser.TryParseSelectorList(
            ".card:hover > .header .btn.primary.large[data-size=\"lg\"][data-open]:focus:focus-visible, button.alt:checked:disabled",
            out var list,
            out var err);

        Assert.True(ok, err);
        Assert.Equal(2, list.Count);

        var first = list[0];
        Assert.Equal(3, first.Segments.Count);

        // Segment 0: .card:hover
        Assert.Equal(ParsedSelectorCombinator.None, first.Segments[0].CombinatorFromLeft);
        Assert.Equal(["card"], first.Segments[0].Classes);
        Assert.Equal(["hover"], first.Segments[0].PseudoClasses);

        // Segment 1: > .header
        Assert.Equal(ParsedSelectorCombinator.Child, first.Segments[1].CombinatorFromLeft);
        Assert.Equal(["header"], first.Segments[1].Classes);

        // Segment 2: ' ' .btn.primary.large[data-size="lg"][data-open]:focus:focus-visible
        var subj = first.Segments[2];
        Assert.Equal(ParsedSelectorCombinator.Descendant, subj.CombinatorFromLeft);
        Assert.Equal(["btn", "primary", "large"], subj.Classes);
        Assert.Equal(["focus", "focus-visible"], subj.PseudoClasses);
        Assert.Equal(2, subj.Attributes.Count);
        Assert.Equal("data-size", subj.Attributes[0].Name);
        Assert.Equal(ParsedAttributeMatchKind.Equals, subj.Attributes[0].MatchKind);
        Assert.Equal("lg", subj.Attributes[0].Value);
        Assert.Equal("data-open", subj.Attributes[1].Name);
        Assert.Equal(ParsedAttributeMatchKind.Exists, subj.Attributes[1].MatchKind);

        // Second selector: button.alt:checked:disabled
        var second = list[1];
        Assert.Single(second.Segments);
        Assert.Equal("button", second.Segments[0].TagName);
        Assert.Equal(["alt"], second.Segments[0].Classes);
        Assert.Equal(["checked", "disabled"], second.Segments[0].PseudoClasses);
    }

    [Fact]
    public void WowUiParser_PreservesDescendantChildTagPseudoAndQuotedAttributeSelectors()
    {
        const string source = """
            @namespace Test.Selectors
            <template><div class="card"><button class="btn">Ok</button></div></template>
            <style scoped>
            .card {
              color: {token.ColorText};
              > .btn {
                padding: 8px;
              }
              .nested {
                color: #1677FF;
              }
              &:hover, &:focus-visible {
                border-color: {token.ColorPrimary};
              }
            }
            button:hover:active {
              opacity: 0.9;
            }
            [data-sep=";"] {
              color: #52C41A;
            }
            </style>
            """;

        var doc = WowUiParser.Parse("SelectorTest.wowui", source);

        Assert.Empty(doc.Diagnostics);
        Assert.Contains(doc.CssRules, r => r.Selector == ".card > .btn" && r.Declarations.Count == 1);
        Assert.Contains(doc.CssRules, r => r.Selector == ".card .nested" && r.Declarations.Count == 1);
        Assert.Contains(doc.CssRules, r => r.Selector == ".card:hover, .card:focus-visible" && r.Declarations.Count == 1);
        Assert.Contains(doc.CssRules, r => r.Selector == "button:hover:active" && r.Declarations.Count == 1);
        Assert.Contains(doc.CssRules, r => r.Selector == "[data-sep=\";\"]" && r.Declarations.Count == 1);
    }

    [Theory]
    [InlineData(".card >")]
    [InlineData("> .card")]
    [InlineData(".card[data-open")]
    [InlineData(".card..bad")]
    public void WowUiParser_ReportsWow009_ForInvalidCssSelectorSyntax(string badSelector)
    {
        var source = $"@namespace Test\n<template><div /></template>\n<style scoped>\n{badSelector} {{ color: #111111; }}\n</style>";
        var doc = WowUiParser.Parse("BadSelector.wowui", source);

        Assert.Contains(doc.Diagnostics, d => d.Code == "WOW009" && d.Severity == WowDiagnosticSeverity.Error);
    }

    [Fact]
    public void WowUiParser_ReportsWow009Warning_ForUnsupportedPseudoOrNonDataAttribute()
    {
        const string source = """
            @namespace Test
            <template><div /></template>
            <style scoped>
            .card:first-child { color: #111111; }
            .card[role="button"] { color: #222222; }
            </style>
            """;

        var doc = WowUiParser.Parse("WarnSelector.wowui", source);

        Assert.Equal(2, doc.Diagnostics.Count);
        Assert.All(doc.Diagnostics, d =>
        {
            Assert.Equal("WOW009", d.Code);
            Assert.Equal(WowDiagnosticSeverity.Warning, d.Severity);
        });
    }
}

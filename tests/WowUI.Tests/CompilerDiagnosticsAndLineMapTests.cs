using WowUI.Compiler.Core;
using WowUI.LanguageServer;
using Xunit;

namespace WowUI.Tests;

public sealed class CompilerDiagnosticsAndLineMapTests
{
    private static readonly string[] DiagnosticFixtureLines =
    [
        "@namespace Demo.Diag",
        "  @param BrokenOnly",
        "<template>",
        "  <div class=\"root\">",
        "    <text>Hi</wrong></text>",
        "  </div>",
        "  <span class=\"extra\" />",
        "</template>",
        "<style scoped token=\"123Bad\">",
        "  .card > {",
        "    not-a-declaration",
        "  }",
        "</style>"
    ];

    private static readonly string[] LineMapFixtureLines =
    [
        "@namespace Demo.LineMap",
        "@param string Title = \"Initial\"",
        "<script>",
        "public bool IsHot { get; set; }",
        "public void OnTap() {}",
        "</script>",
        "<template>",
        "  <div class=\"card\" class:hot={IsHot} data-mode={Title} onClick={OnTap}>",
        "    <text class=\"lbl\">{Title.ToUpperInvariant()}</text>",
        "  </div>",
        "</template>",
        "<style scoped token=\"AliasToken\">",
        ".card {",
        "  color: {token.ColorPrimary};",
        "}",
        "</style>"
    ];

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Diagnostics_CarryExactTextSpanOffsetsAndColumns_AcrossLfAndCrLf(string nl)
    {
        var source = string.Join(nl, DiagnosticFixtureLines);

        var doc = WowUiParser.Parse("DiagTest.wowui", source);
        Assert.Equal(source.Length, doc.SourceLength);

        // WOW003: indented '@param BrokenOnly' on line 2, col 3
        var d003 = Assert.Single(doc.Diagnostics, d => d.Code == "WOW003");
        Assert.Equal(2, d003.Line);
        Assert.Equal(3, d003.Column);
        Assert.Equal("@param BrokenOnly", source.Substring(d003.StartOffset, d003.Length));

        // WOW005: mismatched '</wrong>' on line 5, col 13
        var d005 = Assert.Single(doc.Diagnostics, d => d.Code == "WOW005");
        Assert.Equal(5, d005.Line);
        Assert.Equal(13, d005.Column);
        Assert.Equal("</wrong>", source.Substring(d005.StartOffset, d005.Length));

        // WOW006: second root '<span class="extra" />' on line 7, col 3
        var d006 = Assert.Single(doc.Diagnostics, d => d.Code == "WOW006");
        Assert.Equal(7, d006.Line);
        Assert.Equal(3, d006.Column);
        Assert.Equal("<span class=\"extra\" />", source.Substring(d006.StartOffset, d006.Length));

        // WOW010: 'token="123Bad"' inside <style> header on line 9, col 15
        var d010 = Assert.Single(doc.Diagnostics, d => d.Code == "WOW010");
        Assert.Equal(9, d010.Line);
        Assert.Equal(15, d010.Column);
        Assert.Equal("token=\"123Bad\"", source.Substring(d010.StartOffset, d010.Length));

        // WOW008: 'not-a-declaration' on line 11, col 5
        var d008 = Assert.Single(doc.Diagnostics, d => d.Code == "WOW008");
        Assert.Equal(11, d008.Line);
        Assert.Equal(5, d008.Column);
        Assert.Equal("not-a-declaration", source.Substring(d008.StartOffset, d008.Length));
    }

    [Fact]
    public void Diagnostics_ExactSpanForUnclosedTag_UnclosedElement_AndInvalidSelector()
    {
        const string unclosedElementSource = """
            @namespace Demo
            <template>
              <div class="outer">
                <text class="unclosed">Hello
              </div>
            </template>
            <style scoped>
              .card > {
                color: #111111;
              }
            </style>
            """;

        var doc = WowUiParser.Parse("UnclosedElem.wowui", unclosedElementSource);

        var d007 = Assert.Single(doc.Diagnostics, d => d.Code == "WOW007");
        Assert.Equal(4, d007.Line);
        Assert.Equal(5, d007.Column);
        Assert.Equal("<text class=\"unclosed\">", unclosedElementSource.Substring(d007.StartOffset, d007.Length));

        var d009 = Assert.Single(doc.Diagnostics, d => d.Code == "WOW009");
        Assert.Equal(8, d009.Line);
        Assert.Equal(3, d009.Column);
        Assert.Equal(".card >", unclosedElementSource.Substring(d009.StartOffset, d009.Length));

        const string unclosedTagSource = "@namespace Demo\n<template>\n    <div class=\"broken\"\n</template>";
        var unclosedDoc = WowUiParser.Parse("Unclosed.wowui", unclosedTagSource);
        var d004 = Assert.Single(unclosedDoc.Diagnostics, d => d.Code == "WOW004");
        Assert.Equal(3, d004.Line);
        Assert.Equal(5, d004.Column);
        Assert.Equal("<div class=\"broken\"", unclosedTagSource.Substring(d004.StartOffset, d004.Length));
    }

    [Fact]
    public void LanguageServer_ReportsExactZeroBasedLspRangesForIndentedDiagnostics()
    {
        var lsp = new WowUiLanguageService();
        const string source = "@namespace Demo\n<template>\n  <div>\n      <span>Oops</bad>\n  </div>\n</template>";

        var diags = lsp.UpdateDocument("file:///LspSpan.wowui", source);
        var badClose = Assert.Single(diags, d => d.Code == "WOW005" && d.Message.Contains("</bad>", StringComparison.Ordinal));
        var unclosedSpan = Assert.Single(diags, d => d.Code == "WOW007");

        // Line 4 (0-based = 3), "      <span>Oops</bad>" -> "</bad>" starts at col 16, ends at col 22; "<span>" col 6..12
        Assert.Equal(3, badClose.Range.Start.Line);
        Assert.Equal(16, badClose.Range.Start.Character);
        Assert.Equal(3, badClose.Range.End.Line);
        Assert.Equal(22, badClose.Range.End.Character);

        Assert.Equal(3, unclosedSpan.Range.Start.Line);
        Assert.Equal(6, unclosedSpan.Range.Start.Character);
        Assert.Equal(3, unclosedSpan.Range.End.Line);
        Assert.Equal(12, unclosedSpan.Range.End.Character);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void CodeEmitter_EmitsEnhancedLineDirectives_ForAllTemplateParamAndStyleExpressions(string nl)
    {
        var source = string.Join(nl, LineMapFixtureLines);

        var doc = WowUiParser.Parse(@"C:\Demo\LineMapCard.wowui", source);
        Assert.Empty(doc.Diagnostics);

        var code = WowUiCodeEmitter.EmitComponentCode(doc);

        // Verify exact 1-based (line, col) enhanced #line directives for every embedded C# expression:
        // Line 2: "@param string Title = \"Initial\"" -> "\"Initial\"" at col 23..32
        Assert.Contains("#line (2, 23) - (2, 32) 8 \"C:\\\\Demo\\\\LineMapCard.wowui\"", code);

        // Line 8: "  <div class=\"card\" class:hot={IsHot} data-mode={Title} onClick={OnTap}>"
        //   IsHot at col 32..37
        //   Title at col 50..55
        //   OnTap at col 66..71
        Assert.Contains("#line (8, 32) - (8, 37) 12 \"C:\\\\Demo\\\\LineMapCard.wowui\"", code);
        Assert.Contains("#line (8, 50) - (8, 55) 12 \"C:\\\\Demo\\\\LineMapCard.wowui\"", code);
        Assert.Contains("#line (8, 66) - (8, 71) 12 \"C:\\\\Demo\\\\LineMapCard.wowui\"", code);

        // Line 9: "    <text class=\"lbl\">{Title.ToUpperInvariant()}</text>"
        //   Title.ToUpperInvariant() at col 24..48
        Assert.Contains("#line (9, 24) - (9, 48) 12 \"C:\\\\Demo\\\\LineMapCard.wowui\"", code);

        // Line 14: "  color: {token.ColorPrimary};"
        //   token.ColorPrimary at col 11..29
        Assert.Contains("#line (14, 11) - (14, 29) 12 \"C:\\\\Demo\\\\LineMapCard.wowui\"", code);

        // Every #line mapping is paired with #line default
        Assert.Contains("#line default", code);

        // Verify extracted AST spans match exact substrings in original source
        var root = doc.TemplateRoot!;
        Assert.Equal("IsHot", source.Substring(root.AttributeValueSpans["class:hot"].StartOffset, root.AttributeValueSpans["class:hot"].Length));
        Assert.Equal("Title", source.Substring(root.AttributeValueSpans["data-mode"].StartOffset, root.AttributeValueSpans["data-mode"].Length));
        Assert.Equal("OnTap", source.Substring(root.AttributeValueSpans["onClick"].StartOffset, root.AttributeValueSpans["onClick"].Length));
        var textNode = root.Children[0];
        Assert.Equal("Title.ToUpperInvariant()", source.Substring(textNode.TextExpressionSpan.StartOffset, textNode.TextExpressionSpan.Length));
    }
}

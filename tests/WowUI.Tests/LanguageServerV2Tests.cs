using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WowUI.Compiler.Core;
using WowUI.LanguageServer;
using Xunit;

namespace WowUI.Tests;

public sealed class LanguageServerV2Tests
{
    private static string FindRepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "WowUI.slnx")))
            {
                return dir;
            }
            dir = Path.GetDirectoryName(dir);
        }
        throw new InvalidOperationException("Could not locate WowUI.slnx from test base directory.");
    }

    // =========================================================================
    // 1. DesignTokenCatalog completeness parity (zero runtime reflection!)
    // =========================================================================

    [Fact]
    public void DesignTokenCatalog_MatchesAllSeedMapAliasAnd22ComponentTokens_ExactParity()
    {
        Assert.Equal(22, DesignTokenCatalog.ComponentTokenTypes.Count);
        Assert.Equal(25, DesignTokenCatalog.AllTokenTypes.Count);

        var repoRoot = FindRepoRoot();
        var tokenSourceFiles = new[]
        {
            Path.Combine(repoRoot, "src", "WowUI.Style", "DesignTokens.cs"),
            Path.Combine(repoRoot, "src", "WowUI.AntDesign", "AntDesignTokens.cs"),
            Path.Combine(repoRoot, "src", "WowUI.AntDesign", "Tokens", "BasicComponentTokens.cs"),
            Path.Combine(repoRoot, "src", "WowUI.AntDesign", "Tokens", "FormComponentTokens.cs"),
            Path.Combine(repoRoot, "src", "WowUI.AntDesign", "Components", "DataDisplay", "DataDisplayTokens.cs"),
            Path.Combine(repoRoot, "src", "WowUI.AntDesign", "Components", "Feedback", "FeedbackTokens.cs")
        };

        var sourceMembersByType = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var path in tokenSourceFiles)
        {
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path));
            var root = tree.GetCompilationUnitRoot();
            foreach (var rec in root.DescendantNodes().OfType<RecordDeclarationSyntax>())
            {
                var typeName = rec.Identifier.Text;
                if (!typeName.EndsWith("Token", StringComparison.Ordinal))
                {
                    continue;
                }

                var props = new Dictionary<string, string>(StringComparer.Ordinal);
                if (rec.ParameterList is not null)
                {
                    foreach (var param in rec.ParameterList.Parameters)
                    {
                        if (param.Type is not null)
                        {
                            props[param.Identifier.Text] = param.Type.ToString();
                        }
                    }
                }
                foreach (var prop in rec.Members.OfType<PropertyDeclarationSyntax>())
                {
                    var isPublic = prop.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword));
                    var isStatic = prop.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword));
                    if (isPublic && !isStatic)
                    {
                        props[prop.Identifier.Text] = prop.Type.ToString();
                    }
                }
                sourceMembersByType[typeName] = props;
            }
        }

        // Verify all 25 cataloged token structs match source declarations 1:1 (0 missing, 0 extra, exact C# types)
        foreach (var meta in DesignTokenCatalog.AllTokenTypes)
        {
            Assert.True(sourceMembersByType.TryGetValue(meta.TypeName, out var expectedProps),
                $"Catalog type '{meta.TypeName}' was not found in token source files.");

            var catalogProps = meta.Members.ToDictionary(m => m.Name, m => m.TypeName, StringComparer.Ordinal);
            foreach (var kv in expectedProps)
            {
                Assert.True(catalogProps.TryGetValue(kv.Key, out var actualType),
                    $"Missing token member '{meta.TypeName}.{kv.Key}' in DesignTokenCatalog.");
                Assert.Equal(kv.Value, actualType);
            }
            foreach (var kv in catalogProps)
            {
                Assert.True(expectedProps.ContainsKey(kv.Key),
                    $"Stale/extra token member '{meta.TypeName}.{kv.Key}' in DesignTokenCatalog.");
            }
        }

        // Verify nested path resolution across all 4 tiers
        Assert.True(DesignTokenCatalog.TryResolveMemberPath("ButtonToken", "PrimaryColor", out var btnPrimary, out var btnOwner));
        Assert.Equal("ColorRgba", btnPrimary!.TypeName);
        Assert.Equal("ButtonToken", btnOwner!.TypeName);

        Assert.True(DesignTokenCatalog.TryResolveMemberPath("WowUI.AntDesign.ButtonToken", "Alias.ColorPrimary", out var aliasPrimary, out var aliasOwner));
        Assert.Equal("ColorRgba", aliasPrimary!.TypeName);
        Assert.Equal("AliasToken", aliasOwner!.TypeName);

        Assert.True(DesignTokenCatalog.TryResolveMemberPath("AliasToken", "Map.Seed.FontSize", out var seedFontSize, out var seedOwner));
        Assert.Equal("float", seedFontSize!.TypeName);
        Assert.Equal("SeedToken", seedOwner!.TypeName);

        Assert.True(DesignTokenCatalog.TryResolveMemberPath("TableToken", "RowZebraBg", out var zebraBg, out var tableOwner));
        Assert.Equal("ColorRgba", zebraBg!.TypeName);
        Assert.Equal("TableToken", tableOwner!.TypeName);
    }

    // =========================================================================
    // 2. IncrementalTextBuffer ranged edits across LF and CRLF
    // =========================================================================

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void IncrementalTextBuffer_AppliesRangedEditsAndCrossLineChanges_Accurately(string nl)
    {
        var initial = string.Join(nl, [
            "@namespace Demo.Inc",
            "<template>",
            "  <div class=\"card\">Hello</div>",
            "</template>",
            "<style scoped>",
            ".card { color: #1677FF; }",
            "</style>"
        ]);

        var lsp = new WowUiLanguageService();
        const string uri = "file:///Incremental.wowui";
        Assert.Empty(lsp.OpenDocument(uri, initial, version: 1));

        // Edit 1: Introduce unsupported property via ranged insert on line 5
        var badDiags = lsp.ApplyIncrementalChanges(uri,
        [
            new LspTextDocumentContentChangeEvent(
                new LspRange(new LspPosition(5, 8), new LspPosition(5, 23)),
                "cursor: pointer")
        ], version: 2);

        var wow011 = Assert.Single(badDiags, d => d.Code == "WOW011" && d.Severity == 2);
        Assert.Equal(5, wow011.Range.Start.Line);
        Assert.Equal(8, wow011.Range.Start.Character);
        Assert.Equal(14, wow011.Range.End.Character);

        // Edit 2: Multiple sequential changes in one didChange (fix property + add second line inside style)
        var fixedDiags = lsp.ApplyIncrementalChanges(uri,
        [
            new LspTextDocumentContentChangeEvent(
                new LspRange(new LspPosition(5, 8), new LspPosition(5, 23)),
                "color: {token.ColorPrimary}"),
            new LspTextDocumentContentChangeEvent(
                new LspRange(new LspPosition(5, 999), new LspPosition(5, 999)), // clamped to EOL without splitting CRLF
                nl + ".card:hover { background: {token.ColorBgElevated}; }")
        ], version: 3);

        Assert.Empty(fixedDiags);
        var updatedText = lsp.GetDocumentText(uri);
        Assert.NotNull(updatedText);
        Assert.Contains("color: {token.ColorPrimary}", updatedText, StringComparison.Ordinal);
        Assert.Contains(".card:hover { background: {token.ColorBgElevated}; }", updatedText, StringComparison.Ordinal);

        // Edit 3: Cross-line deletion removing the added hover rule line including its LF/CRLF line break
        var line5Text = ".card { color: {token.ColorPrimary}; }";
        var line6Text = ".card:hover { background: {token.ColorBgElevated}; }";
        var afterDeleteDiags = lsp.ApplyIncrementalChanges(uri,
        [
            new LspTextDocumentContentChangeEvent(
                new LspRange(new LspPosition(5, line5Text.Length), new LspPosition(6, line6Text.Length)),
                string.Empty)
        ], version: 4);

        Assert.Empty(afterDeleteDiags);
        var finalText = lsp.GetDocumentText(uri);
        Assert.DoesNotContain(".card:hover", finalText!, StringComparison.Ordinal);
        Assert.EndsWith("</style>", finalText!, StringComparison.Ordinal);

        // Verify IncrementalTextBuffer round-trip on every line boundary (LF & CRLF)
        var rawBuf = new IncrementalTextBuffer(finalText!, version: 4);
        Assert.Equal(7, rawBuf.LineCount);
        for (var line = 0; line < rawBuf.LineCount; line++)
        {
            var startOff = rawBuf.GetOffset(new LspPosition(line, 0));
            Assert.Equal(new LspPosition(line, 0), rawBuf.GetPosition(startOff));
            var len = rawBuf.GetLineLength(line);
            var endOff = rawBuf.GetOffset(new LspPosition(line, len));
            Assert.Equal(new LspPosition(line, len), rawBuf.GetPosition(endOff));
            Assert.Equal(endOff, rawBuf.GetOffset(new LspPosition(line, len + 50)));
        }
    }

    // =========================================================================
    // 3. Metadata-driven CSS, Enum Value & Scoped Design Token Completions
    // =========================================================================

    [Fact]
    public void LanguageServer_Completions_AreMetadataDrivenAndScopedToStyleTokenType()
    {
        var lsp = new WowUiLanguageService();

        // File A: <style scoped lang="less" token="ButtonToken">
        const string btnSrc = """
            @namespace Demo.Tokens
            <template><button class="b">Go</button></template>
            <style scoped lang="less" token="ButtonToken">
            .b {
              display: ;
              position: ;
              justify-content: ;
              color: {token.};
              background: {token.Alias.};
              
            }
            </style>
            """;
        const string btnUri = "file:///BtnToken.wowui";
        lsp.OpenDocument(btnUri, btnSrc, version: 1);

        // Style header token="..." offers all 25 token types
        var tokenHeaderItems = lsp.GetCompletions(btnUri, new LspPosition(2, 35));
        Assert.Equal(DesignTokenCatalog.AllTokenTypes.Count, tokenHeaderItems.Count);
        Assert.Contains(tokenHeaderItems, c => c.Label == "ButtonToken");
        Assert.Contains(tokenHeaderItems, c => c.Label == "TableToken");
        Assert.Contains(tokenHeaderItems, c => c.Label == "AliasToken");
        Assert.Contains(tokenHeaderItems, c => c.Label == "SpinToken");

        // Enum value completions for display:, position:, justify-content:
        var displayItems = lsp.GetCompletions(btnUri, new LspPosition(4, 11));
        Assert.Contains(displayItems, c => c.Label == "flex");
        Assert.Contains(displayItems, c => c.Label == "grid");

        var posItems = lsp.GetCompletions(btnUri, new LspPosition(5, 12));
        Assert.Contains(posItems, c => c.Label == "static");
        Assert.Contains(posItems, c => c.Label == "relative");
        Assert.Contains(posItems, c => c.Label == "absolute");
        Assert.Contains(posItems, c => c.Label == "fixed");

        var justifyItems = lsp.GetCompletions(btnUri, new LspPosition(6, 19));
        Assert.Contains(justifyItems, c => c.Label == "space-between");
        Assert.Contains(justifyItems, c => c.Label == "space-evenly");

        // Scoped ButtonToken direct members at "{token.|}"
        var btnTokenItems = lsp.GetCompletions(btnUri, new LspPosition(7, 16));
        Assert.Contains(btnTokenItems, c => c.Label == "token.PrimaryColor" && c.InsertText == "PrimaryColor");
        Assert.Contains(btnTokenItems, c => c.Label == "token.DefaultHoverBg");
        Assert.Contains(btnTokenItems, c => c.Label == "token.PaddingInlineLG");
        Assert.Contains(btnTokenItems, c => c.Label == "token.Alias");
        Assert.DoesNotContain(btnTokenItems, c => c.Label == "token.RowZebraBg");

        // Chained AliasToken members at "{token.Alias.|}"
        var aliasChainItems = lsp.GetCompletions(btnUri, new LspPosition(8, 27));
        Assert.Contains(aliasChainItems, c => c.Label == "token.Alias.ColorPrimary" && c.InsertText == "ColorPrimary");
        Assert.Contains(aliasChainItems, c => c.Label == "token.Alias.BoxShadow");
        Assert.Contains(aliasChainItems, c => c.Label == "token.Alias.ControlOutline");

        // CSS property name position includes EVERY property in CssPropertyCatalog.AllSupportedPropertyNames
        var propItems = lsp.GetCompletions(btnUri, new LspPosition(9, 2));
        var propLabels = propItems.Select(i => i.Label).ToHashSet(StringComparer.Ordinal);
        foreach (var expectedProp in CssPropertyCatalog.AllSupportedPropertyNames)
        {
            Assert.Contains(expectedProp, propLabels);
        }

        // File B: <style scoped token="TableToken">
        const string tblSrc = """
            @namespace Demo.Tokens
            <template><div class="t"></div></template>
            <style scoped token="TableToken">
            .t { background: {token.}; }
            </style>
            """;
        lsp.OpenDocument("file:///TblToken.wowui", tblSrc, version: 1);
        var tblItems = lsp.GetCompletions("file:///TblToken.wowui", new LspPosition(3, 24));
        Assert.Contains(tblItems, c => c.Label == "token.RowZebraBg");
        Assert.Contains(tblItems, c => c.Label == "token.HeaderSortActiveBg");
        Assert.Contains(tblItems, c => c.Label == "token.RowHeight");
        Assert.DoesNotContain(tblItems, c => c.Label == "token.DefaultGhostColor");
    }

    // =========================================================================
    // 4. In-file LESS @vars/.mixins & @param/<script>/{expr} symbols
    // =========================================================================

    [Fact]
    public void LanguageServer_InFileSymbols_SupportCompletionsHoverAndGoToDefinition()
    {
        const string src = """
            @namespace Demo.Symbols
            @param string Title = "Hello"
            @param int Step = 1
            <script>
            private Signal<int> _count = new(0);
            public string DisplayText => $"{Title}: {_count.Value}";
            public void Increment()
            {
                _count.Value += Step;
            }
            </script>
            <template>
              <div class="box">
                <text>{DisplayText}</text>
                <button onClick={Increment}>+1</button>
              </div>
            </template>
            <style scoped lang="less" token="ButtonToken">
            @primary: {token.Alias.ColorPrimary};
            .pill(@r: 8px) {
              border-radius: @r;
            }
            .box {
              .pill(12px);
              background: @primary;
              color: {token.PrimaryColor};
              border-color: {token.Alias.ColorBorder};
            }
            </style>
            """;

        var lsp = new WowUiLanguageService();
        const string uri = "file:///Symbols.wowui";
        Assert.Empty(lsp.OpenDocument(uri, src, version: 1));

        // Completions inside template {expr} include @param + <script> members
        var exprCompletions = lsp.GetCompletions(uri, new LspPosition(13, 12));
        Assert.Contains(exprCompletions, c => c.Label == "Title");
        Assert.Contains(exprCompletions, c => c.Label == "Step");
        Assert.Contains(exprCompletions, c => c.Label == "DisplayText");
        Assert.Contains(exprCompletions, c => c.Label == "Increment");
        Assert.Contains(exprCompletions, c => c.Label == "_count");

        // Completions inside <style lang="less"> include LESS @var and .mixin
        var lessVarCompletions = lsp.GetCompletions(uri, new LspPosition(24, 15)); // "  background: @|primary;"
        Assert.Contains(lessVarCompletions, c => c.Label == "@primary");

        var lessBodyCompletions = lsp.GetCompletions(uri, new LspPosition(23, 2));
        Assert.Contains(lessBodyCompletions, c => c.Label == ".pill");
        Assert.Contains(lessBodyCompletions, c => c.Label == "@primary");

        // Go-to-Definition: {DisplayText} -> line 5; onClick={Increment} -> line 6; Step in <script> -> line 2
        var defDisplay = lsp.GetDefinition(uri, new LspPosition(13, 14));
        Assert.NotNull(defDisplay);
        Assert.Equal(uri, defDisplay!.Uri);
        Assert.Equal(5, defDisplay.Range.Start.Line);

        var defIncrement = lsp.GetDefinition(uri, new LspPosition(14, 24));
        Assert.NotNull(defIncrement);
        Assert.Equal(6, defIncrement!.Range.Start.Line);

        var defStep = lsp.GetDefinition(uri, new LspPosition(8, 22));
        Assert.NotNull(defStep);
        Assert.Equal(2, defStep!.Range.Start.Line);

        // Go-to-Definition: LESS @primary -> line 18; LESS .pill(12px) -> line 19
        var defLessVar = lsp.GetDefinition(uri, new LspPosition(24, 17));
        Assert.NotNull(defLessVar);
        Assert.Equal(18, defLessVar!.Range.Start.Line);

        var defLessMixin = lsp.GetDefinition(uri, new LspPosition(23, 5));
        Assert.NotNull(defLessMixin);
        Assert.Equal(19, defLessMixin!.Range.Start.Line);

        // Rich Hovers
        var hoverToken = lsp.GetHover(uri, new LspPosition(25, 22)); // token.PrimaryColor
        Assert.NotNull(hoverToken);
        Assert.Contains("ButtonToken", hoverToken!.Contents, StringComparison.Ordinal);
        Assert.Contains("ColorRgba", hoverToken.Contents, StringComparison.Ordinal);

        var hoverAliasToken = lsp.GetHover(uri, new LspPosition(26, 30)); // token.Alias.ColorBorder
        Assert.NotNull(hoverAliasToken);
        Assert.Contains("AliasToken", hoverAliasToken!.Contents, StringComparison.Ordinal);
        Assert.Contains("ColorBorder", hoverAliasToken.Contents, StringComparison.Ordinal);

        var hoverLessVar = lsp.GetHover(uri, new LspPosition(24, 17));
        Assert.NotNull(hoverLessVar);
        Assert.Contains("@primary", hoverLessVar!.Contents, StringComparison.Ordinal);

        var hoverLessMixin = lsp.GetHover(uri, new LspPosition(23, 5));
        Assert.NotNull(hoverLessMixin);
        Assert.Contains(".pill", hoverLessMixin!.Contents, StringComparison.Ordinal);

        var hoverCssProp = lsp.GetHover(uri, new LspPosition(24, 4)); // background
        Assert.NotNull(hoverCssProp);
        Assert.Contains("background", hoverCssProp!.Contents, StringComparison.Ordinal);

        var hoverParam = lsp.GetHover(uri, new LspPosition(8, 22)); // Step
        Assert.NotNull(hoverParam);
        Assert.Contains("@param", hoverParam!.Contents, StringComparison.Ordinal);
    }

    // =========================================================================
    // 5. Workspace Scan & Cross-File Custom Component Intelligence
    // =========================================================================

    [Fact]
    public void LanguageServer_WorkspaceIndex_ResolvesCrossFileComponentsPropsAndDefinitions()
    {
        var repoRoot = FindRepoRoot();
        var sharedSamplesDir = Path.Combine(repoRoot, "samples", "WowUI.Demo.Shared");
        var demoPath = Path.Combine(sharedSamplesDir, "ReactCompositionDemo.wowui");
        var wowButtonPath = Path.Combine(sharedSamplesDir, "WowButton.wowui");
        var wowCardPath = Path.Combine(sharedSamplesDir, "WowCard.wowui");

        var demoUri = new Uri(demoPath).AbsoluteUri;
        var expectedBtnUri = new Uri(wowButtonPath).AbsoluteUri;
        var expectedCardUri = new Uri(wowCardPath).AbsoluteUri;

        var lsp = new WowUiLanguageService();
        lsp.InitializeWorkspace(new Uri(sharedSamplesDir).AbsoluteUri);

        var demoText = File.ReadAllText(demoPath);
        Assert.Empty(lsp.OpenDocument(demoUri, demoText, version: 1));

        // 1. Template tag completions include workspace PascalCase components + @import aliases
        var tagCompletions = lsp.GetCompletions(demoUri, new LspPosition(33, 6));
        Assert.Contains(tagCompletions, c => c.Label == "ActionBtn");
        Assert.Contains(tagCompletions, c => c.Label == "PanelCard");
        Assert.Contains(tagCompletions, c => c.Label == "WowButton");
        Assert.Contains(tagCompletions, c => c.Label == "WowCard");

        // 2. Attribute completions inside <ActionBtn ... /> include WowButton's parameter properties
        // Line 45 (0-based): "          <ActionBtn ref={SaveButtonRef} Variant=\"primary\" ..."
        var btnPropCompletions = lsp.GetCompletions(demoUri, new LspPosition(45, 21));
        Assert.Contains(btnPropCompletions, c => c.Label == "Label");
        Assert.Contains(btnPropCompletions, c => c.Label == "Variant");
        Assert.Contains(btnPropCompletions, c => c.Label == "Disabled");
        Assert.Contains(btnPropCompletions, c => c.Label == "OnClick");

        // 3. Go-to-Definition on aliased <ActionBtn ... /> jumps to WowButton.wowui
        var defActionBtn = lsp.GetDefinition(demoUri, new LspPosition(45, 14));
        Assert.NotNull(defActionBtn);
        Assert.Equal(expectedBtnUri, defActionBtn!.Uri, StringComparer.OrdinalIgnoreCase);

        // 4. Go-to-Definition on prop attribute 'Variant' inside <ActionBtn Variant="primary" ... /> jumps to `string Variant` parameter in WowButton.wowui (line 5, 0-based)
        var defVariantProp = lsp.GetDefinition(demoUri, new LspPosition(45, 44));
        Assert.NotNull(defVariantProp);
        Assert.Equal(expectedBtnUri, defVariantProp!.Uri, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(5, defVariantProp.Range.Start.Line);

        // 5. Go-to-Definition on direct <WowCard Title="Fallback Card" /> (line 50, 0-based) jumps to WowCard.wowui
        var defCard = lsp.GetDefinition(demoUri, new LspPosition(50, 9));
        Assert.NotNull(defCard);
        Assert.Equal(expectedCardUri, defCard!.Uri, StringComparer.OrdinalIgnoreCase);

        // 6. Hover on <ActionBtn> shows WowButton component documentation and parameters
        var hoverBtn = lsp.GetHover(demoUri, new LspPosition(45, 14));
        Assert.NotNull(hoverBtn);
        Assert.Contains("WowUI.Demo.Shared.WowButton", hoverBtn!.Contents, StringComparison.Ordinal);
        Assert.Contains("Variant", hoverBtn.Contents, StringComparison.Ordinal);
    }

    // =========================================================================
    // 6. Document Symbols (Hierarchical Outline + LSP Range Invariant)
    // =========================================================================

    [Fact]
    public void LanguageServer_DocumentSymbols_ReturnsValidHierarchyWithContainedSelectionRanges()
    {
        var repoRoot = FindRepoRoot();
        var lessDemoPath = Path.Combine(repoRoot, "samples", "WowUI.Demo.Shared", "LessCardDemo.wowui");
        var uri = new Uri(lessDemoPath).AbsoluteUri;

        var lsp = new WowUiLanguageService();
        Assert.Empty(lsp.OpenDocument(uri, File.ReadAllText(lessDemoPath), version: 1));

        var symbols = lsp.GetDocumentSymbols(uri);
        Assert.Contains(symbols, s => s.Name == "WowUI.Demo.Shared" && s.Detail == "@namespace");

        var compSym = Assert.Single(symbols, s => s.Name == "LessCardDemo" && s.Detail == "@component");
        Assert.NotNull(compSym.Children);
        Assert.Contains(compSym.Children!, c => c.Name == "Heading" && c.Kind == 7);
        Assert.Contains(compSym.Children!, c => c.Name == "IsActive");
        Assert.Contains(compSym.Children!, c => c.Name == "Toggle");

        var returnSym = Assert.Single(compSym.Children!, c => c.Name == "return");
        Assert.NotNull(returnSym.Children);
        Assert.NotEmpty(returnSym.Children!);

        var styleSym = Assert.Single(symbols, s => s.Name == "<style>");
        Assert.NotNull(styleSym.Children);
        Assert.Contains(styleSym.Children!, c => c.Name == "@brand");
        Assert.Contains(styleSym.Children!, c => c.Name.StartsWith(".pill-box", StringComparison.Ordinal));
        Assert.Contains(styleSym.Children!, c => c.Name == ".less-card");

        // Enforce LSP 3.17 invariant: every symbol's SelectionRange must lie within its Range
        static void AssertValidRanges(IReadOnlyList<LspDocumentSymbol> list)
        {
            foreach (var sym in list)
            {
                Assert.True(Compare(sym.Range.Start, sym.SelectionRange.Start) <= 0,
                    $"Symbol '{sym.Name}' SelectionRange.Start precedes Range.Start.");
                Assert.True(Compare(sym.SelectionRange.End, sym.Range.End) <= 0,
                    $"Symbol '{sym.Name}' SelectionRange.End exceeds Range.End.");
                if (sym.Children is not null)
                {
                    AssertValidRanges(sym.Children);
                }
            }
        }
        static int Compare(LspPosition a, LspPosition b)
            => a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Character.CompareTo(b.Character);

        AssertValidRanges(symbols);
    }

    // =========================================================================
    // 7. Virtual C# Projection & Bidirectional UTF-16 SourceMap (LF & CRLF)
    // =========================================================================

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void CSharpProjection_EmitsDeterministicCode_WithExactBidirectionalSourceMap(string nl)
    {
        var source = string.Join(nl, [
            "@namespace Demo.Proj",
            "@param string Label = \"Ready\"",
            "<script>",
            "public Signal<int> Count { get; } = new(0);",
            "public void Bump() => Count.Value++;",
            "</script>",
            "<template>",
            "  <div class=\"p\" class:active={Count.Value > 0}>",
            "    <text>{Count.Value}</text>",
            "    <button onClick={Bump}>{Label}</button>",
            "  </div>",
            "</template>",
            "<style scoped token=\"AliasToken\">",
            ".p { color: {token.ColorPrimary}; padding: {token.PaddingMD}; }",
            "</style>"
        ]);

        var lsp = new WowUiLanguageService();
        const string uri = "file:///ProjCard.wowui";
        Assert.Empty(lsp.OpenDocument(uri, source, version: 7));

        var proj = lsp.GetProjectedDocument(uri);
        Assert.NotNull(proj);
        Assert.Equal("file:///ProjCard.wowui.g.cs", proj!.ProjectedUri);
        Assert.Equal(7, proj.Version);

        // Must match WowUiCodeEmitter byte-for-byte
        var ast = WowUiParser.Parse("/ProjCard.wowui", source);
        Assert.Equal(WowUiCodeEmitter.EmitComponentCode(ast), proj.Code);

        // Verify exact bidirectional round-trip for <script>, @param default, template {expr}, and style {token.*}
        var probes = new[]
        {
            "\"Ready\"",
            "public Signal<int> Count",
            "Bump()",
            "Count.Value > 0",
            "Count.Value",
            "token.ColorPrimary",
            "token.PaddingMD"
        };

        foreach (var probe in probes)
        {
            var srcOffset = source.IndexOf(probe, StringComparison.Ordinal);
            Assert.True(srcOffset >= 0, $"Probe '{probe}' not found in test source.");

            Assert.True(proj.TryMapSourceToProjected(srcOffset, out var projOffset, out var projPos),
                $"Failed to map source probe '{probe}' to projected C#.");
            Assert.Equal(probe, proj.Code.Substring(projOffset, probe.Length));

            Assert.True(proj.TryMapProjectedToSource(projOffset, out var backOffset, out var backPos),
                $"Failed to map projected probe '{probe}' back to .wowui.");
            Assert.Equal(srcOffset, backOffset);

            // Also verify position-based overload round-trip
            Assert.True(proj.TryMapSourceToProjected(backPos, out var projPos2));
            Assert.Equal(projPos, projPos2);
            Assert.True(proj.TryMapProjectedToSource(projPos2, out var backPos2));
            Assert.Equal(backPos, backPos2);
        }

        // Verify fallback projection still works gracefully when <template> is temporarily missing
        lsp.OpenDocument("file:///Incomplete.wowui", "@namespace Demo.Inc\n<script>\npublic int Alpha = 42;\n</script>", version: 1);
        var incompleteProj = lsp.GetProjectedDocument("file:///Incomplete.wowui");
        Assert.NotNull(incompleteProj);
        Assert.Contains("public int Alpha = 42;", incompleteProj!.Code, StringComparison.Ordinal);
        var alphaSrc = "@namespace Demo.Inc\n<script>\npublic int Alpha = 42;\n</script>".IndexOf("Alpha", StringComparison.Ordinal);
        Assert.True(incompleteProj.TryMapSourceToProjected(alphaSrc, out var alphaProj, out _));
        Assert.Equal("Alpha", incompleteProj.Code.Substring(alphaProj, "Alpha".Length));
    }

    // =========================================================================
    // 8. Real Framed Stdio JSON-RPC 2.0 Protocol Round-Trip
    // =========================================================================

    [Fact]
    public async Task StdioJsonRpc_FullLspV2Session_RoundTripsAllCapabilities()
    {
        var repoRoot = FindRepoRoot();
        var sharedSamplesDir = Path.Combine(repoRoot, "samples", "WowUI.Demo.Shared");
        var rootUri = new Uri(sharedSamplesDir).AbsoluteUri;
        var docUri = new Uri(Path.Combine(sharedSamplesDir, "VirtualLspTest.wowui")).AbsoluteUri;
        var expectedBtnUri = new Uri(Path.Combine(sharedSamplesDir, "WowButton.wowui")).AbsoluteUri;

        const string initialDoc = "@namespace WowUI.Demo.Shared\n<template>\n  <WowButton Variant=\"primary\" />\n</template>\n<style scoped>\n.x { color: {token.ColorPrimary}; }\n</style>";

        var requestStream = new MemoryStream();
        void Enqueue(string json)
        {
            var body = Encoding.UTF8.GetBytes(json);
            var header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
            requestStream.Write(header);
            requestStream.Write(body);
        }

        var rootUriJson = JsonSerializer.Serialize(rootUri);
        var docUriJson = JsonSerializer.Serialize(docUri);
        var initialDocJson = JsonSerializer.Serialize(initialDoc);

        Enqueue($"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{{\"processId\":1,\"rootUri\":{rootUriJson},\"capabilities\":{{}}}}}}");
        Enqueue("""{"jsonrpc":"2.0","method":"initialized","params":{}}""");
        Enqueue($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{{\"textDocument\":{{\"uri\":{docUriJson},\"languageId\":\"wowui\",\"version\":1,\"text\":{initialDocJson}}}}}}}");
        // Incremental ranged edit replacing "color: {token.ColorPrimary}" with unknown "cursor: pointer"
        Enqueue($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didChange\",\"params\":{{\"textDocument\":{{\"uri\":{docUriJson},\"version\":2}},\"contentChanges\":[{{\"range\":{{\"start\":{{\"line\":5,\"character\":5}},\"end\":{{\"line\":5,\"character\":32}}}},\"text\":\"cursor: pointer\"}}]}}}}");
        // Incremental ranged edit restoring valid property
        Enqueue($"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didChange\",\"params\":{{\"textDocument\":{{\"uri\":{docUriJson},\"version\":3}},\"contentChanges\":[{{\"range\":{{\"start\":{{\"line\":5,\"character\":5}},\"end\":{{\"line\":5,\"character\":20}}}},\"text\":\"color: {{token.ColorPrimary}}\"}}]}}}}");
        Enqueue($"{{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"textDocument/completion\",\"params\":{{\"textDocument\":{{\"uri\":{docUriJson}}},\"position\":{{\"line\":5,\"character\":20}}}}}}");
        Enqueue($"{{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"textDocument/hover\",\"params\":{{\"textDocument\":{{\"uri\":{docUriJson}}},\"position\":{{\"line\":5,\"character\":24}}}}}}");
        Enqueue($"{{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"textDocument/definition\",\"params\":{{\"textDocument\":{{\"uri\":{docUriJson}}},\"position\":{{\"line\":2,\"character\":6}}}}}}");
        Enqueue($"{{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"textDocument/documentSymbol\",\"params\":{{\"textDocument\":{{\"uri\":{docUriJson}}}}}}}");
        Enqueue($"{{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"wowui/projectedDocument\",\"params\":{{\"textDocument\":{{\"uri\":{docUriJson}}}}}}}");
        Enqueue("""{"jsonrpc":"2.0","id":7,"method":"shutdown","params":null}""");
        Enqueue("""{"jsonrpc":"2.0","method":"exit","params":null}""");

        requestStream.Position = 0;
        var responseStream = new MemoryStream();
        var exitCode = await Program.RunAsync(requestStream, responseStream);
        Assert.Equal(0, exitCode);

        var messages = ParseFramedMessages(responseStream.ToArray());
        Assert.True(messages.Count >= 10, $"Expected >= 10 LSP messages, got {messages.Count}.");

        // 1. initialize response advertises textDocumentSync: 2 + definition + documentSymbol
        var initMsg = FindResponse(messages, 1);
        var caps = initMsg.GetProperty("result").GetProperty("capabilities");
        Assert.Equal(2, caps.GetProperty("textDocumentSync").GetInt32());
        Assert.True(caps.GetProperty("hoverProvider").GetBoolean());
        Assert.True(caps.GetProperty("definitionProvider").GetBoolean());
        Assert.True(caps.GetProperty("documentSymbolProvider").GetBoolean());

        // 2. publishDiagnostics sequence: v1 clean -> v2 WOW011 warning -> v3 clean
        var diagNotifications = messages
            .Where(m => m.TryGetProperty("method", out var meth) && meth.GetString() == "textDocument/publishDiagnostics")
            .ToList();
        Assert.Equal(3, diagNotifications.Count);
        Assert.Equal(0, diagNotifications[0].GetProperty("params").GetProperty("diagnostics").GetArrayLength());
        Assert.Equal("WOW011", diagNotifications[1].GetProperty("params").GetProperty("diagnostics")[0].GetProperty("code").GetString());
        Assert.Equal(0, diagNotifications[2].GetProperty("params").GetProperty("diagnostics").GetArrayLength());

        // 3. completion response
        var compMsg = FindResponse(messages, 2);
        Assert.Contains(compMsg.GetProperty("result").EnumerateArray(),
            el => el.GetProperty("label").GetString() == "token.ColorPrimary");

        // 4. hover response (markdown)
        var hoverMsg = FindResponse(messages, 3);
        Assert.Equal("markdown", hoverMsg.GetProperty("result").GetProperty("contents").GetProperty("kind").GetString());
        Assert.Contains("ColorPrimary", hoverMsg.GetProperty("result").GetProperty("contents").GetProperty("value").GetString());

        // 5. definition response jumps to WowButton.wowui
        var defMsg = FindResponse(messages, 4);
        Assert.Equal(expectedBtnUri, defMsg.GetProperty("result").GetProperty("uri").GetString(), StringComparer.OrdinalIgnoreCase);

        // 6. documentSymbol response
        var symMsg = FindResponse(messages, 5);
        Assert.True(symMsg.GetProperty("result").GetArrayLength() >= 3);

        // 7. custom wowui/projectedDocument response
        var projMsg = FindResponse(messages, 6);
        var projRes = projMsg.GetProperty("result");
        Assert.Equal(docUri + ".g.cs", projRes.GetProperty("projectedUri").GetString());
        Assert.Equal(3, projRes.GetProperty("version").GetInt32());
        Assert.Contains("public partial class VirtualLspTest : WowComponent", projRes.GetProperty("code").GetString());
        Assert.True(projRes.GetProperty("mappings").GetArrayLength() > 0);

        // 8. shutdown response
        var shutMsg = FindResponse(messages, 7);
        Assert.Equal(JsonValueKind.Null, shutMsg.GetProperty("result").ValueKind);
    }

    // =========================================================================
    // 9. Review #232 Regression Tests: Malformed JSON-RPC, C# Strings, CSS url(https://...)
    // =========================================================================

    [Fact]
    public async Task StdioJsonRpc_RecoversFromMalformedJsonInvalidParamsBadNotificationsAndUtf8Bom()
    {
        var requestStream = new MemoryStream();
        // Prepend UTF-8 BOM (EF BB BF) before first header, simulating .NET Framework / PS 5.1 pipe hosts
        requestStream.Write([0xEF, 0xBB, 0xBF]);

        void EnqueueRaw(string rawPayload)
        {
            var body = Encoding.UTF8.GetBytes(rawPayload);
            var header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
            requestStream.Write(header);
            requestStream.Write(body);
        }

        // 1. Valid initialize (with duplicate workspaceFolders + rootUri to verify dedup)
        EnqueueRaw("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"processId":1,"workspaceFolders":[],"rootUri":null,"capabilities":{}}}""");
        // 2. Malformed JSON payload -> must return JSON-RPC -32700 Parse error and stay alive
        EnqueueRaw("{not valid json!!");
        // 3. Request with missing required params -> must return JSON-RPC -32602 Invalid params and stay alive
        EnqueueRaw("""{"jsonrpc":"2.0","id":2,"method":"textDocument/completion","params":{}}""");
        // 4. Malformed notification (missing textDocument) -> ignored without crashing
        EnqueueRaw("""{"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"broken":true}}""");
        // 5. Unknown request method -> must return JSON-RPC -32601 Method not found
        EnqueueRaw("""{"jsonrpc":"2.0","id":3,"method":"wowui/doesNotExist","params":{}}""");
        // 6. Server is still alive and cleanly shuts down with exit code 0
        EnqueueRaw("""{"jsonrpc":"2.0","id":4,"method":"shutdown","params":null}""");
        EnqueueRaw("""{"jsonrpc":"2.0","method":"exit","params":null}""");

        requestStream.Position = 0;
        var responseStream = new MemoryStream();
        var exitCode = await Program.RunAsync(requestStream, responseStream);
        Assert.Equal(0, exitCode);

        var messages = ParseFramedMessages(responseStream.ToArray());

        var initMsg = FindResponse(messages, 1);
        Assert.Equal(2, initMsg.GetProperty("result").GetProperty("capabilities").GetProperty("textDocumentSync").GetInt32());

        // Verify -32700 Parse error was returned
        Assert.Contains(messages, m =>
            m.TryGetProperty("error", out var err) &&
            err.GetProperty("code").GetInt32() == -32700);

        // Verify -32602 Invalid params was returned for id=2
        var invalidParamsMsg = FindResponse(messages, 2);
        Assert.Equal(-32602, invalidParamsMsg.GetProperty("error").GetProperty("code").GetInt32());

        // Verify -32601 Method not found was returned for id=3
        var notFoundMsg = FindResponse(messages, 3);
        Assert.Equal(-32601, notFoundMsg.GetProperty("error").GetProperty("code").GetInt32());

        // Verify shutdown still succeeded after all error cases
        var shutMsg = FindResponse(messages, 4);
        Assert.Equal(JsonValueKind.Null, shutMsg.GetProperty("result").ValueKind);
    }

    [Fact]
    public void WorkspaceScanner_HandlesVerbatimAndRawCSharpStringsInScript_WithoutDroppingSubsequentMembers()
    {
        const string src = """"
            @namespace Demo.Strings
            <script>
            public string DirPath { get; } = @"C:\dir\";
            public string EscapedVerbatim { get; } = @"say ""hi""\";
            public string InterpVerbatim { get; } = $@"C:\{DirPath}\";
            public string RawBlock { get; } = """
                { "quoted": "value", "slash": "\" }
                """;
            public int AfterAllStringsCount { get; private set; }
            public void HandleAfterStrings()
            {
                AfterAllStringsCount++;
            }
            </script>
            <template>
              <button onClick={HandleAfterStrings}>{AfterAllStringsCount}</button>
            </template>
            """";

        var lsp = new WowUiLanguageService();
        const string uri = "file:///ScriptStrings.wowui";
        Assert.Empty(lsp.OpenDocument(uri, src, version: 1));

        // Members declared AFTER verbatim + raw strings must still be indexed, completable, and jumpable
        var symbols = lsp.GetDocumentSymbols(uri);
        var scriptSym = Assert.Single(symbols, s => s.Name == "<script>");
        var memberNames = scriptSym.Children!.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("DirPath", memberNames);
        Assert.Contains("EscapedVerbatim", memberNames);
        Assert.Contains("InterpVerbatim", memberNames);
        Assert.Contains("RawBlock", memberNames);
        Assert.Contains("AfterAllStringsCount", memberNames);
        Assert.Contains("HandleAfterStrings", memberNames);

        // Line 15 (0-based): "  <button onClick={HandleAfterStrings}>{AfterAllStringsCount}</button>"
        var defMethod = lsp.GetDefinition(uri, new LspPosition(15, 22));
        Assert.NotNull(defMethod);
        Assert.Equal(9, defMethod!.Range.Start.Line);

        var defProp = lsp.GetDefinition(uri, new LspPosition(15, 45));
        Assert.NotNull(defProp);
        Assert.Equal(8, defProp!.Range.Start.Line);
    }

    [Fact]
    public void WorkspaceScanner_PreservesLessScopesAcrossCssUrlsWithDoubleSlash()
    {
        const string src = """
            @namespace Demo.Urls
            <template>
              <div class="hero"><span class="badge">Hi</span></div>
            </template>
            <style scoped lang="less">
            @accent: #1677FF;
            .hero {
              @local-pad: 12px;
              background: url(https://cdn.example.com/bg.png);
              padding: @local-pad;
              color: @accent;
            }
            .pill(@r: 8px) {
              border-radius: @r;
            }
            .badge {
              .pill(6px);
              color: @accent;
            }
            </style>
            """;

        var lsp = new WowUiLanguageService();
        const string uri = "file:///LessUrl.wowui";
        lsp.OpenDocument(uri, src, version: 1);

        // Inside .hero after url(https://...), @local-pad and @accent must still resolve cleanly
        // Line 9: "  padding: @local-pad;"
        var defLocal = lsp.GetDefinition(uri, new LspPosition(9, 14));
        Assert.NotNull(defLocal);
        Assert.Equal(7, defLocal!.Range.Start.Line);

        // After .hero closes (not eaten by '//' inside https://!), .pill mixin and .badge must still resolve
        // Line 16: "  .pill(6px);"
        var defMixin = lsp.GetDefinition(uri, new LspPosition(16, 4));
        Assert.NotNull(defMixin);
        Assert.Equal(12, defMixin!.Range.Start.Line);

        // And @local-pad must NOT leak into .badge completions outside .hero's lexical scope!
        var badgeCompletions = lsp.GetCompletions(uri, new LspPosition(17, 10)); // "  color: @|accent;"
        Assert.Contains(badgeCompletions, c => c.Label == "@accent");
        Assert.DoesNotContain(badgeCompletions, c => c.Label == "@local-pad");
    }

    // =========================================================================
    // 9. Self-Contained TextMate Grammar & LSP Semantic Tokens (C# + CSS/LESS)
    // =========================================================================

    [Fact]
    public void TextMateGrammar_IsSelfContainedOnigurumaSafeAndSyncedAcrossEditors()
    {
        var repoRoot = FindRepoRoot();
        var canonicalPath = Path.Combine(repoRoot, "tooling", "grammars", "wowui.tmLanguage.json");
        var vscodePath = Path.Combine(repoRoot, "tooling", "vscode-wowui", "syntaxes", "wowui.tmLanguage.json");

        var canonicalBytes = File.ReadAllBytes(canonicalPath);
        var vscodeBytes = File.ReadAllBytes(vscodePath);
        Assert.Equal(canonicalBytes, vscodeBytes);

        var text = Encoding.UTF8.GetString(canonicalBytes);
        using var doc = JsonDocument.Parse(text);

        var externalIncludes = new List<string>();
        var scopes = new HashSet<string>(StringComparer.Ordinal);
        void Walk(JsonElement el)
        {
            if (el.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in el.EnumerateArray()) Walk(item);
                return;
            }
            if (el.ValueKind != JsonValueKind.Object) return;

            foreach (var prop in el.EnumerateObject())
            {
                if (prop.Name == "include" && prop.Value.ValueKind == JsonValueKind.String)
                {
                    var inc = prop.Value.GetString() ?? string.Empty;
                    if (!inc.StartsWith('#')) externalIncludes.Add(inc);
                }
                else if (prop.Name == "name" && prop.Value.ValueKind == JsonValueKind.String)
                {
                    scopes.Add(prop.Value.GetString() ?? string.Empty);
                }
                else
                {
                    Walk(prop.Value);
                }
            }
        }

        Walk(doc.RootElement);

        // Must have ZERO external includes (Visual Studio TextMate does not ship source.cs / source.css).
        Assert.Empty(externalIncludes);

        // Must provide native C# scopes inside <script> and native CSS/LESS scopes inside <style>.
        Assert.Contains("keyword.control.flow.cs", scopes);
        Assert.Contains("storage.modifier.cs", scopes);
        Assert.Contains("storage.type.cs", scopes);
        Assert.Contains("entity.name.type.class.cs", scopes);
        Assert.Contains("entity.name.function.cs", scopes);
        Assert.Contains("string.interpolated.cs", scopes);
        Assert.Contains("constant.numeric.decimal.cs", scopes);
        Assert.Contains("support.type.property-name.css", scopes);
        Assert.Contains("entity.other.attribute-name.class.css", scopes);
        Assert.Contains("constant.other.color.rgb-value.css", scopes);
        Assert.Contains("support.constant.property-value.css", scopes);
        Assert.Contains("variable.other.less", scopes);
        Assert.Contains("support.function.misc.css", scopes);
    }

    [Fact]
    public async Task SemanticTokensFull_ClassifiesCSharpCssLessAndTemplateInRealDemoFiles()
    {
        var repoRoot = FindRepoRoot();
        var bindingsPath = Path.Combine(repoRoot, "samples", "WowUI.Demo.Shared", "BindingsDemo.wowui");
        var lessPath = Path.Combine(repoRoot, "samples", "WowUI.Demo.Shared", "LessCardDemo.wowui");
        var bindingsText = File.ReadAllText(bindingsPath);
        var lessText = File.ReadAllText(lessPath);

        var lsp = new WowUiLanguageService();
        var bindingsUri = new Uri(bindingsPath).AbsoluteUri;
        var lessUri = new Uri(lessPath).AbsoluteUri;
        lsp.OpenDocument(bindingsUri, bindingsText, version: 1);
        lsp.OpenDocument(lessUri, lessText, version: 1);

        var bindingsTokens = DecodeSemanticTokens(bindingsText, lsp.GetSemanticTokens(bindingsUri));
        var lessTokens = DecodeSemanticTokens(lessText, lsp.GetSemanticTokens(lessUri));

        Assert.True(bindingsTokens.Count > 150, $"Expected rich C#/Template/CSS semantic tokens in BindingsDemo.wowui, got {bindingsTokens.Count}.");
        Assert.True(lessTokens.Count > 80, $"Expected rich LESS/C#/Template semantic tokens in LessCardDemo.wowui, got {lessTokens.Count}.");

        // Verify C# <script> semantic classifications in BindingsDemo.wowui
        Assert.Contains(bindingsTokens, t => t.Text == "public" && t.Type == "keyword");
        Assert.Contains(bindingsTokens, t => t.Text == "sealed" && t.Type == "keyword");
        Assert.Contains(bindingsTokens, t => t.Text == "class" && t.Type == "keyword");
        Assert.Contains(bindingsTokens, t => t.Text == "SaveFormViewModel" && t.Type == "class");
        Assert.Contains(bindingsTokens, t => t.Text == "ObservableObject" && t.Type == "class");
        Assert.Contains(bindingsTokens, t => t.Text == "_title" && t.Type == "variable");
        Assert.Contains(bindingsTokens, t => t.Text == "\"Initial Title\"" && t.Type == "string");
        Assert.Contains(bindingsTokens, t => t.Text == "180f" && t.Type == "number");
        Assert.Contains(bindingsTokens, t => t.Text == "ColorRgba" && t.Type == "struct");
        Assert.Contains(bindingsTokens, t => t.Text == "FromHex" && t.Type == "method");
        Assert.Contains(bindingsTokens, t => t.Text == "EventLog" && t.Type == "property");
        Assert.Contains(bindingsTokens, t => t.Text == "OnRoutedClick" && t.Type == "method");
        Assert.Contains(bindingsTokens, t => t.Text == "RoutedEvent" && t.Type == "class");
        Assert.Contains(bindingsTokens, t => t.Text == "e" && t.Type == "parameter");
        Assert.Contains(bindingsTokens, t => t.Text == "StopPropagation" && t.Type == "method");

        // Verify CSS <style> semantic classifications in BindingsDemo.wowui
        Assert.Contains(bindingsTokens, t => t.Text == ".bindings-root" && t.Type == "class");
        Assert.Contains(bindingsTokens, t => t.Text == "flex-direction" && t.Type == "property");
        Assert.Contains(bindingsTokens, t => t.Text == "column" && t.Type == "keyword");
        Assert.Contains(bindingsTokens, t => t.Text == "padding" && t.Type == "property");
        Assert.Contains(bindingsTokens, t => t.Text == "token" && t.Type == "variable");
        Assert.Contains(bindingsTokens, t => t.Text == "PaddingMD" && t.Type == "property");
        Assert.Contains(bindingsTokens, t => t.Text == "ColorBgContainer" && t.Type == "property");

        // Verify LESS <style lang="less"> semantic classifications in LessCardDemo.wowui
        Assert.Contains(lessTokens, t => t.Text.StartsWith("// Scoped LESS", StringComparison.Ordinal) && t.Type == "comment");
        Assert.Contains(lessTokens, t => t.Text == "@brand" && t.Type == "variable");
        Assert.Contains(lessTokens, t => t.Text == "#1677FF" && t.Type == "string");
        Assert.Contains(lessTokens, t => t.Text == "8px" && t.Type == "number");
        Assert.Contains(lessTokens, t => t.Text == "fade" && t.Type == "function");
        Assert.Contains(lessTokens, t => t.Text == "darken" && t.Type == "function");
        Assert.Contains(lessTokens, t => t.Text == ".card-surface" && t.Type == "function");
        Assert.Contains(lessTokens, t => t.Text == "border-radius" && t.Type == "property");

        // Verify live stdio JSON-RPC initialize advertises semanticTokensProvider and textDocument/semanticTokens/full round-trips
        var reqStream = new MemoryStream();
        void Enqueue(string json)
        {
            var body = Encoding.UTF8.GetBytes(json);
            var header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
            reqStream.Write(header);
            reqStream.Write(body);
        }

        Enqueue("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}");
        Enqueue("{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{\"textDocument\":{\"uri\":" + JsonSerializer.Serialize(bindingsUri) + ",\"version\":1,\"text\":" + JsonSerializer.Serialize(bindingsText) + "}}}");
        Enqueue("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"textDocument/semanticTokens/full\",\"params\":{\"textDocument\":{\"uri\":" + JsonSerializer.Serialize(bindingsUri) + "}}}");
        Enqueue("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"shutdown\",\"params\":null}");
        Enqueue("{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}");
        reqStream.Position = 0;

        var resStream = new MemoryStream();
        Assert.Equal(0, await Program.RunAsync(reqStream, resStream, new WowUiLanguageService()));
        var messages = ParseFramedMessages(resStream.ToArray());

        var initRes = FindResponse(messages, 1);
        Assert.True(initRes.GetProperty("result").GetProperty("capabilities").TryGetProperty("semanticTokensProvider", out var semCap));
        Assert.True(semCap.GetProperty("full").GetBoolean());
        Assert.True(semCap.GetProperty("legend").GetProperty("tokenTypes").GetArrayLength() >= 15);

        var semRes = FindResponse(messages, 2);
        var dataArr = semRes.GetProperty("result").GetProperty("data");
        Assert.True(dataArr.GetArrayLength() >= 500 && dataArr.GetArrayLength() % 5 == 0);
    }

    // =========================================================================
    // 10. Context-Aware C# Nested Class, Dot-Chain, Template & CSS IntelliSense
    // =========================================================================

    [Fact]
    public void Completions_NestedClassMembersInheritanceDotChainsTemplateAndCss_AllResolveAccurately()
    {
        var repoRoot = FindRepoRoot();
        var sharedDir = Path.Combine(repoRoot, "samples", "WowUI.Demo.Shared");
        var bindingsPath = Path.Combine(sharedDir, "BindingsDemo.wowui");
        var bindingsSrc = File.ReadAllText(bindingsPath);
        var bindingsUri = new Uri(bindingsPath).AbsoluteUri;

        var lsp = new WowUiLanguageService();
        lsp.InitializeWorkspace(new Uri(sharedDir).AbsoluteUri);
        lsp.OpenDocument(bindingsUri, bindingsSrc, version: 1);

        // 1. EXACT user screenshot scenario: typing "Save" inside SaveFormViewModel.CanSave.set { ... }
        var anchor = "SaveCommand.NotifyCanExecuteChanged();";
        var editedSrc = bindingsSrc.Replace(anchor, anchor + "\n                Save", StringComparison.Ordinal);
        lsp.UpdateDocument(bindingsUri, editedSrc);

        var editedLines = editedSrc.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var saveLineIdx = Array.FindIndex(editedLines, l => l.Trim() == "Save");
        Assert.True(saveLineIdx > 0);
        var insideSetterItems = lsp.GetCompletions(bindingsUri, new LspPosition(saveLineIdx, editedLines[saveLineIdx].Length));

        Assert.Contains(insideSetterItems, c => c.Label == "SaveCommand" && c.Kind == 10);
        Assert.Contains(insideSetterItems, c => c.Label == "SaveExecutions" && c.Kind == 10);
        Assert.Contains(insideSetterItems, c => c.Label == "SaveFormViewModel" && c.Kind == 7);
        Assert.Contains(insideSetterItems, c => c.Label == "_canSave");
        Assert.Contains(insideSetterItems, c => c.Label == "Title");
        Assert.Contains(insideSetterItems, c => c.Label == "SetProperty");       // inherited from ObservableObject
        Assert.Contains(insideSetterItems, c => c.Label == "OnPropertyChanged"); // inherited from ObservableObject
        Assert.Contains(insideSetterItems, c => c.Label == "value");             // implicit setter parameter
        Assert.Contains(insideSetterItems, c => c.Label == "return" && c.Kind == 14);

        // 2. Dot completion on SaveCommand. inside SaveFormViewModel -> RelayCommand members ONLY
        var dotCmdSrc = bindingsSrc.Replace(anchor, "SaveCommand.", StringComparison.Ordinal);
        lsp.UpdateDocument(bindingsUri, dotCmdSrc);
        var dotCmdLines = dotCmdSrc.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var dotCmdLine = Array.FindIndex(dotCmdLines, l => l.Contains("SaveCommand.", StringComparison.Ordinal));
        var relayItems = lsp.GetCompletions(bindingsUri, new LspPosition(dotCmdLine, dotCmdLines[dotCmdLine].IndexOf("SaveCommand.", StringComparison.Ordinal) + "SaveCommand.".Length));
        Assert.Contains(relayItems, c => c.Label == "NotifyCanExecuteChanged");
        Assert.Contains(relayItems, c => c.Label == "CanExecute");
        Assert.Contains(relayItems, c => c.Label == "Execute");
        Assert.DoesNotContain(relayItems, c => c.Label == "OnMounted");

        // 3. Chained dot completion, generic unwrapping, method param `e.`, static `ColorRgba.`, and workspace `.cs` type!
        const string probeSrc = """
            @namespace WowUI.Demo.Shared
            @using WowUI.Mvvm
            @using WowUI.Reactive
            @using WowUI.Style
            @
            <script>
            public sealed class InnerVm : ObservableObject
            {
                public RelayCommand SaveCommand { get; }
                public void TestBase()
                {
                    base.
                }
            }
            public InnerVm Vm { get; } = new();
            public Signal<ColorRgba> BoxBg { get; } = new(ColorRgba.FromHex("#1677FF"));
            public ToolkitProfileViewModel Profile { get; } = new();
            public List<string> EventLog { get; } = new();
            public void OnClick(RoutedEvent e)
            {
                e.
                Vm.
                Vm.SaveCommand.
                BoxBg.Value.
                ColorRgba.
                EventLog.
                Profile.
            }
            </script>
            <template>
              @
              @if (BoxBg.)
              <Wow
              <input bind:value={Vm.} />
            </template>
            <style scoped lang="less">
            .btn:
            .card {
              display:
              &:
            }
            </style>
            """;
        const string probeUri = "file:///ProbeIntelliSense.wowui";
        lsp.OpenDocument(probeUri, probeSrc, version: 1);
        var pLines = probeSrc.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int LineOf(string needle) => Array.FindIndex(pLines, l => l.Contains(needle, StringComparison.Ordinal));

        // Top-level '@' -> only top-level directives
        var topAt = lsp.GetCompletions(probeUri, new LspPosition(4, 1));
        Assert.Contains(topAt, c => c.Label == "@namespace");
        Assert.DoesNotContain(topAt, c => c.Label == "@if");

        // `base.` inside InnerVm -> ObservableObject members
        var baseLine = LineOf("base.");
        var baseItems = lsp.GetCompletions(probeUri, new LspPosition(baseLine, pLines[baseLine].IndexOf("base.", StringComparison.Ordinal) + 5));
        Assert.Contains(baseItems, c => c.Label == "SetProperty");
        Assert.Contains(baseItems, c => c.Label == "OnPropertyChanged");

        // `e.` -> RoutedEvent parameter members
        var eLine = LineOf("    e.");
        var eItems = lsp.GetCompletions(probeUri, new LspPosition(eLine, pLines[eLine].IndexOf("e.", StringComparison.Ordinal) + 2));
        Assert.Contains(eItems, c => c.Label == "PointerX");
        Assert.Contains(eItems, c => c.Label == "StopPropagation");

        // `Vm.` -> InnerVm members
        var vmLine = LineOf("    Vm.");
        var vmItems = lsp.GetCompletions(probeUri, new LspPosition(vmLine, pLines[vmLine].IndexOf("Vm.", StringComparison.Ordinal) + 3));
        Assert.Contains(vmItems, c => c.Label == "SaveCommand");

        // `Vm.SaveCommand.` -> chained RelayCommand members
        var chainLine = LineOf("Vm.SaveCommand.");
        var chainItems = lsp.GetCompletions(probeUri, new LspPosition(chainLine, pLines[chainLine].IndexOf("Vm.SaveCommand.", StringComparison.Ordinal) + "Vm.SaveCommand.".Length));
        Assert.Contains(chainItems, c => c.Label == "NotifyCanExecuteChanged");

        // `BoxBg.Value.` -> generic T unwrapped to ColorRgba members
        var genericLine = LineOf("BoxBg.Value.");
        var genericItems = lsp.GetCompletions(probeUri, new LspPosition(genericLine, pLines[genericLine].IndexOf("BoxBg.Value.", StringComparison.Ordinal) + "BoxBg.Value.".Length));
        Assert.Contains(genericItems, c => c.Label == "WithAlpha");
        Assert.Contains(genericItems, c => c.Label == "Packed");

        // `ColorRgba.` -> static members
        var staticLine = LineOf("ColorRgba.");
        var staticItems = lsp.GetCompletions(probeUri, new LspPosition(staticLine, pLines[staticLine].IndexOf("ColorRgba.", StringComparison.Ordinal) + "ColorRgba.".Length));
        Assert.Contains(staticItems, c => c.Label == "FromHex");
        Assert.Contains(staticItems, c => c.Label == "White");

        // `EventLog.` -> List<string> members
        var listLine = LineOf("EventLog.");
        var listItems = lsp.GetCompletions(probeUri, new LspPosition(listLine, pLines[listLine].IndexOf("EventLog.", StringComparison.Ordinal) + "EventLog.".Length));
        Assert.Contains(listItems, c => c.Label == "Add");
        Assert.Contains(listItems, c => c.Label == "Count");

        // `Profile.` -> workspace .cs file ToolkitProfileViewModel.cs members!
        var csLine = LineOf("Profile.");
        var csItems = lsp.GetCompletions(probeUri, new LspPosition(csLine, pLines[csLine].IndexOf("Profile.", StringComparison.Ordinal) + "Profile.".Length));
        Assert.True(csItems.Count > 0, "Expected workspace .cs members for ToolkitProfileViewModel.");

        // Template `@` -> template control-flow directives only
        var tmplAtLine = LineOf("  @");
        var tmplAtItems = lsp.GetCompletions(probeUri, new LspPosition(tmplAtLine, 3));
        Assert.Contains(tmplAtItems, c => c.Label == "@if");
        Assert.DoesNotContain(tmplAtItems, c => c.Label == "@namespace");

        // Template `@if (BoxBg.)` -> C# Signal<ColorRgba> members (NOT @namespace directives!)
        var ifLine = LineOf("@if (BoxBg.)");
        var ifItems = lsp.GetCompletions(probeUri, new LspPosition(ifLine, pLines[ifLine].IndexOf("BoxBg.", StringComparison.Ordinal) + "BoxBg.".Length));
        Assert.Contains(ifItems, c => c.Label == "Value");
        Assert.Contains(ifItems, c => c.Label == "Peek");
        Assert.DoesNotContain(ifItems, c => c.Label == "@namespace");

        // Template `<Wow` -> InsertText must NOT include a second '<'
        var tagLine = LineOf("<Wow");
        var tagItems = lsp.GetCompletions(probeUri, new LspPosition(tagLine, pLines[tagLine].IndexOf("<Wow", StringComparison.Ordinal) + 4));
        Assert.Contains(tagItems, c => c.Label == "WowButton" && c.InsertText == "WowButton");

        // Template `bind:value={Vm.}` -> InnerVm members
        var bindLine = LineOf("bind:value={Vm.}");
        var bindItems = lsp.GetCompletions(probeUri, new LspPosition(bindLine, pLines[bindLine].IndexOf("Vm.", StringComparison.Ordinal) + 3));
        Assert.Contains(bindItems, c => c.Label == "SaveCommand");

        // CSS `.btn:` and `&:` -> pseudo-classes (NOT CSS properties), whereas `display:` -> CSS property values!
        var pseudoLine = LineOf(".btn:");
        var pseudoItems = lsp.GetCompletions(probeUri, new LspPosition(pseudoLine, pLines[pseudoLine].IndexOf(".btn:", StringComparison.Ordinal) + 5));
        Assert.Contains(pseudoItems, c => c.Label == "hover");
        Assert.Contains(pseudoItems, c => c.Label == "focus-visible");
        Assert.DoesNotContain(pseudoItems, c => c.Label == "padding");

        var ampPseudoLine = LineOf("&:");
        var ampItems = lsp.GetCompletions(probeUri, new LspPosition(ampPseudoLine, pLines[ampPseudoLine].IndexOf("&:", StringComparison.Ordinal) + 2));
        Assert.Contains(ampItems, c => c.Label == "hover");

        var dispLine = LineOf("display:");
        var dispItems = lsp.GetCompletions(probeUri, new LspPosition(dispLine, pLines[dispLine].IndexOf("display:", StringComparison.Ordinal) + 8));
        Assert.Contains(dispItems, c => c.Label == "flex");
        Assert.DoesNotContain(dispItems, c => c.Label == "hover");

        // Go-to-Definition & Hover on nested class member `SaveCommand` inside SaveFormViewModel.CanSave.set
        lsp.UpdateDocument(bindingsUri, bindingsSrc);
        var bLines = bindingsSrc.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var callLine = Array.FindIndex(bLines, l => l.Contains("SaveCommand.NotifyCanExecuteChanged", StringComparison.Ordinal));
        var callCol = bLines[callLine].IndexOf("SaveCommand", StringComparison.Ordinal) + 3;
        var defSaveCmd = lsp.GetDefinition(bindingsUri, new LspPosition(callLine, callCol));
        Assert.NotNull(defSaveCmd);
        Assert.Equal(38, defSaveCmd!.Range.Start.Line); // `public RelayCommand SaveCommand { get; }` (0-based line 38)
        var hoverSaveCmd = lsp.GetHover(bindingsUri, new LspPosition(callLine, callCol));
        Assert.NotNull(hoverSaveCmd);
        Assert.Contains("SaveFormViewModel", hoverSaveCmd!.Contents, StringComparison.Ordinal);
        Assert.Contains("RelayCommand", hoverSaveCmd.Contents, StringComparison.Ordinal);
    }

    private static List<(int Line, int Char, string Text, string Type)> DecodeSemanticTokens(string source, LspSemanticTokensResult result)
    {
        var lines = source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var data = result.Data;
        Assert.Equal(0, data.Length % 5);

        var decoded = new List<(int, int, string, string)>(data.Length / 5);
        var line = 0;
        var col = 0;
        var lastLine = -1;
        var lastEnd = -1;

        for (var i = 0; i < data.Length; i += 5)
        {
            var deltaLine = data[i];
            var deltaStart = data[i + 1];
            var length = data[i + 2];
            var typeIdx = data[i + 3];

            Assert.True(deltaLine >= 0);
            Assert.True(deltaStart >= 0);
            Assert.True(length > 0);
            Assert.InRange(typeIdx, 0, WowUiSemanticTokensProvider.TokenTypes.Count - 1);

            line += deltaLine;
            col = deltaLine == 0 ? col + deltaStart : deltaStart;

            Assert.True(line < lines.Length, $"Semantic token line {line} out of bounds ({lines.Length}).");
            Assert.True(col + length <= lines[line].Length, $"Semantic token ({line}:{col}+{length}) exceeds line length {lines[line].Length}.");
            if (line == lastLine)
            {
                Assert.True(col >= lastEnd, $"Overlapping semantic tokens on line {line}: {col} < {lastEnd}.");
            }
            lastLine = line;
            lastEnd = col + length;

            decoded.Add((line, col, lines[line].Substring(col, length), WowUiSemanticTokensProvider.TokenTypes[typeIdx]));
        }

        return decoded;
    }

    private static List<JsonElement> ParseFramedMessages(byte[] bytes)
    {
        var list = new List<JsonElement>();
        var pos = 0;
        while (pos < bytes.Length)
        {
            var headerEnd = FindHeaderEnd(bytes, pos);
            Assert.True(headerEnd >= 0, "Malformed LSP framing in response stream.");
            var header = Encoding.ASCII.GetString(bytes, pos, headerEnd - pos);
            var contentLen = 0;
            foreach (var line in header.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                {
                    contentLen = int.Parse(line.Substring("Content-Length:".Length).Trim(), System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            var bodyStart = headerEnd + 4;
            var bodyJson = Encoding.UTF8.GetString(bytes, bodyStart, contentLen);
            using var doc = JsonDocument.Parse(bodyJson);
            list.Add(doc.RootElement.Clone());
            pos = bodyStart + contentLen;
        }
        return list;
    }

    private static int FindHeaderEnd(byte[] bytes, int start)
    {
        for (var i = start; i + 3 < bytes.Length; i++)
        {
            if (bytes[i] == '\r' && bytes[i + 1] == '\n' && bytes[i + 2] == '\r' && bytes[i + 3] == '\n')
            {
                return i;
            }
        }
        return -1;
    }

    [Fact]
    public void LanguageServer_SkipsCrossTabReparseOnPrivateBodyEdits_AndIgnoresBuildDirWatchedFiles()
    {
        var lsp = new WowUiLanguageService();
        var childUri = "file:///C:/temp/perf-opt/ChildPill.wowui";
        var parentUri = "file:///C:/temp/perf-opt/ParentHost.wowui";

        var childSrc = """
@namespace Perf.Opt;
@component ChildPill(string Label = "Hi") {
    private int _clicks = 0;
    return (<div class="pill"><text>{Label}</text></div>);
}
""";
        var parentSrc = """
@namespace Perf.Opt;
@component ParentHost {
    return (<div><ChildPill Label="Hello" /></div>);
}
""";

        Assert.Empty(lsp.OpenDocument(childUri, childSrc, version: 1));
        Assert.Empty(lsp.OpenDocument(parentUri, parentSrc, version: 1));

        // 1. Private body edit inside ChildPill does NOT alter public contract -> RefreshAffectedOpenDocuments skips ParentHost
        var privateEdit = childSrc.Replace("private int _clicks = 0;", "private int _clicks = 42;", StringComparison.Ordinal);
        lsp.ApplyIncrementalChanges(childUri, [new LspTextDocumentContentChangeEvent(null, privateEdit)], version: 2);
        Assert.Empty(lsp.RefreshAffectedOpenDocuments(childUri));

        // 2. Public parameter edit inside ChildPill DOES alter public contract -> RefreshAffectedOpenDocuments refreshes ParentHost
        //    and immediately exposes the new parameter in completions
        var publicEdit = privateEdit.Replace(
            "@component ChildPill(string Label = \"Hi\")",
            "@component ChildPill(string Label = \"Hi\", bool Highlight = false)",
            StringComparison.Ordinal);
        lsp.ApplyIncrementalChanges(childUri, [new LspTextDocumentContentChangeEvent(null, publicEdit)], version: 3);
        var affected = lsp.RefreshAffectedOpenDocuments(childUri);
        Assert.Single(affected);
        Assert.Equal(parentUri, affected[0].Uri);

        // Position (2, 28) is immediately after the space in `<ChildPill |Label="Hello" />` (attribute completion zone).
        var parentCompletions = lsp.GetCompletions(parentUri, new LspPosition(2, 28));
        Assert.Contains(parentCompletions, c => c.Label == "Highlight");

        // 3. Watched file events under obj/ or bin/ are ignored without triggering any open-document reparses
        var buildNoise = lsp.HandleWatchedFilesChanged(
        [
            new LspFileEvent("file:///C:/temp/perf-opt/obj/Debug/net11.0/AssemblyInfo.cs", 2),
            new LspFileEvent("file:///C:/temp/perf-opt/bin/Debug/net11.0/Temp.cs", 2)
        ]);
        Assert.Empty(buildNoise);
    }

    [Fact]
    public void LanguageServer_IsolatesTransientVsDiffTempFiles_AndSupportsBorderBottomAndWhiteSpace()
    {
        var lsp = new WowUiLanguageService();
        var workspaceDir = Path.Combine(Path.GetTempPath(), "wowui-lsp-diff-ws-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspaceDir);
        try
        {
            const string switchSrc = """
                @namespace WowUI.AntDesign.Mobile;
                @component AdmSwitch(bool Checked = false) {
                  return (<button class="adm-switch"><text class="adm-switch-label">Off</text></button>);
                }
                <style scoped lang="css" token="AdmThemeToken">
                .adm-switch-label {
                  white-space: nowrap;
                  flex-shrink: 0;
                }
                </style>
                """;
            const string hostSrc = """
                @namespace WowUIMobileApp;
                @using WowUI.AntDesign.Mobile;
                <template>
                  <div class="setting-row"><AdmSwitch Checked={true} /></div>
                </template>
                <style scoped lang="less" token="AliasToken">
                .setting-row {
                  border-bottom: 1px solid {token.ColorBorderSecondary};
                }
                </style>
                """;

            var realSwitchPath = Path.Combine(workspaceDir, "AdmSwitch.wowui");
            var realHostPath = Path.Combine(workspaceDir, "MobileHomeView.wowui");
            File.WriteAllText(realSwitchPath, switchSrc);
            File.WriteAllText(realHostPath, hostSrc);

            lsp.InitializeWorkspace(new Uri(workspaceDir).AbsoluteUri);

            var realSwitchUri = new Uri(realSwitchPath).AbsoluteUri;
            var realHostUri = new Uri(realHostPath).AbsoluteUri;
            var vsTempDiffUri = new Uri(Path.Combine(Path.GetTempPath(), "vctmp27612_540534.AdmSwitch.00000000.wowui")).AbsoluteUri;
            const string gitDiffUri = "git:/G:/wow-ui/src/WowUI.AntDesign.Mobile/DataEntry/AdmSwitch.wowui";

            // Opening real workspace files must emit ZERO WOW011/WOW026/WOW027 diagnostics.
            var switchDiags = lsp.OpenDocument(realSwitchUri, switchSrc, version: 1);
            var hostDiags = lsp.OpenDocument(realHostUri, hostSrc, version: 1);
            Assert.DoesNotContain(switchDiags, d => d.Code is "WOW011" or "WOW026" or "WOW027");
            Assert.DoesNotContain(hostDiags, d => d.Code is "WOW011" or "WOW026" or "WOW027");

            // Opening VS vctmp*.00000000.wowui and git: diff snapshots alongside workspace files must NOT trigger WOW026 or WOW027!
            var tempDiffDiags = lsp.OpenDocument(vsTempDiffUri, switchSrc, version: 1);
            var gitDiffDiags = lsp.OpenDocument(gitDiffUri, switchSrc, version: 1);
            Assert.DoesNotContain(tempDiffDiags, d => d.Code is "WOW026" or "WOW027" or "WOW011");
            Assert.DoesNotContain(gitDiffDiags, d => d.Code is "WOW026" or "WOW027" or "WOW011");

            // Re-evaluating real files while diff snapshots are open must STILL have ZERO WOW026/WOW027.
            var realSwitchAfter = lsp.UpdateDocument(realSwitchUri, switchSrc);
            var realHostAfter = lsp.UpdateDocument(realHostUri, hostSrc);
            Assert.DoesNotContain(realSwitchAfter, d => d.Code is "WOW026" or "WOW027");
            Assert.DoesNotContain(realHostAfter, d => d.Code is "WOW026" or "WOW027");

            // Closing transient diff snapshots leaves real workspace component resolution intact.
            lsp.CloseDocument(vsTempDiffUri);
            lsp.CloseDocument(gitDiffUri);
            var realHostFinal = lsp.UpdateDocument(realHostUri, hostSrc);
            Assert.DoesNotContain(realHostFinal, d => d.Code is "WOW026" or "WOW027");
        }
        finally
        {
            try { Directory.Delete(workspaceDir, recursive: true); } catch { }
        }
    }

    private static JsonElement FindResponse(List<JsonElement> messages, int id)
    {
        foreach (var msg in messages)
        {
            if (msg.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number && idEl.GetInt32() == id)
            {
                return msg;
            }
        }
        throw new InvalidOperationException($"LSP response with id={id} was not received.");
    }
}

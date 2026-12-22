extern alias WowUiCompiler;

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using WowUI.AntDesign;
using WowUI.Compiler.Core;
using WowUI.Controls;
using WowUI.Core;
using WowUI.LanguageServer;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

using WowUiGeneratorSteps = WowUiCompiler::WowUI.Compiler.WowUiGeneratorSteps;
using WowUiInteropAnalyzer = WowUiCompiler::WowUI.Compiler.WowUiInteropAnalyzer;
using WowUiSourceGenerator = WowUiCompiler::WowUI.Compiler.WowUiSourceGenerator;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive test suite verifying C+D <c>@component</c> parsing &amp; code emission,
/// all <c>WOW021</c>–<c>WOW030</c> compiler &amp; semantic analyzer diagnostics,
/// Roslyn incremental generator caching isolation, and all 5 Proposal §6.1
/// no-build bidirectional design-time interop scenarios.
/// </summary>
public sealed class CompilerInteropAndDesignTimeTests
{
    private static readonly MetadataReference[] CoreReferences = BuildCoreMetadataReferences();

    private sealed class InMemoryAdditionalText(string path, string text) : AdditionalText
    {
        private readonly SourceText _sourceText = SourceText.From(text, Encoding.UTF8);

        public override string Path { get; } = path;

        public override SourceText? GetText(CancellationToken cancellationToken = default) => _sourceText;
    }

    private sealed class DictionaryAnalyzerConfigOptionsProvider(Dictionary<string, string> globalProps) : AnalyzerConfigOptionsProvider
    {
        private readonly DictionaryAnalyzerConfigOptions _global = new(globalProps);
        private readonly DictionaryAnalyzerConfigOptions _empty = new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        public override AnalyzerConfigOptions GlobalOptions => _global;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _empty;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _empty;
    }

    private sealed class DictionaryAnalyzerConfigOptions(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
            => values.TryGetValue(key, out value);
    }

    private sealed class InMemoryExternalFileResolver(
        string? projectRoot,
        Dictionary<string, string> filesByOriginalPath) : IWowUiExternalFileResolver
    {
        public string? ProjectRoot { get; } = projectRoot;

        public WowPathResolutionResult ResolvePath(string importingFilePath, string relativeImportPath)
            => WowUiPathResolver.ResolveAgainstKnownFiles(
                importingFilePath,
                relativeImportPath,
                ProjectRoot,
                filesByOriginalPath.Keys);

        public bool TryGetFileText(string normalizedPath, out string text)
        {
            foreach (var kv in filesByOriginalPath)
            {
                if (string.Equals(WowUiPathResolver.NormalizePath(kv.Key), normalizedPath, StringComparison.Ordinal))
                {
                    text = kv.Value;
                    return true;
                }
            }

            text = string.Empty;
            return false;
        }
    }

    private static MetadataReference[] BuildCoreMetadataReferences()
    {
        var trustedAssemblies = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);

        var refs = new List<MetadataReference>(trustedAssemblies.Length + 8);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var path in trustedAssemblies)
        {
            if (seen.Add(path) && File.Exists(path))
            {
                refs.Add(MetadataReference.CreateFromFile(path));
            }
        }

        Type[] anchorTypes =
        [
            typeof(NodeArena),
            typeof(ReactiveScheduler),
            typeof(AliasToken),
            typeof(LayoutStyleTable),
            typeof(DeclarativeComponent),
            typeof(AntButton)
        ];

        foreach (var t in anchorTypes)
        {
            var loc = t.Assembly.Location;
            if (!string.IsNullOrEmpty(loc) && seen.Add(loc) && File.Exists(loc))
            {
                refs.Add(MetadataReference.CreateFromFile(loc));
            }
        }

        return refs.ToArray();
    }

    private static CSharpParseOptions CreateParseOptions()
        => CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    private static CSharpCompilation CreateTestCompilation(params (string FileName, string Code)[] trees)
    {
        var parseOpts = CreateParseOptions();
        var syntaxTrees = new SyntaxTree[trees.Length];
        for (var i = 0; i < trees.Length; i++)
        {
            syntaxTrees[i] = CSharpSyntaxTree.ParseText(trees[i].Code, parseOpts, path: trees[i].FileName);
        }

        return CSharpCompilation.Create(
            assemblyName: "WowUiInteropTestAssembly",
            syntaxTrees: syntaxTrees,
            references: CoreReferences,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static CSharpGeneratorDriver CreateGeneratorDriver(
        AdditionalText[] additionalTexts,
        string? projectDir = null,
        bool trackSteps = false)
    {
        AnalyzerConfigOptionsProvider? optionsProvider = null;
        if (!string.IsNullOrEmpty(projectDir))
        {
            var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["build_property.ProjectDir"] = projectDir
            };
            optionsProvider = new DictionaryAnalyzerConfigOptionsProvider(props);
        }

        var driverOpts = new GeneratorDriverOptions(
            disabledOutputs: IncrementalGeneratorOutputKind.None,
            trackIncrementalGeneratorSteps: trackSteps);

        return CSharpGeneratorDriver.Create(
            generators: [new WowUiSourceGenerator().AsSourceGenerator()],
            additionalTexts: additionalTexts,
            parseOptions: CreateParseOptions(),
            optionsProvider: optionsProvider,
            driverOptions: driverOpts);
    }

    private static IncrementalStepRunReason[] GetStepReasons(GeneratorRunResult runResult, string stepName)
    {
        Assert.True(runResult.TrackedSteps.TryGetValue(stepName, out var steps), $"Tracked step '{stepName}' not found.");
        return steps
            .SelectMany(static s => s.Outputs)
            .Select(static o => o.Reason)
            .ToArray();
    }

    private static string ApplyLineEndings(string lfText, bool useCrlf)
        => useCrlf ? lfText.Replace("\n", "\r\n", StringComparison.Ordinal) : lfText;

    private static LspPosition FindPosition(string source, string needle, int offsetWithinNeedle = 0)
    {
        var idx = source.IndexOf(needle, StringComparison.Ordinal);
        Assert.True(idx >= 0, $"Could not find '{needle}' in test document.");
        var targetOffset = idx + offsetWithinNeedle;

        var line = 0;
        var col = 0;
        for (var i = 0; i < targetOffset && i < source.Length; i++)
        {
            if (source[i] == '\n')
            {
                line++;
                col = 0;
            }
            else if (source[i] != '\r')
            {
                col++;
            }
        }

        return new LspPosition(line, col);
    }

    private static int FindOneBasedLine(string source, string needle)
        => FindPosition(source, needle).Line + 1;

    // =========================================================================
    // 1. C+D Parser & Emitter Edge Cases (LF & CRLF)
    // =========================================================================

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ComponentDeclaration_MultilineAndGenericHeaders_ParseAndCompileAcrossLineEndings(bool useCrlf)
    {
        const string editorCardLf =
            "@namespace Market.Components;\n" +
            "@using System;\n" +
            "@using System.Threading.Tasks;\n" +
            "@using Market.Localization;\n" +
            "@using WowUI.Reactive;\n" +
            "\n" +
            "@component EditorCard(\n" +
            "    IReadOnlySignal<OwnerText> Copy,\n" +
            "    IReadOnlySignal<bool> Saving,\n" +
            "    Func<Task> OnSave,\n" +
            "    string FallbackTitle = \"Untitled\"\n" +
            ") {\n" +
            "    return (\n" +
            "        <div class=\"card\">\n" +
            "            <text>{Saving.Value ? Copy.Value.Saving : FallbackTitle}</text>\n" +
            "        </div>\n" +
            "    );\n" +
            "}\n";

        const string gridListLf =
            "@namespace Market.Components;\n" +
            "@using System.Collections.Generic;\n" +
            "\n" +
            "@component GridList<TItem>(\n" +
            "    IReadOnlyList<TItem> Items,\n" +
            "    string EmptyLabel = \"Empty\"\n" +
            ") where TItem : notnull {\n" +
            "    return (\n" +
            "        <div class=\"grid-list\">\n" +
            "            <text>{Items is { Count: > 0 } ? Items[0].ToString() : EmptyLabel}</text>\n" +
            "        </div>\n" +
            "    );\n" +
            "}\n";

        var editorSrc = ApplyLineEndings(editorCardLf, useCrlf);
        var gridSrc = ApplyLineEndings(gridListLf, useCrlf);

        var editorDoc = WowUiParser.Parse("C:/proj/Components/EditorCard.wowui", editorSrc);
        Assert.Empty(editorDoc.Diagnostics);
        Assert.Equal(WowComponentSyntaxKind.ComponentDeclaration, editorDoc.SyntaxKind);
        Assert.True(editorDoc.HasExplicitComponentName);
        Assert.Equal("EditorCard", editorDoc.ComponentName);
        Assert.Equal("EditorCard", editorSrc.Substring(editorDoc.ComponentNameSpan.StartOffset, editorDoc.ComponentNameSpan.Length));
        Assert.Equal(4, editorDoc.Params.Count);
        Assert.Equal("Copy", editorSrc.Substring(editorDoc.Params[0].NameSpan.StartOffset, editorDoc.Params[0].NameSpan.Length));
        Assert.Equal("IReadOnlySignal<OwnerText>", editorDoc.Params[0].TypeName);
        Assert.Equal("Saving", editorSrc.Substring(editorDoc.Params[1].NameSpan.StartOffset, editorDoc.Params[1].NameSpan.Length));
        Assert.Equal("OnSave", editorSrc.Substring(editorDoc.Params[2].NameSpan.StartOffset, editorDoc.Params[2].NameSpan.Length));
        Assert.Equal("\"Untitled\"", editorDoc.Params[3].DefaultExpression);

        var gridDoc = WowUiParser.Parse("C:/proj/Components/GridList.wowui", gridSrc);
        Assert.Empty(gridDoc.Diagnostics);
        Assert.Equal(WowComponentSyntaxKind.ComponentDeclaration, gridDoc.SyntaxKind);
        Assert.Equal("GridList", gridDoc.ComponentName);
        var tp = Assert.Single(gridDoc.TypeParams);
        Assert.Equal("TItem", tp.Name);
        Assert.Equal("where TItem : notnull", tp.ConstraintClause);
        Assert.Equal(2, gridDoc.Params.Count);

        const string ownerTextCs = """
            namespace Market.Localization;
            public sealed record OwnerText(string MyPlugins, string Description, string Save, string Saving);
            """;

        var comp = CreateTestCompilation(("OwnerText.cs", ownerTextCs));
        GeneratorDriver driver = CreateGeneratorDriver(
        [
            new InMemoryAdditionalText("C:/proj/Components/EditorCard.wowui", editorSrc),
            new InMemoryAdditionalText("C:/proj/Components/GridList.wowui", gridSrc)
        ]);

        _ = driver.RunGeneratorsAndUpdateCompilation(comp, out var outComp, out var genDiags);
        Assert.Empty(genDiags);
        Assert.Empty(outComp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var gridSymbol = outComp.GetTypeByMetadataName("Market.Components.GridList`1");
        Assert.NotNull(gridSymbol);
        Assert.True(gridSymbol!.TypeParameters[0].HasNotNullConstraint);
        Assert.NotNull(outComp.GetTypeByMetadataName("Market.Components.GridListStyles"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ComponentDeclaration_NestedReturnInMembersStringsCommentsAndTemplateParens_NeverTerminatesEarly(bool useCrlf)
    {
        const string sourceLf =
            "@namespace Market.Pages.Owner;\n" +
            "@using System;\n" +
            "@using WowUI.Reactive;\n" +
            "\n" +
            "@component OwnerPage(IReadOnlySignal<int> Count) {\n" +
            "    private const string Regular = \"return (<div />);\";\n" +
            "    private const string Verbatim = @\"return (<div />);\";\n" +
            "    private const string RawLiteral = \"\"\"return (<div />);\"\"\";\n" +
            "    // return (<div />);\n" +
            "    /* return (<div />); */\n" +
            "    private readonly Func<int, int> _doubler = x => { return x * 2; };\n" +
            "\n" +
            "    private string FormatSummary(int n)\n" +
            "    {\n" +
            "        if (n <= 0) return \"none\";\n" +
            "        return $\"val={_doubler(n)} ({Regular.Length + Verbatim.Length + RawLiteral.Length})\";\n" +
            "    }\n" +
            "\n" +
            "    return (\n" +
            "        <div class=\"owner-box\">\n" +
            "            <text>Count: (Double: {Count.Value * 2})</text>\n" +
            "            <text>Summary: {FormatSummary(Count.Value)} (ok) }</text>\n" +
            "        </div>\n" +
            "    );\n" +
            "}\n";

        var source = ApplyLineEndings(sourceLf, useCrlf);

        // File is named index.wowui, yet explicit export MUST be OwnerPage, not index!
        var doc = WowUiParser.Parse("C:/proj/pages/owner/index.wowui", source);
        Assert.Empty(doc.Diagnostics);
        Assert.Equal("OwnerPage", doc.ComponentName);
        Assert.True(doc.HasExplicitComponentName);
        Assert.Contains("FormatSummary", doc.ScriptCode, StringComparison.Ordinal);
        Assert.Contains("RawLiteral", doc.ScriptCode, StringComparison.Ordinal);
        Assert.NotNull(doc.TemplateRoot);
        Assert.Equal("div", doc.TemplateRoot!.Tag);
        Assert.Equal(2, doc.TemplateRoot.Children.Count);
        Assert.Equal("Count: (Double: {Count.Value * 2})", doc.TemplateRoot.Children[0].TextContent);

        var comp = CreateTestCompilation(("Marker.cs", "namespace Market.Pages.Owner { public static class Marker {} }"));
        GeneratorDriver driver = CreateGeneratorDriver([new InMemoryAdditionalText("C:/proj/pages/owner/index.wowui", source)]);
        _ = driver.RunGeneratorsAndUpdateCompilation(comp, out var outComp, out var genDiags);

        Assert.Empty(genDiags);
        Assert.Empty(outComp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.NotNull(outComp.GetTypeByMetadataName("Market.Pages.Owner.OwnerPage"));
        Assert.Null(outComp.GetTypeByMetadataName("Market.Pages.Owner.index"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ComponentDeclaration_ExternalStylesLineDirectivesTokenContextAndLessIsolation_WorkAcrossLineEndings(bool useCrlf)
    {
        const string fieldsCssLf =
            ".note {\n" +
            "    height: 40px;\n" +
            "    border-radius: 6px;\n" +
            "}\n";

        const string indexLessLf =
            "@pad: {token.PaddingSM};\n" +
            ".note {\n" +
            "    padding: @pad;\n" +
            "    color: {token.ColorText};\n" +
            "    background: {token.ColorBgContainer};\n" +
            "}\n";

        const string externalOnlyWowuiLf =
            "@namespace Market.Pages.Owner;\n" +
            "@import \"../../styles/fields.css\";\n" +
            "@import \"./index.less\";\n" +
            "\n" +
            "@component ExternalOnlyPage {\n" +
            "    return (\n" +
            "        <div class=\"note\"><text>External</text></div>\n" +
            "    );\n" +
            "}\n";

        var fieldsCss = ApplyLineEndings(fieldsCssLf, useCrlf);
        var indexLess = ApplyLineEndings(indexLessLf, useCrlf);
        var externalOnlyWowui = ApplyLineEndings(externalOnlyWowuiLf, useCrlf);

        const string ownerPath = "C:/proj/pages/owner/index.wowui";
        const string fieldsPath = "C:/proj/styles/fields.css";
        const string indexLessPath = "C:/proj/pages/owner/index.less";

        var resolver = new InMemoryExternalFileResolver(
            "C:/proj",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [fieldsPath] = fieldsCss,
                [indexLessPath] = indexLess
            });

        var doc = WowUiParser.Parse(ownerPath, externalOnlyWowui, resolver);
        Assert.Empty(doc.Diagnostics);
        Assert.True(doc.StyleScoped);
        Assert.Equal("AliasToken", doc.StyleTokenType);
        Assert.Equal(2, doc.StyleSources.Count);
        Assert.Equal(WowStyleSourceKind.External, doc.StyleSources[0].Kind);
        Assert.Equal("css", doc.StyleSources[0].Lang);
        Assert.Equal(WowStyleSourceKind.External, doc.StyleSources[1].Kind);
        Assert.Equal("less", doc.StyleSources[1].Lang);

        // Verify emitted C# contains exact #line directive pointing to external index.less AND .FromSource metadata!
        var emitted = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains($"\"{indexLessPath}\"", emitted, StringComparison.Ordinal);
        Assert.Contains($"#line (4, 13) - (4, 28) 12 \"{indexLessPath}\"", emitted, StringComparison.Ordinal);
        Assert.Contains($".FromSource(\"{fieldsPath}\", 1)", emitted, StringComparison.Ordinal);
        Assert.Contains($".FromSource(\"{indexLessPath}\", 2)", emitted, StringComparison.Ordinal);
        Assert.Contains("public partial class ExternalOnlyPage", emitted, StringComparison.Ordinal);

        // 2. Empty <style scoped token="CardToken"></style> applies CardToken to ALL external CSS/LESS sources!
        const string cardCssLf =
            ".card-root {\n" +
            "    padding: {token.BodyPadding};\n" +
            "    border-radius: {token.BorderRadiusLG};\n" +
            "}\n";

        const string cardLessLf =
            "@hdr: {token.HeaderBg};\n" +
            ".card-root {\n" +
            "    background: @hdr;\n" +
            "}\n" +
            ".card-title {\n" +
            "    color: {token.ExtraColor};\n" +
            "}\n";

        const string cardWowuiLf =
            "@namespace Market.Cards;\n" +
            "@using WowUI.AntDesign;\n" +
            "@import \"./card-base.css\";\n" +
            "@import \"./card-theme.less\";\n" +
            "\n" +
            "@component TokenCard {\n" +
            "    return (\n" +
            "        <div class=\"card-root\"><text class=\"card-title\">Title</text></div>\n" +
            "    );\n" +
            "}\n" +
            "\n" +
            "<style scoped token=\"CardToken\"></style>\n";

        var comp = CreateTestCompilation(("Seed.cs", "namespace Market.Cards { public static class Marker {} }"));
        GeneratorDriver driver = CreateGeneratorDriver(
            [
                new InMemoryAdditionalText(ownerPath, externalOnlyWowui),
                new InMemoryAdditionalText(fieldsPath, fieldsCss),
                new InMemoryAdditionalText(indexLessPath, indexLess),
                new InMemoryAdditionalText("C:/proj/cards/TokenCard.wowui", ApplyLineEndings(cardWowuiLf, useCrlf)),
                new InMemoryAdditionalText("C:/proj/cards/card-base.css", ApplyLineEndings(cardCssLf, useCrlf)),
                new InMemoryAdditionalText("C:/proj/cards/card-theme.less", ApplyLineEndings(cardLessLf, useCrlf))
            ],
            projectDir: "C:/proj");

        _ = driver.RunGeneratorsAndUpdateCompilation(comp, out var outComp, out var genDiags);
        Assert.Empty(genDiags);
        Assert.Empty(outComp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var tokenCardType = outComp.GetTypeByMetadataName("Market.Cards.TokenCard");
        Assert.NotNull(tokenCardType);
        var genStylesMethod = Assert.Single(tokenCardType!.GetMembers("GenerateStyles").OfType<IMethodSymbol>());
        Assert.Equal("CardToken", genStylesMethod.Parameters[0].Type.Name);

        // 3. LESS variables MUST NOT leak across separately imported .less files (WOW012 reported with external FilePath!)
        const string varsLessLf = "@brand: #1677FF;\n.a { color: @brand; }\n";
        const string consumerLessLf = ".b {\n    color: @brand;\n}\n";
        const string leakWowuiLf =
            "@namespace Market.Leak;\n" +
            "@import \"./vars.less\";\n" +
            "@import \"./consumer.less\";\n" +
            "@component LeakCheck {\n" +
            "    return (<div class=\"b\" />);\n" +
            "}\n";

        GeneratorDriver leakDriver = CreateGeneratorDriver(
            [
                new InMemoryAdditionalText("C:/proj/leak/LeakCheck.wowui", ApplyLineEndings(leakWowuiLf, useCrlf)),
                new InMemoryAdditionalText("C:/proj/leak/vars.less", ApplyLineEndings(varsLessLf, useCrlf)),
                new InMemoryAdditionalText("C:/proj/leak/consumer.less", ApplyLineEndings(consumerLessLf, useCrlf))
            ],
            projectDir: "C:/proj");

        leakDriver = leakDriver.RunGenerators(comp);
        var leakDiags = leakDriver.GetRunResult().Diagnostics;
        var wow012 = Assert.Single(leakDiags, d => d.Id == "WOW012");
        Assert.Equal(DiagnosticSeverity.Error, wow012.Severity);
        Assert.Equal("C:/proj/leak/consumer.less", wow012.Location.GetLineSpan().Path);
        Assert.Equal(1, wow012.Location.GetLineSpan().StartLinePosition.Line); // 0-based line 1 -> line 2 in consumer.less
    }

    [Fact]
    public void CodeBehindPartialClass_BindValueSignalAndOneWayInpc_GeneratesZeroUnnecessaryInpcForSignals()
    {
        const string signalOnlyWowui = """
            @namespace Market.CodeBehind;

            @component SignalForm {
                return (
                    <div class="form">
                        <input class="direct" bind:value={Txt} />
                        <input class="dotted" bind:value={Txt.Value} />
                    </div>
                );
            }
            """;

        const string signalOnlyCodeBehind = """
            using WowUI.Reactive;

            namespace Market.CodeBehind;

            public partial class SignalForm
            {
                private readonly Signal<string> Txt = new("draft");
            }
            """;

        const string mixedWowui = """
            @namespace Market.CodeBehind;

            @component MixedForm {
                return (
                    <div class="form">
                        <text class="heading">{Vm.Title}</text>
                        <input class="note" bind:value={Txt} />
                        <input class="note-dot" bind:value={Txt.Value} />
                    </div>
                );
            }
            """;

        const string mixedCodeBehind = """
            using System.ComponentModel;
            using WowUI.Reactive;

            namespace Market.CodeBehind;

            public sealed class FormVm : INotifyPropertyChanged
            {
                private string _title = "Hello";
                public event PropertyChangedEventHandler? PropertyChanged;
                public string Title
                {
                    get => _title;
                    set
                    {
                        _title = value;
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
                    }
                }
            }

            public partial class MixedForm
            {
                private readonly Signal<string> Txt = new("hello");
                private readonly FormVm Vm = new();
            }
            """;

        var comp = CreateTestCompilation(
            ("C:/proj/SignalForm.wowui.cs", signalOnlyCodeBehind),
            ("C:/proj/MixedForm.wowui.cs", mixedCodeBehind));

        GeneratorDriver driver = CreateGeneratorDriver(
        [
            new InMemoryAdditionalText("C:/proj/SignalForm.wowui", signalOnlyWowui),
            new InMemoryAdditionalText("C:/proj/MixedForm.wowui", mixedWowui)
        ]);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out var outComp, out var genDiags);
        Assert.Empty(genDiags);
        Assert.Empty(outComp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var runResult = driver.GetRunResult().Results[0];
        var signalGen = Assert.Single(runResult.GeneratedSources, s => s.HintName.Contains("SignalForm", StringComparison.Ordinal)).SourceText.ToString();
        var mixedGen = Assert.Single(runResult.GeneratedSources, s => s.HintName.Contains("MixedForm", StringComparison.Ordinal)).SourceText.ToString();

        // Pure Signal code-behind: both bind:value={Txt} and bind:value={Txt.Value} bind directly to Txt.Value with ZERO watchInpc!
        Assert.Contains("return Txt.Value;", signalGen, StringComparison.Ordinal);
        Assert.Contains("Txt.Value = __bv;", signalGen, StringComparison.Ordinal);
        Assert.DoesNotContain("watchInpc:", signalGen, StringComparison.Ordinal);
        Assert.DoesNotContain(".Watch(Txt", signalGen, StringComparison.Ordinal);

        // Mixed code-behind: {Vm.Title} generates __InpcObserver watching Vm.Title, while Txt still avoids watchInpc!
        Assert.Contains("Watch(Vm, \"Title\")", mixedGen, StringComparison.Ordinal);
        Assert.DoesNotContain("watchInpc:", mixedGen, StringComparison.Ordinal);
        Assert.DoesNotContain(".Watch(Txt", mixedGen, StringComparison.Ordinal);
    }

    // =========================================================================
    // 2. All New Diagnostic Codes (WOW021 – WOW030)
    // =========================================================================

    [Fact]
    public void Diagnostics_WOW021_MissingImportedComponentOrStyle_ReportsErrorsWithNoGlobalFallback()
    {
        const string globalPageShell = """
            @namespace Market.Components;
            @component PageShell(string Title) {
                return (<div class="global-shell"><text>{Title}</text><slot /></div>);
            }
            """;

        const string consumerWowui = """
            @namespace Market.Pages.Owner;
            @import "./missing/PageShell.wowui";
            @import "./missing/styles.css";

            @component MissingImportPage {
                return (
                    <PageShell Title="Hi" />
                );
            }
            """;

        var comp = CreateTestCompilation(("Seed.cs", "namespace Market.Pages.Owner { public static class Seed {} }"));
        GeneratorDriver driver = CreateGeneratorDriver(
            [
                new InMemoryAdditionalText("C:/proj/Components/PageShell.wowui", globalPageShell),
                new InMemoryAdditionalText("C:/proj/pages/owner/index.wowui", consumerWowui)
            ],
            projectDir: "C:/proj");

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out var outComp, out var genDiags);
        var result = driver.GetRunResult();

        var wow021 = genDiags.Where(d => d.Id == "WOW021").ToList();
        Assert.Equal(2, wow021.Count);
        Assert.All(wow021, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
        Assert.Contains(wow021, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("PageShell.wowui", StringComparison.Ordinal));
        Assert.Contains(wow021, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("styles.css", StringComparison.Ordinal));

        // Emitted source MUST NOT synthesize an alias falling back to Market.Components.PageShell,
        // and Roslyn must NOT resolve PageShell to the global same-named component!
        var consumerGen = Assert.Single(result.Results[0].GeneratedSources, s => s.HintName.Contains("MissingImportPage", StringComparison.Ordinal)).SourceText.ToString();
        Assert.DoesNotContain("using PageShell = global::Market.Components.PageShell;", consumerGen, StringComparison.Ordinal);
        Assert.Contains(outComp.GetDiagnostics(), d => d.Id == "CS0246" && d.GetMessage(CultureInfo.InvariantCulture).Contains("PageShell", StringComparison.Ordinal));

        // LSP must likewise NOT fall back to the global same-named component when the path import failed!
        var lsp = new WowUiLanguageService();
        lsp.OpenDocument("file:///C:/proj/Components/PageShell.wowui", globalPageShell);
        var lspDiags = lsp.OpenDocument("file:///C:/proj/pages/owner/index.wowui", consumerWowui);
        Assert.Equal(2, lspDiags.Count(d => d.Code == "WOW021"));

        var defOnFailedTag = lsp.GetDefinition(
            "file:///C:/proj/pages/owner/index.wowui",
            FindPosition(consumerWowui, "<PageShell", offsetWithinNeedle: 3));
        Assert.Null(defOnFailedTag);
    }

    [Fact]
    public void Diagnostics_WOW022_ProjectRootEscapeAbsolutePathAndRemoteUrl_ReportsErrors()
    {
        const string badImportsWowui = """
            @namespace Market.Pages.Owner;
            @import "../../../secret.css";
            @import "https://example.com/a.css";
            @import "C:/outside/other.css";

            @component EscapeCheck {
                return (<div />);
            }
            """;

        var comp = CreateTestCompilation(("Seed.cs", "namespace Market.Pages.Owner { public static class Seed {} }"));
        GeneratorDriver driver = CreateGeneratorDriver(
            [new InMemoryAdditionalText("C:/proj/pages/owner/index.wowui", badImportsWowui)],
            projectDir: "C:/proj");

        driver = driver.RunGenerators(comp);
        var wow022 = driver.GetRunResult().Diagnostics.Where(d => d.Id == "WOW022").ToList();

        Assert.Equal(3, wow022.Count);
        Assert.All(wow022, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
        Assert.Contains(wow022, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("../../../secret.css", StringComparison.Ordinal));
        Assert.Contains(wow022, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("https://example.com/a.css", StringComparison.Ordinal));
        Assert.Contains(wow022, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("C:/outside/other.css", StringComparison.Ordinal));
    }

    [Fact]
    public void Diagnostics_WOW023_ImportPathCaseMismatch_ReportsActualPath()
    {
        const string indexLess = ".note { height: 36px; }\n";
        const string ownerWowui = """
            @namespace Market.Pages.Owner;
            @import "./Index.less";

            @component CaseMismatchPage {
                return (<div class="note" />);
            }
            """;

        var comp = CreateTestCompilation(("Seed.cs", "namespace Market.Pages.Owner { public static class Seed {} }"));
        GeneratorDriver driver = CreateGeneratorDriver(
            [
                new InMemoryAdditionalText("C:/proj/pages/owner/index.wowui", ownerWowui),
                new InMemoryAdditionalText("C:/proj/pages/owner/index.less", indexLess)
            ],
            projectDir: "C:/proj");

        driver = driver.RunGenerators(comp);
        var wow023 = Assert.Single(driver.GetRunResult().Diagnostics, d => d.Id == "WOW023");
        Assert.Equal(DiagnosticSeverity.Error, wow023.Severity);
        Assert.Contains("index.less", wow023.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.Equal("C:/proj/pages/owner/index.wowui", wow023.Location.GetLineSpan().Path);
    }

    [Fact]
    public void Diagnostics_WOW024_DuplicateExternalStyleImport_ReportsWarning()
    {
        const string indexLess = ".note { height: 36px; }\n";
        const string ownerWowui = """
            @namespace Market.Pages.Owner;
            @import "./index.less";
            @import "../owner/index.less";

            @component DupStylePage {
                return (<div class="note" />);
            }
            """;

        var comp = CreateTestCompilation(("Seed.cs", "namespace Market.Pages.Owner { public static class Seed {} }"));
        GeneratorDriver driver = CreateGeneratorDriver(
            [
                new InMemoryAdditionalText("C:/proj/pages/owner/index.wowui", ownerWowui),
                new InMemoryAdditionalText("C:/proj/pages/owner/index.less", indexLess)
            ],
            projectDir: "C:/proj");

        _ = driver.RunGeneratorsAndUpdateCompilation(comp, out var outComp, out var genDiags);
        var wow024 = Assert.Single(genDiags, d => d.Id == "WOW024");
        Assert.Equal(DiagnosticSeverity.Warning, wow024.Severity);
        Assert.Empty(outComp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void Diagnostics_WOW025_CSharpFileImportStyleAliasAndRecursiveCssLessImport_ReportErrors()
    {
        const string cssWithRecursiveImport = """
            @import "./other.css";
            .box { height: 24px; }
            """;

        const string lessWithUnsupportedImport = """
            @import "./not-a-style.cs";
            .box { width: 100px; }
            """;

        const string ownerWowui = """
            @namespace Market.Pages.Owner;
            @import "./Helper.cs";
            @import "./Generated.g.cs";
            @import S = "./a.css";
            @import "./a.css";
            @import "./b.less";

            @component BadStyleImportsPage {
                return (<div class="box" />);
            }
            """;

        var comp = CreateTestCompilation(("Seed.cs", "namespace Market.Pages.Owner { public static class Seed {} }"));
        GeneratorDriver driver = CreateGeneratorDriver(
            [
                new InMemoryAdditionalText("C:/proj/pages/owner/index.wowui", ownerWowui),
                new InMemoryAdditionalText("C:/proj/pages/owner/a.css", cssWithRecursiveImport),
                new InMemoryAdditionalText("C:/proj/pages/owner/b.less", lessWithUnsupportedImport)
            ],
            projectDir: "C:/proj");

        driver = driver.RunGenerators(comp);
        var wow025 = driver.GetRunResult().Diagnostics.Where(d => d.Id == "WOW025").ToList();

        // 5 errors: .cs, .g.cs, alias on .css, recursive @import inside a.css, recursive @import inside b.less
        Assert.Equal(5, wow025.Count);
        Assert.All(wow025, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
        Assert.Contains(wow025, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("Helper.cs", StringComparison.Ordinal));
        Assert.Contains(wow025, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("Generated.g.cs", StringComparison.Ordinal));
        Assert.Contains(wow025, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("Aliases are not supported", StringComparison.Ordinal));
        Assert.Contains(wow025, d => d.Location.GetLineSpan().Path == "C:/proj/pages/owner/a.css");
        Assert.Contains(wow025, d => d.Location.GetLineSpan().Path == "C:/proj/pages/owner/b.less");
    }

    [Fact]
    public void Diagnostics_WOW026_DuplicateComponentExportInSameNamespace_ReportsError()
    {
        const string pageA = """
            @namespace Market.Pages;
            @component SharedPage {
                return (<div class="a" />);
            }
            """;

        const string pageB = """
            @namespace Market.Pages;
            @component SharedPage {
                return (<div class="b" />);
            }
            """;

        var comp = CreateTestCompilation(("Seed.cs", "namespace Market.Pages { public static class Seed {} }"));
        GeneratorDriver driver = CreateGeneratorDriver(
            [
                new InMemoryAdditionalText("C:/proj/pages/a/index.wowui", pageA),
                new InMemoryAdditionalText("C:/proj/pages/b/index.wowui", pageB)
            ],
            projectDir: "C:/proj");

        driver = driver.RunGenerators(comp);
        var result = driver.GetRunResult();
        var wow026 = result.Diagnostics.Where(d => d.Id == "WOW026").ToList();

        Assert.Equal(2, wow026.Count);
        Assert.All(wow026, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
        // Secondary duplicate must not emit a colliding duplicate C# class!
        Assert.Single(result.GeneratedTrees);
    }

    [Fact]
    public void Diagnostics_WOW027_AmbiguousComponentImportCollision_ReportsError()
    {
        const string cardA = """
            @namespace Market.AreaA;
            @component InfoCard {
                return (<div class="a" />);
            }
            """;

        const string cardB = """
            @namespace Market.AreaB;
            @component InfoCard {
                return (<div class="b" />);
            }
            """;

        const string consumer = """
            @namespace Market.Pages;
            @using AliasCard = Market.AreaA.InfoCard;
            @import "./a/InfoCard.wowui";
            @import "./b/InfoCard.wowui";
            @import AliasCard = "./b/InfoCard.wowui";

            @component CollisionHost {
                return (<div />);
            }
            """;

        var comp = CreateTestCompilation(("Seed.cs", "namespace Market.Pages { public static class Seed {} }"));
        GeneratorDriver driver = CreateGeneratorDriver(
            [
                new InMemoryAdditionalText("C:/proj/pages/a/InfoCard.wowui", cardA),
                new InMemoryAdditionalText("C:/proj/pages/b/InfoCard.wowui", cardB),
                new InMemoryAdditionalText("C:/proj/pages/CollisionHost.wowui", consumer)
            ],
            projectDir: "C:/proj");

        driver = driver.RunGenerators(comp);
        var wow027 = driver.GetRunResult().Diagnostics.Where(d => d.Id == "WOW027").ToList();

        Assert.Equal(2, wow027.Count);
        Assert.All(wow027, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
        Assert.Contains(wow027, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("InfoCard", StringComparison.Ordinal));
        Assert.Contains(wow027, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("AliasCard", StringComparison.Ordinal));
    }

    [Fact]
    public void Diagnostics_WOW028_InvalidComponentDeclarationForms_ReportErrors()
    {
        (string CaseName, string Source)[] invalidCases =
        [
            (
                "MultipleComponents",
                """
                @namespace Market.Invalid;
                @component First { return (<div />); }
                @component Second { return (<div />); }
                """
            ),
            (
                "MixWithTemplate",
                """
                @namespace Market.Invalid;
                @component Mixed { return (<div />); }
                <template><div /></template>
                """
            ),
            (
                "MixWithScript",
                """
                @namespace Market.Invalid;
                @component Mixed { return (<div />); }
                <script>private int _x;</script>
                """
            ),
            (
                "DisallowedTopLevelIfStatement",
                """
                @namespace Market.Invalid;
                @component BadStmt {
                    if (true) { }
                    return (<div />);
                }
                """
            ),
            (
                "TrailingStatementAfterReturn",
                """
                @namespace Market.Invalid;
                @component TrailingStmt {
                    return (<div />);
                    private int _after = 1;
                }
                """
            ),
            (
                "MissingReturn",
                """
                @namespace Market.Invalid;
                @component NoReturn {
                    private int _count = 0;
                }
                """
            ),
            (
                "MultipleRootsInReturn",
                """
                @namespace Market.Invalid;
                @component MultiRoot {
                    return (
                        <div />
                        <div />
                    );
                }
                """
            )
        ];

        foreach (var (caseName, src) in invalidCases)
        {
            var doc = WowUiParser.Parse($"C:/proj/{caseName}.wowui", src);
            Assert.Contains(
                doc.Diagnostics,
                d => d.Code == "WOW028" && d.Severity == WowDiagnosticSeverity.Error);
        }
    }

    [Fact]
    public async Task Diagnostics_WOW029_DuplicateEventAttributesAndAsyncDelegateOnSyncEvent_ReportErrorsMappedToWowUi()
    {
        // Part A: Parser rejects duplicate onClick + OnClick on a custom component with WOW029
        const string dupEventSource = """
            @namespace Market.Events;
            @using WowUI.AntDesign;

            @component DupEventCard {
                private void HandleClick() { }
                return (
                    <AntButton onClick={HandleClick} OnClick={HandleClick} />
                );
            }
            """;

        var dupDoc = WowUiParser.Parse("C:/proj/pages/DupEventCard.wowui", dupEventSource);
        var dupDiag = Assert.Single(dupDoc.Diagnostics, d => d.Code == "WOW029");
        Assert.Equal(WowDiagnosticSeverity.Error, dupDiag.Severity);

        // Part B: Roslyn WowUiInteropAnalyzer catches Func<Task>, async () => ..., discarded Task, and Task method group
        // assigned to synchronous Action? (AntButton.OnClick), mapped straight back to .wowui via #line!
        const string asyncOnSyncSource =
            "@namespace Market.Events;\n" +
            "@using System;\n" +
            "@using System.Threading.Tasks;\n" +
            "@using WowUI.AntDesign;\n" +
            "@using WowUI.Core;\n" +
            "\n" +
            "@component ActionBar {\n" +
            "    private Func<Task> SaveHandler => SaveAsync;\n" +
            "    private Task SaveAsync() => Task.CompletedTask;\n" +
            "    private void HandleSync() { }\n" +
            "\n" +
            "    return (\n" +
            "        <div class=\"bar\">\n" +
            "            <AntButton OnClick={SaveHandler} />\n" +
            "            <AntButton OnClick={async () => await SaveAsync()} />\n" +
            "            <AntButton OnClick={() => SaveAsync()} />\n" +
            "            <AntButton OnClick={SaveAsync} />\n" +
            "            <AntButton OnClick={HandleSync} />\n" +
            "            <AntButton OnClick={() => UiAsyncRuntime.RunFireAndForget(SaveAsync)} />\n" +
            "        </div>\n" +
            "    );\n" +
            "}\n";

        const string actionBarPath = "C:/proj/pages/owner/ActionBar.wowui";
        var comp = CreateTestCompilation(("Seed.cs", "namespace Market.Events { public static class Marker {} }"));
        GeneratorDriver driver = CreateGeneratorDriver([new InMemoryAdditionalText(actionBarPath, asyncOnSyncSource)]);
        _ = driver.RunGeneratorsAndUpdateCompilation(comp, out var outComp, out var genDiags);
        Assert.Empty(genDiags);

        var withAnalyzers = outComp.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new WowUiInteropAnalyzer()));
        var analyzerDiags = await withAnalyzers.GetAnalyzerDiagnosticsAsync();

        var wow029 = analyzerDiags.Where(d => d.Id == "WOW029").ToList();
        var expectedLines = new[]
        {
            FindOneBasedLine(asyncOnSyncSource, "OnClick={SaveHandler}"),
            FindOneBasedLine(asyncOnSyncSource, "OnClick={async () => await SaveAsync()}"),
            FindOneBasedLine(asyncOnSyncSource, "OnClick={() => SaveAsync()}"),
            FindOneBasedLine(asyncOnSyncSource, "OnClick={SaveAsync}")
        };
        var actualLines = wow029
            .Select(d => d.Location.GetMappedLineSpan().StartLinePosition.Line + 1)
            .OrderBy(static l => l)
            .ToArray();
        Assert.Equal(expectedLines, actualLines);
        Assert.Equal(4, wow029.Count);
        Assert.All(wow029, d =>
        {
            Assert.Equal(DiagnosticSeverity.Error, d.Severity);
            var mapped = d.Location.GetMappedLineSpan();
            Assert.True(mapped.IsValid);
            Assert.Equal(actionBarPath, mapped.Path);
        });
    }

    [Fact]
    public void Diagnostics_WOW030_UnknownNamedSlotOnPathImportedComponent_ReportsWarning()
    {
        const string pageShell = """
            @namespace Market.Pages.Owner.Components;

            @component PageShell(string Title) {
                return (
                    <div class="page">
                        <div class="toolbar">
                            <text>{Title}</text>
                            <slot name="extra" />
                        </div>
                        <slot />
                    </div>
                );
            }
            """;

        const string ownerPage = """
            @namespace Market.Pages.Owner;
            @import "./components/PageShell.wowui";

            @component SlotHost {
                return (
                    <PageShell Title="Owner">
                        <button slot="extra">Save</button>
                        <button slot="missing">Oops</button>
                        <text>Default body</text>
                    </PageShell>
                );
            }
            """;

        var comp = CreateTestCompilation(("Seed.cs", "namespace Market.Pages.Owner { public static class Seed {} }"));
        GeneratorDriver driver = CreateGeneratorDriver(
            [
                new InMemoryAdditionalText("C:/proj/pages/owner/components/PageShell.wowui", pageShell),
                new InMemoryAdditionalText("C:/proj/pages/owner/index.wowui", ownerPage)
            ],
            projectDir: "C:/proj");

        _ = driver.RunGeneratorsAndUpdateCompilation(comp, out var outComp, out var genDiags);
        var wow030 = Assert.Single(genDiags, d => d.Id == "WOW030");
        Assert.Equal(DiagnosticSeverity.Warning, wow030.Severity);
        Assert.Contains("missing", wow030.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.Contains("extra", wow030.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.Empty(outComp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    // =========================================================================
    // 3. Roslyn Incremental Generator Caching Guarantees
    // =========================================================================

    [Fact]
    public void IncrementalCaching_MultiFileComponentAndStyles_IsolatesUnrelatedEdits()
    {
        const string ownerWowui = """
            @namespace CacheSuite.Pages.Owner;
            @import "./components/PageShell.wowui";
            @import "../../styles/fields.css";
            @import "./index.less";

            @component OwnerPage {
                return (
                    <PageShell Title="Owner">
                        <div class="note"><text>Body</text></div>
                    </PageShell>
                );
            }
            """;

        const string pageShellV1 = """
            @namespace CacheSuite.Pages.Owner.Components;

            @component PageShell(string Title) {
                return (
                    <div class="shell">
                        <text>{Title}</text>
                        <slot />
                    </div>
                );
            }

            <style scoped>
            .shell { color: #111111; }
            </style>
            """;

        const string fieldsCss = ".note { height: 40px; }\n";
        const string indexLessV1 = "@pad: 8px;\n.note { padding: @pad; color: #222222; }\n";
        const string indexLessV2 = "@pad: 12px;\n.note { padding: @pad; color: #336699; }\n";
        const string otherLessV1 = ".unused { color: #444444; }\n";
        const string otherLessV2 = ".unused { color: #999999; }\n";
        const string unrelatedCsV1 = "namespace CacheSuite { public sealed class Unrelated { public int A => 1; } }";
        const string unrelatedCsV2 = "namespace CacheSuite { public sealed class Unrelated { public int A => 2; public int B => 3; } }";

        var ownerText = new InMemoryAdditionalText("C:/proj/pages/owner/OwnerPage.wowui", ownerWowui);
        var shellTextV1 = new InMemoryAdditionalText("C:/proj/pages/owner/components/PageShell.wowui", pageShellV1);
        var shellTextV2 = new InMemoryAdditionalText("C:/proj/pages/owner/components/PageShell.wowui", pageShellV1.Replace("#111111", "#1677FF", StringComparison.Ordinal));
        var fieldsText = new InMemoryAdditionalText("C:/proj/styles/fields.css", fieldsCss);
        var indexLessTextV1 = new InMemoryAdditionalText("C:/proj/pages/owner/index.less", indexLessV1);
        var indexLessTextV2 = new InMemoryAdditionalText("C:/proj/pages/owner/index.less", indexLessV2);
        var otherLessTextV1 = new InMemoryAdditionalText("C:/proj/styles/other.less", otherLessV1);
        var otherLessTextV2 = new InMemoryAdditionalText("C:/proj/styles/other.less", otherLessV2);

        var comp1 = CreateTestCompilation(("C:/proj/Unrelated.cs", unrelatedCsV1));
        GeneratorDriver driver = CreateGeneratorDriver(
            [ownerText, shellTextV1, fieldsText, indexLessTextV1, otherLessTextV1],
            projectDir: "C:/proj",
            trackSteps: true);

        // Run 1: Initial compilation -> both OwnerPage (index 0) and PageShell (index 1) are New
        driver = driver.RunGeneratorsAndUpdateCompilation(comp1, out var outComp1, out var genDiags1);
        Assert.Empty(genDiags1);
        Assert.Empty(outComp1.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var run1 = driver.GetRunResult().Results[0];
        Assert.Equal(2, run1.GeneratedSources.Length);
        Assert.Contains("OwnerPage", run1.GeneratedSources[0].HintName, StringComparison.Ordinal);
        Assert.Contains("PageShell", run1.GeneratedSources[1].HintName, StringComparison.Ordinal);
        Assert.Equal([IncrementalStepRunReason.New, IncrementalStepRunReason.New], GetStepReasons(run1, WowUiGeneratorSteps.EmittedOutput));

        // Run 2: Edit color inside PageShell.wowui's <style> -> OwnerPage's EmittedOutput & SourceOutput MUST be Cached!
        driver = driver.ReplaceAdditionalText(shellTextV1, shellTextV2);
        driver = driver.RunGeneratorsAndUpdateCompilation(comp1, out var outComp2, out var genDiags2);
        Assert.Empty(genDiags2);
        Assert.Empty(outComp2.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var run2 = driver.GetRunResult().Results[0];
        Assert.Equal([IncrementalStepRunReason.Cached, IncrementalStepRunReason.Modified], GetStepReasons(run2, WowUiGeneratorSteps.EmittedOutput));
        Assert.Equal([IncrementalStepRunReason.Cached, IncrementalStepRunReason.Modified], GetStepReasons(run2, WellKnownGeneratorOutputs.SourceOutput));

        // Run 3: Edit other.less (not imported by OwnerPage or PageShell) -> BOTH stay Cached!
        driver = driver.ReplaceAdditionalText(otherLessTextV1, otherLessTextV2);
        driver = driver.RunGenerators(comp1);
        var run3 = driver.GetRunResult().Results[0];
        Assert.Equal([IncrementalStepRunReason.Cached, IncrementalStepRunReason.Cached], GetStepReasons(run3, WowUiGeneratorSteps.EmittedOutput));
        Assert.Equal([IncrementalStepRunReason.Cached, IncrementalStepRunReason.Cached], GetStepReasons(run3, WellKnownGeneratorOutputs.SourceOutput));

        // Run 4: Edit index.less (imported by OwnerPage only) -> OwnerPage Modified, PageShell Cached!
        driver = driver.ReplaceAdditionalText(indexLessTextV1, indexLessTextV2);
        driver = driver.RunGeneratorsAndUpdateCompilation(comp1, out var outComp4, out var genDiags4);
        Assert.Empty(genDiags4);
        Assert.Empty(outComp4.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var run4 = driver.GetRunResult().Results[0];
        Assert.Equal([IncrementalStepRunReason.Modified, IncrementalStepRunReason.Cached], GetStepReasons(run4, WowUiGeneratorSteps.EmittedOutput));
        Assert.Equal([IncrementalStepRunReason.Modified, IncrementalStepRunReason.Cached], GetStepReasons(run4, WellKnownGeneratorOutputs.SourceOutput));
        Assert.Contains("#336699", run4.GeneratedSources[0].SourceText.ToString(), StringComparison.Ordinal);

        // Run 5: Edit Unrelated.cs -> BOTH OwnerPage and PageShell stay Cached!
        var updatedTree = CSharpSyntaxTree.ParseText(unrelatedCsV2, CreateParseOptions(), path: "C:/proj/Unrelated.cs");
        var comp2 = comp1.ReplaceSyntaxTree(comp1.SyntaxTrees[0], updatedTree);
        driver = driver.RunGeneratorsAndUpdateCompilation(comp2, out var outComp5, out var genDiags5);
        Assert.Empty(genDiags5);
        Assert.Empty(outComp5.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var run5 = driver.GetRunResult().Results[0];
        Assert.Equal([IncrementalStepRunReason.Cached, IncrementalStepRunReason.Cached], GetStepReasons(run5, WowUiGeneratorSteps.EmittedOutput));
        Assert.Equal([IncrementalStepRunReason.Cached, IncrementalStepRunReason.Cached], GetStepReasons(run5, WellKnownGeneratorOutputs.SourceOutput));
    }

    // =========================================================================
    // 4. All 5 Proposal §6.1 No-Build Bidirectional Design-Time Interop Scenarios
    // =========================================================================

    [Fact]
    public void DesignTimeInterop_AllFiveProposalSection61Scenarios_SucceedWithoutDiskBuild()
    {
        const string ownerTextPath = "C:/app/Localization/OwnerText.cs";
        const string draftsPath = "C:/app/Services/Drafts.cs";
        const string saveButtonPath = "C:/app/Controls/SaveButton.cs";
        const string ownerPagePath = "C:/app/Pages/Owner/OwnerPage.cs";
        const string editorCardPath = "C:/app/Pages/Owner/EditorCard.wowui";

        const string ownerTextUri = "file:///C:/app/Localization/OwnerText.cs";
        const string draftsUri = "file:///C:/app/Services/Drafts.cs";
        const string saveButtonUri = "file:///C:/app/Controls/SaveButton.cs";
        const string ownerPageUri = "file:///C:/app/Pages/Owner/OwnerPage.cs";
        const string editorCardUri = "file:///C:/app/Pages/Owner/EditorCard.wowui";

        const string ownerTextCs = """
            namespace Market.Localization;

            public sealed record OwnerText(
                string MyPlugins,
                string Description,
                string Save,
                string Saving)
            {
                public static OwnerText ZhCN { get; } = new("我的插件", "插件说明", "保存", "保存中...");
            }
            """;

        const string draftsCs = """
            using System.Threading;
            using System.Threading.Tasks;

            namespace Market.Services;

            public static class Drafts
            {
                public static Task SaveAsync(string text, CancellationToken ct) => Task.CompletedTask;
            }
            """;

        const string saveButtonV1 = """
            using System;
            using System.Threading.Tasks;
            using WowUI.Controls;
            using WowUI.Core;
            using WowUI.Reactive;

            namespace Market.Controls;

            public sealed class SaveButton : DeclarativeComponent
            {
                private readonly Signal<bool> _busy = new(false);

                public bool Busy
                {
                    get => _busy.Value;
                    set => _busy.Value = value;
                }

                public Func<Task>? OnSave { get; set; }

                protected override UiNode Render() =>
                    Ui.Button(Ui.Slot())
                        .StateWhen(ElementStateFlags.Disabled, () => Busy)
                        .OnClick(Click);

                private void Click()
                {
                    if (!Busy && OnSave is { } save)
                        UiAsyncRuntime.RunFireAndForget(save);
                }
            }
            """;

        const string ownerPageV1 = """
            using System;
            using System.Threading.Tasks;
            using Market.Localization;
            using Market.Services;
            using WowUI.Controls;
            using WowUI.Core;
            using WowUI.Reactive;
            using WowUI.Style;

            namespace Market.Pages.Owner;

            public sealed class OwnerPage : DeclarativeComponent
            {
                private readonly Signal<OwnerText> _copy = new(OwnerText.ZhCN);
                private readonly Signal<string> Txt = new("");
                private readonly Signal<bool> Saving = new(false);

                public OwnerText T
                {
                    get => _copy.Value;
                    set => _copy.Value = value;
                }

                private static readonly ComponentStyleKey Key =
                    ComponentStyleKey.Register("Market.Pages.Owner.OwnerPage");

                public override ComponentStyleKey StyleKey => Key;

                protected override UiNode Render() =>
                    Ui.Component(() => new EditorCard
                    {
                        Copy = _copy,
                        Saving = Saving,
                        OnSave = SaveTxtAsync
                    })
                    .Slot("title", Ui.Text(() => T.MyPlugins))
                    .Children(Ui.Text(() => T.Description), Ui.Input(Txt).Class("note"));

                private async Task SaveTxtAsync()
                {
                    if (Saving.Value) return;
                    var ct = UnmountToken;
                    Saving.Value = true;
                    try { await Drafts.SaveAsync(Txt.Value, ct); }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
                    finally { if (!ct.IsCancellationRequested) Saving.Value = false; }
                }

                protected override void BuildStyles(StyleSheetBuilder css, in AliasToken token)
                {
                    css.Rule(".note")
                        .Height(40f)
                        .Padding(token.PaddingSM)
                        .Color(token.ColorText)
                        .Background(token.ColorBgContainer)
                        .BorderRadius(token.BorderRadiusLG);
                }
            }
            """;

        const string editorCardV1 =
            "@namespace Market.Pages.Owner;\n" +
            "@using System;\n" +
            "@using System.Threading.Tasks;\n" +
            "@using Market.Controls;\n" +
            "@using Market.Localization;\n" +
            "@using WowUI.Reactive;\n" +
            "\n" +
            "@component EditorCard(\n" +
            "    IReadOnlySignal<OwnerText> Copy,\n" +
            "    IReadOnlySignal<bool> Saving,\n" +
            "    Func<Task> OnSave\n" +
            ") {\n" +
            "    return (\n" +
            "        <div class=\"page\">\n" +
            "            <div class=\"toolbar\">\n" +
            "                <slot name=\"title\" />\n" +
            "                <SaveButton Busy={Saving.Value} OnSave={OnSave}>\n" +
            "                    <text>{Saving.Value ? Copy.Value.Saving : Copy.Value.Save}</text>\n" +
            "                </SaveButton>\n" +
            "            </div>\n" +
            "            <div class=\"card\"><slot /></div>\n" +
            "        </div>\n" +
            "    );\n" +
            "}\n" +
            "\n" +
            "<style scoped token=\"AliasToken\">\n" +
            ".page { flex-direction: column; gap: {token.MarginSM}; }\n" +
            ".toolbar { flex-direction: row; align-items: center; gap: {token.MarginSM}; }\n" +
            ".card {\n" +
            "    flex-direction: column;\n" +
            "    padding: {token.PaddingMD};\n" +
            "    background: {token.ColorBgContainer};\n" +
            "    border-radius: {token.BorderRadiusLG};\n" +
            "}\n" +
            "</style>\n";

        var baseComp = CreateTestCompilation(
            (ownerTextPath, ownerTextCs),
            (draftsPath, draftsCs),
            (saveButtonPath, saveButtonV1),
            (ownerPagePath, ownerPageV1));

        // Live Roslyn incremental driver starts with ZERO .wowui files (before EditorCard.wowui is added!)
        GeneratorDriver driver = CreateGeneratorDriver([], projectDir: "C:/app", trackSteps: true);
        var lsp = new WowUiLanguageService();
        lsp.OpenDocument(ownerTextUri, ownerTextCs);
        lsp.OpenDocument(draftsUri, draftsCs);
        lsp.OpenDocument(saveButtonUri, saveButtonV1);
        lsp.OpenDocument(ownerPageUri, ownerPageV1);

        // ---------------------------------------------------------------------
        // Scenario 1: Add new unsaved EditorCard.wowui -> OwnerPage.cs compiles
        // with 0 errors, SemanticModel resolves EditorCard + Copy/Saving/OnSave,
        // and GetMappedLineSpan() maps symbols directly back to EditorCard.wowui!
        // ---------------------------------------------------------------------
        var editorCardText1 = new InMemoryAdditionalText(editorCardPath, editorCardV1);
        driver = driver.AddAdditionalTexts([editorCardText1]);
        driver = driver.RunGeneratorsAndUpdateCompilation(baseComp, out var compS1, out var genDiagsS1);

        Assert.Empty(genDiagsS1);
        Assert.Empty(compS1.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var ownerPageTreeS1 = compS1.SyntaxTrees.Single(t => t.FilePath == ownerPagePath);
        var semanticS1 = compS1.GetSemanticModel(ownerPageTreeS1);
        var objCreationS1 = ownerPageTreeS1.GetRoot()
            .DescendantNodes()
            .OfType<ObjectCreationExpressionSyntax>()
            .Single(static n => n.Type.ToString() == "EditorCard");
        var editorCardTypeS1 = Assert.IsAssignableFrom<INamedTypeSymbol>(semanticS1.GetTypeInfo(objCreationS1).Type);

        Assert.Equal("EditorCard", editorCardTypeS1.Name);
        Assert.Equal("Market.Pages.Owner", editorCardTypeS1.ContainingNamespace.ToDisplayString());

        var cardMappedSpan = editorCardTypeS1.Locations[0].GetMappedLineSpan();
        Assert.True(cardMappedSpan.IsValid);
        Assert.Equal(editorCardPath, cardMappedSpan.Path);
        Assert.Equal(FindPosition(editorCardV1, "@component EditorCard").Line, cardMappedSpan.StartLinePosition.Line);

        var copyPropS1 = Assert.Single(editorCardTypeS1.GetMembers("Copy").OfType<IPropertySymbol>());
        var savingPropS1 = Assert.Single(editorCardTypeS1.GetMembers("Saving").OfType<IPropertySymbol>());
        var onSavePropS1 = Assert.Single(editorCardTypeS1.GetMembers("OnSave").OfType<IPropertySymbol>());
        Assert.Equal("IReadOnlySignal", copyPropS1.Type.Name);
        Assert.Equal("IReadOnlySignal", savingPropS1.Type.Name);
        Assert.Equal("Func", onSavePropS1.Type.Name);

        var onSaveMappedSpan = onSavePropS1.Locations[0].GetMappedLineSpan();
        Assert.True(onSaveMappedSpan.IsValid);
        Assert.Equal(editorCardPath, onSaveMappedSpan.Path);
        Assert.Equal(FindPosition(editorCardV1, "Func<Task> OnSave").Line, onSaveMappedSpan.StartLinePosition.Line);

        // LSP side also immediately offers EditorCard members & F12 from OwnerPage.cs
        Assert.Empty(lsp.OpenDocument(editorCardUri, editorCardV1));
        var initCompletionsS1 = lsp.GetCompletions(ownerPageUri, FindPosition(ownerPageV1, "OnSave = SaveTxtAsync", 2));
        Assert.Contains(initCompletionsS1, c => c.Label == "Copy");
        Assert.Contains(initCompletionsS1, c => c.Label == "Saving");
        Assert.Contains(initCompletionsS1, c => c.Label == "OnSave");

        var defFromCsS1 = lsp.GetDefinition(ownerPageUri, FindPosition(ownerPageV1, "new EditorCard", 6));
        Assert.NotNull(defFromCsS1);
        Assert.Equal(editorCardUri, defFromCsS1!.Uri);

        // ---------------------------------------------------------------------
        // Scenario 2: Rename OnSave -> OnCommit unsaved in EditorCard.wowui ->
        // OwnerPage.cs immediately reports CS0117 on OnSave, ITypeSymbol exposes
        // OnCommit, and SaveButton's own OnSave attribute remains intact!
        // ---------------------------------------------------------------------
        var editorCardV2 = editorCardV1
            .Replace("Func<Task> OnSave", "Func<Task> OnCommit", StringComparison.Ordinal)
            .Replace("OnSave={OnSave}", "OnSave={OnCommit}", StringComparison.Ordinal);

        var editorCardText2 = new InMemoryAdditionalText(editorCardPath, editorCardV2);
        driver = driver.ReplaceAdditionalText(editorCardText1, editorCardText2);
        driver = driver.RunGeneratorsAndUpdateCompilation(baseComp, out var compS2, out var genDiagsS2);

        Assert.Empty(genDiagsS2);
        var ownerErrorsS2 = compS2.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && d.Location.SourceTree?.FilePath == ownerPagePath)
            .ToList();
        Assert.Contains(ownerErrorsS2, d => d.Id == "CS0117" && d.GetMessage(CultureInfo.InvariantCulture).Contains("OnSave", StringComparison.Ordinal));

        var editorCardTypeS2 = compS2.GetTypeByMetadataName("Market.Pages.Owner.EditorCard");
        Assert.NotNull(editorCardTypeS2);
        Assert.Single(editorCardTypeS2!.GetMembers("OnCommit"));
        Assert.Empty(editorCardTypeS2.GetMembers("OnSave"));

        Assert.Empty(lsp.UpdateDocument(editorCardUri, editorCardV2));
        var initCompletionsS2 = lsp.GetCompletions(ownerPageUri, FindPosition(ownerPageV1, "OnSave = SaveTxtAsync", 2));
        Assert.Contains(initCompletionsS2, c => c.Label == "OnCommit");
        Assert.DoesNotContain(initCompletionsS2, c => c.Label == "OnSave");

        // ---------------------------------------------------------------------
        // Scenario 3: Rename Busy -> IsBusy unsaved in SaveButton.cs ->
        // WowUiLanguageService immediately diagnoses Busy (WOW029) in EditorCard.wowui,
        // completions offer IsBusy, and GetDefinition jumps straight to SaveButton.cs!
        // ---------------------------------------------------------------------
        var saveButtonV2 = saveButtonV1
            .Replace("public bool Busy", "public bool IsBusy", StringComparison.Ordinal)
            .Replace("() => Busy", "() => IsBusy", StringComparison.Ordinal)
            .Replace("if (!Busy", "if (!IsBusy", StringComparison.Ordinal);

        lsp.UpdateDocument(saveButtonUri, saveButtonV2);
        var refreshedS3 = lsp.RefreshAffectedOpenDocuments(saveButtonUri);
        var editorUpdateS3 = Assert.Single(refreshedS3, u => u.Uri == editorCardUri);
        Assert.NotNull(editorUpdateS3.Diagnostics);
        var busyDiag = Assert.Single(editorUpdateS3.Diagnostics!, d => d.Code == "WOW029");
        Assert.Contains("Busy", busyDiag.Message, StringComparison.Ordinal);
        Assert.Contains("IsBusy", busyDiag.Message, StringComparison.Ordinal);

        var saveBtnCompletions = lsp.GetCompletions(editorCardUri, FindPosition(editorCardV2, "<SaveButton Busy=", 12));
        Assert.Contains(saveBtnCompletions, c => c.Label == "IsBusy");
        Assert.DoesNotContain(saveBtnCompletions, c => c.Label == "Busy");

        var editorCardV3 = editorCardV2.Replace("Busy={Saving.Value}", "IsBusy={Saving.Value}", StringComparison.Ordinal);
        Assert.Empty(lsp.UpdateDocument(editorCardUri, editorCardV3));

        var defToSaveBtn = lsp.GetDefinition(editorCardUri, FindPosition(editorCardV3, "<SaveButton IsBusy=", 14));
        Assert.NotNull(defToSaveBtn);
        Assert.Equal(saveButtonUri, defToSaveBtn!.Uri);
        Assert.Equal(FindPosition(saveButtonV2, "public bool IsBusy").Line, defToSaveBtn.Range.Start.Line);

        // Sync updated SaveButton.cs and OwnerPage.cs (now referencing OnCommit) into live Roslyn compilation
        var ownerPageV2 = ownerPageV1.Replace("OnSave = SaveTxtAsync", "OnCommit = SaveTxtAsync", StringComparison.Ordinal);
        var compS3Base = baseComp
            .ReplaceSyntaxTree(
                baseComp.SyntaxTrees.Single(t => t.FilePath == saveButtonPath),
                CSharpSyntaxTree.ParseText(saveButtonV2, CreateParseOptions(), path: saveButtonPath))
            .ReplaceSyntaxTree(
                baseComp.SyntaxTrees.Single(t => t.FilePath == ownerPagePath),
                CSharpSyntaxTree.ParseText(ownerPageV2, CreateParseOptions(), path: ownerPagePath));

        var editorCardText3 = new InMemoryAdditionalText(editorCardPath, editorCardV3);
        driver = driver.ReplaceAdditionalText(editorCardText2, editorCardText3);
        driver = driver.RunGeneratorsAndUpdateCompilation(compS3Base, out var compS3, out var genDiagsS3);
        Assert.Empty(genDiagsS3);
        Assert.Empty(compS3.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        // ---------------------------------------------------------------------
        // Scenario 4: Temporarily break EditorCard.wowui with `OnSave={` ->
        // WOW004 reported, WowUiCSharpProjection emits fallback skeleton
        // (IsFallback == true), AND Roslyn generator preserves EditorCard +
        // Copy/Saving/OnCommit so OwnerPage.cs does NOT get missing-type errors!
        // ---------------------------------------------------------------------
        var editorCardBroken = editorCardV3.Replace("OnSave={OnCommit}>", "OnSave={", StringComparison.Ordinal);

        var brokenLspDiags = lsp.UpdateDocument(editorCardUri, editorCardBroken);
        Assert.Contains(brokenLspDiags, d => d.Code == "WOW004");

        var brokenProj = lsp.GetProjectedDocument(editorCardUri);
        Assert.NotNull(brokenProj);
        Assert.True(brokenProj!.IsFallback);
        Assert.False(brokenProj.HeaderIncomplete);
        Assert.Contains("public partial class EditorCard", brokenProj.Code, StringComparison.Ordinal);
        Assert.Contains("public IReadOnlySignal<OwnerText> Copy", brokenProj.Code, StringComparison.Ordinal);
        Assert.Contains("public IReadOnlySignal<bool> Saving", brokenProj.Code, StringComparison.Ordinal);
        Assert.Contains("public Func<Task> OnCommit", brokenProj.Code, StringComparison.Ordinal);

        var editorCardBrokenText = new InMemoryAdditionalText(editorCardPath, editorCardBroken);
        driver = driver.ReplaceAdditionalText(editorCardText3, editorCardBrokenText);
        driver = driver.RunGeneratorsAndUpdateCompilation(compS3Base, out var compS4, out var genDiagsS4);

        Assert.Contains(genDiagsS4, d => d.Id == "WOW004" && d.Severity == DiagnosticSeverity.Error);
        var ownerErrorsS4 = compS4.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && d.Location.SourceTree?.FilePath == ownerPagePath)
            .ToList();
        Assert.Empty(ownerErrorsS4);

        var fallbackTypeS4 = compS4.GetTypeByMetadataName("Market.Pages.Owner.EditorCard");
        Assert.NotNull(fallbackTypeS4);
        Assert.Single(fallbackTypeS4!.GetMembers("Copy"));
        Assert.Single(fallbackTypeS4.GetMembers("Saving"));
        Assert.Single(fallbackTypeS4.GetMembers("OnCommit"));

        // ---------------------------------------------------------------------
        // Scenario 5: Fix references & perform formal compilation -> 0 errors,
        // design-time projected public member signature matches formal generated
        // signature 1:1 with zero duplicate members!
        // ---------------------------------------------------------------------
        lsp.UpdateDocument(ownerPageUri, ownerPageV2);
        var fixedLspDiags = lsp.UpdateDocument(editorCardUri, editorCardV3);
        Assert.Empty(fixedLspDiags);

        var fixedProj = lsp.GetProjectedDocument(editorCardUri);
        Assert.NotNull(fixedProj);
        Assert.False(fixedProj!.IsFallback);
        Assert.False(fixedProj.HeaderIncomplete);

        var editorCardFixedText = new InMemoryAdditionalText(editorCardPath, editorCardV3);
        driver = driver.ReplaceAdditionalText(editorCardBrokenText, editorCardFixedText);
        driver = driver.RunGeneratorsAndUpdateCompilation(compS3Base, out var compS5, out var genDiagsS5);

        Assert.Empty(genDiagsS5);
        Assert.Empty(compS5.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        // Compare design-time projected public properties 1:1 with formal generated Roslyn type
        var projTree = CSharpSyntaxTree.ParseText(fixedProj.Code, CreateParseOptions());
        var projClass = projTree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.ValueText == "EditorCard");
        var projectedPublicProps = projClass.Members
            .OfType<PropertyDeclarationSyntax>()
            .Where(p => p.Modifiers.Any(SyntaxKind.PublicKeyword))
            .Select(p => (Name: p.Identifier.ValueText, Type: p.Type.ToString()))
            .OrderBy(static p => p.Name, StringComparer.Ordinal)
            .ToArray();

        var typeFormat = SymbolDisplayFormat.MinimallyQualifiedFormat
            .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);
        var formalTypeS5 = compS5.GetTypeByMetadataName("Market.Pages.Owner.EditorCard");
        Assert.NotNull(formalTypeS5);
        var formalPublicProps = formalTypeS5!
            .GetMembers()
            .OfType<IPropertySymbol>()
            .Where(p => p.DeclaredAccessibility == Accessibility.Public && !p.IsImplicitlyDeclared)
            .Select(p => (Name: p.Name, Type: p.Type.ToDisplayString(typeFormat)))
            .OrderBy(static p => p.Name, StringComparer.Ordinal)
            .ToArray();

        // Also compare projected syntax tree directly against Roslyn's formal generated syntax tree
        var formalGenTree = Assert.Single(driver.GetRunResult().Results[0].GeneratedSources).SyntaxTree;
        var formalGenClass = formalGenTree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.ValueText == "EditorCard");
        var formalSyntaxProps = formalGenClass.Members
            .OfType<PropertyDeclarationSyntax>()
            .Where(p => p.Modifiers.Any(SyntaxKind.PublicKeyword))
            .Select(p => (Name: p.Identifier.ValueText, Type: p.Type.ToString()))
            .OrderBy(static p => p.Name, StringComparer.Ordinal)
            .ToArray();

        // No duplicate members on either side, and 1:1 parity across Copy, Saving, OnCommit, ActiveStyleSheet!
        Assert.Equal(projectedPublicProps.Length, projectedPublicProps.Select(static p => p.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(formalPublicProps.Length, formalPublicProps.Select(static p => p.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(formalSyntaxProps, projectedPublicProps);
        Assert.Equal(formalPublicProps, projectedPublicProps);
    }
}

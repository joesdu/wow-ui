extern alias WowUiCompiler;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.DevTools;
using WowUI.DevTools.Protocol;
using WowUI.HotReload;
using WowUI.LanguageServer;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;
using Xunit;
using DesignTokenSourceGenerator = WowUiCompiler::WowUI.Compiler.DesignTokenSourceGenerator;

namespace WowUI.Tests;

public sealed class M12CompilerLspHotReloadDevToolsTests
{
    [Fact]
    public void WowUiLexer_InterpolatedStrings_DoNotTruncateScriptOrBreakTemplateBraces()
    {
        const string source = """"
            @namespace Test.Interp
            <script>
            private string GetHtml(bool flag) => $"prefix {(flag ? "</script>" : "ok")} {123:000}";
            private string Raw(string x) => $$"""{{(x.Length > 0 ? "</script>" : "empty")}}""";
            </script>
            <template>
              <div class="box">
                <text>{$"val={(true ? "}" : "{")}"}</text>
                <path d="M 0 0
                  L 10 10 Z" />
              </div>
            </template>
            """";

        var doc = WowUiParser.Parse("InterpTest.wowui", source);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == WowDiagnosticSeverity.Error);
        Assert.Contains("Raw(string x)", doc.ScriptCode, StringComparison.Ordinal);
        Assert.NotNull(doc.TemplateRoot);
        Assert.Equal(2, doc.TemplateRoot!.ChildNodes.Count);
    }

    [Fact]
    public void WowUiLexer_Emitter_AndLanguageServer_HandleVerbatimInterpolatedStringsWithTrailingBackslashAndHoles()
    {
        const string source = """"
            @namespace Test.VerbatimInterp
            @using WowUI.Core

            @component VerbatimInterpView(string BaseDir = $@"C:\temp\") {
              private readonly string _p1 = $@"C:\temp\";
              private readonly string _p2 = @$"D:\logs\";

              private string FormatSummary()
              {
                  var p = $@"C:\temp\";
                  var nested = $@"C:\root\{(p.Length > 0 ? "sub}" : "{alt")}\""quoted""\";
                  var afterCount = nested.Length;
                  return $@"{p}{_p1}{_p2}:{afterCount}\";
              }

              return (
                <div class="box" data-dir={$@"C:\out\{BaseDir}\"}>
                  <text>{FormatSummary()}</text>
                </div>
              );
            }
            """";

        // 1. Lexer + Parser: zero unclosed string / brace diagnostics
        var doc = WowUiParser.Parse("VerbatimInterpView.wowui", source);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == WowDiagnosticSeverity.Error);
        Assert.NotNull(doc.TemplateRoot);

        // 2. CodeEmitter produces valid C#
        var emitted = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains("VerbatimInterpView", emitted, StringComparison.Ordinal);
        Assert.Contains("var afterCount = nested.Length;", emitted, StringComparison.Ordinal);

        // 3. Multi-dollar verbatim prefix in TrySkipCSharpStringLiteral also skips cleanly without swallowing subsequent braces
        const string multiDollar = "var s = $$@\"C:\\temp\\{{1 + 2}}\\\"; }";
        var cursor = 8;
        Assert.True(WowUiLexer.TrySkipCSharpStringLiteral(multiDollar, ref cursor, multiDollar.Length));
        Assert.Equal(';', multiDollar[cursor]);

        // 4. LanguageServer IDE diagnostics report zero false errors on $@"C:\temp\" and embedded interpolation holes
        var lsp = new WowUiLanguageService();
        var diags = lsp.OpenDocument("file:///test/VerbatimInterpView.wowui", source, version: 1);
        Assert.DoesNotContain(diags, static d => d.Severity == 1);
    }

    [Fact]
    public void WowUiCodeEmitter_FixesNestedForKey_InpcNullableValue_KebabStyles_AndNonAutoMargin()
    {
        const string source = """
            @namespace Test.M12Emitter
            @using System
            @param DateTime? SelectedDate
            <script>
            public sealed class RowGroup { public string GroupId { get; set; } = "g"; public string[] Items { get; set; } = ["a"]; }
            public RowGroup[] Groups { get; } = [new RowGroup()];
            </script>
            <template>
              <div class="host"
                   style:border-color="#1677FF"
                   style:border-width="2"
                   style:scale-x="1.5"
                   style:scale-y="0.5">
                <text>{$"Date={this.SelectedDate.Value.Year:D4}"}</text>
                @for (var grp in Groups; key: grp.GroupId) {
                  @for (var item in grp.Items; key: $"{grp.GroupId}:{item}") {
                    <text>{item}</text>
                  }
                }
              </div>
            </template>
            <style scoped>
            .host { margin: auto; }
            .host.tight { margin: 8px; }
            </style>
            """;

        var doc = WowUiParser.Parse("M12Emitter.wowui", source);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == WowDiagnosticSeverity.Error);

        var code = WowUiCodeEmitter.EmitComponentCode(doc);

        // Nested @for keySelector injects outer loop variable 'grp'
        Assert.Contains("var grp = __fi0.Value;", code, StringComparison.Ordinal);
        // INPC watch strips ':D4' format specifier and avoids 'is { }' unwrapping before '.Value'
        Assert.Contains("var __w0_1 = this.SelectedDate; if (__w0_1 is not null)", code, StringComparison.Ordinal);
        Assert.DoesNotContain("D4", code.Split("var __v =")[0], StringComparison.Ordinal);
        // Kebab-case inline style bindings emitted
        Assert.Contains("__SetStyleBorderColor", code, StringComparison.Ordinal);
        Assert.Contains("__SetStyleBorderWidth", code, StringComparison.Ordinal);
        Assert.Contains("__SetStyleScaleX", code, StringComparison.Ordinal);
        Assert.Contains("__SetStyleScaleY", code, StringComparison.Ordinal);
        // Higher-specificity non-auto margin resets AutoMargins = None
        Assert.Contains("ext.AutoMargins = global::WowUI.Layout.AutoMarginEdges.None;", code, StringComparison.Ordinal);
    }

    [Fact]
    public void LessCompiler_FixesCalcUnaryAndMixedUnits_BorderNoSpaceToken_AndOuterParametricMixin()
    {
        const string source = """
            @namespace Test.M12Less
            <template><div class="outer"><div class="card"></div></div></template>
            <style scoped lang="less" token="AliasToken">
            .box(@pad) {
              padding: @pad;
            }
            .outer {
              .box {
                color: #111111;
              }
              .card {
                .box(16px);
                width: calc(-10px + 50%);
                height: calc(100% - 2 * (10% + 4px));
                border:solid {token.ColorBorder};
              }
            }
            </style>
            """;

        var doc = WowUiParser.Parse("M12Less.wowui", source);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == WowDiagnosticSeverity.Error);

        var cardRule = doc.CssRules.FirstOrDefault(r => r.Selector == ".outer .card");
        Assert.NotNull(cardRule);
        Assert.Contains(cardRule!.Declarations, d => d.Property == "padding" && d.RawValue == "16px");
        Assert.Contains(cardRule.Declarations, d => d.Property == "width" && d.RawValue == "calc(-10px + 50%)");
        Assert.Contains(cardRule.Declarations, d => d.Property == "height" && d.RawValue == "calc(100% - 2 * (10% + 4px))");
        Assert.Contains(cardRule.Declarations, d => d.Property == "border" && d.RawValue.Contains("{token.ColorBorder}", StringComparison.Ordinal));
    }

    [Fact]
    public void DesignTokenSourceGenerator_ExcludesInaccessiblePropertiesAndIncludesInheritedBaseProperties()
    {
        const string csSource = """
            using WowUI.Style;
            namespace Test.Tokens;

            public class BaseToken
            {
                public float BasePadding { get; set; } = 8f;
                protected float HiddenProtected { get; set; } = 1f;
            }

            [DesignToken]
            public sealed class DerivedToken : BaseToken
            {
                public float DerivedGap { get; set; } = 4f;
                public float ReadOnlyProtectedSet { get; protected set; } = 2f;
                public float PrivateGetter { private get; set; } = 3f;
                protected float DerivedProtected { get; set; } = 5f;
            }
            """;

        var syntaxTree = CSharpSyntaxTree.ParseText(csSource);
        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(DesignTokenAttribute).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(NodeId).Assembly.Location),
        };
        var runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var sysRuntime = Path.Combine(runtimeDir, "System.Runtime.dll");
        if (File.Exists(sysRuntime)) refs.Add(MetadataReference.CreateFromFile(sysRuntime));

        var compilation = CSharpCompilation.Create(
            "TestTokensAsm",
            [syntaxTree],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new DesignTokenSourceGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var genDiags);

        Assert.DoesNotContain(genDiags, d => d.Severity == DiagnosticSeverity.Error);
        var compileErrors = outputCompilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.Empty(compileErrors);

        var runResult = driver.GetRunResult();
        var generated = runResult.GeneratedTrees.Single().GetText().ToString();
        Assert.Contains("BasePadding", generated, StringComparison.Ordinal);
        Assert.Contains("DerivedGap", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("HiddenProtected", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("ReadOnlyProtectedSet", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("PrivateGetter", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("DerivedProtected", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void Lsp_ResolvesForLoopItemMemberCompletions_EmptyStyleSection_AndUpdatedDirectives()
    {
        var svc = new WowUiLanguageService();
        const string uri = "file:///g:/test/LoopComp.wowui";
        const string source = """
            @namespace Test.Lsp
            <script>
            public sealed class TodoItem { public string Title { get; set; } = ""; public int Priority { get; set; } }
            public sealed class PageVm { public List<TodoItem> Todos { get; } = new(); }
            public PageVm Vm { get; } = new();
            </script>
            <template>
              <div>
                @for (var todo in Vm.Todos; key: todo.Title) {
                  <text>{todo.}</text>
                }
              </div>
            </template>
            <style></style>
            """;

        svc.OpenDocument(uri, source);

        // Position right after "todo." inside @for body (line 9, after "{todo.")
        var lines = source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var todoLine = Array.FindIndex(lines, l => l.Contains("{todo.}", StringComparison.Ordinal));
        var todoCol = lines[todoLine].IndexOf("todo.", StringComparison.Ordinal) + "todo.".Length;
        var loopCompletions = svc.GetCompletions(uri, new LspPosition(todoLine, todoCol));
        Assert.Contains(loopCompletions, c => c.Label == "Title");
        Assert.Contains(loopCompletions, c => c.Label == "Priority");

        // Empty <style></style>: cursor between <style> and </style> should yield CSS completions, NOT after </style>
        var styleLine = Array.FindIndex(lines, l => l.Contains("<style></style>", StringComparison.Ordinal));
        var insideEmptyStyleCol = lines[styleLine].IndexOf("<style>", StringComparison.Ordinal) + "<style>".Length;
        var styleCompletions = svc.GetCompletions(uri, new LspPosition(styleLine, insideEmptyStyleCol));
        Assert.Contains(styleCompletions, c => c.Label is "background" or "padding");

        // Top-level directives include @inherits, @typeparam, @stylekey, @codebehind
        var dirCompletions = svc.GetCompletions(uri, new LspPosition(0, 1));
        Assert.Contains(dirCompletions, c => c.Label == "@inherits");
        Assert.Contains(dirCompletions, c => c.Label == "@typeparam");
        Assert.Contains(dirCompletions, c => c.Label == "@stylekey");
        Assert.Contains(dirCompletions, c => c.Label == "@codebehind");
    }

    [Fact]
    public void HotReload_StyleSelector_StyleEvaluator_AndMountRollback_WorkCorrectly()
    {
        // StyleSelector supports :selected, :loading, and path tag
        Assert.True(StyleSelector.TryParseList("path.icon:selected:loading", out var parsedSelectors, out var err));
        Assert.Null(err);
        Assert.NotNull(parsedSelectors);
        Assert.Equal(ElementTag.Path, parsedSelectors![0].Subject.Tag);
        Assert.Equal(ElementStateFlags.Selected | ElementStateFlags.Loading, parsedSelectors[0].Subject.RequiredState);

        var theme = ThemeEngine.Resolve();
        var scopeId = CssAtomRegistry.Intern("scope:M12HotReload");

        // Evaluates new ColorRgba(...), hsl(), relative lengths, multi-value padding, and // comments with braces
        const string validSource = """
            @namespace Test.Hr
            <template><path class="vec" /></template>
            <style scoped lang="less" token="AliasToken">
            // comment with stray { brace should not trip HasBalancedBraces
            path.vec:selected {
              background: {new ColorRgba(10, 20, 30, 255)};
              color: hsl(120, 100%, 25%);
              width: 50%;
              padding: 4px 8px 12px 16px;
            }
            </style>
            """;

        var evalOk = HotReloadStyleEvaluator.EvaluateStyle("Hr.wowui", validSource, scopeId, in theme);
        Assert.True(evalOk.Succeeded);
        Assert.NotNull(evalOk.StyleSheet);
        Assert.Single(evalOk.StyleSheet!.Rules);
        Assert.Equal(new ColorRgba(10, 20, 30, 255), evalOk.StyleSheet.Rules[0].Declarations.Background.Value);
        Assert.Equal(CssLength.Percent(50f), evalOk.StyleSheet.Rules[0].Declarations.WidthLength.Value);

        // Custom component token unresolved member fails with WOWHR04 instead of overwriting valid styles
        const string customTokenSource = """
            @namespace Test.Hr
            <template><div class="btn"></div></template>
            <style scoped token="ButtonToken">
            .btn { background: {token.DefaultBg}; }
            </style>
            """;
        var evalCustom = HotReloadStyleEvaluator.EvaluateStyle("Btn.wowui", customTokenSource, scopeId, in theme);
        Assert.False(evalCustom.Succeeded);
        Assert.Null(evalCustom.StyleSheet);
        Assert.Contains(evalCustom.Diagnostics, d => d.Code == "WOWHR04");

        // Structural section classification detects StyleLang / @inherits / @stylekey changes
        const string s1 = "@namespace Test.Hr\n<template><div /></template>\n<style scoped>.a { padding: 4px; }</style>";
        const string s2 = "@namespace Test.Hr\n@inherits CustomBase\n<template><div /></template>\n<style scoped>.a { padding: 4px; }</style>";
        Assert.Equal(WowUiChangeClassification.Structural, HotReloadStyleEvaluator.ClassifyChange(s1, s2));

        // Phase B theme rollback keeps previous component alive when ConfigureAndApplyTheme throws
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var scheduler = new ReactiveScheduler();
        var session = new HotReloadSession();
        var shouldThrow = false;
        using var handle = session.Mount(new HotReloadMountOptions<DummyHrComponent>
        {
            Key = "rollback-test",
            Arena = arena,
            ParentNode = root,
            Scheduler = scheduler,
            Factory = () => new DummyHrComponent(),
            ConfigureAndApplyTheme = (_, _, _) =>
            {
                if (shouldThrow) throw new InvalidOperationException("Theme boom");
            }
        });

        var origRoot = handle.Component.RootNode;
        Assert.True(arena.IsAlive(origRoot));
        shouldThrow = true;
        session.NotifyUpdateApplication([typeof(DummyHrComponent)]);
        scheduler.FlushFrame();
        Assert.NotNull(handle.LastResult);
        Assert.False(handle.LastResult!.Value.Succeeded);
        Assert.True(arena.IsAlive(origRoot), "Previous component subtree must be restored intact when Phase B theme fails.");
        Assert.Equal(origRoot, arena.GetTopology(root).FirstChild);
    }

    [Fact]
    public void DevTools_RemoveScaleXPreservesScaleY_CollectsLengthOverrides_AndDetachOverlayWorks()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var box = arena.CreateNode(ElementTag.Div, "Box");
        arena.AppendChild(root, box);

        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var styleCache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();
        var agent = new DevToolsAgent(arena, pipeline, backend, scheduler, styleCache, () => theme);
        agent.AttachOverlay(root);
        Assert.NotNull(pipeline.OverlayPaintHook);

        StyleResolver.SetInlineStyle(arena, box, new StyleDeclaration
        {
            WidthLength = CssLength.Percent(50f),
            HeightLength = CssLength.Rem(4f),
            JustifyContent = 1,
            AlignItems = 2,
            ScaleX = 1.5f,
            ScaleY = 2.0f
        });
        StyleResolver.ResolveNode(arena, box);

        var snapBefore = agent.CaptureFullSnapshot(root);
        var boxDto = snapBefore.RootElement!.Children.Single(c => c.NodeId == box.RawValue);
        Assert.NotNull(boxDto.InlineOverrides);
        Assert.Contains(boxDto.InlineOverrides!, o => o.Property == "width" && o.Value == "50%");
        Assert.Contains(boxDto.InlineOverrides!, o => o.Property == "height" && o.Value == "4rem");
        Assert.Contains(boxDto.InlineOverrides!, o => o.Property == "justifyContent" && o.Value == "center");
        Assert.Contains(boxDto.InlineOverrides!, o => o.Property == "alignItems" && o.Value == "center");

        // Removing scaleX must NOT clear scaleY
        var removeRes = agent.ExecuteCommand(new DevToolsCommandDto("removeInlineProperty", NodeId: box.RawValue, Property: "scaleX"), root);
        Assert.True(removeRes.Success);
        var inlineAfter = StyleResolver.GetInlineStyle(arena, box);
        Assert.NotNull(inlineAfter);
        Assert.False(inlineAfter!.ScaleX.HasValue);
        Assert.True(inlineAfter.ScaleY.HasValue);
        Assert.Equal(2.0f, inlineAfter.ScaleY.Value);

        agent.DetachOverlay();
        Assert.Null(pipeline.OverlayPaintHook);
    }

    [Fact]
    public void CssValues_CalcRecursionDepthGuard_HueOverflow_AndThemeHashCustomAlgorithm_AreSafe()
    {
        // Deeply nested calc() returns false cleanly instead of throwing StackOverflowException
        var deep = "calc(" + new string('(', 120) + "10px" + new string(')', 120) + ")";
        Assert.False(CssLength.TryParse(deep, out _));

        // Huge turn/rad angles wrap safely without producing NaN
        Assert.True(ColorRgba.TryParse("hsl(1e37turn, 100%, 50%)", out var c1));
        Assert.Equal(255, c1.A);

        // Two custom algorithms with the same name but different output colors produce distinct ThemeHash
        var t1 = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [new NamedCustomAlgo("custom", ColorRgba.FromHex("#112233"))] });
        var t2 = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [new NamedCustomAlgo("custom", ColorRgba.FromHex("#445566"))] });
        Assert.NotEqual(t1.ThemeHash, t2.ThemeHash);
    }

    private sealed class DummyHrComponent : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
            => ctx.Arena.CreateNode(ElementTag.Div, "DummyHr");
    }

    private sealed class NamedCustomAlgo(string name, ColorRgba bg) : IThemeAlgorithm
    {
        public string Name => name;
        public MapToken Derive(in SeedToken seed, in MapToken? previous = null)
        {
            MapToken? none = null;
            var baseMap = previous ?? ThemeAlgorithm.Default.Derive(in seed, in none);
            return baseMap with { ColorBgContainer = bg };
        }
    }
}

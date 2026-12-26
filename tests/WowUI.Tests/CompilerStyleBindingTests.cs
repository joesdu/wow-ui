using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Regression tests for Issue #24: dynamic <c>style:left</c>/<c>top</c>/<c>right</c>/<c>bottom</c>/
/// <c>flexGrow</c>/<c>flexShrink</c>/<c>minWidth</c>/<c>maxWidth</c>/<c>minHeight</c>/<c>maxHeight</c>
/// bindings and <c>WOW033</c> diagnostics for unsupported <c>style:*</c> keys.
/// </summary>
public sealed class CompilerStyleBindingTests
{
    [Fact]
    public void InlineStyleBindings_EmitWow033ForUnsupportedKeys_AndAcceptLayoutBindings()
    {
        const string source = """
            @namespace Demo.Tests;
            @component StyleBindingProbe(
              float X = 12f,
              float Y = 24f,
              float Weight = 2f
            ) {
              return (
                <div class="host">
                  <button class="node"
                          style:left={X}
                          style:top={Y}
                          style:right="8px"
                          style:bottom="4px"
                          style:minWidth={40f}
                          style:maxWidth="320px"
                          style:minHeight="24px"
                          style:maxHeight={120f}
                          style:flexShrink={0f} />
                  <div class="seg" style:flexGrow={Weight} style:unknownLayoutProp={1f} />
                </div>
              );
            }

            <style scoped lang="css">
            .host {
              display: flex;
              position: relative;
              width: 300px;
              height: 200px;
            }
            .node {
              position: absolute;
            }
            </style>
            """;

        var doc = WowUiParser.Parse("StyleBindingProbe.wowui", source);
        var wow033 = doc.Diagnostics.Where(d => d.Code == "WOW033").ToList();
        Assert.Single(wow033);
        Assert.Contains("unknownLayoutProp", wow033[0].Message, StringComparison.Ordinal);
        Assert.Equal(WowDiagnosticSeverity.Warning, wow033[0].Severity);

        // Supported layout keys must never emit WOW033.
        Assert.DoesNotContain(wow033, d => d.Message.Contains("left", StringComparison.OrdinalIgnoreCase) && !d.Message.Contains("unknownLayoutProp", StringComparison.Ordinal));

        var emitted = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains("__SetExtLayoutLength(", emitted, StringComparison.Ordinal);
        Assert.Contains("__SetExtLayoutFlexShrink(", emitted, StringComparison.Ordinal);
        Assert.Contains("__SetStyleFlexGrow(", emitted, StringComparison.Ordinal);
        Assert.Contains("__RefreshExtendedLayout(", emitted, StringComparison.Ordinal);
        Assert.Contains("__ApplyInlineExtAll(", emitted, StringComparison.Ordinal);

        // Ensure emitted C# compiles cleanly with zero errors against real WowUI assemblies.
        var refs = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Select(a => a.Location)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(p => MetadataReference.CreateFromFile(p))
            .ToArray();

        var syntaxTree = CSharpSyntaxTree.ParseText(emitted, new CSharpParseOptions(LanguageVersion.Preview));
        var compilation = CSharpCompilation.Create(
            "StyleBindingProbeAsm",
            [syntaxTree],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var errors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors.Select(e => e.ToString())));
    }

    [Fact]
    public void InlineStyleBindings_UnsupportedKey_InLegacyTemplateAndControlFlow_EmitsWow033()
    {
        const string source = """
            <template>
              <div>
                @if (true) {
                  <span style:bogus-prop={1} style:flex-grow={2f} />
                }
              </div>
            </template>
            <script>
            namespace Demo.Tests;
            public partial class LegacyStyleProbe { }
            </script>
            """;

        var doc = WowUiParser.Parse("LegacyStyleProbe.wowui", source);
        var wow033 = doc.Diagnostics.Where(d => d.Code == "WOW033").ToList();
        Assert.Single(wow033);
        Assert.Contains("bogus-prop", wow033[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GeneratedStyleBindings_LeftTopAndFlexGrow_SurviveExtendedLayoutRefresh()
    {
        const string source = """
            @namespace Demo.Tests;
            @component LivePosProbe(
              float X = 35f,
              float Y = 55f,
              float Weight = 3f,
              bool Highlight = false
            ) {
              return (
                <div class="host" class:hl={Highlight}>
                  <button class="node" style:left={X} style:top={Y} />
                  <div class="seg" style:flexGrow={Weight} />
                </div>
              );
            }

            <style scoped lang="css">
            .host {
              display: flex;
              flex-direction: row;
              position: relative;
              width: 300px;
              height: 200px;
            }
            .node {
              position: absolute;
              width: 40px;
              height: 24px;
            }
            .seg {
              height: 20px;
            }
            </style>
            """;

        var doc = WowUiParser.Parse("LivePosProbe.wowui", source);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "WOW033");
        var emitted = WowUiCodeEmitter.EmitComponentCode(doc);

        var refs = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Select(a => a.Location)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(p => MetadataReference.CreateFromFile(p))
            .ToArray();

        var syntaxTree = CSharpSyntaxTree.ParseText(emitted, new CSharpParseOptions(LanguageVersion.Preview));
        var compilation = CSharpCompilation.Create(
            "LivePosProbeAsm",
            [syntaxTree],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        using var ms = new MemoryStream();
        var emitResult = compilation.Emit(ms);
        Assert.True(emitResult.Success, string.Join(Environment.NewLine, emitResult.Diagnostics.Select(d => d.ToString())));

        ms.Position = 0;
        var alc = new System.Runtime.Loader.AssemblyLoadContext("LivePosProbeCtx", isCollectible: true);
        try
        {
            var asm = alc.LoadFromStream(ms);
            var type = asm.GetType("Demo.Tests.LivePosProbe", throwOnError: true)!;
            var comp = (WowComponent)Activator.CreateInstance(type)!;

            var scheduler = new ReactiveScheduler();
            var arena = new NodeArena();
            var root = arena.CreateNode(ElementTag.Root, "Root");
            var cache = new StyleSheetCache();
            var theme = ThemeEngine.Resolve();
            var layout = new FlexLayoutEngine();

            using (scheduler.EnterScope())
            {
                comp.Mount(arena, root);
                type.GetMethod("ApplyTheme", [typeof(NodeArena), typeof(ResolvedTheme).MakeByRefType(), typeof(StyleSheetCache)])!
                    .Invoke(comp, [arena, theme, cache]);
                scheduler.FlushFrame();
            }

            layout.ComputeLayout(arena, root, 300f, 200f);

            var nodeBtn = arena.GetTopology(comp.RootNode).FirstChild;
            var segDiv = arena.GetTopology(nodeBtn).NextSibling;
            Assert.Equal(35f, arena.GetBoxModel(nodeBtn).BorderBox.X, precision: 1);
            Assert.Equal(55f, arena.GetBoxModel(nodeBtn).BorderBox.Y, precision: 1);
            Assert.Equal(3f, arena.GetLayoutSpec(segDiv).FlexGrow, precision: 2);

            // Dynamic class toggle triggers __RefreshExtendedLayout; inline left/top must survive!
            using (scheduler.EnterScope())
            {
                type.GetProperty("Highlight")!.SetValue(comp, true);
                type.GetProperty("X")!.SetValue(comp, 90f);
                type.GetProperty("Y")!.SetValue(comp, 110f);
                type.GetProperty("Weight")!.SetValue(comp, 5f);
                scheduler.FlushFrame();
            }
            layout.ComputeLayout(arena, root, 300f, 200f);

            Assert.Equal(90f, arena.GetBoxModel(nodeBtn).BorderBox.X, precision: 1);
            Assert.Equal(110f, arena.GetBoxModel(nodeBtn).BorderBox.Y, precision: 1);
            Assert.Equal(5f, arena.GetLayoutSpec(segDiv).FlexGrow, precision: 2);

            comp.Unmount(arena);
            comp.Dispose();
        }
        finally
        {
            alc.Unload();
        }
    }
}

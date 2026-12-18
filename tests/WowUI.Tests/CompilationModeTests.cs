extern alias WowUiCompiler;

using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using WowUI.Core;
using Xunit;
using WowUiGeneratorSteps = WowUiCompiler::WowUI.Compiler.WowUiGeneratorSteps;
using WowUiSourceGenerator = WowUiCompiler::WowUI.Compiler.WowUiSourceGenerator;

namespace WowUI.Tests;

/// <summary>
/// Verifies user-configurable AOT / JIT / TrimmedJit compilation mode resolution,
/// MSBuild <c>buildTransitive</c> symbol injection, <see cref="WowRuntimeFeatures"/>,
/// and <see cref="WowUiSourceGenerator"/> mode awareness with incremental caching preserved.
/// </summary>
public sealed class CompilationModeTests
{
    [Theory]
    [InlineData(null, false, false, WowCompilationMode.Jit)]
    [InlineData("", false, false, WowCompilationMode.Jit)]
    [InlineData("Auto", false, false, WowCompilationMode.Jit)]
    [InlineData("Auto", true, false, WowCompilationMode.Aot)]
    [InlineData("Auto", false, true, WowCompilationMode.TrimmedJit)]
    [InlineData("Auto", true, true, WowCompilationMode.Aot)]
    [InlineData("Aot", false, false, WowCompilationMode.Aot)]
    [InlineData("aot", false, false, WowCompilationMode.Aot)]
    [InlineData("Jit", true, true, WowCompilationMode.Jit)]
    [InlineData("jit", true, false, WowCompilationMode.Jit)]
    [InlineData("TrimmedJit", true, false, WowCompilationMode.TrimmedJit)]
    [InlineData("trimmed", false, false, WowCompilationMode.TrimmedJit)]
    public void ResolveCompilationMode_RespectsExplicitOverridesAndAutoPublishAotFallback(
        string? configuredMode,
        bool publishAot,
        bool publishTrimmed,
        WowCompilationMode expected)
    {
        var actual = WowRuntimeFeatures.ResolveCompilationMode(configuredMode, publishAot, publishTrimmed);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void RuntimeFeaturesAndMsBuildDefineConstants_ReportJitInsideTestHost()
    {
        Assert.False(WowRuntimeFeatures.IsAotCompiled);
        Assert.True(WowRuntimeFeatures.IsDynamicCodeSupported);
        Assert.Equal(WowCompilationMode.Jit, WowRuntimeFeatures.Mode);

#if WOWUI_JIT
        var jitSymbolDefined = true;
#else
        var jitSymbolDefined = false;
#endif
        Assert.True(jitSymbolDefined, "Expected WOWUI_JIT DefineConstant to be injected by WowUI.Core.targets for non-AOT projects.");
    }

    [Theory]
    [InlineData("Aot", null, null, "// WowUI Compilation Mode: Aot")]
    [InlineData("Jit", "true", null, "// WowUI Compilation Mode: Jit")]
    [InlineData("TrimmedJit", null, null, "// WowUI Compilation Mode: TrimmedJit")]
    [InlineData("Auto", "true", null, "// WowUI Compilation Mode: Aot")]
    [InlineData("Auto", "false", "true", "// WowUI Compilation Mode: TrimmedJit")]
    [InlineData("Auto", "false", "false", "// WowUI Compilation Mode: Jit")]
    public void WowUiSourceGenerator_ReadsBuildCompilationModeAndPreservesIncrementalCaching(
        string configuredMode,
        string? publishAot,
        string? publishTrimmed,
        string expectedHeader)
    {
        const string wowuiSource = """
            @namespace WowUI.Tests.ModeProbe
            <template>
              <div><text>Mode Probe</text></div>
            </template>
            """;

        var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.WowUICompilationMode"] = configuredMode
        };
        if (publishAot is not null) props["build_property.PublishAot"] = publishAot;
        if (publishTrimmed is not null) props["build_property.PublishTrimmed"] = publishTrimmed;

        var generator = new WowUiSourceGenerator().AsSourceGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator],
            additionalTexts: [new InMemoryAdditionalText("ModeProbe.wowui", wowuiSource)],
            optionsProvider: new DictionaryAnalyzerConfigOptionsProvider(props),
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        var comp1 = CSharpCompilation.Create("ModeProbeAsm", [CSharpSyntaxTree.ParseText("public sealed class A {}")]);
        driver = driver.RunGenerators(comp1);
        var run1 = driver.GetRunResult();

        Assert.Single(run1.GeneratedTrees);
        var emittedText = run1.GeneratedTrees[0].GetText().ToString();
        Assert.Contains(expectedHeader, emittedText, StringComparison.Ordinal);

        // Editing an unrelated C# file must still hit Roslyn's incremental cache with zero re-emission!
        var comp2 = comp1.AddSyntaxTrees(CSharpSyntaxTree.ParseText("public sealed class Unrelated {}"));
        driver = driver.RunGenerators(comp2);
        var run2 = driver.GetRunResult();
        var emittedSteps = run2.Results[0].TrackedSteps[WowUiGeneratorSteps.EmittedOutput];
        Assert.All(emittedSteps, s => Assert.All(s.Outputs, o => Assert.Equal(IncrementalStepRunReason.Cached, o.Reason)));
    }

    private sealed class InMemoryAdditionalText(string path, string text) : AdditionalText
    {
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text, Encoding.UTF8);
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
}

extern alias WowUiCompiler;

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using WowUI.AntDesign;
using WowUI.Compiler.Core;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Demo.Shared.Interop.Pages.Owner;
using WowUI.HotReload;
using WowUI.LanguageServer;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Xunit;

using WowUiGeneratorSteps = WowUiCompiler::WowUI.Compiler.WowUiGeneratorSteps;
using WowUiSourceGenerator = WowUiCompiler::WowUI.Compiler.WowUiSourceGenerator;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive end-to-end integration test suite covering every layer of Track 2:
/// compiled <c>.svg</c> <c>@import</c> components, Roslyn incremental caching and diagnostics
/// (<c>WOW021</c>/<c>WOW022</c>/<c>WOW023</c>/<c>WOW027</c>/<c>WOW031</c>), <see cref="SvgAssetParser"/>,
/// runtime <see cref="SvgDocumentParser"/> + <see cref="SvgIcon"/> + <see cref="Ui.Svg(string, float, ColorRgba?)"/>,
/// CSS <c>font-family</c> inheritance/layout/rendering/fallback, <see cref="FontIcon"/> + <see cref="Ui.FontIcon(string, string, float, ColorRgba?)"/>,
/// LSP <c>.svg</c> &amp; <c>font-family</c>, and HotReload <c>font-family</c> &amp; <c>.svg</c> dependency watching.
/// </summary>
public sealed class SvgAndFontIconTests
{
    private static readonly MetadataReference[] CoreReferences = BuildCoreMetadataReferences();
    private static readonly string[] FluentFallbackChain = ["FluentIcons"];
    private static readonly string[] ExpectedSvgComponentProps =
    [
        "Size",
        "Width",
        "Height",
        "Color",
        "Rotate",
        "ClassName",
        "OnClick"
    ];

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

    private sealed class CapturingRenderBackend : IRenderBackend
    {
        public string BackendName => "CapturingTestBackend";
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
        public DisplayList? LastSubmittedList { get; private set; }

        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
        {
            var copy = new DisplayList();
            copy.CopyFrom(displayList);
            LastSubmittedList = copy;
        }

        public GpuCacheStats GetCacheStats() => default;

        public void Dispose()
        {
        }
    }

    private sealed class SpyTextMeasurer : ITextMeasurer
    {
        public List<TextMeasureRequest> Requests { get; } = [];

        public bool IsNativeBacked => false;

        public TextMetrics Measure(in TextMeasureRequest request)
        {
            Requests.Add(request);
            return EstimatedTextMeasurer.Instance.Measure(in request);
        }
    }

    private sealed class FakeTimeProvider : TimeProvider
    {
        private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => FixedUtcNow;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            => NoOpTimer.Instance;

        private sealed class NoOpTimer : ITimer
        {
            public static readonly NoOpTimer Instance = new();

            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class IconHostFixtureComponent : WowComponent
    {
        public static readonly ComponentStyleKey StyleKey =
            ComponentStyleKey.Register("SvgAndFontIconTests.HotReload.IconHost");

        public NodeId GlyphNode { get; private set; } = NodeId.None;

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var arena = ctx.Arena;
            var root = ctx.CreateElement(ElementTag.Div, "div");
            StyleResolver.SetNodeScope(arena, root, StyleKey.ScopeId);
            arena.ToggleClass(root, CssAtomRegistry.Intern("host"), true);

            var glyph = ctx.CreateElement(ElementTag.Text, "text");
            StyleResolver.SetNodeScope(arena, glyph, StyleKey.ScopeId);
            arena.AppendChild(root, glyph);
            arena.ToggleClass(glyph, CssAtomRegistry.Intern("glyph"), true);
            arena.SetText(glyph, "\uE74E");
            GlyphNode = glyph;

            return root;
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
            typeof(AntButton),
            typeof(WowUI.ArcDesign.ArcGlobalToken)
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
            assemblyName: "WowUiSvgAndFontIconTestAssembly",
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

    private static List<NodeId> GetDirectChildren(NodeArena arena, NodeId parent)
    {
        var result = new List<NodeId>();
        var child = arena.GetTopology(parent).FirstChild;
        while (!child.IsNone)
        {
            result.Add(child);
            child = arena.GetTopology(child).NextSibling;
        }
        return result;
    }

    private static List<NodeId> CollectSubtreeNodes(NodeArena arena, NodeId root)
    {
        var result = new List<NodeId>();
        var stack = new Stack<NodeId>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            result.Add(node);
            var child = arena.GetTopology(node).FirstChild;
            while (!child.IsNone)
            {
                stack.Push(child);
                child = arena.GetTopology(child).NextSibling;
            }
        }
        return result;
    }

    private static void DrainScheduler(ReactiveScheduler scheduler)
    {
        for (var i = 0; i < 8; i++)
        {
            scheduler.FlushFrame();
            if (!scheduler.HasPendingFrameActions)
            {
                break;
            }
        }
    }

    private static string VirtualUri(string relativePath)
    {
        var full = Path.GetFullPath(Path.Combine(
            Path.GetTempPath(),
            "wowui-svg-fonticon-lsp-virtual",
            relativePath.Replace('/', Path.DirectorySeparatorChar)));
        return new Uri(full).AbsoluteUri;
    }

    private static bool SameUri(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
        {
            return false;
        }
        return string.Equals(
            Uri.UnescapeDataString(a),
            Uri.UnescapeDataString(b),
            StringComparison.OrdinalIgnoreCase);
    }

    private static LspPosition FindPosition(string text, string needle, int charOffset = 0)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        var idx = normalized.IndexOf(needle, StringComparison.Ordinal);
        Assert.True(idx >= 0, $"Needle '{needle}' not found in test fixture.");
        var target = idx + charOffset;
        var line = 0;
        var lineStart = 0;
        for (var i = 0; i < target; i++)
        {
            if (normalized[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }
        return new LspPosition(line, target - lineStart);
    }

    private static bool PathListContains(IReadOnlyCollection<string> paths, string expectedFullPath)
    {
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        var expected = Path.GetFullPath(expectedFullPath);
        foreach (var p in paths)
        {
            if (string.Equals(Path.GetFullPath(p), expected, comparison))
            {
                return true;
            }
        }
        return false;
    }

    // =========================================================================
    // 1. Compiled IconShowcase End-to-End Runtime + RenderFramePipeline
    // =========================================================================

    [Fact]
    public void IconShowcase_CompiledSvgAndFontIcon_RendersPathsTextReactiveUpdatesClicksAndUnmountsCleanly()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var styleCache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();

        var layout = new FlexLayoutEngine();
        using var backend = new CapturingRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        using var showcase = new IconShowcase();
        showcase.Mount(arena, root);
        showcase.ApplyTheme(arena, in theme, styleCache);
        DrainScheduler(scheduler);

        // Topology: div.icon-showcase -> [div.icon-row(PluginLogo, SaveIcon, FontIcon), text.glyph-sample]
        var showcaseChildren = GetDirectChildren(arena, showcase.RootNode);
        Assert.Equal(2, showcaseChildren.Count);

        var iconRow = showcaseChildren[0];
        var glyphSampleNode = showcaseChildren[1];
        Assert.Equal(ElementTag.Text, arena.GetTag(glyphSampleNode));

        var rowChildren = GetDirectChildren(arena, iconRow);
        Assert.Equal(3, rowChildren.Count);

        var pluginLogoNode = rowChildren[0];
        var saveIconNode = rowChildren[1];
        var fontIconNode = rowChildren[2];

        Assert.Equal(ElementTag.Path, arena.GetTag(pluginLogoNode));
        Assert.Equal(ElementTag.Path, arena.GetTag(saveIconNode));
        Assert.Equal(ElementTag.Text, arena.GetTag(fontIconNode));

        // 1. Verify VectorPathTable contains live multi-layer specs for BOTH <PluginLogo> (3 layers) and <SaveIcon> (5 layers)
        var pathTable = VectorPathTable.TryGetFor(arena);
        Assert.NotNull(pathTable);
        Assert.Equal(2, pathTable!.Count);

        Assert.True(pathTable.TryGet(arena, pluginLogoNode, out var logoSpec));
        Assert.NotNull(logoSpec);
        Assert.Equal(3, logoSpec!.Layers.Length);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, logoSpec.Layers[0].FillRgba);
        Assert.False(logoSpec.Layers[0].UseCurrentColorForFill);
        Assert.Equal(ColorRgba.FromHex("#FFFFFF").Packed, logoSpec.Layers[1].FillRgba);
        Assert.True(logoSpec.Layers[2].UseCurrentColorForFill);

        Assert.True(pathTable.TryGet(arena, saveIconNode, out var saveSpec));
        Assert.NotNull(saveSpec);
        Assert.Equal(5, saveSpec!.Layers.Length);
        for (var i = 0; i < saveSpec.Layers.Length; i++)
        {
            Assert.True(saveSpec.Layers[i].UseCurrentColorForStroke);
            Assert.Equal(2f, saveSpec.Layers[i].StrokeWidth, precision: 3);
            Assert.Equal(VectorStrokeCap.Round, saveSpec.Layers[i].StrokeCap);
            Assert.Equal(VectorStrokeJoin.Round, saveSpec.Layers[i].StrokeJoin);
        }

        Assert.Equal(28f, arena.GetLayoutSpec(pluginLogoNode).Width, precision: 2);
        Assert.Equal(28f, arena.GetLayoutSpec(pluginLogoNode).Height, precision: 2);
        Assert.Equal(16f, arena.GetLayoutSpec(saveIconNode).Width, precision: 2);
        Assert.Equal(16f, arena.GetLayoutSpec(saveIconNode).Height, precision: 2);

        // 2. Verify <SaveIcon> reactive Color and OnClick work end-to-end
        var initialAccent = ColorRgba.FromHex("#1677FF");
        Assert.Equal(initialAccent.Packed, arena.GetVisualStyle(saveIconNode).TextColorRgba);
        Assert.Equal(0, showcase.SaveClickCount.Value);

        arena.DispatchEvent(saveIconNode, EventKind.Click);
        arena.DispatchEvent(saveIconNode, EventKind.Click);
        DrainScheduler(scheduler);
        Assert.Equal(2, showcase.SaveClickCount.Value);

        var updatedAccent = ColorRgba.FromHex("#52C41A");
        showcase.AccentColor.Value = updatedAccent;
        DrainScheduler(scheduler);
        Assert.Equal(updatedAccent.Packed, arena.GetVisualStyle(saveIconNode).TextColorRgba);

        // 3. Verify <FontIcon> and .glyph-sample text node resolve "FluentIcons" and update reactively
        var fluentAtom = FontFamilyAtomRegistry.Intern("FluentIcons");
        Assert.True(fluentAtom != 0);

        Assert.Equal(fluentAtom, arena.GetVisualStyle(fontIconNode).FontFamilyAtom);
        Assert.Equal("FluentIcons", FontFamilyAtomRegistry.Resolve(arena.GetVisualStyle(fontIconNode).FontFamilyAtom));
        Assert.Equal("\uE74E", arena.GetText(fontIconNode));

        Assert.Equal(fluentAtom, arena.GetVisualStyle(glyphSampleNode).FontFamilyAtom);
        Assert.Equal("FluentIcons", StyleResolver.GetComputedStyle(arena, glyphSampleNode).FontFamily);
        Assert.Equal("\uE74E", arena.GetText(glyphSampleNode));

        showcase.Glyph.Value = "\uE710";
        DrainScheduler(scheduler);
        Assert.Equal("\uE710", arena.GetText(fontIconNode));
        Assert.Equal("\uE710", arena.GetText(glyphSampleNode));

        // 4. Run RenderFramePipeline -> assert DrawPath (resolved currentColor!) and DrawText (FontFamily == "FluentIcons")
        pipeline.TickFrame(root, 400f, 300f, 1f);
        Assert.NotNull(backend.LastSubmittedList);
        var commands = backend.LastSubmittedList!.Commands;

        var drawPaths = new List<DisplayListCommand>();
        var drawTexts = new List<DisplayListCommand>();
        for (var i = 0; i < commands.Count; i++)
        {
            if (commands[i].Kind == DisplayListCommandKind.DrawPath)
            {
                drawPaths.Add(commands[i]);
            }
            else if (commands[i].Kind == DisplayListCommandKind.DrawText)
            {
                drawTexts.Add(commands[i]);
            }
        }

        // 3 layers from <PluginLogo> + 5 layers from <SaveIcon>
        Assert.Equal(8, drawPaths.Count);
        Assert.All(drawPaths, cmd =>
        {
            Assert.False(cmd.VectorPath.UseCurrentColorForFill);
            Assert.False(cmd.VectorPath.UseCurrentColorForStroke);
        });

        var saveDrawPaths = drawPaths.Where(c => c.VectorPath.StrokeRgba == updatedAccent.Packed).ToList();
        Assert.Equal(5, saveDrawPaths.Count);

        Assert.Contains(drawPaths, c => c.VectorPath.FillRgba == ColorRgba.FromHex("#1677FF").Packed);
        Assert.Contains(drawPaths, c => c.VectorPath.FillRgba == ColorRgba.FromHex("#FFFFFF").Packed);
        var expectedLogoCurrentColor = arena.GetVisualStyle(pluginLogoNode).TextColorRgba;
        Assert.Contains(drawPaths, c => c.VectorPath.FillRgba == expectedLogoCurrentColor && c.VectorPath.StrokeWidth == 0f);

        Assert.Equal(2, drawTexts.Count);
        Assert.All(drawTexts, cmd =>
        {
            Assert.Equal("\uE710", cmd.Text);
            Assert.NotNull(cmd.TextStyle);
            Assert.Equal("FluentIcons", cmd.TextStyle!.FontFamily);
        });

        // 5. Unmount(arena) -> VectorPathTable cleared, arena.ActiveCount == 1, zero leaked subscriptions/effects
        showcase.Unmount(arena);
        DrainScheduler(scheduler);

        Assert.Equal(0, VectorPathTable.TryGetFor(arena)?.Count ?? 0);
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, showcase.AccentColor.SubscriberCount);
        Assert.Equal(0, showcase.Glyph.SubscriberCount);
        Assert.Equal(0, showcase.SaveClickCount.SubscriberCount);
    }

    // =========================================================================
    // 2. Compile-Time .svg Roslyn Incremental Caching, Diagnostics & SvgAssetParser
    // =========================================================================

    [Fact]
    public void SourceGenerator_SvgIncrementalCaching_EditsIsolateImportersAndSkipUnimportedSvgs()
    {
        const string pagePath = "C:/proj/Pages/Page.wowui";
        const string logoPath = "C:/proj/Pages/assets/logo.svg";
        const string unusedPath = "C:/proj/Pages/assets/unused.svg";

        const string pageSrc = """
            @namespace SvgCacheTest;
            @import LogoIcon = "./assets/logo.svg";

            @component Page {
                return (
                    <div class="box">
                        <LogoIcon Size={24f} />
                    </div>
                );
            }
            """;

        const string logoV1 = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24">
              <path d="M2 2 L22 22" stroke="currentColor" stroke-width="2" />
            </svg>
            """;

        const string logoV2 = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24">
              <path d="M4 12 L10 18 L20 6" stroke="currentColor" stroke-width="2" />
              <circle cx="12" cy="12" r="9" fill="none" stroke="#1677FF" stroke-width="2" />
            </svg>
            """;

        const string unusedV1 = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24">
              <rect x="0" y="0" width="24" height="24" fill="#FF0000" />
            </svg>
            """;

        const string unusedV2 = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24">
              <circle cx="12" cy="12" r="10" fill="#00FF00" />
            </svg>
            """;

        var comp = CreateTestCompilation(("C:/proj/Seed.cs", "namespace SvgCacheTest { public static class Seed {} }"));
        var pageText = new InMemoryAdditionalText(pagePath, pageSrc);
        var logoTextV1 = new InMemoryAdditionalText(logoPath, logoV1);
        var unusedTextV1 = new InMemoryAdditionalText(unusedPath, unusedV1);

        GeneratorDriver driver = CreateGeneratorDriver(
            [pageText, logoTextV1, unusedTextV1],
            projectDir: "C:/proj",
            trackSteps: true);

        // Run 1: Initial compilation -> Page.wowui and logo.svg emit; unused.svg does NOT emit
        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out var outComp1, out var genDiags1);
        Assert.Empty(genDiags1);
        Assert.Empty(outComp1.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var run1 = driver.GetRunResult().Results[0];
        Assert.Single(run1.GeneratedSources, s => s.HintName.EndsWith(".svg.g.cs", StringComparison.Ordinal));
        Assert.Contains(run1.GeneratedSources, s => s.HintName.Contains("Logo_", StringComparison.Ordinal));
        Assert.DoesNotContain(run1.GeneratedSources, s => s.HintName.Contains("Unused_", StringComparison.Ordinal));
        Assert.Equal(IncrementalStepRunReason.New, Assert.Single(GetStepReasons(run1, WowUiGeneratorSteps.EmittedOutput)));
        Assert.Equal(IncrementalStepRunReason.New, Assert.Single(GetStepReasons(run1, WowUiGeneratorSteps.SvgEmittedOutput)));

        // Run 2: Edit paths inside logo.svg -> SvgEmittedOutput is Modified while Page.wowui stays Cached!
        var logoTextV2 = new InMemoryAdditionalText(logoPath, logoV2);
        driver = driver.ReplaceAdditionalText(logoTextV1, logoTextV2);
        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out var outComp2, out var genDiags2);
        Assert.Empty(genDiags2);
        Assert.Empty(outComp2.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var run2 = driver.GetRunResult().Results[0];
        Assert.Equal(IncrementalStepRunReason.Modified, Assert.Single(GetStepReasons(run2, WowUiGeneratorSteps.SvgEmittedOutput)));
        Assert.Equal(IncrementalStepRunReason.Cached, Assert.Single(GetStepReasons(run2, WowUiGeneratorSteps.EmittedOutput)));

        var updatedSvgGen = Assert.Single(run2.GeneratedSources, s => s.HintName.EndsWith(".svg.g.cs", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains("0xFF1677FFu", updatedSvgGen, StringComparison.Ordinal);

        // Run 3: Edit unimported unused.svg -> STILL no .svg.g.cs emitted for unused.svg, Page.wowui and logo.svg stay Cached!
        var unusedTextV2 = new InMemoryAdditionalText(unusedPath, unusedV2);
        driver = driver.ReplaceAdditionalText(unusedTextV1, unusedTextV2);
        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out var outComp3, out var genDiags3);
        Assert.Empty(genDiags3);
        Assert.Empty(outComp3.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var run3 = driver.GetRunResult().Results[0];
        Assert.Single(run3.GeneratedSources, s => s.HintName.EndsWith(".svg.g.cs", StringComparison.Ordinal));
        Assert.DoesNotContain(run3.GeneratedSources, s => s.HintName.Contains("Unused_", StringComparison.Ordinal));
        Assert.Equal(IncrementalStepRunReason.Cached, Assert.Single(GetStepReasons(run3, WowUiGeneratorSteps.EmittedOutput)));
        Assert.Equal(IncrementalStepRunReason.Cached, Assert.Single(GetStepReasons(run3, WowUiGeneratorSteps.SvgEmittedOutput)));
    }

    [Fact]
    public void SourceGenerator_SvgDiagnostics_ReportsWow021Wow022Wow023Wow027AndWow031WithExactLocations()
    {
        const string validSvg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24">
              <circle cx="12" cy="12" r="8" fill="currentColor" />
            </svg>
            """;

        const string brokenSvg =
            "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\">\n" +
            "  <rect x=\"1\" y=\"1\" width=\"20\" height=\"20\" />\n" +
            "  <path d=\"M0 0 L10 10\"\n" +
            "</svg>\n";

        const string emptySvg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\"></svg>\n";

        const string warnSvg =
            "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\">\n" +
            "  <filter id=\"blur\" />\n" +
            "  <script>alert(1)</script>\n" +
            "  <path d=\"M2 2 L22 22\" stroke=\"#1677FF\" stroke-width=\"2\" />\n" +
            "</svg>\n";

        const string diagnosticsPage = """
            @namespace SvgDiagTest;
            @import "./missing.svg";
            @import "../../../escape.svg";
            @import "https://example.com/remote.svg";
            @import "./Logo.svg";
            @import DupAlias = "./a.svg";
            @import DupAlias = "./b.svg";
            @import BrokenIcon = "./broken.svg";
            @import EmptyIcon = "./empty.svg";

            @component DiagPage {
                return (
                    <div class="box" />
                );
            }
            """;

        const string warnPage = """
            @namespace SvgDiagTest;
            @import WarnIcon = "./warn.svg";

            @component WarnPage {
                return (
                    <div class="box">
                        <WarnIcon Size={20f} />
                    </div>
                );
            }
            """;

        const string pagePath = "C:/proj/pages/DiagPage.wowui";
        const string warnPagePath = "C:/proj/pages/WarnPage.wowui";
        const string logoPath = "C:/proj/pages/logo.svg";
        const string aPath = "C:/proj/pages/a.svg";
        const string bPath = "C:/proj/pages/b.svg";
        const string brokenPath = "C:/proj/pages/broken.svg";
        const string emptyPath = "C:/proj/pages/empty.svg";
        const string warnPath = "C:/proj/pages/warn.svg";

        var comp = CreateTestCompilation(("C:/proj/Seed.cs", "namespace SvgDiagTest { public static class Seed {} }"));
        GeneratorDriver diagDriver = CreateGeneratorDriver(
            [
                new InMemoryAdditionalText(pagePath, diagnosticsPage),
                new InMemoryAdditionalText(logoPath, validSvg),
                new InMemoryAdditionalText(aPath, validSvg),
                new InMemoryAdditionalText(bPath, validSvg),
                new InMemoryAdditionalText(brokenPath, brokenSvg),
                new InMemoryAdditionalText(emptyPath, emptySvg)
            ],
            projectDir: "C:/proj");

        diagDriver = diagDriver.RunGenerators(comp);
        var diagRun = diagDriver.GetRunResult();
        var genDiags = diagRun.Diagnostics;
        var runResult = diagRun.Results[0];

        // WOW021: missing .svg
        var wow021 = Assert.Single(genDiags, d => d.Id == "WOW021");
        Assert.Equal(DiagnosticSeverity.Error, wow021.Severity);
        Assert.Contains("missing.svg", wow021.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);

        // WOW022: escaping + remote .svg
        var wow022 = genDiags.Where(d => d.Id == "WOW022").ToList();
        Assert.Equal(2, wow022.Count);
        Assert.All(wow022, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
        Assert.Contains(wow022, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("escape.svg", StringComparison.Ordinal));
        Assert.Contains(wow022, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("https://example.com/remote.svg", StringComparison.Ordinal));

        // WOW023: case mismatch ./Logo.svg vs logo.svg
        var wow023 = Assert.Single(genDiags, d => d.Id == "WOW023");
        Assert.Equal(DiagnosticSeverity.Error, wow023.Severity);
        Assert.Contains("logo.svg", wow023.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);

        // WOW027: duplicate alias collision DupAlias
        var wow027 = Assert.Single(genDiags, d => d.Id == "WOW027");
        Assert.Equal(DiagnosticSeverity.Error, wow027.Severity);
        Assert.Contains("DupAlias", wow027.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);

        // WOW031: malformed XML error mapped straight to broken.svg + line/col
        var brokenDiag = Assert.Single(genDiags, d => d.Id == "WOW031" && d.Location.GetLineSpan().Path == brokenPath);
        Assert.Equal(DiagnosticSeverity.Error, brokenDiag.Severity);
        Assert.True(brokenDiag.Location.GetLineSpan().StartLinePosition.Line >= 2);
        Assert.DoesNotContain(runResult.GeneratedSources, s => s.HintName.Contains("Broken_", StringComparison.Ordinal));

        // WOW031: empty SVG error mapped straight to empty.svg
        var emptyDiag = Assert.Single(genDiags, d => d.Id == "WOW031" && d.Location.GetLineSpan().Path == emptyPath);
        Assert.Equal(DiagnosticSeverity.Error, emptyDiag.Severity);
        Assert.Equal(0, emptyDiag.Location.GetLineSpan().StartLinePosition.Line);
        Assert.DoesNotContain(runResult.GeneratedSources, s => s.HintName.Contains("Empty_", StringComparison.Ordinal));

        // WOW031: <filter> (line 2 -> 0-based line 1) & <script> (line 3 -> 0-based line 2) warnings on warn.svg
        GeneratorDriver warnDriver = CreateGeneratorDriver(
            [
                new InMemoryAdditionalText(warnPagePath, warnPage),
                new InMemoryAdditionalText(warnPath, warnSvg)
            ],
            projectDir: "C:/proj");

        warnDriver = warnDriver.RunGeneratorsAndUpdateCompilation(comp, out var warnOutComp, out var warnGenDiags);
        var warnRunResult = warnDriver.GetRunResult().Results[0];

        var warnDiags = warnGenDiags.Where(d => d.Id == "WOW031" && d.Location.GetLineSpan().Path == warnPath).ToList();
        Assert.Equal(2, warnDiags.Count);
        Assert.All(warnDiags, d => Assert.Equal(DiagnosticSeverity.Warning, d.Severity));

        var filterWarn = Assert.Single(warnDiags, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("filter", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(1, filterWarn.Location.GetLineSpan().StartLinePosition.Line);
        Assert.True(filterWarn.Location.GetLineSpan().StartLinePosition.Character >= 2);

        var scriptWarn = Assert.Single(warnDiags, d => d.GetMessage(CultureInfo.InvariantCulture).Contains("script", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(2, scriptWarn.Location.GetLineSpan().StartLinePosition.Line);
        Assert.True(scriptWarn.Location.GetLineSpan().StartLinePosition.Character >= 2);

        // WarnIcon still emits cleanly and compiles with 0 C# errors!
        Assert.Contains(warnRunResult.GeneratedSources, s => s.HintName.Contains("Warn_", StringComparison.Ordinal));
        Assert.Empty(warnOutComp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void SvgAssetParser_RejectsDtdXxeAndConvertsAllPrimitivesArcsAndTransforms()
    {
        // 1. DTD / XXE rejection -> WOW031 error, zero layers
        const string xxeSvg =
            "<!DOCTYPE foo [<!ENTITY xxe SYSTEM \"file:///etc/passwd\">]>\n" +
            "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\">\n" +
            "  <path d=\"M0 0 L24 24\" />\n" +
            "</svg>\n";

        var xxeDoc = SvgAssetParser.Parse("assets/xxe.svg", xxeSvg);
        Assert.True(xxeDoc.HasErrors);
        Assert.Empty(xxeDoc.Layers);
        var xxeDiag = Assert.Single(xxeDoc.Diagnostics, d => d.Code == SvgAssetParser.DiagnosticCode);
        Assert.Equal(WowDiagnosticSeverity.Error, xxeDiag.Severity);

        // 2. All primitives + arc + chained <g transform="translate(...) scale(...) rotate(...)">
        const string primitivesSvg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 48">
              <rect x="2" y="3" width="12" height="10" rx="2" fill="#1677FF" />
              <circle cx="24" cy="12" r="5" fill="#52C41A" />
              <ellipse cx="42" cy="12" rx="6" ry="3" fill="#FAAD14" />
              <line x1="2" y1="24" x2="20" y2="30" stroke="#FF4D4F" stroke-width="2" stroke-linecap="round" />
              <polyline points="22,24 28,32 34,24" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linejoin="round" />
              <polygon points="44,22 54,34 38,34" fill="currentColor" />
              <g transform="translate(4, 6) scale(2) rotate(90)">
                <path d="M0 0 A4 4 0 0 1 8 0 L8 4 Z" fill="#722ED1" />
              </g>
            </svg>
            """;

        var doc = SvgAssetParser.Parse("assets/all-shapes.svg", primitivesSvg);
        Assert.False(doc.HasErrors);
        Assert.Empty(doc.Diagnostics);
        Assert.Equal(64f, doc.ViewBoxWidth, precision: 2);
        Assert.Equal(48f, doc.ViewBoxHeight, precision: 2);
        Assert.Equal(7, doc.Layers.Count);

        // Verify every baked PathData parses cleanly with VectorPath.ParseSvg
        var parsedPaths = new VectorPath[doc.Layers.Count];
        for (var i = 0; i < doc.Layers.Count; i++)
        {
            parsedPaths[i] = VectorPath.ParseSvg(doc.Layers[i].PathData);
            Assert.True(parsedPaths[i].VerbCount > 0, $"Layer {i} produced empty VectorPath.");
        }

        // Layer 0: rounded <rect rx="2"> -> contains CubicTo and Close
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, doc.Layers[0].FillRgba);
        Assert.True(parsedPaths[0].Verbs.IndexOf(VectorPathVerb.CubicTo) >= 0);
        Assert.Equal(VectorPathVerb.Close, parsedPaths[0].Verbs[^1]);

        // Layer 1 & 2: <circle> and <ellipse> -> closed cubic curves
        Assert.Equal(ColorRgba.FromHex("#52C41A").Packed, doc.Layers[1].FillRgba);
        Assert.True(parsedPaths[1].Verbs.IndexOf(VectorPathVerb.CubicTo) >= 0);
        Assert.Equal(VectorPathVerb.Close, parsedPaths[1].Verbs[^1]);
        Assert.Equal(ColorRgba.FromHex("#FAAD14").Packed, doc.Layers[2].FillRgba);
        Assert.True(parsedPaths[2].Verbs.IndexOf(VectorPathVerb.CubicTo) >= 0);

        // Layer 3: <line> -> stroked, open path
        Assert.Equal(ColorRgba.FromHex("#FF4D4F").Packed, doc.Layers[3].StrokeRgba);
        Assert.Equal(2f, doc.Layers[3].StrokeWidth, precision: 3);
        Assert.Equal("Round", doc.Layers[3].StrokeCap);
        Assert.NotEqual(VectorPathVerb.Close, parsedPaths[3].Verbs[^1]);

        // Layer 4: <polyline> -> currentColor stroke, open path
        Assert.True(doc.Layers[4].UseCurrentColorForStroke);
        Assert.False(doc.Layers[4].UseCurrentColorForFill);
        Assert.Equal("Round", doc.Layers[4].StrokeJoin);
        Assert.NotEqual(VectorPathVerb.Close, parsedPaths[4].Verbs[^1]);

        // Layer 5: <polygon> -> currentColor fill, closed path
        Assert.True(doc.Layers[5].UseCurrentColorForFill);
        Assert.Equal(VectorPathVerb.Close, parsedPaths[5].Verbs[^1]);

        // Layer 6: transformed <path> with A arc -> baked CubicTo + MoveTo(0, 0) transformed to (4, 6)
        Assert.Equal(ColorRgba.FromHex("#722ED1").Packed, doc.Layers[6].FillRgba);
        Assert.Equal(VectorPathVerb.MoveTo, parsedPaths[6].Verbs[0]);
        Assert.Equal(4f, parsedPaths[6].Points[0], precision: 2);
        Assert.Equal(6f, parsedPaths[6].Points[1], precision: 2);
        Assert.True(parsedPaths[6].Verbs.IndexOf(VectorPathVerb.CubicTo) >= 0);
        Assert.Equal(VectorPathVerb.Close, parsedPaths[6].Verbs[^1]);

        // DeriveComponentNameFromFilePath checks
        Assert.Equal("SaveIcon", SvgAssetParser.DeriveComponentNameFromFilePath("./assets/save-icon.svg"));
        Assert.Equal("LogoMark", SvgAssetParser.DeriveComponentNameFromFilePath("logo_mark.svg"));
        Assert.Equal("Svg24Badge", SvgAssetParser.DeriveComponentNameFromFilePath("24-badge.svg"));
    }

    // =========================================================================
    // 3. Runtime SvgDocumentParser + SvgIcon + Ui.Svg
    // =========================================================================

    [Fact]
    public void SvgDocumentParser_ParsesMultiLayerCurrentColorWarningsAndRejectsDtdXxe()
    {
        const string multiLayerSvg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="2 4 48 24">
              <filter id="glow" />
              <rect x="2" y="4" width="20" height="16" rx="3" fill="#1677FF" />
              <g transform="translate(26, 4)">
                <path d="M2 10 L8 16 L18 4" fill="none" stroke="currentColor" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round" />
              </g>
            </svg>
            """;

        var parsed = SvgDocumentParser.Parse(multiLayerSvg);
        Assert.True(parsed.Succeeded);
        Assert.Null(parsed.ErrorMessage);
        Assert.Equal(2f, parsed.ViewBoxX, precision: 2);
        Assert.Equal(4f, parsed.ViewBoxY, precision: 2);
        Assert.Equal(48f, parsed.ViewBoxWidth, precision: 2);
        Assert.Equal(24f, parsed.ViewBoxHeight, precision: 2);
        Assert.NotNull(parsed.Spec);
        Assert.Equal(2, parsed.Spec!.Layers.Length);

        var layer0 = parsed.Spec.Layers[0];
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, layer0.FillRgba);
        Assert.False(layer0.UseCurrentColorForFill);
        Assert.Equal(48f, layer0.ViewBoxWidth, precision: 2);
        Assert.Equal(24f, layer0.ViewBoxHeight, precision: 2);

        var layer1 = parsed.Spec.Layers[1];
        Assert.True(layer1.UseCurrentColorForStroke);
        Assert.False(layer1.UseCurrentColorForFill);
        Assert.Equal(2.5f, layer1.StrokeWidth, precision: 2);
        Assert.Equal(VectorStrokeCap.Round, layer1.StrokeCap);
        Assert.Equal(VectorStrokeJoin.Round, layer1.StrokeJoin);
        Assert.Equal(28f, layer1.Path.Points[0], precision: 2); // 2 + translate(26)
        Assert.Equal(14f, layer1.Path.Points[1], precision: 2); // 10 + translate(4)

        Assert.Contains(parsed.Warnings, w => w.Contains("filter", StringComparison.OrdinalIgnoreCase));

        // DTD / XXE prohibition
        const string xxeSvg =
            "<!DOCTYPE svg [<!ENTITY xxe SYSTEM \"file:///etc/hosts\">]>" +
            "<svg viewBox=\"0 0 24 24\"><rect x=\"0\" y=\"0\" width=\"24\" height=\"24\" /></svg>";
        var xxeResult = SvgDocumentParser.Parse(xxeSvg);
        Assert.False(xxeResult.Succeeded);
        Assert.Null(xxeResult.Spec);
        Assert.NotNull(xxeResult.ErrorMessage);
        Assert.False(SvgDocumentParser.TryParse(xxeSvg, out var xxeSpec));
        Assert.Null(xxeSpec);
    }

    [Fact]
    public void SvgIconAndUiSvg_MountSpecXmlAspectRatioReactivePropsFallbackAndZeroLeakUnmount()
    {
        const string wideSvgXml = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 48 24">
              <rect x="2" y="2" width="44" height="20" rx="4" fill="currentColor" />
              <circle cx="36" cy="12" r="4" fill="#FFFFFF" />
            </svg>
            """;

        var preBuiltResult = SvgDocumentParser.Parse(wideSvgXml);
        Assert.True(preBuiltResult.Succeeded);
        var preBuiltSpec = preBuiltResult.Spec!;

        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var clicks = 0;

        // 1. SvgIcon via SvgXml -> aspect-ratio sizing (48x24 with Size = 48 -> 48x24), reactive Color/Rotate/OnClick, invalid XML fallback, pre-built Spec
        using (var icon = new SvgIcon
        {
            SvgXml = wideSvgXml,
            Size = 48f,
            Color = ColorRgba.FromHex("#1677FF"),
            Rotate = 30f,
            ClassName = "hero-svg",
            OnClick = () => clicks++
        })
        {
            icon.Mount(arena, root);
            DrainScheduler(scheduler);

            var node = icon.RootNode;
            Assert.Equal(ElementTag.Path, arena.GetTag(node));

            var table = VectorPathTable.TryGetFor(arena);
            Assert.NotNull(table);
            Assert.True(table!.TryGet(arena, node, out var mountedSpec));
            Assert.Equal(2, mountedSpec!.Layers.Length);

            // Aspect-ratio sizing: 48x24 viewBox with Size=48 -> 48x24
            Assert.Equal(48f, arena.GetLayoutSpec(node).Width, precision: 2);
            Assert.Equal(24f, arena.GetLayoutSpec(node).Height, precision: 2);
            Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena.GetVisualStyle(node).TextColorRgba);
            Assert.Equal(30f, StyleResolver.GetComputedStyle(arena, node).RotationDeg, precision: 2);
            Assert.Contains(CssAtomRegistry.Intern("hero-svg"), arena.GetClassAtoms(node));

            // Click callback
            arena.DispatchEvent(node, EventKind.Click);
            Assert.Equal(1, clicks);

            // Reactive Color, Rotate, and proportional Width override
            icon.Color = ColorRgba.FromHex("#FF4D4F");
            icon.Rotate = 90f;
            icon.Width = 24f;
            DrainScheduler(scheduler);

            Assert.Equal(ColorRgba.FromHex("#FF4D4F").Packed, arena.GetVisualStyle(node).TextColorRgba);
            Assert.Equal(90f, StyleResolver.GetComputedStyle(arena, node).RotationDeg, precision: 2);
            Assert.Equal(24f, arena.GetLayoutSpec(node).Width, precision: 2);
            Assert.Equal(12f, arena.GetLayoutSpec(node).Height, precision: 2);

            // Invalid XML gracefully clears VectorPathTable entry without throwing
            icon.SvgXml = "<svg><unclosed";
            DrainScheduler(scheduler);
            Assert.False(table.TryGet(arena, node, out _));
            Assert.Equal(0, table.Count);

            // Switching to pre-built Spec attaches immediately
            icon.Width = null;
            icon.Size = 48f;
            icon.Spec = preBuiltSpec;
            DrainScheduler(scheduler);
            Assert.True(table.TryGet(arena, node, out var specAfterSwitch));
            Assert.Same(preBuiltSpec, specAfterSwitch);
            Assert.Equal(48f, arena.GetLayoutSpec(node).Width, precision: 2);
            Assert.Equal(24f, arena.GetLayoutSpec(node).Height, precision: 2);

            // Zero-leak unmount
            icon.Unmount(arena);
            DrainScheduler(scheduler);
            Assert.Equal(0, table.Count);
            Assert.Equal(1, arena.ActiveCount);
            Assert.Equal(0, scheduler.ActiveEffectsCount);
        }

        // 2. Pure C# Ui.Svg(xml) + Ui.Svg(spec) + invalid Ui.Svg("<broken") with zero-leak teardown
        var xmlRef = new NodeRef();
        var specRef = new NodeRef();
        var invalidRef = new NodeRef();
        var accent = ColorRgba.FromHex("#722ED1");

        using (var host = Ui.CreateComponent(() =>
            Ui.Div(b =>
            {
                b.Add(Ui.Svg(wideSvgXml, size: 48f, color: accent).Ref(xmlRef));
                b.Add(Ui.Svg(preBuiltSpec, size: 32f, color: accent).Ref(specRef));
                b.Add(Ui.Svg("<not-valid-svg", size: 20f).Ref(invalidRef));
            })))
        {
            host.Mount(arena, root);
            DrainScheduler(scheduler);

            var table = VectorPathTable.TryGetFor(arena);
            Assert.NotNull(table);
            Assert.Equal(2, table!.Count);

            Assert.True(table.TryGet(arena, xmlRef.Current, out var xmlSpec));
            Assert.Equal(2, xmlSpec!.Layers.Length);
            Assert.Equal(48f, arena.GetLayoutSpec(xmlRef.Current).Width, precision: 2);
            Assert.Equal(24f, arena.GetLayoutSpec(xmlRef.Current).Height, precision: 2);
            Assert.Equal(accent.Packed, arena.GetVisualStyle(xmlRef.Current).TextColorRgba);

            Assert.True(table.TryGet(arena, specRef.Current, out var directSpec));
            Assert.Same(preBuiltSpec, directSpec);
            Assert.Equal(32f, arena.GetLayoutSpec(specRef.Current).Width, precision: 2);
            Assert.Equal(16f, arena.GetLayoutSpec(specRef.Current).Height, precision: 2);

            Assert.False(table.TryGet(arena, invalidRef.Current, out _));
            Assert.Equal(20f, arena.GetLayoutSpec(invalidRef.Current).Width, precision: 2);
            Assert.Equal(20f, arena.GetLayoutSpec(invalidRef.Current).Height, precision: 2);

            host.Unmount(arena);
            DrainScheduler(scheduler);

            Assert.Equal(0, table.Count);
            Assert.Equal(1, arena.ActiveCount);
            Assert.Equal(0, scheduler.ActiveEffectsCount);
        }
    }

    // =========================================================================
    // 4. font-family Full Pipeline (Registry + Inheritance + Layout + Render + Fallback)
    // =========================================================================

    [Fact]
    public void FontFamilyAtomRegistry_NormalizesDeduplicatesCaseInsensitivelyAndRoundTrips()
    {
        Assert.Equal((ushort)0, FontFamilyAtomRegistry.Intern(null));
        Assert.Equal((ushort)0, FontFamilyAtomRegistry.Intern(string.Empty));
        Assert.Equal((ushort)0, FontFamilyAtomRegistry.Intern("   \t  "));
        Assert.Equal((ushort)0, FontFamilyAtomRegistry.Intern("\"\""));
        Assert.Equal((ushort)0, FontFamilyAtomRegistry.Intern("''"));
        Assert.Null(FontFamilyAtomRegistry.Resolve(0));
        Assert.False(FontFamilyAtomRegistry.TryGetAtom("   ", out var emptyAtom));
        Assert.Equal((ushort)0, emptyAtom);

        var atom1 = FontFamilyAtomRegistry.Intern("  \"WowTestGlyphIcons\"  ");
        var atom2 = FontFamilyAtomRegistry.Intern("'wowtestglyphicons'");
        var atom3 = FontFamilyAtomRegistry.Intern("WOWTESTGLYPHICONS");

        Assert.True(atom1 != 0);
        Assert.Equal(atom1, atom2);
        Assert.Equal(atom1, atom3);
        Assert.Equal("WowTestGlyphIcons", FontFamilyAtomRegistry.Resolve(atom1));
        Assert.True(FontFamilyAtomRegistry.TryGetAtom("\"wowtestglyphicons\"", out var foundAtom));
        Assert.Equal(atom1, foundAtom);
    }

    [Fact]
    public void FontFamily_CssInheritanceInlineOverrideLayoutMeasurementAndDisplayList_FlowEndToEnd()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var spyMeasurer = new SpyTextMeasurer();
        var layout = new FlexLayoutEngine(spyMeasurer);
        using var backend = new CapturingRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var parent = arena.CreateNode(ElementTag.Div, "Parent");
        var childText = arena.CreateNode(ElementTag.Text, "ChildText");
        var wrapper = arena.CreateNode(ElementTag.Div, "Wrapper");
        var grandChildText = arena.CreateNode(ElementTag.Text, "GrandChildText");

        arena.AppendChild(root, parent);
        arena.AppendChild(parent, childText);
        arena.AppendChild(parent, wrapper);
        arena.AppendChild(wrapper, grandChildText);

        arena.SetText(childText, "\uE74E");
        arena.SetText(grandChildText, "code");

        var clsRoot = CssAtomRegistry.Intern("ff-test-root");
        var clsMono = CssAtomRegistry.Intern("ff-test-mono");
        arena.ToggleClass(parent, clsRoot, true);
        arena.ToggleClass(grandChildText, clsMono, true);

        var css = new StyleSheetBuilder(scopeId: 0);
        css.Rule(clsRoot)
            .FontFamily("\"FluentIcons\"")
            .FontSize(18f);
        css.Rule(clsMono)
            .FontFamily("monospace");
        var sheet = css.Build();

        StyleResolver.ApplyStyleTree(arena, root, sheet);

        var fluentAtom = FontFamilyAtomRegistry.Intern("FluentIcons");
        var monoAtom = FontFamilyAtomRegistry.Intern("monospace");

        // 1. Inheritance to child <text> & override on grandchild
        Assert.Equal("FluentIcons", StyleResolver.GetComputedStyle(arena, childText).FontFamily);
        Assert.Equal(fluentAtom, arena.GetVisualStyle(childText).FontFamilyAtom);
        Assert.True(arena.GetVisualStyle(childText).FontFamilyAtom != 0);

        Assert.Equal("monospace", StyleResolver.GetComputedStyle(arena, grandChildText).FontFamily);
        Assert.Equal(monoAtom, arena.GetVisualStyle(grandChildText).FontFamilyAtom);

        // 2. Inline style override (style:fontFamily) overrides stylesheet and reverts cleanly on clear
        StyleResolver.SetInlineStyle(arena, grandChildText, new StyleDeclaration { FontFamily = "InlineCustomIcons" });
        Assert.Equal("InlineCustomIcons", StyleResolver.GetComputedStyle(arena, grandChildText).FontFamily);
        Assert.Equal(FontFamilyAtomRegistry.Intern("InlineCustomIcons"), arena.GetVisualStyle(grandChildText).FontFamilyAtom);

        StyleResolver.ClearInlineStyle(arena, grandChildText);
        Assert.Equal("monospace", StyleResolver.GetComputedStyle(arena, grandChildText).FontFamily);
        Assert.Equal(monoAtom, arena.GetVisualStyle(grandChildText).FontFamilyAtom);

        // 3. FlexLayoutEngine passes resolved FontFamily through TextMeasureRequest to ITextMeasurer
        _ = layout.ComputeLayout(arena, root, 400f, 200f);
        Assert.Contains(spyMeasurer.Requests, r => r.Text == "\uE74E" && r.FontFamily == "FluentIcons");
        Assert.Contains(spyMeasurer.Requests, r => r.Text == "code" && r.FontFamily == "monospace");

        // 4. RenderFramePipeline emits DrawText commands with TextStyle.FontFamily populated
        pipeline.TickFrame(root, 400f, 200f, 1f);
        Assert.NotNull(backend.LastSubmittedList);
        var drawTexts = backend.LastSubmittedList!.Commands
            .Where(c => c.Kind == DisplayListCommandKind.DrawText)
            .ToList();

        var fluentCmd = Assert.Single(drawTexts, c => c.Text == "\uE74E");
        Assert.NotNull(fluentCmd.TextStyle);
        Assert.Equal("FluentIcons", fluentCmd.TextStyle!.FontFamily);

        var monoCmd = Assert.Single(drawTexts, c => c.Text == "code");
        Assert.NotNull(monoCmd.TextStyle);
        Assert.Equal("monospace", monoCmd.TextStyle!.FontFamily);

        // 5. Compiled .wowui `style:fontFamily={...}` generates valid C# using __SetStyleFontFamily with 0 diagnostics
        const string inlineFontFamilyWowui = """
            @namespace FontFamilyCompileTest;
            @using WowUI.Reactive;

            @component FontFamilySample {
                public Signal<string> ActiveFont { get; } = new("FluentIcons");

                return (
                    <div class="root">
                        <text style:fontFamily={ActiveFont.Value}>\uE74E</text>
                    </div>
                );
            }

            <style scoped token="AliasToken">
            .root {
                font-family: "FluentIcons";
            }
            </style>
            """;

        var comp = CreateTestCompilation(("C:/proj/Seed.cs", "namespace FontFamilyCompileTest { public static class Seed {} }"));
        GeneratorDriver driver = CreateGeneratorDriver(
            [new InMemoryAdditionalText("C:/proj/FontFamilySample.wowui", inlineFontFamilyWowui)],
            projectDir: "C:/proj");
        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out var outComp, out var genDiags);

        Assert.Empty(genDiags);
        Assert.Empty(outComp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var generated = Assert.Single(driver.GetRunResult().Results[0].GeneratedSources).SourceText.ToString();
        Assert.Contains("__SetStyleFontFamily", generated, StringComparison.Ordinal);
        Assert.Contains(".FontFamily(\"FluentIcons\")", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void FontFamily_BareGenericKeywordsWithArcGlobalToken_EmitStringLiteralsAndCompileWithoutError()
    {
        // Regression guard for GitHub Issue #16:
        // Bare CSS generic font-family keywords (monospace, sans-serif, serif, system-ui, ui-monospace)
        // in <style token="ArcGlobalToken"> stylesheets must emit string literals rather than token members.
        const string sharedLess = """
            @imported-mono: ui-monospace;
            .imported-mono { font-family: monospace; }
            .imported-var { font-family: @imported-mono; }
            """;

        const string lessArcWowui = """
            @namespace FontFamilyArcRegression;
            @inherits ArcComponentBase
            @using WowUI.ArcDesign;
            @import "./shared-mono.less";

            @component ArcGenericFontLessView {
                return (
                    <div class="root">
                        <text class="code">Mono</text>
                        <text class="code-nosemi">NoSemi</text>
                        <text class="code-upper">Upper</text>
                        <text class="code-imp">Imp</text>
                        <text class="code-sans">Sans</text>
                        <text class="code-serif">Serif</text>
                        <text class="code-sys">Sys</text>
                        <text class="code-uimono">UiMono</text>
                        <text class="code-fallback">Fallback</text>
                        <text class="code-lessvar">LessVar</text>
                        <text class="code-mixin">Mixin</text>
                        <text class="code-var">Var</text>
                        <text class="code-var-fallback">VarFallback</text>
                        <text class="imported-mono">Imported</text>
                        <text class="imported-var">ImportedVar</text>
                        <text style:font-family="monospace">InlineKebab</text>
                        <text style:fontFamily="ui-monospace">InlineCamel</text>
                    </div>
                );
            }

            <style scoped lang="less" token="ArcGlobalToken">
            @mono: monospace;
            .mono-mixin() { font-family: monospace; }
            .root { display: flex; flex-direction: column; --mono-stack: monospace; }
            .code { font-family: monospace; color: {token.Foreground}; }
            .code-nosemi { font-family: monospace }
            .code-upper { font-family: MONOSPACE; }
            .code-imp { font-family: monospace !important; }
            .code-sans { font-family: sans-serif; }
            .code-serif { font-family: serif; }
            .code-sys { font-family: system-ui; }
            .code-uimono { font-family: ui-monospace; }
            .code-fallback { font-family: Consolas, monospace; }
            .code-lessvar { font-family: @mono; }
            .code-mixin { .mono-mixin(); }
            .code-var { font-family: var(--mono-stack); }
            .code-var-fallback { font-family: var(--missing-mono, monospace); }
            .nested {
              & > .child { font-family: monospace; }
              &:hover { font-family: serif; }
            }
            @media (min-width: 600px) {
              .code { font-family: sans-serif; }
            }
            </style>
            """;

        const string cssArcWowui = """
            @namespace FontFamilyArcRegression;
            @inherits ArcComponentBase
            @using WowUI.ArcDesign;

            @component ArcGenericFontCssView {
                return (<text class="code">Css</text>);
            }

            <style scoped token="ArcGlobalToken">
            .code { font-family: monospace; color: {token.Foreground}; }
            </style>
            """;

        const string legacyArcWowui = """
            <template>
                <text class="code">Legacy</text>
            </template>
            <style scoped lang="less" token="WowUI.ArcDesign.ArcGlobalToken">
            .code { font-family: monospace; color: {token.Foreground}; }
            </style>
            """;

        const string codeBehind = """
            using WowUI.ArcDesign;
            using WowUI.Core;
            using WowUI.Style;

            namespace FontFamilyArcRegression;

            public partial class ArcGenericFontLessView
            {
                protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ArcConfigProvider? config)
                {
                    var token = ResolveArcToken(in theme, config, out var patchHash);
                    ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
                }
            }

            public partial class ArcGenericFontCssView
            {
                protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ArcConfigProvider? config)
                {
                    var token = ResolveArcToken(in theme, config, out var patchHash);
                    ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
                }
            }
            """;

        var comp = CreateTestCompilation(("C:/proj/CodeBehind.cs", codeBehind));
        GeneratorDriver driver = CreateGeneratorDriver(
            [
                new InMemoryAdditionalText("C:/proj/shared-mono.less", sharedLess),
                new InMemoryAdditionalText("C:/proj/ArcGenericFontLessView.wowui", lessArcWowui),
                new InMemoryAdditionalText("C:/proj/ArcGenericFontCssView.wowui", cssArcWowui),
                new InMemoryAdditionalText("C:/proj/ArcGenericFontLegacyView.wowui", legacyArcWowui)
            ],
            projectDir: "C:/proj");

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out var outComp, out var genDiags);

        Assert.Empty(genDiags);
        var compileErrors = outComp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.Empty(compileErrors);

        var sources = driver.GetRunResult().Results[0].GeneratedSources;
        Assert.Equal(3, sources.Length);

        foreach (var src in sources)
        {
            var text = src.SourceText.ToString();
            Assert.Contains(".FontFamily(\"monospace\")", text, StringComparison.Ordinal);
            Assert.DoesNotContain("FontMono", text, StringComparison.Ordinal);
            Assert.DoesNotContain("token.Font", text, StringComparison.Ordinal);
        }

        var lessGenerated = Assert.Single(sources, s => s.HintName.Contains("ArcGenericFontLessView", StringComparison.Ordinal)).SourceText.ToString();
        Assert.Contains("GenerateStyles(in ArcGlobalToken token)", lessGenerated, StringComparison.Ordinal);
        Assert.Contains(".FontFamily(\"MONOSPACE\")", lessGenerated, StringComparison.Ordinal);
        Assert.Contains(".Important().FontFamily(\"monospace\")", lessGenerated, StringComparison.Ordinal);
        Assert.Contains(".FontFamily(\"sans-serif\")", lessGenerated, StringComparison.Ordinal);
        Assert.Contains(".FontFamily(\"serif\")", lessGenerated, StringComparison.Ordinal);
        Assert.Contains(".FontFamily(\"system-ui\")", lessGenerated, StringComparison.Ordinal);
        Assert.Contains(".FontFamily(\"ui-monospace\")", lessGenerated, StringComparison.Ordinal);
        Assert.Contains(".FontFamily(\"Consolas, monospace\")", lessGenerated, StringComparison.Ordinal);
        Assert.Contains(".VarProperty(\"font-family\", \"var(--mono-stack)\")", lessGenerated, StringComparison.Ordinal);
        Assert.Contains(".VarProperty(\"font-family\", \"var(--missing-mono, monospace)\")", lessGenerated, StringComparison.Ordinal);
        Assert.Contains("__SetStyleFontFamily(__st0, \"monospace\")", lessGenerated, StringComparison.Ordinal);
        Assert.Contains("__SetStyleFontFamily(__st1, \"ui-monospace\")", lessGenerated, StringComparison.Ordinal);

        // HotReload evaluator also normalizes bare generic family keywords as literals without token lookup
        foreach (var keyword in new[] { "monospace", "sans-serif", "serif", "system-ui", "ui-monospace" })
        {
            Assert.True(HotReloadStyleEvaluator.TryEvaluateFontFamily(keyword, out var normalized));
            Assert.Equal(keyword, normalized);
        }
    }

    [Fact]
    public void FontFallbackResolver_RoutesCustomSymbolIconFontAndSegmentsMixedLatinCjkAndPua()
    {
        var iconReg = new FontRegistration("FluentIcons", ScriptCoverage: FontScriptCoverage.Symbol);
        Assert.Equal("FluentIcons", iconReg.FamilyAlias);
        Assert.Equal(FontScriptCoverage.Symbol, iconReg.ScriptCoverage);

        static FontScriptCoverage CoverageLookup(string family)
        {
            if (string.Equals(family, "FluentIcons", StringComparison.OrdinalIgnoreCase))
            {
                return FontScriptCoverage.Symbol;
            }
            if (string.Equals(family, FontRegistryOptions.DefaultSansFamily, StringComparison.OrdinalIgnoreCase))
            {
                return FontScriptCoverage.Latin;
            }
            if (string.Equals(family, FontRegistryOptions.DefaultCjkFamily, StringComparison.OrdinalIgnoreCase))
            {
                return FontScriptCoverage.Cjk;
            }
            if (string.Equals(family, FontRegistryOptions.DefaultMonoFamily, StringComparison.OrdinalIgnoreCase))
            {
                return FontScriptCoverage.Monospace;
            }
            return FontScriptCoverage.None;
        }

        // 1. Explicit custom Symbol-only icon font routes both PUA "\uE74E" AND ligature "save" directly to "FluentIcons"
        var explicitIconChain = FontFallbackResolver.BuildFallbackChain(
            requestedFamily: iconReg.FamilyAlias,
            explicitFallbackChain: null,
            defaultFallbackChain: FontRegistryOptions.Default.DefaultFallbackChain);

        var puaRuns = new List<ScriptFontRun>();
        FontFallbackResolver.SegmentTextByScript("\uE74E", explicitIconChain, CoverageLookup, puaRuns);
        var puaRun = Assert.Single(puaRuns);
        Assert.Equal(0, puaRun.Start);
        Assert.Equal(1, puaRun.Length);
        Assert.Equal("FluentIcons", puaRun.FontFamily);
        Assert.False(puaRun.RequiresCjk);

        var ligatureRuns = new List<ScriptFontRun>();
        FontFallbackResolver.SegmentTextByScript("save", explicitIconChain, CoverageLookup, ligatureRuns);
        var ligatureRun = Assert.Single(ligatureRuns);
        Assert.Equal(0, ligatureRun.Start);
        Assert.Equal(4, ligatureRun.Length);
        Assert.Equal("FluentIcons", ligatureRun.FontFamily);
        Assert.NotEqual(FontRegistryOptions.DefaultSansFamily, ligatureRun.FontFamily);

        // 2. Mixed Latin + PUA "\uE74E" with FluentIcons in fallback chain -> Latin to WowUISans, "\uE74E" to FluentIcons
        var mixedChain = FontFallbackResolver.BuildFallbackChain(
            requestedFamily: "sans-serif",
            explicitFallbackChain: FluentFallbackChain,
            defaultFallbackChain: FontRegistryOptions.Default.DefaultFallbackChain);

        var mixedRuns = new List<ScriptFontRun>();
        FontFallbackResolver.SegmentTextByScript("Save \uE74E OK", mixedChain, CoverageLookup, mixedRuns);
        Assert.Equal(3, mixedRuns.Count);

        Assert.Equal(new ScriptFontRun(0, 5, FontRegistryOptions.DefaultSansFamily, RequiresCjk: false), mixedRuns[0]);
        Assert.Equal(new ScriptFontRun(5, 1, "FluentIcons", RequiresCjk: false), mixedRuns[1]);
        Assert.Equal(new ScriptFontRun(6, 3, FontRegistryOptions.DefaultSansFamily, RequiresCjk: false), mixedRuns[2]);

        // 3. Mixed Latin + CJK + PUA -> 3 distinct script runs
        var triRuns = new List<ScriptFontRun>();
        FontFallbackResolver.SegmentTextByScript("Hi\u4F60\uE74E", mixedChain, CoverageLookup, triRuns);
        Assert.Equal(3, triRuns.Count);
        Assert.Equal(new ScriptFontRun(0, 2, FontRegistryOptions.DefaultSansFamily, RequiresCjk: false), triRuns[0]);
        Assert.Equal(new ScriptFontRun(2, 1, FontRegistryOptions.DefaultCjkFamily, RequiresCjk: true), triRuns[1]);
        Assert.Equal(new ScriptFontRun(3, 1, "FluentIcons", RequiresCjk: false), triRuns[2]);
    }

    // =========================================================================
    // 5. FontIcon & Ui.FontIcon (Pure C# + DefaultFontFamily)
    // =========================================================================

    [Fact]
    public void FontIconAndUiFontIcon_DefaultFamilyReactivePropertiesClicksAndZeroLeakUnmount()
    {
        var savedDefaultFamily = FontIcon.DefaultFontFamily;
        try
        {
            FontIcon.DefaultFontFamily = "FluentIcons";

            var scheduler = new ReactiveScheduler();
            using var scope = scheduler.EnterScope();

            var arena = new NodeArena();
            var root = arena.CreateNode(ElementTag.Root, "Root");
            var clickCount = 0;

            // 1. FontIcon using DefaultFontFamily fallback + all reactive properties
            using (var icon = new FontIcon
            {
                Glyph = "\uE74E",
                Size = 18f,
                Color = ColorRgba.FromHex("#1677FF"),
                FontWeight = 600,
                Rotate = 45f,
                ClassName = "icon-btn",
                OnClick = () => clickCount++
            })
            {
                icon.Mount(arena, root);
                DrainScheduler(scheduler);

                var node = icon.RootNode;
                Assert.Equal(ElementTag.Text, arena.GetTag(node));
                Assert.Equal("\uE74E", arena.GetText(node));
                Assert.Equal(FontFamilyAtomRegistry.Intern("FluentIcons"), arena.GetVisualStyle(node).FontFamilyAtom);
                Assert.Equal(18f, arena.GetVisualStyle(node).FontSize, precision: 2);
                Assert.Equal(18f, arena.GetLayoutSpec(node).Width, precision: 2);
                Assert.Equal(18f, arena.GetLayoutSpec(node).Height, precision: 2);
                Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena.GetVisualStyle(node).TextColorRgba);
                Assert.Equal(600, StyleResolver.GetComputedStyle(arena, node).FontWeight);
                Assert.Equal(45f, StyleResolver.GetComputedStyle(arena, node).RotationDeg, precision: 2);
                Assert.Contains(CssAtomRegistry.Intern("icon-btn"), arena.GetClassAtoms(node));

                arena.DispatchEvent(node, EventKind.Click);
                Assert.Equal(1, clickCount);

                // Reactive updates to every property
                icon.Glyph = "\uE710";
                icon.Size = 24f;
                icon.Color = ColorRgba.FromHex("#52C41A");
                icon.FontWeight = 700;
                icon.Rotate = 180f;
                icon.ClassName = "icon-btn active";
                icon.FontFamily = "MaterialIcons";
                DrainScheduler(scheduler);

                Assert.Equal("\uE710", arena.GetText(node));
                Assert.Equal(FontFamilyAtomRegistry.Intern("MaterialIcons"), arena.GetVisualStyle(node).FontFamilyAtom);
                Assert.Equal(24f, arena.GetVisualStyle(node).FontSize, precision: 2);
                Assert.Equal(24f, arena.GetLayoutSpec(node).Width, precision: 2);
                Assert.Equal(24f, arena.GetLayoutSpec(node).Height, precision: 2);
                Assert.Equal(ColorRgba.FromHex("#52C41A").Packed, arena.GetVisualStyle(node).TextColorRgba);
                Assert.Equal(700, StyleResolver.GetComputedStyle(arena, node).FontWeight);
                Assert.Equal(180f, StyleResolver.GetComputedStyle(arena, node).RotationDeg, precision: 2);
                Assert.Contains(CssAtomRegistry.Intern("active"), arena.GetClassAtoms(node));

                // Detach OnClick reactively -> subsequent click does not increment
                icon.OnClick = null;
                DrainScheduler(scheduler);
                arena.DispatchEvent(node, EventKind.Click);
                Assert.Equal(1, clickCount);

                // Zero-leak unmount
                icon.Unmount(arena);
                DrainScheduler(scheduler);
                Assert.Equal(1, arena.ActiveCount);
                Assert.Equal(0, scheduler.ActiveEffectsCount);
            }

            // 2. Ui.FontIcon inside UiChildrenBuilder with reactive glyph Signal
            var glyphSignal = new Signal<string>("\uE74E", scheduler);
            var uiIconRef = new NodeRef();
            var iconTint = ColorRgba.FromHex("#722ED1");

            using (var host = Ui.CreateComponent(() =>
                Ui.Div(b =>
                {
                    b.Add(Ui.FontIcon("FluentIcons", () => glyphSignal.Value, size: 20f, color: iconTint).Ref(uiIconRef));
                })))
            {
                host.Mount(arena, root);
                DrainScheduler(scheduler);

                var node = uiIconRef.Current;
                Assert.Equal(ElementTag.Text, arena.GetTag(node));
                Assert.Equal("\uE74E", arena.GetText(node));
                Assert.Equal(FontFamilyAtomRegistry.Intern("FluentIcons"), arena.GetVisualStyle(node).FontFamilyAtom);
                Assert.Equal(20f, arena.GetVisualStyle(node).FontSize, precision: 2);
                Assert.Equal(20f, arena.GetLayoutSpec(node).Width, precision: 2);
                Assert.Equal(20f, arena.GetLayoutSpec(node).Height, precision: 2);
                Assert.Equal(iconTint.Packed, arena.GetVisualStyle(node).TextColorRgba);

                glyphSignal.Value = "\uE711";
                DrainScheduler(scheduler);
                Assert.Equal("\uE711", arena.GetText(node));

                host.Unmount(arena);
                DrainScheduler(scheduler);
                Assert.Equal(1, arena.ActiveCount);
                Assert.Equal(0, scheduler.ActiveEffectsCount);
                Assert.Equal(0, glyphSignal.SubscriberCount);
            }
        }
        finally
        {
            FontIcon.DefaultFontFamily = savedDefaultFamily;
        }
    }

    // =========================================================================
    // 6. LSP .svg & font-family + HotReload font-family & .svg Watcher
    // =========================================================================

    [Fact]
    public void LanguageServer_SvgImportCompletionsHoverDefinitionReferencesDiagnosticsAndFontFamily_WorkEndToEnd()
    {
        var lsp = new WowUiLanguageService();

        var logoSvgUri = VirtualUri("lsp-svg/assets/logo.svg");
        var pageAUri = VirtualUri("lsp-svg/PageA.wowui");
        var pageBUri = VirtualUri("lsp-svg/PageB.wowui");

        const string validLogoSvg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32">
              <rect x="2" y="2" width="28" height="28" rx="6" fill="#1677FF" />
              <circle cx="16" cy="16" r="6" fill="currentColor" />
            </svg>
            """;

        const string pageASrc = """
            @namespace LspSvgTest;
            @import LogoIcon = "./assets/logo.svg";

            @component PageA {
                return (
                    <div class="box">
                        <LogoIcon  />
                        <text class="glyph">\uE74E</text>
                    </div>
                );
            }

            <style scoped token="AliasToken">
            .glyph {
                font-family: "FluentIcons";
                font
                color: {token.ColorPrimary};
            }
            </style>
            """;

        const string pageACleanSrc = """
            @namespace LspSvgTest;
            @import LogoIcon = "./assets/logo.svg";

            @component PageA {
                return (
                    <div class="box">
                        <LogoIcon  />
                        <text class="glyph">\uE74E</text>
                    </div>
                );
            }

            <style scoped token="AliasToken">
            .glyph {
                font-family: "FluentIcons";
                color: {token.ColorPrimary};
            }
            </style>
            """;

        const string pageBSrc = """
            @namespace LspSvgTest;
            @import "./assets/logo.svg";

            @component PageB {
                return (
                    <div class="box">
                        <Logo Size={20f} />
                    </div>
                );
            }
            """;

        Assert.Empty(lsp.OpenDocument(logoSvgUri, validLogoSvg, version: 1));
        var pageADiags = lsp.OpenDocument(pageAUri, pageACleanSrc, version: 1);
        Assert.Empty(pageADiags);
        Assert.DoesNotContain(pageADiags, d => d.Code == "WOW011");

        var pageBDiags = lsp.OpenDocument(pageBUri, pageBSrc, version: 1);
        Assert.Empty(pageBDiags);

        // 1. <LogoIcon  /> tag attribute completion offers Size/Width/Height/Color/Rotate/ClassName/OnClick
        var tagAttrPos = FindPosition(pageACleanSrc, "<LogoIcon  />", "<LogoIcon ".Length);
        var attrCompletions = lsp.GetCompletions(pageAUri, tagAttrPos);
        foreach (var expectedProp in ExpectedSvgComponentProps)
        {
            Assert.Contains(attrCompletions, c => c.Label == expectedProp);
        }

        // 2. Hover on <LogoIcon and on "./assets/logo.svg" shows viewBox & layer count
        var tagHover = lsp.GetHover(pageAUri, FindPosition(pageACleanSrc, "<LogoIcon", 3));
        Assert.NotNull(tagHover);
        Assert.Contains("0 0 32 32", tagHover!.Contents, StringComparison.Ordinal);
        Assert.Contains("2 layers", tagHover.Contents, StringComparison.Ordinal);

        var importHover = lsp.GetHover(pageAUri, FindPosition(pageACleanSrc, "./assets/logo.svg", 4));
        Assert.NotNull(importHover);
        Assert.Contains("0 0 32 32", importHover!.Contents, StringComparison.Ordinal);
        Assert.Contains("2 layers", importHover.Contents, StringComparison.Ordinal);

        // 3. GetDefinition on <LogoIcon and @import path jumps to logo.svg
        var defFromTag = lsp.GetDefinition(pageAUri, FindPosition(pageACleanSrc, "<LogoIcon", 3));
        Assert.NotNull(defFromTag);
        Assert.True(SameUri(defFromTag!.Uri, logoSvgUri));

        var defFromImport = lsp.GetDefinition(pageAUri, FindPosition(pageACleanSrc, "./assets/logo.svg", 4));
        Assert.NotNull(defFromImport);
        Assert.True(SameUri(defFromImport!.Uri, logoSvgUri));

        // 4. GetReferences finds all importers (PageA & PageB)
        var refsFromSvg = lsp.GetReferences(logoSvgUri, new LspPosition(0, 0), includeDeclaration: true);
        Assert.Contains(refsFromSvg, r => SameUri(r.Uri, pageAUri));
        Assert.Contains(refsFromSvg, r => SameUri(r.Uri, pageBUri));

        var refsFromTag = lsp.GetReferences(pageAUri, FindPosition(pageACleanSrc, "<LogoIcon", 3), includeDeclaration: true);
        Assert.Contains(refsFromTag, r => SameUri(r.Uri, pageAUri));
        Assert.Contains(refsFromTag, r => SameUri(r.Uri, pageBUri));

        // 5. CSS completion inside <style> includes font-family
        _ = lsp.UpdateDocument(pageAUri, pageASrc);
        var cssPropPos = FindPosition(pageASrc, "    font\n", "    font".Length);
        var cssCompletions = lsp.GetCompletions(pageAUri, cssPropPos);
        Assert.Contains(cssCompletions, c => c.Label == "font-family");

        // Restore clean PageA before checking live unsaved .svg diagnostic propagation
        Assert.Empty(lsp.UpdateDocument(pageAUri, pageACleanSrc));

        // 6. Unsaved .svg syntax error pushes WOW031 to BOTH logo.svg and importing .wowui documents!
        const string brokenSvg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 32 32\">\n  <path d=\"M0 0\"\n</svg>";
        var svgErrDiags = lsp.UpdateDocument(logoSvgUri, brokenSvg);
        Assert.Contains(svgErrDiags, d => d.Code == "WOW031" && d.Severity == 1);

        var affectedUpdates = lsp.RefreshAffectedOpenDocuments(logoSvgUri);
        var pageAUpdate = Assert.Single(affectedUpdates, u => SameUri(u.Uri, pageAUri));
        Assert.NotNull(pageAUpdate.Diagnostics);
        Assert.Contains(pageAUpdate.Diagnostics!, d => d.Code == "WOW031" && d.Severity == 1);

        var pageBUpdate = Assert.Single(affectedUpdates, u => SameUri(u.Uri, pageBUri));
        Assert.NotNull(pageBUpdate.Diagnostics);
        Assert.Contains(pageBUpdate.Diagnostics!, d => d.Code == "WOW031" && d.Severity == 1);

        // Restoring valid logo.svg clears WOW031 across both logo.svg and importing .wowui files
        Assert.Empty(lsp.UpdateDocument(logoSvgUri, validLogoSvg));
        var recoveredUpdates = lsp.RefreshAffectedOpenDocuments(logoSvgUri);
        Assert.All(recoveredUpdates, u =>
        {
            Assert.NotNull(u.Diagnostics);
            Assert.DoesNotContain(u.Diagnostics!, d => d.Code == "WOW031");
        });
    }

    [Fact]
    public void HotReload_FontFamilyFastSwapAndExternalSvgWatcher_PreserveNodesAndEnforceIsolation()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"wowui-hr-svg-font-{Guid.NewGuid():N}");
        var assetsDir = Path.Combine(tempRoot, "assets");
        Directory.CreateDirectory(assetsDir);

        try
        {
            var logoPath = Path.Combine(assetsDir, "logo.svg");
            var otherPath = Path.Combine(assetsDir, "other.svg");
            var hostPath = Path.Combine(tempRoot, "IconHost.wowui");

            const string logoSvgV1 = """
                <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24">
                  <rect x="2" y="2" width="20" height="20" rx="4" fill="#1677FF" />
                </svg>
                """;

            const string logoSvgV2 = """
                <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24">
                  <circle cx="12" cy="12" r="10" fill="#52C41A" />
                </svg>
                """;

            const string otherSvg = """
                <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24">
                  <path d="M0 0 L24 24" stroke="#000000" stroke-width="2" />
                </svg>
                """;

            const string hostSourceV1 = """
                @namespace SvgAndFontIconTests.HotReload;
                @import LogoIcon = "./assets/logo.svg";

                @component IconHost {
                    return (
                        <div class="host">
                            <LogoIcon Size={24f} />
                            <text class="glyph">\uE74E</text>
                        </div>
                    );
                }

                <style scoped token="AliasToken">
                .glyph {
                    font-family: "FluentIcons";
                    font-size: 18px;
                }
                </style>
                """;

            File.WriteAllText(logoPath, logoSvgV1);
            File.WriteAllText(otherPath, otherSvg);
            File.WriteAllText(hostPath, hostSourceV1);

            var arena = new NodeArena();
            var scheduler = new ReactiveScheduler();
            var session = new HotReloadSession();
            var time = new FakeTimeProvider();
            var theme = ThemeEngine.Resolve();
            var root = arena.CreateNode(ElementTag.Root, "Root");

            using var handle = session.Mount(new HotReloadMountOptions<IconHostFixtureComponent>
            {
                Key = "SvgFontHotReload",
                Arena = arena,
                ParentNode = root,
                Scheduler = scheduler,
                TimeProvider = time,
                Factory = static () => new IconHostFixtureComponent()
            });

            var component = handle.Component;
            var originalNodes = CollectSubtreeNodes(arena, component.RootNode);

            // Apply initial stylesheet via HotReloadStyleEvaluator and verify initial font-family
            var initialEval = HotReloadStyleEvaluator.EvaluateStyle(
                hostPath,
                hostSourceV1,
                IconHostFixtureComponent.StyleKey.ScopeId,
                in theme);
            Assert.True(initialEval.Succeeded);
            Assert.NotNull(initialEval.StyleSheet);
            _ = HotReloadStyleApplier.ApplySubtree(arena, component.RootNode, initialEval.StyleSheet!);
            Assert.Equal(FontFamilyAtomRegistry.Intern("FluentIcons"), arena.GetVisualStyle(component.GlyphNode).FontFamilyAtom);

            var structuralTriggers = new List<string>();
            var capturedDiags = new List<HotReloadStyleDiagnostic>();
            HotReloadStyleSwapEvent? lastSwap = null;

            using var watcher = new WowUiStyleWatcher<IconHostFixtureComponent>(handle, new WowUiStyleWatcherOptions
            {
                FilePath = hostPath,
                ProjectRoot = tempRoot,
                ScopeId = IconHostFixtureComponent.StyleKey.ScopeId,
                ThemeProvider = () => theme,
                TimeProvider = time,
                EnableFileSystemWatcher = false,
                OnStyleSwapped = (_, swap) => lastSwap = swap,
                OnDiagnostics = diags => capturedDiags.AddRange(diags),
                OnStructuralChangeDetected = path => structuralTriggers.Add(path)
            });

            // 1. Verify WatchedSvgDependencies and IsWatchingExternalSvg
            Assert.True(PathListContains(watcher.WatchedSvgDependencies, logoPath));
            Assert.True(watcher.IsWatchingExternalSvg(logoPath));
            Assert.False(watcher.IsWatchingExternalSvg(otherPath));

            // 2. Fast-path CSS font-family hot swap updates FontFamilyAtom WITHOUT rebuilding nodes
            var hostSourceV2 = hostSourceV1.Replace(
                "font-family: \"FluentIcons\";",
                "font-family: \"MaterialIcons\";",
                StringComparison.Ordinal);

            var classification = watcher.ProcessSourceChange(hostSourceV2);
            Assert.Equal(WowUiChangeClassification.StyleOnly, classification);
            DrainScheduler(scheduler);

            Assert.NotNull(lastSwap);
            Assert.Equal(1, watcher.SwapCount);
            Assert.Equal(1, handle.StyleSwapGeneration);
            Assert.Equal(0, handle.ReloadGeneration);
            Assert.Same(component, handle.Component);
            Assert.Equal(originalNodes, CollectSubtreeNodes(arena, handle.Component.RootNode));
            Assert.Equal(FontFamilyAtomRegistry.Intern("MaterialIcons"), arena.GetVisualStyle(component.GlyphNode).FontFamilyAtom);
            Assert.Equal("MaterialIcons", StyleResolver.GetComputedStyle(arena, component.GlyphNode).FontFamily);

            // 3. Valid .svg edit via NotifyExternalSvgChanged invokes OnStructuralChangeDetected
            File.WriteAllText(logoPath, logoSvgV2);
            Assert.True(watcher.NotifyExternalSvgChanged(logoPath));
            Assert.Empty(capturedDiags);
            Assert.Single(structuralTriggers);
            Assert.True(PathListContains(structuralTriggers, logoPath));

            // 4. Malformed .svg edit surfaces WOW031 WITHOUT triggering structural reload
            structuralTriggers.Clear();
            capturedDiags.Clear();
            File.WriteAllText(logoPath, "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\"><path d=\"M0 0\"");
            Assert.True(watcher.NotifyExternalSvgChanged(logoPath));

            Assert.Empty(structuralTriggers);
            var wow031 = Assert.Single(capturedDiags, d => d.Code == SvgAssetParser.DiagnosticCode);
            Assert.NotNull(wow031.FilePath);
            Assert.EndsWith("logo.svg", wow031.FilePath!, StringComparison.OrdinalIgnoreCase);

            // Existing UI and swapped font-family remain completely intact
            Assert.Equal(originalNodes, CollectSubtreeNodes(arena, handle.Component.RootNode));
            Assert.Equal(FontFamilyAtomRegistry.Intern("MaterialIcons"), arena.GetVisualStyle(component.GlyphNode).FontFamilyAtom);

            // 5. Unrelated other.svg returns false without triggering callbacks
            capturedDiags.Clear();
            File.WriteAllText(otherPath, logoSvgV2);
            Assert.False(watcher.NotifyExternalSvgChanged(otherPath));
            Assert.Empty(structuralTriggers);
            Assert.Empty(capturedDiags);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}

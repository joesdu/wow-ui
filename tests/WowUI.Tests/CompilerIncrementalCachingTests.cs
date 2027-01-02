extern alias WowUiCompiler;

using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using WowUI.AntDesign;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.LanguageServer;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

using DesignTokenSourceGenerator = WowUiCompiler::WowUI.Compiler.DesignTokenSourceGenerator;
using WowUiGeneratorSteps = WowUiCompiler::WowUI.Compiler.WowUiGeneratorSteps;
using WowUiSourceGenerator = WowUiCompiler::WowUI.Compiler.WowUiSourceGenerator;

namespace WowUI.Tests;

public sealed class CompilerIncrementalCachingTests
{
    private sealed class InMemoryAdditionalText(string path, string text) : AdditionalText
    {
        private readonly SourceText _sourceText = SourceText.From(text, Encoding.UTF8);

        public override string Path { get; } = path;

        public override SourceText? GetText(CancellationToken cancellationToken = default) => _sourceText;
    }

    private static MetadataReference[] GetCoreMetadataReferences()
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

        // Ensure WowUI runtime assemblies are always present in the test compilation
        Type[] anchorTypes =
        [
            typeof(NodeArena),
            typeof(ReactiveScheduler),
            typeof(AliasToken),
            typeof(LayoutStyleTable),
            typeof(ButtonToken)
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

    private static CSharpCompilation CreateTestCompilation(params (string FileName, string Code)[] trees)
    {
        var parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        var syntaxTrees = new SyntaxTree[trees.Length];
        for (var i = 0; i < trees.Length; i++)
        {
            syntaxTrees[i] = CSharpSyntaxTree.ParseText(trees[i].Code, parseOpts, path: trees[i].FileName);
        }

        return CSharpCompilation.Create(
            assemblyName: "IncrementalGeneratorTestAssembly",
            syntaxTrees: syntaxTrees,
            references: GetCoreMetadataReferences(),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static IncrementalStepRunReason[] GetStepReasons(GeneratorRunResult runResult, string stepName)
    {
        Assert.True(runResult.TrackedSteps.TryGetValue(stepName, out var steps), $"Tracked step '{stepName}' not found.");
        return steps
            .SelectMany(static s => s.Outputs)
            .Select(static o => o.Reason)
            .ToArray();
    }

    // =========================================================================
    // M6-07: Full CSS/LESS Property Mapping + LayoutStyleTable + WOW011
    // =========================================================================

    [Fact]
    public void M6_07_FullCssLayoutAndStyleMapping_AppliesGridFlexPositionOverflowShadowAndDynamicToggle()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var provider = new ConfigProvider();
        var theme = provider.Theme.Value;

        using var demo = new LayoutShowcaseDemo();
        demo.Mount(arena, root);

        // Apply scoped theme to both parent and nested child button
        demo.ApplyTheme(arena, in theme, provider.StyleCache);
        var btnToken = ThemeEngine.ResolveComponentToken<ButtonToken>(in theme);
        demo.NestedBtnRef!.ApplyTheme(arena, in theme, in btnToken, provider.StyleCache);

        // 1. CSS Grid container + item placement + border shorthand + 2-layer box-shadow
        var gridExt = LayoutStyleTable.GetStyle(arena, demo.GridBoxRef);
        Assert.Equal(LayoutDisplayMode.Grid, gridExt.Display);
        Assert.Equal(3, gridExt.GridTemplateColumns.Count);
        Assert.All(gridExt.GridTemplateColumns.AsSpan().ToArray(), t => Assert.Equal(GridTrackSize.Fr(1f), t));
        Assert.Equal(2, gridExt.GridTemplateRows.Count);
        Assert.Equal(GridTrackSize.Px(40f), gridExt.GridTemplateRows[0]);
        Assert.Equal(GridTrackSize.MinMax(GridTrackBreadth.Px(60f), GridTrackBreadth.Fr(1f)), gridExt.GridTemplateRows[1]);
        Assert.True(gridExt.HasRowGap);
        Assert.Equal(8f, gridExt.RowGap);
        Assert.True(gridExt.HasColumnGap);
        Assert.Equal(12f, gridExt.ColumnGap);

        // Border shorthand & multi-layer box-shadow
        Assert.Equal(2f, arena.GetLayoutSpec(demo.GridBoxRef).Border.Top);
        Assert.Equal(theme.Alias.ColorPrimary.Packed, arena.GetVisualStyle(demo.GridBoxRef).BorderColorRgba);
        Assert.True(StyleResolver.TryGetComputedBoxShadow(arena, demo.GridBoxRef, out var gridShadow));
        Assert.Equal(2, gridShadow.LayerCount);
        Assert.Equal(6f, gridShadow.Layer1.OffsetY);
        Assert.Equal(16f, gridShadow.Layer1.BlurRadius);
        Assert.Equal(-4f, gridShadow.Layer2.SpreadRadius);

        // Grid item placement: hero-cell spans cols 1..3 and rows 1..3
        var heroExt = LayoutStyleTable.GetStyle(arena, demo.HeroCellRef);
        Assert.Equal(GridLinePlacement.Line(1), heroExt.GridPlacement.ColumnStart);
        Assert.Equal(GridLinePlacement.Span(2), heroExt.GridPlacement.ColumnEnd);
        Assert.Equal(GridLinePlacement.Line(1), heroExt.GridPlacement.RowStart);
        Assert.Equal(GridLinePlacement.Line(3), heroExt.GridPlacement.RowEnd);

        // 2. Extended Flexbox properties
        var flexBarExt = LayoutStyleTable.GetStyle(arena, demo.FlexBarRef);
        Assert.Equal(LayoutDisplayMode.Flex, flexBarExt.Display);
        Assert.True(flexBarExt.HasFlexDirection);
        Assert.Equal(FlexDirection.RowReverse, flexBarExt.FlexDirection);
        Assert.Equal(FlexWrap.Wrap, flexBarExt.FlexWrap);
        Assert.True(flexBarExt.HasJustifyContent);
        Assert.Equal(JustifyContent.SpaceBetween, flexBarExt.JustifyContent);
        Assert.True(flexBarExt.HasAlignItems);
        Assert.Equal(AlignItems.End, flexBarExt.AlignItems);
        Assert.Equal(AlignContent.SpaceAround, flexBarExt.AlignContent);

        var flexItemExt = LayoutStyleTable.GetStyle(arena, demo.FlexItemRef);
        Assert.True(flexItemExt.HasFlexShrink);
        Assert.Equal(0f, flexItemExt.FlexShrink);
        Assert.Equal(LayoutLength.Px(120f), flexItemExt.FlexBasis);
        Assert.Equal(AlignSelf.Center, flexItemExt.AlignSelf);
        Assert.Equal(-1, flexItemExt.Order);
        Assert.Equal(LayoutLength.Px(80f), flexItemExt.MinWidth);
        Assert.Equal(LayoutLength.Px(240f), flexItemExt.MaxWidth);
        Assert.Equal(LayoutLength.Px(30f), flexItemExt.MinHeight);
        Assert.Equal(LayoutLength.Px(90f), flexItemExt.MaxHeight);

        // 3. Auto margins (margin: 4px auto)
        var centeredExt = LayoutStyleTable.GetStyle(arena, demo.CenteredRef);
        Assert.Equal(AutoMarginEdges.Horizontal, centeredExt.AutoMargins);
        Assert.Equal(4f, arena.GetLayoutSpec(demo.CenteredRef).Margin.Top);
        Assert.Equal(4f, arena.GetLayoutSpec(demo.CenteredRef).Margin.Bottom);

        // 4. Overflow & Absolute Positioning + z-index
        var scrollExt = LayoutStyleTable.GetStyle(arena, demo.ScrollAreaRef);
        Assert.Equal(OverflowMode.Hidden, scrollExt.OverflowX);
        Assert.Equal(OverflowMode.Scroll, scrollExt.OverflowY);
        Assert.Equal(PositionType.Relative, scrollExt.Position);

        var badgeExt = LayoutStyleTable.GetStyle(arena, demo.BadgeRef);
        Assert.Equal(PositionType.Absolute, badgeExt.Position);
        Assert.Equal(LayoutLength.Px(4f), badgeExt.InsetTop);
        Assert.Equal(LayoutLength.Px(6f), badgeExt.InsetRight);
        Assert.True(badgeExt.InsetBottom.IsAuto);
        Assert.True(badgeExt.InsetLeft.IsAuto);
        Assert.True(badgeExt.HasZIndex);
        Assert.Equal(42, badgeExt.ZIndex);

        // 5. Token BoxShadow + background-color + overflow shorthand
        Assert.Equal(theme.Alias.ColorBgContainer.Packed, arena.GetVisualStyle(demo.TokenShadowCardRef).BackgroundRgba);
        Assert.True(StyleResolver.TryGetComputedBoxShadow(arena, demo.TokenShadowCardRef, out var tokenShadow));
        Assert.Equal(theme.Alias.BoxShadow, tokenShadow);
        var cardExt = LayoutStyleTable.GetStyle(arena, demo.TokenShadowCardRef);
        Assert.Equal(OverflowMode.Hidden, cardExt.OverflowX);
        Assert.Equal(OverflowMode.Hidden, cardExt.OverflowY);

        // 6. Real FlexLayoutEngine run verifies grid geometry & absolute positioning coordinates!
        var layoutEngine = new FlexLayoutEngine();
        layoutEngine.ComputeLayout(arena, root, 800f, 600f);
        var heroBox = arena.GetBoxModel(demo.HeroCellRef).BorderBox;
        // Grid content width = 324 - 4(border) = 320; column-gap = 12 (2 gaps = 24); 3 equal fr tracks => (320-24)/3 = 98.6667 each
        // Hero spans 2 columns + 1 gap => ~209.33px wide and spans both rows (height = 120 - 4 = 116px)
        Assert.True(heroBox.Width is > 200f and < 215f, $"Unexpected hero width: {heroBox.Width}");
        Assert.True(heroBox.Height is > 110f and <= 116.5f, $"Unexpected hero height: {heroBox.Height}");

        var scrollBox = arena.GetBoxModel(demo.ScrollAreaRef).BorderBox;
        var badgeBox = arena.GetBoxModel(demo.BadgeRef).BorderBox;
        // Badge is absolute top: 4px; right: 6px; width: 40px inside scroll-panel (240px wide)
        Assert.Equal(scrollBox.Y + 4f, badgeBox.Y, precision: 1);
        Assert.Equal(scrollBox.X + scrollBox.Width - 6f - 40f, badgeBox.X, precision: 1);

        // 7. Dynamic class:grid-mode toggles LayoutStyleTable from Flex to Grid live!
        Assert.Equal(LayoutDisplayMode.Flex, LayoutStyleTable.GetStyle(arena, demo.SwitchableRef).Display);
        demo.IsGridMode.Value = true;
        scheduler.FlushFrame();
        var switchedExt = LayoutStyleTable.GetStyle(arena, demo.SwitchableRef);
        Assert.Equal(LayoutDisplayMode.Grid, switchedExt.Display);
        Assert.Equal(2, switchedExt.GridTemplateColumns.Count);
        Assert.Equal(6f, switchedExt.RowGap);
        Assert.Equal(10f, switchedExt.ColumnGap);

        // 8. Scoped isolation: nested child <WowButton> retained its own visual style cleanly
        Assert.Equal(theme.Alias.ColorPrimary.Packed, arena.GetVisualStyle(demo.NestedBtnRef.RootNode).BackgroundRgba);

        demo.Unmount(arena);
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
    }

    [Fact]
    public void M6_07_UnsupportedPropertiesAndInvalidValues_EmitWow011WarningWithExactSpanAcrossParserLspAndRoslyn()
    {
        const string source = """
            @namespace Demo.Warnings
            <template>
              <div class="box">Warn</div>
            </template>
            <style scoped>
            .box {
              clear: both;
              float: left;
              display: table;
              position: running;
              grid-template-columns: repeat(0, 1fr);
              box-shadow: 0 4px -2px #000000;
              color: #1677FF;
            }
            </style>
            """;

        // 1. Parser diagnostics (exact WOW011 warnings, zero errors)
        var doc = WowUiParser.Parse("WarnCard.wowui", source);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == WowDiagnosticSeverity.Error);

        var wow011 = doc.Diagnostics.Where(d => d.Code == "WOW011").ToList();
        Assert.Equal(6, wow011.Count);
        Assert.All(wow011, d => Assert.Equal(WowDiagnosticSeverity.Warning, d.Severity));

        var clearWarn = Assert.Single(wow011, d => d.Message.Contains("clear", StringComparison.Ordinal));
        Assert.Equal("clear", source.Substring(clearWarn.StartOffset, clearWarn.Length));

        var floatWarn = Assert.Single(wow011, d => d.Message.Contains("float", StringComparison.Ordinal));
        Assert.Equal("float", source.Substring(floatWarn.StartOffset, floatWarn.Length));

        var displayWarn = Assert.Single(wow011, d => d.Message.Contains("display", StringComparison.Ordinal));
        Assert.Equal("table", source.Substring(displayWarn.StartOffset, displayWarn.Length));

        Assert.Contains(wow011, d => d.Message.Contains("position", StringComparison.Ordinal));
        Assert.Contains(wow011, d => d.Message.Contains("grid-template-columns", StringComparison.Ordinal));
        Assert.Contains(wow011, d => d.Message.Contains("box-shadow", StringComparison.Ordinal));

        // 2. Language Server surfaces WOW011 warnings (severity 2) + full CSS property completions
        var lsp = new WowUiLanguageService();
        var lspDiags = lsp.UpdateDocument("WarnCard.wowui", source);
        Assert.Equal(6, lspDiags.Count(d => d.Code == "WOW011" && d.Severity == 2));

        var completions = lsp.GetCompletions("WarnCard.wowui", new LspPosition(6, 2));
        Assert.Contains(completions, c => c.Label == "grid-template-columns");
        Assert.Contains(completions, c => c.Label == "box-shadow");
        Assert.Contains(completions, c => c.Label == "position");
        Assert.Contains(completions, c => c.Label == "z-index");
        Assert.Contains(completions, c => c.Label == "overflow-y");

        // 3. Roslyn Source Generator reports WOW011 Warning diagnostics at exact file line spans
        var comp = CreateTestCompilation(("Seed.cs", "namespace Demo.Warnings { public static class Marker {} }"));
        var driver = CSharpGeneratorDriver.Create(
            generators: [new WowUiSourceGenerator().AsSourceGenerator()],
            additionalTexts: [new InMemoryAdditionalText("WarnCard.wowui", source)],
            parseOptions: (CSharpParseOptions)comp.SyntaxTrees[0].Options);

        driver = (CSharpGeneratorDriver)driver.RunGenerators(comp);
        var runResult = driver.GetRunResult();
        var roslynWow011 = runResult.Diagnostics.Where(d => d.Id == "WOW011").ToList();
        Assert.Equal(6, roslynWow011.Count);
        Assert.All(roslynWow011, d => Assert.Equal(DiagnosticSeverity.Warning, d.Severity));
        Assert.Equal("WarnCard.wowui", roslynWow011[0].Location.GetLineSpan().Path);
    }

    // =========================================================================
    // M6-09: Roslyn CSharpGeneratorDriver Incremental Caching & Snapshots
    // =========================================================================

    [Fact]
    public void M6_09_WowUiSourceGenerator_IncrementalCaching_UnrelatedCsEditHitsCacheAndWhitespaceOnlyCutsOff()
    {
        const string wowuiV1 = """
            @namespace CacheTest.Components
            <template>
              <div class="panel">
                <text class="title">Hello Cache</text>
              </div>
            </template>
            <style scoped lang="less" token="AliasToken">
            @pad: 12px;
            .panel {
              display: flex;
              flex-direction: column;
              padding: @pad;
              background: {token.ColorBgContainer};
            }
            .title {
              color: {token.ColorText};
            }
            </style>
            """;

        const string unrelatedV1 = "namespace CacheTest.Components { public sealed class Unrelated { public int A => 1; } }";
        const string unrelatedV2 = "namespace CacheTest.Components { public sealed class Unrelated { public int A => 2; public int B => 3; } }";

        var comp1 = CreateTestCompilation(("Unrelated.cs", unrelatedV1));
        var parseOpts = (CSharpParseOptions)comp1.SyntaxTrees[0].Options;
        var driverOpts = new GeneratorDriverOptions(
            disabledOutputs: IncrementalGeneratorOutputKind.None,
            trackIncrementalGeneratorSteps: true);

        var textV1 = new InMemoryAdditionalText("CachePanel.wowui", wowuiV1);
        var textCommentOnly = new InMemoryAdditionalText("CachePanel.wowui", wowuiV1.Replace("@pad: 12px;", "@pad: 12px; // trailing comment"));
        var textV2 = new InMemoryAdditionalText("CachePanel.wowui", wowuiV1.Replace("Hello Cache", "Updated Cache"));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new WowUiSourceGenerator().AsSourceGenerator()],
            additionalTexts: [textV1],
            parseOptions: parseOpts,
            driverOptions: driverOpts);

        // Run 1: Initial compilation -> New
        driver = driver.RunGeneratorsAndUpdateCompilation(comp1, out var outComp1, out var genDiags1);
        Assert.Empty(genDiags1);
        Assert.Empty(outComp1.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var run1 = driver.GetRunResult().Results[0];
        Assert.Equal([IncrementalStepRunReason.New], GetStepReasons(run1, WowUiGeneratorSteps.SourceInput));
        Assert.Equal([IncrementalStepRunReason.New], GetStepReasons(run1, WowUiGeneratorSteps.EmittedOutput));
        var generatedV1 = Assert.Single(run1.GeneratedSources).SourceText.ToString();

        // Run 2: Modify an UNRELATED .cs file -> BOTH input and emitted output steps MUST be Cached!
        var updatedTree = CSharpSyntaxTree.ParseText(unrelatedV2, parseOpts, path: "Unrelated.cs");
        var comp2 = comp1.ReplaceSyntaxTree(comp1.SyntaxTrees[0], updatedTree);
        driver = driver.RunGeneratorsAndUpdateCompilation(comp2, out var outComp2, out var genDiags2);
        Assert.Empty(genDiags2);
        Assert.Empty(outComp2.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var run2 = driver.GetRunResult().Results[0];
        Assert.Equal([IncrementalStepRunReason.Cached], GetStepReasons(run2, WowUiGeneratorSteps.SourceInput));
        Assert.Equal([IncrementalStepRunReason.Cached], GetStepReasons(run2, WowUiGeneratorSteps.EmittedOutput));
        Assert.Equal([IncrementalStepRunReason.Cached], GetStepReasons(run2, WellKnownGeneratorOutputs.SourceOutput));
        Assert.Equal(generatedV1, Assert.Single(run2.GeneratedSources).SourceText.ToString());

        // Run 3: Add a LESS comment in .wowui that produces IDENTICAL emitted C# -> EmittedOutput is Unchanged, SourceOutput is Cached!
        driver = driver.ReplaceAdditionalText(textV1, textCommentOnly);
        driver = driver.RunGenerators(comp2);
        var runComment = driver.GetRunResult().Results[0];
        Assert.Equal([IncrementalStepRunReason.Modified], GetStepReasons(runComment, WowUiGeneratorSteps.SourceInput));
        Assert.Equal([IncrementalStepRunReason.Unchanged], GetStepReasons(runComment, WowUiGeneratorSteps.EmittedOutput));
        Assert.Equal([IncrementalStepRunReason.Cached], GetStepReasons(runComment, WellKnownGeneratorOutputs.SourceOutput));

        // Run 4: Semantic change to .wowui -> EmittedOutput is Modified and SourceOutput regenerates!
        driver = driver.ReplaceAdditionalText(textCommentOnly, textV2);
        driver = driver.RunGenerators(comp2);
        var runModified = driver.GetRunResult().Results[0];
        Assert.Equal([IncrementalStepRunReason.Modified], GetStepReasons(runModified, WowUiGeneratorSteps.SourceInput));
        Assert.Equal([IncrementalStepRunReason.Modified], GetStepReasons(runModified, WowUiGeneratorSteps.EmittedOutput));
        Assert.Equal([IncrementalStepRunReason.Modified], GetStepReasons(runModified, WellKnownGeneratorOutputs.SourceOutput));
        var generatedV2 = Assert.Single(runModified.GeneratedSources).SourceText.ToString();
        Assert.Contains("Updated Cache", generatedV2, StringComparison.Ordinal);
        Assert.NotEqual(generatedV1, generatedV2);
    }

    [Fact]
    public void M6_09_DesignTokenSourceGenerator_IncrementalCaching_UnrelatedCsEditHitsCacheAndMemberEditRegenerates()
    {
        const string tokenV1 = """
            using WowUI.Style;
            namespace CacheTest.Tokens;

            [DesignToken]
            public readonly record struct BannerToken(
                ColorRgba BgColor,
                float CornerRadius);
            """;

        const string tokenCommentOnly = """
            using WowUI.Style;
            namespace CacheTest.Tokens;

            // Documentation comment edit only
            [DesignToken]
            public readonly record struct BannerToken(
                ColorRgba BgColor,
                float CornerRadius);
            """;

        const string tokenV2 = """
            using WowUI.Style;
            namespace CacheTest.Tokens;

            [DesignToken]
            public readonly record struct BannerToken(
                ColorRgba BgColor,
                float CornerRadius,
                float Elevation);
            """;

        const string unrelatedV1 = "namespace CacheTest.Tokens { public static class Helper { public static int X => 10; } }";
        const string unrelatedV2 = "namespace CacheTest.Tokens { public static class Helper { public static int X => 20; public static int Y => 30; } }";

        var comp1 = CreateTestCompilation(
            ("BannerToken.cs", tokenV1),
            ("Helper.cs", unrelatedV1));
        var parseOpts = (CSharpParseOptions)comp1.SyntaxTrees[0].Options;
        var driverOpts = new GeneratorDriverOptions(
            disabledOutputs: IncrementalGeneratorOutputKind.None,
            trackIncrementalGeneratorSteps: true);

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new DesignTokenSourceGenerator().AsSourceGenerator()],
            parseOptions: parseOpts,
            driverOptions: driverOpts);

        // Run 1: Initial compilation -> New
        driver = driver.RunGeneratorsAndUpdateCompilation(comp1, out var outComp1, out var genDiags1);
        Assert.Empty(genDiags1);
        Assert.Empty(outComp1.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var run1 = driver.GetRunResult().Results[0];
        Assert.Equal([IncrementalStepRunReason.New], GetStepReasons(run1, DesignTokenSourceGenerator.ExtractionStepName));
        Assert.Equal([IncrementalStepRunReason.New], GetStepReasons(run1, DesignTokenSourceGenerator.EmitStepName));
        var patchV1 = Assert.Single(run1.GeneratedSources).SourceText.ToString();
        Assert.Contains("public partial struct BannerTokenPatch", patchV1, StringComparison.Ordinal);

        // Run 2: Modify UNRELATED Helper.cs -> extraction is Unchanged/Cached and BOTH DesignTokenEmit & SourceOutput are Cached!
        var helperV2Tree = CSharpSyntaxTree.ParseText(unrelatedV2, parseOpts, path: "Helper.cs");
        var comp2 = comp1.ReplaceSyntaxTree(comp1.SyntaxTrees[1], helperV2Tree);
        driver = driver.RunGeneratorsAndUpdateCompilation(comp2, out var outComp2, out var genDiags2);
        Assert.Empty(genDiags2);
        Assert.Empty(outComp2.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var run2 = driver.GetRunResult().Results[0];
        Assert.All(
            GetStepReasons(run2, DesignTokenSourceGenerator.ExtractionStepName),
            r => Assert.True(r is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged, $"Unexpected reason: {r}"));
        Assert.Equal([IncrementalStepRunReason.Cached], GetStepReasons(run2, DesignTokenSourceGenerator.EmitStepName));
        Assert.Equal([IncrementalStepRunReason.Cached], GetStepReasons(run2, WellKnownGeneratorOutputs.SourceOutput));

        // Run 3: Comment-only edit in BannerToken.cs -> value-equatable model returns Unchanged, Emit & SourceOutput are Cached!
        var tokenCommentTree = CSharpSyntaxTree.ParseText(tokenCommentOnly, parseOpts, path: "BannerToken.cs");
        var comp3 = comp2.ReplaceSyntaxTree(comp2.SyntaxTrees[0], tokenCommentTree);
        driver = driver.RunGenerators(comp3);

        var run3 = driver.GetRunResult().Results[0];
        Assert.Equal([IncrementalStepRunReason.Unchanged], GetStepReasons(run3, DesignTokenSourceGenerator.ExtractionStepName));
        Assert.Equal([IncrementalStepRunReason.Cached], GetStepReasons(run3, DesignTokenSourceGenerator.EmitStepName));
        Assert.Equal([IncrementalStepRunReason.Cached], GetStepReasons(run3, WellKnownGeneratorOutputs.SourceOutput));

        // Run 4: Add Elevation member to BannerToken.cs -> Modified across all stages and emits Optional<float> Elevation!
        var tokenV2Tree = CSharpSyntaxTree.ParseText(tokenV2, parseOpts, path: "BannerToken.cs");
        var comp4 = comp3.ReplaceSyntaxTree(comp3.SyntaxTrees[0], tokenV2Tree);
        driver = driver.RunGeneratorsAndUpdateCompilation(comp4, out var outComp4, out var genDiags4);
        Assert.Empty(genDiags4);
        Assert.Empty(outComp4.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var run4 = driver.GetRunResult().Results[0];
        Assert.Equal([IncrementalStepRunReason.Modified], GetStepReasons(run4, DesignTokenSourceGenerator.ExtractionStepName));
        Assert.Equal([IncrementalStepRunReason.Modified], GetStepReasons(run4, DesignTokenSourceGenerator.EmitStepName));
        Assert.Equal([IncrementalStepRunReason.Modified], GetStepReasons(run4, WellKnownGeneratorOutputs.SourceOutput));
        var patchV2 = Assert.Single(run4.GeneratedSources).SourceText.ToString();
        Assert.Contains("Optional<float> Elevation", patchV2, StringComparison.Ordinal);
    }

    [Fact]
    public void M6_09_DeterministicSnapshots_WowUiAndDesignTokenOutputsAreByteIdenticalAcrossRunsAndLineEndings()
    {
        const string lfSource =
            "@namespace Snapshot.Deterministic\n" +
            "<template>\n" +
            "  <div class=\"card\">\n" +
            "    <text class=\"lbl\">Deterministic</text>\n" +
            "  </div>\n" +
            "</template>\n" +
            "<style scoped lang=\"less\" token=\"AliasToken\">\n" +
            "@gap: 8px;\n" +
            ".card {\n" +
            "  display: grid;\n" +
            "  grid-template-columns: repeat(2, 1fr);\n" +
            "  gap: @gap;\n" +
            "  border: 1px solid #1677FF;\n" +
            "  box-shadow: 0 4px 12px rgba(0, 0, 0, 0.1);\n" +
            "}\n" +
            "</style>\n";

        var crlfSource = lfSource.Replace("\n", "\r\n", StringComparison.Ordinal);

        var docLf = WowUiParser.Parse("GridCard.wowui", lfSource);
        var docCrlf = WowUiParser.Parse("GridCard.wowui", crlfSource);
        Assert.Empty(docLf.Diagnostics);
        Assert.Empty(docCrlf.Diagnostics);

        var codeLf1 = WowUiCodeEmitter.EmitComponentCode(docLf);
        var codeLf2 = WowUiCodeEmitter.EmitComponentCode(WowUiParser.Parse("GridCard.wowui", lfSource));
        var codeCrlf = WowUiCodeEmitter.EmitComponentCode(docCrlf);

        Assert.Equal(codeLf1, codeLf2);
        Assert.Equal(codeLf1, codeCrlf);
        Assert.DoesNotContain("\r\n", codeLf1, StringComparison.Ordinal);
        Assert.Contains(".Border(1f, ColorRgba.FromHex(\"#1677FF\"))", codeLf1, StringComparison.Ordinal);
        Assert.Contains(".BoxShadow(new BoxShadowLayer(0f, 4f, 12f, 0f, new ColorRgba(0, 0, 0, 26)))", codeLf1, StringComparison.Ordinal);
        Assert.Contains("GridTemplateTracks.From(global::WowUI.Layout.GridTrackSize.Fr(1f), global::WowUI.Layout.GridTrackSize.Fr(1f))", codeLf1, StringComparison.Ordinal);

        // DesignTokenPatchEmitter determinism check
        var spec = new DesignTokenSpec(
            ns: "Snapshot.Deterministic",
            accessibility: "public",
            typeName: "SampleToken",
            typeFullName: "global::Snapshot.Deterministic.SampleToken",
            patchTypeName: "SampleTokenPatch",
            isValueType: true,
            constructionKind: DesignTokenConstructionKind.Constructor,
            members:
            [
                new DesignTokenMemberSpec("Primary", "global::WowUI.Style.ColorRgba"),
                new DesignTokenMemberSpec("Radius", "float")
            ]);

        var patch1 = DesignTokenPatchEmitter.EmitPatchCode(spec);
        var patch2 = DesignTokenPatchEmitter.EmitPatchCode(spec);
        Assert.Equal(patch1, patch2);
        Assert.DoesNotContain("\r\n", patch1, StringComparison.Ordinal);
        Assert.Contains("public partial struct SampleTokenPatch", patch1, StringComparison.Ordinal);
        Assert.Contains("public global::WowUI.Style.Optional<global::WowUI.Style.ColorRgba> Primary;", patch1, StringComparison.Ordinal);
        Assert.Contains("public global::WowUI.Style.Optional<float> Radius;", patch1, StringComparison.Ordinal);
    }

    [Fact]
    public void Issue79_CodeBehindLineShifts_HitIncrementalCacheForAllComponents_AndLessReplaceHandlesAlternationCapturesAndCatastrophicPatternsInLinearTime()
    {
        // 1. Code-behind line shifts (newlines/comments) must keep ALL .wowui components Cached,
        //    and adding a member to one .wowui.cs must leave sibling .wowui ScopedInput & EmittedOutput Cached.
        const string counterWowui = """
            @namespace Issue79.Suite
            <template>
              <div><text>{Label}: {Count.Value}</text></div>
            </template>
            """;

        const string siblingWowui = """
            @namespace Issue79.Suite
            <template>
              <div><text>Sibling Static</text></div>
            </template>
            """;

        const string counterCsV1 = """
            using WowUI.Reactive;
            namespace Issue79.Suite;
            public partial class CounterCard
            {
                public readonly Signal<int> Count = new(1);
                public string Label { get; set; } = "Init";
            }
            """;

        const string counterCsShiftedLines = """
            using WowUI.Reactive;

            // Inserted header comment line 1
            // Inserted header comment line 2


            namespace Issue79.Suite;

            /// <summary>Added XML summary shifting member line numbers by +12 lines.</summary>
            public partial class CounterCard
            {
                private static int ComputeSeed() => 42;

                public readonly Signal<int> Count = new(1);

                public string Label { get; set; } = "Init";
            }
            """;

        const string counterCsAddedMember = """
            using WowUI.Reactive;
            namespace Issue79.Suite;
            public partial class CounterCard
            {
                public readonly Signal<int> Count = new(1);
                public string Label { get; set; } = "Init";
                public int ExtraBadge { get; set; } = 7;
            }
            """;

        var comp1 = CreateTestCompilation(("CounterCard.wowui.cs", counterCsV1));
        var parseOpts = (CSharpParseOptions)comp1.SyntaxTrees[0].Options;
        var driverOpts = new GeneratorDriverOptions(
            disabledOutputs: IncrementalGeneratorOutputKind.None,
            trackIncrementalGeneratorSteps: true);

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new WowUiSourceGenerator().AsSourceGenerator()],
            additionalTexts:
            [
                new InMemoryAdditionalText("CounterCard.wowui", counterWowui),
                new InMemoryAdditionalText("SiblingBanner.wowui", siblingWowui)
            ],
            parseOptions: parseOpts,
            driverOptions: driverOpts);

        // Run 1: Initial build -> New
        driver = driver.RunGeneratorsAndUpdateCompilation(comp1, out var outComp1, out var genDiags1);
        Assert.Empty(genDiags1);
        Assert.Empty(outComp1.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        var run1 = driver.GetRunResult().Results[0];
        Assert.Equal([IncrementalStepRunReason.New, IncrementalStepRunReason.New], GetStepReasons(run1, WowUiGeneratorSteps.EmittedOutput));
        var emittedCounterV1 = run1.GeneratedSources[0].SourceText.ToString();

        // Run 2: Insert blank lines, comments, and private method above properties/signals in CounterCard.wowui.cs
        var comp2 = comp1.ReplaceSyntaxTree(
            comp1.SyntaxTrees[0],
            CSharpSyntaxTree.ParseText(counterCsShiftedLines, parseOpts, path: "CounterCard.wowui.cs"));
        driver = driver.RunGeneratorsAndUpdateCompilation(comp2, out var outComp2, out var genDiags2);
        Assert.Empty(genDiags2);
        Assert.Empty(outComp2.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        var run2 = driver.GetRunResult().Results[0];
        Assert.All(
            GetStepReasons(run2, WowUiGeneratorSteps.CodeBehindInfo),
            static r => Assert.True(r is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged, $"Unexpected reason: {r}"));
        Assert.Equal([IncrementalStepRunReason.Cached, IncrementalStepRunReason.Cached], GetStepReasons(run2, WowUiGeneratorSteps.ScopedInput));
        Assert.Equal([IncrementalStepRunReason.Cached, IncrementalStepRunReason.Cached], GetStepReasons(run2, WowUiGeneratorSteps.EmittedOutput));
        Assert.Equal([IncrementalStepRunReason.Cached, IncrementalStepRunReason.Cached], GetStepReasons(run2, WellKnownGeneratorOutputs.SourceOutput));

        // Clean cold run on shifted source must also produce byte-for-byte identical output (strict Roslyn determinism)
        GeneratorDriver coldDriver = CSharpGeneratorDriver.Create(
            generators: [new WowUiSourceGenerator().AsSourceGenerator()],
            additionalTexts:
            [
                new InMemoryAdditionalText("CounterCard.wowui", counterWowui),
                new InMemoryAdditionalText("SiblingBanner.wowui", siblingWowui)
            ],
            parseOptions: parseOpts,
            driverOptions: driverOpts);
        coldDriver = coldDriver.RunGenerators(comp2);
        Assert.Equal(emittedCounterV1, coldDriver.GetRunResult().Results[0].GeneratedSources[0].SourceText.ToString());

        // Run 3: Add a public inspectable property to CounterCard.wowui.cs -> ONLY CounterCard runs ScopedInput/EmittedOutput; SiblingBanner stays Cached!
        var comp3 = comp2.ReplaceSyntaxTree(
            comp2.SyntaxTrees[0],
            CSharpSyntaxTree.ParseText(counterCsAddedMember, parseOpts, path: "CounterCard.wowui.cs"));
        driver = driver.RunGeneratorsAndUpdateCompilation(comp3, out var outComp3, out var genDiags3);
        Assert.Empty(genDiags3);
        Assert.Empty(outComp3.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        var run3 = driver.GetRunResult().Results[0];
        Assert.Equal([IncrementalStepRunReason.Modified, IncrementalStepRunReason.Cached], GetStepReasons(run3, WowUiGeneratorSteps.ScopedInput));
        Assert.Equal([IncrementalStepRunReason.Modified, IncrementalStepRunReason.Cached], GetStepReasons(run3, WowUiGeneratorSteps.EmittedOutput));
        Assert.Contains("ExtraBadge", run3.GeneratedSources[0].SourceText.ToString(), StringComparison.Ordinal);

        // 2. LESS replace(): alternation '|', capture groups '$1..$9' & '$&', and linear-time immunity to catastrophic backtracking
        var diags = new List<WowDiagnostic>();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var adversarialA = new string('a', 40);
        var rules = LessCompiler.Compile($$"""
            @altGlobal: replace("foo-bar-foo", "foo|bar", "baz", "g");
            @altFirst: replace("foo-bar-foo", "FOO|BAR", "[$&]", "i");
            @captures: replace("btn_primary_lg", "^(btn)_(primary|danger)_(sm|lg)$", "$1-$2--$3");
            @evilDots: replace("{{adversarialA}}", ".*.*.*.*.*x", "-");
            @evilPlus: replace("{{adversarialA}}", "(a+)+b", "-");
            @evilZeroWidth: replace("{{adversarialA}}", "(a*)*c", "-");
            .probe {
              font-family: @altGlobal;
              content: @altFirst;
              grid-area: @captures;
            }
            .safe1 { font-family: @evilDots; }
            .safe2 { font-family: @evilPlus; }
            .safe3 { font-family: @evilZeroWidth; }
            """, diags);
        sw.Stop();

        Assert.Empty(diags);
        Assert.True(sw.ElapsedMilliseconds < 500, $"Expected linear-time LESS replace() to finish in < 500ms, took {sw.ElapsedMilliseconds}ms.");

        var probe = Assert.Single(rules, static r => r.Selector == ".probe");
        Assert.Contains(probe.Declarations, static d => d.Property == "font-family" && d.RawValue == "\"baz-baz-baz\"");
        Assert.Contains(probe.Declarations, static d => d.Property == "content" && d.RawValue == "\"[foo]-bar-foo\"");
        Assert.Contains(probe.Declarations, static d => d.Property == "grid-area" && d.RawValue == "\"btn-primary--lg\"");
        Assert.Contains(Assert.Single(rules, static r => r.Selector == ".safe1").Declarations, d => d.RawValue == $"\"{adversarialA}\"");
        Assert.Contains(Assert.Single(rules, static r => r.Selector == ".safe2").Declarations, d => d.RawValue == $"\"{adversarialA}\"");
        Assert.Contains(Assert.Single(rules, static r => r.Selector == ".safe3").Declarations, d => d.RawValue == $"\"{adversarialA}\"");
    }
}

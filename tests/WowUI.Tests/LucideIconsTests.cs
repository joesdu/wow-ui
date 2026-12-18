extern alias WowUiCompiler;

using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Demo.Shared.Interop.Pages.Owner;
using WowUI.Layout;
using WowUI.Lucide.Icons;
using WowUI.Lucide.Icons.Catalog;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Web;
using WowUI.Style;
using Xunit;

using WowUiInteropAnalyzer = WowUiCompiler::WowUI.Compiler.WowUiInteropAnalyzer;
using WowUiSourceGenerator = WowUiCompiler::WowUI.Compiler.WowUiSourceGenerator;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive unit, interop, rendering, and architecture test suite for <c>WowUI.Lucide.Icons</c>:
/// full catalog integrity (2,199 icons + 325 aliases), reactive <see cref="LucideIconBase"/> lifecycle,
/// <c>[DesignToken] LucideIconToken</c> + source-generated <see cref="LucideIconTokenPatch"/> + <see cref="LucideIconConfig"/>,
/// tree-shakeable subset <see cref="LucideIconRegistry"/> + dynamic <see cref="LucideIcon"/>,
/// pure C# <see cref="Lucide"/> / <see cref="LucideUiExtensions"/> DeclarativeUi integration,
/// <c>.wowui</c> Roslyn source-generator &amp; <c>WOW029</c> analyzer interop,
/// <see cref="RenderFramePipeline"/> + <see cref="SkiaWasmRenderBackend"/> + <see cref="WebGpuRenderBackend"/> rendering,
/// and PE/IL metadata tree-shaking isolation guards.
/// </summary>
public sealed class LucideIconsTests
{
    private static readonly MetadataReference[] CoreReferences = BuildCoreMetadataReferences();

    private sealed class InMemoryAdditionalText(string path, string text) : AdditionalText
    {
        private readonly SourceText _sourceText = SourceText.From(text, Encoding.UTF8);

        public override string Path { get; } = path;

        public override SourceText? GetText(CancellationToken cancellationToken = default) => _sourceText;
    }

    private sealed class CapturingRenderBackend : IRenderBackend
    {
        public string BackendName => "CapturingLucideTestBackend";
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

    private sealed class CatalogSignatureProbe(HashSet<TypeDefinitionHandle> catalogTypes)
        : ISignatureTypeProvider<bool, object?>
    {
        public bool GetPrimitiveType(PrimitiveTypeCode typeCode) => false;

        public bool GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
            => catalogTypes.Contains(handle);

        public bool GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            var tr = reader.GetTypeReference(handle);
            var ns = reader.GetString(tr.Namespace);
            return IsCatalogNamespace(ns);
        }

        public bool GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
            => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        public bool GetSZArrayType(bool elementType) => elementType;
        public bool GetArrayType(bool elementType, ArrayShape shape) => elementType;
        public bool GetByReferenceType(bool elementType) => elementType;
        public bool GetPointerType(bool elementType) => elementType;
        public bool GetPinnedType(bool elementType) => elementType;
        public bool GetGenericMethodParameter(object? genericContext, int index) => false;
        public bool GetGenericTypeParameter(object? genericContext, int index) => false;
        public bool GetModifiedType(bool modifier, bool unmodifiedType, bool isRequired) => modifier || unmodifiedType;
        public bool GetFunctionPointerType(MethodSignature<bool> signature)
            => signature.ReturnType || signature.ParameterTypes.Any(static p => p);

        public bool GetGenericInstantiation(bool genericType, ImmutableArray<bool> typeArguments)
            => genericType || typeArguments.Any(static a => a);
    }

    private sealed class DeclarativeLucideHost : DeclarativeComponent
    {
        private readonly LucideIconRegistry _registry;

        public DeclarativeLucideHost(LucideIconRegistry registry)
        {
            _registry = registry;
        }

        public Signal<LucideIconData?> DynamicData { get; } = new(LucideSearch.Data);
        public Signal<string?> DynamicName { get; } = new("house");
        public int HouseClicks { get; private set; }
        public int HeartClicks { get; private set; }
        public int RegistryClicks { get; private set; }

        protected override UiNode Render()
        {
            return Ui.Div(b =>
            {
                b.Lucide<LucideHouse>(
                    size: 20f,
                    color: ColorRgba.FromHex("#1677FF"),
                    strokeWidth: 1.75f,
                    className: "decl-house",
                    onClick: () => HouseClicks++);

                b.Lucide(
                    LucideHeart.Data,
                    size: 24f,
                    color: ColorRgba.FromHex("#EB2F96"),
                    fill: ColorRgba.FromHex("#FFADD2"),
                    rotate: 15f,
                    className: "decl-heart",
                    onClick: () => HeartClicks++);

                b.Lucide(
                    () => DynamicData.Value,
                    size: 18f,
                    className: "decl-data-reactive");

                b.Lucide(
                    _registry,
                    "search",
                    size: 16f,
                    className: "decl-reg-static");

                b.Lucide(
                    _registry,
                    () => DynamicName.Value,
                    size: 22f,
                    className: "decl-reg-reactive",
                    onClick: () => RegistryClicks++);

                b.Add(global::WowUI.Lucide.Icons.Lucide.Icon<LucidePalette>(
                    size: 28f,
                    color: ColorRgba.FromHex("#722ED1"),
                    className: "decl-palette"));
            });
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

        string[] localDllNames =
        [
            "WowUI.Core.dll",
            "WowUI.Reactive.dll",
            "WowUI.Style.dll",
            "WowUI.Layout.dll",
            "WowUI.Controls.dll",
            "WowUI.Lucide.Icons.dll"
        ];

        foreach (var dllName in localDllNames)
        {
            var fullPath = Path.Combine(AppContext.BaseDirectory, dllName);
            if (seen.Add(fullPath) && File.Exists(fullPath))
            {
                refs.Add(MetadataReference.CreateFromFile(fullPath));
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
            assemblyName: "WowUiLucideInteropTestAssembly",
            syntaxTrees: syntaxTrees,
            references: CoreReferences,
            options: new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));
    }

    private static CSharpGeneratorDriver CreateGeneratorDriver(params AdditionalText[] additionalTexts)
    {
        return CSharpGeneratorDriver.Create(
            generators: [new WowUiSourceGenerator().AsSourceGenerator()],
            additionalTexts: additionalTexts,
            parseOptions: CreateParseOptions());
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

    private static int FindOneBasedLine(string text, string needle)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        var idx = normalized.IndexOf(needle, StringComparison.Ordinal);
        Assert.True(idx >= 0, $"Needle '{needle}' not found.");
        var line = 1;
        for (var i = 0; i < idx; i++)
        {
            if (normalized[i] == '\n')
            {
                line++;
            }
        }
        return line;
    }

    private static bool IsCatalogNamespace(string ns)
        => string.Equals(ns, "WowUI.Lucide.Icons.Catalog", StringComparison.Ordinal)
            || ns.StartsWith("WowUI.Lucide.Icons.Catalog.", StringComparison.Ordinal);

    // =========================================================================
    // 1. Full Catalog Integrity (All 2,199 Icons + 325 Aliases)
    // =========================================================================

    [Fact]
    public void Catalog_All2199Icons_ParseCleanlyWithFiniteCoordinatesAndExact27FilledStrokeLayers()
    {
        Assert.Equal("1.94.0", LucideIconCatalog.LucideVersion);
        Assert.Equal("1.94.0", LucideIconDefaults.LucideVersion);
        Assert.Equal(2199, LucideIconCatalog.IconCount);
        Assert.Equal(325, LucideIconCatalog.AliasCount);

        var names = LucideIconCatalog.AllIconNames;
        Assert.Equal(2199, names.Count);

        var uniqueNames = new HashSet<string>(names.Count, StringComparer.Ordinal);
        var filledLayerCount = 0;

        for (var i = 0; i < names.Count; i++)
        {
            var name = names[i];
            Assert.False(string.IsNullOrWhiteSpace(name));
            Assert.True(uniqueNames.Add(name), $"Duplicate canonical icon name '{name}'.");

            if (i > 0)
            {
                Assert.True(
                    string.CompareOrdinal(names[i - 1], name) < 0,
                    $"AllIconNames is not strictly ordinal-sorted at index {i}: '{names[i - 1]}' vs '{name}'.");
            }

            Assert.True(LucideIconCatalog.TryGet(name, out var data), $"Catalog failed to resolve canonical icon '{name}'.");
            Assert.NotNull(data);
            Assert.Equal(name, data!.Name);

            var strokePath = data.StrokePath;
            Assert.True(strokePath.VerbCount > 0, $"Icon '{name}' produced an empty StrokePath.");
            var strokePoints = strokePath.Points;
            for (var p = 0; p < strokePoints.Length; p++)
            {
                Assert.True(float.IsFinite(strokePoints[p]), $"Icon '{name}' StrokePath contains non-finite coordinate at index {p}.");
            }

            var defaultSpec = data.DefaultSpec;
            if (data.HasFilledStrokeLayer)
            {
                filledLayerCount++;
                var filledPath = data.FilledStrokePath;
                Assert.NotNull(filledPath);
                Assert.True(filledPath!.VerbCount > 0, $"Icon '{name}' HasFilledStrokeLayer=true but FilledStrokePath is empty.");

                var filledPoints = filledPath.Points;
                for (var p = 0; p < filledPoints.Length; p++)
                {
                    Assert.True(float.IsFinite(filledPoints[p]), $"Icon '{name}' FilledStrokePath contains non-finite coordinate at index {p}.");
                }

                Assert.Equal(2, defaultSpec.Layers.Length);
                Assert.True(defaultSpec.Layers[0].UseCurrentColorForStroke);
                Assert.False(defaultSpec.Layers[0].UseCurrentColorForFill);
                Assert.True(defaultSpec.Layers[1].UseCurrentColorForFill);
                Assert.True(defaultSpec.Layers[1].UseCurrentColorForStroke);
            }
            else
            {
                Assert.Null(data.FilledStrokePath);
                Assert.Single(defaultSpec.Layers);
                Assert.True(defaultSpec.Layers[0].UseCurrentColorForStroke);
                Assert.False(defaultSpec.Layers[0].UseCurrentColorForFill);
            }
        }

        Assert.Equal(27, filledLayerCount);
    }

    [Fact]
    public void Catalog_SpotChecksAliasesDistinctNamesTwoLayerFilledIconsSvgPrimitivesAndLookupNormalization()
    {
        // Canonical + official alias ReferenceEquals sharing
        Assert.Same(LucideHouse.Data, LucideHome.Data);
        Assert.True(LucideIconCatalog.TryGet("house", out var houseData));
        Assert.True(LucideIconCatalog.TryGet("home", out var homeData));
        Assert.Same(LucideHouse.Data, houseData);
        Assert.Same(LucideHouse.Data, homeData);

        Assert.Same(LucideSquarePen.Data, LucideEdit.Data);
        Assert.True(LucideIconCatalog.TryGet("square-pen", out var squarePenData));
        Assert.True(LucideIconCatalog.TryGet("edit", out var editData));
        Assert.Same(LucideSquarePen.Data, squarePenData);
        Assert.Same(LucideSquarePen.Data, editData);

        Assert.Same(LucideCircleExclamationPoint.Data, LucideAlertCircle.Data);
        Assert.Same(LucideCircleExclamationPoint.Data, LucideCircleAlert.Data);
        Assert.True(LucideIconCatalog.TryGet("circle-exclamation-point", out var exclamData));
        Assert.True(LucideIconCatalog.TryGet("alert-circle", out var alertCircleData));
        Assert.True(LucideIconCatalog.TryGet("circle-alert", out var circleAlertData));
        Assert.Same(LucideCircleExclamationPoint.Data, exclamData);
        Assert.Same(LucideCircleExclamationPoint.Data, alertCircleData);
        Assert.Same(LucideCircleExclamationPoint.Data, circleAlertData);

        // Distinct icons that only differ by hyphenation (letter-s vs letters)
        Assert.NotSame(LucideLetterS.Data, LucideLetters.Data);
        Assert.Equal("letter-s", LucideLetterS.Data.Name);
        Assert.Equal("letters", LucideLetters.Data.Name);
        Assert.NotEqual(LucideLetterS.Data.StrokePathData, LucideLetters.Data.StrokePathData);

        // 2-layer fill="currentColor" icons: palette, brain-circuit, vault
        LucideIconData[] twoLayerIcons = [LucidePalette.Data, LucideBrainCircuit.Data, LucideVault.Data];
        foreach (var icon in twoLayerIcons)
        {
            Assert.True(icon.HasFilledStrokeLayer, $"Expected '{icon.Name}' to have a filled stroke layer.");
            Assert.NotNull(icon.FilledStrokePath);
            Assert.True(icon.FilledStrokePath!.VerbCount > 0);
            Assert.Equal(2, icon.DefaultSpec.Layers.Length);

            var primary = icon.DefaultSpec.Layers[0];
            Assert.False(primary.UseCurrentColorForFill);
            Assert.Equal(0u, primary.FillRgba);
            Assert.True(primary.UseCurrentColorForStroke);
            Assert.Equal(LucideIconData.DefaultStrokeWidth, primary.StrokeWidth, precision: 4);
            Assert.Equal(VectorStrokeCap.Round, primary.StrokeCap);
            Assert.Equal(VectorStrokeJoin.Round, primary.StrokeJoin);

            var filledLayer = icon.DefaultSpec.Layers[1];
            Assert.True(filledLayer.UseCurrentColorForFill);
            Assert.True(filledLayer.UseCurrentColorForStroke);
            Assert.Equal(LucideIconData.DefaultStrokeWidth, filledLayer.StrokeWidth, precision: 4);
            Assert.Equal(VectorStrokeCap.Round, filledLayer.StrokeCap);
            Assert.Equal(VectorStrokeJoin.Round, filledLayer.StrokeJoin);
        }

        // SVG primitive conversion coverage:
        // <circle> -> closed cubic curves (circle, search)
        Assert.True(LucideCircle.Data.StrokePath.Verbs.IndexOf(VectorPathVerb.CubicTo) >= 0);
        Assert.True(LucideCircle.Data.StrokePath.Verbs.IndexOf(VectorPathVerb.Close) >= 0);
        Assert.True(LucideSearch.Data.StrokePath.Verbs.IndexOf(VectorPathVerb.CubicTo) >= 0);

        // <rect rx> -> rounded rectangle with corner CubicTo + Close (square, credit-card)
        Assert.True(LucideSquare.Data.StrokePath.Verbs.IndexOf(VectorPathVerb.CubicTo) >= 0);
        Assert.True(LucideSquare.Data.StrokePath.Verbs.IndexOf(VectorPathVerb.Close) >= 0);
        Assert.True(LucideCreditCard.Data.StrokePath.Verbs.IndexOf(VectorPathVerb.CubicTo) >= 0);
        Assert.True(LucideCreditCard.Data.StrokePath.Verbs.IndexOf(VectorPathVerb.LineTo) >= 0);

        // <ellipse> -> closed elliptical arc converted to CubicTo + Close (database)
        Assert.True(LucideDatabase.Data.StrokePath.Verbs.IndexOf(VectorPathVerb.CubicTo) >= 0);
        Assert.True(LucideDatabase.Data.StrokePath.Verbs.IndexOf(VectorPathVerb.Close) >= 0);

        // <line> -> explicit LineTo segments (circle-exclamation-point, credit-card)
        Assert.True(LucideCircleExclamationPoint.Data.StrokePath.Verbs.IndexOf(VectorPathVerb.LineTo) >= 0);

        // <polyline> -> connected LineTo segments (inbox: 6-point tray polyline)
        var inboxLineToCount = 0;
        foreach (var verb in LucideInbox.Data.StrokePath.Verbs)
        {
            if (verb == VectorPathVerb.LineTo)
            {
                inboxLineToCount++;
            }
        }
        Assert.True(inboxLineToCount >= 5, $"Expected inbox polyline to produce >= 5 LineTo verbs, got {inboxLineToCount}.");

        // Case-insensitive & trimmed lookup + invalid/null lookup
        Assert.True(LucideIconCatalog.TryGet("  ARROW-RIGHT  ", out var arrowRight));
        Assert.Same(LucideArrowRight.Data, arrowRight);

        Assert.True(LucideIconCatalog.TryGet("\tHoMe\r\n", out var trimmedHome));
        Assert.Same(LucideHouse.Data, trimmedHome);

        Assert.False(LucideIconCatalog.TryGet(null, out var nullData));
        Assert.Null(nullData);
        Assert.False(LucideIconCatalog.TryGet(string.Empty, out var emptyData));
        Assert.Null(emptyData);
        Assert.False(LucideIconCatalog.TryGet("   \t  ", out var wsData));
        Assert.Null(wsData);
        Assert.False(LucideIconCatalog.TryGet("definitely-not-a-lucide-icon", out var unknownData));
        Assert.Null(unknownData);
    }

    // =========================================================================
    // 2. Reactive Component Props, Spin Animation & Zero-Leak Lifecycle
    // =========================================================================

    [Fact]
    public void LucideIconBase_MountDefaultsDimensionsColorInheritanceStrokeFormulaCapsRotateClassesAndClicks()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var parentDiv = arena.CreateNode(ElementTag.Div, "HostDiv");
        arena.AppendChild(root, parentDiv);

        var parentClass = CssAtomRegistry.Intern("lucide-color-host");
        arena.ToggleClass(parentDiv, parentClass, true);
        var inheritedColor = ColorRgba.FromHex("#722ED1");
        var sheetBuilder = new StyleSheetBuilder(scopeId: 0);
        sheetBuilder.Rule(parentClass).Color(inheritedColor);
        var hostSheet = sheetBuilder.Build();

        var clicksA = 0;
        var clicksB = 0;

        using var icon = new LucideHouse();
        icon.Mount(arena, parentDiv);
        DrainScheduler(scheduler);
        StyleResolver.ApplyStyleTree(arena, parentDiv, hostSheet);

        var node = icon.RootNode;
        Assert.Equal(ElementTag.Path, arena.GetTag(node));

        // Automatic `lucide` and `lucide-house` CSS classes
        var lucideAtom = CssAtomRegistry.Intern("lucide");
        var houseAtom = CssAtomRegistry.Intern("lucide-house");
        Assert.Contains(lucideAtom, arena.GetClassAtoms(node));
        Assert.Contains(houseAtom, arena.GetClassAtoms(node));

        // Default 24x24 dimensions + zero-allocation DefaultSpec reuse
        Assert.Equal(24f, arena.GetLayoutSpec(node).Width, precision: 2);
        Assert.Equal(24f, arena.GetLayoutSpec(node).Height, precision: 2);
        var pathTable = VectorPathTable.TryGetFor(arena);
        Assert.NotNull(pathTable);
        Assert.True(pathTable!.TryGet(arena, node, out var initialSpec));
        Assert.Same(LucideHouse.Data.DefaultSpec, initialSpec);

        // CSS color inheritance when Color is null
        Assert.Equal(inheritedColor.Packed, arena.GetVisualStyle(node).TextColorRgba);

        // Explicit Color override still reuses DefaultSpec (currentColor resolved by RenderFramePipeline)
        var overrideColor = ColorRgba.FromHex("#1677FF");
        icon.Color = overrideColor;
        DrainScheduler(scheduler);
        Assert.Equal(overrideColor.Packed, arena.GetVisualStyle(node).TextColorRgba);
        Assert.True(pathTable.TryGet(arena, node, out var specAfterColor));
        Assert.Same(LucideHouse.Data.DefaultSpec, specAfterColor);

        // Clearing Color reverts to ancestor CSS color
        icon.Color = null;
        DrainScheduler(scheduler);
        Assert.Equal(inheritedColor.Packed, arena.GetVisualStyle(node).TextColorRgba);

        // Size / Width / Height precedence & reactive updates
        icon.Size = 32f;
        DrainScheduler(scheduler);
        Assert.Equal(32f, arena.GetLayoutSpec(node).Width, precision: 2);
        Assert.Equal(32f, arena.GetLayoutSpec(node).Height, precision: 2);

        icon.Width = 40f;
        DrainScheduler(scheduler);
        Assert.Equal(40f, arena.GetLayoutSpec(node).Width, precision: 2);
        Assert.Equal(40f, arena.GetLayoutSpec(node).Height, precision: 2);

        icon.Height = 16f;
        DrainScheduler(scheduler);
        Assert.Equal(40f, arena.GetLayoutSpec(node).Width, precision: 2);
        Assert.Equal(16f, arena.GetLayoutSpec(node).Height, precision: 2);

        icon.Width = null;
        DrainScheduler(scheduler);
        Assert.Equal(16f, arena.GetLayoutSpec(node).Width, precision: 2);
        Assert.Equal(16f, arena.GetLayoutSpec(node).Height, precision: 2);

        icon.Height = null;
        DrainScheduler(scheduler);
        Assert.Equal(32f, arena.GetLayoutSpec(node).Width, precision: 2);
        Assert.Equal(32f, arena.GetLayoutSpec(node).Height, precision: 2);

        // StrokeWidth & AbsoluteStrokeWidth formula: effective = strokeWidth * 24 / max(1, min(w, h))
        icon.Size = 48f;
        icon.StrokeWidth = 2f;
        icon.AbsoluteStrokeWidth = false;
        DrainScheduler(scheduler);
        Assert.True(pathTable.TryGet(arena, node, out var relativeSpec));
        Assert.Same(LucideHouse.Data.DefaultSpec, relativeSpec);
        Assert.Equal(2f, relativeSpec!.Layers[0].StrokeWidth, precision: 4);

        icon.AbsoluteStrokeWidth = true;
        DrainScheduler(scheduler);
        Assert.True(pathTable.TryGet(arena, node, out var abs48Spec));
        Assert.Equal(1f, abs48Spec!.Layers[0].StrokeWidth, precision: 4);

        icon.Size = 12f;
        DrainScheduler(scheduler);
        Assert.True(pathTable.TryGet(arena, node, out var abs12Spec));
        Assert.Equal(4f, abs12Spec!.Layers[0].StrokeWidth, precision: 4);

        icon.Width = 48f;
        icon.Height = 12f;
        DrainScheduler(scheduler);
        Assert.True(pathTable.TryGet(arena, node, out var absRectSpec));
        Assert.Equal(4f, absRectSpec!.Layers[0].StrokeWidth, precision: 4);

        // When effectiveStrokeWidth evaluates to 2f with default cap/join/fill, DefaultSpec is reused!
        icon.Width = null;
        icon.Height = null;
        icon.Size = 24f;
        DrainScheduler(scheduler);
        Assert.True(pathTable.TryGet(arena, node, out var abs24Spec));
        Assert.Same(LucideHouse.Data.DefaultSpec, abs24Spec);

        // Custom Fill, StrokeCap, StrokeJoin & reset back to DefaultSpec
        var customFill = ColorRgba.FromHex("#FFADD2");
        icon.AbsoluteStrokeWidth = false;
        icon.StrokeWidth = 2.5f;
        icon.Fill = customFill;
        icon.StrokeCap = VectorStrokeCap.Square;
        icon.StrokeJoin = VectorStrokeJoin.Bevel;
        DrainScheduler(scheduler);
        Assert.True(pathTable.TryGet(arena, node, out var customSpec));
        Assert.NotSame(LucideHouse.Data.DefaultSpec, customSpec);
        Assert.Equal(2.5f, customSpec!.Layers[0].StrokeWidth, precision: 4);
        Assert.Equal(customFill.Packed, customSpec.Layers[0].FillRgba);
        Assert.False(customSpec.Layers[0].UseCurrentColorForFill);
        Assert.Equal(VectorStrokeCap.Square, customSpec.Layers[0].StrokeCap);
        Assert.Equal(VectorStrokeJoin.Bevel, customSpec.Layers[0].StrokeJoin);

        icon.StrokeWidth = null;
        icon.Fill = null;
        icon.StrokeCap = null;
        icon.StrokeJoin = null;
        DrainScheduler(scheduler);
        Assert.True(pathTable.TryGet(arena, node, out var restoredSpec));
        Assert.Same(LucideHouse.Data.DefaultSpec, restoredSpec);

        // Rotate reactive updates
        icon.Rotate = 45f;
        DrainScheduler(scheduler);
        Assert.Equal(45f, StyleResolver.GetComputedStyle(arena, node).RotationDeg, precision: 2);

        icon.Rotate = 0f;
        DrainScheduler(scheduler);
        Assert.Equal(0f, StyleResolver.GetComputedStyle(arena, node).RotationDeg, precision: 2);

        // ClassName dynamic add / replace / clear while preserving `lucide` & `lucide-house`
        var clsAlpha = CssAtomRegistry.Intern("icon-alpha");
        var clsBeta = CssAtomRegistry.Intern("icon-beta");
        var clsGamma = CssAtomRegistry.Intern("icon-gamma");

        icon.ClassName = "icon-alpha   icon-beta";
        DrainScheduler(scheduler);
        Assert.Contains(lucideAtom, arena.GetClassAtoms(node));
        Assert.Contains(houseAtom, arena.GetClassAtoms(node));
        Assert.Contains(clsAlpha, arena.GetClassAtoms(node));
        Assert.Contains(clsBeta, arena.GetClassAtoms(node));

        icon.ClassName = "icon-gamma";
        DrainScheduler(scheduler);
        Assert.Contains(lucideAtom, arena.GetClassAtoms(node));
        Assert.Contains(houseAtom, arena.GetClassAtoms(node));
        Assert.DoesNotContain(clsAlpha, arena.GetClassAtoms(node));
        Assert.DoesNotContain(clsBeta, arena.GetClassAtoms(node));
        Assert.Contains(clsGamma, arena.GetClassAtoms(node));

        icon.ClassName = null;
        DrainScheduler(scheduler);
        Assert.Contains(lucideAtom, arena.GetClassAtoms(node));
        Assert.Contains(houseAtom, arena.GetClassAtoms(node));
        Assert.DoesNotContain(clsGamma, arena.GetClassAtoms(node));

        // OnClick attach / invoke / swap / detach / re-attach
        arena.DispatchEvent(node, EventKind.Click);
        Assert.Equal(0, clicksA);

        icon.OnClick = () => clicksA++;
        DrainScheduler(scheduler);
        arena.DispatchEvent(node, EventKind.Click);
        arena.DispatchEvent(node, EventKind.Click);
        Assert.Equal(2, clicksA);

        icon.OnClick = () => clicksB++;
        DrainScheduler(scheduler);
        arena.DispatchEvent(node, EventKind.Click);
        Assert.Equal(2, clicksA);
        Assert.Equal(1, clicksB);

        icon.OnClick = null;
        DrainScheduler(scheduler);
        arena.DispatchEvent(node, EventKind.Click);
        Assert.Equal(1, clicksB);

        // Clean unmount leaves zero nodes (other than Root + HostDiv), empty VectorPathTable, zero active effects
        icon.Unmount(arena);
        DrainScheduler(scheduler);
        Assert.Equal(0, pathTable.Count);
        Assert.Equal(2, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
    }

    [Fact]
    public void LucideIconBase_SpinAnimation_AdvancesDeterministicallyRespectsSeedMotionAndCleansUpOnUnmount()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var anim = new AnimationController();

        var motionOnTheme = ThemeEngine.Resolve(new ThemeConfig { Token = new SeedTokenPatch { Motion = true } });
        var motionOffTheme = ThemeEngine.Resolve(new ThemeConfig { Token = new SeedTokenPatch { Motion = false } });
        var themeSig = new Signal<ResolvedTheme>(motionOnTheme, scheduler);
        var config = LucideIconConfig.ForTheme(themeSig, scheduler: scheduler);

        using (var icon = new LucideRefreshCw
        {
            Spin = true,
            Animations = anim,
            Config = config
        })
        {
            icon.Mount(arena, root);
            DrainScheduler(scheduler);

            var node = icon.RootNode;
            Assert.True(anim.HasActiveAnimations);
            Assert.True(config.IsMotionEnabled);

            // Deterministic 1000ms linear 0->360deg spin progression
            anim.Advance(arena, 250.0);
            Assert.Equal(90f, StyleResolver.GetCompositorTransform(arena, node).RotationDeg, precision: 2);

            anim.Advance(arena, 250.0);
            Assert.Equal(180f, StyleResolver.GetCompositorTransform(arena, node).RotationDeg, precision: 2);

            anim.Advance(arena, 250.0);
            Assert.Equal(270f, StyleResolver.GetCompositorTransform(arena, node).RotationDeg, precision: 2);

            // Switching SeedToken.Motion = false via Config.Theme cancels/suppresses active spin!
            themeSig.Value = motionOffTheme;
            DrainScheduler(scheduler);
            Assert.False(config.IsMotionEnabled);
            Assert.False(anim.HasActiveAnimations);

            // Re-enabling SeedToken.Motion restarts spin
            themeSig.Value = motionOnTheme;
            DrainScheduler(scheduler);
            Assert.True(anim.HasActiveAnimations);

            // Explicit Theme prop with Motion=false overrides Config.Theme (Motion=true)
            var directMotionOffSig = new Signal<ResolvedTheme>(motionOffTheme, scheduler);
            icon.Theme = directMotionOffSig;
            DrainScheduler(scheduler);
            Assert.False(anim.HasActiveAnimations);

            // Removing explicit Theme falls back to Config.Theme (Motion=true)
            icon.Theme = null;
            DrainScheduler(scheduler);
            Assert.True(anim.HasActiveAnimations);

            // Unmount cancels active spin animation, clears VectorPathTable, releases all subscriptions
            icon.Unmount(arena);
            DrainScheduler(scheduler);

            Assert.False(anim.HasActiveAnimations);
            Assert.Equal(0, VectorPathTable.TryGetFor(arena)?.Count ?? 0);
            Assert.Equal(1, arena.ActiveCount);
            Assert.Equal(0, scheduler.ActiveEffectsCount);
            Assert.Equal(0, themeSig.SubscriberCount);
            Assert.Equal(0, directMotionOffSig.SubscriberCount);
            Assert.Equal(0, config.Patch.SubscriberCount);
        }

        // Verify fallback to arena-attached AnimationController when Animations prop is null
        var arenaAnim = new AnimationController();
        arenaAnim.AttachToArena(arena);
        using (var fallbackIcon = new LucideLoaderCircle { Spin = true })
        {
            fallbackIcon.Mount(arena, root);
            DrainScheduler(scheduler);

            Assert.True(arenaAnim.HasActiveAnimations);
            arenaAnim.Advance(arena, 500.0);
            Assert.Equal(180f, StyleResolver.GetCompositorTransform(arena, fallbackIcon.RootNode).RotationDeg, precision: 2);

            fallbackIcon.Unmount(arena);
            DrainScheduler(scheduler);
            Assert.False(arenaAnim.HasActiveAnimations);
            Assert.Equal(1, arena.ActiveCount);
        }
    }

    // =========================================================================
    // 3. Design Token (LucideIconToken + LucideIconTokenPatch) & LucideIconConfig
    // =========================================================================

    [Fact]
    public void DesignToken_LucideIconTokenPatchAndFullFiveTierPrecedenceChain_WorkAndReactToConfigUpdates()
    {
        var alias = ThemeEngine.Resolve().Alias;

        // 1. Source-generated LucideIconTokenPatch unit contract
        var emptyPatch = default(LucideIconTokenPatch);
        Assert.False(emptyPatch.HasAnyOverride);
        var defaultToken = LucideIconToken.FromAlias(in alias);
        Assert.Equal(24f, defaultToken.Size, precision: 4);
        Assert.Equal(2f, defaultToken.StrokeWidth, precision: 4);
        Assert.False(defaultToken.AbsoluteStrokeWidth);

        var customPatch = new LucideIconTokenPatch
        {
            Size = 20f,
            StrokeWidth = 1.5f,
            AbsoluteStrokeWidth = true
        };
        Assert.True(customPatch.HasAnyOverride);

        var patched = customPatch.ApplyTo(in defaultToken);
        Assert.Equal(defaultToken.Alias, patched.Alias);
        Assert.Equal(20f, patched.Size, precision: 4);
        Assert.Equal(1.5f, patched.StrokeWidth, precision: 4);
        Assert.True(patched.AbsoluteStrokeWidth);

        var viaFromAlias = LucideIconToken.FromAlias(in alias, in customPatch);
        Assert.Equal(patched, viaFromAlias);

        // Deterministic hash changes when patch content changes
        var hashEmpty1 = emptyPatch.GetHash();
        var hashEmpty2 = default(LucideIconTokenPatch).GetHash();
        Assert.Equal(hashEmpty1, hashEmpty2);
        var hashCustom1 = customPatch.GetHash();
        var hashCustom2 = new LucideIconTokenPatch { Size = 20f, StrokeWidth = 1.5f, AbsoluteStrokeWidth = true }.GetHash();
        Assert.Equal(hashCustom1, hashCustom2);
        Assert.NotEqual(hashEmpty1, hashCustom1);

        // 2. Full 5-tier precedence chain:
        //    explicit prop > TokenPatch > Config.Patch > Theme token > LucideIconDefaults
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var themeSig = new Signal<ResolvedTheme>(ThemeEngine.Resolve(), scheduler);
        var config = new LucideIconConfig(
            theme: themeSig,
            patch: new LucideIconTokenPatch
            {
                Size = 28f,
                StrokeWidth = 1.75f,
                AbsoluteStrokeWidth = true
            },
            scheduler: scheduler);

        try
        {
            // Tier 5: LucideIconDefaults (active when no explicit prop, TokenPatch, Config, or Theme)
            LucideIconDefaults.Size = 30f;
            LucideIconDefaults.StrokeWidth = 2.5f;
            LucideIconDefaults.AbsoluteStrokeWidth = true;
            LucideIconDefaults.StrokeCap = VectorStrokeCap.Butt;
            LucideIconDefaults.StrokeJoin = VectorStrokeJoin.Miter;

            using var icon = new LucideCompass();
            icon.Mount(arena, root);
            DrainScheduler(scheduler);

            var node = icon.RootNode;
            var pathTable = VectorPathTable.For(arena);

            Assert.Equal(30f, arena.GetLayoutSpec(node).Width, precision: 2);
            Assert.Equal(30f, arena.GetLayoutSpec(node).Height, precision: 2);
            Assert.True(pathTable.TryGet(arena, node, out var defaultsSpec));
            // 2.5 * 24 / 30 = 2.0
            Assert.Equal(2f, defaultsSpec!.Layers[0].StrokeWidth, precision: 4);
            Assert.Equal(VectorStrokeCap.Butt, defaultsSpec.Layers[0].StrokeCap);
            Assert.Equal(VectorStrokeJoin.Miter, defaultsSpec.Layers[0].StrokeJoin);

            // Tier 4: Theme token overrides LucideIconDefaults (Size=24, StrokeWidth=2, AbsoluteStrokeWidth=false)
            icon.Theme = themeSig;
            DrainScheduler(scheduler);
            Assert.Equal(24f, arena.GetLayoutSpec(node).Width, precision: 2);
            Assert.True(pathTable.TryGet(arena, node, out var themeSpec));
            Assert.Equal(2f, themeSpec!.Layers[0].StrokeWidth, precision: 4);

            // Tier 3: Config.Patch overrides Theme token
            icon.Config = config;
            DrainScheduler(scheduler);
            Assert.Equal(28f, arena.GetLayoutSpec(node).Width, precision: 2);
            Assert.True(pathTable.TryGet(arena, node, out var configSpec));
            Assert.Equal(1.75f * 24f / 28f, configSpec!.Layers[0].StrokeWidth, precision: 4);

            // Reactive Config.UpdatePatch(...) updates mounted icon dimensions & stroke width in place
            var resolvedBefore = config.ResolveToken();
            Assert.Equal(28f, resolvedBefore.Size, precision: 4);

            config.UpdatePatch(new LucideIconTokenPatch
            {
                Size = 36f,
                StrokeWidth = 3f,
                AbsoluteStrokeWidth = false
            });
            DrainScheduler(scheduler);
            Assert.Equal(36f, arena.GetLayoutSpec(node).Width, precision: 2);
            Assert.Equal(36f, arena.GetLayoutSpec(node).Height, precision: 2);
            Assert.True(pathTable.TryGet(arena, node, out var updatedConfigSpec));
            Assert.Equal(3f, updatedConfigSpec!.Layers[0].StrokeWidth, precision: 4);

            // Tier 2: TokenPatch overrides Config.Patch (partially, falling back to Config for unset fields)
            icon.TokenPatch = new LucideIconTokenPatch
            {
                Size = 20f,
                StrokeWidth = 1.25f
            };
            DrainScheduler(scheduler);
            Assert.Equal(20f, arena.GetLayoutSpec(node).Width, precision: 2);
            Assert.True(pathTable.TryGet(arena, node, out var localPatchSpec));
            Assert.Equal(1.25f, localPatchSpec!.Layers[0].StrokeWidth, precision: 4);

            // Tier 1: Explicit props override TokenPatch
            icon.Size = 16f;
            icon.StrokeWidth = 2f;
            icon.AbsoluteStrokeWidth = true;
            DrainScheduler(scheduler);
            Assert.Equal(16f, arena.GetLayoutSpec(node).Width, precision: 2);
            Assert.True(pathTable.TryGet(arena, node, out var explicitSpec));
            // 2 * 24 / 16 = 3.0
            Assert.Equal(3f, explicitSpec!.Layers[0].StrokeWidth, precision: 4);

            // Unwinding back down the chain restores each tier cleanly
            icon.Size = null;
            icon.StrokeWidth = null;
            icon.AbsoluteStrokeWidth = null;
            DrainScheduler(scheduler);
            Assert.Equal(20f, arena.GetLayoutSpec(node).Width, precision: 2);
            Assert.True(pathTable.TryGet(arena, node, out var backToPatchSpec));
            Assert.Equal(1.25f, backToPatchSpec!.Layers[0].StrokeWidth, precision: 4);

            icon.Unmount(arena);
            DrainScheduler(scheduler);
            Assert.Equal(1, arena.ActiveCount);
            Assert.Equal(0, scheduler.ActiveEffectsCount);
            Assert.Equal(0, config.Patch.SubscriberCount);
            Assert.Equal(0, themeSig.SubscriberCount);
        }
        finally
        {
            LucideIconDefaults.Reset();
        }

        Assert.Equal(24f, LucideIconDefaults.Size, precision: 4);
        Assert.Equal(2f, LucideIconDefaults.StrokeWidth, precision: 4);
        Assert.False(LucideIconDefaults.AbsoluteStrokeWidth);
        Assert.Equal(VectorStrokeCap.Round, LucideIconDefaults.StrokeCap);
        Assert.Equal(VectorStrokeJoin.Round, LucideIconDefaults.StrokeJoin);
    }

    // =========================================================================
    // 4. On-Demand Subset Registry (LucideIconRegistry) & Dynamic <LucideIcon>
    // =========================================================================

    [Fact]
    public void SubsetRegistryAndDynamicLucideIcon_SwitchNamesAliasesUnknownAndDirectIconOverride()
    {
        var reg = LucideIconRegistry.Create(LucideHouse.Data, LucideSearch.Data)
            .Register("my-home", LucideHouse.Data);

        Assert.Equal(3, reg.Count);
        Assert.True(reg.Contains("house"));
        Assert.True(reg.Contains("  MY-HOME  "));
        Assert.False(reg.Contains("heart"));
        Assert.False(reg.TryGet(null, out _));
        Assert.False(reg.TryGet("   ", out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LucideIconRegistry(-1));
        Assert.Throws<ArgumentNullException>(() => reg.Register(null!));
        Assert.Throws<ArgumentException>(() => reg.Register("  ", LucideHouse.Data));

        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var lucideAtom = CssAtomRegistry.Intern("lucide");
        var houseAtom = CssAtomRegistry.Intern("lucide-house");
        var searchAtom = CssAtomRegistry.Intern("lucide-search");
        var heartAtom = CssAtomRegistry.Intern("lucide-heart");

        using var icon = new LucideIcon
        {
            Registry = reg,
            Name = "house"
        };
        icon.Mount(arena, root);
        DrainScheduler(scheduler);

        var node = icon.RootNode;
        var pathTable = VectorPathTable.For(arena);

        // Initial: "house"
        Assert.True(pathTable.TryGet(arena, node, out var houseSpec));
        Assert.Same(LucideHouse.Data.DefaultSpec, houseSpec);
        Assert.Contains(lucideAtom, arena.GetClassAtoms(node));
        Assert.Contains(houseAtom, arena.GetClassAtoms(node));

        // Switch Name -> "search": updates geometry & swaps CSS class
        icon.Name = "search";
        DrainScheduler(scheduler);
        Assert.True(pathTable.TryGet(arena, node, out var searchSpec));
        Assert.Same(LucideSearch.Data.DefaultSpec, searchSpec);
        Assert.Contains(lucideAtom, arena.GetClassAtoms(node));
        Assert.DoesNotContain(houseAtom, arena.GetClassAtoms(node));
        Assert.Contains(searchAtom, arena.GetClassAtoms(node));

        // Switch Name -> custom alias with whitespace & uppercase
        icon.Name = "  MY-HOME ";
        DrainScheduler(scheduler);
        Assert.True(pathTable.TryGet(arena, node, out var aliasSpec));
        Assert.Same(LucideHouse.Data.DefaultSpec, aliasSpec);
        Assert.Contains(houseAtom, arena.GetClassAtoms(node));
        Assert.DoesNotContain(searchAtom, arena.GetClassAtoms(node));

        // Switch Name -> unknown icon clears VectorPathTable & removes previous icon class
        icon.Name = "does-not-exist";
        DrainScheduler(scheduler);
        Assert.False(pathTable.TryGet(arena, node, out _));
        Assert.Equal(0, pathTable.Count);
        Assert.Contains(lucideAtom, arena.GetClassAtoms(node));
        Assert.DoesNotContain(houseAtom, arena.GetClassAtoms(node));

        // Direct Icon property overrides Name (even when Name is unknown)
        icon.Icon = LucideHeart.Data;
        DrainScheduler(scheduler);
        Assert.True(pathTable.TryGet(arena, node, out var heartSpec));
        Assert.Same(LucideHeart.Data.DefaultSpec, heartSpec);
        Assert.Contains(heartAtom, arena.GetClassAtoms(node));

        // Clearing direct Icon falls back to Name resolution
        icon.Name = "search";
        icon.Icon = null;
        DrainScheduler(scheduler);
        Assert.True(pathTable.TryGet(arena, node, out var fallbackSearchSpec));
        Assert.Same(LucideSearch.Data.DefaultSpec, fallbackSearchSpec);
        Assert.DoesNotContain(heartAtom, arena.GetClassAtoms(node));
        Assert.Contains(searchAtom, arena.GetClassAtoms(node));

        icon.Unmount(arena);
        DrainScheduler(scheduler);
        Assert.Equal(0, pathTable.Count);
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
    }

    // =========================================================================
    // 5. Pure C# DeclarativeUi (Lucide.Icon / b.Lucide)
    // =========================================================================

    [Fact]
    public void DeclarativeUi_LucideHelpersAndBuilderExtensions_MountReactHandleClicksAndUnmountCleanly()
    {
        var reg = LucideIconRegistry.Create(LucideHouse.Data, LucideSearch.Data, LucideHeart.Data);

        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        using var host = new DeclarativeLucideHost(reg);
        host.Mount(arena, root);
        DrainScheduler(scheduler);

        var children = GetDirectChildren(arena, host.RootNode);
        Assert.Equal(6, children.Count);

        var houseNode = children[0];
        var heartNode = children[1];
        var reactiveDataNode = children[2];
        var staticRegNode = children[3];
        var reactiveRegNode = children[4];
        var paletteNode = children[5];

        var pathTable = VectorPathTable.For(arena);
        Assert.Equal(6, pathTable.Count);

        // 1. b.Lucide<LucideHouse>
        Assert.Equal(ElementTag.Path, arena.GetTag(houseNode));
        Assert.Equal(20f, arena.GetLayoutSpec(houseNode).Width, precision: 2);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena.GetVisualStyle(houseNode).TextColorRgba);
        Assert.True(pathTable.TryGet(arena, houseNode, out var houseSpec));
        Assert.Equal(1.75f, houseSpec!.Layers[0].StrokeWidth, precision: 4);
        Assert.Contains(CssAtomRegistry.Intern("decl-house"), arena.GetClassAtoms(houseNode));

        // 2. b.Lucide(LucideHeart.Data)
        Assert.Equal(24f, arena.GetLayoutSpec(heartNode).Width, precision: 2);
        Assert.Equal(15f, StyleResolver.GetComputedStyle(arena, heartNode).RotationDeg, precision: 2);
        Assert.True(pathTable.TryGet(arena, heartNode, out var heartSpec));
        Assert.Equal(ColorRgba.FromHex("#FFADD2").Packed, heartSpec!.Layers[0].FillRgba);

        // 3. b.Lucide(() => DynamicData.Value)
        Assert.True(pathTable.TryGet(arena, reactiveDataNode, out var dataSpec1));
        Assert.Same(LucideSearch.Data.DefaultSpec, dataSpec1);

        // 4. b.Lucide(reg, "search")
        Assert.True(pathTable.TryGet(arena, staticRegNode, out var regStaticSpec));
        Assert.Same(LucideSearch.Data.DefaultSpec, regStaticSpec);

        // 5. b.Lucide(reg, () => DynamicName.Value)
        Assert.True(pathTable.TryGet(arena, reactiveRegNode, out var regDynSpec1));
        Assert.Same(LucideHouse.Data.DefaultSpec, regDynSpec1);

        // 6. Lucide.Icon<LucidePalette>
        Assert.True(pathTable.TryGet(arena, paletteNode, out var paletteSpec));
        Assert.Same(LucidePalette.Data.DefaultSpec, paletteSpec);
        Assert.Equal(2, paletteSpec!.Layers.Length);

        // Reactive updates on both reactive nodes
        host.DynamicData.Value = LucideVault.Data;
        host.DynamicName.Value = "heart";
        DrainScheduler(scheduler);

        Assert.True(pathTable.TryGet(arena, reactiveDataNode, out var dataSpec2));
        Assert.Same(LucideVault.Data.DefaultSpec, dataSpec2);
        Assert.True(pathTable.TryGet(arena, reactiveRegNode, out var regDynSpec2));
        Assert.Same(LucideHeart.Data.DefaultSpec, regDynSpec2);

        // Click events
        arena.DispatchEvent(houseNode, EventKind.Click);
        arena.DispatchEvent(heartNode, EventKind.Click);
        arena.DispatchEvent(heartNode, EventKind.Click);
        arena.DispatchEvent(reactiveRegNode, EventKind.Click);
        Assert.Equal(1, host.HouseClicks);
        Assert.Equal(2, host.HeartClicks);
        Assert.Equal(1, host.RegistryClicks);

        // Zero-leak unmount
        host.Unmount(arena);
        DrainScheduler(scheduler);

        Assert.Equal(0, pathTable.Count);
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, host.DynamicData.SubscriberCount);
        Assert.Equal(0, host.DynamicName.SubscriberCount);
    }

    [Fact]
    public void LucideIconDataAliasComponentsAndEdgeCaseInputs_HandleInvalidValuesExplicitColorsAndAllFactoryOverloadsSafely()
    {
        // 1. LucideIconData validation & BuildSpec explicit color / NaN fallback handling (1-layer & 2-layer)
        Assert.Throws<ArgumentException>(() => new LucideIconData("   ", "M0 0L24 24"));
        Assert.Throws<ArgumentNullException>(() => new LucideIconData("custom", null!));

        var customStroke = ColorRgba.FromHex("#1677FF");
        var customFill = ColorRgba.FromHex("#E6F4FF");

        var houseNaNSpec = LucideHouse.Data.BuildSpec(float.NaN);
        Assert.Same(LucideHouse.Data.DefaultSpec, houseNaNSpec);
        var houseNegSpec = LucideHouse.Data.BuildSpec(-3f);
        Assert.Same(LucideHouse.Data.DefaultSpec, houseNegSpec);

        var paletteExplicit = LucidePalette.Data.BuildSpec(1.5f, strokeColor: customStroke, fillColor: customFill);
        Assert.Equal(2, paletteExplicit.Layers.Length);
        Assert.Equal(customStroke.Packed, paletteExplicit.Layers[0].StrokeRgba);
        Assert.False(paletteExplicit.Layers[0].UseCurrentColorForStroke);
        Assert.Equal(customFill.Packed, paletteExplicit.Layers[0].FillRgba);
        Assert.False(paletteExplicit.Layers[0].UseCurrentColorForFill);
        Assert.Equal(customStroke.Packed, paletteExplicit.Layers[1].StrokeRgba);
        Assert.Equal(customStroke.Packed, paletteExplicit.Layers[1].FillRgba);
        Assert.False(paletteExplicit.Layers[1].UseCurrentColorForFill);
        Assert.False(paletteExplicit.Layers[1].UseCurrentColorForStroke);

        // 2. Alias component (<LucideHome />) + NaN/negative prop resilience + clean Unmount & Dispose
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var homeAlias = new LucideHome
        {
            Size = float.NaN,
            Width = -10f,
            Height = float.PositiveInfinity,
            StrokeWidth = -2f,
            Rotate = float.NaN
        };
        homeAlias.Mount(arena, root);
        DrainScheduler(scheduler);

        var homeNode = homeAlias.RootNode;
        var pathTable = VectorPathTable.For(arena);
        Assert.True(pathTable.TryGet(arena, homeNode, out var homeSpec));
        Assert.Same(LucideHouse.Data.DefaultSpec, homeSpec);
        Assert.Equal(24f, arena.GetLayoutSpec(homeNode).Width, precision: 2);
        Assert.Equal(24f, arena.GetLayoutSpec(homeNode).Height, precision: 2);
        Assert.Equal(0f, StyleResolver.GetComputedStyle(arena, homeNode).RotationDeg, precision: 2);
        Assert.Contains(CssAtomRegistry.Intern("lucide-house"), arena.GetClassAtoms(homeNode));

        homeAlias.Unmount(arena);
        homeAlias.Dispose();
        DrainScheduler(scheduler);
        Assert.Equal(0, pathTable.Count);
        Assert.Equal(1, arena.ActiveCount);

        // 3. Remaining static Lucide.Icon(...) factory overloads
        var reg = LucideIconRegistry.Create(LucideHouse.Data, LucideSearch.Data);
        var dataSig = new Signal<LucideIconData?>(LucideHouse.Data, scheduler);
        var nameSig = new Signal<string?>("search", scheduler);

        using var factoryHost = Ui.CreateComponent(() =>
            Ui.Div(b =>
            {
                b.Add(global::WowUI.Lucide.Icons.Lucide.Icon(LucideHeart.Data, size: 18f));
                b.Add(global::WowUI.Lucide.Icons.Lucide.Icon(() => dataSig.Value, size: 20f));
                b.Add(global::WowUI.Lucide.Icons.Lucide.Icon(reg, "house", size: 22f));
                b.Add(global::WowUI.Lucide.Icons.Lucide.Icon(reg, () => nameSig.Value, size: 24f));
            }));

        factoryHost.Mount(arena, root);
        DrainScheduler(scheduler);

        var children = GetDirectChildren(arena, factoryHost.RootNode);
        Assert.Equal(4, children.Count);
        Assert.True(pathTable.TryGet(arena, children[0], out var s0));
        Assert.Same(LucideHeart.Data.DefaultSpec, s0);
        Assert.True(pathTable.TryGet(arena, children[1], out var s1));
        Assert.Same(LucideHouse.Data.DefaultSpec, s1);
        Assert.True(pathTable.TryGet(arena, children[2], out var s2));
        Assert.Same(LucideHouse.Data.DefaultSpec, s2);
        Assert.True(pathTable.TryGet(arena, children[3], out var s3));
        Assert.Same(LucideSearch.Data.DefaultSpec, s3);

        dataSig.Value = LucidePalette.Data;
        nameSig.Value = "house";
        DrainScheduler(scheduler);
        Assert.True(pathTable.TryGet(arena, children[1], out var s1Updated));
        Assert.Same(LucidePalette.Data.DefaultSpec, s1Updated);
        Assert.True(pathTable.TryGet(arena, children[3], out var s3Updated));
        Assert.Same(LucideHouse.Data.DefaultSpec, s3Updated);

        factoryHost.Unmount(arena);
        DrainScheduler(scheduler);
        Assert.Equal(0, pathTable.Count);
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, dataSig.SubscriberCount);
        Assert.Equal(0, nameSig.SubscriberCount);
    }

    // =========================================================================
    // 6. .wowui Compiler Bidirectional Interop & WOW029 Diagnostics
    // =========================================================================

    [Fact]
    public void CompiledWowUi_LucideIconShowcase_MountsUpdatesReactivelyHandlesClicksAndUnmountsCleanly()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var styleCache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();

        using var showcase = new LucideIconShowcase();
        showcase.Mount(arena, root);
        showcase.ApplyTheme(arena, in theme, styleCache);
        DrainScheduler(scheduler);

        var children = GetDirectChildren(arena, showcase.RootNode);
        Assert.Equal(2, children.Count);

        var houseNode = children[0];
        var searchNode = children[1];

        Assert.Equal(ElementTag.Path, arena.GetTag(houseNode));
        Assert.Equal(ElementTag.Path, arena.GetTag(searchNode));

        var pathTable = VectorPathTable.For(arena);
        Assert.Equal(2, pathTable.Count);

        // <LucideHouse Size={20f} StrokeWidth={1.75f} AbsoluteStrokeWidth={true} Color={#1677FF} />
        Assert.Equal(20f, arena.GetLayoutSpec(houseNode).Width, precision: 2);
        Assert.Equal(20f, arena.GetLayoutSpec(houseNode).Height, precision: 2);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena.GetVisualStyle(houseNode).TextColorRgba);
        Assert.True(pathTable.TryGet(arena, houseNode, out var houseSpec));
        Assert.Equal(1.75f * 24f / 20f, houseSpec!.Layers[0].StrokeWidth, precision: 4);
        Assert.Contains(CssAtomRegistry.Intern("lucide-house"), arena.GetClassAtoms(houseNode));

        // Selective single-icon alias: @using Search = WowUI.Lucide.Icons.LucideSearch; <Search Size={18f} />
        Assert.Equal(18f, arena.GetLayoutSpec(searchNode).Width, precision: 2);
        Assert.Equal(18f, arena.GetLayoutSpec(searchNode).Height, precision: 2);
        Assert.True(pathTable.TryGet(arena, searchNode, out var searchSpec));
        Assert.Same(LucideSearch.Data.DefaultSpec, searchSpec);
        Assert.Contains(CssAtomRegistry.Intern("lucide-search"), arena.GetClassAtoms(searchNode));

        // Reactive updates propagate cleanly to both compiled child icon components
        var updatedAccent = ColorRgba.FromHex("#52C41A");
        showcase.AccentColor.Value = updatedAccent;
        showcase.HouseSize.Value = 42f;
        DrainScheduler(scheduler);

        Assert.Equal(updatedAccent.Packed, arena.GetVisualStyle(houseNode).TextColorRgba);
        Assert.Equal(updatedAccent.Packed, arena.GetVisualStyle(searchNode).TextColorRgba);
        Assert.Equal(42f, arena.GetLayoutSpec(houseNode).Width, precision: 2);
        Assert.True(pathTable.TryGet(arena, houseNode, out var resizedHouseSpec));
        Assert.Equal(1.75f * 24f / 42f, resizedHouseSpec!.Layers[0].StrokeWidth, precision: 4);

        // Click handlers on both icons
        arena.DispatchEvent(houseNode, EventKind.Click);
        arena.DispatchEvent(houseNode, EventKind.Click);
        arena.DispatchEvent(searchNode, EventKind.Click);
        Assert.Equal(2, showcase.HouseClickCount.Value);
        Assert.Equal(1, showcase.SearchClickCount.Value);

        // Clean unmount
        showcase.Unmount(arena);
        DrainScheduler(scheduler);
        Assert.Equal(0, pathTable.Count);
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, showcase.AccentColor.SubscriberCount);
        Assert.Equal(0, showcase.HouseSize.SubscriberCount);
    }

    [Fact]
    public async Task RoslynGeneratorAndInteropAnalyzer_LucideWowUiNamespaceAndAliasImportsCompileCleanlyAndRejectAsyncOnClickWithWow029()
    {
        // Part A: Valid .wowui combining namespace import + selective single-icon alias compiles with 0 errors, 0 warnings, 0 analyzer diags
        const string validWowUi = """
            @namespace LucideCompilerTests;
            @using WowUI.Lucide.Icons;
            @using Search = WowUI.Lucide.Icons.LucideSearch;
            @using WowUI.Reactive;
            @using WowUI.Style;

            @component ToolbarIcons {
                public Signal<ColorRgba> Accent { get; } = new(ColorRgba.FromHex("#1677FF"));
                private int _clicks;

                private void HandleClick()
                {
                    _clicks++;
                }

                return (
                    <div class="toolbar">
                        <LucideHouse Size={20} StrokeWidth={1.75f} AbsoluteStrokeWidth={true} Color={Accent.Value} OnClick={HandleClick} />
                        <Search Size={18} />
                    </div>
                );
            }
            """;

        var validComp = CreateTestCompilation(("Seed.cs", "namespace LucideCompilerTests { public static class Seed {} }"));
        GeneratorDriver validDriver = CreateGeneratorDriver(new InMemoryAdditionalText("C:/proj/ToolbarIcons.wowui", validWowUi));
        _ = validDriver.RunGeneratorsAndUpdateCompilation(validComp, out var updatedValidComp, out var validGenDiags);

        Assert.Empty(validGenDiags);

        var validWithAnalyzers = updatedValidComp.WithAnalyzers(
            ImmutableArray.Create<DiagnosticAnalyzer>(new WowUiInteropAnalyzer()));
        var allValidDiags = await validWithAnalyzers.GetAllDiagnosticsAsync();
        var validWarningsOrErrors = allValidDiags
            .Where(static d => d.Severity >= DiagnosticSeverity.Warning)
            .ToArray();
        Assert.True(
            validWarningsOrErrors.Length == 0,
            "Expected 0 compiler/analyzer warnings or errors:\n" + string.Join("\n", validWarningsOrErrors.Select(static d => d.ToString())));

        using var peStream = new MemoryStream();
        var emitResult = updatedValidComp.Emit(peStream);
        Assert.True(
            emitResult.Success,
            "Failed to emit compiled .wowui Lucide component:\n" + string.Join("\n", emitResult.Diagnostics.Select(static d => d.ToString())));

        // Part B: Assigning async lambda / Func<Task> / Task method group to <LucideHouse OnClick={...} /> triggers WOW029 mapped to .wowui!
        const string asyncOnClickWowUi =
            "@namespace LucideCompilerTests;\n" +
            "@using System;\n" +
            "@using System.Threading.Tasks;\n" +
            "@using WowUI.Lucide.Icons;\n" +
            "\n" +
            "@component BadAsyncIconBar {\n" +
            "    private Func<Task> AsyncAction => SaveAsync;\n" +
            "    private Task SaveAsync() => Task.CompletedTask;\n" +
            "    private void SyncClick() { }\n" +
            "\n" +
            "    return (\n" +
            "        <div class=\"bar\">\n" +
            "            <LucideHouse OnClick={async () => await SaveAsync()} />\n" +
            "            <LucideHouse OnClick={AsyncAction} />\n" +
            "            <LucideHouse OnClick={SaveAsync} />\n" +
            "            <LucideHouse OnClick={SyncClick} />\n" +
            "        </div>\n" +
            "    );\n" +
            "}\n";

        const string badPath = "C:/proj/BadAsyncIconBar.wowui";
        var badComp = CreateTestCompilation(("Seed.cs", "namespace LucideCompilerTests { public static class Seed {} }"));
        GeneratorDriver badDriver = CreateGeneratorDriver(new InMemoryAdditionalText(badPath, asyncOnClickWowUi));
        _ = badDriver.RunGeneratorsAndUpdateCompilation(badComp, out var updatedBadComp, out var badGenDiags);
        Assert.Empty(badGenDiags);

        var badWithAnalyzers = updatedBadComp.WithAnalyzers(
            ImmutableArray.Create<DiagnosticAnalyzer>(new WowUiInteropAnalyzer()));
        var analyzerDiags = await badWithAnalyzers.GetAnalyzerDiagnosticsAsync();

        var wow029 = analyzerDiags.Where(static d => d.Id == "WOW029").ToList();
        Assert.Equal(3, wow029.Count);

        var expectedLines = new[]
        {
            FindOneBasedLine(asyncOnClickWowUi, "OnClick={async () => await SaveAsync()}"),
            FindOneBasedLine(asyncOnClickWowUi, "OnClick={AsyncAction}"),
            FindOneBasedLine(asyncOnClickWowUi, "OnClick={SaveAsync}")
        };
        var actualLines = wow029
            .Select(static d => d.Location.GetMappedLineSpan().StartLinePosition.Line + 1)
            .OrderBy(static l => l)
            .ToArray();

        Assert.Equal(expectedLines, actualLines);
        Assert.All(wow029, diag =>
        {
            Assert.Equal(DiagnosticSeverity.Error, diag.Severity);
            var mapped = diag.Location.GetMappedLineSpan();
            Assert.True(mapped.IsValid);
            Assert.Equal(badPath, mapped.Path);
            Assert.Contains("WOW029", diag.Id, StringComparison.Ordinal);
        });
    }

    // =========================================================================
    // 7. Rendering Pipeline & Cross-Backend Vector Rendering (DisplayList / SkiaWasm / WebGPU)
    // =========================================================================

    [Fact]
    public void RenderingPipeline_StandardAndTwoLayerIcons_EmitResolvedDrawPathsRasterizeInSkiaAndRoundTripWebGpu()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        ref var rootLayout = ref arena.GetLayoutSpec(root);
        rootLayout.Width = 128f;
        rootLayout.Height = 64f;
        rootLayout.HasExplicitWidth = true;
        rootLayout.HasExplicitHeight = true;
        rootLayout.IsFlexRow = true;

        var houseColor = ColorRgba.FromHex("#1677FF");
        var paletteColor = ColorRgba.FromHex("#722ED1");

        using var house = new LucideHouse { Size = 64f, Color = houseColor };
        using var palette = new LucidePalette { Size = 64f, Color = paletteColor };
        house.Mount(arena, root);
        palette.Mount(arena, root);
        DrainScheduler(scheduler);

        var layout = new FlexLayoutEngine();
        using var capturing = new CapturingRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, capturing);

        pipeline.TickFrame(root, 128f, 64f, 1f);
        Assert.NotNull(capturing.LastSubmittedList);

        var dl = capturing.LastSubmittedList!;
        dl.ClearColorRgba = 0xFFFFFFFFu;

        var drawPaths = new List<DisplayListCommand>();
        for (var i = 0; i < dl.Commands.Count; i++)
        {
            if (dl.Commands[i].Kind == DisplayListCommandKind.DrawPath)
            {
                drawPaths.Add(dl.Commands[i]);
            }
        }

        // 1 layer from LucideHouse + 2 layers from LucidePalette (stroke + fill="currentColor" dots)
        Assert.Equal(3, drawPaths.Count);
        Assert.All(drawPaths, cmd =>
        {
            Assert.False(cmd.VectorPath.UseCurrentColorForFill);
            Assert.False(cmd.VectorPath.UseCurrentColorForStroke);
            Assert.Equal(VectorStrokeCap.Round, cmd.VectorPath.StrokeCap);
            Assert.Equal(VectorStrokeJoin.Round, cmd.VectorPath.StrokeJoin);
        });

        // Layer 0: LucideHouse stroked with resolved #1677FF
        var houseCmd = drawPaths[0];
        Assert.Equal(houseColor.Packed, houseCmd.VectorPath.StrokeRgba);
        Assert.Equal(0u, houseCmd.VectorPath.FillRgba);
        Assert.Equal(LucideHouse.Data.StrokePath.VerbCount, houseCmd.VectorPath.Path.VerbCount);

        // Layer 1: LucidePalette outer stroked outline with resolved #722ED1
        var paletteStrokeCmd = drawPaths[1];
        Assert.Equal(paletteColor.Packed, paletteStrokeCmd.VectorPath.StrokeRgba);
        Assert.Equal(0u, paletteStrokeCmd.VectorPath.FillRgba);
        Assert.Equal(LucidePalette.Data.StrokePath.VerbCount, paletteStrokeCmd.VectorPath.Path.VerbCount);

        // Layer 2: LucidePalette filled paint dots with BOTH FillRgba & StrokeRgba resolved to #722ED1
        var paletteFilledCmd = drawPaths[2];
        Assert.Equal(paletteColor.Packed, paletteFilledCmd.VectorPath.FillRgba);
        Assert.Equal(paletteColor.Packed, paletteFilledCmd.VectorPath.StrokeRgba);
        Assert.Equal(LucidePalette.Data.FilledStrokePath!.VerbCount, paletteFilledCmd.VectorPath.Path.VerbCount);

        // Cross-backend 1: SkiaWasm software rasterization renders both icons into colored pixels
        using var skia = new SkiaWasmRenderBackend();
        skia.OnSurfaceChanged(128, 64, 1f);
        skia.SubmitFrame(dl, 128f, 64f, 1f);

        var blueHits = 0;
        for (var y = 0; y < 64; y++)
        {
            for (var x = 0; x < 64; x++)
            {
                var px = skia.SamplePixelRgba(x, y);
                if (px.B > 200 && px.R < 80)
                {
                    blueHits++;
                }
            }
        }
        Assert.True(blueHits > 50, $"Expected rasterized blue LucideHouse stroke pixels, found {blueHits}.");

        var purpleHits = 0;
        for (var y = 0; y < 64; y++)
        {
            for (var x = 64; x < 128; x++)
            {
                var px = skia.SamplePixelRgba(x, y);
                if (px.B > 180 && px.R > 90 && px.G < 100)
                {
                    purpleHits++;
                }
            }
        }
        Assert.True(purpleHits > 50, $"Expected rasterized purple LucidePalette stroke+dot pixels, found {purpleHits}.");

        // Cross-backend 2: WebGPU v2 binary encode/decode round-trip preserves all 3 DrawPath layers
        using var webGpu = new WebGpuRenderBackend();
        _ = webGpu.EncodeDisplayList(dl, 128f, 64f, 1f);
        var decoded = WebGpuRenderBackend.DecodeDisplayList(webGpu.LastEncodedFrame);
        var decodedPaths = decoded.Commands.Where(static c => c.Kind == DisplayListCommandKind.DrawPath).ToArray();

        Assert.Equal(3, decodedPaths.Length);
        Assert.Equal(houseColor.Packed, decodedPaths[0].VectorPath.StrokeRgba);
        Assert.Equal(0u, decodedPaths[0].VectorPath.FillRgba);
        Assert.Equal(LucideHouse.Data.StrokePath.VerbCount, decodedPaths[0].VectorPath.Path.VerbCount);

        Assert.Equal(paletteColor.Packed, decodedPaths[1].VectorPath.StrokeRgba);
        Assert.Equal(0u, decodedPaths[1].VectorPath.FillRgba);
        Assert.Equal(LucidePalette.Data.StrokePath.VerbCount, decodedPaths[1].VectorPath.Path.VerbCount);

        Assert.Equal(paletteColor.Packed, decodedPaths[2].VectorPath.FillRgba);
        Assert.Equal(paletteColor.Packed, decodedPaths[2].VectorPath.StrokeRgba);
        Assert.Equal(LucidePalette.Data.FilledStrokePath!.VerbCount, decodedPaths[2].VectorPath.Path.VerbCount);

        house.Unmount(arena);
        palette.Unmount(arena);
        DrainScheduler(scheduler);
        Assert.Equal(1, arena.ActiveCount);
    }

    // =========================================================================
    // 8. Architecture Tree-Shaking Guard Test (PE / IL Metadata Inspection)
    // =========================================================================

    [Fact]
    public void ArchitectureGuard_NoCoreOrIndividualIconTypeReferencesLucideIconCatalog()
    {
        var assemblyPath = Path.Combine(AppContext.BaseDirectory, "WowUI.Lucide.Icons.dll");
        Assert.True(File.Exists(assemblyPath), $"Compiled assembly not found at '{assemblyPath}'.");

        using var stream = File.OpenRead(assemblyPath);
        using var peReader = new PEReader(stream);
        var mr = peReader.GetMetadataReader();

        // Collect all TypeDefinitions belonging to WowUI.Lucide.Icons.Catalog (including nested holders)
        var catalogTypes = new HashSet<TypeDefinitionHandle>();
        var coreTypeChecks = new HashSet<string>(StringComparer.Ordinal)
        {
            "LucideIconBase",
            "LucideIcon",
            "LucideIconData",
            "LucideIconRegistry",
            "LucideIconToken",
            "LucideIconTokenPatch",
            "LucideIconDefaults",
            "LucideIconConfig",
            "Lucide",
            "LucideUiExtensions",
            "LucideHouse",
            "LucideHome",
            "LucideSearch",
            "LucidePalette"
        };
        var verifiedCoreTypes = new HashSet<string>(StringComparer.Ordinal);
        TypeDefinitionHandle? catalogTypeHandle = null;

        foreach (var tdHandle in mr.TypeDefinitions)
        {
            var ns = GetEffectiveNamespace(mr, tdHandle);
            if (IsCatalogNamespace(ns))
            {
                catalogTypes.Add(tdHandle);
                var td = mr.GetTypeDefinition(tdHandle);
                if (string.Equals(mr.GetString(td.Name), "LucideIconCatalog", StringComparison.Ordinal))
                {
                    catalogTypeHandle = tdHandle;
                }
            }
        }

        Assert.NotNull(catalogTypeHandle);
        Assert.NotEmpty(catalogTypes);

        // Positive control: prove our IL token walker actually detects LucideIconCatalog.TryGet referencing LucideHouse.Data
        var houseDataTokenFoundInCatalog = false;
        var catalogDef = mr.GetTypeDefinition(catalogTypeHandle!.Value);
        foreach (var methodHandle in catalogDef.GetMethods())
        {
            var methodDef = mr.GetMethodDefinition(methodHandle);
            if (!string.Equals(mr.GetString(methodDef.Name), "TryGet", StringComparison.Ordinal))
            {
                continue;
            }

            var rva = methodDef.RelativeVirtualAddress;
            Assert.True(rva > 0);
            var ilBytes = peReader.GetMethodBody(rva).GetILBytes();
            Assert.NotNull(ilBytes);

            foreach (var token in EnumerateIlMetadataTokens(ilBytes!))
            {
                if (token.Kind == HandleKind.FieldDefinition)
                {
                    var fd = mr.GetFieldDefinition((FieldDefinitionHandle)token);
                    var declType = mr.GetTypeDefinition(fd.GetDeclaringType());
                    if (string.Equals(mr.GetString(declType.Name), "LucideHouse", StringComparison.Ordinal)
                        && string.Equals(mr.GetString(fd.Name), "Data", StringComparison.Ordinal))
                    {
                        houseDataTokenFoundInCatalog = true;
                        break;
                    }
                }
            }
        }
        Assert.True(houseDataTokenFoundInCatalog, "Positive control failed: IL token scanner did not detect LucideHouse.Data in LucideIconCatalog.TryGet.");

        // Guard scan: EVERY non-catalog type in WowUI.Lucide.Icons (core + all 2,199 icons + 325 aliases + compiler-generated closures)
        // must have ZERO references to WowUI.Lucide.Icons.Catalog in base type, signatures, locals, or IL instructions!
        var sigProbe = new CatalogSignatureProbe(catalogTypes);
        var scannedNonCatalogTypes = 0;

        foreach (var tdHandle in mr.TypeDefinitions)
        {
            if (catalogTypes.Contains(tdHandle))
            {
                continue;
            }

            var td = mr.GetTypeDefinition(tdHandle);
            var typeName = mr.GetString(td.Name);
            var effectiveNs = GetEffectiveNamespace(mr, tdHandle);
            if (string.Equals(effectiveNs, "WowUI.Lucide.Icons", StringComparison.Ordinal) && coreTypeChecks.Contains(typeName))
            {
                verifiedCoreTypes.Add(typeName);
            }

            scannedNonCatalogTypes++;

            if (!td.BaseType.IsNil)
            {
                Assert.False(
                    ReferencesCatalog(mr, td.BaseType, catalogTypes, sigProbe),
                    $"Type '{effectiveNs}.{typeName}' base type illegally references LucideIconCatalog.");
            }

            foreach (var fieldHandle in td.GetFields())
            {
                var field = mr.GetFieldDefinition(fieldHandle);
                Assert.False(
                    field.DecodeSignature(sigProbe, genericContext: null),
                    $"Field '{effectiveNs}.{typeName}.{mr.GetString(field.Name)}' illegally references LucideIconCatalog.");
            }

            foreach (var methodHandle in td.GetMethods())
            {
                var method = mr.GetMethodDefinition(methodHandle);
                var sig = method.DecodeSignature(sigProbe, genericContext: null);
                Assert.False(
                    sig.ReturnType || sig.ParameterTypes.Any(static p => p),
                    $"Method signature '{effectiveNs}.{typeName}.{mr.GetString(method.Name)}' illegally references LucideIconCatalog.");

                if (method.RelativeVirtualAddress == 0)
                {
                    continue;
                }

                var body = peReader.GetMethodBody(method.RelativeVirtualAddress);
                if (!body.LocalSignature.IsNil)
                {
                    var localTypes = mr.GetStandaloneSignature(body.LocalSignature).DecodeLocalSignature(sigProbe, genericContext: null);
                    Assert.False(
                        localTypes.Any(static l => l),
                        $"Method locals in '{effectiveNs}.{typeName}.{mr.GetString(method.Name)}' illegally reference LucideIconCatalog.");
                }

                var ilBytes = body.GetILBytes();
                if (ilBytes is null)
                {
                    continue;
                }

                foreach (var token in EnumerateIlMetadataTokens(ilBytes))
                {
                    Assert.False(
                        ReferencesCatalog(mr, token, catalogTypes, sigProbe),
                        $"IL instruction in '{effectiveNs}.{typeName}.{mr.GetString(method.Name)}' illegally references LucideIconCatalog.");
                }
            }
        }

        Assert.Equal(coreTypeChecks.Count, verifiedCoreTypes.Count);
        Assert.True(scannedNonCatalogTypes > 2500, $"Expected > 2500 non-catalog types scanned, got {scannedNonCatalogTypes}.");
    }

    private static string GetEffectiveNamespace(MetadataReader mr, TypeDefinitionHandle handle)
    {
        var current = handle;
        while (true)
        {
            var td = mr.GetTypeDefinition(current);
            var declaring = td.GetDeclaringType();
            if (declaring.IsNil)
            {
                return mr.GetString(td.Namespace);
            }
            current = declaring;
        }
    }

    private static bool ReferencesCatalog(
        MetadataReader mr,
        EntityHandle handle,
        HashSet<TypeDefinitionHandle> catalogTypes,
        CatalogSignatureProbe sigProbe)
    {
        switch (handle.Kind)
        {
            case HandleKind.TypeDefinition:
                return catalogTypes.Contains((TypeDefinitionHandle)handle);

            case HandleKind.TypeReference:
                return IsCatalogNamespace(mr.GetString(mr.GetTypeReference((TypeReferenceHandle)handle).Namespace));

            case HandleKind.TypeSpecification:
                return mr.GetTypeSpecification((TypeSpecificationHandle)handle).DecodeSignature(sigProbe, genericContext: null);

            case HandleKind.MethodDefinition:
                return catalogTypes.Contains(mr.GetMethodDefinition((MethodDefinitionHandle)handle).GetDeclaringType());

            case HandleKind.FieldDefinition:
                return catalogTypes.Contains(mr.GetFieldDefinition((FieldDefinitionHandle)handle).GetDeclaringType());

            case HandleKind.MemberReference:
                var memberRef = mr.GetMemberReference((MemberReferenceHandle)handle);
                return ReferencesCatalog(mr, memberRef.Parent, catalogTypes, sigProbe);

            case HandleKind.MethodSpecification:
                var methodSpec = mr.GetMethodSpecification((MethodSpecificationHandle)handle);
                if (ReferencesCatalog(mr, methodSpec.Method, catalogTypes, sigProbe))
                {
                    return true;
                }
                var specArgs = methodSpec.DecodeSignature(sigProbe, genericContext: null);
                return specArgs.Any(static a => a);

            default:
                return false;
        }
    }

    private static List<EntityHandle> EnumerateIlMetadataTokens(byte[] il)
    {
        var tokens = new List<EntityHandle>();
        var i = 0;
        while (i < il.Length)
        {
            var op = il[i++];
            if (op == 0xFE)
            {
                Assert.True(i < il.Length, "Truncated 0xFE IL instruction.");
                var op2 = il[i++];
                switch (op2)
                {
                    case 0x06: // ldftn
                    case 0x07: // ldvirtftn
                    case 0x15: // initobj
                    case 0x16: // constrained.
                    case 0x1C: // sizeof
                        tokens.Add(MetadataTokens.EntityHandle(BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(i, 4))));
                        i += 4;
                        break;
                    case 0x09: // ldarg
                    case 0x0A: // ldarga
                    case 0x0B: // starg
                    case 0x0C: // ldloc
                    case 0x0D: // ldloca
                    case 0x0E: // stloc
                        i += 2;
                        break;
                    case 0x12: // unaligned.
                    case 0x19: // no.
                        i += 1;
                        break;
                }
                continue;
            }

            switch (op)
            {
                // 4-byte metadata token operands
                case 0x27: // jmp
                case 0x28: // call
                case 0x29: // calli
                case 0x6F: // callvirt
                case 0x70: // cpobj
                case 0x71: // ldobj
                case 0x73: // newobj
                case 0x74: // castclass
                case 0x75: // isinst
                case 0x79: // unbox
                case 0x7B: // ldfld
                case 0x7C: // ldflda
                case 0x7D: // stfld
                case 0x7E: // ldsfld
                case 0x7F: // ldsflda
                case 0x80: // stsfld
                case 0x81: // stobj
                case 0x8C: // box
                case 0x8D: // newarr
                case 0x8F: // ldelema
                case 0xA3: // ldelem
                case 0xA4: // stelem
                case 0xA5: // unbox.any
                case 0xC2: // refanyval
                case 0xC6: // mkrefany
                case 0xD0: // ldtoken
                    tokens.Add(MetadataTokens.EntityHandle(BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(i, 4))));
                    i += 4;
                    break;

                // 1-byte operands
                case >= 0x0E and <= 0x13:
                case 0x1F:
                case >= 0x2B and <= 0x37:
                case 0xDE:
                    i += 1;
                    break;

                // 4-byte non-token operands (int32 / float32 / branch / ldstr)
                case 0x20:
                case 0x22:
                case >= 0x38 and <= 0x44:
                case 0x72:
                case 0xDD:
                    i += 4;
                    break;

                // 8-byte operands (int64 / float64)
                case 0x21:
                case 0x23:
                    i += 8;
                    break;

                // switch (uint32 count + count * int32 offsets)
                case 0x45:
                    var count = BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(i, 4));
                    i += 4 + (count * 4);
                    break;
            }
        }

        return tokens;
    }
}

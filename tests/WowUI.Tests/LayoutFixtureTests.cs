using System.Globalization;
using System.Text;
using WowUI.Core;
using WowUI.Layout;
using Xunit;

namespace WowUI.Tests;

/// <summary>Provenance classification for layout expectation fixtures.</summary>
public enum LayoutFixtureOrigin
{
    /// <summary>Original WowUI fixture derived directly from W3C CSS layout specifications.</summary>
    WowUiOriginal = 0,

    /// <summary>Fixture adapted from an MIT-licensed upstream test suite (attribution required).</summary>
    AdaptedMit = 1
}

/// <summary>Expected layout rectangle in logical pixels with comparison tolerance.</summary>
public readonly record struct ExpectedLayoutRect(
    float X,
    float Y,
    float Width,
    float Height,
    float Tolerance = 0.01f);

/// <summary>Declarative node specification used by table-driven layout fixtures.</summary>
public sealed class LayoutFixtureNode
{
    public string Name { get; init; } = "Node";
    public ElementTag Tag { get; init; } = ElementTag.Div;

    public bool IsFlexRow { get; init; }
    public float? Width { get; init; }
    public float? Height { get; init; }
    public float MinWidth { get; init; }
    public float MinHeight { get; init; }
    public float Gap { get; init; }
    public float FlexGrow { get; init; }
    public float FlexShrink { get; init; } = 1f;
    public EdgeInsets Margin { get; init; } = EdgeInsets.Zero;
    public EdgeInsets Border { get; init; } = EdgeInsets.Zero;
    public EdgeInsets Padding { get; init; } = EdgeInsets.Zero;
    public byte JustifyContent { get; init; }
    public byte AlignItems { get; init; }

    public string? Text { get; init; }
    public float FontSize { get; init; } = 14f;
    public NodeBoundaryFlags Boundaries { get; init; } = NodeBoundaryFlags.None;

    /// <summary>Optional hook for configuring extended layout properties (e.g. LayoutStyleTable in M3-02/M3-05).</summary>
    public Action<NodeArena, NodeId>? ConfigureExtra { get; init; }

    public ExpectedLayoutRect? ExpectedBorderBox { get; init; }
    public ExpectedLayoutRect? ExpectedContentBox { get; init; }

    public IReadOnlyList<LayoutFixtureNode> Children { get; init; } = Array.Empty<LayoutFixtureNode>();

    internal NodeLayoutSpec ToNodeLayoutSpec() => new()
    {
        IsFlexRow = IsFlexRow,
        HasExplicitWidth = Width.HasValue,
        HasExplicitHeight = Height.HasValue,
        Width = Width ?? 0f,
        Height = Height ?? 0f,
        MinWidth = MinWidth,
        MinHeight = MinHeight,
        Gap = Gap,
        FlexGrow = FlexGrow,
        FlexShrink = FlexShrink,
        Margin = Margin,
        Border = Border,
        Padding = Padding,
        JustifyContent = JustifyContent,
        AlignItems = AlignItems
    };
}

/// <summary>Single table-driven layout test fixture with provenance and viewport dimensions.</summary>
public sealed record LayoutFixtureCase(
    string Name,
    float ViewportWidth,
    float ViewportHeight,
    LayoutFixtureNode Root,
    LayoutFixtureOrigin Origin = LayoutFixtureOrigin.WowUiOriginal,
    string Attribution = "WowUI original fixture (W3C CSS Flexible Box Layout Module Level 1)",
    ITextMeasurer? TextMeasurer = null)
{
    public override string ToString() => Name;
}

/// <summary>Result of executing a <see cref="LayoutFixtureCase"/> through <see cref="LayoutFixtureRunner"/>.</summary>
internal sealed record LayoutFixtureResult(
    NodeArena Arena,
    NodeId RootNode,
    IReadOnlyDictionary<string, NodeId> NodesByName,
    LayoutPassStats InitialStats,
    LayoutPassStats CleanRepassStats,
    IReadOnlyList<string> Mismatches);

/// <summary>
/// Deterministic fixed-advance text measurer (10px per UTF-16 char, line height = 1.5 * fontSize)
/// so table-driven text layout fixtures have exact, platform-independent expectations.
/// </summary>
internal sealed class DeterministicGridTextMeasurer : ITextMeasurer
{
    public static DeterministicGridTextMeasurer Instance { get; } = new();

    public bool IsNativeBacked => false;

    public TextMetrics Measure(in TextMeasureRequest request)
    {
        var fontSize = request.FontSize > 0f ? request.FontSize : 14f;
        var lineHeight = request.LineHeight > 0f ? fontSize * request.LineHeight : fontSize * 1.5f;
        var baseline = fontSize * 0.8f;

        if (string.IsNullOrEmpty(request.Text))
        {
            return new TextMetrics(0f, lineHeight, baseline, 1, 0f, 0f);
        }

        const float charWidth = 10f;
        var singleLineWidth = request.Text.Length * charWidth;

        if (float.IsFinite(request.MaxWidth) && request.MaxWidth > 0f && singleLineWidth > request.MaxWidth)
        {
            var charsPerLine = Math.Max(1, (int)MathF.Floor(request.MaxWidth / charWidth));
            var lines = (request.Text.Length + charsPerLine - 1) / charsPerLine;
            var wrappedWidth = MathF.Min(singleLineWidth, charsPerLine * charWidth);
            return new TextMetrics(wrappedWidth, lines * lineHeight, baseline, lines, charWidth, singleLineWidth);
        }

        return new TextMetrics(singleLineWidth, lineHeight, baseline, 1, charWidth, singleLineWidth);
    }
}

/// <summary>
/// Reusable table-driven layout fixture runner shared across Flexbox, caching, and positioning test suites.
/// </summary>
internal static class LayoutFixtureRunner
{
    public static LayoutFixtureResult Run(LayoutFixtureCase fixture, FlexLayoutEngine? engine = null)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        var arena = new NodeArena();
        var nodesByName = new Dictionary<string, NodeId>(StringComparer.Ordinal);
        var entries = new List<(string Path, NodeId Node, LayoutFixtureNode Spec)>();

        var root = BuildSubtree(arena, NodeId.None, fixture.Root, string.Empty, nodesByName, entries);
        var layoutEngine = engine ?? new FlexLayoutEngine(fixture.TextMeasurer ?? DeterministicGridTextMeasurer.Instance);

        var initialStats = layoutEngine.ComputeLayout(arena, root, fixture.ViewportWidth, fixture.ViewportHeight);
        var mismatches = ValidateExpectations(fixture.Name, arena, entries);

        // Verify clean second pass is a stable no-op (zero relayouts, identical geometry).
        var cleanStats = layoutEngine.ComputeLayout(arena, root, fixture.ViewportWidth, fixture.ViewportHeight);
        if (cleanStats.NodesLaidOut != 0)
        {
            mismatches.Add($"[{fixture.Name}] Expected clean second layout pass to lay out 0 nodes, but got {cleanStats.NodesLaidOut}.");
        }
        else if (mismatches.Count == 0)
        {
            var postCleanMismatches = ValidateExpectations($"{fixture.Name} (after clean repass)", arena, entries);
            mismatches.AddRange(postCleanMismatches);
        }

        return new LayoutFixtureResult(arena, root, nodesByName, initialStats, cleanStats, mismatches);
    }

    public static LayoutFixtureResult RunAndAssert(LayoutFixtureCase fixture, FlexLayoutEngine? engine = null)
    {
        var result = Run(fixture, engine);
        if (result.Mismatches.Count > 0)
        {
            var sb = new StringBuilder();
            sb.AppendLine(CultureInfo.InvariantCulture, $"Layout fixture '{fixture.Name}' failed with {result.Mismatches.Count} mismatch(es) [{fixture.Origin}: {fixture.Attribution}]:");
            for (var i = 0; i < result.Mismatches.Count; i++)
            {
                sb.AppendLine(result.Mismatches[i]);
            }
            Assert.Fail(sb.ToString());
        }
        return result;
    }

    private static NodeId BuildSubtree(
        NodeArena arena,
        NodeId parent,
        LayoutFixtureNode spec,
        string parentPath,
        Dictionary<string, NodeId> nodesByName,
        List<(string Path, NodeId Node, LayoutFixtureNode Spec)> entries)
    {
        var path = string.IsNullOrEmpty(parentPath) ? spec.Name : $"{parentPath}/{spec.Name}";
        var node = arena.CreateNode(spec.Tag, spec.Name);
        arena.GetLayoutSpec(node) = spec.ToNodeLayoutSpec();

        if (spec.Boundaries != NodeBoundaryFlags.None)
        {
            arena.SetBoundaries(node, spec.Boundaries);
        }

        arena.GetVisualStyle(node).FontSize = spec.FontSize;

        if (spec.Text is not null)
        {
            arena.SetText(node, spec.Text);
        }

        spec.ConfigureExtra?.Invoke(arena, node);

        if (!parent.IsNone)
        {
            arena.AppendChild(parent, node);
        }

        if (!nodesByName.TryAdd(spec.Name, node))
        {
            throw new InvalidOperationException($"Duplicate fixture node name '{spec.Name}' at '{path}'.");
        }

        entries.Add((path, node, spec));

        for (var i = 0; i < spec.Children.Count; i++)
        {
            BuildSubtree(arena, node, spec.Children[i], path, nodesByName, entries);
        }

        return node;
    }

    private static List<string> ValidateExpectations(
        string fixtureName,
        NodeArena arena,
        List<(string Path, NodeId Node, LayoutFixtureNode Spec)> entries)
    {
        var mismatches = new List<string>();
        for (var i = 0; i < entries.Count; i++)
        {
            var (path, node, spec) = entries[i];
            ref var box = ref arena.GetBoxModel(node);

            if (spec.ExpectedBorderBox is { } expectedBorder)
            {
                CheckRect(fixtureName, path, "BorderBox", expectedBorder, box.BorderBox, mismatches);
            }

            if (spec.ExpectedContentBox is { } expectedContent)
            {
                CheckRect(fixtureName, path, "ContentBox", expectedContent, box.ContentBox, mismatches);
            }
        }
        return mismatches;
    }

    private static void CheckRect(
        string fixtureName,
        string path,
        string boxKind,
        ExpectedLayoutRect expected,
        LayoutRect actual,
        List<string> mismatches)
    {
        var tol = expected.Tolerance;
        if (MathF.Abs(actual.X - expected.X) > tol
            || MathF.Abs(actual.Y - expected.Y) > tol
            || MathF.Abs(actual.Width - expected.Width) > tol
            || MathF.Abs(actual.Height - expected.Height) > tol)
        {
            mismatches.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"  - [{fixtureName}] {path} {boxKind}: expected (X={expected.X:0.##}, Y={expected.Y:0.##}, W={expected.Width:0.##}, H={expected.Height:0.##}) ±{tol:0.###}, actual (X={actual.X:0.##}, Y={actual.Y:0.##}, W={actual.Width:0.##}, H={actual.Height:0.##})"));
        }
    }
}

/// <summary>
/// M3-01 table-driven Flexbox layout expectation test suite.
/// All 30 baseline fixtures in this file are original WowUI fixtures authored directly against the
/// W3C CSS Flexible Box Layout Module Level 1 specification (border-box sizing).
/// </summary>
public sealed class LayoutFixtureTests
{
    private const byte JustifyStart = 0;
    private const byte JustifyCenter = 1;
    private const byte JustifyEnd = 2;

    private const byte AlignStretch = 0;
    private const byte AlignStart = 1;
    private const byte AlignCenter = 2;
    private const byte AlignEnd = 3;

    private static ExpectedLayoutRect Rect(float x, float y, float w, float h) => new(x, y, w, h);

    private static LayoutFixtureNode Fixed(
        string name,
        float? w = null,
        float? h = null,
        EdgeInsets? margin = null,
        EdgeInsets? border = null,
        EdgeInsets? padding = null,
        ExpectedLayoutRect? expected = null,
        ExpectedLayoutRect? expectedContent = null) => new()
    {
        Name = name,
        Width = w,
        Height = h,
        Margin = margin ?? EdgeInsets.Zero,
        Border = border ?? EdgeInsets.Zero,
        Padding = padding ?? EdgeInsets.Zero,
        ExpectedBorderBox = expected,
        ExpectedContentBox = expectedContent
    };

    public static TheoryData<LayoutFixtureCase> BaselineFixtures()
    {
        var data = new TheoryData<LayoutFixtureCase>();

        // 1. Column basic stacking of fixed children
        data.Add(new LayoutFixtureCase(
            "01_Column_StackFixedChildren",
            400f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                ExpectedBorderBox = Rect(0, 0, 400, 300),
                Children =
                [
                    Fixed("A", w: 100, h: 40, expected: Rect(0, 0, 100, 40)),
                    Fixed("B", w: 150, h: 60, expected: Rect(0, 40, 150, 60)),
                    Fixed("C", w: 200, h: 50, expected: Rect(0, 100, 200, 50))
                ]
            }));

        // 2. Row basic stacking of fixed children
        data.Add(new LayoutFixtureCase(
            "02_Row_StackFixedChildren",
            400f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                ExpectedBorderBox = Rect(0, 0, 400, 300),
                Children =
                [
                    Fixed("A", w: 80, h: 50, expected: Rect(0, 0, 80, 50)),
                    Fixed("B", w: 120, h: 70, expected: Rect(80, 0, 120, 70)),
                    Fixed("C", w: 60, h: 40, expected: Rect(200, 0, 60, 40))
                ]
            }));

        // 3. Column default cross-axis stretch
        data.Add(new LayoutFixtureCase(
            "03_Column_CrossAxisStretchDefault",
            400f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                AlignItems = AlignStretch,
                Children =
                [
                    Fixed("A", h: 50, expected: Rect(0, 0, 400, 50)),
                    Fixed("B", h: 80, expected: Rect(0, 50, 400, 80))
                ]
            }));

        // 4. Row default cross-axis stretch
        data.Add(new LayoutFixtureCase(
            "04_Row_CrossAxisStretchDefault",
            400f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                AlignItems = AlignStretch,
                Children =
                [
                    Fixed("A", w: 100, expected: Rect(0, 0, 100, 200)),
                    Fixed("B", w: 150, expected: Rect(100, 0, 150, 200))
                ]
            }));

        // 5. Column gap between children
        data.Add(new LayoutFixtureCase(
            "05_Column_GapBetweenChildren",
            300f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Gap = 12f,
                Children =
                [
                    Fixed("A", h: 40, expected: Rect(0, 0, 300, 40)),
                    Fixed("B", h: 50, expected: Rect(0, 52, 300, 50)),
                    Fixed("C", h: 60, expected: Rect(0, 114, 300, 60))
                ]
            }));

        // 6. Row gap between children
        data.Add(new LayoutFixtureCase(
            "06_Row_GapBetweenChildren",
            400f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Gap = 15f,
                Children =
                [
                    Fixed("A", w: 60, h: 40, expected: Rect(0, 0, 60, 40)),
                    Fixed("B", w: 80, h: 40, expected: Rect(75, 0, 80, 40)),
                    Fixed("C", w: 50, h: 40, expected: Rect(170, 0, 50, 40))
                ]
            }));

        // 7. Single child with gap configured produces zero trailing gap
        data.Add(new LayoutFixtureCase(
            "07_Row_SingleChildWithGap_NoTrailingGap",
            300f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Gap = 24f,
                JustifyContent = JustifyEnd,
                Children =
                [
                    Fixed("Only", w: 100, h: 50, expected: Rect(200, 0, 100, 50))
                ]
            }));

        // 8. Asymmetric container padding insets children
        data.Add(new LayoutFixtureCase(
            "08_Container_AsymmetricPadding",
            400f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Padding = new EdgeInsets(Top: 10, Right: 20, Bottom: 30, Left: 40),
                ExpectedBorderBox = Rect(0, 0, 400, 300),
                ExpectedContentBox = Rect(40, 10, 340, 260),
                Children =
                [
                    Fixed("Inner", h: 50, expected: Rect(40, 10, 340, 50))
                ]
            }));

        // 9. Container border + padding combined with fixed + flexible row children
        data.Add(new LayoutFixtureCase(
            "09_Container_BorderAndPaddingWithFlexRow",
            400f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Border = EdgeInsets.All(2f),
                Padding = EdgeInsets.Symmetric(vertical: 8f, horizontal: 12f),
                ExpectedBorderBox = Rect(0, 0, 400, 300),
                ExpectedContentBox = Rect(14, 10, 372, 280),
                Children =
                [
                    Fixed("Fixed", w: 100, expected: Rect(14, 10, 100, 280)),
                    new LayoutFixtureNode
                    {
                        Name = "Fluid",
                        FlexGrow = 1f,
                        ExpectedBorderBox = Rect(114, 10, 272, 280)
                    }
                ]
            }));

        // 10. Asymmetric child margins in column (no margin collapse in Flexbox)
        data.Add(new LayoutFixtureCase(
            "10_Column_ChildAsymmetricMarginsNoCollapse",
            300f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Gap = 10f,
                Children =
                [
                    Fixed("A", h: 40, margin: new EdgeInsets(5, 15, 10, 20), expected: Rect(20, 5, 265, 40)),
                    Fixed("B", h: 50, margin: new EdgeInsets(8, 10, 12, 10), expected: Rect(10, 73, 280, 50))
                ]
            }));

        // 11. Child margins in row combined with gap
        data.Add(new LayoutFixtureCase(
            "11_Row_ChildMarginsWithGap",
            400f, 120f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Gap = 10f,
                Children =
                [
                    Fixed("A", w: 80, h: 60, margin: new EdgeInsets(10, 12, 10, 8), expected: Rect(8, 10, 80, 60)),
                    Fixed("B", w: 100, h: 50, margin: new EdgeInsets(5, 6, 5, 4), expected: Rect(114, 5, 100, 50))
                ]
            }));

        // 12. Border-box sizing: child border & padding reduce its content box without expanding border box
        data.Add(new LayoutFixtureCase(
            "12_BorderBox_PaddingAndBorderReduceContentBox",
            300f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Children =
                [
                    new LayoutFixtureNode
                    {
                        Name = "Panel",
                        Width = 200,
                        Height = 100,
                        Border = EdgeInsets.All(4f),
                        Padding = new EdgeInsets(Top: 6, Right: 10, Bottom: 14, Left: 12),
                        ExpectedBorderBox = Rect(0, 0, 200, 100),
                        ExpectedContentBox = Rect(16, 10, 170, 72),
                        Children =
                        [
                            Fixed("Child", h: 30, expected: Rect(16, 10, 170, 30))
                        ]
                    }
                ]
            }));

        // 13. Row flex-grow equal 3-way split
        data.Add(new LayoutFixtureCase(
            "13_Row_FlexGrow_EqualSplit",
            300f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Children =
                [
                    new LayoutFixtureNode { Name = "A", FlexGrow = 1f, ExpectedBorderBox = Rect(0, 0, 100, 100) },
                    new LayoutFixtureNode { Name = "B", FlexGrow = 1f, ExpectedBorderBox = Rect(100, 0, 100, 100) },
                    new LayoutFixtureNode { Name = "C", FlexGrow = 1f, ExpectedBorderBox = Rect(200, 0, 100, 100) }
                ]
            }));

        // 14. Row flex-grow weighted ratios (1 : 2 : 1)
        data.Add(new LayoutFixtureCase(
            "14_Row_FlexGrow_WeightedRatios",
            400f, 80f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Children =
                [
                    new LayoutFixtureNode { Name = "A", FlexGrow = 1f, ExpectedBorderBox = Rect(0, 0, 100, 80) },
                    new LayoutFixtureNode { Name = "B", FlexGrow = 2f, ExpectedBorderBox = Rect(100, 0, 200, 80) },
                    new LayoutFixtureNode { Name = "C", FlexGrow = 1f, ExpectedBorderBox = Rect(300, 0, 100, 80) }
                ]
            }));

        // 15. Column flex-grow mixed with fixed header/footer and gap
        data.Add(new LayoutFixtureCase(
            "15_Column_FlexGrow_HeaderMainFooterWithGap",
            320f, 400f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Gap = 10f,
                Children =
                [
                    Fixed("Header", h: 60, expected: Rect(0, 0, 320, 60)),
                    new LayoutFixtureNode { Name = "Main", FlexGrow = 1f, ExpectedBorderBox = Rect(0, 70, 320, 280) },
                    Fixed("Footer", h: 40, expected: Rect(0, 360, 320, 40))
                ]
            }));

        // 16. Row fixed sidebar + fluid main with padding and gap
        data.Add(new LayoutFixtureCase(
            "16_Row_FlexGrow_FixedSidebarAndFluidMain",
            600f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Padding = EdgeInsets.All(20f),
                Gap = 16f,
                Children =
                [
                    Fixed("Sidebar", w: 160, expected: Rect(20, 20, 160, 260)),
                    new LayoutFixtureNode { Name = "Main", FlexGrow = 1f, ExpectedBorderBox = Rect(196, 20, 384, 260) }
                ]
            }));

        // 17. Row justify-content: flex-start
        data.Add(new LayoutFixtureCase(
            "17_Row_JustifyContent_Start",
            400f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                JustifyContent = JustifyStart,
                Gap = 10f,
                Children =
                [
                    Fixed("A", w: 80, h: 40, expected: Rect(0, 0, 80, 40)),
                    Fixed("B", w: 60, h: 40, expected: Rect(90, 0, 60, 40))
                ]
            }));

        // 18. Row justify-content: center
        data.Add(new LayoutFixtureCase(
            "18_Row_JustifyContent_Center",
            400f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                JustifyContent = JustifyCenter,
                Gap = 20f,
                Children =
                [
                    Fixed("A", w: 80, h: 40, expected: Rect(100, 0, 80, 40)),
                    Fixed("B", w: 100, h: 40, expected: Rect(200, 0, 100, 40))
                ]
            }));

        // 19. Row justify-content: flex-end
        data.Add(new LayoutFixtureCase(
            "19_Row_JustifyContent_End",
            400f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                JustifyContent = JustifyEnd,
                Gap = 10f,
                Children =
                [
                    Fixed("A", w: 70, h: 40, expected: Rect(230, 0, 70, 40)),
                    Fixed("B", w: 90, h: 40, expected: Rect(310, 0, 90, 40))
                ]
            }));

        // 20. Column justify-content: center
        data.Add(new LayoutFixtureCase(
            "20_Column_JustifyContent_Center",
            200f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                JustifyContent = JustifyCenter,
                Gap = 20f,
                Children =
                [
                    Fixed("A", w: 100, h: 50, expected: Rect(0, 80, 100, 50)),
                    Fixed("B", w: 100, h: 70, expected: Rect(0, 150, 100, 70))
                ]
            }));

        // 21. Column justify-content: flex-end with padding
        data.Add(new LayoutFixtureCase(
            "21_Column_JustifyContent_EndWithPadding",
            200f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                JustifyContent = JustifyEnd,
                Padding = EdgeInsets.All(10f),
                Children =
                [
                    Fixed("A", w: 100, h: 60, expected: Rect(10, 190, 100, 60)),
                    Fixed("B", w: 100, h: 40, expected: Rect(10, 250, 100, 40))
                ]
            }));

        // 22. Row align-items: flex-start
        data.Add(new LayoutFixtureCase(
            "22_Row_AlignItems_Start",
            300f, 120f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                AlignItems = AlignStart,
                Children =
                [
                    Fixed("A", w: 80, h: 30, expected: Rect(0, 0, 80, 30)),
                    Fixed("B", w: 90, h: 50, expected: Rect(80, 0, 90, 50))
                ]
            }));

        // 23. Row align-items: center
        data.Add(new LayoutFixtureCase(
            "23_Row_AlignItems_Center",
            300f, 120f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                AlignItems = AlignCenter,
                Gap = 10f,
                Children =
                [
                    Fixed("A", w: 80, h: 40, expected: Rect(0, 40, 80, 40)),
                    Fixed("B", w: 60, h: 80, expected: Rect(90, 20, 60, 80))
                ]
            }));

        // 24. Row align-items: flex-end
        data.Add(new LayoutFixtureCase(
            "24_Row_AlignItems_End",
            300f, 120f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                AlignItems = AlignEnd,
                Children =
                [
                    Fixed("A", w: 80, h: 30, expected: Rect(0, 90, 80, 30)),
                    Fixed("B", w: 90, h: 70, expected: Rect(80, 50, 90, 70))
                ]
            }));

        // 25. Column align-items: center
        data.Add(new LayoutFixtureCase(
            "25_Column_AlignItems_Center",
            300f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                AlignItems = AlignCenter,
                Gap = 10f,
                Children =
                [
                    Fixed("A", w: 100, h: 40, expected: Rect(100, 0, 100, 40)),
                    Fixed("B", w: 180, h: 50, expected: Rect(60, 50, 180, 50))
                ]
            }));

        // 26. Column align-items: flex-end with padding
        data.Add(new LayoutFixtureCase(
            "26_Column_AlignItems_EndWithPadding",
            300f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                AlignItems = AlignEnd,
                Padding = EdgeInsets.All(10f),
                Children =
                [
                    Fixed("A", w: 100, h: 40, expected: Rect(190, 10, 100, 40)),
                    Fixed("B", w: 60, h: 50, expected: Rect(230, 50, 60, 50))
                ]
            }));

        // 27. Nested app shell: header + (sidebar | fluid main) + footer
        data.Add(new LayoutFixtureCase(
            "27_Nested_AppShell_HeaderBodySidebarFooter",
            800f, 600f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Padding = EdgeInsets.All(16f),
                Gap = 12f,
                ExpectedContentBox = Rect(16, 16, 768, 568),
                Children =
                [
                    new LayoutFixtureNode
                    {
                        Name = "Header",
                        IsFlexRow = true,
                        Height = 56f,
                        AlignItems = AlignCenter,
                        Padding = EdgeInsets.Symmetric(vertical: 0f, horizontal: 16f),
                        Gap = 8f,
                        ExpectedBorderBox = Rect(16, 16, 768, 56),
                        ExpectedContentBox = Rect(32, 16, 736, 56),
                        Children =
                        [
                            Fixed("Logo", w: 120, h: 28, expected: Rect(32, 30, 120, 28)),
                            new LayoutFixtureNode { Name = "Spacer", FlexGrow = 1f, Height = 28f, ExpectedBorderBox = Rect(160, 30, 520, 28) },
                            Fixed("ActionBtn", w: 80, h: 32, expected: Rect(688, 28, 80, 32))
                        ]
                    },
                    new LayoutFixtureNode
                    {
                        Name = "Body",
                        IsFlexRow = true,
                        FlexGrow = 1f,
                        Gap = 16f,
                        ExpectedBorderBox = Rect(16, 84, 768, 448),
                        Children =
                        [
                            new LayoutFixtureNode
                            {
                                Name = "Sidebar",
                                Width = 200f,
                                Padding = EdgeInsets.All(12f),
                                Gap = 8f,
                                ExpectedBorderBox = Rect(16, 84, 200, 448),
                                Children =
                                [
                                    Fixed("Nav1", h: 36, expected: Rect(28, 96, 176, 36)),
                                    Fixed("Nav2", h: 36, expected: Rect(28, 140, 176, 36))
                                ]
                            },
                            new LayoutFixtureNode
                            {
                                Name = "Main",
                                FlexGrow = 1f,
                                Padding = EdgeInsets.All(16f),
                                Gap = 12f,
                                ExpectedBorderBox = Rect(232, 84, 552, 448),
                                Children =
                                [
                                    Fixed("HeroCard", h: 120, expected: Rect(248, 100, 520, 120)),
                                    new LayoutFixtureNode { Name = "DetailPane", FlexGrow = 1f, ExpectedBorderBox = Rect(248, 232, 520, 284) }
                                ]
                            }
                        ]
                    },
                    Fixed("Footer", h: 40, expected: Rect(16, 544, 768, 40))
                ]
            }));

        // 28. Three-level nested row -> column -> row + centered modal panel
        data.Add(new LayoutFixtureCase(
            "28_Nested_ThreeLevelRowColumnRow_AndCenteredModal",
            500f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Padding = EdgeInsets.All(10f),
                Gap = 10f,
                Children =
                [
                    new LayoutFixtureNode
                    {
                        Name = "LeftPane",
                        Width = 180f,
                        Border = EdgeInsets.All(2f),
                        Padding = EdgeInsets.All(8f),
                        Gap = 6f,
                        ExpectedBorderBox = Rect(10, 10, 180, 280),
                        ExpectedContentBox = Rect(20, 20, 160, 260),
                        Children =
                        [
                            Fixed("TopBox", h: 80, expected: Rect(20, 20, 160, 80)),
                            new LayoutFixtureNode
                            {
                                Name = "BottomSplit",
                                IsFlexRow = true,
                                FlexGrow = 1f,
                                Gap = 8f,
                                ExpectedBorderBox = Rect(20, 106, 160, 174),
                                Children =
                                [
                                    new LayoutFixtureNode { Name = "SubA", FlexGrow = 1f, ExpectedBorderBox = Rect(20, 106, 76, 174) },
                                    new LayoutFixtureNode { Name = "SubB", FlexGrow = 1f, ExpectedBorderBox = Rect(104, 106, 76, 174) }
                                ]
                            }
                        ]
                    },
                    new LayoutFixtureNode
                    {
                        Name = "RightStage",
                        FlexGrow = 1f,
                        JustifyContent = JustifyCenter,
                        AlignItems = AlignCenter,
                        ExpectedBorderBox = Rect(200, 10, 290, 280),
                        Children =
                        [
                            Fixed("CenteredModal", w: 150, h: 100, expected: Rect(270, 100, 150, 100))
                        ]
                    }
                ]
            }));

        // 29. Auto-sized nested row inside a column derives intrinsic height from tallest child + padding
        data.Add(new LayoutFixtureCase(
            "29_Nested_AutoSizedRowIntrinsicHeightInsideColumn",
            400f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Padding = EdgeInsets.All(10f),
                Gap = 10f,
                Children =
                [
                    new LayoutFixtureNode
                    {
                        Name = "AutoRow",
                        IsFlexRow = true,
                        Padding = EdgeInsets.All(8f),
                        Gap = 6f,
                        ExpectedBorderBox = Rect(10, 10, 380, 66),
                        Children =
                        [
                            Fixed("Short", w: 50, h: 30, expected: Rect(18, 18, 50, 30)),
                            Fixed("Tall", w: 60, h: 50, expected: Rect(74, 18, 60, 50))
                        ]
                    },
                    Fixed("BelowRow", h: 40, expected: Rect(10, 86, 380, 40))
                ]
            }));

        // 30. Text sizing: row intrinsic widths, column width-constrained wrapping, and text-bearing buttons
        data.Add(new LayoutFixtureCase(
            "30_TextSizing_RowIntrinsic_ColumnWrap_AndAutoButtons",
            500f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Padding = EdgeInsets.All(10f),
                Gap = 10f,
                Children =
                [
                    new LayoutFixtureNode
                    {
                        Name = "TextRow",
                        IsFlexRow = true,
                        Height = 40f,
                        Gap = 12f,
                        ExpectedBorderBox = Rect(10, 10, 480, 40),
                        Children =
                        [
                            new LayoutFixtureNode { Name = "T1", Tag = ElementTag.Text, Text = "Hello", FontSize = 16f, ExpectedBorderBox = Rect(10, 10, 50, 40) },
                            new LayoutFixtureNode { Name = "T2", Tag = ElementTag.Text, Text = "WowUI Layout", FontSize = 16f, ExpectedBorderBox = Rect(72, 10, 120, 40) },
                            new LayoutFixtureNode { Name = "T3", Tag = ElementTag.Text, Text = "OK", FontSize = 16f, ExpectedBorderBox = Rect(204, 10, 20, 40) }
                        ]
                    },
                    new LayoutFixtureNode
                    {
                        Name = "WrapCard",
                        Width = 140f,
                        Padding = EdgeInsets.All(10f),
                        Gap = 8f,
                        ExpectedBorderBox = Rect(10, 60, 140, 120),
                        Children =
                        [
                            new LayoutFixtureNode
                            {
                                Name = "WrappedParagraph",
                                Tag = ElementTag.Text,
                                Text = "012345678901234567890123456789", // 30 chars = 300px -> 3 lines @ 120px = 72px
                                FontSize = 16f,
                                ExpectedBorderBox = Rect(20, 70, 120, 72)
                            },
                            Fixed("CardFooter", h: 20, expected: Rect(20, 150, 120, 20))
                        ]
                    },
                    new LayoutFixtureNode
                    {
                        Name = "ButtonBar",
                        IsFlexRow = true,
                        Height = 36f,
                        Gap = 10f,
                        ExpectedBorderBox = Rect(10, 190, 480, 36),
                        Children =
                        [
                            new LayoutFixtureNode
                            {
                                Name = "SaveBtn",
                                Tag = ElementTag.Button,
                                Text = "Save", // 40px + 32 pad + 4 border = 76px
                                Height = 36f,
                                Padding = EdgeInsets.Symmetric(vertical: 8f, horizontal: 16f),
                                Border = EdgeInsets.All(2f),
                                ExpectedBorderBox = Rect(10, 190, 76, 36),
                                ExpectedContentBox = Rect(28, 200, 40, 16)
                            },
                            new LayoutFixtureNode
                            {
                                Name = "CancelBtn",
                                Tag = ElementTag.Button,
                                Text = "Cancel", // 60px + 24 pad + 2 border = 86px
                                Height = 36f,
                                Padding = EdgeInsets.Symmetric(vertical: 8f, horizontal: 12f),
                                Border = EdgeInsets.All(1f),
                                ExpectedBorderBox = Rect(96, 190, 86, 36),
                                ExpectedContentBox = Rect(109, 199, 60, 18)
                            }
                        ]
                    }
                ]
            }));

        return data;
    }

    [Theory]
    [MemberData(nameof(BaselineFixtures))]
    public void BaselineFlexboxFixtures_MatchExpectedGeometry(LayoutFixtureCase fixture)
    {
        Assert.False(string.IsNullOrWhiteSpace(fixture.Attribution));
        LayoutFixtureRunner.RunAndAssert(fixture);
    }

    [Fact]
    public void FixtureRunner_ReportsDetailedDiagnosticsOnGeometryMismatch()
    {
        var failingFixture = new LayoutFixtureCase(
            "NegativeProbe_IntentionalMismatch",
            200f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Children =
                [
                    Fixed("Target", w: 80, h: 40, expected: Rect(5, 5, 99, 40))
                ]
            });

        var result = LayoutFixtureRunner.Run(failingFixture);

        Assert.Single(result.Mismatches);
        Assert.Contains("NegativeProbe_IntentionalMismatch", result.Mismatches[0], StringComparison.Ordinal);
        Assert.Contains("Root/Target", result.Mismatches[0], StringComparison.Ordinal);
        Assert.Contains("BorderBox", result.Mismatches[0], StringComparison.Ordinal);
    }
}

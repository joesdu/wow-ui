using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// M3-07 CSS Grid Level 1 subset test suite covering <c>grid-template-rows/columns</c> (<c>px</c>, <c>%</c>,
/// <c>fr</c>, <c>auto</c>, <c>minmax()</c>, <c>repeat()</c>), <c>row-gap</c>/<c>column-gap</c>,
/// explicit placement, negative lines, spans, sparse occupancy auto-placement, implicit tracks,
/// alignment, Flex/Grid nesting, <c>overflow: scroll</c>, <c>position</c>, <c>RelayoutBoundary</c>, and zero-alloc parity.
/// All fixtures are original WowUI fixtures authored against W3C CSS Grid Layout Module Level 1.
/// </summary>
public sealed class LayoutGridTests
{
    private const string GridAttribution = "WowUI original fixture (W3C CSS Grid Layout Module Level 1)";

    private static ExpectedLayoutRect Rect(float x, float y, float w, float h) => new(x, y, w, h);

    private static LayoutFixtureNode Box(
        string name,
        float? w = null,
        float? h = null,
        EdgeInsets? margin = null,
        EdgeInsets? border = null,
        EdgeInsets? padding = null,
        Action<NodeArena, NodeId>? extra = null,
        ExpectedLayoutRect? expected = null,
        IReadOnlyList<LayoutFixtureNode>? children = null) => new()
    {
        Name = name,
        Width = w,
        Height = h,
        Margin = margin ?? EdgeInsets.Zero,
        Border = border ?? EdgeInsets.Zero,
        Padding = padding ?? EdgeInsets.Zero,
        ConfigureExtra = extra,
        ExpectedBorderBox = expected,
        Children = children ?? Array.Empty<LayoutFixtureNode>()
    };

    [Fact]
    public void GridTrackListParser_ParsesPxFrPercentAutoMinMaxRepeat_AndRejectsInvalidSyntax()
    {
        Assert.True(GridTemplateTracks.TryParseTrackList("120px 1fr repeat(2, 2fr) auto", out var tracks));
        Assert.Equal(5, tracks.Count);
        Assert.Equal(GridTrackSize.Px(120f), tracks[0]);
        Assert.Equal(GridTrackSize.Fr(1f), tracks[1]);
        Assert.Equal(GridTrackSize.Fr(2f), tracks[2]);
        Assert.Equal(GridTrackSize.Fr(2f), tracks[3]);
        Assert.Equal(GridTrackSize.Auto, tracks[4]);

        // Multi-track pattern repeat + minmax + percent + unitless 0
        Assert.True(GridTemplateTracks.TryParseTrackList("repeat(2, 80px minmax(40px, 1.5fr)) 25% 0", out var complex));
        Assert.Equal(6, complex.Count);
        Assert.Equal(GridTrackSize.Px(80f), complex[0]);
        Assert.Equal(GridTrackSize.MinMax(GridTrackBreadth.Px(40f), GridTrackBreadth.Fr(1.5f)), complex[1]);
        Assert.Equal(GridTrackSize.Px(80f), complex[2]);
        Assert.Equal(GridTrackSize.MinMax(GridTrackBreadth.Px(40f), GridTrackBreadth.Fr(1.5f)), complex[3]);
        Assert.Equal(GridTrackSize.Percent(25f), complex[4]);
        Assert.Equal(GridTrackSize.Px(0f), complex[5]);

        // Keyword none -> Empty
        Assert.True(GridTemplateTracks.TryParseTrackList("NONE", out var noneTracks));
        Assert.True(noneTracks.IsEmpty);

        // Invalid syntax must return false cleanly (zero exceptions)
        Assert.False(GridTemplateTracks.TryParseTrackList("", out _));
        Assert.False(GridTemplateTracks.TryParseTrackList("   ", out _));
        Assert.False(GridTemplateTracks.TryParseTrackList("repeat(0, 1fr)", out _));
        Assert.False(GridTemplateTracks.TryParseTrackList("repeat(-2, 1fr)", out _));
        Assert.False(GridTemplateTracks.TryParseTrackList("repeat(2, repeat(2, 1fr))", out _));
        Assert.False(GridTemplateTracks.TryParseTrackList("minmax(1fr, 100px)", out _));
        Assert.False(GridTemplateTracks.TryParseTrackList("-20px 1fr", out _));
        Assert.False(GridTemplateTracks.TryParseTrackList("12em", out _));
        Assert.False(GridTemplateTracks.TryParseTrackList("repeat(2, 1fr", out _));

        // GridPlacement shorthand parsing
        Assert.True(GridPlacement.TryParseAxisShorthand("2 / 4", out var s1, out var e1));
        Assert.Equal(GridLinePlacement.Line(2), s1);
        Assert.Equal(GridLinePlacement.Line(4), e1);

        Assert.True(GridPlacement.TryParseAxisShorthand("1 / span 2", out var s2, out var e2));
        Assert.Equal(GridLinePlacement.Line(1), s2);
        Assert.Equal(GridLinePlacement.Span(2), e2);

        Assert.True(GridPlacement.TryParseAxisShorthand("1 / -1", out var s3, out var e3));
        Assert.Equal(GridLinePlacement.Line(1), s3);
        Assert.Equal(GridLinePlacement.Line(-1), e3);

        Assert.True(GridPlacement.TryParseAxisShorthand("span 3", out var s4, out var e4));
        Assert.Equal(GridLinePlacement.Span(3), s4);
        Assert.Equal(GridLinePlacement.Auto, e4);

        Assert.False(GridPlacement.TryParseAxisShorthand("0 / 2", out _, out _));
        Assert.False(GridPlacement.TryParseAxisShorthand("1 / span 0", out _, out _));
        Assert.False(GridPlacement.TryParseAxisShorthand("1 / 2 / 3", out _, out _));
    }

    public static TheoryData<LayoutFixtureCase> GridFixtures()
    {
        var data = new TheoryData<LayoutFixtureCase>();

        // 1. Fixed px tracks + border-box padding/border + child margins
        data.Add(new LayoutFixtureCase(
            "Grid_01_FixedPxTracksAndBorderBoxInsets",
            400f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Border = EdgeInsets.All(4f),
                Padding = new EdgeInsets(10f, 10f, 10f, 16f), // content origin = (20, 14)
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.SetGridTemplateColumns("100px 150px");
                    e.SetGridTemplateRows("50px 70px");
                },
                Children =
                [
                    Box("C00", expected: Rect(20, 14, 100, 50)),
                    Box("C01", margin: new EdgeInsets(5, 10, 5, 10), expected: Rect(130, 19, 130, 40)),
                    Box("C10", expected: Rect(20, 64, 100, 70)),
                    Box("C11", expected: Rect(120, 64, 150, 70))
                ]
            },
            Attribution: GridAttribution));

        // 2. fr proportional weights + distinct row-gap & column-gap
        data.Add(new LayoutFixtureCase(
            "Grid_02_FrWeightsAndDistinctGaps",
            420f, 220f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.SetGridTemplateColumns("1fr 2fr 1fr"); // 420 - 2*10 = 400 -> 100, 200, 100
                    e.SetGridTemplateRows("1fr 3fr");        // 220 - 20 = 200 -> 50, 150
                    e.SetGap(rowGap: 20f, columnGap: 10f);
                },
                Children =
                [
                    Box("R0C0", expected: Rect(0, 0, 100, 50)),
                    Box("R0C1", expected: Rect(110, 0, 200, 50)),
                    Box("R0C2", expected: Rect(320, 0, 100, 50)),
                    Box("R1C0", expected: Rect(0, 70, 100, 150)),
                    Box("R1C1", expected: Rect(110, 70, 200, 150)),
                    Box("R1C2", expected: Rect(320, 70, 100, 150))
                ]
            },
            Attribution: GridAttribution));

        // 3. Fractional < 1fr rule (sum(fr) = 0.75 < 1 -> effective sum = 1.0 -> 25% and 50%)
        data.Add(new LayoutFixtureCase(
            "Grid_03_FractionalLessThanOneFrRule",
            400f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.SetGridTemplateColumns("0.25fr 0.5fr");
                    e.SetGridTemplateRows("0.5fr");
                },
                Children =
                [
                    Box("Quarter", expected: Rect(0, 0, 100, 50)),
                    Box("Half", expected: Rect(100, 0, 200, 50))
                ]
            },
            Attribution: GridAttribution));

        // 4. fr min-content protection vs minmax(0px, 1fr)
        data.Add(new LayoutFixtureCase(
            "Grid_04_FrMinContentProtectionAndMinMaxZero",
            300f, 120f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Children =
                [
                    new LayoutFixtureNode
                    {
                        Name = "ProtectedGrid",
                        Width = 300f,
                        Height = 60f,
                        ConfigureExtra = (a, n) =>
                        {
                            ref var e = ref LayoutStyleTable.Edit(a, n);
                            e.SetGridTemplateColumns("1fr 1fr");
                            e.SetGridTemplateRows("60px");
                        },
                        Children =
                        [
                            // Explicit 200px child protects col 0 at 200px; col 1 gets remaining 100px
                            Box("Wide", w: 200, expected: Rect(0, 0, 200, 60)),
                            Box("Rest", expected: Rect(200, 0, 100, 60))
                        ]
                    },
                    new LayoutFixtureNode
                    {
                        Name = "MinMaxZeroGrid",
                        Width = 300f,
                        Height = 60f,
                        ConfigureExtra = (a, n) =>
                        {
                            ref var e = ref LayoutStyleTable.Edit(a, n);
                            e.SetGridTemplateColumns("minmax(0px, 1fr) 1fr");
                            e.SetGridTemplateRows("60px");
                        },
                        Children =
                        [
                            // minmax(0px, 1fr) disables min-content floor -> tracks split strictly 150 / 150
                            Box("WideNoFloor", w: 200, expected: Rect(0, 60, 200, 60)),
                            Box("StrictHalf", expected: Rect(150, 60, 150, 60))
                        ]
                    }
                ]
            },
            Attribution: GridAttribution));

        // 5. minmax() floor freeze, bounded expansion, and auto-cap
        data.Add(new LayoutFixtureCase(
            "Grid_05_MinMaxBoundsFreezeAndCap",
            240f, 160f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Children =
                [
                    // minmax(100px, 1fr) 2fr in 240px: 240/3=80 < 100 -> freeze col0=100, col1=140
                    new LayoutFixtureNode
                    {
                        Name = "FloorGrid",
                        Width = 240f,
                        Height = 50f,
                        ConfigureExtra = (a, n) =>
                        {
                            ref var e = ref LayoutStyleTable.Edit(a, n);
                            e.SetGridTemplateColumns("minmax(100px, 1fr) 2fr");
                            e.SetGridTemplateRows("50px");
                        },
                        Children =
                        [
                            Box("Floor0", expected: Rect(0, 0, 100, 50)),
                            Box("Floor1", expected: Rect(100, 0, 140, 50))
                        ]
                    },
                    // minmax(40px, 100px) 1fr in 240px -> col0 maximizes to 100px, col1 gets 140px
                    new LayoutFixtureNode
                    {
                        Name = "BoundedGrid",
                        Width = 240f,
                        Height = 50f,
                        ConfigureExtra = (a, n) =>
                        {
                            ref var e = ref LayoutStyleTable.Edit(a, n);
                            e.SetGridTemplateColumns("minmax(40px, 100px) 1fr");
                            e.SetGridTemplateRows("50px");
                        },
                        Children =
                        [
                            Box("Bound0", expected: Rect(0, 50, 100, 50)),
                            Box("Bound1", expected: Rect(100, 50, 140, 50))
                        ]
                    },
                    // minmax(auto, 80px) 1fr with 120px item -> col0 capped at 80px, col1 gets 160px
                    new LayoutFixtureNode
                    {
                        Name = "AutoCapGrid",
                        Width = 240f,
                        Height = 60f,
                        ConfigureExtra = (a, n) =>
                        {
                            ref var e = ref LayoutStyleTable.Edit(a, n);
                            e.SetGridTemplateColumns("minmax(auto, 80px) 1fr");
                            e.SetGridTemplateRows("60px");
                        },
                        Children =
                        [
                            Box("Cap0", w: 120, expected: Rect(0, 100, 120, 60)),
                            Box("Cap1", expected: Rect(80, 100, 160, 60))
                        ]
                    }
                ]
            },
            Attribution: GridAttribution));

        // 6. auto intrinsic sizing + wrapped text driving auto row height via ITextMeasurer
        data.Add(new LayoutFixtureCase(
            "Grid_06_AutoIntrinsicSizingAndWrappedTextRowHeight",
            260f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.SetGridTemplateColumns("auto 1fr");
                    e.SetGridTemplateRows("auto auto");
                    e.SetGap(rowGap: 10f, columnGap: 10f);
                },
                Children =
                [
                    // Col 0 auto = "Label" (5 chars * 10px = 50px) -> Col 1 (1fr) = 260 - 50 - 10 = 200px
                    new LayoutFixtureNode
                    {
                        Name = "Label0",
                        Tag = ElementTag.Text,
                        Text = "Label", // 50 x 21 (fontSize 14 * 1.5 = 21)
                        ExpectedBorderBox = Rect(0, 0, 50, 42) // stretched to Row 0 height (42)
                    },
                    new LayoutFixtureNode
                    {
                        Name = "WrappedText",
                        Tag = ElementTag.Text,
                        Text = new string('X', 35), // 350px in 200px col (20 chars/line) -> 2 lines * 21 = 42px!
                        ExpectedBorderBox = Rect(60, 0, 200, 42)
                    },
                    Box("Row1Left", h: 30, expected: Rect(0, 52, 50, 30)),
                    Box("Row1Right", h: 30, expected: Rect(60, 52, 200, 30))
                ]
            },
            Attribution: GridAttribution));

        // 7. Spanning items sizing auto tracks (both auto+auto and fixed+auto)
        data.Add(new LayoutFixtureCase(
            "Grid_07_SpanningItemsSizeAutoTracks",
            400f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Children =
                [
                    // auto + auto with gap=10, spanning item width=210 -> each auto col = 100
                    new LayoutFixtureNode
                    {
                        Name = "DualAutoGrid",
                        Width = 400f,
                        Height = 80f,
                        ConfigureExtra = (a, n) =>
                        {
                            ref var e = ref LayoutStyleTable.Edit(a, n);
                            e.SetGridTemplateColumns("auto auto");
                            e.SetGridTemplateRows("40px 40px");
                            e.HasColumnGap = true;
                            e.ColumnGap = 10f;
                        },
                        Children =
                        [
                            Box("SpanBoth", w: 210, extra: (a, n) => LayoutStyleTable.Edit(a, n).SetGridColumn("1 / span 2"), expected: Rect(0, 0, 210, 40)),
                            Box("Under0", expected: Rect(0, 40, 100, 40)),
                            Box("Under1", expected: Rect(110, 40, 100, 40))
                        ]
                    },
                    // 60px + auto with gap=10, spanning item width=210 -> fixed stays 60, auto takes 140
                    new LayoutFixtureNode
                    {
                        Name = "FixedPlusAutoGrid",
                        Width = 400f,
                        Height = 80f,
                        ConfigureExtra = (a, n) =>
                        {
                            ref var e = ref LayoutStyleTable.Edit(a, n);
                            e.SetGridTemplateColumns("60px auto");
                            e.SetGridTemplateRows("40px 40px");
                            e.HasColumnGap = true;
                            e.ColumnGap = 10f;
                        },
                        Children =
                        [
                            Box("SpanMixed", w: 210, extra: (a, n) => LayoutStyleTable.Edit(a, n).SetGridColumn("1 / span 2"), expected: Rect(0, 80, 210, 40)),
                            Box("Mixed0", expected: Rect(0, 120, 60, 40)),
                            Box("Mixed1", expected: Rect(70, 120, 140, 40))
                        ]
                    },
                    // Already-populated auto + auto (40px each) expanded evenly by wider 150px spanning item (gap=10 -> +30 each -> 70px each)
                    new LayoutFixtureNode
                    {
                        Name = "PopulatedAutoSpanGrid",
                        Width = 400f,
                        Height = 40f,
                        ConfigureExtra = (a, n) =>
                        {
                            ref var e = ref LayoutStyleTable.Edit(a, n);
                            e.SetGridTemplateColumns("auto auto");
                            e.SetGridTemplateRows("20px 20px");
                            e.HasColumnGap = true;
                            e.ColumnGap = 10f;
                        },
                        Children =
                        [
                            Box("Single0", w: 40, expected: Rect(0, 160, 40, 20)),
                            Box("Single1", w: 40, expected: Rect(80, 160, 40, 20)),
                            Box("WideSpan", w: 150, extra: (a, n) => LayoutStyleTable.Edit(a, n).SetGridColumn("1 / span 2"), expected: Rect(0, 180, 150, 20))
                        ]
                    }
                ]
            },
            Attribution: GridAttribution));

        // 8. repeat() expansion (single & multi-track) and percentage tracks
        data.Add(new LayoutFixtureCase(
            "Grid_08_RepeatExpansionAndPercentTracks",
            400f, 150f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.SetGridTemplateColumns("repeat(2, 50px 1fr)"); // 50, 150, 50, 150
                    e.SetGridTemplateRows("40% 60%");               // 60, 90
                },
                Children =
                [
                    Box("P00", expected: Rect(0, 0, 50, 60)),
                    Box("P01", expected: Rect(50, 0, 150, 60)),
                    Box("P02", expected: Rect(200, 0, 50, 60)),
                    Box("P03", expected: Rect(250, 0, 150, 60)),
                    Box("P10", expected: Rect(0, 60, 50, 90)),
                    Box("P11", expected: Rect(50, 60, 150, 90))
                ]
            },
            Attribution: GridAttribution));

        // 9. Explicit placement, spans, and negative lines (dashboard shell with internal gaps included)
        data.Add(new LayoutFixtureCase(
            "Grid_09_ExplicitPlacementSpansAndNegativeLines",
            420f, 290f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.SetGridTemplateColumns("100px repeat(2, 1fr)"); // 420 - 20 = 400 -> 100, 150, 150
                    e.SetGridTemplateRows("50px 80px 80px 50px");     // + 3*10 = 290
                    e.SetGap(10f);
                },
                Children =
                [
                    // Header spans full width via negative line 1 / -1 -> 100 + 10 + 150 + 10 + 150 = 420
                    Box("Header", extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.SetGridRow("1");
                        e.SetGridColumn("1 / -1");
                    }, expected: Rect(0, 0, 420, 50)),
                    // Sidebar spans rows 2..4 -> height = 80 + 10 + 80 = 170
                    Box("Sidebar", extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.SetGridRow("2 / 4");
                        e.SetGridColumn("1");
                    }, expected: Rect(0, 60, 100, 170)),
                    // Main spans cols 2..4 -> width = 150 + 10 + 150 = 310
                    Box("Main", extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.SetGridRow("2");
                        e.SetGridColumn("2 / span 2");
                    }, expected: Rect(110, 60, 310, 80)),
                    // Widget placed using negative line -2 / -1 (last column) on row 3
                    Box("RightWidget", extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.SetGridRow("3");
                        e.SetGridColumn("-2 / -1");
                    }, expected: Rect(270, 150, 150, 80)),
                    // Auto-placed item fills the remaining open slot at row 3, col 2!
                    Box("AutoCenter", expected: Rect(110, 150, 150, 80)),
                    // Footer placed via negative row -2 / -1 and full column span 1 / -1
                    Box("Footer", extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.SetGridRow("-2 / -1");
                        e.SetGridColumn("1 / -1");
                    }, expected: Rect(0, 240, 420, 50))
                ]
            },
            Attribution: GridAttribution));

        // 10. Auto-placement skipping occupied cells + span wrapping + implicit rows with grid-auto-rows
        data.Add(new LayoutFixtureCase(
            "Grid_10_AutoPlacementAroundExplicitOccupiedCellsAndImplicitRows",
            300f, 250f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.SetGridTemplateColumns("repeat(3, 100px)");
                    e.SetGridTemplateRows("50px 50px");
                    e.GridAutoRows = GridTrackSize.Px(40f);
                },
                Children =
                [
                    // Explicit pinned item at (row 1, col 2)
                    Box("Pinned", extra: (a, n) => LayoutStyleTable.Edit(a, n).GridPlacement = GridPlacement.Area(1, 2), expected: Rect(100, 0, 100, 50)),
                    // Auto A -> (0, 0)
                    Box("AutoA", expected: Rect(0, 0, 100, 50)),
                    // Auto B skips (0, 1) occupied by Pinned -> (0, 2)
                    Box("AutoB", expected: Rect(200, 0, 100, 50)),
                    // Auto C spans 2 cols -> wraps to row 1, cols 0..2
                    Box("AutoSpan1", extra: (a, n) => LayoutStyleTable.Edit(a, n).SetGridColumn("span 2"), expected: Rect(0, 50, 200, 50)),
                    // Auto D spans 2 cols -> doesn't fit at (1, 2) -> creates IMPLICIT ROW 2 (height = GridAutoRows = 40px)!
                    Box("AutoSpan2", extra: (a, n) => LayoutStyleTable.Edit(a, n).SetGridColumn("span 2"), expected: Rect(0, 100, 200, 40)),
                    // Auto E fits at (2, 2)
                    Box("AutoE", expected: Rect(200, 100, 100, 40))
                ]
            },
            Attribution: GridAttribution));

        // 11. grid-auto-flow: column creating implicit columns with grid-auto-columns
        data.Add(new LayoutFixtureCase(
            "Grid_11_ColumnAutoFlowAndImplicitColumns",
            400f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.SetGridTemplateRows("50px 50px");
                    e.SetGridTemplateColumns("80px");
                    e.GridAutoFlow = GridAutoFlow.Column;
                    e.GridAutoColumns = GridTrackSize.Px(60f);
                },
                Children =
                [
                    Box("I0", expected: Rect(0, 0, 80, 50)),
                    Box("I1", expected: Rect(0, 50, 80, 50)),
                    Box("I2", expected: Rect(80, 0, 60, 50)),
                    Box("I3", expected: Rect(80, 50, 60, 50)),
                    Box("I4", expected: Rect(140, 0, 60, 50))
                ]
            },
            Attribution: GridAttribution));

        // 12. Item alignment inside grid areas (justify-items/align-items/justify-self/align-self/margin: auto) + track justify-content/align-content
        data.Add(new LayoutFixtureCase(
            "Grid_12_AreaAlignmentMarginAutoAndTrackDistribution",
            360f, 260f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.SetGridTemplateColumns("100px 100px"); // used=200 in 360 -> Center startX = 80
                    e.SetGridTemplateRows("80px 80px");      // used=160 in 260 -> Center startY = 50
                    e.HasJustifyContent = true;
                    e.JustifyContent = JustifyContent.Center;
                    e.AlignContent = AlignContent.Center;
                    e.JustifyItems = AlignItems.Center;
                    e.HasAlignItems = true;
                    e.AlignItems = AlignItems.Center;
                },
                Children =
                [
                    // Centered in (80, 50, 100, 80) -> (110, 75, 40, 30)
                    Box("Centered", w: 40, h: 30, expected: Rect(110, 75, 40, 30)),
                    // Override to End / Start in (180, 50, 100, 80) -> (240, 50, 40, 30)
                    Box("EndStart", w: 40, h: 30, extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.JustifySelf = AlignSelf.End;
                        e.AlignSelf = AlignSelf.Start;
                    }, expected: Rect(240, 50, 40, 30)),
                    // Stretch override in (80, 130, 100, 80) -> fills full cell (80, 130, 100, 80)
                    Box("Stretched", extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.JustifySelf = AlignSelf.Stretch;
                        e.AlignSelf = AlignSelf.Stretch;
                    }, expected: Rect(80, 130, 100, 80)),
                    // margin-left: auto + margin-top: auto pushes to bottom-right of (180, 130, 100, 80) -> (250, 180, 30, 30)
                    Box("AutoMarginEnd", w: 30, h: 30, extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.AutoMargins = AutoMarginEdges.Left | AutoMarginEdges.Top;
                    }, expected: Rect(250, 180, 30, 30))
                ]
            },
            Attribution: GridAttribution));

        // 13. Seamless nesting: Grid inside Flex, Flex inside Grid, and Grid inside Grid
        data.Add(new LayoutFixtureCase(
            "Grid_13_FlexInGrid_GridInFlex_GridInGrid_Nesting",
            400f, 300f,
            new LayoutFixtureNode
            {
                Name = "FlexRoot",
                Tag = ElementTag.Root,
                Padding = EdgeInsets.All(10f), // inner 380 x 280
                Gap = 10f,
                Children =
                [
                    Box("FlexHeader", h: 40, expected: Rect(10, 10, 380, 40)),
                    // Auto-height Grid inside Flex column: intrinsic height comes from its rows!
                    new LayoutFixtureNode
                    {
                        Name = "OuterGrid",
                        ConfigureExtra = (a, n) =>
                        {
                            ref var e = ref LayoutStyleTable.Edit(a, n);
                            e.SetGridTemplateColumns("120px 1fr"); // 120, 250 (gap 10)
                            e.SetGridTemplateRows("auto");
                            e.SetGap(10f);
                        },
                        ExpectedBorderBox = Rect(10, 60, 380, 90),
                        Children =
                        [
                            // Flex row inside Grid cell (0, 0)
                            new LayoutFixtureNode
                            {
                                Name = "FlexInGridCell",
                                IsFlexRow = true,
                                Gap = 10f,
                                Padding = EdgeInsets.All(5f),
                                ExpectedBorderBox = Rect(10, 60, 120, 90),
                                Children =
                                [
                                    Box("FlexChildA", w: 40, h: 30, expected: Rect(15, 65, 40, 30)),
                                    Box("FlexChildB", w: 50, h: 30, expected: Rect(65, 65, 50, 30))
                                ]
                            },
                            // Nested 2x2 Grid inside Grid cell (0, 1) -> intrinsic height = 40 + 10 + 40 = 90!
                            new LayoutFixtureNode
                            {
                                Name = "InnerGrid",
                                ConfigureExtra = (a, n) =>
                                {
                                    ref var e = ref LayoutStyleTable.Edit(a, n);
                                    e.SetGridTemplateColumns("1fr 1fr"); // 250 - 10 = 240 -> 120, 120
                                    e.SetGridTemplateRows("40px 40px");
                                    e.SetGap(10f);
                                },
                                ExpectedBorderBox = Rect(140, 60, 250, 90),
                                Children =
                                [
                                    Box("Sub00", expected: Rect(140, 60, 120, 40)),
                                    Box("Sub01", expected: Rect(270, 60, 120, 40)),
                                    Box("Sub10", expected: Rect(140, 110, 120, 40)),
                                    Box("Sub11", expected: Rect(270, 110, 120, 40))
                                ]
                            }
                        ]
                    },
                    Box("FlexFooter", h: 30, expected: Rect(10, 160, 380, 30))
                ]
            },
            Attribution: GridAttribution));

        // 14. Positioned elements (relative, absolute in padding-box & grid-area, fixed) + CSS order inside Grid
        data.Add(new LayoutFixtureCase(
            "Grid_14_PositioningAndOrderInsideGrid",
            300f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.Position = PositionType.Relative;
                    e.SetGridTemplateColumns("100px 100px 100px");
                    e.SetGridTemplateRows("60px 60px");
                },
                Children =
                [
                    // Order=2 placed AFTER Order=1 in auto-placement
                    Box("OrderedSecond", extra: (a, n) => LayoutStyleTable.Edit(a, n).Order = 2, expected: Rect(100, 0, 100, 60)),
                    Box("OrderedFirst", extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.Order = 1;
                        e.Position = PositionType.Relative;
                        e.InsetLeft = LayoutLength.Px(10f);
                        e.InsetTop = LayoutLength.Px(5f);
                    }, expected: Rect(10, 5, 100, 60)),
                    // Absolute child anchored to explicit grid area (row 2, cols 2..4 -> (100, 60, 200, 60))
                    Box("AbsGridArea", w: 40, h: 20, extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.Position = PositionType.Absolute;
                        e.SetGridRow("2");
                        e.SetGridColumn("2 / 4");
                        e.InsetRight = LayoutLength.Px(10f);
                        e.InsetBottom = LayoutLength.Px(10f);
                    }, expected: Rect(250, 90, 40, 20)),
                    // Fixed child anchored to viewport bottom-right
                    Box("FixedOverlay", w: 50, h: 30, extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.Position = PositionType.Fixed;
                        e.InsetRight = LayoutLength.Px(8f);
                        e.InsetBottom = LayoutLength.Px(8f);
                    }, expected: Rect(242, 162, 50, 30))
                ]
            },
            Attribution: GridAttribution));

        // 15. Indefinite-width Grid inside auto-sized Flex row (fr intrinsic sizing §11.7)
        data.Add(new LayoutFixtureCase(
            "Grid_15_IndefiniteGridInsideFlexRowIntrinsicFrSizing",
            500f, 200f,
            new LayoutFixtureNode
            {
                Name = "FlexRowRoot",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                AlignItems = (byte)AlignItems.Start,
                Children =
                [
                    // Grid width is auto inside FlexRow: col0=1fr (item 60px -> fr=60), col1=2fr (item 100px -> fr=50) -> frSize=60 -> cols 60 & 120 = 180px!
                    new LayoutFixtureNode
                    {
                        Name = "IntrinsicGrid",
                        ConfigureExtra = (a, n) =>
                        {
                            ref var e = ref LayoutStyleTable.Edit(a, n);
                            e.SetGridTemplateColumns("1fr 2fr");
                            e.SetGridTemplateRows("40px");
                        },
                        ExpectedBorderBox = Rect(0, 0, 180, 40),
                        Children =
                        [
                            Box("G0", w: 60, expected: Rect(0, 0, 60, 40)),
                            Box("G1", w: 100, expected: Rect(60, 0, 100, 40))
                        ]
                    },
                    Box("AfterGrid", w: 50, h: 40, expected: Rect(180, 0, 50, 40))
                ]
            },
            Attribution: GridAttribution));

        return data;
    }

    [Theory]
    [MemberData(nameof(GridFixtures))]
    public void GridFixtures_MatchW3cCssGridGeometry(LayoutFixtureCase fixture)
    {
        LayoutFixtureRunner.RunAndAssert(fixture);
    }

    [Fact]
    public void Grid_OverflowScrollAndHitTest_ClipAndTranslateImplicitRowsAccurately()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();

        var root = arena.CreateNode(ElementTag.Root, "Root");

        // Scrollable 2-column grid (200x100) with 6 items -> 3 implicit 50px rows + 2*10px rowGap = 170px content height!
        var grid = arena.CreateNode(ElementTag.ScrollView, "ScrollGrid");
        arena.GetLayoutSpec(grid) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 200f,
            Height = 100f
        };
        ref var gridExt = ref LayoutStyleTable.Edit(arena, grid);
        gridExt.SetGridTemplateColumns("1fr 1fr");
        gridExt.GridAutoRows = GridTrackSize.Px(50f);
        gridExt.SetGap(rowGap: 10f, columnGap: 10f);
        gridExt.SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);
        arena.AppendChild(root, grid);

        var cells = new NodeId[6];
        for (var i = 0; i < 6; i++)
        {
            cells[i] = arena.CreateNode(ElementTag.Button, $"Cell{i}");
            arena.AppendChild(grid, cells[i]);
        }

        engine.ComputeLayout(arena, root, 400f, 400f);

        var bounds = engine.GetScrollBounds(arena, grid);
        Assert.Equal(170f, bounds.ScrollContentHeight, 0.01f);
        Assert.Equal(70f, bounds.MaxScrollY, 0.01f);

        // Before scroll: (20, 20) hits Cell0; (140, 75) hits Cell3; (20, 130) is outside clip -> hits Root
        Assert.Equal(cells[0], engine.HitTest(arena, root, 20f, 20f));
        Assert.Equal(cells[3], engine.HitTest(arena, root, 140f, 75f));
        Assert.Equal(root, engine.HitTest(arena, root, 20f, 130f));

        // Scroll down 70px -> row 2 (Y=120..170) shifts to visual Y=50..100!
        Assert.True(engine.SetScrollOffset(arena, grid, 0f, 70f));
        Assert.Equal(cells[2], engine.HitTest(arena, root, 20f, 20f));   // content Y=90 (Row 1: 60..110)
        Assert.Equal(cells[4], engine.HitTest(arena, root, 20f, 75f));   // content Y=145 (Row 2: 120..170)
        Assert.Equal(cells[5], engine.HitTest(arena, root, 140f, 75f));  // content Y=145, Col 1
    }

    [Fact]
    public void Grid_RelayoutBoundaryCutoffAndMeasureCacheParity_WorkSeamlessly()
    {
        var arena = new NodeArena();
        var cachedEngine = new FlexLayoutEngine(DeterministicGridTextMeasurer.Instance) { EnableMeasureCache = true };

        var root = arena.CreateNode(ElementTag.Root, "Root");
        ref var rootExt = ref LayoutStyleTable.Edit(arena, root);
        rootExt.SetGridTemplateColumns("150px 1fr");
        rootExt.SetGridTemplateRows("100px 100px");

        var boundaryCell = arena.CreateNode(ElementTag.Div, "BoundaryCell");
        arena.SetBoundaries(boundaryCell, NodeBoundaryFlags.RelayoutBoundary);
        arena.GetLayoutSpec(boundaryCell) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 150f, Height = 100f };
        arena.AppendChild(root, boundaryCell);

        var boundaryText = arena.CreateNode(ElementTag.Text, "BoundaryText");
        arena.SetText(boundaryText, "Init");
        arena.AppendChild(boundaryCell, boundaryText);

        var siblingCell = arena.CreateNode(ElementTag.Div, "SiblingCell");
        arena.AppendChild(root, siblingCell);

        cachedEngine.ComputeLayout(arena, root, 400f, 300f);
        Assert.Equal(new LayoutRect(0f, 0f, 150f, 100f), arena.GetBoxModel(boundaryCell).BorderBox);
        Assert.Equal(new LayoutRect(150f, 0f, 250f, 100f), arena.GetBoxModel(siblingCell).BorderBox);

        // Internal text edit inside RelayoutBoundary grid item -> cuts off! Only BoundaryCell + BoundaryText laid out!
        arena.SetText(boundaryText, "Updated Inner Copy");
        var inc = cachedEngine.ComputeLayout(arena, root, 400f, 300f);
        Assert.Equal(2, inc.NodesLaidOut);
        Assert.Equal(1, cachedEngine.LastPassCacheStats.RelayoutBoundaryCutoffs);

        // Mutating GridPlacement on a RelayoutBoundary grid item MUST escape cutoff and move to row 2, col 2!
        LayoutStyleTable.Edit(arena, boundaryCell).GridPlacement = GridPlacement.Area(row: 2, column: 2);
        cachedEngine.ComputeLayout(arena, root, 400f, 300f);
        Assert.Equal(new LayoutRect(150f, 100f, 150f, 100f), arena.GetBoxModel(boundaryCell).BorderBox);

        // Verify cached vs uncached parity on nested Grid-in-Flex-in-Grid tree (0px drift)
        var uncachedEngine = new FlexLayoutEngine(DeterministicGridTextMeasurer.Instance) { EnableMeasureCache = false };
        LayoutFixtureCase? fixtureCase = null;
        foreach (var row in GridFixtures())
        {
            var candidate = row.Data;
            if (candidate.Name == "Grid_13_FlexInGrid_GridInFlex_GridInGrid_Nesting")
            {
                fixtureCase = candidate;
                break;
            }
        }
        Assert.NotNull(fixtureCase);
        var cachedResult = LayoutFixtureRunner.RunAndAssert(fixtureCase!, cachedEngine);
        var uncachedResult = LayoutFixtureRunner.RunAndAssert(fixtureCase!, uncachedEngine);

        foreach (var (name, node) in cachedResult.NodesByName)
        {
            Assert.Equal(
                uncachedResult.Arena.GetBoxModel(uncachedResult.NodesByName[name]).BorderBox,
                cachedResult.Arena.GetBoxModel(node).BorderBox);
        }
    }
}

/// <summary>Zero-allocation steady-state verification for M3-07 CSS Grid layout &amp; frame ticks.</summary>
[Collection(nameof(AllocationTestGroup))]
public sealed class LayoutGridZeroAllocTests
{
    [Fact]
    public void GridLayout_CleanAndDirtyRelayoutAndPipelineTick_AllocateZeroBytesInSteadyState()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var engine = new FlexLayoutEngine(DeterministicGridTextMeasurer.Instance);
        using var backend = new NullBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, engine, backend);

        var root = arena.CreateNode(ElementTag.Root, "GridRoot");
        ref var rootExt = ref LayoutStyleTable.Edit(arena, root);
        rootExt.SetGridTemplateColumns("120px 1fr repeat(2, 2fr) auto");
        rootExt.SetGridTemplateRows("auto 1fr auto");
        rootExt.SetGap(8f, 12f);

        var cells = new NodeId[12];
        for (var i = 0; i < cells.Length; i++)
        {
            cells[i] = arena.CreateNode(ElementTag.Div, $"Cell{i}");
            arena.GetVisualStyle(cells[i]).BackgroundRgba = ColorRgba.FromHex("#1677FF").Packed;
            if (i == 0)
            {
                LayoutStyleTable.Edit(arena, cells[i]).SetGridColumn("1 / -1");
                arena.GetLayoutSpec(cells[i]).HasExplicitHeight = true;
                arena.GetLayoutSpec(cells[i]).Height = 40f;
            }
            else if (i == 4)
            {
                arena.GetLayoutSpec(cells[i]).HasExplicitWidth = true;
                arena.GetLayoutSpec(cells[i]).Width = 80f;
            }
            arena.AppendChild(root, cells[i]);
        }

        // Initial render + warmup (JIT & ArrayPool)
        Assert.False(pipeline.TickFrame(root, 800f, 600f).Skipped);
        for (var i = 0; i < 128; i++)
        {
            arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
            pipeline.TickFrame(root, 800f, 600f);
            engine.ComputeLayout(arena, root, 800f, 600f);
        }

        var gen0Before = GC.CollectionCount(0);
        var gen1Before = GC.CollectionCount(1);
        var gen2Before = GC.CollectionCount(2);
        var bytesBefore = GC.GetAllocatedBytesForCurrentThread();

        // 1. Clean Grid ComputeLayout (100 passes) -> 0 B
        var cleanLaidOut = 0;
        for (var i = 0; i < 100; i++)
        {
            cleanLaidOut += engine.ComputeLayout(arena, root, 800f, 600f).NodesLaidOut;
        }

        // 2. Dirty Grid container relayout + RenderFramePipeline TickFrame (100 frames, alternating column width) -> 0 B!
        long peakFrameBytes = 0;
        var dirtyLaidOutTotal = 0;
        for (var i = 0; i < 100; i++)
        {
            arena.GetLayoutSpec(cells[4]).Width = (i & 1) == 0 ? 80f : 96f;
            arena.MarkDirty(cells[4], DirtyFlags.Layout | DirtyFlags.Paint);
            var metrics = pipeline.TickFrame(root, 800f, 600f);
            peakFrameBytes = Math.Max(peakFrameBytes, metrics.ManagedAllocatedBytesDelta);
            dirtyLaidOutTotal += metrics.NodesLaidOut;
        }

        var bytesDelta = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
        var gen0After = GC.CollectionCount(0);
        var gen1After = GC.CollectionCount(1);
        var gen2After = GC.CollectionCount(2);

        Assert.Equal(0, cleanLaidOut);
        Assert.True(dirtyLaidOutTotal >= 100 * 2); // GridRoot + mutated/shifted cells re-laid out every frame
        Assert.Equal(0L, bytesDelta);
        Assert.Equal(0L, peakFrameBytes);
        Assert.Equal(gen0Before, gen0After);
        Assert.Equal(gen1Before, gen1After);
        Assert.Equal(gen2Before, gen2After);
    }

    private sealed class NullBackend : IRenderBackend
    {
        public string BackendName => nameof(NullBackend);
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor) { }
        public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
        public void Dispose() { }
    }
}

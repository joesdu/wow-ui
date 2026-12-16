using WowUI.Core;
using WowUI.Layout;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// M3-02 complete W3C CSS Flexbox Level 1 test suite covering flex-wrap, flex-shrink, flex-basis,
/// align-self, align-content, all justify-content modes, flex-direction reverse, order,
/// min/max bounds, auto margins, percentage dimensions, and LayoutStyleTable generation safety.
/// All fixtures are original WowUI fixtures authored against W3C CSS Flexbox L1 (border-box sizing).
/// </summary>
public sealed class LayoutFlexboxTests
{
    private static ExpectedLayoutRect Rect(float x, float y, float w, float h) => new(x, y, w, h);

    private static Action<NodeArena, NodeId> Ext(Action<ExtendedLayoutStyleRef> configure)
        => (arena, node) =>
        {
            ref var style = ref LayoutStyleTable.Edit(arena, node);
            var wrapper = new ExtendedLayoutStyleRef(style);
            configure(wrapper);
            style = wrapper.Value;
        };

    // Helper class only used in test setup lambdas (outside layout hot path) to allow concise fluent fixture configuration.
    private sealed class ExtendedLayoutStyleRef(ExtendedLayoutStyle initial)
    {
        public ExtendedLayoutStyle Value = initial;
    }

    private static LayoutFixtureNode Box(
        string name,
        float? w = null,
        float? h = null,
        float grow = 0f,
        float shrink = 1f,
        EdgeInsets? margin = null,
        EdgeInsets? padding = null,
        Action<NodeArena, NodeId>? extra = null,
        ExpectedLayoutRect? expected = null,
        IReadOnlyList<LayoutFixtureNode>? children = null) => new()
    {
        Name = name,
        Width = w,
        Height = h,
        FlexGrow = grow,
        FlexShrink = shrink,
        Margin = margin ?? EdgeInsets.Zero,
        Padding = padding ?? EdgeInsets.Zero,
        ConfigureExtra = extra,
        ExpectedBorderBox = expected,
        Children = children ?? Array.Empty<LayoutFixtureNode>()
    };

    public static TheoryData<LayoutFixtureCase> FlexboxFixtures()
    {
        var data = new TheoryData<LayoutFixtureCase>();

        // ---- 1. flex-wrap ----

        data.Add(new LayoutFixtureCase(
            "Wrap_01_RowMultiLineWithColumnAndRowGap",
            260f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.FlexWrap = FlexWrap.Wrap;
                    e.AlignContent = AlignContent.Start;
                    e.HasColumnGap = true;
                    e.ColumnGap = 10f;
                    e.HasRowGap = true;
                    e.RowGap = 20f;
                },
                Children =
                [
                    Box("A", w: 80, h: 40, expected: Rect(0, 0, 80, 40)),
                    Box("B", w: 80, h: 40, expected: Rect(90, 0, 80, 40)),
                    Box("C", w: 80, h: 40, expected: Rect(180, 0, 80, 40)),
                    Box("D", w: 80, h: 40, expected: Rect(0, 60, 80, 40)),
                    Box("E", w: 80, h: 40, expected: Rect(90, 60, 80, 40))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "Wrap_02_RowSingleItemWiderThanContainer_NoInfiniteLoop",
            150f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.FlexWrap = FlexWrap.Wrap;
                    e.AlignContent = AlignContent.Start;
                },
                Children =
                [
                    Box("Wide", w: 200, h: 40, shrink: 0f, expected: Rect(0, 0, 200, 40)),
                    Box("Next", w: 80, h: 40, expected: Rect(0, 40, 80, 40))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "Wrap_03_RowFlexGrowResolvesIndependentlyPerLine",
            300f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Gap = 10f,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.FlexWrap = FlexWrap.Wrap;
                    e.AlignContent = AlignContent.Start;
                },
                Children =
                [
                    Box("A", h: 40, grow: 1f, extra: Ext(s => s.Value.FlexBasis = LayoutLength.Px(120)), expected: Rect(0, 0, 145, 40)),
                    Box("B", h: 40, grow: 1f, extra: Ext(s => s.Value.FlexBasis = LayoutLength.Px(120)), expected: Rect(155, 0, 145, 40)),
                    Box("C", h: 40, grow: 1f, extra: Ext(s => s.Value.FlexBasis = LayoutLength.Px(120)), expected: Rect(0, 50, 300, 40))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "Wrap_04_WrapReverseRowFlowsBottomToTop",
            200f, 160f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Gap = 10f,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.FlexWrap = FlexWrap.WrapReverse;
                    e.AlignContent = AlignContent.Start;
                },
                Children =
                [
                    Box("A", w: 90, h: 40, expected: Rect(0, 120, 90, 40)),
                    Box("B", w: 90, h: 40, expected: Rect(100, 120, 90, 40)),
                    Box("C", w: 90, h: 40, expected: Rect(0, 70, 90, 40))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "Wrap_05_ColumnWrapsIntoMultipleColumns",
            250f, 120f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Gap = 10f,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.FlexWrap = FlexWrap.Wrap;
                    e.AlignContent = AlignContent.Start;
                },
                Children =
                [
                    Box("A", w: 60, h: 50, expected: Rect(0, 0, 60, 50)),
                    Box("B", w: 60, h: 50, expected: Rect(0, 60, 60, 50)),
                    Box("C", w: 60, h: 50, expected: Rect(70, 0, 60, 50)),
                    Box("D", w: 60, h: 50, expected: Rect(70, 60, 60, 50))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "Wrap_06_AutoHeightWrappingRowInsideColumn",
            400f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Children =
                [
                    new LayoutFixtureNode
                    {
                        Name = "WrapRow",
                        IsFlexRow = true,
                        Width = 200f,
                        Gap = 10f,
                        ConfigureExtra = Ext(s => s.Value.FlexWrap = FlexWrap.Wrap),
                        ExpectedBorderBox = Rect(0, 0, 200, 90),
                        Children =
                        [
                            Box("I1", w: 80, h: 40, expected: Rect(0, 0, 80, 40)),
                            Box("I2", w: 80, h: 40, expected: Rect(90, 0, 80, 40)),
                            Box("I3", w: 80, h: 40, expected: Rect(0, 50, 80, 40)),
                            Box("I4", w: 80, h: 40, expected: Rect(90, 50, 80, 40))
                        ]
                    },
                    Box("Below", h: 30, expected: Rect(0, 90, 400, 30))
                ]
            }));

        // ---- 2. flex-shrink ----

        data.Add(new LayoutFixtureCase(
            "Shrink_01_WeightedScaledShrinkByBaseSize",
            300f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Children =
                [
                    Box("A", w: 200, h: 50, shrink: 1f, expected: Rect(0, 0, 175, 50)),
                    Box("B", w: 200, h: 50, shrink: 3f, expected: Rect(175, 0, 125, 50))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "Shrink_02_ZeroShrinkProtectsItem",
            200f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Children =
                [
                    Box("Locked", w: 150, h: 50, shrink: 0f, expected: Rect(0, 0, 150, 50)),
                    Box("Yields", w: 150, h: 50, shrink: 1f, expected: Rect(150, 0, 50, 50))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "Shrink_03_MinWidthViolationFreezesAndRedistributesOverflow",
            300f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Children =
                [
                    Box("A", w: 200, h: 50, shrink: 1f, expected: Rect(0, 0, 150, 50)),
                    Box("B", w: 200, h: 50, shrink: 3f, extra: Ext(s => s.Value.MinWidth = LayoutLength.Px(150)), expected: Rect(150, 0, 150, 50))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "Shrink_04_FractionalShrinkSumLessThanOne",
            200f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Children =
                [
                    Box("A", w: 150, h: 40, shrink: 0.25f, expected: Rect(0, 0, 125, 40)),
                    Box("B", w: 150, h: 40, shrink: 0.25f, expected: Rect(125, 0, 125, 40))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "Shrink_05_ScaledByDifferentFlexBases",
            300f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Children =
                [
                    // Base 100*1=100, Base 300*1=300 => total scaled 400; overflow 100 => A shrinks 25 (75), B shrinks 75 (225)
                    Box("A", w: 100, h: 40, shrink: 1f, expected: Rect(0, 0, 75, 40)),
                    Box("B", w: 300, h: 40, shrink: 1f, expected: Rect(75, 0, 225, 40))
                ]
            }));

        // ---- 3. flex-basis ----

        data.Add(new LayoutFixtureCase(
            "FlexBasis_01_OverridesExplicitMainSize",
            300f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Children =
                [
                    Box("A", w: 200, h: 50, extra: Ext(s => s.Value.FlexBasis = LayoutLength.Px(80)), expected: Rect(0, 0, 80, 50)),
                    Box("B", w: 100, h: 50, extra: Ext(s => s.Value.FlexBasis = LayoutLength.Px(120)), expected: Rect(80, 0, 120, 50))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "FlexBasis_02_ZeroBasisSplitsSpaceEvenlyRegardlessOfWidth",
            300f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Children =
                [
                    Box("A", w: 100, h: 50, grow: 1f, extra: Ext(s => s.Value.FlexBasis = LayoutLength.Px(0)), expected: Rect(0, 0, 150, 50)),
                    Box("B", w: 50, h: 50, grow: 1f, extra: Ext(s => s.Value.FlexBasis = LayoutLength.Px(0)), expected: Rect(150, 0, 150, 50))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "FlexBasis_03_AutoBasisAddsGrowOntoExplicitWidth",
            300f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Children =
                [
                    Box("A", w: 100, h: 50, grow: 1f, expected: Rect(0, 0, 175, 50)),
                    Box("B", w: 50, h: 50, grow: 1f, expected: Rect(175, 0, 125, 50))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "FlexBasis_04_PercentageBasisInRow",
            400f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Children =
                [
                    Box("A", h: 50, extra: Ext(s => s.Value.FlexBasis = LayoutLength.Percent(25)), expected: Rect(0, 0, 100, 50)),
                    Box("B", h: 50, extra: Ext(s => s.Value.FlexBasis = LayoutLength.Percent(50)), expected: Rect(100, 0, 200, 50))
                ]
            }));

        // ---- 4. align-self ----

        data.Add(new LayoutFixtureCase(
            "AlignSelf_01_AllOverridesInRow",
            400f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                AlignItems = (byte)AlignItems.Start,
                Children =
                [
                    Box("AutoStart", w: 80, h: 40, extra: Ext(s => s.Value.AlignSelf = AlignSelf.Auto), expected: Rect(0, 0, 80, 40)),
                    Box("Center", w: 80, h: 40, extra: Ext(s => s.Value.AlignSelf = AlignSelf.Center), expected: Rect(80, 30, 80, 40)),
                    Box("End", w: 80, h: 40, extra: Ext(s => s.Value.AlignSelf = AlignSelf.End), expected: Rect(160, 60, 80, 40)),
                    Box("Stretch", w: 80, extra: Ext(s => s.Value.AlignSelf = AlignSelf.Stretch), expected: Rect(240, 0, 80, 100))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "AlignSelf_02_AutoCrossTextItemsDoNotStretchWhenNonStretch",
            300f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                AlignItems = (byte)AlignItems.Stretch,
                Children =
                [
                    new LayoutFixtureNode
                    {
                        Name = "CenterText",
                        Tag = ElementTag.Text,
                        Text = "Hi", // 20px x 24px (fontSize 16 * 1.5)
                        FontSize = 16f,
                        ConfigureExtra = Ext(s => s.Value.AlignSelf = AlignSelf.Center),
                        ExpectedBorderBox = Rect(0, 38, 20, 24)
                    },
                    new LayoutFixtureNode
                    {
                        Name = "EndText",
                        Tag = ElementTag.Text,
                        Text = "Ok", // 20px x 24px
                        FontSize = 16f,
                        ConfigureExtra = Ext(s => s.Value.AlignSelf = AlignSelf.End),
                        ExpectedBorderBox = Rect(20, 76, 20, 24)
                    }
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "AlignSelf_03_OverridesInColumn",
            200f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                AlignItems = (byte)AlignItems.Start,
                Children =
                [
                    Box("Center", w: 60, h: 40, extra: Ext(s => s.Value.AlignSelf = AlignSelf.Center), expected: Rect(70, 0, 60, 40)),
                    Box("End", w: 60, h: 40, extra: Ext(s => s.Value.AlignSelf = AlignSelf.End), expected: Rect(140, 40, 60, 40)),
                    Box("Stretch", h: 40, extra: Ext(s => s.Value.AlignSelf = AlignSelf.Stretch), expected: Rect(0, 80, 200, 40))
                ]
            }));

        // ---- 5. align-content (all 7 modes) ----

        data.Add(new LayoutFixtureCase(
            "AlignContent_01_StretchDistributesExtraCrossSpaceToLines",
            200f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.FlexWrap = FlexWrap.Wrap;
                    e.AlignContent = AlignContent.Stretch;
                },
                Children =
                [
                    // 2 lines (100px each), fixed-height items stay 30px, auto-height stretches to 100px
                    Box("L0Fixed", w: 100, h: 30, expected: Rect(0, 0, 100, 30)),
                    Box("L0Auto", w: 100, expected: Rect(100, 0, 100, 100)),
                    Box("L1Fixed", w: 100, h: 30, expected: Rect(0, 100, 100, 30)),
                    Box("L1Auto", w: 100, expected: Rect(100, 100, 100, 100))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "AlignContent_02_Start",
            200f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.FlexWrap = FlexWrap.Wrap;
                    e.AlignContent = AlignContent.Start;
                },
                Children =
                [
                    Box("A", w: 120, h: 30, expected: Rect(0, 0, 120, 30)),
                    Box("B", w: 120, h: 30, expected: Rect(0, 30, 120, 30))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "AlignContent_03_Center",
            200f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.FlexWrap = FlexWrap.Wrap;
                    e.AlignContent = AlignContent.Center;
                },
                Children =
                [
                    Box("A", w: 120, h: 30, expected: Rect(0, 70, 120, 30)),
                    Box("B", w: 120, h: 30, expected: Rect(0, 100, 120, 30))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "AlignContent_04_End",
            200f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.FlexWrap = FlexWrap.Wrap;
                    e.AlignContent = AlignContent.End;
                },
                Children =
                [
                    Box("A", w: 120, h: 30, expected: Rect(0, 140, 120, 30)),
                    Box("B", w: 120, h: 30, expected: Rect(0, 170, 120, 30))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "AlignContent_05_SpaceBetween",
            200f, 210f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.FlexWrap = FlexWrap.Wrap;
                    e.AlignContent = AlignContent.SpaceBetween;
                },
                Children =
                [
                    Box("A", w: 120, h: 30, expected: Rect(0, 0, 120, 30)),
                    Box("B", w: 120, h: 30, expected: Rect(0, 90, 120, 30)),
                    Box("C", w: 120, h: 30, expected: Rect(0, 180, 120, 30))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "AlignContent_06_SpaceAround",
            200f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.FlexWrap = FlexWrap.Wrap;
                    e.AlignContent = AlignContent.SpaceAround;
                },
                Children =
                [
                    Box("A", w: 120, h: 40, expected: Rect(0, 30, 120, 40)),
                    Box("B", w: 120, h: 40, expected: Rect(0, 130, 120, 40))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "AlignContent_07_SpaceEvenly",
            200f, 170f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.FlexWrap = FlexWrap.Wrap;
                    e.AlignContent = AlignContent.SpaceEvenly;
                },
                Children =
                [
                    Box("A", w: 120, h: 40, expected: Rect(0, 30, 120, 40)),
                    Box("B", w: 120, h: 40, expected: Rect(0, 100, 120, 40))
                ]
            }));

        // ---- 6. justify-content (SpaceBetween / SpaceAround / SpaceEvenly) + reverse ----

        data.Add(new LayoutFixtureCase(
            "JustifyContent_01_SpaceBetweenRow",
            400f, 80f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                JustifyContent = (byte)JustifyContent.SpaceBetween,
                Children =
                [
                    Box("A", w: 60, h: 40, expected: Rect(0, 0, 60, 40)),
                    Box("B", w: 60, h: 40, expected: Rect(170, 0, 60, 40)),
                    Box("C", w: 60, h: 40, expected: Rect(340, 0, 60, 40))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "JustifyContent_02_SpaceAroundRow",
            400f, 80f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                JustifyContent = (byte)JustifyContent.SpaceAround,
                Children =
                [
                    Box("A", w: 100, h: 40, expected: Rect(50, 0, 100, 40)),
                    Box("B", w: 100, h: 40, expected: Rect(250, 0, 100, 40))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "JustifyContent_03_SpaceEvenlyRow",
            400f, 80f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                JustifyContent = (byte)JustifyContent.SpaceEvenly,
                Children =
                [
                    Box("A", w: 40, h: 40, expected: Rect(70, 0, 40, 40)),
                    Box("B", w: 40, h: 40, expected: Rect(180, 0, 40, 40)),
                    Box("C", w: 40, h: 40, expected: Rect(290, 0, 40, 40))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "JustifyContent_04_SpaceBetweenColumnWithGap",
            100f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Gap = 10f,
                JustifyContent = (byte)JustifyContent.SpaceBetween,
                Children =
                [
                    Box("A", w: 50, h: 40, expected: Rect(0, 0, 50, 40)),
                    Box("B", w: 50, h: 40, expected: Rect(0, 130, 50, 40)),
                    Box("C", w: 50, h: 40, expected: Rect(0, 260, 50, 40))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "FlexDirection_05_RowReverseAndColumnReverse",
            300f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Children =
                [
                    new LayoutFixtureNode
                    {
                        Name = "RowRev",
                        Height = 60f,
                        Gap = 10f,
                        ConfigureExtra = (a, n) =>
                        {
                            ref var e = ref LayoutStyleTable.Edit(a, n);
                            e.HasFlexDirection = true;
                            e.FlexDirection = FlexDirection.RowReverse;
                        },
                        Children =
                        [
                            Box("R1", w: 80, h: 40, expected: Rect(220, 0, 80, 40)),
                            Box("R2", w: 60, h: 40, expected: Rect(150, 0, 60, 40))
                        ]
                    },
                    new LayoutFixtureNode
                    {
                        Name = "ColRev",
                        Height = 140f,
                        Gap = 10f,
                        ConfigureExtra = (a, n) =>
                        {
                            ref var e = ref LayoutStyleTable.Edit(a, n);
                            e.HasFlexDirection = true;
                            e.FlexDirection = FlexDirection.ColumnReverse;
                        },
                        Children =
                        [
                            Box("C1", w: 80, h: 40, expected: Rect(0, 160, 80, 40)),
                            Box("C2", w: 80, h: 30, expected: Rect(0, 120, 80, 30))
                        ]
                    }
                ]
            }));

        // ---- 7. order ----

        data.Add(new LayoutFixtureCase(
            "Order_01_NegativeZeroPositiveAndStableTies",
            400f, 60f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Children =
                [
                    Box("A", w: 50, h: 40, extra: Ext(s => s.Value.Order = 2), expected: Rect(210, 0, 50, 40)),
                    Box("B", w: 60, h: 40, extra: Ext(s => s.Value.Order = -1), expected: Rect(0, 0, 60, 40)),
                    Box("C", w: 70, h: 40, extra: Ext(s => s.Value.Order = 0), expected: Rect(60, 0, 70, 40)),
                    Box("D", w: 80, h: 40, extra: Ext(s => s.Value.Order = 0), expected: Rect(130, 0, 80, 40))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "Order_02_ReordersBeforeWrapLineBreaking",
            200f, 120f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                ConfigureExtra = (a, n) =>
                {
                    ref var e = ref LayoutStyleTable.Edit(a, n);
                    e.FlexWrap = FlexWrap.Wrap;
                    e.AlignContent = AlignContent.Start;
                },
                Children =
                [
                    Box("LateWide", w: 120, h: 40, extra: Ext(s => s.Value.Order = 2), expected: Rect(0, 40, 120, 40)),
                    Box("Early1", w: 90, h: 40, extra: Ext(s => s.Value.Order = 1), expected: Rect(0, 0, 90, 40)),
                    Box("Early2", w: 90, h: 40, extra: Ext(s => s.Value.Order = 1), expected: Rect(90, 0, 90, 40))
                ]
            }));

        // ---- 8. min/max width & height ----

        data.Add(new LayoutFixtureCase(
            "MinMax_01_MaxWidthClampsGrowAndRedistributes",
            400f, 80f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Children =
                [
                    Box("Capped", h: 40, grow: 1f, extra: Ext(s => s.Value.MaxWidth = LayoutLength.Px(100)), expected: Rect(0, 0, 100, 40)),
                    Box("Fluid", h: 40, grow: 1f, expected: Rect(100, 0, 300, 40))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "MinMax_02_MinWidthWithUnclampedAutoFlexBase",
            300f, 120f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Children =
                [
                    new LayoutFixtureNode
                    {
                        Name = "NonViolatingMin",
                        IsFlexRow = true,
                        Height = 60f,
                        Children =
                        [
                            // Both flex-base = 0 => equal 150px split (min 100 is satisfied without inflating base)
                            Box("A1", h: 40, grow: 1f, extra: Ext(s => s.Value.MinWidth = LayoutLength.Px(100)), expected: Rect(0, 0, 150, 40)),
                            Box("B1", h: 40, grow: 1f, expected: Rect(150, 0, 150, 40))
                        ]
                    },
                    new LayoutFixtureNode
                    {
                        Name = "ViolatingMin",
                        IsFlexRow = true,
                        Height = 60f,
                        Children =
                        [
                            // Min 220 forces A2 to freeze at 220; B2 receives remaining 80
                            Box("A2", h: 40, grow: 1f, extra: Ext(s => s.Value.MinWidth = LayoutLength.Px(220)), expected: Rect(0, 60, 220, 40)),
                            Box("B2", h: 40, grow: 1f, expected: Rect(220, 60, 80, 40))
                        ]
                    }
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "MinMax_03_MinWidthTakesPrecedenceOverMaxWidth",
            300f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Children =
                [
                    Box("Conflict", w: 120, h: 40, extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.MinWidth = LayoutLength.Px(180);
                        e.MaxWidth = LayoutLength.Px(100);
                    }, expected: Rect(0, 0, 180, 40))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "MinMax_04_CrossAxisPercentMinAndMaxHeight",
            400f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                AlignItems = (byte)AlignItems.Stretch,
                Children =
                [
                    Box("MaxHalf", w: 100, extra: Ext(s => s.Value.MaxHeight = LayoutLength.Percent(50)), expected: Rect(0, 0, 100, 100)),
                    Box("MinForty", w: 100, h: 40, extra: Ext(s => s.Value.MinHeight = LayoutLength.Percent(40)), expected: Rect(100, 0, 100, 80))
                ]
            }));

        // ---- 9. margin: auto ----

        data.Add(new LayoutFixtureCase(
            "AutoMargin_01_CenterBothAxes",
            400f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Children =
                [
                    Box("Centered", w: 100, h: 60, extra: Ext(s => s.Value.AutoMargins = AutoMarginEdges.All), expected: Rect(150, 70, 100, 60))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "AutoMargin_02_PushRightNavbarOverridesJustifyContent",
            400f, 60f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Gap = 10f,
                JustifyContent = (byte)JustifyContent.Center,
                Children =
                [
                    Box("Logo", w: 80, h: 40, expected: Rect(0, 0, 80, 40)),
                    Box("Nav", w: 100, h: 40, expected: Rect(90, 0, 100, 40)),
                    Box("User", w: 60, h: 40, extra: Ext(s => s.Value.AutoMargins = AutoMarginEdges.Left), expected: Rect(340, 0, 60, 40))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "AutoMargin_03_MultipleAutoMarginsSplitFreeSpaceEqually",
            400f, 60f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Children =
                [
                    // Free = 400 - 160 = 240 across 3 auto edges => 80 each
                    Box("A", w: 80, h: 40, extra: Ext(s => s.Value.AutoMargins = AutoMarginEdges.Right), expected: Rect(0, 0, 80, 40)),
                    Box("B", w: 80, h: 40, extra: Ext(s => s.Value.AutoMargins = AutoMarginEdges.Horizontal), expected: Rect(240, 0, 80, 40))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "AutoMargin_04_ColumnPushBottomAndCenterHorizontally",
            200f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Children =
                [
                    Box("Top", w: 100, h: 40, expected: Rect(0, 0, 100, 40)),
                    Box("Bottom", w: 100, h: 50, extra: Ext(s => s.Value.AutoMargins = AutoMarginEdges.Top | AutoMarginEdges.Horizontal), expected: Rect(50, 250, 100, 50))
                ]
            }));

        // ---- 10. Percentage dimensions (%) ----

        data.Add(new LayoutFixtureCase(
            "Percent_01_WidthAndHeightResolveAgainstContentBox",
            440f, 240f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Padding = EdgeInsets.All(20f),
                ExpectedContentBox = Rect(20, 20, 400, 200),
                Children =
                [
                    Box("QuarterHalf", extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.Width = LayoutLength.Percent(25);
                        e.Height = LayoutLength.Percent(50);
                    }, expected: Rect(20, 20, 100, 100)),
                    Box("ThreeQuartersFull", extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.Width = LayoutLength.Percent(75);
                        e.Height = LayoutLength.Percent(100);
                    }, expected: Rect(120, 20, 300, 200))
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "Percent_02_NestedPercentageChainWithPadding",
            400f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Children =
                [
                    new LayoutFixtureNode
                    {
                        Name = "Outer",
                        Padding = EdgeInsets.All(10f),
                        ConfigureExtra = (a, n) =>
                        {
                            ref var e = ref LayoutStyleTable.Edit(a, n);
                            e.Width = LayoutLength.Percent(50);
                            e.Height = LayoutLength.Percent(100);
                        },
                        ExpectedBorderBox = Rect(0, 0, 200, 200),
                        ExpectedContentBox = Rect(10, 10, 180, 180),
                        Children =
                        [
                            Box("Inner", extra: (a, n) =>
                            {
                                ref var e = ref LayoutStyleTable.Edit(a, n);
                                e.Width = LayoutLength.Percent(50);
                                e.Height = LayoutLength.Percent(25);
                            }, expected: Rect(10, 10, 90, 45))
                        ]
                    }
                ]
            }));

        data.Add(new LayoutFixtureCase(
            "Percent_03_IndefiniteAxisFallsBackToIntrinsicAuto",
            400f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Children =
                [
                    new LayoutFixtureNode
                    {
                        Name = "AutoHeightBox",
                        Width = 200f,
                        ExpectedBorderBox = Rect(0, 0, 200, 24),
                        Children =
                        [
                            new LayoutFixtureNode
                            {
                                Name = "PctChild",
                                Tag = ElementTag.Text,
                                Text = "Hello", // 50px x 24px (fontSize 16 * 1.5)
                                FontSize = 16f,
                                ConfigureExtra = (a, n) =>
                                {
                                    ref var e = ref LayoutStyleTable.Edit(a, n);
                                    e.Width = LayoutLength.Percent(50);  // resolves to 100px
                                    e.Height = LayoutLength.Percent(50); // indefinite parent height -> falls back to intrinsic 24px
                                },
                                ExpectedBorderBox = Rect(0, 0, 100, 24)
                            }
                        ]
                    }
                ]
            }));

        // ---- 11. Combined realistic multi-feature fixture ----

        data.Add(new LayoutFixtureCase(
            "Combined_01_ResponsiveTagBarAndShrinkingActionStrip",
            320f, 240f,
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
                        Name = "TagBar",
                        IsFlexRow = true,
                        Gap = 10f,
                        ConfigureExtra = Ext(s => s.Value.FlexWrap = FlexWrap.Wrap),
                        ExpectedBorderBox = Rect(10, 10, 300, 70),
                        Children =
                        [
                            Box("T1", w: 90, h: 30, expected: Rect(10, 10, 90, 30)),
                            Box("T2", w: 90, h: 30, expected: Rect(110, 10, 90, 30)),
                            Box("T3", w: 90, h: 30, expected: Rect(210, 10, 90, 30)),
                            Box("T4", w: 90, h: 30, expected: Rect(10, 50, 90, 30))
                        ]
                    },
                    new LayoutFixtureNode
                    {
                        Name = "ActionStrip",
                        IsFlexRow = true,
                        Height = 40f,
                        AlignItems = (byte)AlignItems.Center,
                        ExpectedBorderBox = Rect(10, 90, 300, 40),
                        Children =
                        [
                            Box("Primary", w: 200, h: 30, shrink: 1f, extra: Ext(s => s.Value.MinWidth = LayoutLength.Px(180)), expected: Rect(10, 95, 180, 30)),
                            Box("Secondary", w: 200, h: 30, shrink: 1f, expected: Rect(190, 95, 120, 30))
                        ]
                    },
                    new LayoutFixtureNode
                    {
                        Name = "FooterBar",
                        IsFlexRow = true,
                        Height = 36f,
                        ConfigureExtra = Ext(s => s.Value.AutoMargins = AutoMarginEdges.Top),
                        ExpectedBorderBox = Rect(10, 194, 300, 36),
                        Children =
                        [
                            Box("LeftStatus", w: 80, h: 36, expected: Rect(10, 194, 80, 36)),
                            Box("RightBadge", w: 60, h: 20, extra: (a, n) =>
                            {
                                ref var e = ref LayoutStyleTable.Edit(a, n);
                                e.AutoMargins = AutoMarginEdges.Left;
                                e.AlignSelf = AlignSelf.Center;
                            }, expected: Rect(250, 202, 60, 20))
                        ]
                    }
                ]
            }));

        return data;
    }

    [Theory]
    [MemberData(nameof(FlexboxFixtures))]
    public void CompleteFlexboxFixtures_MatchW3cSpecGeometry(LayoutFixtureCase fixture)
    {
        LayoutFixtureRunner.RunAndAssert(fixture);
    }

    [Fact]
    public void LayoutStyleTable_ValidatesNodeGenerationOnSlotReuseAndClear()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var first = arena.CreateNode(ElementTag.Div, "First");
        arena.AppendChild(root, first);

        ref var ext = ref LayoutStyleTable.Edit(arena, first);
        ext.FlexWrap = FlexWrap.Wrap;
        ext.Order = 5;
        ext.Width = LayoutLength.Percent(50);

        Assert.True(LayoutStyleTable.For(arena).HasStyle(arena, first));
        Assert.Equal(FlexWrap.Wrap, LayoutStyleTable.GetStyle(arena, first).FlexWrap);
        Assert.Equal(5, LayoutStyleTable.GetStyle(arena, first).Order);

        var oldIndex = first.Index;
        arena.DestroySubtree(first);

        // New node reuses the freed arena slot with an incremented generation; old extended style MUST NOT bleed through.
        var recycled = arena.CreateNode(ElementTag.Div, "Recycled");
        Assert.Equal(oldIndex, recycled.Index);
        Assert.NotEqual(first.Generation, recycled.Generation);

        var recycledStyle = LayoutStyleTable.GetStyle(arena, recycled);
        Assert.False(LayoutStyleTable.For(arena).HasStyle(arena, recycled));
        Assert.Equal(FlexWrap.NoWrap, recycledStyle.FlexWrap);
        Assert.Equal(0, recycledStyle.Order);
        Assert.True(recycledStyle.Width.IsAuto);

        // Clearing an active style resets defaults and marks layout dirty.
        arena.ClearDirty(recycled, DirtyFlags.All);
        LayoutStyleTable.Edit(arena, recycled).Order = 9;
        Assert.NotEqual(DirtyFlags.None, arena.GetDirty(recycled) & DirtyFlags.Layout);

        arena.ClearDirty(recycled, DirtyFlags.All);
        LayoutStyleTable.For(arena).Clear(arena, recycled);
        Assert.Equal(0, LayoutStyleTable.GetStyle(arena, recycled).Order);
        Assert.NotEqual(DirtyFlags.None, arena.GetDirty(recycled) & DirtyFlags.Layout);
    }
}

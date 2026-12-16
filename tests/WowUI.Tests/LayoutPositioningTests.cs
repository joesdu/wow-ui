using WowUI.Core;
using WowUI.Layout;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// M3-05 CSS Positioning &amp; Stacking test suite verifying position: relative | absolute | fixed,
/// top/right/bottom/left (inset), padding-box containing blocks, W3C Flexbox §4.1 static position,
/// CSS 2.2 Appendix E stacking contexts, z-index paint order, and stacking-aware hit-testing.
/// All fixtures are original WowUI fixtures authored against W3C CSS Positioned Layout L3 and CSS 2.2 Appendix E.
/// </summary>
public sealed class LayoutPositioningTests
{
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

    public static TheoryData<LayoutFixtureCase> PositioningFixtures()
    {
        var data = new TheoryData<LayoutFixtureCase>();

        // 1. position: relative shifts visually without moving siblings
        data.Add(new LayoutFixtureCase(
            "Relative_01_TopLeftOffsetsPreserveFlowSpace",
            400f, 120f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Gap = 10f,
                Children =
                [
                    Box("A", w: 80, h: 40, expected: Rect(0, 0, 80, 40)),
                    Box("B", w: 80, h: 40, extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.Position = PositionType.Relative;
                        e.InsetTop = LayoutLength.Px(15);
                        e.InsetLeft = LayoutLength.Px(20);
                    }, expected: Rect(110, 15, 80, 40)),
                    Box("C", w: 80, h: 40, expected: Rect(180, 0, 80, 40))
                ]
            }));

        // 2. position: relative right/bottom negative offsets and left/top precedence over right/bottom
        data.Add(new LayoutFixtureCase(
            "Relative_02_RightBottomAndLeftTopPrecedence",
            400f, 120f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Padding = EdgeInsets.All(20f),
                Children =
                [
                    Box("RightBottom", w: 80, h: 40, extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.Position = PositionType.Relative;
                        e.InsetRight = LayoutLength.Px(12);
                        e.InsetBottom = LayoutLength.Px(8);
                    }, expected: Rect(8, 12, 80, 40)),
                    Box("BothAxesOverconstrained", w: 80, h: 40, extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.Position = PositionType.Relative;
                        e.InsetLeft = LayoutLength.Px(10);
                        e.InsetRight = LayoutLength.Px(50);
                        e.InsetTop = LayoutLength.Px(6);
                        e.InsetBottom = LayoutLength.Px(40);
                    }, expected: Rect(110, 26, 80, 40))
                ]
            }));

        // 3. position: relative percentage insets resolve against parent content box
        data.Add(new LayoutFixtureCase(
            "Relative_03_PercentInsetsAgainstParentContentBox",
            440f, 240f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Padding = EdgeInsets.All(20f), // ContentBox = (20, 20, 400, 200)
                Children =
                [
                    Box("Shifted", w: 100, h: 50, extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.Position = PositionType.Relative;
                        e.InsetLeft = LayoutLength.Percent(25); // +100
                        e.InsetTop = LayoutLength.Percent(10);  // +20
                    }, expected: Rect(120, 40, 100, 50))
                ]
            }));

        // 4. position: relative shifts its entire nested child subtree
        data.Add(new LayoutFixtureCase(
            "Relative_04_ShiftsNestedChildSubtree",
            300f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Children =
                [
                    new LayoutFixtureNode
                    {
                        Name = "RelativeCard",
                        Width = 120f,
                        Height = 80f,
                        Padding = EdgeInsets.All(10f),
                        ConfigureExtra = (a, n) =>
                        {
                            ref var e = ref LayoutStyleTable.Edit(a, n);
                            e.Position = PositionType.Relative;
                            e.InsetLeft = LayoutLength.Px(30);
                            e.InsetTop = LayoutLength.Px(20);
                        },
                        ExpectedBorderBox = Rect(30, 20, 120, 80),
                        Children =
                        [
                            Box("Inner", w: 50, h: 30, expected: Rect(40, 30, 50, 30))
                        ]
                    }
                ]
            }));

        // 5. position: absolute excluded from flex flow and does not introduce extra gap
        data.Add(new LayoutFixtureCase(
            "Absolute_01_OutOfFlowNoExtraGap",
            400f, 100f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Gap = 10f,
                Children =
                [
                    Box("A", w: 80, h: 40, expected: Rect(0, 0, 80, 40)),
                    Box("AbsBadge", w: 30, h: 20, extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.Position = PositionType.Absolute;
                        e.InsetTop = LayoutLength.Px(5);
                        e.InsetRight = LayoutLength.Px(5);
                    }, expected: Rect(365, 5, 30, 20)),
                    Box("B", w: 80, h: 40, expected: Rect(90, 0, 80, 40))
                ]
            }));

        // 6. position: absolute anchors to nearest positioned ancestor's PADDING BOX (skips static wrappers)
        data.Add(new LayoutFixtureCase(
            "Absolute_02_AnchorsToNearestPositionedAncestorPaddingBox",
            500f, 400f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Padding = EdgeInsets.All(20f),
                Children =
                [
                    new LayoutFixtureNode
                    {
                        Name = "RelativeCard",
                        Width = 200f,
                        Height = 120f,
                        Border = EdgeInsets.All(4f),
                        Padding = EdgeInsets.All(16f), // BorderBox=(20,20,200,120), PaddingBox=(24,24,192,112)
                        ConfigureExtra = (a, n) => LayoutStyleTable.Edit(a, n).Position = PositionType.Relative,
                        ExpectedBorderBox = Rect(20, 20, 200, 120),
                        Children =
                        [
                            new LayoutFixtureNode
                            {
                                Name = "StaticInner",
                                Height = 60f,
                                Children =
                                [
                                    Box("AbsCorner", w: 40, h: 20, extra: (a, n) =>
                                    {
                                        ref var e = ref LayoutStyleTable.Edit(a, n);
                                        e.Position = PositionType.Absolute;
                                        e.InsetTop = LayoutLength.Px(0);
                                        e.InsetLeft = LayoutLength.Px(0);
                                    }, expected: Rect(24, 24, 40, 20)),
                                    Box("AbsBottomRight", w: 32, h: 16, extra: (a, n) =>
                                    {
                                        ref var e = ref LayoutStyleTable.Edit(a, n);
                                        e.Position = PositionType.Absolute;
                                        e.InsetBottom = LayoutLength.Px(4);
                                        e.InsetRight = LayoutLength.Px(4);
                                    }, expected: Rect(180, 116, 32, 16))
                                ]
                            }
                        ]
                    }
                ]
            }));

        // 7. position: absolute without any positioned ancestor anchors to viewport
        data.Add(new LayoutFixtureCase(
            "Absolute_03_NoPositionedAncestorAnchorsToViewport",
            400f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Padding = EdgeInsets.All(30f),
                Children =
                [
                    new LayoutFixtureNode
                    {
                        Name = "StaticCard",
                        Width = 150f,
                        Height = 100f,
                        Padding = EdgeInsets.All(12f),
                        Children =
                        [
                            Box("ViewportAnchored", w: 60, h: 30, extra: (a, n) =>
                            {
                                ref var e = ref LayoutStyleTable.Edit(a, n);
                                e.Position = PositionType.Absolute;
                                e.InsetRight = LayoutLength.Px(10);
                                e.InsetBottom = LayoutLength.Px(10);
                            }, expected: Rect(330, 260, 60, 30))
                        ]
                    }
                ]
            }));

        // 8. position: absolute inset stretching on all four edges (inset: 15px)
        data.Add(new LayoutFixtureCase(
            "Absolute_04_InsetStretchesBothAxes",
            400f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Border = EdgeInsets.All(5f), // PaddingBox = (5, 5, 390, 290)
                ConfigureExtra = (a, n) => LayoutStyleTable.Edit(a, n).Position = PositionType.Relative,
                Children =
                [
                    Box("StretchedOverlay", extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.Position = PositionType.Absolute;
                        e.SetInset(LayoutLength.Px(15));
                    }, expected: Rect(20, 20, 360, 260))
                ]
            }));

        // 9. position: absolute + inset: 0 + margin: auto centering
        data.Add(new LayoutFixtureCase(
            "Absolute_05_InsetZeroMarginAutoCentering",
            400f, 300f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                ConfigureExtra = (a, n) => LayoutStyleTable.Edit(a, n).Position = PositionType.Relative,
                Children =
                [
                    Box("CenteredModal", w: 140, h: 80, extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.Position = PositionType.Absolute;
                        e.SetInset(LayoutLength.Px(0));
                        e.AutoMargins = AutoMarginEdges.All;
                    }, expected: Rect(130, 110, 140, 80))
                ]
            }));

        // 10. position: absolute percentage insets and percentage dimensions
        data.Add(new LayoutFixtureCase(
            "Absolute_06_PercentInsetsAndDimensions",
            400f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                ConfigureExtra = (a, n) => LayoutStyleTable.Edit(a, n).Position = PositionType.Relative,
                Children =
                [
                    Box("PctBox", extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.Position = PositionType.Absolute;
                        e.InsetLeft = LayoutLength.Percent(25); // 100
                        e.InsetTop = LayoutLength.Percent(10);  // 20
                        e.Width = LayoutLength.Percent(50);     // 200
                        e.Height = LayoutLength.Percent(40);    // 80
                    }, expected: Rect(100, 20, 200, 80))
                ]
            }));

        // 11. position: absolute shrink-to-fit intrinsic text sizing
        data.Add(new LayoutFixtureCase(
            "Absolute_07_IntrinsicShrinkToFitTextBadge",
            400f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                ConfigureExtra = (a, n) => LayoutStyleTable.Edit(a, n).Position = PositionType.Relative,
                Children =
                [
                    new LayoutFixtureNode
                    {
                        Name = "Badge",
                        Tag = ElementTag.Text,
                        Text = "Badge", // 50px x 24px + 8px padding = 58x32
                        FontSize = 16f,
                        Padding = EdgeInsets.All(4f),
                        ConfigureExtra = (a, n) =>
                        {
                            ref var e = ref LayoutStyleTable.Edit(a, n);
                            e.Position = PositionType.Absolute;
                            e.InsetTop = LayoutLength.Px(8);
                            e.InsetRight = LayoutLength.Px(8);
                        },
                        ExpectedBorderBox = Rect(334, 8, 58, 32)
                    }
                ]
            }));

        // 12. position: absolute with all auto insets uses W3C CSS Flexbox §4.1 static position
        data.Add(new LayoutFixtureCase(
            "Absolute_08_AutoInsetsUseFlexStaticPosition",
            400f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                IsFlexRow = true,
                Padding = EdgeInsets.All(10f), // ContentBox = (10, 10, 380, 180)
                JustifyContent = (byte)JustifyContent.Center,
                AlignItems = (byte)AlignItems.Center,
                ConfigureExtra = (a, n) => LayoutStyleTable.Edit(a, n).Position = PositionType.Relative,
                Children =
                [
                    Box("StaticCentered", w: 100, h: 40, extra: (a, n) =>
                    {
                        LayoutStyleTable.Edit(a, n).Position = PositionType.Absolute;
                    }, expected: Rect(150, 80, 100, 40))
                ]
            }));

        // 13. Overconstrained absolute insets (left/top win) + max-width with auto horizontal margin
        data.Add(new LayoutFixtureCase(
            "Absolute_09_OverconstrainedAndMaxWidthAutoMargin",
            400f, 200f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                ConfigureExtra = (a, n) => LayoutStyleTable.Edit(a, n).Position = PositionType.Relative,
                Children =
                [
                    Box("Overconstrained", w: 100, h: 40, extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.Position = PositionType.Absolute;
                        e.InsetLeft = LayoutLength.Px(20);
                        e.InsetRight = LayoutLength.Px(20);
                        e.InsetTop = LayoutLength.Px(10);
                        e.InsetBottom = LayoutLength.Px(10);
                    }, expected: Rect(20, 10, 100, 40)),
                    Box("MaxWidthCentered", h: 40, extra: (a, n) =>
                    {
                        ref var e = ref LayoutStyleTable.Edit(a, n);
                        e.Position = PositionType.Absolute;
                        e.InsetLeft = LayoutLength.Px(0);
                        e.InsetRight = LayoutLength.Px(0);
                        e.InsetTop = LayoutLength.Px(60);
                        e.MaxWidth = LayoutLength.Px(120);
                        e.AutoMargins = AutoMarginEdges.Horizontal;
                    }, expected: Rect(140, 60, 120, 40))
                ]
            }));

        // 14. position: fixed ignores nested relative & absolute ancestors and anchors to viewport
        data.Add(new LayoutFixtureCase(
            "Fixed_01_AnchorsToViewportIgnoringPositionedAncestors",
            800f, 600f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Padding = EdgeInsets.All(40f),
                Children =
                [
                    new LayoutFixtureNode
                    {
                        Name = "RelativePanel",
                        Width = 200f,
                        Height = 150f,
                        ConfigureExtra = (a, n) =>
                        {
                            ref var e = ref LayoutStyleTable.Edit(a, n);
                            e.Position = PositionType.Relative;
                            e.InsetLeft = LayoutLength.Px(20);
                            e.InsetTop = LayoutLength.Px(10);
                        },
                        ExpectedBorderBox = Rect(60, 50, 200, 150),
                        Children =
                        [
                            new LayoutFixtureNode
                            {
                                Name = "AbsWrapper",
                                Width = 100f,
                                Height = 80f,
                                ConfigureExtra = (a, n) =>
                                {
                                    ref var e = ref LayoutStyleTable.Edit(a, n);
                                    e.Position = PositionType.Absolute;
                                    e.InsetLeft = LayoutLength.Px(10);
                                    e.InsetTop = LayoutLength.Px(10);
                                },
                                ExpectedBorderBox = Rect(70, 60, 100, 80),
                                Children =
                                [
                                    Box("FixedFab", w: 56, h: 56, extra: (a, n) =>
                                    {
                                        ref var e = ref LayoutStyleTable.Edit(a, n);
                                        e.Position = PositionType.Fixed;
                                        e.InsetRight = LayoutLength.Px(16);
                                        e.InsetBottom = LayoutLength.Px(16);
                                    }, expected: Rect(728, 528, 56, 56))
                                ]
                            }
                        ]
                    }
                ]
            }));

        // 15. position: fixed full-viewport backdrop (inset: 0) with centered dialog child
        data.Add(new LayoutFixtureCase(
            "Fixed_02_FullViewportBackdropAndCenteredDialog",
            640f, 480f,
            new LayoutFixtureNode
            {
                Name = "Root",
                Tag = ElementTag.Root,
                Padding = EdgeInsets.All(24f),
                Children =
                [
                    new LayoutFixtureNode
                    {
                        Name = "TriggerCard",
                        Width = 160f,
                        Height = 80f,
                        ConfigureExtra = (a, n) => LayoutStyleTable.Edit(a, n).Position = PositionType.Relative,
                        Children =
                        [
                            new LayoutFixtureNode
                            {
                                Name = "Backdrop",
                                JustifyContent = (byte)JustifyContent.Center,
                                AlignItems = (byte)AlignItems.Center,
                                ConfigureExtra = (a, n) =>
                                {
                                    ref var e = ref LayoutStyleTable.Edit(a, n);
                                    e.Position = PositionType.Fixed;
                                    e.SetInset(LayoutLength.Px(0));
                                },
                                ExpectedBorderBox = Rect(0, 0, 640, 480),
                                Children =
                                [
                                    Box("Dialog", w: 320, h: 180, expected: Rect(160, 150, 320, 180))
                                ]
                            }
                        ]
                    }
                ]
            }));

        return data;
    }

    [Theory]
    [MemberData(nameof(PositioningFixtures))]
    public void PositioningFixtures_MatchW3cSpecGeometry(LayoutFixtureCase fixture)
    {
        LayoutFixtureRunner.RunAndAssert(fixture);
    }

    [Fact]
    public void StackingHitTest_OrdersNegativeStaticPositionedAndPositiveZIndexWithDomTieBreak()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();

        var root = arena.CreateNode(ElementTag.Root, "Root");
        LayoutStyleTable.Edit(arena, root).Position = PositionType.Relative;

        NodeId MakeLayer(string name, PositionType pos, int? zIndex)
        {
            var n = arena.CreateNode(ElementTag.Div, name);
            arena.GetLayoutSpec(n) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 100f };
            ref var ext = ref LayoutStyleTable.Edit(arena, n);
            ext.Position = pos;
            if (pos != PositionType.Static)
            {
                ext.InsetLeft = LayoutLength.Px(0);
                ext.InsetTop = LayoutLength.Px(0);
            }
            if (zIndex.HasValue)
            {
                ext.SetZIndex(zIndex.Value);
            }
            arena.AppendChild(root, n);
            return n;
        }

        // Deliberately insert out of z-order to prove sorting & tie-breaking.
        var posHighFirst = MakeLayer("PosHighFirst", PositionType.Absolute, zIndex: 10);
        var negLayer = MakeLayer("NegLayer", PositionType.Absolute, zIndex: -1);
        var staticLayer = MakeLayer("StaticLayer", PositionType.Static, zIndex: null);
        var posAuto = MakeLayer("PosAuto", PositionType.Absolute, zIndex: null);
        var posZero = MakeLayer("PosZero", PositionType.Absolute, zIndex: 0);
        var posLow = MakeLayer("PosLow", PositionType.Absolute, zIndex: 2);
        var posHighSecond = MakeLayer("PosHighSecond", PositionType.Absolute, zIndex: 10);

        engine.ComputeLayout(arena, root, 200f, 200f);

        // Expected back-to-front CSS 2.2 Appendix E paint order:
        // Root -> Neg(-1) -> Static -> PosAuto(auto) -> PosZero(0) -> PosLow(2) -> PosHighFirst(10) -> PosHighSecond(10)
        var paintOrder = new List<NodeId>();
        LayoutStacking.CollectPaintOrder(arena, root, paintOrder);
        Assert.Equal([root, negLayer, staticLayer, posAuto, posZero, posLow, posHighFirst, posHighSecond], paintOrder);

        // Topmost hit at (50, 50) must be PosHighSecond
        Assert.Equal(posHighSecond, LayoutStacking.HitTest(arena, root, 50f, 50f));
        Assert.Equal(posHighSecond, engine.HitTest(arena, root, 50f, 50f));

        // HitTestAll returns exact reverse paint order
        var hitStack = new List<NodeId>();
        LayoutStacking.HitTestAll(arena, root, 50f, 50f, hitStack);
        Assert.Equal([posHighSecond, posHighFirst, posLow, posZero, posAuto, staticLayer, negLayer, root], hitStack);

        // Outside all children but inside root -> hits root
        Assert.Equal(root, LayoutStacking.HitTest(arena, root, 150f, 150f));
        // Outside root -> None
        Assert.Equal(NodeId.None, LayoutStacking.HitTest(arena, root, 250f, 250f));
    }

    [Fact]
    public void StackingHitTest_NestedStackingContextTrapsChildZIndex_WhileAutoZIndexDoesNot()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();

        var root = arena.CreateNode(ElementTag.Root, "Root");
        LayoutStyleTable.Edit(arena, root).Position = PositionType.Relative;

        // Case 1: Both A (z=1) and B (z=2) establish stacking contexts.
        // A_Child has z=9999, B_Child has z=1 -> B_Child MUST win because A's context (z=1) is below B's context (z=2)!
        var parentA = arena.CreateNode(ElementTag.Div, "ParentA");
        arena.GetLayoutSpec(parentA) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 120f, Height = 120f };
        ref var extA = ref LayoutStyleTable.Edit(arena, parentA);
        extA.Position = PositionType.Absolute;
        extA.InsetLeft = LayoutLength.Px(0);
        extA.InsetTop = LayoutLength.Px(0);
        extA.SetZIndex(1);
        arena.AppendChild(root, parentA);

        var childA = arena.CreateNode(ElementTag.Div, "ChildA_Z9999");
        arena.GetLayoutSpec(childA) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 100f };
        ref var extChildA = ref LayoutStyleTable.Edit(arena, childA);
        extChildA.Position = PositionType.Absolute;
        extChildA.InsetLeft = LayoutLength.Px(0);
        extChildA.InsetTop = LayoutLength.Px(0);
        extChildA.SetZIndex(9999);
        arena.AppendChild(parentA, childA);

        var parentB = arena.CreateNode(ElementTag.Div, "ParentB");
        arena.GetLayoutSpec(parentB) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 120f, Height = 120f };
        ref var extB = ref LayoutStyleTable.Edit(arena, parentB);
        extB.Position = PositionType.Absolute;
        extB.InsetLeft = LayoutLength.Px(0);
        extB.InsetTop = LayoutLength.Px(0);
        extB.SetZIndex(2);
        arena.AppendChild(root, parentB);

        var childB = arena.CreateNode(ElementTag.Div, "ChildB_Z1");
        arena.GetLayoutSpec(childB) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 100f };
        ref var extChildB = ref LayoutStyleTable.Edit(arena, childB);
        extChildB.Position = PositionType.Absolute;
        extChildB.InsetLeft = LayoutLength.Px(0);
        extChildB.InsetTop = LayoutLength.Px(0);
        extChildB.SetZIndex(1);
        arena.AppendChild(parentB, childB);

        engine.ComputeLayout(arena, root, 200f, 200f);

        Assert.True(LayoutStacking.CreatesStackingContext(arena, parentA));
        Assert.True(LayoutStacking.CreatesStackingContext(arena, parentB));
        Assert.Equal(childB, LayoutStacking.HitTest(arena, root, 50f, 50f));

        // Case 2: Change ParentA to z-index: auto (HasZIndex = false) -> ParentA no longer traps ChildA!
        // ChildA (z=9999) now competes directly in Root's stacking context against ParentB (z=2) -> ChildA MUST win!
        LayoutStyleTable.Edit(arena, parentA).HasZIndex = false;
        Assert.False(LayoutStacking.CreatesStackingContext(arena, parentA));
        Assert.Equal(childA, LayoutStacking.HitTest(arena, root, 50f, 50f));
    }

    [Fact]
    public void StackingHitTest_PositionedAutoBeatsLaterStaticSibling_AndHitsOverflowingAbsoluteAndFixed()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();

        var root = arena.CreateNode(ElementTag.Root, "Root");

        // First sibling is position: relative (z-index: auto) shifted down by +30 so it overlaps Second (static).
        var firstRel = arena.CreateNode(ElementTag.Div, "FirstRelative");
        arena.GetLayoutSpec(firstRel) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 50f };
        ref var extFirst = ref LayoutStyleTable.Edit(arena, firstRel);
        extFirst.Position = PositionType.Relative;
        extFirst.InsetTop = LayoutLength.Px(30);
        arena.AppendChild(root, firstRel);

        var firstRelStaticChild = arena.CreateNode(ElementTag.Div, "FirstRelStaticChild");
        arena.GetLayoutSpec(firstRelStaticChild) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 60f, Height = 40f };
        arena.AppendChild(firstRel, firstRelStaticChild);

        // Overflowing absolute badge positioned OUTSIDE FirstRelative's 100x50 box (at X=140, Y=30..70)
        var overflowBadge = arena.CreateNode(ElementTag.Div, "OverflowBadge");
        arena.GetLayoutSpec(overflowBadge) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 40f, Height = 40f };
        ref var extBadge = ref LayoutStyleTable.Edit(arena, overflowBadge);
        extBadge.Position = PositionType.Absolute;
        extBadge.InsetLeft = LayoutLength.Px(140);
        extBadge.InsetTop = LayoutLength.Px(0);
        arena.AppendChild(firstRel, overflowBadge);

        // Fixed toast nested inside FirstRelative, anchored to bottom-right of viewport (370..490, 350..390)
        var fixedToast = arena.CreateNode(ElementTag.Div, "FixedToast");
        arena.GetLayoutSpec(fixedToast) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 120f, Height = 40f };
        ref var extToast = ref LayoutStyleTable.Edit(arena, fixedToast);
        extToast.Position = PositionType.Fixed;
        extToast.InsetRight = LayoutLength.Px(10);
        extToast.InsetBottom = LayoutLength.Px(10);
        arena.AppendChild(firstRel, fixedToast);

        // Second sibling is static at Y=50..100 (overlapped by FirstRelative at Y=50..80)
        var secondStatic = arena.CreateNode(ElementTag.Div, "SecondStatic");
        arena.GetLayoutSpec(secondStatic) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 50f };
        arena.AppendChild(root, secondStatic);

        engine.ComputeLayout(arena, root, 500f, 400f);

        // Overlap zone (20, 60): FirstRelStaticChild (inside FirstRelative Layer 4) beats SecondStatic (Layer 3)
        Assert.Equal(firstRelStaticChild, LayoutStacking.HitTest(arena, root, 20f, 60f));
        // Overlap zone (80, 60): FirstRelative (Layer 4) beats SecondStatic (Layer 3)
        Assert.Equal(firstRel, LayoutStacking.HitTest(arena, root, 80f, 60f));
        // Non-overlapped bottom of SecondStatic (50, 90): hits SecondStatic
        Assert.Equal(secondStatic, LayoutStacking.HitTest(arena, root, 50f, 90f));
        // Overflowing absolute badge outside FirstRelative's BorderBox (155, 45): MUST hit OverflowBadge
        Assert.Equal(overflowBadge, LayoutStacking.HitTest(arena, root, 155f, 45f));
        // Fixed toast anchored to viewport far outside FirstRelative's BorderBox (430, 370): MUST hit FixedToast
        Assert.Equal(fixedToast, LayoutStacking.HitTest(arena, root, 430f, 370f));
    }

    [Fact]
    public void StackingHitTest_RespectsFlexOrderAndRelayoutBoundaryPositionedModal()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine(DeterministicGridTextMeasurer.Instance);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        arena.GetLayoutSpec(root) = new NodeLayoutSpec { IsFlexRow = true };
        LayoutStyleTable.Edit(arena, root).Position = PositionType.Relative;

        // First DOM child has order=2 (paints AFTER Second which has order=1).
        // Shift Second right by +60 via position: relative so they overlap at X=60..100.
        var firstHighOrder = arena.CreateNode(ElementTag.Div, "Order2");
        arena.GetLayoutSpec(firstHighOrder) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 80f, Height = 50f };
        ref var ext1 = ref LayoutStyleTable.Edit(arena, firstHighOrder);
        ext1.Order = 2;
        ext1.Position = PositionType.Relative;
        arena.AppendChild(root, firstHighOrder);

        var secondLowOrder = arena.CreateNode(ElementTag.Div, "Order1");
        arena.GetLayoutSpec(secondLowOrder) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 80f, Height = 50f };
        ref var ext2 = ref LayoutStyleTable.Edit(arena, secondLowOrder);
        ext2.Order = 1;
        ext2.Position = PositionType.Relative;
        ext2.InsetLeft = LayoutLength.Px(40);
        arena.AppendChild(root, secondLowOrder);

        // Absolute RelayoutBoundary modal
        var modal = arena.CreateNode(ElementTag.Div, "ModalBoundary");
        arena.SetBoundaries(modal, NodeBoundaryFlags.RelayoutBoundary);
        arena.GetLayoutSpec(modal) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 200f, Height = 120f, Padding = EdgeInsets.All(10f) };
        ref var extModal = ref LayoutStyleTable.Edit(arena, modal);
        extModal.Position = PositionType.Absolute;
        extModal.InsetLeft = LayoutLength.Px(200);
        extModal.InsetTop = LayoutLength.Px(100);
        extModal.SetZIndex(50);
        arena.AppendChild(root, modal);

        var modalText = arena.CreateNode(ElementTag.Text, "ModalText");
        arena.SetText(modalText, "Init");
        arena.AppendChild(modal, modalText);

        engine.ComputeLayout(arena, root, 500f, 400f);

        // Order1 sits at X=40..120, Order2 sits at X=80..160 -> overlap at X=100 -> Order2 paints on top of Order1!
        Assert.Equal(firstHighOrder, LayoutStacking.HitTest(arena, root, 100f, 25f));

        // Internal update inside absolute RelayoutBoundary lays out ONLY ModalBoundary + ModalText (0 outside nodes!)
        arena.SetText(modalText, "Updated Modal Message");
        var inc = engine.ComputeLayout(arena, root, 500f, 400f);
        Assert.Equal(2, inc.NodesLaidOut);
        Assert.Equal(1, engine.LastPassCacheStats.RelayoutBoundaryCutoffs);

        // Moving the modal's own inset escapes the boundary and updates its BorderBox cleanly
        LayoutStyleTable.Edit(arena, modal).InsetLeft = LayoutLength.Px(260);
        engine.ComputeLayout(arena, root, 500f, 400f);
        Assert.Equal(260f, arena.GetBoxModel(modal).BorderBox.X);
        Assert.Equal(modal, LayoutStacking.HitTest(arena, root, 440f, 200f));
    }

    [Fact]
    public void RelayoutBoundary_PositionedInsetStretchAndAutoClear_EscapeCutoffCorrectly()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine(DeterministicGridTextMeasurer.Instance);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        arena.GetLayoutSpec(root) = new NodeLayoutSpec
        {
            IsFlexRow = true,
            JustifyContent = (byte)JustifyContent.Center,
            AlignItems = (byte)AlignItems.Center
        };
        LayoutStyleTable.Edit(arena, root).Position = PositionType.Relative;

        // 1. Stretched-inset absolute RelayoutBoundary (auto width/height driven by all 4 insets)
        var drawer = arena.CreateNode(ElementTag.Div, "StretchedDrawer");
        arena.SetBoundaries(drawer, NodeBoundaryFlags.RelayoutBoundary);
        ref var extDrawer = ref LayoutStyleTable.Edit(arena, drawer);
        extDrawer.Position = PositionType.Absolute;
        extDrawer.SetInset(LayoutLength.Px(20)); // (20, 20, 460, 360) in 500x400
        arena.AppendChild(root, drawer);

        var drawerText = arena.CreateNode(ElementTag.Text, "DrawerText");
        arena.SetText(drawerText, "Drawer Init");
        arena.AppendChild(drawer, drawerText);

        // 2. Fixed-size absolute RelayoutBoundary whose insets will be cleared to Auto
        var floating = arena.CreateNode(ElementTag.Div, "FloatingCard");
        arena.SetBoundaries(floating, NodeBoundaryFlags.RelayoutBoundary);
        arena.GetLayoutSpec(floating) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 60f };
        ref var extFloat = ref LayoutStyleTable.Edit(arena, floating);
        extFloat.Position = PositionType.Absolute;
        extFloat.InsetLeft = LayoutLength.Px(10);
        extFloat.InsetTop = LayoutLength.Px(15);
        arena.AppendChild(root, floating);

        // Initial layout
        engine.ComputeLayout(arena, root, 500f, 400f);
        Assert.Equal(new LayoutRect(20, 20, 460, 360), arena.GetBoxModel(drawer).BorderBox);
        Assert.Equal(new LayoutRect(10, 15, 100, 60), arena.GetBoxModel(floating).BorderBox);

        // Internal text mutation inside stretched drawer MUST still cut off (0 outside nodes laid out!)
        arena.SetText(drawerText, "Updated Drawer Copy");
        var inc = engine.ComputeLayout(arena, root, 500f, 400f);
        Assert.Equal(2, inc.NodesLaidOut);
        Assert.Equal(1, engine.LastPassCacheStats.RelayoutBoundaryCutoffs);
        Assert.Equal(new LayoutRect(20, 20, 460, 360), arena.GetBoxModel(drawer).BorderBox);

        // Regression 1: mutating InsetRight & InsetBottom on stretched RelayoutBoundary MUST escape cutoff and resize!
        ref var editDrawer = ref LayoutStyleTable.Edit(arena, drawer);
        editDrawer.InsetRight = LayoutLength.Px(80);
        editDrawer.InsetBottom = LayoutLength.Px(60);
        engine.ComputeLayout(arena, root, 500f, 400f);
        Assert.Equal(new LayoutRect(20, 20, 400, 320), arena.GetBoxModel(drawer).BorderBox);

        // Regression 2: clearing InsetLeft & InsetTop to Auto MUST escape cutoff and fall back to flex static center!
        ref var editFloat = ref LayoutStyleTable.Edit(arena, floating);
        editFloat.InsetLeft = LayoutLength.Auto;
        editFloat.InsetTop = LayoutLength.Auto;
        engine.ComputeLayout(arena, root, 500f, 400f);
        // Root is 500x400 centered -> FloatingCard (100x60) static position is (200, 170)
        Assert.Equal(new LayoutRect(200, 170, 100, 60), arena.GetBoxModel(floating).BorderBox);

        // Regression 3: clearing InsetRight to Auto on stretched drawer transitions from stretched width to shrink-to-fit!
        LayoutStyleTable.Edit(arena, drawer).InsetRight = LayoutLength.Auto;
        engine.ComputeLayout(arena, root, 500f, 400f);
        // "Updated Drawer Copy" = 19 chars * 10px = 190px shrink-to-fit width (no longer 400px!)
        Assert.Equal(190f, arena.GetBoxModel(drawer).BorderBox.Width);
        Assert.Equal(320f, arena.GetBoxModel(drawer).BorderBox.Height);
    }
}

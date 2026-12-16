using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class StyleSelectorTests
{
    public static IEnumerable<object[]> SelectorMatchCases()
    {
        // selector, targetNodeKey, expectedMatch, expectedId, expectedClassLike, expectedType
        yield return new object[] { ".card", "card", true, 0, 1, 0 };
        yield return new object[] { ".card", "title", false, 0, 1, 0 };
        yield return new object[] { ".btn.primary", "primaryBtn", true, 0, 2, 0 };
        yield return new object[] { ".btn.primary.large", "primaryBtn", true, 0, 3, 0 };
        yield return new object[] { ".btn.primary.missing", "primaryBtn", false, 0, 3, 0 };

        // Descendant combinator (' ') matches direct child AND deep descendant, NOT self-compound
        yield return new object[] { ".card .title", "title", true, 0, 2, 0 };
        yield return new object[] { ".card .title", "deepTitle", true, 0, 2, 0 };
        yield return new object[] { ".card .title", "card", false, 0, 2, 0 };
        yield return new object[] { ".card .title", "outsideTitle", false, 0, 2, 0 };

        // Child combinator ('>') matches ONLY direct child, NOT grandchild
        yield return new object[] { ".card > .title", "title", true, 0, 2, 0 };
        yield return new object[] { ".card > .title", "deepTitle", false, 0, 2, 0 };
        yield return new object[] { ".card > .body > .title", "deepTitle", true, 0, 3, 0 };

        // Multi pseudo-classes (all 6 required states)
        yield return new object[] { ".btn:hover", "primaryBtn", true, 0, 2, 0 };
        yield return new object[] { ".btn:hover:active", "primaryBtn", true, 0, 3, 0 };
        yield return new object[] { ".btn:hover:active:focus", "primaryBtn", false, 0, 4, 0 };
        yield return new object[] { ".input:focus:focus-visible", "focusInput", true, 0, 3, 0 };
        yield return new object[] { ".toggle:checked:disabled", "checkedDisabledToggle", true, 0, 3, 0 };
        yield return new object[] { ".toggle:checked:hover", "checkedDisabledToggle", false, 0, 3, 0 };

        // Ancestor pseudo-class combinators
        yield return new object[] { ".card:hover .title", "title", true, 0, 3, 0 };
        yield return new object[] { ".card:active .title", "title", false, 0, 3, 0 };
        yield return new object[] { ".card:hover > .body > .title", "deepTitle", true, 0, 4, 0 };

        // [data-*] attribute selectors (all match kinds)
        yield return new object[] { "[data-open]", "card", true, 0, 1, 0 };
        yield return new object[] { "[data-missing]", "card", false, 0, 1, 0 };
        yield return new object[] { ".card[data-variant=\"danger\"]", "card", true, 0, 2, 0 };
        yield return new object[] { ".card[data-variant='danger']", "card", true, 0, 2, 0 };
        yield return new object[] { ".card[data-variant=danger]", "card", true, 0, 2, 0 };
        yield return new object[] { ".card[data-variant=\"info\"]", "card", false, 0, 2, 0 };
        yield return new object[] { "[data-role^=\"nav\"]", "card", true, 0, 1, 0 };
        yield return new object[] { "[data-role^=\"side\"]", "card", false, 0, 1, 0 };
        yield return new object[] { "[data-file$=\".png\"]", "card", true, 0, 1, 0 };
        yield return new object[] { "[data-file$=\".jpg\"]", "card", false, 0, 1, 0 };
        yield return new object[] { "[data-tags*=\"urgent\"]", "card", true, 0, 1, 0 };
        yield return new object[] { "[data-tags~=\"beta\"]", "card", true, 0, 1, 0 };
        yield return new object[] { "[data-tags~=\"bet\"]", "card", false, 0, 1, 0 };
        yield return new object[] { "[data-lang|=\"en\"]", "card", true, 0, 1, 0 };
        yield return new object[] { "[data-lang|=\"zh\"]", "card", false, 0, 1, 0 };
        yield return new object[] { ".card[data-variant=\"danger\"] > .title", "title", true, 0, 3, 0 };

        // Type + class + pseudo + universal
        yield return new object[] { "button.btn.primary:hover:active", "primaryBtn", true, 0, 4, 1 };
        yield return new object[] { "div.btn.primary:hover:active", "primaryBtn", false, 0, 4, 1 };
        yield return new object[] { "*", "outsideTitle", true, 0, 0, 0 };
    }

    [Theory]
    [MemberData(nameof(SelectorMatchCases))]
    public void StyleSelector_Matches_AndComputesSpecificity_TableDriven(
        string selectorText,
        string targetKey,
        bool expectedMatch,
        int expectedId,
        int expectedClassLike,
        int expectedType)
    {
        var (arena, nodes) = BuildSelectorFixture();
        var selector = StyleSelector.Parse(selectorText);

        Assert.Equal(
            SelectorSpecificity.FromCounts(expectedId, expectedClassLike, expectedType),
            selector.Specificity);
        Assert.Equal(expectedMatch, selector.Matches(arena, nodes[targetKey]));
    }

    [Fact]
    public void DescendantAndChildMixedCombinators_BacktrackCorrectly()
    {
        // Tree: a > b1 > x > b2 > c
        // Selector '.a > .b .c' must match c via outer b1 (child of a), even though inner b2's parent is x!
        var arena = new NodeArena();
        var a = arena.CreateNode(ElementTag.Div, "a");
        var b1 = arena.CreateNode(ElementTag.Div, "b1");
        var x = arena.CreateNode(ElementTag.Div, "x");
        var b2 = arena.CreateNode(ElementTag.Div, "b2");
        var c = arena.CreateNode(ElementTag.Div, "c");

        arena.AppendChild(a, b1);
        arena.AppendChild(b1, x);
        arena.AppendChild(x, b2);
        arena.AppendChild(b2, c);

        arena.ToggleClass(a, CssAtomRegistry.Intern("m203-a"), true);
        arena.ToggleClass(b1, CssAtomRegistry.Intern("m203-b"), true);
        arena.ToggleClass(x, CssAtomRegistry.Intern("m203-x"), true);
        arena.ToggleClass(b2, CssAtomRegistry.Intern("m203-b"), true);
        arena.ToggleClass(c, CssAtomRegistry.Intern("m203-c"), true);

        var sel = StyleSelector.Parse(".m203-a > .m203-b .m203-c");
        Assert.True(sel.Matches(arena, c));

        // Removing .m203-a from 'a' must stop matching
        arena.ToggleClass(a, CssAtomRegistry.Intern("m203-a"), false);
        Assert.False(sel.Matches(arena, c));
    }

    [Fact]
    public void ApplyStyleTree_OrdersComplexSelectorsBySpecificityThenSourceOrder()
    {
        var arena = new NodeArena();
        var card = arena.CreateNode(ElementTag.Div, "Card");
        var btn = arena.CreateNode(ElementTag.Button, "Btn");
        arena.AppendChild(card, btn);

        arena.ToggleClass(card, CssAtomRegistry.Intern("m203-card"), true);
        arena.ToggleClass(btn, CssAtomRegistry.Intern("m203-btn"), true);
        arena.ToggleClass(btn, CssAtomRegistry.Intern("m203-primary"), true);
        arena.SetStateFlag(btn, ElementStateFlags.Hover | ElementStateFlags.FocusVisible, true);
        StyleResolver.SetDataAttribute(arena, btn, "data-size", "lg");

        var cUniversal = ColorRgba.FromHex("#101010");
        var cTag = ColorRgba.FromHex("#202020");
        var cClass = ColorRgba.FromHex("#303030");
        var cTagClass = ColorRgba.FromHex("#404040");
        var cDescendant = ColorRgba.FromHex("#505050");
        var cChildTieWin = ColorRgba.FromHex("#606060");
        var cAttrAndPseudo = ColorRgba.FromHex("#707070");

        var builder = new StyleSheetBuilder(scopeId: 0);
        // Deliberately scrambled declaration order so specificity must beat order
        builder.Rule("button.m203-btn[data-size=\"lg\"]:hover:focus-visible").Background(cAttrAndPseudo); // (0,4,1)
        builder.Rule(".m203-card .m203-btn").Color(cDescendant);                                           // (0,2,0) order 1
        builder.Rule(".m203-card > .m203-btn").Color(cChildTieWin);                                        // (0,2,0) order 2 (wins tie!)
        builder.Rule("button.m203-btn").BorderRadius(6f).Background(cTagClass);                            // (0,1,1)
        builder.Rule(".m203-btn").Background(cClass).BorderRadius(2f);                                     // (0,1,0)
        builder.Rule("button").Background(cTag);                                                           // (0,0,1)
        builder.Rule("*").Background(cUniversal);                                                          // (0,0,0)
        var sheet = builder.Build();

        StyleResolver.ApplyStyleTree(arena, card, sheet);

        Assert.Equal(cAttrAndPseudo.Packed, arena.GetVisualStyle(btn).BackgroundRgba);
        Assert.Equal(cChildTieWin.Packed, arena.GetVisualStyle(btn).TextColorRgba);
        Assert.Equal(6f, arena.GetVisualStyle(btn).BorderRadius);
    }

    [Fact]
    public void BitmaskFastPath_DoesNotFalseMatch_OnMod64ClassOrAttributeCollisions()
    {
        var arena = new NodeArena();
        var node = arena.CreateNode(ElementTag.Div, "Node");

        // Intern 70 distinct class names and 70 distinct data-* names so mod-64 bit positions MUST collide
        var classAtoms = new ushort[70];
        var attrNames = new string[70];
        for (var i = 0; i < 70; i++)
        {
            classAtoms[i] = CssAtomRegistry.Intern($"m203-collide-cls-{i}");
            attrNames[i] = $"data-m203-collide-{i}";
            _ = StyleSelector.InternAttributeName(attrNames[i]);
        }

        // Find two distinct class atoms sharing the same (atom & 63) bit
        ushort clsA = 0, clsB = 0;
        for (var i = 0; i < classAtoms.Length && clsB == 0; i++)
        {
            for (var j = i + 1; j < classAtoms.Length; j++)
            {
                if ((classAtoms[i] & 63) == (classAtoms[j] & 63))
                {
                    clsA = classAtoms[i];
                    clsB = classAtoms[j];
                    break;
                }
            }
        }
        Assert.NotEqual((ushort)0, clsB);

        // Find two distinct data attribute atoms sharing the same (atom & 63) bit
        string? attrA = null, attrB = null;
        for (var i = 0; i < attrNames.Length && attrB is null; i++)
        {
            var atomI = StyleSelector.InternAttributeName(attrNames[i]);
            for (var j = i + 1; j < attrNames.Length; j++)
            {
                var atomJ = StyleSelector.InternAttributeName(attrNames[j]);
                if ((atomI & 63) == (atomJ & 63))
                {
                    attrA = attrNames[i];
                    attrB = attrNames[j];
                    break;
                }
            }
        }
        Assert.NotNull(attrB);

        arena.ToggleClass(node, clsA, true);
        StyleResolver.SetDataAttribute(arena, node, attrA!, "1");

        var selClsA = StyleSelector.ForClass(clsA);
        var selClsB = StyleSelector.ForClass(clsB);
        Assert.Equal(selClsA.Subject.RequiredClassMask, selClsB.Subject.RequiredClassMask);
        Assert.True(selClsA.Matches(arena, node));
        Assert.False(selClsB.Matches(arena, node));

        var selAttrA = StyleSelector.Parse($"[{attrA}]");
        var selAttrB = StyleSelector.Parse($"[{attrB}]");
        Assert.Equal(selAttrA.Subject.RequiredAttributeMask, selAttrB.Subject.RequiredAttributeMask);
        Assert.True(selAttrA.Matches(arena, node));
        Assert.False(selAttrB.Matches(arena, node));
    }

    [Fact]
    public void ApplyStyleTree_OnNestedSubtree_SeedsAncestorBloomFromAboveSubtreeRoot()
    {
        var arena = new NodeArena();
        var outer = arena.CreateNode(ElementTag.Div, "Outer");
        var subRoot = arena.CreateNode(ElementTag.Div, "SubRoot");
        var leaf = arena.CreateNode(ElementTag.Text, "Leaf");
        arena.AppendChild(outer, subRoot);
        arena.AppendChild(subRoot, leaf);

        arena.ToggleClass(outer, CssAtomRegistry.Intern("m203-dark-shell"), true);
        StyleResolver.SetDataAttribute(arena, outer, "data-mode", "night");
        arena.SetStateFlag(outer, ElementStateFlags.Hover, true);
        arena.ToggleClass(leaf, CssAtomRegistry.Intern("m203-leaf"), true);

        var accent = ColorRgba.FromHex("#722ED1");
        var builder = new StyleSheetBuilder(scopeId: 0);
        builder.Rule(".m203-dark-shell[data-mode=\"night\"]:hover .m203-leaf").Color(accent);
        var sheet = builder.Build();

        // Start ApplyStyleTree BELOW 'outer' — ancestor Bloom must still see 'outer'!
        StyleResolver.ApplyStyleTree(arena, subRoot, sheet);

        Assert.Equal(accent.Packed, arena.GetVisualStyle(leaf).TextColorRgba);
    }

    [Fact]
    public void DataAttributes_SetUpdateRemove_AndSlotRecycling_WorkCleanly()
    {
        var arena = new NodeArena();
        var node = arena.CreateNode(ElementTag.Div, "DataNode");

        Assert.False(StyleResolver.HasDataAttribute(arena, node, "variant"));
        Assert.Null(StyleResolver.GetDataAttribute(arena, node, "data-variant"));

        StyleResolver.SetDataAttribute(arena, node, "variant", "primary");
        Assert.True(StyleResolver.HasDataAttribute(arena, node, "data-variant"));
        Assert.Equal("primary", StyleResolver.GetDataAttribute(arena, node, "DATA-VARIANT"));

        StyleResolver.RemoveDataAttribute(arena, node, "data-variant");
        Assert.False(StyleResolver.HasDataAttribute(arena, node, "variant"));

        // Slot recycling must not leak old data attributes
        StyleResolver.SetDataAttribute(arena, node, "data-sticky", "yes");
        var oldIndex = node.Index;
        arena.DestroySubtree(node);
        var recycled = arena.CreateNode(ElementTag.Div, "Recycled");
        Assert.Equal(oldIndex, recycled.Index);
        Assert.False(StyleResolver.HasDataAttribute(arena, recycled, "data-sticky"));
    }

    [Fact]
    public void CompiledWowUiComponent_HandlesDescendantChildCompoundMultiPseudoAndDataSelectorsEndToEnd()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var config = new ConfigProvider();

        var root = arena.CreateNode(ElementTag.Root, "Root");
        using var panel = new SelectorDemoPanel();
        panel.Mount(arena, root);
        scheduler.FlushFrame();
        panel.ApplyTheme(arena, config.Theme.Value, config.StyleCache);

        // Locate nodes inside SelectorDemoPanel:
        // panelRoot (.panel.title) -> [0] directTitle (.direct-item.title), [1] nestedBox (.nested-box) -> [0] nestedTitle, [1] chipButton
        var panelRoot = panel.RootNode;
        var directTitle = arena.GetTopology(panelRoot).FirstChild;
        var nestedBox = arena.GetTopology(directTitle).NextSibling;
        var nestedTitle = arena.GetTopology(nestedBox).FirstChild;
        var chipBtn = arena.GetTopology(nestedTitle).NextSibling;

        // 1. Descendant '.panel .title' MUST NOT wrongly match panelRoot (which has BOTH classes 'panel' and 'title' on itself!)
        Assert.Equal(ColorRgba.FromHex("#111111").Packed, arena.GetVisualStyle(panelRoot).TextColorRgba);
        //    Descendant '.panel .title' (0,2,0) DOES match both directTitle and nestedTitle, beating later '.title' (0,1,0)
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena.GetVisualStyle(directTitle).TextColorRgba);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena.GetVisualStyle(nestedTitle).TextColorRgba);

        // 2. Child '.panel > .direct-item' matches ONLY directTitle (22px), NOT nestedTitle (14px)!
        Assert.Equal(22f, arena.GetVisualStyle(directTitle).FontSize);
        Assert.Equal(14f, arena.GetVisualStyle(nestedTitle).FontSize);

        // 3. 3-class compound '.chip.primary.solid' + '[data-size="lg"][data-flags~="beta"]'
        Assert.Equal(ColorRgba.FromHex("#52C41A").Packed, arena.GetVisualStyle(chipBtn).BackgroundRgba);
        Assert.Equal(10f, arena.GetVisualStyle(chipBtn).BorderRadius);

        // 4. Multi pseudo-classes ':hover:active', ':focus:focus-visible', ':disabled:checked'
        arena.SetStateFlag(chipBtn, ElementStateFlags.Hover, true);
        StyleResolver.ApplyStyleSheet(arena, chipBtn, panel.ActiveStyleSheet!);
        Assert.Equal(ColorRgba.FromHex("#52C41A").Packed, arena.GetVisualStyle(chipBtn).BackgroundRgba); // hover alone not enough

        arena.SetStateFlag(chipBtn, ElementStateFlags.Active, true);
        StyleResolver.ApplyStyleSheet(arena, chipBtn, panel.ActiveStyleSheet!);
        Assert.Equal(ColorRgba.FromHex("#0958D9").Packed, arena.GetVisualStyle(chipBtn).BackgroundRgba);

        arena.SetStateFlag(chipBtn, ElementStateFlags.Focus | ElementStateFlags.FocusVisible, true);
        StyleResolver.ApplyStyleSheet(arena, chipBtn, panel.ActiveStyleSheet!);
        Assert.Equal(ColorRgba.FromHex("#FAAD14").Packed, arena.GetVisualStyle(chipBtn).BorderColorRgba);

        arena.SetStateFlag(chipBtn, ElementStateFlags.Disabled | ElementStateFlags.Checked, true);
        StyleResolver.ApplyStyleSheet(arena, chipBtn, panel.ActiveStyleSheet!);
        Assert.Equal(0.4f, arena.GetVisualStyle(chipBtn).Opacity);

        // 5. Reactive data-variant={Variant.Value} matches '.panel[data-variant="danger"]'
        panel.Variant.Value = "danger";
        scheduler.FlushFrame();
        StyleResolver.ApplyStyleSheet(arena, panelRoot, panel.ActiveStyleSheet!);
        Assert.Equal(ColorRgba.FromHex("#FF4D4F").Packed, arena.GetVisualStyle(panelRoot).BackgroundRgba);

        // 6. Ancestor hover '.panel:hover .nested-box > .chip'
        arena.SetStateFlag(chipBtn, ElementStateFlags.Disabled | ElementStateFlags.Checked, false);
        arena.SetStateFlag(panelRoot, ElementStateFlags.Hover, true);
        StyleResolver.ApplyStyleTree(arena, panelRoot, panel.ActiveStyleSheet!);
        Assert.Equal(0.75f, arena.GetVisualStyle(chipBtn).Opacity);
    }

    private static (NodeArena Arena, Dictionary<string, NodeId> Nodes) BuildSelectorFixture()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var card = arena.CreateNode(ElementTag.Div, "Card");
        var title = arena.CreateNode(ElementTag.Text, "Title");
        var body = arena.CreateNode(ElementTag.Div, "Body");
        var deepTitle = arena.CreateNode(ElementTag.Text, "DeepTitle");
        var primaryBtn = arena.CreateNode(ElementTag.Button, "PrimaryBtn");
        var focusInput = arena.CreateNode(ElementTag.Input, "FocusInput");
        var checkedDisabledToggle = arena.CreateNode(ElementTag.Input, "Toggle");
        var outsideTitle = arena.CreateNode(ElementTag.Text, "OutsideTitle");

        arena.AppendChild(root, card);
        arena.AppendChild(root, outsideTitle);
        arena.AppendChild(card, title);
        arena.AppendChild(card, body);
        arena.AppendChild(body, deepTitle);
        arena.AppendChild(body, primaryBtn);
        arena.AppendChild(body, focusInput);
        arena.AppendChild(body, checkedDisabledToggle);

        var clsCard = CssAtomRegistry.Intern("card");
        var clsTitle = CssAtomRegistry.Intern("title");
        var clsBody = CssAtomRegistry.Intern("body");
        var clsBtn = CssAtomRegistry.Intern("btn");
        var clsPrimary = CssAtomRegistry.Intern("primary");
        var clsLarge = CssAtomRegistry.Intern("large");
        var clsInput = CssAtomRegistry.Intern("input");
        var clsToggle = CssAtomRegistry.Intern("toggle");

        // Give card BOTH 'card' and 'title' to prove '.card .title' requires an ancestor, not self-compound!
        arena.ToggleClass(card, clsCard, true);
        arena.ToggleClass(card, clsTitle, true);
        arena.SetStateFlag(card, ElementStateFlags.Hover, true);
        StyleResolver.SetDataAttribute(arena, card, "data-open", "");
        StyleResolver.SetDataAttribute(arena, card, "data-variant", "danger");
        StyleResolver.SetDataAttribute(arena, card, "data-role", "navigation");
        StyleResolver.SetDataAttribute(arena, card, "data-file", "icon.png");
        StyleResolver.SetDataAttribute(arena, card, "data-tags", "alpha urgent beta");
        StyleResolver.SetDataAttribute(arena, card, "data-lang", "en-US");

        arena.ToggleClass(title, clsTitle, true);
        arena.ToggleClass(body, clsBody, true);
        arena.ToggleClass(deepTitle, clsTitle, true);
        arena.ToggleClass(outsideTitle, clsTitle, true);

        arena.ToggleClass(primaryBtn, clsBtn, true);
        arena.ToggleClass(primaryBtn, clsPrimary, true);
        arena.ToggleClass(primaryBtn, clsLarge, true);
        arena.SetStateFlag(primaryBtn, ElementStateFlags.Hover | ElementStateFlags.Active, true);

        arena.ToggleClass(focusInput, clsInput, true);
        arena.SetStateFlag(focusInput, ElementStateFlags.Focus | ElementStateFlags.FocusVisible, true);

        arena.ToggleClass(checkedDisabledToggle, clsToggle, true);
        arena.SetStateFlag(checkedDisabledToggle, ElementStateFlags.Checked | ElementStateFlags.Disabled, true);

        var nodes = new Dictionary<string, NodeId>(StringComparer.Ordinal)
        {
            ["root"] = root,
            ["card"] = card,
            ["title"] = title,
            ["body"] = body,
            ["deepTitle"] = deepTitle,
            ["primaryBtn"] = primaryBtn,
            ["focusInput"] = focusInput,
            ["checkedDisabledToggle"] = checkedDisabledToggle,
            ["outsideTitle"] = outsideTitle
        };
        return (arena, nodes);
    }
}

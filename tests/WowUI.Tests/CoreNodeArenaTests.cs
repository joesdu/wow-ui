using WowUI.Core;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Acceptance tests for M1-04: NodeArena generational handle reuse, stale-handle rejection,
/// DestroySubtree topology and slot recycling, MarkDirty cutoff at RelayoutBoundary, and HitTest ordering.
/// </summary>
public sealed class CoreNodeArenaTests
{
    private static void ClearAllDirty(NodeArena arena, params NodeId[] nodes)
    {
        foreach (var node in nodes)
        {
            arena.ClearDirty(node, DirtyFlags.All | DirtyFlags.SubtreeDirty);
        }
    }

    [Fact]
    public void CreateAndDestroy_ReusesSlotWithIncrementedGeneration_AndRejectsStaleHandle()
    {
        var arena = new NodeArena(16);
        var first = arena.CreateNode(ElementTag.Div, "First");

        Assert.False(first.IsNone);
        Assert.Equal(1, first.Index);
        Assert.Equal((byte)1, first.Generation);
        Assert.True(arena.IsAlive(first));
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, arena.FreeSlotCount);

        arena.DestroySubtree(first);

        Assert.False(arena.IsAlive(first));
        Assert.Equal(0, arena.ActiveCount);
        Assert.Equal(1, arena.FreeSlotCount);

        var reused = arena.CreateNode(ElementTag.Button, "Reused");

        Assert.Equal(first.Index, reused.Index);
        Assert.Equal((byte)2, reused.Generation);
        Assert.NotEqual(first, reused);
        Assert.True(arena.IsAlive(reused));
        Assert.False(arena.IsAlive(first));
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, arena.FreeSlotCount);

        // Stale handle must be rejected by every accessor and mutator even though its slot is live again.
        Assert.Throws<InvalidOperationException>(() => arena.GetTag(first));
        Assert.Throws<InvalidOperationException>(() => arena.GetTopology(first));
        Assert.Throws<InvalidOperationException>(() => arena.GetLayoutSpec(first));
        Assert.Throws<InvalidOperationException>(() => arena.GetBoxModel(first));
        Assert.Throws<InvalidOperationException>(() => arena.GetVisualStyle(first));
        Assert.Throws<InvalidOperationException>(() => arena.GetDirty(first));
        Assert.Throws<InvalidOperationException>(() => arena.GetState(first));
        Assert.Throws<InvalidOperationException>(() => arena.GetBoundaries(first));
        Assert.Throws<InvalidOperationException>(() => arena.GetDebugName(first));
        Assert.Throws<InvalidOperationException>(() => arena.GetText(first));
        Assert.Throws<InvalidOperationException>(() => arena.SetText(first, "nope"));
        Assert.Throws<InvalidOperationException>(() => arena.SetBoundaries(first, NodeBoundaryFlags.RelayoutBoundary));
        Assert.Throws<InvalidOperationException>(() => arena.ToggleClass(first, 1, true));
        Assert.Throws<InvalidOperationException>(() => arena.GetClassAtoms(first));
        Assert.Throws<InvalidOperationException>(() => arena.SetStateFlag(first, ElementStateFlags.Hover, true));
        Assert.Throws<InvalidOperationException>(() => arena.BindEvent(first, EventKind.Click, () => { }));
        Assert.Throws<InvalidOperationException>(() => arena.DispatchEvent(first, EventKind.Click));
        Assert.Throws<InvalidOperationException>(() => arena.MarkDirty(first, DirtyFlags.Layout));
        Assert.Throws<InvalidOperationException>(() => arena.AppendChild(first, reused));
        Assert.Throws<InvalidOperationException>(() => arena.AppendChild(reused, first));
    }

    [Fact]
    public void SlotReuse_ResetsAllSoAFields_NoStaleDataBleedsIntoNewNode()
    {
        var arena = new NodeArena(16);
        var oldNode = arena.CreateNode(ElementTag.Button, "OldButton");
        arena.SetText(oldNode, "OldText");
        arena.ToggleClass(oldNode, 42, true);
        arena.SetStateFlag(oldNode, ElementStateFlags.Hover | ElementStateFlags.Active, true);
        arena.SetBoundaries(oldNode, NodeBoundaryFlags.RelayoutBoundary | NodeBoundaryFlags.RepaintBoundary);
        arena.GetBoxModel(oldNode).BorderBox = new LayoutRect(10, 20, 300, 400);
        arena.GetVisualStyle(oldNode).BackgroundRgba = 0xFF112233u;
        arena.GetLayoutSpec(oldNode).Width = 250f;
        var oldClicked = false;
        arena.BindEvent(oldNode, EventKind.Click, () => oldClicked = true);
        arena.ClearDirty(oldNode, DirtyFlags.All | DirtyFlags.SubtreeDirty);

        arena.DestroySubtree(oldNode);
        var fresh = arena.CreateNode(ElementTag.Text, "FreshText");

        Assert.Equal(oldNode.Index, fresh.Index);
        Assert.Equal(ElementTag.Text, arena.GetTag(fresh));
        Assert.Equal("FreshText", arena.GetDebugName(fresh));
        Assert.Null(arena.GetText(fresh));
        Assert.Empty(arena.GetClassAtoms(fresh));
        Assert.Equal(ElementStateFlags.None, arena.GetState(fresh));
        Assert.Equal(NodeBoundaryFlags.None, arena.GetBoundaries(fresh));
        Assert.Equal(default(LayoutRect), arena.GetBoxModel(fresh).BorderBox);
        Assert.Equal(NodeVisualStyle.Default, arena.GetVisualStyle(fresh));
        Assert.Equal(0f, arena.GetLayoutSpec(fresh).Width);
        Assert.Equal(1f, arena.GetLayoutSpec(fresh).FlexShrink);
        Assert.Equal(DirtyFlags.All, arena.GetDirty(fresh));
        Assert.False(arena.DispatchEvent(fresh, EventKind.Click));
        Assert.False(oldClicked);
    }

    [Fact]
    public void GenerationWraparound_SkipsZero_NeverProducesZeroGenerationOrNone()
    {
        var arena = new NodeArena(16);
        var seenGenerations = new List<byte>(260);
        var firstHandle = NodeId.None;
        var gen255Handle = NodeId.None;

        for (var i = 0; i < 260; i++)
        {
            var node = arena.CreateNode(ElementTag.Div);
            Assert.Equal(1, node.Index);
            Assert.False(node.IsNone);
            Assert.NotEqual((byte)0, node.Generation);
            Assert.True(arena.IsAlive(node));

            seenGenerations.Add(node.Generation);
            if (i == 0) firstHandle = node;
            if (node.Generation == 255) gen255Handle = node;

            if (i < 259)
            {
                arena.DestroySubtree(node);
                Assert.False(arena.IsAlive(node));
            }
        }

        // Sequence must go 1..255 then wrap directly to 1 (skipping 0), so index 254 is 255 and index 255 is 1.
        Assert.Equal((byte)1, seenGenerations[0]);
        Assert.Equal((byte)255, seenGenerations[254]);
        Assert.Equal((byte)1, seenGenerations[255]);
        Assert.Equal((byte)5, seenGenerations[259]);
        Assert.DoesNotContain((byte)0, seenGenerations);
        Assert.False(arena.IsAlive(firstHandle));
        Assert.False(arena.IsAlive(gen255Handle));
    }

    [Fact]
    public void InvalidAndOutOfRangeHandles_AreNeverAlive()
    {
        var arena = new NodeArena(16);
        Assert.False(arena.IsAlive(NodeId.None));
        Assert.False(arena.IsAlive(new NodeId(0, 1)));
        Assert.False(arena.IsAlive(new NodeId(arena.Capacity + 100, 1)));
        Assert.Throws<InvalidOperationException>(() => arena.GetTag(NodeId.None));
        Assert.Throws<InvalidOperationException>(() => arena.GetTag(new NodeId(9999, 1)));
    }

    [Fact]
    public void ArenaGrowth_PreservesExistingNodesAndTopologyAcrossResize()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var children = new NodeId[120];

        for (var i = 0; i < children.Length; i++)
        {
            children[i] = arena.CreateNode(ElementTag.Div, $"Item-{i}");
            arena.AppendChild(root, children[i]);
        }

        Assert.True(arena.Capacity >= 121);
        Assert.Equal(121, arena.ActiveCount);
        Assert.Equal(120, arena.GetTopology(root).ChildCount);
        Assert.Equal(children[0], arena.GetTopology(root).FirstChild);
        Assert.Equal(children[^1], arena.GetTopology(root).LastChild);

        var cursor = arena.GetTopology(root).FirstChild;
        for (var i = 0; i < children.Length; i++)
        {
            Assert.Equal(children[i], cursor);
            Assert.True(arena.IsAlive(cursor));
            Assert.Equal($"Item-{i}", arena.GetDebugName(cursor));
            cursor = arena.GetTopology(cursor).NextSibling;
        }
        Assert.True(cursor.IsNone);
    }

    [Fact]
    public void DestroySubtree_DetachesMiddleFirstLastChildren_AndFreesAllDescendants()
    {
        var arena = new NodeArena(32);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var a = arena.CreateNode(ElementTag.Div, "A");
        var b = arena.CreateNode(ElementTag.Div, "B");
        var b1 = arena.CreateNode(ElementTag.Div, "B1");
        var b2 = arena.CreateNode(ElementTag.Div, "B2");
        var b2a = arena.CreateNode(ElementTag.Text, "B2a");
        var c = arena.CreateNode(ElementTag.Div, "C");

        arena.AppendChild(root, a);
        arena.AppendChild(root, b);
        arena.AppendChild(root, c);
        arena.AppendChild(b, b1);
        arena.AppendChild(b, b2);
        arena.AppendChild(b2, b2a);

        Assert.Equal(7, arena.ActiveCount);
        Assert.Equal(3, arena.GetTopology(root).ChildCount);

        // Destroy middle child B and its entire 4-node subtree.
        arena.DestroySubtree(b);

        Assert.False(arena.IsAlive(b));
        Assert.False(arena.IsAlive(b1));
        Assert.False(arena.IsAlive(b2));
        Assert.False(arena.IsAlive(b2a));
        Assert.True(arena.IsAlive(root));
        Assert.True(arena.IsAlive(a));
        Assert.True(arena.IsAlive(c));

        Assert.Equal(3, arena.ActiveCount);
        Assert.Equal(4, arena.FreeSlotCount);
        Assert.Equal(2, arena.GetTopology(root).ChildCount);
        Assert.Equal(a, arena.GetTopology(root).FirstChild);
        Assert.Equal(c, arena.GetTopology(root).LastChild);
        Assert.Equal(c, arena.GetTopology(a).NextSibling);
        Assert.True(arena.GetTopology(a).PrevSibling.IsNone);
        Assert.Equal(a, arena.GetTopology(c).PrevSibling);
        Assert.True(arena.GetTopology(c).NextSibling.IsNone);

        // Destroy first child A -> C becomes both FirstChild and LastChild.
        arena.DestroySubtree(a);
        Assert.Equal(1, arena.GetTopology(root).ChildCount);
        Assert.Equal(c, arena.GetTopology(root).FirstChild);
        Assert.Equal(c, arena.GetTopology(root).LastChild);
        Assert.True(arena.GetTopology(c).PrevSibling.IsNone);
        Assert.True(arena.GetTopology(c).NextSibling.IsNone);

        // Destroy last remaining child C -> parent has no children.
        arena.DestroySubtree(c);
        Assert.Equal(0, arena.GetTopology(root).ChildCount);
        Assert.True(arena.GetTopology(root).FirstChild.IsNone);
        Assert.True(arena.GetTopology(root).LastChild.IsNone);
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(6, arena.FreeSlotCount);
    }

    [Fact]
    public void DestroySubtree_OnDeadOrNoneNode_IsIdempotentNoOp()
    {
        var arena = new NodeArena(16);
        var node = arena.CreateNode(ElementTag.Div, "Temp");

        arena.DestroySubtree(NodeId.None);
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, arena.FreeSlotCount);

        arena.DestroySubtree(node);
        arena.DestroySubtree(node);

        Assert.Equal(0, arena.ActiveCount);
        Assert.Equal(1, arena.FreeSlotCount);
    }

    [Fact]
    public void InsertBefore_HeadMiddleTail_MaintainsDoublyLinkedOrder_AndRejectsForeignReference()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var otherParent = arena.CreateNode(ElementTag.Div, "Other");
        var n1 = arena.CreateNode(ElementTag.Div, "N1");
        var n2 = arena.CreateNode(ElementTag.Div, "N2");
        var n3 = arena.CreateNode(ElementTag.Div, "N3");
        var n4 = arena.CreateNode(ElementTag.Div, "N4");
        var foreign = arena.CreateNode(ElementTag.Div, "Foreign");

        arena.AppendChild(otherParent, foreign);
        arena.InsertBefore(root, n3, NodeId.None); // [n3]
        arena.InsertBefore(root, n1, n3);          // [n1, n3]
        arena.InsertBefore(root, n2, n3);          // [n1, n2, n3]
        arena.InsertBefore(root, n4, NodeId.None); // [n1, n2, n3, n4]

        Assert.Equal(4, arena.GetTopology(root).ChildCount);
        Assert.Equal(n1, arena.GetTopology(root).FirstChild);
        Assert.Equal(n4, arena.GetTopology(root).LastChild);

        // Verify forward links
        NodeId[] expected = [n1, n2, n3, n4];
        var forward = new List<NodeId>();
        for (var cur = arena.GetTopology(root).FirstChild; !cur.IsNone; cur = arena.GetTopology(cur).NextSibling)
        {
            forward.Add(cur);
        }
        Assert.Equal(expected, forward);

        // Verify reverse links
        var backward = new List<NodeId>();
        for (var cur = arena.GetTopology(root).LastChild; !cur.IsNone; cur = arena.GetTopology(cur).PrevSibling)
        {
            backward.Add(cur);
        }
        backward.Reverse();
        Assert.Equal(expected, backward);

        // Foreign reference child must throw
        var extra = arena.CreateNode(ElementTag.Div, "Extra");
        Assert.Throws<InvalidOperationException>(() => arena.InsertBefore(root, extra, foreign));
    }

    [Fact]
    public void MarkDirty_LayoutStopsAtRelayoutBoundary_WhileSubtreeDirtyPropagatesToRoot()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var outer = arena.CreateNode(ElementTag.Div, "Outer");
        var boundary = arena.CreateNode(ElementTag.Div, "Boundary");
        var inner = arena.CreateNode(ElementTag.Div, "Inner");
        var leaf = arena.CreateNode(ElementTag.Text, "Leaf");

        arena.AppendChild(root, outer);
        arena.AppendChild(outer, boundary);
        arena.AppendChild(boundary, inner);
        arena.AppendChild(inner, leaf);
        arena.SetBoundaries(boundary, NodeBoundaryFlags.RelayoutBoundary);

        ClearAllDirty(arena, root, outer, boundary, inner, leaf);

        arena.MarkDirty(leaf, DirtyFlags.Layout);

        Assert.Equal(DirtyFlags.Layout, arena.GetDirty(leaf));
        Assert.Equal(DirtyFlags.Layout | DirtyFlags.SubtreeDirty, arena.GetDirty(inner));
        // RelayoutBoundary itself receives Layout (to relayout its interior) and stops propagation upward.
        Assert.Equal(DirtyFlags.Layout | DirtyFlags.SubtreeDirty, arena.GetDirty(boundary));
        Assert.Equal(DirtyFlags.SubtreeDirty, arena.GetDirty(outer));
        Assert.Equal(DirtyFlags.SubtreeDirty, arena.GetDirty(root));
        Assert.Equal(DirtyFlags.None, arena.GetDirty(outer) & DirtyFlags.Layout);
        Assert.Equal(DirtyFlags.None, arena.GetDirty(root) & DirtyFlags.Layout);
    }

    [Fact]
    public void MarkDirty_OnRelayoutBoundarySelf_StopsLayoutBeforeParent()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var boundary = arena.CreateNode(ElementTag.Div, "Boundary");
        arena.AppendChild(root, boundary);
        arena.SetBoundaries(boundary, NodeBoundaryFlags.RelayoutBoundary);

        ClearAllDirty(arena, root, boundary);

        arena.MarkDirty(boundary, DirtyFlags.Layout | DirtyFlags.Paint);

        Assert.Equal(DirtyFlags.Layout | DirtyFlags.Paint, arena.GetDirty(boundary));
        Assert.Equal(DirtyFlags.SubtreeDirty, arena.GetDirty(root));
        Assert.Equal(DirtyFlags.None, arena.GetDirty(root) & DirtyFlags.Layout);
    }

    [Fact]
    public void MarkDirty_PaintAndStyleOnly_PropagatesOnlySubtreeDirty()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var panel = arena.CreateNode(ElementTag.Div, "Panel");
        var label = arena.CreateNode(ElementTag.Text, "Label");
        arena.AppendChild(root, panel);
        arena.AppendChild(panel, label);

        ClearAllDirty(arena, root, panel, label);

        arena.MarkDirty(label, DirtyFlags.Style | DirtyFlags.Paint);

        Assert.Equal(DirtyFlags.Style | DirtyFlags.Paint, arena.GetDirty(label));
        Assert.Equal(DirtyFlags.SubtreeDirty, arena.GetDirty(panel));
        Assert.Equal(DirtyFlags.SubtreeDirty, arena.GetDirty(root));
    }

    [Fact]
    public void ClearDirty_ClearsOnlyMaskedFlags_AndIsSafeOnDeadNode()
    {
        var arena = new NodeArena(16);
        var node = arena.CreateNode(ElementTag.Div, "Node");

        arena.ClearDirty(node, DirtyFlags.Layout | DirtyFlags.Style);
        Assert.Equal(DirtyFlags.Paint | DirtyFlags.Compositor, arena.GetDirty(node));

        arena.DestroySubtree(node);
        arena.ClearDirty(node, DirtyFlags.All);
        arena.ClearDirty(NodeId.None, DirtyFlags.All);
    }

    [Fact]
    public void HitTest_OverlappingSiblings_TopmostLastPaintedSiblingWins()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var back = arena.CreateNode(ElementTag.Div, "Back");
        var middle = arena.CreateNode(ElementTag.Div, "Middle");
        var front = arena.CreateNode(ElementTag.Div, "Front");

        arena.AppendChild(root, back);
        arena.AppendChild(root, middle);
        arena.AppendChild(root, front);

        arena.GetBoxModel(root).BorderBox = new LayoutRect(0, 0, 200, 200);
        arena.GetBoxModel(back).BorderBox = new LayoutRect(10, 10, 100, 100);
        arena.GetBoxModel(middle).BorderBox = new LayoutRect(30, 30, 100, 100);
        arena.GetBoxModel(front).BorderBox = new LayoutRect(50, 50, 100, 100);

        // Overlap of all three -> front (last sibling) wins.
        Assert.Equal(front, arena.HitTest(root, 60f, 60f));
        // Overlap of back + middle only -> middle wins.
        Assert.Equal(middle, arena.HitTest(root, 40f, 40f));
        // Only back covers (15, 15).
        Assert.Equal(back, arena.HitTest(root, 15f, 15f));

        // Destroying front reveals middle at (60, 60); destroying middle reveals back.
        arena.DestroySubtree(front);
        Assert.Equal(middle, arena.HitTest(root, 60f, 60f));

        arena.DestroySubtree(middle);
        Assert.Equal(back, arena.HitTest(root, 60f, 60f));
    }

    [Fact]
    public void HitTest_DeepestDescendantWins_AndParentFallbackWorks()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var card = arena.CreateNode(ElementTag.Div, "Card");
        var button = arena.CreateNode(ElementTag.Button, "Button");
        var icon = arena.CreateNode(ElementTag.Span, "Icon");

        arena.AppendChild(root, card);
        arena.AppendChild(card, button);
        arena.AppendChild(button, icon);

        arena.GetBoxModel(root).BorderBox = new LayoutRect(0, 0, 400, 300);
        arena.GetBoxModel(card).BorderBox = new LayoutRect(20, 20, 200, 150);
        arena.GetBoxModel(button).BorderBox = new LayoutRect(40, 40, 100, 40);
        arena.GetBoxModel(icon).BorderBox = new LayoutRect(50, 50, 16, 16);

        Assert.Equal(icon, arena.HitTest(root, 58f, 58f));
        Assert.Equal(button, arena.HitTest(root, 100f, 60f));
        Assert.Equal(card, arena.HitTest(root, 25f, 25f));
        Assert.Equal(root, arena.HitTest(root, 5f, 5f));
    }

    [Fact]
    public void HitTest_BoundsChecks_InclusiveEdges_OutsideRoot_AndDeadRoot()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var child = arena.CreateNode(ElementTag.Div, "Child");
        arena.AppendChild(root, child);

        arena.GetBoxModel(root).BorderBox = new LayoutRect(10, 20, 100, 50); // X: [10..110], Y: [20..70]
        arena.GetBoxModel(child).BorderBox = new LayoutRect(10, 20, 200, 50); // extends past root right edge

        // Inclusive edges on root/child
        Assert.Equal(child, arena.HitTest(root, 10f, 20f));
        Assert.Equal(child, arena.HitTest(root, 110f, 70f));

        // Outside root bounds returns None even though child extends to X=210.
        Assert.Equal(NodeId.None, arena.HitTest(root, 9.9f, 20f));
        Assert.Equal(NodeId.None, arena.HitTest(root, 110.1f, 30f));
        Assert.Equal(NodeId.None, arena.HitTest(root, 50f, 19.9f));
        Assert.Equal(NodeId.None, arena.HitTest(root, 50f, 70.1f));

        // Dead or None root returns None.
        Assert.Equal(NodeId.None, arena.HitTest(NodeId.None, 50f, 50f));
        arena.DestroySubtree(root);
        Assert.Equal(NodeId.None, arena.HitTest(root, 50f, 50f));
    }

    [Fact]
    public void DispatchEvent_BubblesUpwardToFirstRegisteredHandler()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var parent = arena.CreateNode(ElementTag.Div, "Parent");
        var child = arena.CreateNode(ElementTag.Button, "Child");
        arena.AppendChild(root, parent);
        arena.AppendChild(parent, child);

        var invoked = new List<string>();
        arena.BindEvent(root, EventKind.Click, () => invoked.Add("root"));
        arena.BindEvent(parent, EventKind.Click, () => invoked.Add("parent"));

        Assert.True(arena.DispatchEvent(child, EventKind.Click));
        Assert.Equal(["parent"], invoked);
        Assert.False(arena.DispatchEvent(child, EventKind.Scroll));
    }

    [Fact]
    public void SmallInlineStorage_ClassAtomsEventsAndDataAttrs_HandleInlineOverflowAndImmediateCleanupOnDestroy()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root);
        var node = arena.CreateNode(ElementTag.Button);
        Assert.Equal("Button", arena.GetDebugName(node));
        arena.AppendChild(root, node);

        // 1. Inline 1..4 class atoms + removal + overflow to 5+
        var a1 = WowUI.Style.CssAtomRegistry.Intern("p1-cls-1");
        var a2 = WowUI.Style.CssAtomRegistry.Intern("p1-cls-2");
        var a3 = WowUI.Style.CssAtomRegistry.Intern("p1-cls-3");
        var a4 = WowUI.Style.CssAtomRegistry.Intern("p1-cls-4");
        var a5 = WowUI.Style.CssAtomRegistry.Intern("p1-cls-5");

        arena.ToggleClass(node, a1, true);
        arena.ToggleClass(node, a2, true);
        arena.ToggleClass(node, a3, true);
        arena.ToggleClass(node, a4, true);
        _ = arena.GetPackedClassInfo(node, out var packed, out var exact, out var count);
        Assert.True(exact);
        Assert.Equal(4, count);
        Assert.True(arena.HasClassAtom(node, a1));
        Assert.True(arena.HasClassAtom(node, a4));
        Assert.False(arena.HasClassAtom(node, a5));

        // Remove middle inline atom and verify mask/packed update
        arena.ToggleClass(node, a2, false);
        Assert.False(arena.HasClassAtom(node, a2));
        Assert.Equal(3, arena.GetClassAtomCount(node));

        // Overflow to 5 classes
        arena.ToggleClass(node, a2, true);
        arena.ToggleClass(node, a5, true);
        _ = arena.GetPackedClassInfo(node, out _, out var exactAfterOverflow, out var countAfterOverflow);
        Assert.False(exactAfterOverflow);
        Assert.Equal(5, countAfterOverflow);
        Assert.True(arena.HasClassAtom(node, a5));
        Assert.Equal(5, arena.GetClassAtoms(node).Count);

        // 2. Single inline & overflow routed listeners
        var clicks = 0;
        var enters = 0;
        Action<RoutedEvent> onClick = _ => clicks++;
        Action<RoutedEvent> onEnter = _ => enters++;
        arena.AddEventListener(node, EventKind.Click, onClick);
        Assert.True(arena.HasEventListener(node, EventKind.Click));
        Assert.True(arena.DispatchEvent(new RoutedEvent(EventKind.Click, node)));
        Assert.Equal(1, clicks);

        arena.AddEventListener(node, EventKind.PointerEnter, onEnter);
        Assert.True(arena.DispatchEvent(new RoutedEvent(EventKind.PointerEnter, node)));
        Assert.Equal(1, enters);
        Assert.True(arena.RemoveEventListener(node, EventKind.Click, onClick));
        Assert.False(arena.HasEventListener(node, EventKind.Click));

        // 3. Inline 1 data-* attr + overflow to 2+ + immediate cleanup on DestroySubtree
        const string attr1 = "p1-attr-state";
        const string attr2 = "p1-attr-size";
        WowUI.Style.StyleResolver.SetDataAttribute(arena, node, attr1, "open");
        Assert.Equal("open", WowUI.Style.StyleResolver.GetDataAttribute(arena, node, attr1));

        WowUI.Style.StyleResolver.SetDataAttribute(arena, node, attr2, "lg");
        Assert.Equal("lg", WowUI.Style.StyleResolver.GetDataAttribute(arena, node, attr2));
        var collected = new List<KeyValuePair<string, string>>();
        WowUI.Style.StyleResolver.CollectDataAttributes(arena, node, collected);
        Assert.Equal(2, collected.Count);

        // Destroy subtree -> ArenaStyleState immediately clears destroyed slot via NodeDestroyed
        var destroyedIndex = node.Index;
        arena.DestroySubtree(node);
        Assert.Throws<InvalidOperationException>(() => WowUI.Style.StyleResolver.GetDataAttribute(arena, node, attr1));

        var reused = arena.CreateNode(ElementTag.Button);
        Assert.Equal(destroyedIndex, reused.Index);
        Assert.Null(WowUI.Style.StyleResolver.GetDataAttribute(arena, reused, attr1));
        Assert.Null(WowUI.Style.StyleResolver.GetDataAttribute(arena, reused, attr2));
    }
}

[Collection(nameof(AllocationTestGroup))]
public sealed class NodeArenaInlineZeroAllocTests
{
    [Fact]
    public void NodeLifecycle_WithInlineClassesSingleEventSingleDataAttrAndStyleResolve_AllocatesZeroBytes()
    {
        var arena = new NodeArena(64);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var cls1 = WowUI.Style.CssAtomRegistry.Intern("za-node-card");
        var cls2 = WowUI.Style.CssAtomRegistry.Intern("za-node-active");
        var cls3 = WowUI.Style.CssAtomRegistry.Intern("za-node-pill");
        const string attrState = "za-data-state";

        var sb = new WowUI.Style.StyleSheetBuilder(0);
        sb.Rule(cls1).Width(120f).Height(36f).Background(WowUI.Style.ColorRgba.FromHex("#1677FF"));
        sb.Rule(cls1, cls2).BorderRadius(8f);
        WowUI.Style.StyleResolver.AddGlobalStyleSheet(arena, sb.Build());

        var clickCount = 0;
        Action onLegacyClick = () => clickCount++;
        Action<RoutedEvent> onRoutedClick = _ => clickCount++;
        var reusableEvent = new RoutedEvent(EventKind.Click, NodeId.None);

        // Warm up slot pool and style state arrays
        for (var i = 0; i < 8; i++)
        {
            var n = arena.CreateNode(ElementTag.Button);
            arena.AppendChild(root, n);
            arena.ToggleClass(n, cls1, true);
            arena.ToggleClass(n, cls2, true);
            arena.ToggleClass(n, cls3, true);
            arena.BindEvent(n, EventKind.Click, onLegacyClick);
            arena.AddEventListener(n, EventKind.Click, onRoutedClick);
            WowUI.Style.StyleResolver.SetDataAttribute(arena, n, attrState, "ready");
            WowUI.Style.StyleResolver.ResolveDirtyTree(arena, root);
            reusableEvent.Reset(EventKind.Click, n);
            arena.DispatchEvent(reusableEvent);
            arena.DestroySubtree(n);
        }

        var windowClicks = 0;
        var sample = SteadyAllocationMeasure.Sample(() =>
        {
            var startClicks = clickCount;
            for (var i = 0; i < 200; i++)
            {
                var n = arena.CreateNode(ElementTag.Button);
                arena.AppendChild(root, n);
                arena.ToggleClass(n, cls1, true);
                arena.ToggleClass(n, cls2, true);
                arena.ToggleClass(n, cls3, true);
                arena.BindEvent(n, EventKind.Click, onLegacyClick);
                arena.AddEventListener(n, EventKind.Click, onRoutedClick);
                WowUI.Style.StyleResolver.SetDataAttribute(arena, n, attrState, "ready");
                WowUI.Style.StyleResolver.ResolveDirtyTree(arena, root);
                reusableEvent.Reset(EventKind.Click, n);
                arena.DispatchEvent(reusableEvent);
                arena.DestroySubtree(n);
            }
            windowClicks = clickCount - startClicks;
        });

        Assert.Equal(400, windowClicks);
        Assert.Equal(0L, sample.Bytes);
    }
}

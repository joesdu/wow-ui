using System.Collections.ObjectModel;
using System.Windows.Input;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Mvvm;
using WowUI.Reactive;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Acceptance tests for M6-03a: NodeArena.MoveBefore, AnchorSlot/ConditionalSlot,
/// LIS KeyedListReconciler (IEnumerable + ObservableCollection incremental events),
/// WowComponent child ownership + default/named slots, CommandBinding, and two-way BindTextInputValue.
/// </summary>
public sealed class CoreSlotReconcilerTests
{
    private static List<NodeId> CollectChildrenForward(NodeArena arena, NodeId parent)
    {
        var list = new List<NodeId>();
        for (var cur = arena.GetTopology(parent).FirstChild; !cur.IsNone; cur = arena.GetTopology(cur).NextSibling)
        {
            list.Add(cur);
        }
        return list;
    }

    private static List<NodeId> CollectChildrenBackwardReversed(NodeArena arena, NodeId parent)
    {
        var list = new List<NodeId>();
        for (var cur = arena.GetTopology(parent).LastChild; !cur.IsNone; cur = arena.GetTopology(cur).PrevSibling)
        {
            list.Add(cur);
        }
        list.Reverse();
        return list;
    }

    private static void AssertSiblingChainConsistent(NodeArena arena, NodeId parent, List<NodeId> expected)
    {
        var forward = CollectChildrenForward(arena, parent);
        var backward = CollectChildrenBackwardReversed(arena, parent);
        Assert.Equal(expected, forward);
        Assert.Equal(expected, backward);
        Assert.Equal(expected.Count, arena.GetTopology(parent).ChildCount);
        Assert.Equal(expected.Count > 0 ? expected[0] : NodeId.None, arena.GetTopology(parent).FirstChild);
        Assert.Equal(expected.Count > 0 ? expected[^1] : NodeId.None, arena.GetTopology(parent).LastChild);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(parent, arena.GetTopology(expected[i]).Parent);
        }
    }

    private static string[] CollectChildNames(NodeArena arena, NodeId parent)
        => CollectChildrenForward(arena, parent).Select(n => arena.GetDebugName(n) ?? string.Empty).ToArray();

    /// <summary>Independent O(N^2) DP oracle verifying that our O(N log N) LIS achieves exact minimal moves.</summary>
    private static int ComputeLisLengthOracle(List<int> seq)
    {
        if (seq.Count == 0) return 0;
        var dp = new int[seq.Count];
        var best = 0;
        for (var i = 0; i < seq.Count; i++)
        {
            dp[i] = 1;
            for (var j = 0; j < i; j++)
            {
                if (seq[j] < seq[i] && dp[j] + 1 > dp[i])
                {
                    dp[i] = dp[j] + 1;
                }
            }
            if (dp[i] > best) best = dp[i];
        }
        return best;
    }

    [Fact]
    public void NodeArena_MoveBefore_FirstMiddleLast_PreservesSubtreeAndDoublyLinkedOrder()
    {
        var arena = new NodeArena(32);
        var parent = arena.CreateNode(ElementTag.Div, "Parent");
        var a = arena.CreateNode(ElementTag.Div, "A");
        var aChild = arena.CreateNode(ElementTag.Text, "A-Child");
        var b = arena.CreateNode(ElementTag.Div, "B");
        var c = arena.CreateNode(ElementTag.Div, "C");
        var d = arena.CreateNode(ElementTag.Div, "D");

        arena.AppendChild(parent, a);
        arena.AppendChild(a, aChild);
        arena.SetText(aChild, "keep-me");
        arena.AppendChild(parent, b);
        arena.AppendChild(parent, c);
        arena.AppendChild(parent, d);

        var activeBefore = arena.ActiveCount;

        // Last -> First: [D, A, B, C]
        arena.MoveBefore(parent, d, a);
        AssertSiblingChainConsistent(arena, parent, [d, a, b, c]);

        // First -> End (NodeId.None): [A, B, C, D]
        arena.MoveBefore(parent, d, NodeId.None);
        AssertSiblingChainConsistent(arena, parent, [a, b, c, d]);

        // First -> Middle (before C): [B, A, C, D]
        arena.MoveBefore(parent, a, c);
        AssertSiblingChainConsistent(arena, parent, [b, a, c, d]);

        // Middle -> First (before B): [A, B, C, D]
        arena.MoveBefore(parent, a, b);
        AssertSiblingChainConsistent(arena, parent, [a, b, c, d]);

        // Middle -> Last (NodeId.None): [A, C, D, B]
        arena.MoveBefore(parent, b, NodeId.None);
        AssertSiblingChainConsistent(arena, parent, [a, c, d, b]);

        // Last -> Middle (before C): [A, B, C, D]
        arena.MoveBefore(parent, b, c);
        AssertSiblingChainConsistent(arena, parent, [a, b, c, d]);

        // Subtree under A must remain completely intact and alive with identical NodeId.
        Assert.Equal(activeBefore, arena.ActiveCount);
        Assert.True(arena.IsAlive(a));
        Assert.True(arena.IsAlive(aChild));
        Assert.Equal(a, arena.GetTopology(aChild).Parent);
        Assert.Equal("keep-me", arena.GetText(aChild));
    }

    [Fact]
    public void NodeArena_MoveBefore_NoOpsDoNotDirty_AndInvalidParentsThrow()
    {
        var arena = new NodeArena(32);
        var parent = arena.CreateNode(ElementTag.Div, "Parent");
        var otherParent = arena.CreateNode(ElementTag.Div, "Other");
        var a = arena.CreateNode(ElementTag.Div, "A");
        var b = arena.CreateNode(ElementTag.Div, "B");
        var foreign = arena.CreateNode(ElementTag.Div, "Foreign");
        var detached = arena.CreateNode(ElementTag.Div, "Detached");

        arena.AppendChild(parent, a);
        arena.AppendChild(parent, b);
        arena.AppendChild(otherParent, foreign);
        arena.ClearDirty(parent, DirtyFlags.All | DirtyFlags.SubtreeDirty);

        // No-op: already before B, before self, and already last.
        arena.MoveBefore(parent, a, b);
        arena.MoveBefore(parent, a, a);
        arena.MoveBefore(parent, b, NodeId.None);
        Assert.Equal(DirtyFlags.None, arena.GetDirty(parent));
        AssertSiblingChainConsistent(arena, parent, [a, b]);

        // Invalid parent / foreign reference / detached / dead handles must throw.
        Assert.Throws<InvalidOperationException>(() => arena.MoveBefore(parent, foreign, a));
        Assert.Throws<InvalidOperationException>(() => arena.MoveBefore(parent, detached, a));
        Assert.Throws<InvalidOperationException>(() => arena.MoveBefore(parent, a, foreign));
        Assert.Throws<InvalidOperationException>(() => arena.MoveBefore(parent, parent, a));
        Assert.Throws<InvalidOperationException>(() => arena.MoveBefore(NodeId.None, a, b));

        arena.DestroySubtree(detached);
        Assert.Throws<InvalidOperationException>(() => arena.MoveBefore(parent, detached, b));
        Assert.Throws<InvalidOperationException>(() => arena.MoveBefore(parent, a, detached));
    }

    [Fact]
    public void ConditionalSlot_IfElseAndSwitch_PreservesExactAnchorAndZeroLeaksAcross100Toggles()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var container = arena.CreateNode(ElementTag.Div, "Container");
        var header = arena.CreateNode(ElementTag.Text, "Header");
        var footer = arena.CreateNode(ElementTag.Text, "Footer");
        arena.AppendChild(container, header);
        arena.AppendChild(container, footer);

        var mode = new Signal<int>(0, scheduler);
        var tick = new Signal<int>(1, scheduler);
        var disposables = new DisposableBag();

        ConditionalSlot slot;
        using (scheduler.EnterScope())
        {
            slot = ReactiveSlotBindings.BindConditional(
                arena,
                container,
                ref disposables,
                branchSelector: () => mode.Value switch
                {
                    0 => 0,
                    1 => 1,
                    2 => 2,
                    _ => ConditionalSlot.NoBranch
                },
                branchFactory: branch => branch switch
                {
                    0 => (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag branchDisp) =>
                    {
                        var text = ctx.CreateTextBefore(parent, before, debugName: "Branch0");
                        var localArena = ctx.Arena;
                        branchDisp.Add(new ReactiveEffect(() => localArena.SetText(text, $"B0:{tick.Value}")));
                    },
                    1 => (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag branchDisp) =>
                    {
                        // Multi-node branch (2 sibling nodes) + nested scoped component!
                        var label = ctx.CreateTextBefore(parent, before, "B1-Label", "Branch1A");
                        var child = ctx.MountChild(new ReactiveProbeComponent("B1-Child", tick), parent, ref branchDisp, before);
                        Assert.False(label.IsNone);
                        Assert.False(child.RootNode.IsNone);
                    },
                    2 => (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag branchDisp) =>
                    {
                        var node = ctx.CreateTextBefore(parent, before, "B2", "Branch2");
                        var localArena = ctx.Arena;
                        branchDisp.Add(new ReactiveEffect(() => localArena.SetText(node, $"B2:{tick.Value}")));
                    },
                    _ => null
                },
                trailingAnchor: footer,
                scheduler: scheduler);
        }

        // Initial branch 0 sits strictly between header and footer (zero phantom nodes!).
        var initialChildren = CollectChildrenForward(arena, container);
        Assert.Equal(3, initialChildren.Count);
        Assert.Equal(header, initialChildren[0]);
        Assert.Equal(footer, initialChildren[2]);
        Assert.Equal("B0:1", arena.GetText(initialChildren[1]));
        var branch0Node = initialChildren[1];

        // Updating tick while branch stays 0 must NOT remount branch 0's node.
        tick.Value = 2;
        scheduler.FlushFrame();
        Assert.Equal(branch0Node, CollectChildrenForward(arena, container)[1]);
        Assert.Equal("B0:2", arena.GetText(branch0Node));

        // 100 transitions across all 4 states (0, 1, 2, NoBranch), verifying anchor & exact node/effect counts.
        for (var step = 0; step < 100; step++)
        {
            var nextMode = step % 4;
            mode.Value = nextMode;
            scheduler.FlushFrame();

            var children = CollectChildrenForward(arena, container);
            Assert.Equal(header, children[0]);
            Assert.Equal(footer, children[^1]);

            switch (nextMode)
            {
                case 0:
                    Assert.Equal(3, children.Count);
                    Assert.Equal(4, arena.ActiveCount);
                    Assert.Equal(2, scheduler.ActiveEffectsCount); // outer + inner
                    Assert.Equal(1, tick.SubscriberCount);
                    break;
                case 1:
                    Assert.Equal(4, children.Count); // header, B1-Label, B1-Child root, footer
                    Assert.Equal(6, arena.ActiveCount); // + B1-Child's inner text node
                    Assert.Equal(2, scheduler.ActiveEffectsCount); // outer + child's inner effect
                    Assert.Equal(1, tick.SubscriberCount);
                    break;
                case 2:
                    Assert.Equal(3, children.Count);
                    Assert.Equal(4, arena.ActiveCount);
                    Assert.Equal(2, scheduler.ActiveEffectsCount);
                    Assert.Equal(1, tick.SubscriberCount);
                    break;
                case 3:
                    Assert.Equal(2, children.Count); // only header & footer
                    Assert.Equal(3, arena.ActiveCount);
                    Assert.Equal(1, scheduler.ActiveEffectsCount); // only outer
                    Assert.Equal(0, tick.SubscriberCount);
                    break;
            }
        }

        // Verify effects created inside FlushFrame (outside EnterScope) stayed bound to `scheduler`.
        mode.Value = 0;
        scheduler.FlushFrame();
        tick.Value = 99;
        scheduler.FlushFrame();
        Assert.Equal("B0:99", arena.GetText(CollectChildrenForward(arena, container)[1]));

        // Full disposal leaves zero leaked nodes and zero leaked effects.
        disposables.Dispose();
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, mode.SubscriberCount);
        Assert.Equal(0, tick.SubscriberCount);
        Assert.Equal(3, arena.ActiveCount); // container, header, footer
        AssertSiblingChainConsistent(arena, container, [header, footer]);
    }

    [Fact]
    public void ConditionalSlot_AdjacentEmptySlots_MaintainExactSiblingOrderWhenPopulatingOutOfOrder()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var parent = arena.CreateNode(ElementTag.Div, "Parent");
        var header = arena.CreateNode(ElementTag.Text, "Header");
        var footer = arena.CreateNode(ElementTag.Text, "Footer");
        arena.AppendChild(parent, header);

        var showFirst = new Signal<bool>(false, scheduler);
        var showSecond = new Signal<bool>(false, scheduler);
        var disposables = new DisposableBag();

        var firstSlot = ReactiveSlotBindings.BindConditional(
            arena, parent, ref disposables,
            () => showFirst.Value,
            whenTrue: (ref ComponentMountContext ctx, NodeId p, NodeId before, ref DisposableBag _) =>
                ctx.CreateTextBefore(p, before, "First", "First"),
            scheduler: scheduler);

        var secondSlot = ReactiveSlotBindings.BindConditional(
            arena, parent, ref disposables,
            () => showSecond.Value,
            whenTrue: (ref ComponentMountContext ctx, NodeId p, NodeId before, ref DisposableBag _) =>
                ctx.CreateTextBefore(p, before, "Second", "Second"),
            scheduler: scheduler);

        firstSlot.SetTrailingSlot(secondSlot);
        arena.AppendChild(parent, footer);
        secondSlot.SetTrailingNode(footer);

        AssertSiblingChainConsistent(arena, parent, [header, footer]);

        // Populate second slot first -> [Header, Second, Footer]
        showSecond.Value = true;
        scheduler.FlushFrame();
        Assert.Equal(["Header", "Second", "Footer"], CollectChildNames(arena, parent));

        // Populate first slot after second -> MUST insert BEFORE Second: [Header, First, Second, Footer]
        showFirst.Value = true;
        scheduler.FlushFrame();
        Assert.Equal(["Header", "First", "Second", "Footer"], CollectChildNames(arena, parent));

        // Toggle second off, toggle first off & back on -> [Header, First, Footer]
        showSecond.Value = false;
        scheduler.FlushFrame();
        showFirst.Value = false;
        scheduler.FlushFrame();
        showFirst.Value = true;
        scheduler.FlushFrame();
        Assert.Equal(["Header", "First", "Footer"], CollectChildNames(arena, parent));

        disposables.Dispose();
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        AssertSiblingChainConsistent(arena, parent, [header, footer]);
    }

    [Fact]
    public void KeyedListReconciler_EnumerableReverseRotateShuffleAndDuplicateGuard_UsesMinimalLisMoves()
    {
        var arena = new NodeArena(128);
        var parent = arena.CreateNode(ElementTag.Div, "List");
        var header = arena.CreateNode(ElementTag.Text, "Header");
        var footer = arena.CreateNode(ElementTag.Text, "Footer");
        arena.AppendChild(parent, header);
        arena.AppendChild(parent, footer);

        var updatedLog = new List<(int Id, string Label, int Index)>();
        using var reconciler = new KeyedListReconciler<ListItem, int>(
            arena,
            parent,
            keySelector: static x => x.Id,
            mountItem: static (item, _, ref ctx, p, before, ref _) =>
            {
                ctx.CreateTextBefore(p, before, item.Label, $"Item-{item.Id}");
            },
            updateItem: (item, index, nodes) =>
            {
                updatedLog.Add((item.Id, item.Label, index));
                arena.SetText(nodes[0], item.Label);
            },
            trailingAnchor: footer);

        // 1. Initial mount [0..9]
        var initial = Enumerable.Range(0, 10).Select(i => new ListItem(i, $"v{i}")).ToArray();
        reconciler.Reconcile(initial);
        Assert.Equal(10, reconciler.Count);
        Assert.Equal(0, reconciler.TotalMoveCount);

        var originalNodes = new Dictionary<int, NodeId>();
        for (var i = 0; i < 10; i++)
        {
            originalNodes[i] = reconciler.GetItemFirstNode(i);
        }

        void AssertListMatches(IReadOnlyList<ListItem> expectedItems)
        {
            var expectedNodes = new List<NodeId>(expectedItems.Count + 2) { header };
            for (var i = 0; i < expectedItems.Count; i++)
            {
                var node = reconciler.GetItemFirstNode(i);
                Assert.True(arena.IsAlive(node));
                Assert.Equal(expectedItems[i].Label, arena.GetText(node));
                expectedNodes.Add(node);
            }
            expectedNodes.Add(footer);
            AssertSiblingChainConsistent(arena, parent, expectedNodes);
        }

        AssertListMatches(initial);

        // 2. Rotate last to front: [9, 0..8] -> LIS = [0..8] (len 9), exact 1 move!
        var rotateRight = new[] { initial[9] }.Concat(initial.Take(9)).ToArray();
        var movesBefore = reconciler.TotalMoveCount;
        reconciler.Reconcile(rotateRight);
        Assert.Equal(1, reconciler.TotalMoveCount - movesBefore);
        AssertListMatches(rotateRight);
        foreach (var item in rotateRight)
        {
            Assert.Equal(originalNodes[item.Id], reconciler.GetItemFirstNode(Array.IndexOf(rotateRight, item)));
        }

        // 3. Rotate first to end: [0..9] -> LIS = [0..8] (len 9), exact 1 move!
        movesBefore = reconciler.TotalMoveCount;
        reconciler.Reconcile(initial);
        Assert.Equal(1, reconciler.TotalMoveCount - movesBefore);
        AssertListMatches(initial);

        // 4. Full reverse: [9..0] -> LIS length 1, exact 9 moves, all 10 NodeIds preserved!
        var reversed = initial.Reverse().ToArray();
        movesBefore = reconciler.TotalMoveCount;
        var mountsBefore = reconciler.TotalMountCount;
        var unmountsBefore = reconciler.TotalUnmountCount;
        reconciler.Reconcile(reversed);
        Assert.Equal(9, reconciler.TotalMoveCount - movesBefore);
        Assert.Equal(0, reconciler.TotalMountCount - mountsBefore);
        Assert.Equal(0, reconciler.TotalUnmountCount - unmountsBefore);
        AssertListMatches(reversed);
        for (var i = 0; i < reversed.Length; i++)
        {
            Assert.Equal(originalNodes[reversed[i].Id], reconciler.GetItemFirstNode(i));
        }

        // 5. Duplicate-key guard must throw WITHOUT mutating the live list!
        var withDuplicate = new[] { new ListItem(1, "a"), new ListItem(2, "b"), new ListItem(1, "dup") };
        Assert.Throws<InvalidOperationException>(() => reconciler.Reconcile(withDuplicate));
        AssertListMatches(reversed);
        Assert.Equal(10, reconciler.Count);

        // 6. Seeded random shuffles + mixed add/remove/update across 40 rounds verifying exact LIS optimality!
        var rng = new Random(42069);
        var current = reversed.ToList();
        var nextId = 100;

        for (var round = 0; round < 40; round++)
        {
            var prevOrder = new Dictionary<int, int>();
            var prevNodeMap = new Dictionary<int, NodeId>();
            for (var i = 0; i < current.Count; i++)
            {
                prevOrder[current[i].Id] = i;
                prevNodeMap[current[i].Id] = reconciler.GetItemFirstNode(i);
            }

            // Remove 0..4 random items, shuffle survivors, insert 0..4 new items, mutate payloads.
            var next = current.Where(_ => rng.NextDouble() > 0.2).ToList();
            for (var i = next.Count - 1; i > 0; i--)
            {
                var swap = rng.Next(i + 1);
                (next[i], next[swap]) = (next[swap], next[i]);
            }
            var addCount = rng.Next(0, 5);
            for (var a = 0; a < addCount; a++)
            {
                var id = nextId++;
                next.Insert(rng.Next(next.Count + 1), new ListItem(id, $"r{round}-{id}"));
            }
            for (var i = 0; i < next.Count; i++)
            {
                if (rng.NextDouble() < 0.3)
                {
                    next[i] = next[i] with { Label = $"upd-{round}-{next[i].Id}" };
                }
            }

            // Compute expected exact minimal moves on surviving items after trimming common prefix & suffix.
            var oldStart = 0;
            var oldEnd = current.Count - 1;
            var newStart = 0;
            var newEnd = next.Count - 1;
            while (oldStart <= oldEnd && newStart <= newEnd && current[oldStart].Id == next[newStart].Id) { oldStart++; newStart++; }
            while (oldStart <= oldEnd && newStart <= newEnd && current[oldEnd].Id == next[newEnd].Id) { oldEnd--; newEnd--; }

            var survivingOldIndicesInMiddle = new List<int>();
            for (var i = newStart; i <= newEnd; i++)
            {
                if (prevOrder.TryGetValue(next[i].Id, out var oldIdx) && oldIdx >= oldStart && oldIdx <= oldEnd)
                {
                    survivingOldIndicesInMiddle.Add(oldIdx);
                }
            }
            var expectedMaxMoves = survivingOldIndicesInMiddle.Count - ComputeLisLengthOracle(survivingOldIndicesInMiddle);

            var beforeMoves = reconciler.TotalMoveCount;
            reconciler.Reconcile(next);
            var actualMoves = reconciler.TotalMoveCount - beforeMoves;

            Assert.True(actualMoves <= expectedMaxMoves, $"Round {round}: expected <= {expectedMaxMoves} LIS moves, got {actualMoves}.");
            AssertListMatches(next);

            // Every surviving key MUST keep its exact original NodeId!
            for (var i = 0; i < next.Count; i++)
            {
                if (prevNodeMap.TryGetValue(next[i].Id, out var prevNode))
                {
                    Assert.Equal(prevNode, reconciler.GetItemFirstNode(i));
                }
            }

            current = next;
        }

        Assert.NotEmpty(updatedLog);

        // Dispose cleans up every item node cleanly.
        reconciler.Dispose();
        Assert.Equal(3, arena.ActiveCount);
        AssertSiblingChainConsistent(arena, parent, [header, footer]);
    }

    [Fact]
    public void KeyedListReconciler_ObservableCollection_HandlesIncrementalAddRemoveMoveReplaceResetWithoutTouchingUnaffectedItems()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var parent = arena.CreateNode(ElementTag.Div, "List");
        var footer = arena.CreateNode(ElementTag.Text, "Footer");
        arena.AppendChild(parent, footer);

        var obs = new ObservableCollection<ListItem>
        {
            new(1, "One"),
            new(2, "Two"),
            new(3, "Three")
        };

        var sharedSignal = new Signal<int>(10, scheduler);
        var disposables = new DisposableBag();

        var reconciler = ReactiveSlotBindings.BindObservableList(
            arena,
            parent,
            ref disposables,
            obs,
            keySelector: static x => x.Id,
            mountItem: (item, index, ref ctx, p, before, ref itemDisp) =>
            {
                var node = ctx.CreateTextBefore(p, before, item.Label, $"Row-{item.Id}");
                var localArena = ctx.Arena;
                itemDisp.Add(new ReactiveEffect(() =>
                {
                    _ = sharedSignal.Value;
                    _ = localArena.IsAlive(node);
                }));
            },
            updateItem: (item, _, nodes) => arena.SetText(nodes[0], item.Label),
            trailingAnchor: footer,
            scheduler: scheduler);

        var n1 = reconciler.GetItemFirstNode(0);
        var n2 = reconciler.GetItemFirstNode(1);
        var n3 = reconciler.GetItemFirstNode(2);
        Assert.Equal(3, scheduler.ActiveEffectsCount);
        AssertSiblingChainConsistent(arena, parent, [n1, n2, n3, footer]);

        // 1. Incremental Add at middle (index 1) -> n1, n2, n3 untouched, 0 moves, 1 mount!
        var mountsBefore = reconciler.TotalMountCount;
        var movesBefore = reconciler.TotalMoveCount;
        obs.Insert(1, new ListItem(4, "Four"));
        var n4 = reconciler.GetItemFirstNode(1);
        Assert.Equal(1, reconciler.IncrementalEventCount);
        Assert.Equal(1, reconciler.TotalMountCount - mountsBefore);
        Assert.Equal(0, reconciler.TotalMoveCount - movesBefore);
        Assert.Equal(4, scheduler.ActiveEffectsCount);
        AssertSiblingChainConsistent(arena, parent, [n1, n4, n2, n3, footer]);

        // 2. Incremental Move: index 3 (n3) -> index 0 -> only 1 move, 0 mounts/unmounts!
        movesBefore = reconciler.TotalMoveCount;
        mountsBefore = reconciler.TotalMountCount;
        var unmountsBefore = reconciler.TotalUnmountCount;
        obs.Move(3, 0);
        Assert.Equal(2, reconciler.IncrementalEventCount);
        Assert.Equal(1, reconciler.TotalMoveCount - movesBefore);
        Assert.Equal(0, reconciler.TotalMountCount - mountsBefore);
        Assert.Equal(0, reconciler.TotalUnmountCount - unmountsBefore);
        AssertSiblingChainConsistent(arena, parent, [n3, n1, n4, n2, footer]);

        // 3. Incremental Move forward: index 0 (n3) -> index 3 (end before footer) -> 1 move!
        movesBefore = reconciler.TotalMoveCount;
        obs.Move(0, 3);
        Assert.Equal(1, reconciler.TotalMoveCount - movesBefore);
        AssertSiblingChainConsistent(arena, parent, [n1, n4, n2, n3, footer]);

        // 4. Incremental Replace with SAME key (id=4) -> updates text in-place, 0 mounts, 0 unmounts, exact NodeId n4 kept!
        mountsBefore = reconciler.TotalMountCount;
        unmountsBefore = reconciler.TotalUnmountCount;
        obs[1] = new ListItem(4, "Four-Updated");
        Assert.Equal(n4, reconciler.GetItemFirstNode(1));
        Assert.Equal("Four-Updated", arena.GetText(n4));
        Assert.Equal(0, reconciler.TotalMountCount - mountsBefore);
        Assert.Equal(0, reconciler.TotalUnmountCount - unmountsBefore);

        // 5. Incremental Replace with DIFFERENT key (id=5) -> destroys n4 + disposes its effect, mounts n5 in place!
        obs[1] = new ListItem(5, "Five");
        var n5 = reconciler.GetItemFirstNode(1);
        Assert.False(arena.IsAlive(n4));
        Assert.True(arena.IsAlive(n5));
        Assert.Equal(4, scheduler.ActiveEffectsCount);
        AssertSiblingChainConsistent(arena, parent, [n1, n5, n2, n3, footer]);

        // 6. Incremental Remove (n2 at index 2) -> only n2 destroyed & its effect disposed!
        obs.RemoveAt(2);
        Assert.False(arena.IsAlive(n2));
        Assert.Equal(3, scheduler.ActiveEffectsCount);
        AssertSiblingChainConsistent(arena, parent, [n1, n5, n3, footer]);

        // 7. Reset (Clear) -> all remaining items destroyed & 0 leaked effects!
        obs.Clear();
        Assert.Equal(0, reconciler.Count);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, sharedSignal.SubscriberCount);
        AssertSiblingChainConsistent(arena, parent, [footer]);

        // Re-adding after Clear still works incrementally!
        obs.Add(new ListItem(9, "Nine"));
        var n9 = reconciler.GetItemFirstNode(0);
        Assert.Equal(1, scheduler.ActiveEffectsCount);
        AssertSiblingChainConsistent(arena, parent, [n9, footer]);

        // Disposing detaches CollectionChanged so subsequent mutations do nothing.
        disposables.Dispose();
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        AssertSiblingChainConsistent(arena, parent, [footer]);

        obs.Add(new ListItem(10, "Ten"));
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        AssertSiblingChainConsistent(arena, parent, [footer]);
    }

    [Fact]
    public void BindKeyedList_SwappingObservableCollections_UnsubscribesOldAndSubscribesNew()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var parent = arena.CreateNode(ElementTag.Div, "List");
        var colA = new ObservableCollection<ListItem> { new(1, "A1") };
        var colB = new ObservableCollection<ListItem> { new(2, "B1"), new(3, "B2") };
        var activeCol = new Signal<ObservableCollection<ListItem>>(colA, scheduler);
        var disposables = new DisposableBag();

        var reconciler = ReactiveSlotBindings.BindKeyedList(
            arena,
            parent,
            ref disposables,
            itemsGetter: () => activeCol.Value,
            keySelector: static x => x.Id,
            mountItem: static (item, _, ref ctx, p, before, ref _) =>
                ctx.CreateTextBefore(p, before, item.Label, $"Item-{item.Id}"),
            scheduler: scheduler);

        Assert.Equal(1, reconciler.Count);
        colA.Add(new ListItem(4, "A2"));
        Assert.Equal(2, reconciler.Count);

        // Swap to colB -> colA must be unsubscribed!
        activeCol.Value = colB;
        scheduler.FlushFrame();
        Assert.Equal(2, reconciler.Count);
        Assert.Equal("B1", arena.GetText(reconciler.GetItemFirstNode(0)));

        // Mutating old colA must NOT touch the reconciler!
        colA.Add(new ListItem(99, "Ignored"));
        Assert.Equal(2, reconciler.Count);

        // Mutating active colB works incrementally!
        colB.Add(new ListItem(5, "B3"));
        Assert.Equal(3, reconciler.Count);
        Assert.Equal("B3", arena.GetText(reconciler.GetItemFirstNode(2)));

        disposables.Dispose();
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(1, arena.ActiveCount);
    }

    [Fact]
    public void KeyedListReconciler_MultiNodeFragmentItems_MoveAndDestroyCleanly()
    {
        var arena = new NodeArena();
        var parent = arena.CreateNode(ElementTag.Div, "List");
        using var reconciler = new KeyedListReconciler<ListItem, int>(
            arena,
            parent,
            keySelector: static x => x.Id,
            mountItem: static (item, _, ref ctx, p, before, ref _) =>
            {
                ctx.CreateTextBefore(p, before, $"{item.Label}-dt", $"dt-{item.Id}");
                ctx.CreateTextBefore(p, before, $"{item.Label}-dd", $"dd-{item.Id}");
            });

        reconciler.Reconcile([new ListItem(1, "A"), new ListItem(2, "B"), new ListItem(3, "C")]);
        Assert.Equal(
            ["dt-1", "dd-1", "dt-2", "dd-2", "dt-3", "dd-3"],
            CollectChildNames(arena, parent));

        reconciler.Reconcile([new ListItem(3, "C"), new ListItem(1, "A")]);
        Assert.Equal(
            ["dt-3", "dd-3", "dt-1", "dd-1"],
            CollectChildNames(arena, parent));

        reconciler.Dispose();
        Assert.Equal(1, arena.ActiveCount);
    }

    [Fact]
    public void WowComponent_MountChildCascadingUnmount_AndNamedSlotsWithFallback()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        var events = new List<string>();
        var signal = new Signal<int>(5, scheduler);

        using var card = new OwnedParentCard(signal, scheduler, events);
        card.SetSlot("header", (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
        {
            ctx.CreateTextBefore(parent, before, "Custom Header", "HeaderSlot");
        });
        card.DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag slotDisp) =>
        {
            var btn = ctx.CreateElement(ElementTag.Button, "SlottedButton");
            ctx.AttachChild(parent, btn, before);
            ctx.CreateText(btn, "Slotted Body", "SlottedBodyText");
            var localArena = ctx.Arena;
            slotDisp.Add(new ReactiveEffect(() => _ = signal.Value, scheduler));
        };
        // Intentionally leave "footer" slot unset so fallback renders!

        card.Mount(arena, host);

        Assert.True(card.HasSlot("header"));
        Assert.True(card.HasSlot("default"));
        Assert.True(card.HasSlot());
        Assert.False(card.HasSlot("footer"));
        Assert.Equal(2, card.MountedChildren.Count);

        Assert.Equal(
            ["HeaderSlot", "SlottedButton", "ChildA", "ChildB", "FallbackFooter"],
            CollectChildNames(arena, card.RootNode));

        // OnParametersUpdated hook can be invoked on mounted child components.
        card.ChildA!.Title = "UpdatedTitle";
        card.ChildA.OnParametersUpdated();
        Assert.Contains("ChildA:OnParametersUpdated(UpdatedTitle)", events);

        // Effects: DefaultSlot (1) + ChildA (1) + GrandChild (1) + ChildB (1) = 4
        Assert.Equal(4, scheduler.ActiveEffectsCount);
        Assert.Equal(4, signal.SubscriberCount);

        // Unmount parent cascades deterministically in LIFO order (ChildB before ChildA -> GrandChild) with 0 leaks.
        events.Clear();
        card.Unmount(arena);

        Assert.Equal(
            [
                "Card:OnUnmounting",
                "ChildB:OnUnmounting",
                "ChildB:Dispose",
                "ChildA:OnUnmounting",
                "GrandChild:OnUnmounting",
                "GrandChild:Dispose",
                "ChildA:Dispose"
            ],
            events);

        Assert.Empty(card.MountedChildren);
        Assert.Equal(1, arena.ActiveCount); // only host survives
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, signal.SubscriberCount);
    }

    [Fact]
    public void CommandBinding_SyncsDisabledState_ExecutesOnClick_HandlesReactiveSwapAndDisposal()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var button = arena.CreateNode(ElementTag.Button, "SaveButton");
        arena.AppendChild(root, button);

        var canRun = false;
        var executedParams = new List<object?>();
        var cmd1 = new ParameterRelayCommand(
            p => executedParams.Add(p),
            _ => canRun);

        var binding = CommandBinding.BindCommand(arena, button, cmd1, parameter: "payload-1", scheduler: scheduler);

        // Initially CanExecute == false -> Disabled flag set, click does NOT execute.
        Assert.True((arena.GetState(button) & ElementStateFlags.Disabled) != 0);
        arena.DispatchEvent(button, EventKind.Click);
        Assert.Empty(executedParams);

        // Enable command -> CanExecuteChanged clears Disabled flag, click executes with parameter.
        canRun = true;
        cmd1.NotifyCanExecuteChanged();
        Assert.Equal(ElementStateFlags.None, arena.GetState(button) & ElementStateFlags.Disabled);

        arena.DispatchEvent(button, EventKind.Click);
        Assert.Equal(["payload-1"], executedParams);

        // Background-thread CanExecuteChanged marshals safely via PostToFrame without touching UI state off-thread!
        canRun = false;
        var bgThread = new Thread(() => cmd1.NotifyCanExecuteChanged()) { IsBackground = true };
        bgThread.Start();
        bgThread.Join();
        // Still enabled until the UI thread drains PostToFrame via FlushFrame.
        Assert.Equal(ElementStateFlags.None, arena.GetState(button) & ElementStateFlags.Disabled);
        scheduler.FlushFrame();
        Assert.True((arena.GetState(button) & ElementStateFlags.Disabled) != 0);

        arena.DispatchEvent(button, EventKind.Click);
        Assert.Single(executedParams);

        // Dispose unsubscribes CanExecuteChanged and removes Click listener.
        binding.Dispose();
        canRun = true;
        cmd1.NotifyCanExecuteChanged();
        Assert.True((arena.GetState(button) & ElementStateFlags.Disabled) != 0); // stayed unchanged after dispose

        arena.SetStateFlag(button, ElementStateFlags.Disabled, false);
        arena.DispatchEvent(button, EventKind.Click);
        Assert.Single(executedParams); // listener removed!

        // Reactive command + parameter swap test.
        var cmd2Allowed = true;
        var cmd2 = new ParameterRelayCommand(p => executedParams.Add($"cmd2:{p}"), p => cmd2Allowed && p is not null);
        var activeCmd = new Signal<ICommand?>(cmd1, scheduler);
        var activeParam = new Signal<object?>("pA", scheduler);
        var disposables = new DisposableBag();

        ReactiveSlotBindings.BindCommand(
            arena, button, ref disposables,
            () => activeCmd.Value,
            () => activeParam.Value,
            scheduler);

        Assert.Equal(1, scheduler.ActiveEffectsCount);
        Assert.Equal(ElementStateFlags.None, arena.GetState(button) & ElementStateFlags.Disabled);
        arena.DispatchEvent(button, EventKind.Click);
        Assert.Equal(["payload-1", "pA"], executedParams);

        // Swap to cmd2 with null param -> CanExecute(null) == false -> Disabled!
        activeCmd.Value = cmd2;
        activeParam.Value = null;
        scheduler.FlushFrame();
        Assert.True((arena.GetState(button) & ElementStateFlags.Disabled) != 0);

        // Update param signal -> enabled automatically!
        activeParam.Value = "pB";
        scheduler.FlushFrame();
        Assert.Equal(ElementStateFlags.None, arena.GetState(button) & ElementStateFlags.Disabled);
        arena.DispatchEvent(button, EventKind.Click);
        Assert.Equal(["payload-1", "pA", "cmd2:pB"], executedParams);

        // cmd2 CanExecuteChanged updates disabled state.
        cmd2Allowed = false;
        cmd2.NotifyCanExecuteChanged();
        Assert.True((arena.GetState(button) & ElementStateFlags.Disabled) != 0);

        disposables.Dispose();
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, activeCmd.SubscriberCount);
        Assert.Equal(0, activeParam.SubscriberCount);
    }

    [Fact]
    public void BindTextInputValue_SyncsTwoWayAndDisposesCleanly()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var input = arena.CreateNode(ElementTag.Input, "NameInput");
        var textSignal = new Signal<string>("Alice", scheduler);
        var disposables = new DisposableBag();

        ReactiveSlotBindings.BindTextInputValue(
            arena, input, ref disposables,
            getter: () => textSignal.Value,
            setter: v => textSignal.Value = v,
            scheduler: scheduler);

        Assert.Equal("Alice", arena.GetText(input));

        // Signal -> Node
        textSignal.Value = "Bob";
        scheduler.FlushFrame();
        Assert.Equal("Bob", arena.GetText(input));

        // Node TextInput event -> Signal
        var inputEvt = new RoutedEvent(EventKind.TextInput, input) { Text = "Charlie" };
        arena.DispatchEvent(inputEvt);
        Assert.Equal("Charlie", textSignal.Value);
        Assert.Equal("Charlie", arena.GetText(input));

        // Dispose stops both directions.
        disposables.Dispose();
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, textSignal.SubscriberCount);

        textSignal.Value = "Ignored";
        scheduler.FlushFrame();
        Assert.Equal("Charlie", arena.GetText(input));
    }

    private readonly record struct ListItem(int Id, string Label);

    private sealed class ParameterRelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null) : ICommand
    {
        public event EventHandler? CanExecuteChanged;
        public bool CanExecute(object? parameter) => canExecute?.Invoke(parameter) ?? true;
        public void Execute(object? parameter) => execute(parameter);
        public void NotifyCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class ReactiveProbeComponent(string name, Signal<int> signal) : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, name);
            var text = ctx.CreateText(root, "", $"{name}-Text");
            var arena = ctx.Arena;
            disposables.Add(new ReactiveEffect(() => arena.SetText(text, $"{name}:{signal.Value}")));
            return root;
        }
    }

    [Fact]
    public void ConditionalSlot_IsolatesBranchSignalReadsAndRollsBackThrowingBranch()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var parent = arena.CreateNode(ElementTag.Div, "Parent");
        var footer = arena.CreateNode(ElementTag.Text, "Footer");
        arena.AppendChild(parent, footer);

        var conditionSignal = new Signal<bool>(true, scheduler);
        var innerReadOnlyDuringMount = new Signal<string>("init", scheduler);
        var conditionEvalCount = 0;
        var disposables = new DisposableBag();

        ReactiveSlotBindings.BindConditional(
            arena,
            parent,
            ref disposables,
            condition: () =>
            {
                conditionEvalCount++;
                return conditionSignal.Value;
            },
            whenTrue: (ref ComponentMountContext ctx, NodeId p, NodeId before, ref DisposableBag _) =>
            {
                // Raw signal read during mount must NOT leak into outer ConditionalSlot effect dependencies!
                var snapshot = innerReadOnlyDuringMount.Value;
                ctx.CreateTextBefore(p, before, snapshot, "Snapshot");
            },
            trailingAnchor: footer,
            scheduler: scheduler);

        Assert.Equal(1, conditionEvalCount);
        Assert.Equal(0, innerReadOnlyDuringMount.SubscriberCount);

        innerReadOnlyDuringMount.Value = "changed";
        scheduler.FlushFrame();
        Assert.Equal(1, conditionEvalCount); // outer effect did NOT re-run!

        disposables.Dispose();

        // Throwing branch mount rolls back partial nodes and disposables cleanly.
        var rollbackFlag = false;
        using var throwingSlot = new AnchorSlot(arena, parent, footer);
        Assert.Throws<InvalidOperationException>(() =>
            throwingSlot.Mount((ref ComponentMountContext ctx, NodeId p, NodeId before, ref DisposableBag d) =>
            {
                d.Add(new ActionDisposable(() => rollbackFlag = true));
                ctx.CreateTextBefore(p, before, "Partial", "Partial");
                throw new InvalidOperationException("mount failed");
            }));

        Assert.True(rollbackFlag);
        Assert.Equal(2, arena.ActiveCount); // only parent & footer remain!
        AssertSiblingChainConsistent(arena, parent, [footer]);
    }

    [Fact]
    public void WowComponent_MountChildInsertBefore_UnmountChild_AndDisposeWithoutUnmount()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        var events = new List<string>();
        var signal = new Signal<int>(1, scheduler);

        var parent = new ManualChildHostComponent();
        parent.Mount(arena, host);

        var second = parent.MountChild(new OwnedChildComponent("Second", signal, scheduler, events), arena, parent.RootNode);
        var first = parent.MountChild(new OwnedChildComponent("First", signal, scheduler, events), arena, parent.RootNode, second.RootNode);

        Assert.Equal(["First", "Second"], CollectChildNames(arena, parent.RootNode));
        Assert.Equal(2, signal.SubscriberCount);

        // UnmountChild removes only the requested child without disturbing siblings.
        Assert.True(parent.UnmountChild(first, arena));
        Assert.Equal(["Second"], CollectChildNames(arena, parent.RootNode));
        Assert.Single(parent.MountedChildren);
        Assert.Equal(1, signal.SubscriberCount);

        // Dispose without Unmount still releases owned child subscriptions cleanly.
        parent.Dispose();
        Assert.Equal(0, signal.SubscriberCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
    }

    [Fact]
    public void KeyedListReconciler_NestedConditionalSlotInsideKeyedItem_MaterializesAtLiveAnchorAndMovesWithItem()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var parent = arena.CreateNode(ElementTag.Div, "List");
        var footer = arena.CreateNode(ElementTag.Text, "Footer");
        arena.AppendChild(parent, footer);

        var itemA = new ToggleListItem(1, "A", new Signal<bool>(false, scheduler), new Signal<bool>(false, scheduler));
        var itemB = new ToggleListItem(2, "B", new Signal<bool>(true, scheduler), new Signal<bool>(false, scheduler));

        using var reconciler = new KeyedListReconciler<ToggleListItem, int>(
            arena,
            parent,
            keySelector: static x => x.Id,
            mountItem: (item, _, ref ctx, p, before, ref itemDisp) =>
            {
                if (item.Id == 1)
                {
                    // Item A has ONLY a nested @if that starts empty (0 nodes at mount time)!
                    var condA = ReactiveSlotBindings.BindConditional(
                        ctx.Arena,
                        p,
                        ref itemDisp,
                        condition: () => item.PrimaryVisible.Value,
                        whenTrue: (ref ComponentMountContext bctx, NodeId bp, NodeId bbefore, ref DisposableBag _) =>
                        {
                            bctx.CreateTextBefore(bp, bbefore, "A-Node", "A-Node");
                        },
                        trailingAnchor: ctx.GetTrailingAnchor(before),
                        scheduler: scheduler);
                    ctx.RegisterNestedSlot(condA);
                }
                else
                {
                    // Item B has a static node followed by a nested @if that initially starts empty and later adds 2 nodes!
                    ctx.CreateTextBefore(p, before, "B-Static", "B-Static");
                    var condB = ReactiveSlotBindings.BindConditional(
                        ctx.Arena,
                        p,
                        ref itemDisp,
                        condition: () => item.ExtraVisible.Value,
                        whenTrue: (ref ComponentMountContext bctx, NodeId bp, NodeId bbefore, ref DisposableBag _) =>
                        {
                            bctx.CreateTextBefore(bp, bbefore, "B-Extra1", "B-Extra1");
                            bctx.CreateTextBefore(bp, bbefore, "B-Extra2", "B-Extra2");
                        },
                        trailingAnchor: ctx.GetTrailingAnchor(before),
                        scheduler: scheduler);
                    ctx.RegisterNestedSlot(condB);
                }
            },
            trailingAnchor: footer);

        // Initial: [A(empty), B(B-Static)] -> arena has [B-Static, Footer].
        reconciler.Reconcile([itemA, itemB]);
        Assert.Equal(["B-Static", "Footer"], CollectChildNames(arena, parent));

        // Reorder while A is still empty: [B, A] -> A's live successor anchor is now Footer!
        reconciler.Reconcile([itemB, itemA]);
        Assert.Equal(["B-Static", "Footer"], CollectChildNames(arena, parent));

        // Now A materializes -> MUST insert AFTER B-Static (before Footer)!
        itemA.PrimaryVisible.Value = true;
        scheduler.FlushFrame();
        Assert.Equal(["B-Static", "A-Node", "Footer"], CollectChildNames(arena, parent));
        var materializedNodeA = CollectChildrenForward(arena, parent)[1];
        Assert.Equal(materializedNodeA, reconciler.GetItemFirstNode(1));

        // Reorder back to [A, B] -> A's dynamically materialized node MUST move BEFORE B-Static with exact NodeId!
        reconciler.Reconcile([itemA, itemB]);
        Assert.Equal(["A-Node", "B-Static", "Footer"], CollectChildNames(arena, parent));
        Assert.Equal(materializedNodeA, CollectChildrenForward(arena, parent)[0]);

        // Materialize B's 2 extra nodes -> MUST insert after B-Static and before Footer!
        itemB.ExtraVisible.Value = true;
        scheduler.FlushFrame();
        Assert.Equal(["A-Node", "B-Static", "B-Extra1", "B-Extra2", "Footer"], CollectChildNames(arena, parent));
        var bNodesBeforeMove = CollectChildrenForward(arena, parent).Skip(1).Take(3).ToArray();

        // Reorder [A, B] -> [B, A] -> ALL 3 nodes of B (static + dynamically materialized) move together before A-Node!
        reconciler.Reconcile([itemB, itemA]);
        Assert.Equal(["B-Static", "B-Extra1", "B-Extra2", "A-Node", "Footer"], CollectChildNames(arena, parent));
        Assert.Equal(bNodesBeforeMove, CollectChildrenForward(arena, parent).Take(3).ToArray());
        Assert.Equal(materializedNodeA, CollectChildrenForward(arena, parent)[3]);

        // Dispose cleans up every node and nested conditional effect with 0 leaks.
        reconciler.Dispose();
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, itemA.PrimaryVisible.SubscriberCount);
        Assert.Equal(0, itemB.ExtraVisible.SubscriberCount);
        Assert.Equal(2, arena.ActiveCount);
        AssertSiblingChainConsistent(arena, parent, [footer]);
    }

    [Fact]
    public void KeyedListReconciler_DeferredBackgroundClearThenAdd_CoalescesWithoutDuplicateKeyCrash()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var parent = arena.CreateNode(ElementTag.Div, "List");
        var footer = arena.CreateNode(ElementTag.Text, "Footer");
        arena.AppendChild(parent, footer);

        var obs = new ObservableCollection<ListItem>
        {
            new(1, "One"),
            new(2, "Two")
        };

        var disposables = new DisposableBag();
        var reconciler = ReactiveSlotBindings.BindObservableList(
            arena,
            parent,
            ref disposables,
            obs,
            keySelector: static x => x.Id,
            mountItem: static (item, _, ref ctx, p, before, ref _) =>
                ctx.CreateTextBefore(p, before, item.Label, $"Item-{item.Id}"),
            trailingAnchor: footer,
            scheduler: scheduler);

        Assert.Equal(["Item-1", "Item-2", "Footer"], CollectChildNames(arena, parent));

        // Background thread runs Clear() followed immediately by Add(10), Add(20), RemoveAt(0) BEFORE FlushFrame!
        Exception? bgError = null;
        var bgThread = new Thread(() =>
        {
            try
            {
                obs.Clear();
                obs.Add(new ListItem(10, "X"));
                obs.Add(new ListItem(20, "Y"));
                obs.RemoveAt(0);
            }
            catch (Exception ex)
            {
                bgError = ex;
            }
        }) { IsBackground = true };
        bgThread.Start();
        bgThread.Join();
        Assert.Null(bgError);

        // UI FlushFrame runs ONE coalesced Reconcile without duplicate-key crash!
        var flushed = scheduler.FlushFrame();
        Assert.Equal(1, flushed);
        Assert.Equal(["Item-20", "Footer"], CollectChildNames(arena, parent));
        Assert.Equal(1, reconciler.Count);

        // Subsequent UI-thread Add still takes the O(1) incremental path!
        var incBefore = reconciler.IncrementalEventCount;
        obs.Add(new ListItem(30, "Z"));
        Assert.Equal(incBefore + 1, reconciler.IncrementalEventCount);
        Assert.Equal(["Item-20", "Item-30", "Footer"], CollectChildNames(arena, parent));

        disposables.Dispose();
        Assert.Equal(2, arena.ActiveCount);
        AssertSiblingChainConsistent(arena, parent, [footer]);
    }

    [Fact]
    public void KeyedListReconciler_ExceptionMidLisReconcile_RecoversPhysicalArenaOrderForRetry()
    {
        var arena = new NodeArena();
        var parent = arena.CreateNode(ElementTag.Div, "List");
        var footer = arena.CreateNode(ElementTag.Text, "Footer");
        arena.AppendChild(parent, footer);

        var throwOnKey = 99;
        using var reconciler = new KeyedListReconciler<ListItem, int>(
            arena,
            parent,
            keySelector: static x => x.Id,
            mountItem: (item, _, ref ctx, p, before, ref _) =>
            {
                if (item.Id == throwOnKey)
                {
                    // Allocate a detached orphan node AND an attached node before throwing to verify full rollback!
                    _ = ctx.CreateElement(ElementTag.Div, "DetachedOrphan");
                    ctx.CreateTextBefore(p, before, "PartialAttached", "PartialAttached");
                    throw new InvalidOperationException("simulated item mount failure");
                }
                ctx.CreateTextBefore(p, before, item.Label, $"Item-{item.Id}");
            },
            trailingAnchor: footer);

        // Start with [1, 2, 3, 4]
        reconciler.Reconcile([new(1, "A"), new(2, "B"), new(3, "C"), new(4, "D")]);
        Assert.Equal(["Item-1", "Item-2", "Item-3", "Item-4", "Footer"], CollectChildNames(arena, parent));

        // Reconcile to [4, 99(THROWS), 2, 50, 1] -> backward pass moves 1, mounts 50, keeps 2, throws on 99 BEFORE moving 4!
        Assert.Throws<InvalidOperationException>(() =>
            reconciler.Reconcile([new(4, "D"), new(99, "Bad"), new(2, "B"), new(50, "Y"), new(1, "A")]));

        // Detached orphan and partial attached node from key 99 MUST be completely rolled back (4 surviving items + parent + footer = 6).
        Assert.Equal(6, arena.ActiveCount);
        Assert.Equal(4, reconciler.Count);

        // _entries order MUST match exact physical NodeArena order [2, 50, 1, 4] (NOT naive compacted [4, 2, 50, 1])!
        var physicalNames = CollectChildNames(arena, parent);
        Assert.Equal(["Item-2", "Item-50", "Item-1", "Item-4", "Footer"], physicalNames);
        Assert.Equal(2, reconciler.GetKeyAt(0));
        Assert.Equal(50, reconciler.GetKeyAt(1));
        Assert.Equal(1, reconciler.GetKeyAt(2));
        Assert.Equal(4, reconciler.GetKeyAt(3));

        // Retry with fixed item 99 -> MUST produce exact target order [4, 99, 2, 50, 1, Footer]!
        throwOnKey = -1;
        reconciler.Reconcile([new(4, "D"), new(99, "Fixed"), new(2, "B"), new(50, "Y"), new(1, "A")]);
        Assert.Equal(["Item-4", "Item-99", "Item-2", "Item-50", "Item-1", "Footer"], CollectChildNames(arena, parent));
        Assert.Equal(7, arena.ActiveCount);

        reconciler.Dispose();
        Assert.Equal(2, arena.ActiveCount);
        AssertSiblingChainConsistent(arena, parent, [footer]);
    }

    [Fact]
    public void DisposableBagAndReconcilerClear_WhenItemThrows_DrainsAllRemainingItemsWithoutLeaks()
    {
        // 1. DisposableBag drains all items in LIFO order even when multiple throw.
        var bagOrder = new List<int>();
        var bag = new DisposableBag();
        bag.Add(new ActionDisposable(() => { bagOrder.Add(1); throw new InvalidOperationException("err-1"); }));
        bag.Add(new ActionDisposable(() => bagOrder.Add(2)));
        bag.Add(new ActionDisposable(() => { bagOrder.Add(3); throw new InvalidOperationException("err-3"); }));
        bag.Add(new ActionDisposable(() => bagOrder.Add(4)));

        var agg = Assert.Throws<AggregateException>(() => bag.Dispose());
        Assert.Equal(2, agg.InnerExceptions.Count);
        Assert.Equal([4, 3, 2, 1], bagOrder);
        Assert.Equal(0, bag.Count);

        // Single throwing item preserves exact original exception type.
        var singleBag = new DisposableBag();
        var singleRan = false;
        singleBag.Add(new ActionDisposable(() => singleRan = true));
        singleBag.Add(new ActionDisposable(() => throw new InvalidOperationException("single-err")));
        Assert.Throws<InvalidOperationException>(() => singleBag.Dispose());
        Assert.True(singleRan);
        Assert.Equal(0, singleBag.Count);

        // 2. KeyedListReconciler.Clear drains every item's disposables and nodes even when an item throws!
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var parent = arena.CreateNode(ElementTag.Div, "List");
        var signal = new Signal<int>(0, scheduler);
        var disposedIds = new List<int>();

        using var reconciler = new KeyedListReconciler<ListItem, int>(
            arena,
            parent,
            keySelector: static x => x.Id,
            mountItem: (item, _, ref ctx, p, before, ref disp) =>
            {
                ctx.CreateTextBefore(p, before, item.Label, $"Item-{item.Id}");
                disp.Add(new ReactiveEffect(() => _ = signal.Value, scheduler));
                disp.Add(new ActionDisposable(() =>
                {
                    disposedIds.Add(item.Id);
                    if (item.Id == 2)
                    {
                        throw new InvalidOperationException("item-2 dispose failed");
                    }
                }));
            });

        reconciler.Reconcile([new(1, "A"), new(2, "B"), new(3, "C")]);
        Assert.Equal(3, scheduler.ActiveEffectsCount);
        Assert.Equal(4, arena.ActiveCount);

        Assert.Throws<InvalidOperationException>(() => reconciler.Clear());

        // All 3 items drained in LIFO order, 0 leaked nodes, 0 leaked effects!
        Assert.Equal([3, 2, 1], disposedIds);
        Assert.Equal(0, reconciler.Count);
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, signal.SubscriberCount);
    }

    [Fact]
    public void WowComponent_MountChildAndScopedChild_WhenBuildThrowsWithDetachedNodes_RollsBackEveryNodeAndEffect()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        var signal = new Signal<int>(7, scheduler);

        using var parent = new ManualChildHostComponent();
        parent.Mount(arena, host);
        var baselineNodes = arena.ActiveCount;

        // 1. WowComponent.MountChild rollback
        Assert.Throws<InvalidOperationException>(() =>
            parent.MountChild(new ThrowingDetachedChildComponent(signal, scheduler), arena, parent.RootNode));

        Assert.Empty(parent.MountedChildren);
        Assert.Equal(baselineNodes, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, signal.SubscriberCount);

        // 2. WowComponent.MountScopedChild rollback
        var scopedBag = new DisposableBag();
        Assert.Throws<InvalidOperationException>(() =>
            WowComponent.MountScopedChild(new ThrowingDetachedChildComponent(signal, scheduler), arena, parent.RootNode, ref scopedBag));

        Assert.Equal(0, scopedBag.Count);
        Assert.Equal(baselineNodes, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, signal.SubscriberCount);

        // 3. ComponentMountContext.MountChild rollback
        Assert.Throws<InvalidOperationException>(() =>
        {
            var ctx = new ComponentMountContext(arena);
            ctx.MountChild(new ThrowingDetachedChildComponent(signal, scheduler), parent.RootNode, ref scopedBag);
        });

        Assert.Equal(0, scopedBag.Count);
        Assert.Equal(baselineNodes, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, signal.SubscriberCount);

        parent.Unmount(arena);
        Assert.Equal(1, arena.ActiveCount);
    }

    [Fact]
    public void WowComponent_UnmountChild_ForeignChildReturnsFalseWithoutUnmountingOrDisposingIt()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        var events = new List<string>();
        var signal = new Signal<int>(1, scheduler);

        using var parentA = new ManualChildHostComponent();
        using var parentB = new ManualChildHostComponent();
        parentA.Mount(arena, host);
        parentB.Mount(arena, host);

        var childA = parentA.MountChild(new ValueEqualChildComponent("SharedKey", signal, scheduler, events), arena, parentA.RootNode);
        var childB = parentB.MountChild(new ValueEqualChildComponent("SharedKey", signal, scheduler, events), arena, parentB.RootNode);

        // childA.Equals(childB) is true by value, yet parentA does NOT own childB (reference equality guard!).
        Assert.True(childA.Equals(childB));
        Assert.False(parentA.UnmountChild(childB, arena));

        // childB MUST remain completely untouched, alive, and subscribed!
        Assert.True(arena.IsAlive(childB.RootNode));
        Assert.False(childB.RootNode.IsNone);
        Assert.Empty(events);
        Assert.Single(parentA.MountedChildren);
        Assert.Single(parentB.MountedChildren);
        Assert.Equal(2, signal.SubscriberCount);
        Assert.Equal(2, scheduler.ActiveEffectsCount);

        // Unmounting childB from its actual owner parentB succeeds cleanly.
        Assert.True(parentB.UnmountChild(childB, arena));
        Assert.False(arena.IsAlive(childB.RootNode));
        Assert.Equal(1, signal.SubscriberCount);
        Assert.True(arena.IsAlive(childA.RootNode));

        parentA.Unmount(arena);
        parentB.Unmount(arena);
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
    }

    private sealed class ToggleListItem(int id, string name, Signal<bool> primaryVisible, Signal<bool> extraVisible)
    {
        public int Id { get; } = id;
        public string Name { get; } = name;
        public Signal<bool> PrimaryVisible { get; } = primaryVisible;
        public Signal<bool> ExtraVisible { get; } = extraVisible;
    }

    private sealed class ThrowingDetachedChildComponent(Signal<int> signal, ReactiveScheduler scheduler) : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var orphanRoot = ctx.CreateElement(ElementTag.Div, "OrphanRoot");
            _ = ctx.CreateText(orphanRoot, "OrphanChild", "OrphanChild");
            disposables.Add(new ReactiveEffect(() => _ = signal.Value, scheduler));
            MountChild(new OwnedChildComponent("GrandChildBeforeThrow", signal, scheduler, []), ctx.Arena, orphanRoot);
            throw new InvalidOperationException("build failed before returning root");
        }
    }

    private sealed class ValueEqualChildComponent(
        string key,
        Signal<int> signal,
        ReactiveScheduler scheduler,
        List<string> events) : WowComponent
    {
        private readonly string _key = key;

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, _key);
            disposables.Add(new ReactiveEffect(() => _ = signal.Value, scheduler));
            return root;
        }

        protected override void OnUnmounting() => events.Add($"{_key}:OnUnmounting");

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                events.Add($"{_key}:Dispose");
            }
        }

        public override bool Equals(object? obj) => obj is ValueEqualChildComponent other && other._key == _key;
        public override int GetHashCode() => _key.GetHashCode(StringComparison.Ordinal);
    }

    private sealed class ManualChildHostComponent : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
            => ctx.CreateElement(ElementTag.Div, "ManualHost");
    }

    private sealed class OwnedChildComponent : WowComponent
    {
        private readonly string _name;
        private readonly Signal<int> _signal;
        private readonly ReactiveScheduler _scheduler;
        private readonly List<string> _events;
        private readonly OwnedChildComponent? _nestedChild;

        public OwnedChildComponent(
            string name,
            Signal<int> signal,
            ReactiveScheduler scheduler,
            List<string> events,
            OwnedChildComponent? nestedChild = null)
        {
            _name = name;
            _signal = signal;
            _scheduler = scheduler;
            _events = events;
            _nestedChild = nestedChild;
            Title = name;
        }

        public string Title { get; set; }

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, _name);
            disposables.Add(new ReactiveEffect(() => _ = _signal.Value, _scheduler));
            if (_nestedChild is not null)
            {
                MountChild(_nestedChild, ctx.Arena, root);
            }
            return root;
        }

        public override void OnParametersUpdated()
            => _events.Add($"{_name}:OnParametersUpdated({Title})");

        protected override void OnUnmounting() => _events.Add($"{_name}:OnUnmounting");

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                _events.Add($"{_name}:Dispose");
            }
        }
    }

    private sealed class OwnedParentCard(
        Signal<int> signal,
        ReactiveScheduler scheduler,
        List<string> events) : WowComponent
    {
        public OwnedChildComponent? ChildA { get; private set; }
        public OwnedChildComponent? ChildB { get; private set; }

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var card = ctx.CreateElement(ElementTag.Div, "Card");

            // Named "header" slot
            MountSlot("header", ref ctx, card, ref disposables);

            // Default slot
            MountSlot(ref ctx, card, ref disposables);

            // Owned child components (with grandchild inside ChildA)
            var grandChild = new OwnedChildComponent("GrandChild", signal, scheduler, events);
            ChildA = MountChild(new OwnedChildComponent("ChildA", signal, scheduler, events, grandChild), ctx.Arena, card);
            ChildB = MountChild(new OwnedChildComponent("ChildB", signal, scheduler, events), ctx.Arena, card);

            // Named "footer" slot with fallback content
            MountSlot(
                "footer",
                ref ctx,
                card,
                ref disposables,
                fallback: static (ref ComponentMountContext fctx, NodeId p, NodeId before, ref DisposableBag _) =>
                {
                    fctx.CreateTextBefore(p, before, "Default Footer", "FallbackFooter");
                });

            return card;
        }

        protected override void OnUnmounting() => events.Add("Card:OnUnmounting");
    }
}

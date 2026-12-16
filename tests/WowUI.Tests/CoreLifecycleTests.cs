using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.Reactive;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Acceptance tests for M1-05: component lifecycle order (Build / OnMounted / OnUnmounting / Dispose),
/// nested child component trees, DisposableBag LIFO teardown, and zero residual subscriptions after unmount.
/// </summary>
public sealed class CoreLifecycleTests
{
    [Fact]
    public void DisposableBag_DisposesInLifoOrder_ClearsCount_AndIsIdempotent()
    {
        var empty = default(DisposableBag);
        Assert.Equal(0, empty.Count);
        empty.Dispose();

        var disposedOrder = new List<int>();
        var bag = new DisposableBag();
        bag.Add(new ActionDisposable(() => disposedOrder.Add(1)));
        bag.Add(new ActionDisposable(() => disposedOrder.Add(2)));
        bag.Add(new ActionDisposable(() => disposedOrder.Add(3)));
        bag.Add(new ActionDisposable(() => disposedOrder.Add(4)));

        Assert.Equal(4, bag.Count);

        bag.Dispose();
        Assert.Equal([4, 3, 2, 1], disposedOrder);
        Assert.Equal(0, bag.Count);

        // Second dispose must be a no-op and never double-dispose items.
        bag.Dispose();
        Assert.Equal([4, 3, 2, 1], disposedOrder);
    }

    [Fact]
    public void SingleComponent_MountUnmountDispose_InvokesHooksAndReleasesSubscriptionsInOrder()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var hostRoot = arena.CreateNode(ElementTag.Root, "HostRoot");
        var signal = new Signal<int>(1, scheduler);
        var events = new List<string>();

        var component = new TrackingLeafComponent("Leaf", signal, scheduler, events);

        var mountedRoot = component.Mount(arena, hostRoot);

        Assert.False(mountedRoot.IsNone);
        Assert.Equal(mountedRoot, component.RootNode);
        Assert.True(arena.IsAlive(mountedRoot));
        Assert.Equal(hostRoot, arena.GetTopology(mountedRoot).Parent);
        Assert.True(component.ParentWasAttachedInOnMounted);
        Assert.Equal(1, signal.SubscriberCount);
        Assert.Equal(1, scheduler.ActiveEffectsCount);
        Assert.Equal(["Leaf:Build", "Leaf:Effect(1)", "Leaf:OnMounted"], events);

        signal.Value = 2;
        scheduler.FlushFrame();
        Assert.Equal("Leaf:2", arena.GetText(component.TextNode));

        component.Unmount(arena);

        Assert.True(component.NodeWasAliveInOnUnmounting);
        Assert.True(component.RootNode.IsNone);
        Assert.False(arena.IsAlive(mountedRoot));
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, signal.SubscriberCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);

        component.Dispose();

        Assert.Equal(
            [
                "Leaf:Build",
                "Leaf:Effect(1)",
                "Leaf:OnMounted",
                "Leaf:Effect(2)",
                "Leaf:OnUnmounting",
                "Leaf:BagItem2",
                "Leaf:BagItem1",
                "Leaf:Dispose"
            ],
            events);

        // Post-unmount mutations must not trigger any effect.
        signal.Value = 3;
        scheduler.FlushFrame();
        Assert.Equal(0, signal.SubscriberCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.DoesNotContain("Leaf:Effect(3)", events);
    }

    [Fact]
    public void NestedComponentTree_MountAndUnmountOrder_FollowsBottomUpMountAndTopDownLifoTeardown()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var hostRoot = arena.CreateNode(ElementTag.Root, "HostRoot");
        var sharedSignal = new Signal<int>(10, scheduler);
        var events = new List<string>();

        var grandChild = new TrackingLeafComponent("GrandChild", sharedSignal, scheduler, events);
        var childA = new TrackingParentComponent("ChildA", sharedSignal, scheduler, events, [grandChild]);
        var childB = new TrackingLeafComponent("ChildB", sharedSignal, scheduler, events);
        var parent = new TrackingParentComponent("Parent", sharedSignal, scheduler, events, [childA, childB]);

        parent.Mount(arena, hostRoot);

        // Mount order: parent builds -> children build & mount bottom-up -> parent OnMounted last.
        Assert.Equal(
            [
                "Parent:Build",
                "Parent:Effect(10)",
                "ChildA:Build",
                "ChildA:Effect(10)",
                "GrandChild:Build",
                "GrandChild:Effect(10)",
                "GrandChild:OnMounted",
                "ChildA:OnMounted",
                "ChildB:Build",
                "ChildB:Effect(10)",
                "ChildB:OnMounted",
                "Parent:OnMounted"
            ],
            events);

        Assert.Equal(4, sharedSignal.SubscriberCount);
        Assert.Equal(4, scheduler.ActiveEffectsCount);
        Assert.True(arena.ActiveCount > 1);

        var parentNode = parent.RootNode;
        var childANode = childA.RootNode;
        var childBNode = childB.RootNode;
        var grandChildNode = grandChild.RootNode;

        // Verify live updates reach every mounted level.
        events.Clear();
        sharedSignal.Value = 20;
        scheduler.FlushFrame();
        Assert.Equal(["Parent:Effect(20)", "ChildA:Effect(20)", "GrandChild:Effect(20)", "ChildB:Effect(20)"], events);

        // Unmount parent -> top-down OnUnmounting with LIFO DisposableBag teardown (ChildB before ChildA -> GrandChild).
        events.Clear();
        parent.Unmount(arena);
        parent.Dispose();

        Assert.Equal(
            [
                "Parent:OnUnmounting",
                "ChildB:OnUnmounting",
                "ChildB:BagItem2",
                "ChildB:BagItem1",
                "ChildB:Dispose",
                "ChildA:OnUnmounting",
                "GrandChild:OnUnmounting",
                "GrandChild:BagItem2",
                "GrandChild:BagItem1",
                "GrandChild:Dispose",
                "ChildA:Dispose",
                "Parent:Dispose"
            ],
            events);

        // Zero leaked subscriptions, zero leaked effects, and zero leaked arena nodes across the whole tree.
        Assert.Equal(0, sharedSignal.SubscriberCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(1, arena.ActiveCount);
        Assert.True(parent.RootNode.IsNone);
        Assert.True(childA.RootNode.IsNone);
        Assert.True(childB.RootNode.IsNone);
        Assert.True(grandChild.RootNode.IsNone);
        Assert.False(arena.IsAlive(parentNode));
        Assert.False(arena.IsAlive(childANode));
        Assert.False(arena.IsAlive(childBNode));
        Assert.False(arena.IsAlive(grandChildNode));

        events.Clear();
        sharedSignal.Value = 30;
        scheduler.FlushFrame();
        Assert.Empty(events);
    }

    [Fact]
    public void Unmount_WhenOnUnmountingThrows_StillDisposesSubscriptionsAndDestroysSubtree()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var hostRoot = arena.CreateNode(ElementTag.Root, "HostRoot");
        var signal = new Signal<int>(0, scheduler);

        using var component = new ThrowingUnmountComponent(signal, scheduler);
        var node = component.Mount(arena, hostRoot);

        Assert.Equal(1, signal.SubscriberCount);
        Assert.Equal(1, scheduler.ActiveEffectsCount);
        Assert.True(arena.IsAlive(node));

        Assert.Throws<InvalidOperationException>(() => component.Unmount(arena));

        // Despite OnUnmounting throwing, finally block must release subscriptions and destroy retained nodes.
        Assert.True(component.RootNode.IsNone);
        Assert.False(arena.IsAlive(node));
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, signal.SubscriberCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
    }

    [Fact]
    public void Unmount_CalledTwice_IsIdempotent_AndInvokesOnUnmountingOnce()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var hostRoot = arena.CreateNode(ElementTag.Root, "HostRoot");
        var signal = new Signal<int>(0, scheduler);
        var events = new List<string>();

        using var component = new TrackingLeafComponent("Once", signal, scheduler, events);
        component.Mount(arena, hostRoot);

        component.Unmount(arena);
        component.Unmount(arena);

        Assert.Equal(1, events.Count(static e => e == "Once:OnUnmounting"));
        Assert.Equal(1, events.Count(static e => e == "Once:BagItem1"));
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, signal.SubscriberCount);
    }

    [Fact]
    public void DisposeWithoutUnmount_StillReleasesAllComponentSubscriptions()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var hostRoot = arena.CreateNode(ElementTag.Root, "HostRoot");
        var signal = new Signal<int>(1, scheduler);
        var events = new List<string>();

        var component = new TrackingLeafComponent("DisposeOnly", signal, scheduler, events);
        component.Mount(arena, hostRoot);
        Assert.Equal(1, signal.SubscriberCount);
        Assert.Equal(1, scheduler.ActiveEffectsCount);

        component.Dispose();

        Assert.Equal(0, signal.SubscriberCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);

        events.Clear();
        signal.Value = 2;
        scheduler.FlushFrame();
        Assert.Empty(events);
    }

    [Fact]
    public void CompiledWowUiComponent_RepeatedMountAndUnmountCycles_LeaveZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var hostRoot = arena.CreateNode(ElementTag.Root, "HostRoot");

        for (var i = 0; i < 50; i++)
        {
            CounterCard card;
            using (scheduler.EnterScope())
            {
                card = new CounterCard { Heading = $"Card-{i}" };
                card.Mount(arena, hostRoot);
            }

            Assert.True(scheduler.ActiveEffectsCount > 0);
            Assert.True(card.ClickCount.SubscriberCount > 0);

            card.Increment();
            scheduler.FlushFrame();

            card.Unmount(arena);
            card.Dispose();

            Assert.Equal(1, arena.ActiveCount);
            Assert.Equal(0, scheduler.ActiveEffectsCount);
            Assert.Equal(0, card.ClickCount.SubscriberCount);
            Assert.Equal(0, card.IsHighlighted.SubscriberCount);
        }
    }

    [Fact]
    public void MountAndUnmount_NullArena_ThrowArgumentNullException()
    {
        var scheduler = new ReactiveScheduler();
        var signal = new Signal<int>(0, scheduler);
        using var component = new TrackingLeafComponent("NullCheck", signal, scheduler, []);

        Assert.Throws<ArgumentNullException>(() => component.Mount(null!, NodeId.None));
        Assert.Throws<ArgumentNullException>(() => component.Unmount(null!));
    }

    private sealed class TrackingLeafComponent(
        string name,
        Signal<int> signal,
        ReactiveScheduler scheduler,
        List<string> events) : WowComponent
    {
        private NodeArena? _arena;
        public NodeId TextNode { get; private set; } = NodeId.None;
        public bool ParentWasAttachedInOnMounted { get; private set; }
        public bool NodeWasAliveInOnUnmounting { get; private set; }

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            _arena = ctx.Arena;
            events.Add($"{name}:Build");
            var div = ctx.CreateElement(ElementTag.Div, name);
            TextNode = ctx.CreateText(div, "", $"{name}-Text");

            disposables.Add(new ActionDisposable(() => events.Add($"{name}:BagItem1")));
            var arena = ctx.Arena;
            var textNode = TextNode;
            disposables.Add(new ReactiveEffect(() =>
            {
                var v = signal.Value;
                events.Add($"{name}:Effect({v})");
                arena.SetText(textNode, $"{name}:{v}");
            }, scheduler));
            disposables.Add(new ActionDisposable(() => events.Add($"{name}:BagItem2")));

            return div;
        }

        protected override void OnMounted()
        {
            ParentWasAttachedInOnMounted = _arena is not null && !_arena.GetTopology(RootNode).Parent.IsNone;
            events.Add($"{name}:OnMounted");
        }

        protected override void OnUnmounting()
        {
            NodeWasAliveInOnUnmounting = _arena is not null && _arena.IsAlive(RootNode);
            events.Add($"{name}:OnUnmounting");
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                events.Add($"{name}:Dispose");
            }
        }
    }

    private sealed class TrackingParentComponent(
        string name,
        Signal<int> signal,
        ReactiveScheduler scheduler,
        List<string> events,
        IReadOnlyList<WowComponent> children) : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            events.Add($"{name}:Build");
            var container = ctx.CreateElement(ElementTag.Div, name);

            disposables.Add(new ReactiveEffect(() =>
            {
                var v = signal.Value;
                events.Add($"{name}:Effect({v})");
            }, scheduler));

            var arena = ctx.Arena;
            foreach (var child in children)
            {
                child.Mount(arena, container);
                var capturedChild = child;
                disposables.Add(new ActionDisposable(() =>
                {
                    capturedChild.Unmount(arena);
                    capturedChild.Dispose();
                }));
            }

            return container;
        }

        protected override void OnMounted() => events.Add($"{name}:OnMounted");

        protected override void OnUnmounting() => events.Add($"{name}:OnUnmounting");

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                events.Add($"{name}:Dispose");
            }
        }
    }

    private sealed class ThrowingUnmountComponent(Signal<int> signal, ReactiveScheduler scheduler) : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "Throwing");
            disposables.Add(new ReactiveEffect(() => _ = signal.Value, scheduler));
            return root;
        }

        protected override void OnUnmounting() => throw new InvalidOperationException("unmount failed");
    }
}

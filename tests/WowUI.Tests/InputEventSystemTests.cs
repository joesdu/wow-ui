using WowUI.Core;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Acceptance tests for M5-01: 3-phase event dispatch (Capture -> Target -> Bubble),
/// StopPropagation / StopImmediatePropagation / PreventDefault, non-bubbling PointerEnter/PointerLeave
/// transitions across LCA boundaries, pointer capture, and legacy BindEvent/DispatchEvent compatibility.
/// </summary>
public sealed class InputEventSystemTests
{
    [Fact]
    public void DispatchEvent_ExecutesCaptureTargetBubbleInExactOrder()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var panel = arena.CreateNode(ElementTag.Div, "Panel");
        var button = arena.CreateNode(ElementTag.Button, "Button");
        arena.AppendChild(root, panel);
        arena.AppendChild(panel, button);

        var trace = new List<string>();
        void Record(string name, RoutedEvent e)
            => trace.Add($"{name}:{e.Phase}:cur={arena.GetDebugName(e.CurrentTarget)}:tgt={arena.GetDebugName(e.Target)}");

        arena.AddEventListener(root, EventKind.Click, e => Record("root-cap", e), useCapture: true);
        arena.AddEventListener(root, EventKind.Click, e => Record("root-bub", e), useCapture: false);
        arena.AddEventListener(panel, EventKind.Click, e => Record("panel-cap", e), useCapture: true);
        arena.AddEventListener(panel, EventKind.Click, e => Record("panel-bub", e), useCapture: false);
        // At Target phase, both bubble and capture listeners fire in registration order.
        arena.AddEventListener(button, EventKind.Click, e => Record("btn-first-bub", e), useCapture: false);
        arena.AddEventListener(button, EventKind.Click, e => Record("btn-second-cap", e), useCapture: true);

        var evt = new RoutedEvent(EventKind.Click, button)
        {
            PointerX = 42f,
            PointerY = 24f,
            ClickCount = 1
        };

        Assert.True(arena.DispatchEvent(evt));
        Assert.Equal(EventPhase.None, evt.Phase);
        Assert.Equal(NodeId.None, evt.CurrentTarget);
        Assert.Equal(button, evt.Target);
        Assert.Equal(
        [
            "root-cap:Capture:cur=Root:tgt=Button",
            "panel-cap:Capture:cur=Panel:tgt=Button",
            "btn-first-bub:Target:cur=Button:tgt=Button",
            "btn-second-cap:Target:cur=Button:tgt=Button",
            "panel-bub:Bubble:cur=Panel:tgt=Button",
            "root-bub:Bubble:cur=Root:tgt=Button"
        ], trace);
    }

    [Fact]
    public void StopPropagation_InCapturePhase_BlocksTargetAndBubble_AllowsSameNodeListeners()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var panel = arena.CreateNode(ElementTag.Div, "Panel");
        var button = arena.CreateNode(ElementTag.Button, "Button");
        arena.AppendChild(root, panel);
        arena.AppendChild(panel, button);

        var trace = new List<string>();
        arena.AddEventListener(root, EventKind.Click, e =>
        {
            trace.Add("root-cap-1");
            e.StopPropagation();
        }, useCapture: true);
        arena.AddEventListener(root, EventKind.Click, _ => trace.Add("root-cap-2"), useCapture: true);
        arena.AddEventListener(panel, EventKind.Click, _ => trace.Add("panel-cap"), useCapture: true);
        arena.AddEventListener(button, EventKind.Click, _ => trace.Add("btn-target"), useCapture: false);
        arena.AddEventListener(panel, EventKind.Click, _ => trace.Add("panel-bub"), useCapture: false);
        arena.AddEventListener(root, EventKind.Click, _ => trace.Add("root-bub"), useCapture: false);

        var evt = new RoutedEvent(EventKind.Click, button);
        Assert.True(arena.DispatchEvent(evt));
        Assert.True(evt.IsPropagationStopped);
        Assert.False(evt.IsImmediatePropagationStopped);
        Assert.Equal(["root-cap-1", "root-cap-2"], trace);
    }

    [Fact]
    public void StopPropagation_InTargetAndBubblePhases_StopsAncestors()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var panel = arena.CreateNode(ElementTag.Div, "Panel");
        var button = arena.CreateNode(ElementTag.Button, "Button");
        arena.AppendChild(root, panel);
        arena.AppendChild(panel, button);

        var targetTrace = new List<string>();
        arena.AddEventListener(root, EventKind.PointerDown, _ => targetTrace.Add("root-cap"), useCapture: true);
        arena.AddEventListener(button, EventKind.PointerDown, e =>
        {
            targetTrace.Add("btn-1");
            e.StopPropagation();
        });
        arena.AddEventListener(button, EventKind.PointerDown, _ => targetTrace.Add("btn-2"));
        arena.AddEventListener(panel, EventKind.PointerDown, _ => targetTrace.Add("panel-bub"));
        arena.AddEventListener(root, EventKind.PointerDown, _ => targetTrace.Add("root-bub"));

        var downEvt = new RoutedEvent(EventKind.PointerDown, button);
        Assert.True(arena.DispatchEvent(downEvt));
        Assert.Equal(["root-cap", "btn-1", "btn-2"], targetTrace);

        // Stop during bubble at panel -> root bubble never fires.
        var bubbleTrace = new List<string>();
        arena.AddEventListener(button, EventKind.DoubleClick, _ => bubbleTrace.Add("btn"));
        arena.AddEventListener(panel, EventKind.DoubleClick, e =>
        {
            bubbleTrace.Add("panel");
            e.StopPropagation();
        });
        arena.AddEventListener(root, EventKind.DoubleClick, _ => bubbleTrace.Add("root"));

        var dblEvt = new RoutedEvent(EventKind.DoubleClick, button) { ClickCount = 2 };
        Assert.True(arena.DispatchEvent(dblEvt));
        Assert.Equal(["btn", "panel"], bubbleTrace);
    }

    [Fact]
    public void StopImmediatePropagation_BlocksSameNodeRemainingListenersAndSubsequentPhases()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var button = arena.CreateNode(ElementTag.Button, "Button");
        arena.AppendChild(root, button);

        var trace = new List<string>();
        arena.AddEventListener(button, EventKind.Click, e =>
        {
            trace.Add("btn-1");
            e.StopImmediatePropagation();
        });
        arena.AddEventListener(button, EventKind.Click, _ => trace.Add("btn-2"));
        arena.BindEvent(button, EventKind.Click, () => trace.Add("btn-legacy"));
        arena.AddEventListener(root, EventKind.Click, _ => trace.Add("root-bub"));

        var evt = new RoutedEvent(EventKind.Click, button);
        Assert.True(arena.DispatchEvent(evt));
        Assert.True(evt.IsPropagationStopped);
        Assert.True(evt.IsImmediatePropagationStopped);
        Assert.Equal(["btn-1"], trace);
    }

    [Fact]
    public void PreventDefault_RespectsCancelableFlag()
    {
        var arena = new NodeArena(16);
        var node = arena.CreateNode(ElementTag.Button, "Btn");
        arena.AddEventListener(node, EventKind.Click, e => e.PreventDefault());

        var cancelable = new RoutedEvent(EventKind.Click, node, cancelable: true);
        arena.DispatchEvent(cancelable);
        Assert.True(cancelable.IsDefaultPrevented);

        var nonCancelable = new RoutedEvent(EventKind.Click, node, cancelable: false);
        arena.DispatchEvent(nonCancelable);
        Assert.False(nonCancelable.IsDefaultPrevented);
    }

    [Fact]
    public void PointerEnterAndLeave_NonBubblingTransitionsAcrossLcaBoundary()
    {
        var arena = new NodeArena(32);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var panelA = arena.CreateNode(ElementTag.Div, "PanelA");
        var btnA = arena.CreateNode(ElementTag.Button, "BtnA");
        var panelB = arena.CreateNode(ElementTag.Div, "PanelB");
        var btnB = arena.CreateNode(ElementTag.Button, "BtnB");

        arena.AppendChild(root, panelA);
        arena.AppendChild(panelA, btnA);
        arena.AppendChild(root, panelB);
        arena.AppendChild(panelB, btnB);

        var log = new List<string>();
        void Hook(NodeId node)
        {
            var name = arena.GetDebugName(node);
            arena.AddEventListener(node, EventKind.PointerEnter, e =>
            {
                Assert.False(e.Bubbles);
                Assert.Equal(EventPhase.Target, e.Phase);
                Assert.Equal(node, e.Target);
                var rel = e.RelatedTarget.IsNone ? "None" : arena.GetDebugName(e.RelatedTarget);
                log.Add($"enter:{name}(from={rel})");
            });
            arena.AddEventListener(node, EventKind.PointerLeave, e =>
            {
                Assert.False(e.Bubbles);
                Assert.Equal(EventPhase.Target, e.Phase);
                Assert.Equal(node, e.Target);
                var rel = e.RelatedTarget.IsNone ? "None" : arena.GetDebugName(e.RelatedTarget);
                log.Add($"leave:{name}(to={rel})");
            });
        }

        Hook(root);
        Hook(panelA);
        Hook(btnA);
        Hook(panelB);
        Hook(btnB);

        // 1. None -> BtnA: enters outermost to innermost (Root -> PanelA -> BtnA), zero bubbling duplicates.
        arena.UpdatePointerHover(btnA, 10f, 10f);
        Assert.Equal(["enter:Root(from=None)", "enter:PanelA(from=None)", "enter:BtnA(from=None)"], log);
        Assert.True((arena.GetState(root) & ElementStateFlags.Hover) != 0);
        Assert.True((arena.GetState(panelA) & ElementStateFlags.Hover) != 0);
        Assert.True((arena.GetState(btnA) & ElementStateFlags.Hover) != 0);
        Assert.Equal(btnA, arena.GetHoveredNode());

        // 2. Moving within BtnA is a no-op.
        log.Clear();
        arena.UpdatePointerHover(btnA, 12f, 12f);
        Assert.Empty(log);

        // 3. BtnA -> PanelA: leaves ONLY BtnA; PanelA & Root remain hovered without re-entering.
        arena.UpdatePointerHover(panelA, 5f, 5f);
        Assert.Equal(["leave:BtnA(to=PanelA)"], log);
        Assert.Equal(ElementStateFlags.None, arena.GetState(btnA) & ElementStateFlags.Hover);
        Assert.True((arena.GetState(panelA) & ElementStateFlags.Hover) != 0);
        Assert.True((arena.GetState(root) & ElementStateFlags.Hover) != 0);

        // 4. PanelA -> BtnA -> BtnB (cross-branch across LCA=Root):
        arena.UpdatePointerHover(btnA, 10f, 10f);
        log.Clear();
        arena.UpdatePointerHover(btnB, 100f, 10f);
        Assert.Equal(
        [
            "leave:BtnA(to=BtnB)",
            "leave:PanelA(to=BtnB)",
            "enter:PanelB(from=BtnA)",
            "enter:BtnB(from=BtnA)"
        ], log);
        Assert.Equal(ElementStateFlags.None, arena.GetState(panelA) & ElementStateFlags.Hover);
        Assert.Equal(ElementStateFlags.None, arena.GetState(btnA) & ElementStateFlags.Hover);
        Assert.True((arena.GetState(root) & ElementStateFlags.Hover) != 0);
        Assert.True((arena.GetState(panelB) & ElementStateFlags.Hover) != 0);
        Assert.True((arena.GetState(btnB) & ElementStateFlags.Hover) != 0);

        // 5. BtnB -> None: leaves innermost to outermost (BtnB -> PanelB -> Root).
        log.Clear();
        arena.UpdatePointerHover(NodeId.None);
        Assert.Equal(["leave:BtnB(to=None)", "leave:PanelB(to=None)", "leave:Root(to=None)"], log);
        Assert.Equal(ElementStateFlags.None, arena.GetState(root) & ElementStateFlags.Hover);
        Assert.Equal(NodeId.None, arena.GetHoveredNode());
    }

    [Fact]
    public void PointerCapture_RedirectsPointerEventsAndConstrainsHoverUntilReleased()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var slider = arena.CreateNode(ElementTag.Div, "Slider");
        var outside = arena.CreateNode(ElementTag.Button, "Outside");
        arena.AppendChild(root, slider);
        arena.AppendChild(root, outside);

        var log = new List<string>();
        arena.AddEventListener(root, EventKind.PointerMove, e => log.Add($"root-cap:{arena.GetDebugName(e.Target)}"), useCapture: true);
        arena.AddEventListener(slider, EventKind.GotPointerCapture, e => log.Add($"got:{e.PointerId}"));
        arena.AddEventListener(slider, EventKind.LostPointerCapture, e => log.Add($"lost:{e.PointerId}"));
        arena.AddEventListener(slider, EventKind.PointerMove, e => log.Add($"slider-move:{e.PointerX},{e.PointerY}"));
        arena.AddEventListener(outside, EventKind.PointerMove, _ => log.Add("outside-move"));
        arena.AddEventListener(outside, EventKind.PointerEnter, _ => log.Add("outside-enter"));

        arena.UpdatePointerHover(slider);
        arena.SetPointerCapture(slider, pointerId: 1);
        Assert.True(arena.HasPointerCapture(slider, pointerId: 1));
        Assert.False(arena.HasPointerCapture(slider, pointerId: 0));
        Assert.Equal(slider, arena.GetPointerCapture(pointerId: 1));
        Assert.Equal(slider, arena.ResolvePointerTarget(outside, pointerId: 1));
        Assert.Equal(outside, arena.ResolvePointerTarget(outside, pointerId: 0));

        // Pointer 1 moves over 'outside' and even off-root (NodeId.None): still redirected to 'slider'.
        var moveOverOutside = new RoutedEvent(EventKind.PointerMove, outside) { PointerId = 1, PointerX = 200f, PointerY = 50f };
        arena.DispatchEvent(moveOverOutside);
        Assert.Equal(slider, moveOverOutside.Target);

        var moveOffWindow = new RoutedEvent(EventKind.PointerMove, NodeId.None) { PointerId = 1, PointerX = -30f, PointerY = 50f };
        arena.DispatchEvent(moveOffWindow);
        Assert.Equal(slider, moveOffWindow.Target);

        // Hover while pointer 1 is captured must not enter 'outside'.
        arena.UpdatePointerHover(outside, pointerId: 1);
        Assert.Equal(slider, arena.GetHoveredNode(pointerId: 1));

        // Pointer 0 (not captured) still routes directly to 'outside'.
        var otherPointerMove = new RoutedEvent(EventKind.PointerMove, outside) { PointerId = 0, PointerX = 10f, PointerY = 10f };
        arena.DispatchEvent(otherPointerMove);

        // Wrong node cannot release pointer 1 capture.
        Assert.False(arena.ReleasePointerCapture(outside, pointerId: 1));
        Assert.True(arena.HasPointerCapture(slider, pointerId: 1));

        // Releasing capture restores normal routing & hover.
        Assert.True(arena.ReleasePointerCapture(slider, pointerId: 1));
        Assert.False(arena.HasPointerCapture(slider, pointerId: 1));
        Assert.Equal(NodeId.None, arena.GetPointerCapture(pointerId: 1));

        arena.UpdatePointerHover(outside, pointerId: 1);
        Assert.Equal(outside, arena.GetHoveredNode(pointerId: 1));

        Assert.Equal(
        [
            "got:1",
            "root-cap:Slider",
            "slider-move:200,50",
            "root-cap:Slider",
            "slider-move:-30,50",
            "root-cap:Outside",
            "outside-move",
            "lost:1",
            "outside-enter"
        ], log);
    }

    [Fact]
    public void PointerCapture_TransferAndDestroyCleanup_WorkSafely()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var a = arena.CreateNode(ElementTag.Div, "A");
        var b = arena.CreateNode(ElementTag.Div, "B");
        arena.AppendChild(root, a);
        arena.AppendChild(root, b);

        var log = new List<string>();
        arena.AddEventListener(a, EventKind.GotPointerCapture, _ => log.Add("got:A"));
        arena.AddEventListener(a, EventKind.LostPointerCapture, e => log.Add($"lost:A->{(e.RelatedTarget == b ? "B" : "?")}"));
        arena.AddEventListener(b, EventKind.GotPointerCapture, _ => log.Add("got:B"));

        arena.SetPointerCapture(a);
        arena.SetPointerCapture(b);
        Assert.Equal(["got:A", "lost:A->B", "got:B"], log);
        Assert.Equal(b, arena.GetPointerCapture());

        // Destroying captured node B clears capture cleanly without throwing.
        arena.DestroySubtree(b);
        Assert.Equal(NodeId.None, arena.GetPointerCapture());
        Assert.False(arena.HasPointerCapture(b));
        Assert.Equal(a, arena.ResolvePointerTarget(a));
    }

    [Fact]
    public void ListenerMutationDuringDispatch_AndDeepTreePoolPath_AreSafe()
    {
        var arena = new NodeArena(128);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var current = root;
        for (var i = 0; i < 80; i++)
        {
            var next = arena.CreateNode(ElementTag.Div, $"Depth{i}");
            arena.AppendChild(current, next);
            current = next;
        }

        var invoked = new List<string>();
        Action<RoutedEvent>? second = null;
        second = _ => invoked.Add("second");

        arena.AddEventListener(root, EventKind.Click, _ => invoked.Add("root-cap"), useCapture: true);
        arena.AddEventListener(current, EventKind.Click, _ =>
        {
            invoked.Add("first");
            arena.RemoveEventListener(current, EventKind.Click, second);
            arena.AddEventListener(current, EventKind.Click, _ => invoked.Add("late-added"));
        });
        arena.AddEventListener(current, EventKind.Click, second);
        arena.AddEventListener(root, EventKind.Click, _ => invoked.Add("root-bub"));

        var evt = new RoutedEvent(EventKind.Click, current);
        Assert.True(arena.DispatchEvent(evt));
        Assert.Equal(["root-cap", "first", "root-bub"], invoked);

        // Reuse RoutedEvent via Reset for a second dispatch (now 'late-added' runs, 'second' does not).
        invoked.Clear();
        evt.Reset(EventKind.Click, current);
        Assert.True(arena.DispatchEvent(evt));
        Assert.Equal(["root-cap", "first", "late-added", "root-bub"], invoked);
    }

    [Fact]
    public void LegacyBindEvent_RemainsCompatibleWithCaptureListenersAndThreePhaseDispatch()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var parent = arena.CreateNode(ElementTag.Div, "Parent");
        var child = arena.CreateNode(ElementTag.Button, "Child");
        arena.AppendChild(root, parent);
        arena.AppendChild(parent, child);

        var trace = new List<string>();
        arena.AddEventListener(root, EventKind.Click, _ => trace.Add("root-cap"), useCapture: true);
        arena.BindEvent(parent, EventKind.Click, () => trace.Add("parent-legacy"));
        arena.BindEvent(root, EventKind.Click, () => trace.Add("root-legacy"));

        // Legacy 2-arg DispatchEvent still runs capture listeners then stops at first legacy BindEvent handler.
        Assert.True(arena.DispatchEvent(child, EventKind.Click));
        Assert.Equal(["root-cap", "parent-legacy"], trace);

        // Explicit 3-phase RoutedEvent bubbles through all nodes unless StopPropagation is called.
        trace.Clear();
        var routed = new RoutedEvent(EventKind.Click, child);
        Assert.True(arena.DispatchEvent(routed));
        Assert.Equal(["root-cap", "parent-legacy", "root-legacy"], trace);
    }

    [Fact]
    public void StaleHandles_AreRejectedByEventAndPointerCaptureApis()
    {
        var arena = new NodeArena(16);
        var node = arena.CreateNode(ElementTag.Button, "DeadBtn");
        arena.DestroySubtree(node);

        Assert.Throws<InvalidOperationException>(() => arena.AddEventListener(node, EventKind.Click, _ => { }));
        Assert.Throws<InvalidOperationException>(() => arena.RemoveEventListener(node, EventKind.Click, _ => { }));
        Assert.Throws<InvalidOperationException>(() => arena.DispatchEvent(new RoutedEvent(EventKind.Click, node)));
        Assert.Throws<InvalidOperationException>(() => arena.SetPointerCapture(node));
        Assert.Throws<InvalidOperationException>(() => arena.ReleasePointerCapture(node));
    }

    [Fact]
    public void PointerCapture_RedirectsPointerMoveUp_ButDoesNotSwallowChildDoubleClickOrClick()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var parent = arena.CreateNode(ElementTag.Div, "Parent");
        var child = arena.CreateNode(ElementTag.Button, "Child");
        arena.AppendChild(root, parent);
        arena.AppendChild(parent, child);

        var trace = new List<string>();
        arena.AddEventListener(parent, EventKind.PointerDown, e =>
        {
            trace.Add($"parent-down:{arena.GetDebugName(e.Target)}");
            arena.SetPointerCapture(parent, e.PointerId);
        });
        arena.AddEventListener(parent, EventKind.PointerMove, e => trace.Add($"parent-move:{arena.GetDebugName(e.Target)}"));
        arena.AddEventListener(parent, EventKind.PointerUp, e => trace.Add($"parent-up:{arena.GetDebugName(e.Target)}"));
        arena.AddEventListener(child, EventKind.DoubleClick, e => trace.Add($"child-dblclick:{arena.GetDebugName(e.Target)}"));
        arena.AddEventListener(parent, EventKind.DoubleClick, e => trace.Add($"parent-dblclick:{arena.GetDebugName(e.Target)}"));
        arena.AddEventListener(child, EventKind.Click, e => trace.Add($"child-click:{arena.GetDebugName(e.Target)}"));
        arena.AddEventListener(parent, EventKind.Click, e => trace.Add($"parent-click:{arena.GetDebugName(e.Target)}"));

        // Mirror Win32 WM_LBUTTONDBLCLK: PointerDown bubbles to parent (which captures pointer 1), followed by DoubleClick.
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, child) { PointerId = 1 });
        arena.DispatchEvent(new RoutedEvent(EventKind.DoubleClick, child) { PointerId = 1, ClickCount = 2 });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, child) { PointerId = 1, PointerX = 12f, PointerY = 18f });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, child) { PointerId = 1 });
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, child) { PointerId = 1, ClickCount = 1 });

        Assert.Equal(
        [
            "parent-down:Child",
            "child-dblclick:Child",
            "parent-dblclick:Child",
            "parent-move:Parent",
            "parent-up:Parent",
            "child-click:Child",
            "parent-click:Child"
        ], trace);
    }
}

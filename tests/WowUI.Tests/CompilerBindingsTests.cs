using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class CompilerBindingsTests
{
    private static List<NodeId> GetDirectChildren(NodeArena arena, NodeId parent)
    {
        var list = new List<NodeId>();
        var child = arena.GetTopology(parent).FirstChild;
        while (!child.IsNone)
        {
            list.Add(child);
            child = arena.GetTopology(child).NextSibling;
        }
        return list;
    }

    [Fact]
    public void BindValue_TwoWayWiresSignalsAndObservableViewModelPropertiesWithCleanDisposal()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        using var demo = new BindingsDemo();
        demo.Mount(arena, root);

        var children = GetDirectChildren(arena, demo.RootNode);
        var sigStrInput = children[0];
        var sigIntInput = children[1];
        var vmStrInput = children[2];
        var vmIntInput = children[3];

        // 1. Initial sync from Signals and ViewModel -> NodeArena text
        Assert.Equal("Alice", arena.GetText(sigStrInput));
        Assert.Equal("30", arena.GetText(sigIntInput));
        Assert.Equal("Initial Title", arena.GetText(vmStrInput));
        Assert.Equal("7", arena.GetText(vmIntInput));

        // 2. Programmatic Signal & VM mutations push to input nodes
        demo.UserName.Value = "Bob";
        demo.Age.Value = 42;
        scheduler.FlushFrame();
        Assert.Equal("Bob", arena.GetText(sigStrInput));
        Assert.Equal("42", arena.GetText(sigIntInput));

        demo.Vm.Title = "Updated VM Title";
        demo.Vm.Count = 99;
        Assert.Equal("Updated VM Title", arena.GetText(vmStrInput));
        Assert.Equal("99", arena.GetText(vmIntInput));

        // 3. Incoming TextInput events push back to Signals and VM properties!
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, sigStrInput) { Text = "Charlie" });
        Assert.Equal("Charlie", demo.UserName.Peek());

        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, sigIntInput) { Text = "55" });
        Assert.Equal(55, demo.Age.Peek());

        // Invalid partial numeric input does not crash or corrupt int signal
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, sigIntInput) { Text = "not-a-number" });
        Assert.Equal(55, demo.Age.Peek());

        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, vmStrInput) { Text = "Typed Title" });
        Assert.Equal("Typed Title", demo.Vm.Title);

        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, vmIntInput) { Text = "123" });
        Assert.Equal(123, demo.Vm.Count);

        // 4. Unmount cleans up all signal & INotifyPropertyChanged subscriptions
        demo.Unmount(arena);
        Assert.Equal(0, demo.UserName.SubscriberCount);
        Assert.Equal(0, demo.Age.SubscriberCount);
        // Updating VM after unmount must not throw or touch dead nodes
        demo.Vm.Title = "After Unmount";
        demo.Vm.Count = 0;
    }

    [Fact]
    public void StylePropBindings_UseLayer2FastPathWithZeroStyleSheetCacheInvalidation()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var provider = new ConfigProvider();
        var theme = provider.Theme.Value;

        using var demo = new BindingsDemo();
        demo.Mount(arena, root);
        demo.ApplyTheme(arena, in theme, provider.StyleCache);

        var children = GetDirectChildren(arena, demo.RootNode);
        var compOnly = children[4];
        var styledBox = children[5];

        var cacheMissesAfterInit = provider.StyleCache.CacheMisses;

        // Initial inline styles applied
        Assert.Equal(180f, arena.GetLayoutSpec(styledBox).Width);
        Assert.Equal(64f, arena.GetLayoutSpec(styledBox).Height);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena.GetVisualStyle(styledBox).BackgroundRgba);
        Assert.Equal(ColorRgba.FromHex("#FFFFFF").Packed, arena.GetVisualStyle(styledBox).TextColorRgba);
        Assert.Equal(8f, arena.GetVisualStyle(styledBox).BorderRadius);
        Assert.Equal(16f, arena.GetVisualStyle(styledBox).FontSize);

        // Clear dirty flags to verify compositor-only updates do NOT dirty Layout!
        arena.ClearDirty(compOnly, DirtyFlags.All);
        arena.ClearDirty(styledBox, DirtyFlags.All);

        demo.Tx.Value = 45f;
        demo.Ty.Value = -12f;
        demo.Alpha.Value = 0.6f;
        scheduler.FlushFrame();

        // Compositor-only node & mixed node both updated via SetInlineTransform -> ONLY DirtyFlags.Compositor!
        Assert.Equal(45f, arena.GetVisualStyle(compOnly).TranslateX);
        Assert.Equal(-12f, arena.GetVisualStyle(compOnly).TranslateY);
        Assert.Equal(0.6f, arena.GetVisualStyle(compOnly).Opacity);
        Assert.Equal(DirtyFlags.Compositor, arena.GetDirty(compOnly) & (DirtyFlags.Layout | DirtyFlags.Paint | DirtyFlags.Compositor));

        Assert.Equal(45f, arena.GetVisualStyle(styledBox).TranslateX);
        Assert.Equal(0.6f, arena.GetVisualStyle(styledBox).Opacity);
        Assert.Equal(DirtyFlags.Compositor, arena.GetDirty(styledBox) & (DirtyFlags.Layout | DirtyFlags.Paint | DirtyFlags.Compositor));

        // Update layout/paint inline props -> must preserve TranslateX/Opacity and other inline props!
        demo.BoxWidth.Value = 260f;
        demo.BoxHeight.Value = 96f;
        demo.BoxBg.Value = ColorRgba.FromHex("#52C41A");
        demo.BoxColor.Value = ColorRgba.FromHex("#111111");
        demo.BoxRadius.Value = 16f;
        demo.BoxFontSize.Value = 20f;
        scheduler.FlushFrame();

        Assert.Equal(260f, arena.GetLayoutSpec(styledBox).Width);
        Assert.Equal(96f, arena.GetLayoutSpec(styledBox).Height);
        Assert.Equal(ColorRgba.FromHex("#52C41A").Packed, arena.GetVisualStyle(styledBox).BackgroundRgba);
        Assert.Equal(ColorRgba.FromHex("#111111").Packed, arena.GetVisualStyle(styledBox).TextColorRgba);
        Assert.Equal(16f, arena.GetVisualStyle(styledBox).BorderRadius);
        Assert.Equal(20f, arena.GetVisualStyle(styledBox).FontSize);
        Assert.Equal(45f, arena.GetVisualStyle(styledBox).TranslateX);
        Assert.Equal(0.6f, arena.GetVisualStyle(styledBox).Opacity);

        // Zero StyleSheetCache misses across all Layer-2 updates!
        Assert.Equal(cacheMissesAfterInit, provider.StyleCache.CacheMisses);

        demo.Unmount(arena);
        Assert.Equal(0, demo.BoxWidth.SubscriberCount);
        Assert.Equal(0, demo.Tx.SubscriberCount);
        Assert.Equal(0, demo.Alpha.SubscriberCount);
    }

    [Fact]
    public void EventBindings_SupportZeroArgActionAndRoutedEventAcrossAllEventKinds()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        using var demo = new BindingsDemo();
        demo.Mount(arena, root);

        var children = GetDirectChildren(arena, demo.RootNode);
        var plainBtn = children[6];
        var routedBtn = children[7];

        // 0-arg click bubbles to root
        arena.DispatchEvent(plainBtn, EventKind.Click);
        Assert.Equal(["click:plain", "root:bubble"], demo.EventLog);
        demo.EventLog.Clear();

        // Routed click receives RoutedEvent coords and calls StopPropagation() -> root does NOT fire!
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, routedBtn) { PointerX = 42f });
        Assert.Equal(["click:routed:42"], demo.EventLog);
        demo.EventLog.Clear();

        // onDoubleClick, onPointerDown, onPointerUp, onPointerEnter, onPointerLeave, onKeyDown
        arena.DispatchEvent(new RoutedEvent(EventKind.DoubleClick, routedBtn) { ClickCount = 2 });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, routedBtn) { PointerX = 120f });
        arena.DispatchEvent(plainBtn, EventKind.PointerUp);
        arena.DispatchEvent(plainBtn, EventKind.PointerEnter);
        arena.DispatchEvent(plainBtn, EventKind.PointerLeave);
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, routedBtn)
        {
            KeyCode = (ushort)VirtualKey.Enter,
            Modifiers = KeyModifiers.Control
        });

        Assert.Equal(
        [
            "dblclick:2",
            "down:120",
            "up:plain",
            "enter",
            "leave",
            "key:Enter:Control"
        ], demo.EventLog);
    }

    [Fact]
    public void CommandBinding_WiresCanExecuteToDisabledAndClickToExecuteWithCleanDisposal()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        using var demo = new BindingsDemo();
        demo.Mount(arena, root);

        var cmdBtn = GetDirectChildren(arena, demo.RootNode)[8];

        // Initially CanSave = false -> Disabled flag set, clicking does NOT execute SaveCommand
        Assert.True((arena.GetState(cmdBtn) & ElementStateFlags.Disabled) != 0);
        arena.DispatchEvent(cmdBtn, EventKind.Click);
        Assert.Equal(0, demo.Vm.SaveExecutions);

        // Enabling CanSave raises CanExecuteChanged -> clears Disabled flag, clicking executes!
        demo.Vm.CanSave = true;
        Assert.True((arena.GetState(cmdBtn) & ElementStateFlags.Disabled) == 0);
        arena.DispatchEvent(cmdBtn, EventKind.Click);
        Assert.Equal(1, demo.Vm.SaveExecutions);

        // Disabling again prevents execution
        demo.Vm.CanSave = false;
        Assert.True((arena.GetState(cmdBtn) & ElementStateFlags.Disabled) != 0);
        arena.DispatchEvent(cmdBtn, EventKind.Click);
        Assert.Equal(1, demo.Vm.SaveExecutions);

        // Unmount disposes CanExecuteChanged cleanly
        demo.Unmount(arena);
        demo.Vm.CanSave = true; // Must not throw after unmount
        Assert.Equal(1, arena.ActiveCount);
    }
}

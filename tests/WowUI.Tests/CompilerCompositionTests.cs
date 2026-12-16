using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class CompilerCompositionTests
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

    private static List<string> GetDirectChildTexts(NodeArena arena, NodeId parent)
    {
        var children = GetDirectChildren(arena, parent);
        var list = new List<string>(children.Count);
        foreach (var ch in children)
        {
            list.Add(arena.GetText(ch) ?? string.Empty);
        }
        return list;
    }

    [Fact]
    public void ReactComposition_ImportsPropsBooleanShorthandCallbacksRefsAndNamedSlotsWithFallback()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var provider = new ConfigProvider();
        var theme = provider.Theme.Value;

        using var demo = new ReactCompositionDemo();
        demo.Mount(arena, root);

        // 1. Refs assigned cleanly for both intrinsic NodeId and child WowComponent instances
        Assert.Equal(demo.RootNode, demo.DemoRootRef);
        Assert.NotNull(demo.MainCardRef);
        Assert.NotNull(demo.SaveButtonRef);
        Assert.NotNull(demo.DisabledButtonRef);
        Assert.Null(demo.DynamicButtonRef);

        // Parent owns static top-level child components (MainCardRef + Fallback WowCard)
        Assert.Equal(2, demo.MountedChildren.Count);
        Assert.Same(demo.MainCardRef, demo.MountedChildren[0]);

        // 2. Boolean shorthand props (Elevated on PanelCard, Disabled on WowButton)
        Assert.True(demo.MainCardRef!.Elevated);
        Assert.True(demo.DisabledButtonRef!.Disabled);
        Assert.False(demo.SaveButtonRef!.Disabled);
        Assert.Equal("primary", demo.SaveButtonRef.Variant);
        Assert.Equal("Save Changes", demo.SaveButtonRef.Label);

        // OnParametersUpdated must NOT have fired on initial mount
        Assert.Equal(0, demo.MainCardRef.ParameterUpdateCount);
        Assert.Equal(0, demo.SaveButtonRef.ParameterUpdateCount);

        // 3. Named slot <template slot="header"> unwrapped cleanly without extra wrapper node!
        var mainCardSections = GetDirectChildren(arena, demo.MainCardRef.RootNode);
        Assert.Equal(3, mainCardSections.Count); // header, body, footer
        Assert.Equal(["React-Style Card", "v1"], GetDirectChildTexts(arena, mainCardSections[0]));

        // 4. Default slot rendered projected body AND supports live @if toggle inside slot before static sibling!
        Assert.Equal(["Projected Body Content"], GetDirectChildTexts(arena, mainCardSections[1]));
        demo.ShowExtraBodyLine.Value = true;
        scheduler.FlushFrame();
        Assert.Equal(["Extra Projected Line", "Projected Body Content"], GetDirectChildTexts(arena, mainCardSections[1]));
        demo.ShowExtraBodyLine.Value = false;
        scheduler.FlushFrame();
        Assert.Equal(["Projected Body Content"], GetDirectChildTexts(arena, mainCardSections[1]));

        // 5. Named slot="footer" projected <div class="footer-actions"> with two <WowButton>s
        var footerActions = Assert.Single(GetDirectChildren(arena, mainCardSections[2]));
        var footerButtons = GetDirectChildren(arena, footerActions);
        Assert.Equal(2, footerButtons.Count);
        Assert.Equal(demo.SaveButtonRef.RootNode, footerButtons[0]);
        Assert.Equal(demo.DisabledButtonRef.RootNode, footerButtons[1]);

        // SaveButton uses <slot> fallback (<text>{Label}</text>); DisabledButton uses caller default child ("Locked")
        Assert.Equal(["Save Changes"], GetDirectChildTexts(arena, demo.SaveButtonRef.RootNode));
        Assert.Equal(["Locked"], GetDirectChildTexts(arena, demo.DisabledButtonRef.RootNode));

        // 6. Fallback <WowCard Title="Fallback Card" /> renders fallback header, fallback body, and empty footer!
        var fallbackCard = (WowCard)demo.MountedChildren[1];
        var fbSections = GetDirectChildren(arena, fallbackCard.RootNode);
        Assert.Equal(["Fallback Card"], GetDirectChildTexts(arena, fbSections[0]));
        Assert.Equal(["Empty Card"], GetDirectChildTexts(arena, fbSections[1]));
        Assert.Empty(GetDirectChildren(arena, fbSections[2]));

        // 7. Callback props + Disabled guard
        arena.DispatchEvent(demo.SaveButtonRef.RootNode, EventKind.Click);
        Assert.Equal(1, demo.SaveCount);
        Assert.Equal(1, demo.SaveButtonRef.InternalClickCount);

        arena.DispatchEvent(demo.DisabledButtonRef.RootNode, EventKind.Click);
        Assert.Equal(0, demo.CancelCount); // Blocked by Disabled boolean shorthand!

        // 8. Reactive props update child @param Signal, child UI, AND invoke OnParametersUpdated()!
        demo.SaveLabel.Value = "Saving...";
        demo.IsSaving.Value = true;
        demo.CardHeading.Value = "Updated Card";
        scheduler.FlushFrame();

        Assert.Equal("Saving...", demo.SaveButtonRef.Label);
        Assert.True(demo.SaveButtonRef.Disabled);
        Assert.Equal(1, demo.SaveButtonRef.ParameterUpdateCount);
        Assert.Equal(["Saving..."], GetDirectChildTexts(arena, demo.SaveButtonRef.RootNode));
        Assert.Equal(1, demo.MainCardRef.ParameterUpdateCount);
        Assert.Equal(["Updated Card", "v1"], GetDirectChildTexts(arena, mainCardSections[0]));

        // Clicking SaveButton now blocked because reactive Disabled became true!
        arena.DispatchEvent(demo.SaveButtonRef.RootNode, EventKind.Click);
        Assert.Equal(1, demo.SaveCount);

        // 9. Scoped LESS + ButtonToken styles apply cleanly across parent & child scopes with zero leakage
        var btnToken = ThemeEngine.ResolveComponentToken<ButtonToken>(in theme);
        demo.ApplyTheme(arena, in theme, provider.StyleCache);
        demo.MainCardRef.ApplyTheme(arena, in theme, provider.StyleCache);
        demo.SaveButtonRef.ApplyTheme(arena, in theme, in btnToken, provider.StyleCache);

        Assert.Equal(theme.Alias.ColorBgLayout.Packed, arena.GetVisualStyle(demo.RootNode).BackgroundRgba);
        Assert.Equal(theme.Alias.ColorPrimary.Packed, arena.GetVisualStyle(demo.MainCardRef.RootNode).BorderColorRgba); // .elevated
        Assert.Equal(theme.Alias.ColorPrimary.Packed, arena.GetVisualStyle(demo.SaveButtonRef.RootNode).BackgroundRgba); // [data-variant="primary"]
        Assert.Equal(0.45f, arena.GetVisualStyle(demo.SaveButtonRef.RootNode).Opacity); // .disabled
    }

    [Fact]
    public void ReactComposition_DynamicChildComponentsAndCascadingUnmountLeaveZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        using var demo = new ReactCompositionDemo();
        demo.Mount(arena, root);

        var baselineNodes = arena.ActiveCount;

        // Toggle dynamic @if branch mounting <PanelCard><ActionBtn /></PanelCard> 20 times -> 0 leaks!
        for (var i = 0; i < 20; i++)
        {
            demo.ShowDynamicCard.Value = true;
            scheduler.FlushFrame();
            Assert.NotNull(demo.DynamicButtonRef);
            Assert.False(demo.DynamicButtonRef!.RootNode.IsNone);

            arena.DispatchEvent(demo.DynamicButtonRef.RootNode, EventKind.Click);

            var dynBtnNode = demo.DynamicButtonRef.RootNode;
            demo.ShowDynamicCard.Value = false;
            scheduler.FlushFrame();

            // Ref cleared, button & card unmounted & destroyed, arena returns to exact baseline!
            Assert.Null(demo.DynamicButtonRef);
            Assert.False(arena.IsAlive(dynBtnNode));
            Assert.Equal(baselineNodes, arena.ActiveCount);
        }

        Assert.Equal(20, demo.SaveCount);

        // Full cascading unmount destroys every child component, slot subtree, ref, and signal subscription!
        var mainCard = demo.MainCardRef!;
        var saveBtn = demo.SaveButtonRef!;
        demo.Unmount(arena);

        Assert.Equal(1, arena.ActiveCount); // Only Root remains
        Assert.Equal(NodeId.None, demo.DemoRootRef);
        Assert.Null(demo.MainCardRef);
        Assert.Null(demo.SaveButtonRef);
        Assert.Null(demo.DisabledButtonRef);
        Assert.Equal(NodeId.None, mainCard.RootNode);
        Assert.Equal(NodeId.None, saveBtn.RootNode);
        Assert.Equal(0, demo.CardHeading.SubscriberCount);
        Assert.Equal(0, demo.SaveLabel.SubscriberCount);
        Assert.Equal(0, demo.IsSaving.SubscriberCount);
        Assert.Equal(0, demo.ShowExtraBodyLine.SubscriberCount);
        Assert.Equal(0, demo.ShowDynamicCard.SubscriberCount);
        Assert.Equal(0, demo.CustomSaveHandler.SubscriberCount);
        Assert.Equal(0, demo.ActionRows.SubscriberCount);
    }

    [Fact]
    public void ReactComposition_CustomComponentsInsideKeyedFor_ReorderUpdatePropsAndDisposeCleanly()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        using var demo = new ReactCompositionDemo();
        demo.ActionRows.Value =
        [
            new ReactCompositionDemo.ActionRow(1, "First"),
            new ReactCompositionDemo.ActionRow(2, "Second"),
            new ReactCompositionDemo.ActionRow(3, "Third")
        ];
        demo.Mount(arena, root);

        // .component-list is the last direct child of comp-demo
        var rootChildren = GetDirectChildren(arena, demo.RootNode);
        var listNode = rootChildren[^1];
        var btnNodes = GetDirectChildren(arena, listNode);
        Assert.Equal(3, btnNodes.Count);
        Assert.Equal(["First"], GetDirectChildTexts(arena, btnNodes[0]));
        Assert.Equal(["Second"], GetDirectChildTexts(arena, btnNodes[1]));
        Assert.Equal(["Third"], GetDirectChildTexts(arena, btnNodes[2]));

        var firstBtnNode = btnNodes[0];
        var thirdBtnNode = btnNodes[2];

        // Reorder + update key 1's Text in-place -> preserves exact button NodeIds AND updates reactive @param Label!
        demo.ActionRows.Value =
        [
            new ReactCompositionDemo.ActionRow(3, "Third"),
            new ReactCompositionDemo.ActionRow(1, "First Updated")
        ];
        scheduler.FlushFrame();

        btnNodes = GetDirectChildren(arena, listNode);
        Assert.Equal([thirdBtnNode, firstBtnNode], btnNodes);
        Assert.Equal(["Third"], GetDirectChildTexts(arena, thirdBtnNode));
        Assert.Equal(["First Updated"], GetDirectChildTexts(arena, firstBtnNode));

        // Click reordered buttons -> callbacks fire with exact live row.Id
        arena.DispatchEvent(thirdBtnNode, EventKind.Click);
        arena.DispatchEvent(firstBtnNode, EventKind.Click);
        Assert.Equal([3, 1], demo.PickedActionIds);

        // Also verify direct custom component with slot="footer" inside dynamic card
        demo.ShowDynamicCard.Value = true;
        scheduler.FlushFrame();
        var dynCardNode = GetDirectChildren(arena, demo.RootNode)[2];
        var dynFooter = GetDirectChildren(arena, dynCardNode)[2];
        var directFooterBtn = Assert.Single(GetDirectChildren(arena, dynFooter));
        Assert.Equal(["Direct Footer Btn"], GetDirectChildTexts(arena, directFooterBtn));
        arena.DispatchEvent(directFooterBtn, EventKind.Click);
        Assert.Equal(1, demo.CancelCount);

        demo.Unmount(arena);
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, demo.ActionRows.SubscriberCount);
    }

    [Fact]
    public void ReactComposition_OnParametersUpdated_RunsUntrackedWithoutSubscribingParentToChildSignals()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        using var demo = new ReactCompositionDemo();
        demo.Mount(arena, root);

        var btn = demo.SaveButtonRef!;
        var childLocal = new Signal<int>(10);
        btn.ChildProbeSignal = childLocal;

        // Parent prop update invokes child.OnParametersUpdated(), which reads childLocal.Value
        demo.SaveLabel.Value = "Synced v2";
        scheduler.FlushFrame();

        Assert.Equal(1, btn.ParameterUpdateCount);
        Assert.Equal(10, btn.LastProbeValue);
        // Critical: parent prop-sync ReactiveEffect MUST NOT subscribe to childLocal!
        Assert.Equal(0, childLocal.SubscriberCount);

        // Mutating childLocal must NOT re-trigger parent prop sync or OnParametersUpdated()
        childLocal.Value = 99;
        scheduler.FlushFrame();

        Assert.Equal(1, btn.ParameterUpdateCount);
        Assert.Equal(10, btn.LastProbeValue);
        Assert.Equal(["Synced v2"], GetDirectChildTexts(arena, btn.RootNode));

        demo.Unmount(arena);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
    }

    [Fact]
    public void ReactComposition_DynamicOnClickCallbackProp_UpdatesReactivelyWhenSignalChanges()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        using var demo = new ReactCompositionDemo();
        demo.Mount(arena, root);

        var btn = demo.SaveButtonRef!;
        arena.DispatchEvent(btn.RootNode, EventKind.Click);
        Assert.Equal(1, demo.SaveCount);

        var replacementCalls = 0;
        demo.CustomSaveHandler.Value = () => replacementCalls++;
        scheduler.FlushFrame();

        Assert.Equal(1, btn.ParameterUpdateCount);
        arena.DispatchEvent(btn.RootNode, EventKind.Click);
        Assert.Equal(1, demo.SaveCount);
        Assert.Equal(1, replacementCalls);

        // Switching back to null restores default HandleSave callback
        demo.CustomSaveHandler.Value = null;
        scheduler.FlushFrame();

        arena.DispatchEvent(btn.RootNode, EventKind.Click);
        Assert.Equal(2, demo.SaveCount);
        Assert.Equal(1, replacementCalls);

        demo.Unmount(arena);
        Assert.Equal(0, demo.CustomSaveHandler.SubscriberCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
    }

    [Fact]
    public void ReactComposition_EarlyUnmountChild_StopsPropSyncClearsRefAndPreservesParamCrossThreadSafety()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        using var demo = new ReactCompositionDemo();
        demo.Mount(arena, root);

        var mainCard = demo.MainCardRef!;
        var saveBtn = demo.SaveButtonRef!;

        // 1. Cross-thread write rejection on mounted @param must NOT corrupt backing field
        demo.SaveLabel.Value = "SafeValue";
        scheduler.FlushFrame();
        Assert.Equal("SafeValue", saveBtn.Label);

        Exception? bgException = null;
        var worker = new Thread(() =>
        {
            try
            {
                saveBtn.Label = "CorruptedFromWorker";
            }
            catch (Exception ex)
            {
                bgException = ex;
            }
        });
        worker.Start();
        worker.Join();

        Assert.IsType<InvalidOperationException>(bgException);
        Assert.Equal("SafeValue", saveBtn.Label);

        // 2. Unmount static child via parent.UnmountChild BEFORE parent unmounts
        Assert.True(demo.UnmountChild(mainCard, arena));
        Assert.Equal(NodeId.None, mainCard.RootNode);
        Assert.Equal(NodeId.None, saveBtn.RootNode);
        // After unmount, @param getter falls back to backing field -> must STILL be "SafeValue"!
        Assert.Equal("SafeValue", saveBtn.Label);
        // MainCard's static prop-sync effect is still held by parent until next flush; verify it self-disposes!
        var effectsAfterUnmountChild = scheduler.ActiveEffectsCount;

        var cardUpdatesBefore = mainCard.ParameterUpdateCount;
        var btnUpdatesBefore = saveBtn.ParameterUpdateCount;

        // Subsequent parent signal mutations must NOT touch unmounted children or call OnParametersUpdated,
        // and must clear refs and self-dispose the orphaned static prop-sync effect!
        demo.CardHeading.Value = "After Card Unmount";
        demo.SaveLabel.Value = "After Button Unmount";
        scheduler.FlushFrame();

        Assert.Equal("SafeValue", saveBtn.Label);
        Assert.Equal("React-Style Card", mainCard.Title);
        Assert.Equal(cardUpdatesBefore, mainCard.ParameterUpdateCount);
        Assert.Equal(btnUpdatesBefore, saveBtn.ParameterUpdateCount);
        Assert.Null(demo.MainCardRef);
        Assert.Null(demo.SaveButtonRef);
        Assert.Equal(effectsAfterUnmountChild - 1, scheduler.ActiveEffectsCount);

        // Second mutation confirms effects remain disposed and never re-run
        demo.CardHeading.Value = "Second Mutation";
        demo.SaveLabel.Value = "Second Button Mutation";
        scheduler.FlushFrame();

        Assert.Equal("SafeValue", saveBtn.Label);
        Assert.Equal("React-Style Card", mainCard.Title);
        Assert.Equal(cardUpdatesBefore, mainCard.ParameterUpdateCount);
        Assert.Equal(btnUpdatesBefore, saveBtn.ParameterUpdateCount);

        // Parent unmount disposes remaining state idempotently with zero leaks
        demo.Unmount(arena);
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
    }
}

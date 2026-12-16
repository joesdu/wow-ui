using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class CompilerControlFlowTests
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
    public void CompiledControlFlow_IfElseIfElse_SwitchesBranchesAtExactAnchorPositionWithZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        using var demo = new ControlFlowDemo();
        demo.Mount(arena, root);

        // Initial: ShowBanner=false, ShowWarning=false -> @else branch ("All Quiet") between Top and Mid
        var topChildren = GetDirectChildren(arena, demo.RootNode);
        Assert.Equal("Top", arena.GetText(topChildren[0]));
        Assert.Equal("All Quiet", arena.GetText(topChildren[1]));
        Assert.Equal("Mid", arena.GetText(topChildren[2]));

        // Switch to @else if (Warning)
        demo.ShowWarning.Value = true;
        scheduler.FlushFrame();
        topChildren = GetDirectChildren(arena, demo.RootNode);
        Assert.Equal("Top", arena.GetText(topChildren[0]));
        Assert.Equal(ElementTag.Div, arena.GetTag(topChildren[1]));
        Assert.Equal("Warning Active", arena.GetText(arena.GetTopology(topChildren[1]).FirstChild));
        Assert.Equal("Mid", arena.GetText(topChildren[2]));

        // Switch to @if (Banner)
        demo.ShowBanner.Value = true;
        scheduler.FlushFrame();
        topChildren = GetDirectChildren(arena, demo.RootNode);
        Assert.Equal("Top", arena.GetText(topChildren[0]));
        Assert.Equal("Banner Active", arena.GetText(arena.GetTopology(topChildren[1]).FirstChild));
        Assert.Equal("Mid", arena.GetText(topChildren[2]));

        // 50 rapid branch toggles -> zero node leaks
        var baselineNodes = arena.ActiveCount;
        for (var i = 0; i < 50; i++)
        {
            demo.ShowBanner.Value = (i % 3) == 0;
            demo.ShowWarning.Value = (i % 3) == 1;
            scheduler.FlushFrame();
        }
        demo.ShowBanner.Value = true;
        demo.ShowWarning.Value = true;
        scheduler.FlushFrame();
        Assert.Equal(baselineNodes, arena.ActiveCount);

        // Unmount cleans up all nodes and signal subscriptions
        demo.Unmount(arena);
        Assert.Equal(1, arena.ActiveCount); // Only Root remains
        Assert.Equal(0, demo.ShowBanner.SubscriberCount);
        Assert.Equal(0, demo.ShowWarning.SubscriberCount);
        Assert.Equal(0, demo.Status.SubscriberCount);
        Assert.Equal(0, demo.SnapshotRows.SubscriberCount);
    }

    [Fact]
    public void CompiledControlFlow_KeyedFor_ObservableCollectionIncrementalAddRemoveMoveReplaceAndNestedIf()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var provider = new ConfigProvider();
        var theme = provider.Theme.Value;

        using var demo = new ControlFlowDemo();
        var badgeA = new Signal<bool>(false, scheduler);
        var badgeB = new Signal<bool>(true, scheduler);
        var badgeC = new Signal<bool>(false, scheduler);
        demo.ObservableItems.Add(new ControlFlowDemo.ControlFlowItem(1, "Alpha", badgeA));
        demo.ObservableItems.Add(new ControlFlowDemo.ControlFlowItem(2, "Beta", badgeB));
        demo.ObservableItems.Add(new ControlFlowDemo.ControlFlowItem(3, "Gamma", badgeC));

        demo.Mount(arena, root);
        demo.ApplyTheme(arena, in theme, provider.StyleCache);

        // Locate .obs-section (index 3 in cf-root: Top, idle-text, Mid, obs-section, snap-section, switch-section)
        var obsSection = GetDirectChildren(arena, demo.RootNode)[3];
        var obsChildren = GetDirectChildren(arena, obsSection);
        Assert.Equal(4, obsChildren.Count); // 3 rows + ObsFooter
        Assert.Equal("ObsFooter", arena.GetText(obsChildren[3]));

        var rowANode = obsChildren[0];
        var rowBNode = obsChildren[1];
        var rowCNode = obsChildren[2];

        // Row A has no badge initially ([label, btn]); Row B has badge ([HOT, label, btn])
        Assert.Equal(["#0: Alpha", "Pick"], GetDirectChildTexts(arena, rowANode));
        Assert.Equal(["HOT", "#1: Beta", "Pick"], GetDirectChildTexts(arena, rowBNode));
        Assert.Equal(["#2: Gamma", "Pick"], GetDirectChildTexts(arena, rowCNode));

        // 1. Incremental Move(2 -> 0): Gamma moves to front, preserving exact NodeIds AND updating {idx}!
        demo.ObservableItems.Move(2, 0);
        scheduler.FlushFrame();
        obsChildren = GetDirectChildren(arena, obsSection);
        Assert.Equal([rowCNode, rowANode, rowBNode], obsChildren.Take(3).ToArray());
        Assert.Equal("ObsFooter", arena.GetText(obsChildren[3]));
        Assert.Equal(["#0: Gamma", "Pick"], GetDirectChildTexts(arena, rowCNode));
        Assert.Equal(["#1: Alpha", "Pick"], GetDirectChildTexts(arena, rowANode));
        Assert.Equal(["HOT", "#2: Beta", "Pick"], GetDirectChildTexts(arena, rowBNode));

        // 2. Toggle inner @if inside Row A AFTER reorder -> badge inserts before row-label inside Row A (no ActiveSlot leak!)
        badgeA.Value = true;
        scheduler.FlushFrame();
        Assert.Equal(["HOT", "#1: Alpha", "Pick"], GetDirectChildTexts(arena, rowANode));
        // Scoped LESS style applies cleanly to dynamically mounted .badge!
        StyleResolver.ResolveDirtyTree(arena, demo.RootNode);
        var badgeANode = arena.GetTopology(rowANode).FirstChild;
        Assert.Equal(theme.Alias.ColorPrimary.Packed, arena.GetVisualStyle(badgeANode).BackgroundRgba);

        // 3. Incremental same-key Replace (immutable record update) keeps EXACT SAME NodeId and updates text!
        demo.ObservableItems[1] = new ControlFlowDemo.ControlFlowItem(1, "Alpha Renamed", badgeA);
        scheduler.FlushFrame();
        obsChildren = GetDirectChildren(arena, obsSection);
        Assert.Equal(rowANode, obsChildren[1]);
        Assert.Equal(["HOT", "#1: Alpha Renamed", "Pick"], GetDirectChildTexts(arena, rowANode));

        // 4. Click event inside @for invokes SelectItem with live item.Id
        var rowABtn = GetDirectChildren(arena, rowANode)[2];
        arena.DispatchEvent(rowABtn, EventKind.Click);
        Assert.Equal([1], demo.SelectedIds);

        // 5. Incremental Add & Remove
        var badgeD = new Signal<bool>(false, scheduler);
        demo.ObservableItems.Insert(1, new ControlFlowDemo.ControlFlowItem(4, "Delta", badgeD));
        scheduler.FlushFrame();
        obsChildren = GetDirectChildren(arena, obsSection);
        Assert.Equal(5, obsChildren.Count);
        Assert.Equal(rowCNode, obsChildren[0]);
        Assert.Equal(rowANode, obsChildren[2]);
        Assert.Equal(rowBNode, obsChildren[3]);
        Assert.Equal("ObsFooter", arena.GetText(obsChildren[4]));

        demo.ObservableItems.RemoveAt(3); // Remove Beta
        scheduler.FlushFrame();
        Assert.False(arena.IsAlive(rowBNode));
        Assert.Equal(0, badgeB.SubscriberCount);

        demo.Unmount(arena);
        Assert.Equal(0, badgeA.SubscriberCount);
        Assert.Equal(0, badgeC.SubscriberCount);
        Assert.Equal(0, badgeD.SubscriberCount);
    }

    [Fact]
    public void CompiledControlFlow_KeyedFor_EnumerableSnapshotLisMovesAndDirectNestedIf()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var vis1 = new Signal<bool>(true, scheduler);
        var vis2 = new Signal<bool>(false, scheduler); // starts empty!
        var vis3 = new Signal<bool>(true, scheduler);
        var r1 = new ControlFlowDemo.SnapshotRow(1, "R1", vis1);
        var r2 = new ControlFlowDemo.SnapshotRow(2, "R2", vis2);
        var r3 = new ControlFlowDemo.SnapshotRow(3, "R3", vis3);

        using var demo = new ControlFlowDemo();
        demo.SnapshotRows.Value = [r1, r2, r3];
        demo.Mount(arena, root);

        var snapSection = GetDirectChildren(arena, demo.RootNode)[4];
        Assert.Equal(["R1", "R3", "SnapFooter"], GetDirectChildTexts(arena, snapSection));
        var r1Node = GetDirectChildren(arena, snapSection)[0];
        var r3Node = GetDirectChildren(arena, snapSection)[1];

        // Reverse snapshot via Signal<List<T>>: [r3, r2, r1]
        demo.SnapshotRows.Value = [r3, r2, r1];
        scheduler.FlushFrame();
        var snapNodes = GetDirectChildren(arena, snapSection);
        Assert.Equal([r3Node, r1Node], snapNodes.Take(2).ToArray());
        Assert.Equal(["R3", "R1", "SnapFooter"], GetDirectChildTexts(arena, snapSection));

        // Now materialize r2 (which started empty and was reordered to middle!)
        vis2.Value = true;
        scheduler.FlushFrame();
        Assert.Equal(["R3", "R2", "R1", "SnapFooter"], GetDirectChildTexts(arena, snapSection));

        // Reorder again [r2, r1, r3] -> materialized R2 moves atomically with its item!
        var r2Node = GetDirectChildren(arena, snapSection)[1];
        demo.SnapshotRows.Value = [r2, r1, r3];
        scheduler.FlushFrame();
        Assert.Equal([r2Node, r1Node, r3Node], GetDirectChildren(arena, snapSection).Take(3).ToArray());
        Assert.Equal(["R2", "R1", "R3", "SnapFooter"], GetDirectChildTexts(arena, snapSection));

        demo.Unmount(arena);
        Assert.Equal(0, vis1.SubscriberCount);
        Assert.Equal(0, vis2.SubscriberCount);
        Assert.Equal(0, vis3.SubscriberCount);
    }

    [Fact]
    public void CompiledControlFlow_Switch_SwitchesBetweenCasesAndDefaultWithZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        using var demo = new ControlFlowDemo();
        demo.Mount(arena, root);

        var switchSection = GetDirectChildren(arena, demo.RootNode)[5];
        Assert.Equal(["Idle"], GetDirectChildTexts(arena, switchSection));

        demo.Status.Value = "loading";
        scheduler.FlushFrame();
        Assert.Equal(["Loading..."], GetDirectChildTexts(arena, switchSection));

        // Updating to the same matched branch preserves NodeId without remounting
        var loadingNode = GetDirectChildren(arena, switchSection)[0];
        demo.Status.Value = "loading";
        scheduler.FlushFrame();
        Assert.Equal(loadingNode, GetDirectChildren(arena, switchSection)[0]);

        demo.Status.Value = "ready";
        scheduler.FlushFrame();
        Assert.False(arena.IsAlive(loadingNode));
        Assert.Equal(["Ready!"], GetDirectChildTexts(arena, switchSection));

        demo.Status.Value = "error";
        scheduler.FlushFrame();
        Assert.Equal(["Failed"], GetDirectChildTexts(arena, switchSection));

        demo.Status.Value = "unknown-state";
        scheduler.FlushFrame();
        Assert.Equal(["Idle"], GetDirectChildTexts(arena, switchSection));

        demo.Unmount(arena);
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, demo.Status.SubscriberCount);
    }

    [Fact]
    public void CompiledControlFlow_NestedForInFor_UpdatesOuterAndInnerLoopVariablesWithoutCollisions()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        using var demo = new ControlFlowDemo();
        demo.Groups.Value =
        [
            new ControlFlowDemo.NestedGroup(1, "Core", ["A", "B"]),
            new ControlFlowDemo.NestedGroup(2, "Ui", ["X"])
        ];
        demo.Mount(arena, root);

        var nestedSection = GetDirectChildren(arena, demo.RootNode)[6];
        var groupBoxes = GetDirectChildren(arena, nestedSection);
        Assert.Equal(2, groupBoxes.Count);
        Assert.Equal(["Core:A", "Core:B"], GetDirectChildTexts(arena, groupBoxes[0]));
        Assert.Equal(["Ui:X"], GetDirectChildTexts(arena, groupBoxes[1]));

        // Update group 1 in-place (same key 1, renamed GroupName + reordered tags) -> preserves groupBox[0] NodeId
        var firstGroupNode = groupBoxes[0];
        demo.Groups.Value =
        [
            new ControlFlowDemo.NestedGroup(1, "Kernel", ["B", "C", "A"]),
            new ControlFlowDemo.NestedGroup(2, "Ui", ["X"])
        ];
        scheduler.FlushFrame();

        groupBoxes = GetDirectChildren(arena, nestedSection);
        Assert.Equal(firstGroupNode, groupBoxes[0]);
        Assert.Equal(["Kernel:B", "Kernel:C", "Kernel:A"], GetDirectChildTexts(arena, groupBoxes[0]));

        demo.Unmount(arena);
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, demo.Groups.SubscriberCount);
    }
}

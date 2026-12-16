using System.Collections.ObjectModel;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.Layout;
using WowUI.Mvvm;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Acceptance tests for M6-10: pure C# declarative UI API feature parity and bit-for-bit equivalence
/// (NodeArena topology, ComputedStyle, LayoutBox rects, theme switching, and reactive updates) against
/// Roslyn-compiled <c>.wowui</c> components.
/// </summary>
public sealed class DeclarativeApiTests
{
    private static List<NodeId> CollectChildren(NodeArena arena, NodeId parent)
    {
        var list = new List<NodeId>();
        for (var cur = arena.GetTopology(parent).FirstChild; !cur.IsNone; cur = arena.GetTopology(cur).NextSibling)
        {
            list.Add(cur);
        }
        return list;
    }

    private static string[] CollectChildNames(NodeArena arena, NodeId parent)
        => CollectChildren(arena, parent).Select(n => arena.GetDebugName(n) ?? string.Empty).ToArray();

    private static void AssertSubtreesEquivalent(NodeArena arenaA, NodeId nodeA, NodeArena arenaB, NodeId nodeB)
    {
        Assert.Equal(arenaA.GetTag(nodeA), arenaB.GetTag(nodeB));
        Assert.Equal(arenaA.GetDebugName(nodeA), arenaB.GetDebugName(nodeB));
        Assert.Equal(arenaA.GetText(nodeA), arenaB.GetText(nodeB));
        Assert.Equal(arenaA.GetState(nodeA), arenaB.GetState(nodeB));

        var classesA = arenaA.GetClassAtoms(nodeA).OrderBy(static x => x).ToArray();
        var classesB = arenaB.GetClassAtoms(nodeB).OrderBy(static x => x).ToArray();
        Assert.Equal(classesA, classesB);

        var styleA = StyleResolver.GetComputedStyle(arenaA, nodeA);
        var styleB = StyleResolver.GetComputedStyle(arenaB, nodeB);
        Assert.Equal(styleA.IsFlexRow, styleB.IsFlexRow);
        Assert.Equal(styleA.HasExplicitWidth, styleB.HasExplicitWidth);
        Assert.Equal(styleA.Width, styleB.Width);
        Assert.Equal(styleA.HasExplicitHeight, styleB.HasExplicitHeight);
        Assert.Equal(styleA.Height, styleB.Height);
        Assert.Equal(styleA.Gap, styleB.Gap);
        Assert.Equal(styleA.FlexGrow, styleB.FlexGrow);
        Assert.Equal(styleA.Padding, styleB.Padding);
        Assert.Equal(styleA.Margin, styleB.Margin);
        Assert.Equal(styleA.Border, styleB.Border);
        Assert.Equal(styleA.JustifyContent, styleB.JustifyContent);
        Assert.Equal(styleA.AlignItems, styleB.AlignItems);
        Assert.Equal(styleA.BackgroundRgba, styleB.BackgroundRgba);
        Assert.Equal(styleA.BorderColorRgba, styleB.BorderColorRgba);
        Assert.Equal(styleA.TextColorRgba, styleB.TextColorRgba);
        Assert.Equal(styleA.BorderRadius, styleB.BorderRadius);
        Assert.Equal(styleA.FontSize, styleB.FontSize);
        Assert.Equal(styleA.FontWeight, styleB.FontWeight);
        Assert.Equal(styleA.LineHeight, styleB.LineHeight);
        Assert.Equal(styleA.Opacity, styleB.Opacity);
        Assert.Equal(styleA.TranslateX, styleB.TranslateX);
        Assert.Equal(styleA.TranslateY, styleB.TranslateY);

        var boxA = arenaA.GetBoxModel(nodeA);
        var boxB = arenaB.GetBoxModel(nodeB);
        Assert.Equal(boxA.BorderBox, boxB.BorderBox);
        Assert.Equal(boxA.ContentBox, boxB.ContentBox);
        Assert.Equal(boxA.Padding, boxB.Padding);
        Assert.Equal(boxA.Margin, boxB.Margin);
        Assert.Equal(boxA.Border, boxB.Border);

        var childrenA = CollectChildren(arenaA, nodeA);
        var childrenB = CollectChildren(arenaB, nodeB);
        Assert.Equal(childrenA.Count, childrenB.Count);
        for (var i = 0; i < childrenA.Count; i++)
        {
            AssertSubtreesEquivalent(arenaA, childrenA[i], arenaB, childrenB[i]);
        }
    }

    [Fact]
    public void CounterCard_PureCSharpDeclarative_ProducesIdenticalTopologyStylesLayoutAndUpdatesAsWowUi()
    {
        var lightTheme = ThemeEngine.Resolve();
        var darkCompactTheme = ThemeEngine.Resolve(new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact]
        });

        var schedulerWow = new ReactiveScheduler();
        var arenaWow = new NodeArena();
        var hostWow = arenaWow.CreateNode(ElementTag.Root, "Host");
        var cacheWow = new StyleSheetCache();
        var layoutWow = new FlexLayoutEngine();

        var schedulerDecl = new ReactiveScheduler();
        var arenaDecl = new NodeArena();
        var hostDecl = arenaDecl.CreateNode(ElementTag.Root, "Host");
        var cacheDecl = new StyleSheetCache();
        var layoutDecl = new FlexLayoutEngine();

        CounterCard wowCard;
        using (schedulerWow.EnterScope())
        {
            wowCard = new CounterCard { Heading = "Equivalence Proof" };
            wowCard.Mount(arenaWow, hostWow);
        }

        DeclarativeCounterCard declCard;
        using (schedulerDecl.EnterScope())
        {
            declCard = new DeclarativeCounterCard { Heading = "Equivalence Proof" };
            declCard.Mount(arenaDecl, hostDecl);
        }

        // 1. Initial Light theme + layout -> bit-for-bit identical topology, ComputedStyle, and LayoutBox rects!
        wowCard.ApplyTheme(arenaWow, in lightTheme, cacheWow);
        declCard.ApplyTheme(arenaDecl, in lightTheme, cacheDecl);
        layoutWow.ComputeLayout(arenaWow, hostWow, 800f, 600f);
        layoutDecl.ComputeLayout(arenaDecl, hostDecl, 800f, 600f);

        Assert.Equal(arenaWow.ActiveCount, arenaDecl.ActiveCount);
        AssertSubtreesEquivalent(arenaWow, wowCard.RootNode, arenaDecl, declCard.RootNode);

        var wowButton = CollectChildren(arenaWow, wowCard.RootNode)[2];
        var declButton = CollectChildren(arenaDecl, declCard.RootNode)[2];

        // 2. Click #1 -> ClickCount=1, IsHighlighted=true (.card.active border becomes ColorPrimary)!
        Assert.True(arenaWow.DispatchEvent(wowButton, EventKind.Click));
        Assert.True(arenaDecl.DispatchEvent(declButton, EventKind.Click));
        schedulerWow.FlushFrame();
        schedulerDecl.FlushFrame();
        StyleResolver.ResolveDirtyTree(arenaWow, wowCard.RootNode);
        StyleResolver.ResolveDirtyTree(arenaDecl, declCard.RootNode);
        layoutWow.ComputeLayout(arenaWow, hostWow, 800f, 600f);
        layoutDecl.ComputeLayout(arenaDecl, hostDecl, 800f, 600f);

        Assert.Equal(lightTheme.Alias.ColorPrimary.Packed, StyleResolver.GetComputedStyle(arenaDecl, declCard.RootNode).BorderColorRgba);
        AssertSubtreesEquivalent(arenaWow, wowCard.RootNode, arenaDecl, declCard.RootNode);

        // 3. Hover on button -> background switches to ColorPrimaryHover identically!
        arenaWow.SetStateFlag(wowButton, ElementStateFlags.Hover, true);
        arenaDecl.SetStateFlag(declButton, ElementStateFlags.Hover, true);
        StyleResolver.ResolveDirtyTree(arenaWow, wowCard.RootNode);
        StyleResolver.ResolveDirtyTree(arenaDecl, declCard.RootNode);

        Assert.Equal(lightTheme.Alias.ColorPrimaryHover.Packed, StyleResolver.GetComputedStyle(arenaDecl, declButton).BackgroundRgba);
        AssertSubtreesEquivalent(arenaWow, wowCard.RootNode, arenaDecl, declCard.RootNode);

        // 4. Click #2 + leave hover -> ClickCount=2, .active removed, border resets to ColorBorderSecondary!
        arenaWow.SetStateFlag(wowButton, ElementStateFlags.Hover, false);
        arenaDecl.SetStateFlag(declButton, ElementStateFlags.Hover, false);
        arenaWow.DispatchEvent(wowButton, EventKind.Click);
        arenaDecl.DispatchEvent(declButton, EventKind.Click);
        schedulerWow.FlushFrame();
        schedulerDecl.FlushFrame();
        StyleResolver.ResolveDirtyTree(arenaWow, wowCard.RootNode);
        StyleResolver.ResolveDirtyTree(arenaDecl, declCard.RootNode);
        layoutWow.ComputeLayout(arenaWow, hostWow, 800f, 600f);
        layoutDecl.ComputeLayout(arenaDecl, hostDecl, 800f, 600f);

        Assert.Equal(lightTheme.Alias.ColorBorderSecondary.Packed, StyleResolver.GetComputedStyle(arenaDecl, declCard.RootNode).BorderColorRgba);
        AssertSubtreesEquivalent(arenaWow, wowCard.RootNode, arenaDecl, declCard.RootNode);

        // 5. Switch to Dark + Compact theme -> styles and compact layout heights match identically!
        wowCard.ApplyTheme(arenaWow, in darkCompactTheme, cacheWow);
        declCard.ApplyTheme(arenaDecl, in darkCompactTheme, cacheDecl);
        layoutWow.ComputeLayout(arenaWow, hostWow, 800f, 600f);
        layoutDecl.ComputeLayout(arenaDecl, hostDecl, 800f, 600f);

        AssertSubtreesEquivalent(arenaWow, wowCard.RootNode, arenaDecl, declCard.RootNode);

        // 6. Teardown leaves zero leaked nodes and zero leaked effects in both!
        wowCard.Unmount(arenaWow);
        wowCard.Dispose();
        declCard.Unmount(arenaDecl);
        declCard.Dispose();

        Assert.Equal(1, arenaWow.ActiveCount);
        Assert.Equal(1, arenaDecl.ActiveCount);
        Assert.Equal(0, schedulerWow.ActiveEffectsCount);
        Assert.Equal(0, schedulerDecl.ActiveEffectsCount);
        Assert.Equal(0, declCard.ClickCount.SubscriberCount);
        Assert.Equal(0, declCard.IsHighlighted.SubscriberCount);
    }

    [Fact]
    public void DeclarativeControlFlow_IfSwitchForObservableAndAdjacentAnchors_MaintainOrderAndPreserveKeyedNodes()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");

        var showAlert = new Signal<bool>(false, scheduler);
        var tabIndex = new Signal<int>(0, scheduler);
        var items = new ObservableCollection<TodoEntry>
        {
            new(1, "Alpha"),
            new(2, "Beta"),
            new(3, "Gamma")
        };

        var panel = Ui.CreateComponent(() =>
            Ui.Div("dashboard", [
                Ui.Text("Header").DebugName("Header"),
                Ui.If(showAlert, () => Ui.Div("alert").DebugName("Alert")),
                Ui.Switch(
                    () => tabIndex.Value,
                    branch => branch switch
                    {
                        0 => Ui.Text("Tab0").DebugName("Tab0"),
                        1 => Ui.Fragment(Ui.Span("Tab1A").DebugName("Tab1A"), Ui.Span("Tab1B").DebugName("Tab1B")),
                        _ => null
                    }),
                Ui.For(items, static item => item.Id, item =>
                    Ui.Text(item.Title).DebugName($"Item-{item.Id}")),
                Ui.Text("Footer").DebugName("Footer")
            ]));

        using (scheduler.EnterScope())
        {
            panel.Mount(arena, host);
        }

        Assert.Equal(["Header", "Tab0", "Item-1", "Item-2", "Item-3", "Footer"], CollectChildNames(arena, panel.RootNode));

        var initialNodes = CollectChildren(arena, panel.RootNode);
        var item1Node = initialNodes[2];
        var item2Node = initialNodes[3];
        var item3Node = initialNodes[4];

        // Toggle Alert on (was empty before Tab0) -> inserts right between Header and Tab0!
        showAlert.Value = true;
        scheduler.FlushFrame();
        Assert.Equal(["Header", "Alert", "Tab0", "Item-1", "Item-2", "Item-3", "Footer"], CollectChildNames(arena, panel.RootNode));

        // Switch tab to multi-node fragment branch 1 -> replaces Tab0 cleanly!
        tabIndex.Value = 1;
        scheduler.FlushFrame();
        Assert.Equal(["Header", "Alert", "Tab1A", "Tab1B", "Item-1", "Item-2", "Item-3", "Footer"], CollectChildNames(arena, panel.RootNode));

        // Incremental ObservableCollection Move + Add + Remove keep surviving NodeIds alive!
        items.Move(2, 0);
        items.Insert(1, new TodoEntry(4, "Delta"));
        items.RemoveAt(2); // removes Alpha (1)
        Assert.Equal(["Header", "Alert", "Tab1A", "Tab1B", "Item-3", "Item-4", "Item-2", "Footer"], CollectChildNames(arena, panel.RootNode));

        var afterListOps = CollectChildren(arena, panel.RootNode);
        Assert.Equal(item3Node, afterListOps[4]);
        Assert.Equal(item2Node, afterListOps[6]);
        Assert.False(arena.IsAlive(item1Node));

        // Switch tab to empty branch and toggle Alert off -> still anchored before Item-3!
        tabIndex.Value = 99;
        showAlert.Value = false;
        scheduler.FlushFrame();
        Assert.Equal(["Header", "Item-3", "Item-4", "Item-2", "Footer"], CollectChildNames(arena, panel.RootNode));

        // Re-enable Alert when Switch is empty -> Alert MUST still insert before Item-3 (chained through empty Switch)!
        showAlert.Value = true;
        scheduler.FlushFrame();
        Assert.Equal(["Header", "Alert", "Item-3", "Item-4", "Item-2", "Footer"], CollectChildNames(arena, panel.RootNode));

        panel.Unmount(arena);
        panel.Dispose();
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, showAlert.SubscriberCount);
        Assert.Equal(0, tabIndex.SubscriberCount);
    }

    [Fact]
    public void DeclarativeComposition_ChildComponentSlotsFallbackAndScopedStyleIsolation()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();

        DeclarativeScopedParent parent;
        using (scheduler.EnterScope())
        {
            parent = new DeclarativeScopedParent();
            parent.Mount(arena, host);
        }

        Assert.NotNull(parent.CapturedCard);
        Assert.False(parent.ParentProjectedBadgeRef.Current.IsNone);
        Assert.False(parent.CapturedCard!.OwnBadgeRef.Current.IsNone);

        parent.ApplyTheme(arena, in theme, cache);
        parent.CapturedCard.ApplyTheme(arena, in theme, cache);

        // Lexical scope isolation: child's own `.badge` is blue, while parent's slotted `.badge` is red!
        var childBadgeStyle = StyleResolver.GetComputedStyle(arena, parent.CapturedCard.OwnBadgeRef.Current);
        var projectedBadgeStyle = StyleResolver.GetComputedStyle(arena, parent.ParentProjectedBadgeRef.Current);

        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, childBadgeStyle.BackgroundRgba);
        Assert.Equal(ColorRgba.FromHex("#FF4D4F").Packed, projectedBadgeStyle.BackgroundRgba);

        // Verify named header slot, default slot, child's own badge, and fallback footer order.
        Assert.Equal(
            ["CustomHeader", "OwnBadge", "SlottedBody", "FallbackFooter"],
            CollectChildNames(arena, parent.CapturedCard.RootNode));

        // Unmounting parent cascades to child component and slotted reactive effects with 0 leaks.
        parent.Unmount(arena);
        parent.Dispose();
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
    }

    [Fact]
    public void DeclarativeBindings_DataStyleTransformTwoWayInputCommandAndRefs_WorkEndToEnd()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();

        var status = new Signal<string>("idle", scheduler);
        var dimmed = new Signal<bool>(false, scheduler);
        var offsetX = new Signal<float>(0f, scheduler);
        var inputValue = new Signal<string>("hello", scheduler);
        var canSave = false;
        var saveCount = 0;
        var saveCommand = new RelayCommand(() => saveCount++, () => canSave);

        var boxRef = new NodeRef();
        var inputRef = new NodeRef();
        var buttonRef = new NodeRef();
        var scrollRef = NodeId.None;

        var compKey = ComponentStyleKey.Register("WowUI.Tests.BindingsProbe");
        var component = Ui.CreateComponent(
            () => Ui.ScrollView("scroller", [
                Ui.Div("box")
                  .Ref(boxRef)
                  .Boundary(NodeBoundaryFlags.RepaintBoundary)
                  .TabIndex(0)
                  .Data("status", () => status.Value)
                  .Style(s => s.Width(240f))
                  .StyleWhen(s => s.Opacity(dimmed.Value ? 0.5f : 1f))
                  .Transform(() => (offsetX.Value, 12f, dimmed.Value ? 0.5f : 1f)),
                Ui.Input(inputValue).Ref(inputRef),
                Ui.Button("Save").Ref(buttonRef).Command(saveCommand)
            ]).Ref(id => scrollRef = id),
            styleKey: compKey,
            buildStyles: static (css, in token) =>
            {
                css.Rule(".box[data-status=\"ready\"]").Background(token.ColorSuccess);
            });

        using (scheduler.EnterScope())
        {
            component.Mount(arena, host);
        }

        component.ApplyTheme(arena, in theme, cache);

        Assert.Equal(component.RootNode, scrollRef);
        Assert.Equal(ElementTag.ScrollView, arena.GetTag(scrollRef));
        Assert.Equal(NodeBoundaryFlags.RepaintBoundary, arena.GetBoundaries(boxRef.Current));
        Assert.Equal(0, arena.GetTabIndex(boxRef.Current));
        Assert.Equal(240f, StyleResolver.GetComputedStyle(arena, boxRef.Current).Width);
        Assert.Equal(1f, StyleResolver.GetComputedStyle(arena, boxRef.Current).Opacity);
        Assert.Equal(0u, StyleResolver.GetComputedStyle(arena, boxRef.Current).BackgroundRgba);

        // Reactive data-* + StyleWhen (preserving static Width=240!) + Transform fast path
        status.Value = "ready";
        dimmed.Value = true;
        offsetX.Value = 36f;
        scheduler.FlushFrame();
        StyleResolver.ResolveDirtyTree(arena, component.RootNode);

        var boxStyle = StyleResolver.GetComputedStyle(arena, boxRef.Current);
        Assert.Equal("ready", StyleResolver.GetDataAttribute(arena, boxRef.Current, "data-status"));
        Assert.Equal(theme.Alias.ColorSuccess.Packed, boxStyle.BackgroundRgba);
        Assert.Equal(240f, boxStyle.Width); // static inline style preserved!
        Assert.Equal(0.5f, boxStyle.Opacity);
        Assert.Equal(36f, arena.GetVisualStyle(boxRef.Current).TranslateX);
        Assert.Equal(12f, arena.GetVisualStyle(boxRef.Current).TranslateY);

        // Two-way Input binding
        Assert.Equal("hello", arena.GetText(inputRef.Current));
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, inputRef.Current) { Text = "world" });
        Assert.Equal("world", inputValue.Value);
        inputValue.Value = "wowui";
        scheduler.FlushFrame();
        Assert.Equal("wowui", arena.GetText(inputRef.Current));

        // ICommand binding
        Assert.True((arena.GetState(buttonRef.Current) & ElementStateFlags.Disabled) != 0);
        arena.DispatchEvent(buttonRef.Current, EventKind.Click);
        Assert.Equal(0, saveCount);

        canSave = true;
        saveCommand.NotifyCanExecuteChanged();
        Assert.Equal(ElementStateFlags.None, arena.GetState(buttonRef.Current) & ElementStateFlags.Disabled);
        arena.DispatchEvent(buttonRef.Current, EventKind.Click);
        Assert.Equal(1, saveCount);

        component.Unmount(arena);
        component.Dispose();
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.True(boxRef.Current.IsNone);
        Assert.True(inputRef.Current.IsNone);
        Assert.True(buttonRef.Current.IsNone);
    }

    [Fact]
    public void DeclarativeNestedIfInsideFor_AndExtendedLayoutConfigurator_WorkCleanly()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");

        var aVisible = new Signal<bool>(false, scheduler);
        var bVisible = new Signal<bool>(true, scheduler);
        var list = new Signal<IReadOnlyList<ToggleTodo>>([
            new ToggleTodo(1, "A", aVisible),
            new ToggleTodo(2, "B", bVisible)
        ], scheduler);

        var gridRef = new NodeRef();
        var comp = Ui.CreateComponent(() =>
            Ui.Div("grid-box", [
                Ui.For(() => list.Value, static item => item.Id, item =>
                    Ui.If(item.Visible, () => Ui.Text(item.Label).DebugName($"Item-{item.Label}"))),
                Ui.Text("End").DebugName("End")
            ])
            .Ref(gridRef)
            .Layout((table, id) =>
            {
                ref var ext = ref LayoutStyleTable.Edit(arena, id);
                ext.OverflowY = OverflowMode.Scroll;
            }));

        using (scheduler.EnterScope())
        {
            comp.Mount(arena, host);
        }

        Assert.Equal(OverflowMode.Scroll, LayoutStyleTable.GetStyle(arena, gridRef.Current).OverflowY);
        Assert.Equal(["Item-B", "End"], CollectChildNames(arena, comp.RootNode));

        // Reorder while A is hidden -> [B, A], then show A -> must materialize AFTER B (before End)!
        list.Value = [list.Value[1], list.Value[0]];
        scheduler.FlushFrame();
        aVisible.Value = true;
        scheduler.FlushFrame();
        Assert.Equal(["Item-B", "Item-A", "End"], CollectChildNames(arena, comp.RootNode));

        // Reorder back to [A, B] -> materialized Item-A moves before Item-B!
        list.Value = [list.Value[1], list.Value[0]];
        scheduler.FlushFrame();
        Assert.Equal(["Item-A", "Item-B", "End"], CollectChildNames(arena, comp.RootNode));

        comp.Unmount(arena);
        comp.Dispose();
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, aVisible.SubscriberCount);
        Assert.Equal(0, bVisible.SubscriberCount);
    }

    [Fact]
    public void DeclarativeNestedElementContainerInsideForWithTrailingFooter_IsolatesActiveSlotAndReordersCleanly()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");

        var aBadge = new Signal<bool>(false, scheduler);
        var bBadge = new Signal<bool>(true, scheduler);
        var cBadge = new Signal<bool>(false, scheduler);
        var items = new ObservableCollection<ToggleTodo>
        {
            new(1, "A", aBadge),
            new(2, "B", bBadge),
            new(3, "C", cBadge)
        };

        // Regression for P0 child-container ActiveSlot leak:
        // Outer Ui.For has a trailing sibling Footer, while each item mounts a wrapper Ui.Div containing
        // an inner Ui.If + static Tail sibling (different parent container from the outer list!).
        var comp = Ui.CreateComponent(() =>
            Ui.Div("outer-list", [
                Ui.For(items, static item => item.Id, item =>
                    Ui.Div("row")
                      .DebugName($"Row-{item.Label}")
                      .Children([
                          Ui.If(item.Visible, () => Ui.Span("badge").DebugName($"Badge-{item.Label}")),
                          Ui.Text($"Tail-{item.Label}").DebugName($"Tail-{item.Label}")
                      ])),
                Ui.Text("Footer").DebugName("Footer")
            ]));

        using (scheduler.EnterScope())
        {
            comp.Mount(arena, host);
        }

        Assert.Equal(["Row-A", "Row-B", "Row-C", "Footer"], CollectChildNames(arena, comp.RootNode));

        var initialRows = CollectChildren(arena, comp.RootNode);
        var rowA = initialRows[0];
        var rowB = initialRows[1];
        var rowC = initialRows[2];

        Assert.Equal(["Tail-A"], CollectChildNames(arena, rowA));
        Assert.Equal(["Badge-B", "Tail-B"], CollectChildNames(arena, rowB));
        Assert.Equal(["Tail-C"], CollectChildNames(arena, rowC));

        // 1. Toggle inner Ui.If inside Row-A (initially empty) -> MUST insert before Tail-A inside Row-A (NOT before Footer!).
        aBadge.Value = true;
        scheduler.FlushFrame();
        Assert.Equal(["Badge-A", "Tail-A"], CollectChildNames(arena, rowA));
        Assert.Equal(["Row-A", "Row-B", "Row-C", "Footer"], CollectChildNames(arena, comp.RootNode));

        // 2. Reorder outer Ui.For -> Move Row-C before Row-A, then Move Row-B to end (before Footer).
        // Must move ONLY Row-* nodes without trying to MoveBefore Badge-* under outer-list!
        items.Move(2, 0); // [C, A, B]
        items.Move(1, 2); // [C, B, A]
        Assert.Equal(["Row-C", "Row-B", "Row-A", "Footer"], CollectChildNames(arena, comp.RootNode));

        // Exact Row NodeIds preserved and inner subtrees intact!
        var reorderedRows = CollectChildren(arena, comp.RootNode);
        Assert.Equal(rowC, reorderedRows[0]);
        Assert.Equal(rowB, reorderedRows[1]);
        Assert.Equal(rowA, reorderedRows[2]);
        Assert.Equal(["Badge-A", "Tail-A"], CollectChildNames(arena, rowA));
        Assert.Equal(["Badge-B", "Tail-B"], CollectChildNames(arena, rowB));

        // 3. Toggle inner Ui.If inside moved Row-C and Row-B -> still anchored cleanly inside their own rows!
        cBadge.Value = true;
        bBadge.Value = false;
        scheduler.FlushFrame();
        Assert.Equal(["Badge-C", "Tail-C"], CollectChildNames(arena, rowC));
        Assert.Equal(["Tail-B"], CollectChildNames(arena, rowB));
        Assert.Equal(["Row-C", "Row-B", "Row-A", "Footer"], CollectChildNames(arena, comp.RootNode));

        comp.Unmount(arena);
        comp.Dispose();
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, aBadge.SubscriberCount);
        Assert.Equal(0, bBadge.SubscriberCount);
        Assert.Equal(0, cBadge.SubscriberCount);
    }

    private readonly record struct ToggleTodo(int Id, string Label, Signal<bool> Visible);

    private readonly record struct TodoEntry(int Id, string Title);

    /// <summary>Pure C# equivalent of <c>samples/WowUI.Demo.Shared/CounterCard.wowui</c>.</summary>
    private sealed class DeclarativeCounterCard : DeclarativeComponent
    {
        public static readonly ComponentStyleKey CardStyleKey =
            ComponentStyleKey.Register("WowUI.Tests.DeclarativeCounterCard");

        public override ComponentStyleKey StyleKey => CardStyleKey;

        public string Heading { get; set; } = "WowUI .wowui Native Component";
        public Signal<int> ClickCount { get; } = new(0);
        public Signal<bool> IsHighlighted { get; } = new(false);

        public void Increment()
        {
            ClickCount.Value++;
            IsHighlighted.Value = ClickCount.Value % 2 == 1;
        }

        protected override UiNode Render() =>
            Ui.Div("card")
              .ClassWhen("active", IsHighlighted)
              .Children([
                  Ui.Text(Heading).Class("title"),
                  Ui.Text(ClickCount).Class("counter"),
                  Ui.Button("+1 Click").Class("action-btn").OnClick(Increment)
              ]);

        protected override void BuildStyles(StyleSheetBuilder css, in AliasToken token)
        {
            css.Rule(".card")
               .FlexColumn()
               .Width(360f)
               .Gap(token.MarginSM)
               .Padding(token.PaddingMD)
               .Background(token.ColorBgContainer)
               .BorderColor(token.ColorBorderSecondary)
               .BorderRadius(token.BorderRadiusLG);

            css.Rule(".card.active")
               .BorderColor(token.ColorPrimary);

            css.Rule(".title")
               .FontSize(token.FontSizeLG)
               .Color(token.ColorText);

            css.Rule(".counter")
               .FontSize(token.FontSize)
               .Color(token.ColorTextSecondary);

            var primaryHover = token.ColorPrimaryHover;
            css.Rule(".action-btn")
               .Height(token.ControlHeight)
               .Padding(token.PaddingSM)
               .Background(token.ColorPrimary)
               .Color(ColorRgba.FromHex("#FFFFFF"))
               .BorderRadius(token.BorderRadius)
               .When(ElementStateFlags.Hover, hover => hover.Background(primaryHover));
        }
    }

    private sealed class DeclarativeSlottedCard : DeclarativeComponent
    {
        public static readonly ComponentStyleKey CardKey =
            ComponentStyleKey.Register("WowUI.Tests.DeclarativeSlottedCard");

        public override ComponentStyleKey StyleKey => CardKey;
        public NodeRef OwnBadgeRef { get; } = new();

        protected override UiNode Render() =>
            Ui.Div("slot-card", [
                Ui.Slot("header"),
                Ui.Span("Child").Class("badge").DebugName("OwnBadge").Ref(OwnBadgeRef),
                Ui.Slot(),
                Ui.Slot("footer", Ui.Text("Default Footer").DebugName("FallbackFooter"))
            ]);

        protected override void BuildStyles(StyleSheetBuilder css, in AliasToken token)
        {
            css.Rule(".badge").Background(ColorRgba.FromHex("#1677FF"));
        }
    }

    private sealed class DeclarativeScopedParent : DeclarativeComponent
    {
        public static readonly ComponentStyleKey ParentKey =
            ComponentStyleKey.Register("WowUI.Tests.DeclarativeScopedParent");

        public override ComponentStyleKey StyleKey => ParentKey;
        public Signal<int> Counter { get; } = new(42);
        public DeclarativeSlottedCard? CapturedCard { get; private set; }
        public NodeRef ParentProjectedBadgeRef { get; } = new();

        protected override UiNode Render() =>
            Ui.Div("parent-shell", [
                Ui.Component(() => new DeclarativeSlottedCard())
                  .Ref(card => CapturedCard = card)
                  .Slot("header", Ui.Text("Custom Header").DebugName("CustomHeader"))
                  .Children([
                      Ui.Span(() => $"Projected:{Counter.Value}")
                        .Class("badge")
                        .DebugName("SlottedBody")
                        .Ref(ParentProjectedBadgeRef)
                  ])
            ]);

        protected override void BuildStyles(StyleSheetBuilder css, in AliasToken token)
        {
            css.Rule(".badge").Background(ColorRgba.FromHex("#FF4D4F"));
        }
    }
}

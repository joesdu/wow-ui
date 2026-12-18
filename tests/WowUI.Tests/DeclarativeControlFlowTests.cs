using System.Collections.ObjectModel;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Deterministic unit tests covering Track 1 pure C# declarative control-flow enhancements:
/// nullable child skipping, <see cref="Ui.Empty"/>/<see cref="Ui.Nothing"/>, <see cref="UiChildrenBuilder"/>,
/// <see cref="Ui.Repeat(int, Func{int, UiNode})"/>, <see cref="Ui.Each{T}(IEnumerable{T}, Func{T, int, UiNode})"/>,
/// generic <see cref="Ui.Switch{TValue}(Func{TValue}, Func{TValue, UiNode}, IEqualityComparer{TValue})"/>,
/// <see cref="Ui.ForReactive{TItem, TKey}(Func{IEnumerable{TItem}}, Func{TItem, TKey}, Func{IReadOnlySignal{TItem}, IReadOnlySignal{int}, UiNode}, IEqualityComparer{TKey})"/>,
/// and <see cref="Ui.Dynamic(Action{UiChildrenBuilder})"/>.
/// </summary>
public sealed class DeclarativeControlFlowTests
{
    private static readonly string[] SampleTags = ["alpha", "beta"];
    private static readonly string[] SampleLabels = ["File", "Edit", "SkipMe", "View"];
    private static readonly string[] InitialDynamicTags = ["A", "B"];
    private static readonly string[] UpdatedDynamicTags = ["C", "D", "E"];

    private enum DemoTab
    {
        Overview,
        Metrics,
        Settings
    }

    private readonly record struct MetricRow(int Id, string Label, int Score);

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

    private static string[] CollectChildTexts(NodeArena arena, NodeId parent)
        => CollectChildren(arena, parent).Select(n => arena.GetText(n) ?? string.Empty).ToArray();

    [Fact]
    public void NullableChildrenAndUiEmpty_SilentlySkipNullsWithoutBreakingOrder()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");

        SlottedBoxComponent? mountedBox = null;
        IEnumerable<UiNode?> seqWithNulls =
        [
            null,
            Ui.Text("Seq1").DebugName("Seq1"),
            Ui.Empty,
            null,
            Ui.Text("Seq2").DebugName("Seq2"),
            Ui.Nothing()
        ];

        var root = Ui.CreateComponent(() =>
            Ui.Div(
                "cls",
                Ui.Text("A").DebugName("A"),
                null,
                Ui.Empty,
                Ui.Nothing(),
                Ui.Fragment(
                    Ui.Text("F1").DebugName("F1"),
                    null,
                    Ui.Empty,
                    Ui.Nothing(),
                    Ui.Text("F2").DebugName("F2")),
                Ui.Fragment(seqWithNulls),
                Ui.Component(() => new SlottedBoxComponent())
                    .Ref(box => mountedBox = box)
                    .Slot("header", null, Ui.Text("SlotHead").DebugName("SlotHead"), Ui.Empty, Ui.Nothing())
                    .Children(null, Ui.Empty, Ui.Text("SlotBody1").DebugName("SlotBody1"), null, Ui.Nothing(), Ui.Text("SlotBody2").DebugName("SlotBody2")),
                Ui.Text("B").DebugName("B"))
              .Child(null)
              .Child(Ui.Empty)
              .Child(Ui.Nothing())
              .Child(Ui.Text("C").DebugName("C")));

        using (scheduler.EnterScope())
        {
            root.Mount(arena, host);
        }

        Assert.NotNull(mountedBox);
        Assert.Equal(
            ["A", "F1", "F2", "Seq1", "Seq2", "SlottedBox", "B", "C"],
            CollectChildNames(arena, root.RootNode));

        Assert.Equal(
            ["SlotHead", "SlotBody1", "SlotBody2"],
            CollectChildNames(arena, mountedBox!.RootNode));

        Assert.Equal(
            ["A", "F1", "F2", "Seq1", "Seq2", string.Empty, "B", "C"],
            CollectChildTexts(arena, root.RootNode));

        root.Unmount(arena);
        root.Dispose();
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
    }

    [Fact]
    public void UiChildrenBuilder_SupportsNativeIfForForeachNestedDivAndChaining()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();

        var includeBanner = true;
        var excludeFooter = false;
        var clickedIndices = new List<int>();
        var nestedRef = new NodeRef();
        var buttonRefs = new NodeRef[10];
        for (var i = 0; i < buttonRefs.Length; i++)
        {
            buttonRefs[i] = new NodeRef();
        }

        var styleKey = ComponentStyleKey.Register("WowUI.Tests.BuilderScopeProbe");
        var component = Ui.CreateComponent(
            () => Ui.Div("page", b =>
            {
                if (includeBanner)
                {
                    b.Text("Welcome").Class("banner").DebugName("Banner");
                }

                for (var i = 0; i < 10; i++)
                {
                    var captured = i;
                    b.Button($"Btn-{captured}")
                     .Class("item-btn")
                     .DebugName($"Btn-{captured}")
                     .Ref(buttonRefs[captured])
                     .OnClick(() => clickedIndices.Add(captured));
                }

                b.Div("nested", nested =>
                {
                    foreach (var tag in SampleTags)
                    {
                        nested.Span($"#{tag}").Class("tag-chip").DebugName($"Tag-{tag}");
                    }

                    nested.Add(null);
                    nested.Add(Ui.Empty);
                }).DebugName("Nested").Ref(nestedRef);

                if (excludeFooter)
                {
                    b.Text("HiddenFooter").DebugName("HiddenFooter");
                }
            }),
            styleKey: styleKey,
            buildStyles: static (css, in _) =>
            {
                css.Rule(".page").Background(ColorRgba.FromHex("#101010"));
                css.Rule(".item-btn").Background(ColorRgba.FromHex("#1677FF"));
                css.Rule(".nested").Background(ColorRgba.FromHex("#202020"));
                css.Rule(".tag-chip").Color(ColorRgba.FromHex("#52C41A"));
            });

        using (scheduler.EnterScope())
        {
            component.Mount(arena, host);
        }

        component.ApplyTheme(arena, in theme, cache);

        Assert.Equal(
            [
                "Banner",
                "Btn-0", "Btn-1", "Btn-2", "Btn-3", "Btn-4",
                "Btn-5", "Btn-6", "Btn-7", "Btn-8", "Btn-9",
                "Nested"
            ],
            CollectChildNames(arena, component.RootNode));

        Assert.Equal(["Tag-alpha", "Tag-beta"], CollectChildNames(arena, nestedRef.Current));
        Assert.Equal(["#alpha", "#beta"], CollectChildTexts(arena, nestedRef.Current));

        // Verify button click chaining wired all 10 buttons cleanly.
        Assert.True(arena.DispatchEvent(buttonRefs[0].Current, EventKind.Click));
        Assert.True(arena.DispatchEvent(buttonRefs[4].Current, EventKind.Click));
        Assert.True(arena.DispatchEvent(buttonRefs[9].Current, EventKind.Click));
        Assert.Equal<int>([0, 4, 9], clickedIndices);

        // Verify lexical CSS scope was preserved through nested UiChildrenBuilder calls.
        var pageStyle = StyleResolver.GetComputedStyle(arena, component.RootNode);
        var btnStyle = StyleResolver.GetComputedStyle(arena, buttonRefs[3].Current);
        var nestedStyle = StyleResolver.GetComputedStyle(arena, nestedRef.Current);
        var firstTagNode = CollectChildren(arena, nestedRef.Current)[0];
        var tagStyle = StyleResolver.GetComputedStyle(arena, firstTagNode);

        Assert.Equal(ColorRgba.FromHex("#101010").Packed, pageStyle.BackgroundRgba);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, btnStyle.BackgroundRgba);
        Assert.Equal(ColorRgba.FromHex("#202020").Packed, nestedStyle.BackgroundRgba);
        Assert.Equal(ColorRgba.FromHex("#52C41A").Packed, tagStyle.TextColorRgba);

        component.Unmount(arena);
        component.Dispose();
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
    }

    [Fact]
    public void UiRepeatAndUiEach_MountInlineStaticLoopsWithoutWrapperNodes()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");

        var zeroRepeatInvoked = 0;
        var negativeRepeatInvoked = 0;

        var toolbar = Ui.CreateComponent(() =>
            Ui.Div(
                "toolbar",
                Ui.Text("Head").DebugName("Head"),
                Ui.Repeat(10, i => Ui.Button($"R{i}").DebugName($"R{i}")),
                Ui.Repeat(0, _ =>
                {
                    zeroRepeatInvoked++;
                    return Ui.Text("Never").DebugName("NeverZero");
                }),
                Ui.Repeat(-2, _ =>
                {
                    negativeRepeatInvoked++;
                    return Ui.Text("Never").DebugName("NeverNeg");
                }),
                Ui.Each(SampleLabels, (label, index) =>
                    label == "SkipMe"
                        ? null
                        : Ui.Span($"{index}:{label}").DebugName($"E{index}-{label}")),
                Ui.Text("Tail").DebugName("Tail")));

        using (scheduler.EnterScope())
        {
            toolbar.Mount(arena, host);
        }

        Assert.Equal(0, zeroRepeatInvoked);
        Assert.Equal(0, negativeRepeatInvoked);

        // Every repeated and mapped node is a direct sibling inside "toolbar" with zero wrapper containers.
        Assert.Equal(
            [
                "Head",
                "R0", "R1", "R2", "R3", "R4", "R5", "R6", "R7", "R8", "R9",
                "E0-File", "E1-Edit", "E3-View",
                "Tail"
            ],
            CollectChildNames(arena, toolbar.RootNode));

        var directChildren = CollectChildren(arena, toolbar.RootNode);
        Assert.Equal(15, directChildren.Count);
        for (var i = 0; i < directChildren.Count; i++)
        {
            Assert.Equal(toolbar.RootNode, arena.GetTopology(directChildren[i]).Parent);
            Assert.True(arena.GetTopology(directChildren[i]).FirstChild.IsNone);
        }

        Assert.Equal("0:File", arena.GetText(directChildren[11]));
        Assert.Equal("1:Edit", arena.GetText(directChildren[12]));
        Assert.Equal("3:View", arena.GetText(directChildren[13]));

        toolbar.Unmount(arena);
        toolbar.Dispose();
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
    }

    [Fact]
    public void UiSwitchGeneric_SwitchesByEnumAndStringWithoutRebuildingUnchangedBranch()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");

        var tab = new Signal<DemoTab>(DemoTab.Overview, scheduler);
        var unrelatedTick = new Signal<int>(0, scheduler);
        var route = new Signal<string>("home", scheduler);
        var externalFeed = new Signal<string>("v1", scheduler);

        var enumFactoryCalls = 0;
        var stringFactoryCalls = 0;
        LifecycleProbeComponent? overviewProbe = null;
        LifecycleProbeComponent? metricsProbe = null;
        LifecycleProbeComponent? homeProbe = null;

        var hostComp = Ui.CreateComponent(() =>
            Ui.Div("switch-shell", [
                Ui.Text("Head").DebugName("Head"),
                Ui.Switch(
                    () =>
                    {
                        _ = unrelatedTick.Value;
                        return tab.Value;
                    },
                    current =>
                    {
                        enumFactoryCalls++;
                        return current switch
                        {
                            DemoTab.Overview => Ui.Component(() => new LifecycleProbeComponent("Overview", externalFeed))
                                .Ref(p => overviewProbe = p),
                            DemoTab.Metrics => Ui.Component(() => new LifecycleProbeComponent("Metrics", externalFeed))
                                .Ref(p => metricsProbe = p),
                            DemoTab.Settings => Ui.Empty,
                            _ => null
                        };
                    }),
                Ui.Text("Mid").DebugName("Mid"),
                Ui.Switch(
                    route,
                    current =>
                    {
                        stringFactoryCalls++;
                        if (string.Equals(current, "home", StringComparison.OrdinalIgnoreCase))
                        {
                            return Ui.Component(() => new LifecycleProbeComponent("RouteHome", externalFeed))
                                .Ref(p => homeProbe = p);
                        }
                        if (string.Equals(current, "about", StringComparison.OrdinalIgnoreCase))
                        {
                            return Ui.Text("AboutView").DebugName("AboutView");
                        }
                        return null;
                    },
                    StringComparer.OrdinalIgnoreCase),
                Ui.Text("Tail").DebugName("Tail")
            ]));

        using (scheduler.EnterScope())
        {
            hostComp.Mount(arena, host);
        }

        Assert.Equal(1, enumFactoryCalls);
        Assert.Equal(1, stringFactoryCalls);
        Assert.NotNull(overviewProbe);
        Assert.NotNull(homeProbe);
        Assert.Equal(2, externalFeed.SubscriberCount);
        Assert.Equal(["Head", "Overview", "Mid", "RouteHome", "Tail"], CollectChildNames(arena, hostComp.RootNode));

        var initialOverviewNode = overviewProbe!.RootNode;
        var initialHomeNode = homeProbe!.RootNode;

        // 1. Trigger valueGetter re-evaluation returning the SAME enum value and case-insensitive equal string:
        //    both mounted branches MUST remain untouched with identical NodeIds and zero factory rebuilds!
        unrelatedTick.Value = 1;
        route.Value = "HOME";
        scheduler.FlushFrame();

        Assert.Equal(1, enumFactoryCalls);
        Assert.Equal(1, stringFactoryCalls);
        Assert.Equal(initialOverviewNode, CollectChildren(arena, hostComp.RootNode)[1]);
        Assert.Equal(initialHomeNode, CollectChildren(arena, hostComp.RootNode)[3]);
        Assert.False(overviewProbe.Unmounted);
        Assert.False(homeProbe.Unmounted);

        // 2. Switch enum branch to Metrics: Overview unmounts & disposes cleanly, Metrics mounts before Mid!
        tab.Value = DemoTab.Metrics;
        scheduler.FlushFrame();

        Assert.Equal(2, enumFactoryCalls);
        Assert.True(overviewProbe.Unmounted);
        Assert.True(overviewProbe.Disposed);
        Assert.False(arena.IsAlive(initialOverviewNode));
        Assert.NotNull(metricsProbe);
        Assert.Equal(2, externalFeed.SubscriberCount);
        Assert.Equal(["Head", "Metrics", "Mid", "RouteHome", "Tail"], CollectChildNames(arena, hostComp.RootNode));

        // 3. Switch enum to Ui.Empty (Settings) and string to "about": old probes unmount & drop subscriptions!
        var metricsNode = metricsProbe!.RootNode;
        tab.Value = DemoTab.Settings;
        route.Value = "about";
        scheduler.FlushFrame();

        Assert.True(metricsProbe.Unmounted);
        Assert.True(metricsProbe.Disposed);
        Assert.True(homeProbe.Unmounted);
        Assert.True(homeProbe.Disposed);
        Assert.False(arena.IsAlive(metricsNode));
        Assert.False(arena.IsAlive(initialHomeNode));
        Assert.Equal(0, externalFeed.SubscriberCount);
        Assert.Equal(["Head", "Mid", "AboutView", "Tail"], CollectChildNames(arena, hostComp.RootNode));

        // 4. Switch enum back from empty to Overview: remounts cleanly right between Head and Mid!
        tab.Value = DemoTab.Overview;
        scheduler.FlushFrame();

        Assert.Equal(1, externalFeed.SubscriberCount);
        Assert.Equal(["Head", "Overview", "Mid", "AboutView", "Tail"], CollectChildNames(arena, hostComp.RootNode));

        hostComp.Unmount(arena);
        hostComp.Dispose();
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, tab.SubscriberCount);
        Assert.Equal(0, unrelatedTick.SubscriberCount);
        Assert.Equal(0, route.SubscriberCount);
        Assert.Equal(0, externalFeed.SubscriberCount);
    }

    [Fact]
    public void UiForReactive_UpdatesRetainedItemAndIndexSignalsInPlaceWithoutRemountingNodes()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");

        // Part A: Func<IEnumerable<T>> source (LIS reorder + in-place record edit + removal/addition)
        var prefix = new Signal<string>("P", scheduler);
        var listSignal = new Signal<IReadOnlyList<MetricRow>>(
            [
                new MetricRow(1, "Alpha", 10),
                new MetricRow(2, "Beta", 20),
                new MetricRow(3, "Gamma", 30)
            ],
            scheduler);

        var seqMountCount = 0;
        var seqComp = Ui.CreateComponent(() =>
            Ui.Div("seq-list", [
                Ui.ForReactive(
                    () => listSignal.Value,
                    static row => row.Id,
                    (itemSig, indexSig) =>
                    {
                        seqMountCount++;
                        return Ui.Text(() => $"{prefix.Value}|{indexSig.Value}:{itemSig.Value.Label}({itemSig.Value.Score})")
                            .DebugName($"Row-{itemSig.Value.Id}");
                    }),
                Ui.Text("End").DebugName("End")
            ]));

        // Part B: ObservableCollection<T> source (Add, Move, same-key Replace, Remove)
        var obsPrefix = new Signal<string>("O", scheduler);
        var obsItems = new ObservableCollection<MetricRow>
        {
            new(10, "One", 1),
            new(20, "Two", 2),
            new(30, "Three", 3)
        };

        var obsMountCount = 0;
        var obsComp = Ui.CreateComponent(() =>
            Ui.Div("obs-list", [
                Ui.ForReactive(
                    obsItems,
                    static row => row.Id,
                    (itemSig, indexSig) =>
                    {
                        obsMountCount++;
                        return Ui.Text(() => $"{obsPrefix.Value}|{indexSig.Value}:{itemSig.Value.Label}({itemSig.Value.Score})")
                            .DebugName($"Obs-{itemSig.Value.Id}");
                    }),
                Ui.Text("ObsEnd").DebugName("ObsEnd")
            ]));

        using (scheduler.EnterScope())
        {
            seqComp.Mount(arena, host);
            obsComp.Mount(arena, host);
        }

        Assert.Equal(3, seqMountCount);
        Assert.Equal(3, prefix.SubscriberCount);
        var seqInitial = CollectChildren(arena, seqComp.RootNode);
        var seqRow1 = seqInitial[0];
        var seqRow2 = seqInitial[1];
        var seqRow3 = seqInitial[2];

        Assert.Equal(
            ["P|0:Alpha(10)", "P|1:Beta(20)", "P|2:Gamma(30)", "End"],
            CollectChildTexts(arena, seqComp.RootNode));

        // LIS reorder + in-place record field edits MUST preserve exact NodeIds with zero remounts!
        listSignal.Value =
        [
            new MetricRow(3, "Gamma-v2", 33),
            new MetricRow(1, "Alpha-v2", 11),
            new MetricRow(2, "Beta-v2", 22)
        ];
        scheduler.FlushFrame();

        Assert.Equal(3, seqMountCount);
        var seqReordered = CollectChildren(arena, seqComp.RootNode);
        Assert.Equal(seqRow3, seqReordered[0]);
        Assert.Equal(seqRow1, seqReordered[1]);
        Assert.Equal(seqRow2, seqReordered[2]);
        Assert.Equal(
            ["P|0:Gamma-v2(33)", "P|1:Alpha-v2(11)", "P|2:Beta-v2(22)", "End"],
            CollectChildTexts(arena, seqComp.RootNode));

        // Remove key 2 and insert key 4 -> removed row disposes subscription cleanly, survivors keep NodeIds!
        listSignal.Value =
        [
            new MetricRow(4, "Delta", 40),
            new MetricRow(3, "Gamma-v3", 34),
            new MetricRow(1, "Alpha-v3", 12)
        ];
        scheduler.FlushFrame();

        Assert.Equal(4, seqMountCount);
        Assert.Equal(3, prefix.SubscriberCount);
        Assert.False(arena.IsAlive(seqRow2));
        var seqAfterRemove = CollectChildren(arena, seqComp.RootNode);
        Assert.Equal(seqRow3, seqAfterRemove[1]);
        Assert.Equal(seqRow1, seqAfterRemove[2]);
        Assert.Equal(
            ["P|0:Delta(40)", "P|1:Gamma-v3(34)", "P|2:Alpha-v3(12)", "End"],
            CollectChildTexts(arena, seqComp.RootNode));

        // Verify ObservableCollection Add / Move / same-key Replace / Remove
        Assert.Equal(3, obsMountCount);
        Assert.Equal(3, obsPrefix.SubscriberCount);
        var obsInitial = CollectChildren(arena, obsComp.RootNode);
        var obsRow10 = obsInitial[0];
        var obsRow20 = obsInitial[1];
        var obsRow30 = obsInitial[2];

        // Add
        obsItems.Add(new MetricRow(40, "Four", 4));
        scheduler.FlushFrame();
        Assert.Equal(4, obsMountCount);
        Assert.Equal(4, obsPrefix.SubscriberCount);
        var obsRow40 = CollectChildren(arena, obsComp.RootNode)[3];

        // Move index 2 (key 30) to index 0 -> [30, 10, 20, 40]
        obsItems.Move(2, 0);
        scheduler.FlushFrame();
        Assert.Equal(4, obsMountCount);
        var obsAfterMove = CollectChildren(arena, obsComp.RootNode);
        Assert.Equal(obsRow30, obsAfterMove[0]);
        Assert.Equal(obsRow10, obsAfterMove[1]);
        Assert.Equal(obsRow20, obsAfterMove[2]);
        Assert.Equal(obsRow40, obsAfterMove[3]);
        Assert.Equal(
            ["O|0:Three(3)", "O|1:One(1)", "O|2:Two(2)", "O|3:Four(4)", "ObsEnd"],
            CollectChildTexts(arena, obsComp.RootNode));

        // Replace at index 1 with SAME key (10) -> updates in place without recreating NodeId!
        obsItems[1] = new MetricRow(10, "One-Edited", 100);
        scheduler.FlushFrame();
        Assert.Equal(4, obsMountCount);
        Assert.Equal(obsRow10, CollectChildren(arena, obsComp.RootNode)[1]);
        Assert.Equal("O|1:One-Edited(100)", arena.GetText(obsRow10));

        // Remove index 2 (key 20) -> disposes removed row's subscription and shifts index 3 -> 2!
        obsItems.RemoveAt(2);
        scheduler.FlushFrame();
        Assert.False(arena.IsAlive(obsRow20));
        Assert.Equal(3, obsPrefix.SubscriberCount);
        var obsAfterRemove = CollectChildren(arena, obsComp.RootNode);
        Assert.Equal(obsRow30, obsAfterRemove[0]);
        Assert.Equal(obsRow10, obsAfterRemove[1]);
        Assert.Equal(obsRow40, obsAfterRemove[2]);
        Assert.Equal(
            ["O|0:Three(3)", "O|1:One-Edited(100)", "O|2:Four(4)", "ObsEnd"],
            CollectChildTexts(arena, obsComp.RootNode));

        seqComp.Unmount(arena);
        seqComp.Dispose();
        obsComp.Unmount(arena);
        obsComp.Dispose();

        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, listSignal.SubscriberCount);
        Assert.Equal(0, prefix.SubscriberCount);
        Assert.Equal(0, obsPrefix.SubscriberCount);
    }

    [Fact]
    public void UiDynamic_RebuildsLocalSubtreeOnTrackedSignalChangesWhilePreservingOuterInputAndFocus()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");
        var focus = new FocusManager(arena);

        var draftText = new Signal<string>("initial", scheduler);
        var showBanner = new Signal<bool>(true, scheduler);
        var tags = new Signal<string[]>(InitialDynamicTags, scheduler);
        var innerCounter = new Signal<string>("v1", scheduler);

        var inputRef = new NodeRef();
        var dynamicBuildCount = 0;
        var probes = new List<LifecycleProbeComponent>();

        var page = Ui.CreateComponent(() =>
            Ui.Div("editor-page", [
                Ui.Input(draftText).Ref(inputRef).DebugName("OuterInput"),
                Ui.Text("BeforeDynamic").DebugName("BeforeDynamic"),
                Ui.Dynamic(b =>
                {
                    dynamicBuildCount++;
                    if (showBanner.Value)
                    {
                        b.Component(() => new LifecycleProbeComponent("DynamicBanner", innerCounter))
                         .Ref(p => probes.Add(p));
                    }

                    foreach (var tag in tags.Value)
                    {
                        b.Span(() => $"{tag}:{innerCounter.Value}").DebugName($"Tag-{tag}");
                    }
                }),
                Ui.Text("AfterDynamic").DebugName("AfterDynamic")
            ]));

        using (scheduler.EnterScope())
        {
            page.Mount(arena, host);
        }

        var outerInputNode = inputRef.Current;
        Assert.False(outerInputNode.IsNone);
        Assert.Equal(1, dynamicBuildCount);
        Assert.Single(probes);
        Assert.Equal(3, innerCounter.SubscriberCount); // 1 banner + 2 tags
        Assert.Equal(
            ["OuterInput", "BeforeDynamic", "DynamicBanner", "Tag-A", "Tag-B", "AfterDynamic"],
            CollectChildNames(arena, page.RootNode));

        // Focus outer <input> with keyboard modality and enter draft text.
        Assert.True(focus.Focus(outerInputNode, FocusOrigin.Keyboard));
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, outerInputNode) { Text = "draft-in-progress" });
        Assert.Equal("draft-in-progress", draftText.Value);
        Assert.Equal("draft-in-progress", arena.GetText(outerInputNode));
        Assert.Equal(outerInputNode, focus.FocusedNode);
        Assert.True((arena.GetState(outerInputNode) & ElementStateFlags.Focus) != 0);
        Assert.True((arena.GetState(outerInputNode) & ElementStateFlags.FocusVisible) != 0);

        // Mutating an inner fine-grained signal must NOT rebuild the Ui.Dynamic subtree!
        var firstBannerNode = probes[0].RootNode;
        innerCounter.Value = "v2";
        scheduler.FlushFrame();
        Assert.Equal(1, dynamicBuildCount);
        Assert.Equal(firstBannerNode, probes[0].RootNode);
        Assert.Equal("DynamicBanner:v2", arena.GetText(firstBannerNode));

        // Mutate tracked signals driving nested if + foreach inside Ui.Dynamic:
        // dynamic subtree rebuilds in place while outer <input> NodeId, text, and keyboard focus stay 100% intact!
        showBanner.Value = false;
        tags.Value = UpdatedDynamicTags;
        scheduler.FlushFrame();

        Assert.Equal(2, dynamicBuildCount);
        Assert.True(probes[0].Unmounted);
        Assert.True(probes[0].Disposed);
        Assert.False(arena.IsAlive(firstBannerNode));
        Assert.Equal(3, innerCounter.SubscriberCount); // 3 new tags, 0 leaked from old banner/tags!
        Assert.Equal(
            ["OuterInput", "BeforeDynamic", "Tag-C", "Tag-D", "Tag-E", "AfterDynamic"],
            CollectChildNames(arena, page.RootNode));

        // Verify outer <input> was never remounted, kept its draft text, and preserved focus + :focus-visible!
        Assert.Equal(outerInputNode, inputRef.Current);
        Assert.Equal(outerInputNode, CollectChildren(arena, page.RootNode)[0]);
        Assert.True(arena.IsAlive(outerInputNode));
        Assert.Equal("draft-in-progress", arena.GetText(outerInputNode));
        Assert.Equal("draft-in-progress", draftText.Value);
        Assert.Equal(outerInputNode, focus.FocusedNode);
        Assert.Equal(FocusOrigin.Keyboard, focus.LastFocusOrigin);
        Assert.True((arena.GetState(outerInputNode) & ElementStateFlags.Focus) != 0);
        Assert.True((arena.GetState(outerInputNode) & ElementStateFlags.FocusVisible) != 0);

        // Re-enable banner and clear tags -> banner mounts right between BeforeDynamic and AfterDynamic!
        showBanner.Value = true;
        tags.Value = [];
        scheduler.FlushFrame();

        Assert.Equal(3, dynamicBuildCount);
        Assert.Equal(2, probes.Count);
        Assert.Equal(1, innerCounter.SubscriberCount);
        Assert.Equal(
            ["OuterInput", "BeforeDynamic", "DynamicBanner", "AfterDynamic"],
            CollectChildNames(arena, page.RootNode));
        Assert.Equal(outerInputNode, focus.FocusedNode);

        page.Unmount(arena);
        page.Dispose();
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, draftText.SubscriberCount);
        Assert.Equal(0, showBanner.SubscriberCount);
        Assert.Equal(0, tags.SubscriberCount);
        Assert.Equal(0, innerCounter.SubscriberCount);
    }

    [Fact]
    public void UiDynamic_UnmountAndClearOnNullOrEmpty_LeavesZeroNodesAndZeroSubscriptions()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var host = arena.CreateNode(ElementTag.Root, "Host");

        var mode = new Signal<int>(0, scheduler);
        var showBuilderProbe = new Signal<bool>(true, scheduler);
        var innerSignal = new Signal<string>("live", scheduler);
        LifecycleProbeComponent? probeA = null;
        LifecycleProbeComponent? probeB = null;

        var comp = Ui.CreateComponent(() =>
            Ui.Div("dynamic-clear-shell", [
                Ui.Text("Header").DebugName("Header"),
                Ui.Dynamic(() => mode.Value switch
                {
                    0 => Ui.Component(() => new LifecycleProbeComponent("LiveNode", innerSignal))
                        .Ref(p => probeA = p),
                    1 => Ui.Empty,
                    _ => null
                }),
                Ui.Dynamic(b =>
                {
                    if (showBuilderProbe.Value)
                    {
                        b.Component(() => new LifecycleProbeComponent("BuilderNode", innerSignal))
                         .Ref(p => probeB = p);
                    }
                }),
                Ui.Text("Footer").DebugName("Footer")
            ]));

        using (scheduler.EnterScope())
        {
            comp.Mount(arena, host);
        }

        Assert.NotNull(probeA);
        Assert.NotNull(probeB);
        Assert.Equal(2, innerSignal.SubscriberCount);
        Assert.Equal(["Header", "LiveNode", "BuilderNode", "Footer"], CollectChildNames(arena, comp.RootNode));

        var probeANode = probeA!.RootNode;
        var probeBNode = probeB!.RootNode;

        // Returning Ui.Empty from Func<UiNode?> and adding zero nodes in builder clear both dynamic regions!
        mode.Value = 1;
        showBuilderProbe.Value = false;
        scheduler.FlushFrame();

        Assert.True(probeA.Unmounted);
        Assert.True(probeA.Disposed);
        Assert.True(probeB.Unmounted);
        Assert.True(probeB.Disposed);
        Assert.False(arena.IsAlive(probeANode));
        Assert.False(arena.IsAlive(probeBNode));
        Assert.Equal(0, innerSignal.SubscriberCount);
        Assert.Equal(["Header", "Footer"], CollectChildNames(arena, comp.RootNode));

        // Returning null from Func<UiNode?> stays cleanly empty.
        mode.Value = 2;
        scheduler.FlushFrame();
        Assert.Equal(0, innerSignal.SubscriberCount);
        Assert.Equal(["Header", "Footer"], CollectChildNames(arena, comp.RootNode));

        // Remounting into the first dynamic slot while the second remains empty preserves exact sibling order!
        mode.Value = 0;
        scheduler.FlushFrame();
        Assert.Equal(1, innerSignal.SubscriberCount);
        Assert.Equal(["Header", "LiveNode", "Footer"], CollectChildNames(arena, comp.RootNode));

        // Full component unmount must leave only Host (ActiveCount == 1) and zero subscribers/effects!
        comp.Unmount(arena);
        comp.Dispose();
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, mode.SubscriberCount);
        Assert.Equal(0, showBuilderProbe.SubscriberCount);
        Assert.Equal(0, innerSignal.SubscriberCount);
    }

    private sealed class SlottedBoxComponent : DeclarativeComponent
    {
        protected override UiNode Render() =>
            Ui.Div("slotted-box", [
                Ui.Slot("header"),
                Ui.Slot()
            ]).DebugName("SlottedBox");
    }

    private sealed class LifecycleProbeComponent(string name, Signal<string> externalSignal) : DeclarativeComponent
    {
        public bool Unmounted { get; private set; }
        public bool Disposed { get; private set; }

        protected override UiNode Render() =>
            Ui.Text(() => $"{name}:{externalSignal.Value}").DebugName(name);

        protected override void OnUnmounting()
        {
            Unmounted = true;
            base.OnUnmounting();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Disposed = true;
            }
            base.Dispose(disposing);
        }
    }
}

using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.HotReload;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class HotReloadRemountTests
{
    private sealed class StatefulTestComponent(
        ReactiveScheduler scheduler,
        Signal<string> externalLabel,
        string versionTag,
        bool throwInBuild = false) : WowComponent, IHotReloadState
    {
        public Signal<int> Counter { get; } = new(0, scheduler);
        public List<string> LifecycleLog { get; } = new();
        public NodeId TextNode { get; private set; } = NodeId.None;

        public void CaptureHotReloadState(HotReloadStateBag state)
        {
            state.Set("counter", Counter.Peek());
        }

        public void RestoreHotReloadState(HotReloadStateBag state)
        {
            if (state.TryGet<int>("counter", out var saved))
            {
                Counter.Value = saved;
            }
        }

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            if (throwInBuild)
            {
                throw new InvalidOperationException("Simulated build error during Hot Reload.");
            }

            var container = ctx.CreateElement(ElementTag.Div, $"Container-{versionTag}");
            var text = ctx.CreateText(container, "", $"Text-{versionTag}");
            TextNode = text;

            var arena = ctx.Arena;
            disposables.Add(new ReactiveEffect(() =>
            {
                arena.SetText(text, $"{versionTag}:{Counter.Value}:{externalLabel.Value}");
            }, scheduler));

            return container;
        }

        protected override void OnMounted() => LifecycleLog.Add("mounted");

        protected override void OnUnmounting() => LifecycleLog.Add("unmounting");
    }

    private sealed class SimpleBoxComponent(string debugName) : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
            => ctx.CreateElement(ElementTag.Div, debugName);
    }

    [Fact]
    public void HotReloadSession_ClearCacheAndUpdateApplication_RemountsPreservingStateThemeAndZeroLeaks()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var session = new HotReloadSession();
        var externalLabel = new Signal<string>("init", scheduler);
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var darkTheme = ThemeEngine.Resolve(new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Dark],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
        });

        var version = "v1";
        var themeApplyCount = 0;
        var wakeCount = 0;
        using var handle = session.Mount(new HotReloadMountOptions<StatefulTestComponent>
        {
            Key = "Main",
            Arena = arena,
            ParentNode = root,
            Scheduler = scheduler,
            Factory = () => new StatefulTestComponent(scheduler, externalLabel, version),
            WakeUiLoop = () => Interlocked.Increment(ref wakeCount),
            ConfigureAndApplyTheme = (comp, a, cache) =>
            {
                themeApplyCount++;
                a.GetVisualStyle(comp.RootNode).BackgroundRgba = darkTheme.Alias.ColorBgContainer.Packed;
                _ = cache;
            }
        });

        var initialComponent = handle.Component;
        var initialRoot = initialComponent.RootNode;
        var initialCache = handle.StyleCache;
        var expectedNodeCount = arena.ActiveCount;

        Assert.Equal(["mounted"], initialComponent.LifecycleLog);
        Assert.Equal(1, externalLabel.SubscriberCount);

        // Mutate state before reload
        initialComponent.Counter.Value = 7;
        externalLabel.Value = "live";
        scheduler.FlushFrame();
        Assert.Equal("v1:7:live", arena.GetText(initialComponent.TextNode));

        // Simulate .NET Hot Reload arriving from a separate runtime thread while staying on scheduler's owner thread
        version = "v2";
        var bgThread = new Thread(() =>
        {
            session.NotifyClearCache([typeof(StatefulTestComponent)]);
            session.NotifyUpdateApplication([typeof(StatefulTestComponent)]);
        });
        bgThread.Start();
        bgThread.Join();

        // Before UI thread FlushFrame, old tree is still mounted, wake signal was posted
        Assert.Same(initialComponent, handle.Component);
        Assert.Equal(1, handle.CacheInvalidationCount);
        Assert.Equal(1, Volatile.Read(ref wakeCount));

        // Flush on UI frame tick executes the remount on scheduler's owning thread
        scheduler.FlushFrame();

        Assert.NotSame(initialComponent, handle.Component);
        Assert.Equal(["mounted", "unmounting"], initialComponent.LifecycleLog);
        Assert.Equal(["mounted"], handle.Component.LifecycleLog);
        Assert.False(arena.IsAlive(initialRoot));
        Assert.True(arena.IsAlive(handle.Component.RootNode));
        Assert.NotSame(initialCache, handle.StyleCache);
        Assert.Equal(1, handle.ReloadGeneration);
        Assert.Equal(2, themeApplyCount);

        // State and theme preserved immediately on initial build of v2
        Assert.Equal(7, handle.Component.Counter.Peek());
        Assert.Equal("v2:7:live", arena.GetText(handle.Component.TextNode));
        Assert.Equal(darkTheme.Alias.ColorBgContainer.Packed, arena.GetVisualStyle(handle.Component.RootNode).BackgroundRgba);

        // Zero leaked NodeArena slots and zero leaked ReactiveEffect subscriptions
        Assert.Equal(expectedNodeCount, arena.ActiveCount);
        Assert.Equal(1, externalLabel.SubscriberCount);
    }

    [Fact]
    public void HotReloadSession_MultipleSiblingMounts_PreserveExactSiblingOrderAcrossRemount()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var session = new HotReloadSession();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var firstGen = 1;
        var middleGen = 1;
        var lastGen = 1;

        using var first = session.Mount(new HotReloadMountOptions<SimpleBoxComponent>
        {
            Key = "First",
            Arena = arena,
            ParentNode = root,
            Scheduler = scheduler,
            Factory = () => new SimpleBoxComponent($"First-{firstGen++}")
        });
        using var middle = session.Mount(new HotReloadMountOptions<SimpleBoxComponent>
        {
            Key = "Middle",
            Arena = arena,
            ParentNode = root,
            Scheduler = scheduler,
            Factory = () => new SimpleBoxComponent($"Middle-{middleGen++}")
        });
        using var last = session.Mount(new HotReloadMountOptions<SimpleBoxComponent>
        {
            Key = "Last",
            Arena = arena,
            ParentNode = root,
            Scheduler = scheduler,
            Factory = () => new SimpleBoxComponent($"Last-{lastGen++}")
        });

        // Remount only the middle sibling
        var midResult = middle.RemountNow();
        Assert.True(midResult.Succeeded);
        Assert.Equal(["First-1", "Middle-2", "Last-1"], CollectChildNames(arena, root));

        // Remount all three in one broadcast
        session.NotifyUpdateApplication(null);
        scheduler.FlushFrame();
        Assert.Equal(["First-2", "Middle-3", "Last-2"], CollectChildNames(arena, root));
        Assert.Equal(3, arena.GetTopology(root).ChildCount);
    }

    [Fact]
    public void HotReloadSession_CoalescesRapidNotificationsIntoSingleRemountPerFrame()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var session = new HotReloadSession();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var created = 0;

        using var handle = session.Mount(new HotReloadMountOptions<SimpleBoxComponent>
        {
            Key = "Coalesce",
            Arena = arena,
            ParentNode = root,
            Scheduler = scheduler,
            Factory = () => new SimpleBoxComponent($"Gen-{++created}")
        });

        Assert.Equal(1, created);

        for (var i = 0; i < 5; i++)
        {
            session.NotifyUpdateApplication([typeof(SimpleBoxComponent)]);
        }

        scheduler.FlushFrame();

        Assert.Equal(2, created);
        Assert.Equal(1, handle.ReloadGeneration);
        Assert.Equal(5, session.TotalUpdateCount);
    }

    [Fact]
    public void HotReloadSession_BuildException_KeepsPreviousSubtreeAliveAndRecoversOnNextSave()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var session = new HotReloadSession();
        var externalLabel = new Signal<string>("ok", scheduler);
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var shouldThrow = false;
        var version = "v1";
        Exception? capturedError = null;

        using var handle = session.Mount(new HotReloadMountOptions<StatefulTestComponent>
        {
            Key = "FaultSafe",
            Arena = arena,
            ParentNode = root,
            Scheduler = scheduler,
            Factory = () => new StatefulTestComponent(scheduler, externalLabel, version, throwInBuild: shouldThrow),
            OnError = ex => capturedError = ex
        });

        handle.Component.Counter.Value = 42;
        scheduler.FlushFrame();
        var stableComponent = handle.Component;
        var stableRoot = stableComponent.RootNode;
        var activeBeforeError = arena.ActiveCount;

        // Faulty edit throws in Build
        shouldThrow = true;
        version = "v2-broken";
        var failed = handle.RemountNow();

        Assert.False(failed.Succeeded);
        Assert.NotNull(capturedError);
        Assert.Equal(0, handle.ReloadGeneration);
        Assert.Same(stableComponent, handle.Component);
        Assert.True(arena.IsAlive(stableRoot));
        Assert.Equal(activeBeforeError, arena.ActiveCount);
        Assert.Equal("v1:42:ok", arena.GetText(stableComponent.TextNode));

        // Next save fixes the bug and recovers with preserved state
        shouldThrow = false;
        version = "v3-fixed";
        var recovered = handle.RemountNow();

        Assert.True(recovered.Succeeded);
        Assert.Equal(1, handle.ReloadGeneration);
        Assert.NotSame(stableComponent, handle.Component);
        Assert.False(arena.IsAlive(stableRoot));
        Assert.Equal("v3-fixed:42:ok", arena.GetText(handle.Component.TextNode));
    }

    [Fact]
    public void HotReloadSession_CompiledShowcaseApp_PreservesStateAndZeroLeaksAcross20Remounts()
    {
        var arena = new NodeArena();
        var scheduler = ReactiveScheduler.Current;
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var session = new HotReloadSession();

        var configProvider = new ConfigProvider(new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#722ED1") }
        });

        var root = arena.CreateNode(ElementTag.Root, "Root");
        using var handle = session.Mount(new HotReloadMountOptions<ShowcaseApp>
        {
            Key = "Showcase",
            Arena = arena,
            ParentNode = root,
            Scheduler = scheduler,
            Factory = static () => new ShowcaseApp(),
            CaptureState = static (app, bag) =>
            {
                bag.Set("Clicks", app.ClickCount.Peek());
                bag.Set("Inspector", app.IsInspectorOn.Peek());
            },
            RestoreState = static (app, bag) =>
            {
                if (bag.TryGet<int>("Clicks", out var clicks)) app.ClickCount.Value = clicks;
                if (bag.TryGet<bool>("Inspector", out var inspector)) app.IsInspectorOn.Value = inspector;
            },
            ConfigureAndApplyTheme = (app, a, cache) => app.ApplyTheme(a, configProvider.Theme.Value, cache)
        });

        handle.Component.HandleIncrement();
        handle.Component.HandleIncrement();
        handle.Component.HandleIncrement();
        handle.Component.HandleIncrement();
        handle.Component.IsInspectorOn.Value = true;

        pipeline.TickFrame(root, 960, 540);
        var baselineActiveNodes = arena.ActiveCount;

        for (var i = 0; i < 20; i++)
        {
            var previousApp = handle.Component;
            session.NotifyClearCache([typeof(ShowcaseApp)]);
            session.NotifyUpdateApplication([typeof(ShowcaseApp)]);
            var metrics = pipeline.TickFrame(root, 960, 540);
            Assert.True(metrics.DrawCommands > 0);
            Assert.NotSame(previousApp, handle.Component);
            Assert.Equal(0, previousApp.ClickCount.SubscriberCount);
            Assert.Equal(0, previousApp.IsInspectorOn.SubscriberCount);
            Assert.Equal(0, previousApp.LiveThemeText.SubscriberCount);
            Assert.Equal(0, previousApp.TelemetryLine.SubscriberCount);
        }

        Assert.Equal(20, handle.ReloadGeneration);
        Assert.Equal(4, handle.Component.ClickCount.Peek());
        Assert.True(handle.Component.IsInspectorOn.Peek());
        Assert.Equal(baselineActiveNodes, arena.ActiveCount);
        Assert.Equal(1, handle.Component.ClickCount.SubscriberCount);
        Assert.Equal(1, handle.Component.IsInspectorOn.SubscriberCount);
        Assert.Equal(1, handle.Component.LiveThemeText.SubscriberCount);
        Assert.Equal(1, handle.Component.TelemetryLine.SubscriberCount);
        Assert.Equal(ColorRgba.FromHex("#000000").Packed, arena.GetVisualStyle(handle.Component.RootNode).BackgroundRgba);
    }

    [Fact]
    public void HotReloadSession_CompiledShowcaseApp_NonCurrentScheduler_MountsAndRemountsCleanly()
    {
        var arena = new NodeArena();
        var dedicatedScheduler = new ReactiveScheduler();
        Assert.NotSame(ReactiveScheduler.Current, dedicatedScheduler);

        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, dedicatedScheduler, layout, backend);
        var session = new HotReloadSession();

        ConfigProvider configProvider;
        using (dedicatedScheduler.EnterScope())
        {
            configProvider = new ConfigProvider(new ThemeConfig
            {
                Algorithms = [ThemeAlgorithm.Dark],
                Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
            });
        }

        var root = arena.CreateNode(ElementTag.Root, "Root");
        using var handle = session.Mount(new HotReloadMountOptions<ShowcaseApp>
        {
            Key = "DedicatedSchedulerShowcase",
            Arena = arena,
            ParentNode = root,
            Scheduler = dedicatedScheduler,
            Factory = static () => new ShowcaseApp(),
            CaptureState = static (app, bag) => bag.Set("Clicks", app.ClickCount.Peek()),
            RestoreState = static (app, bag) => { if (bag.TryGet<int>("Clicks", out var c)) app.ClickCount.Value = c; },
            ConfigureAndApplyTheme = (app, a, cache) => app.ApplyTheme(a, configProvider.Theme.Value, cache)
        });

        // Verify compiled ShowcaseApp bound its 4 ReactiveEffects to dedicatedScheduler (not ReactiveScheduler.Current)
        Assert.Equal(4, dedicatedScheduler.ActiveEffectsCount);

        handle.Component.HandleIncrement();
        handle.Component.HandleIncrement();
        var frame1 = pipeline.TickFrame(root, 960, 540);
        Assert.False(frame1.Skipped);
        var initialActiveNodes = arena.ActiveCount;

        // Remount from background thread and flush on dedicatedScheduler's owner thread
        var bg = new Thread(() =>
        {
            session.NotifyClearCache([typeof(ShowcaseApp)]);
            session.NotifyUpdateApplication([typeof(ShowcaseApp)]);
        });
        bg.Start();
        bg.Join();

        var frame2 = pipeline.TickFrame(root, 960, 540);
        Assert.False(frame2.Skipped);
        Assert.Equal(1, handle.ReloadGeneration);
        Assert.Equal(2, handle.Component.ClickCount.Peek());
        Assert.Equal(4, dedicatedScheduler.ActiveEffectsCount);
        Assert.Equal(initialActiveNodes, arena.ActiveCount);
    }

    [Fact]
    public void WowComponent_Unmount_InvokesOnUnmountingDisposesEffectsAndDestroysSubtree()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var external = new Signal<string>("hello", scheduler);
        var root = arena.CreateNode(ElementTag.Root, "Root");

        using var comp = new StatefulTestComponent(scheduler, external, "life");
        var mountedRoot = comp.Mount(arena, root);

        Assert.True(arena.IsAlive(mountedRoot));
        Assert.Equal(["mounted"], comp.LifecycleLog);
        Assert.Equal(1, external.SubscriberCount);

        comp.Unmount(arena);

        Assert.Equal(["mounted", "unmounting"], comp.LifecycleLog);
        Assert.Equal(NodeId.None, comp.RootNode);
        Assert.False(arena.IsAlive(mountedRoot));
        Assert.Equal(0, external.SubscriberCount);
        Assert.Equal(1, arena.ActiveCount); // only Root remains
    }

    [Fact]
    public void NodeArena_InsertBefore_HandlesHeadMiddleTailAndInvalidReference()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var b = arena.CreateNode(ElementTag.Div, "B");
        var d = arena.CreateNode(ElementTag.Div, "D");
        arena.AppendChild(root, b);
        arena.InsertBefore(root, d, NodeId.None); // tail

        var a = arena.CreateNode(ElementTag.Div, "A");
        arena.InsertBefore(root, a, b); // head

        var c = arena.CreateNode(ElementTag.Div, "C");
        arena.InsertBefore(root, c, d); // middle

        Assert.Equal(["A", "B", "C", "D"], CollectChildNames(arena, root));
        Assert.Equal(4, arena.GetTopology(root).ChildCount);
        Assert.Equal(a, arena.GetTopology(root).FirstChild);
        Assert.Equal(d, arena.GetTopology(root).LastChild);
        Assert.Equal(c, arena.GetTopology(d).PrevSibling);

        var unrelatedParent = arena.CreateNode(ElementTag.Div, "Other");
        var outsider = arena.CreateNode(ElementTag.Div, "Outsider");
        arena.AppendChild(unrelatedParent, outsider);
        var extra = arena.CreateNode(ElementTag.Div, "Extra");
        Assert.Throws<InvalidOperationException>(() => arena.InsertBefore(root, extra, outsider));
    }

    [Fact]
    public void HotReloadStateBag_StoresTypedEntriesSafelyWithoutReflection()
    {
        var bag = new HotReloadStateBag();
        bag.Set("count", 15);
        bag.Set("label", "Dark");

        Assert.Equal(2, bag.Count);
        Assert.True(bag.TryGet<int>("count", out var count));
        Assert.Equal(15, count);
        Assert.False(bag.TryGet<string>("count", out _));
        Assert.Equal("fallback", bag.GetOrDefault("missing", "fallback"));
        Assert.True(bag.Remove("label"));
        Assert.Equal(1, bag.Count);

        bag.Clear();
        Assert.Equal(0, bag.Count);
    }

    [Fact]
    public void HotReloadFeature_MatchesBuildConfiguration()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        using var handle = HotReloadHost.Mount(new HotReloadMountOptions<SimpleBoxComponent>
        {
            Key = "FeatureCheck",
            Arena = arena,
            ParentNode = root,
            Scheduler = scheduler,
            Factory = static () => new SimpleBoxComponent("Box")
        });

#if DEBUG
        Assert.True(HotReloadFeature.IsSupported);
        Assert.True(handle.IsHotReloadActive);

        var beforeUpdates = HotReloadSession.Default.TotalUpdateCount;
        WowUiHotReloadHandler.ClearCache([typeof(SimpleBoxComponent)]);
        WowUiHotReloadHandler.UpdateApplication([typeof(SimpleBoxComponent)]);
        Assert.Equal(beforeUpdates + 1, HotReloadSession.Default.TotalUpdateCount);
        scheduler.FlushFrame();
        Assert.Equal(1, handle.ReloadGeneration);
#else
        Assert.False(HotReloadFeature.IsSupported);
        Assert.False(handle.IsHotReloadActive);
#endif
    }

    private static List<string> CollectChildNames(NodeArena arena, NodeId parent)
    {
        var names = new List<string>();
        var child = arena.GetTopology(parent).FirstChild;
        while (!child.IsNone)
        {
            names.Add(arena.GetDebugName(child) ?? string.Empty);
            child = arena.GetTopology(child).NextSibling;
        }
        return names;
    }
}

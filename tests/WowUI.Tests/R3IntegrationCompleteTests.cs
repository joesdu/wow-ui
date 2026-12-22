using Microsoft.Extensions.DependencyInjection;
using R3;
using WowUI.ArcDesign;
using WowUI.Browser;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.Demo.R3Arc;
using WowUI.Demo.R3Arc.Services;
using WowUI.Demo.R3Arc.ViewModels;
using WowUI.Desktop;
using WowUI.Mobile;
using WowUI.Reactive;
using WowUI.Reactive.R3;
using Xunit;
using DisposableBag = WowUI.Core.DisposableBag;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive deterministic verification suite for the upgraded <c>WowUI.Reactive.R3</c> architecture:
/// <c>UseR3()</c> across Desktop / Mobile / Browser hosts, per-window multi-window isolation, idle sleep,
/// bidirectional <c>Signal &lt;-&gt; Observable</c> and <c>ReactiveProperty</c> two-way sync, <c>ObserveOnFrame</c>,
/// <see cref="R3StreamState{T}"/>, <see cref="WowR3AsyncCommand"/>, <see cref="WowComponent"/> lifecycle helpers,
/// compiler <c>@using R3;</c> <c>DisposableBag</c> disambiguation, and the <c>WowUI.Demo.R3Arc</c> ArcDesign sample.
/// </summary>
public sealed class R3IntegrationCompleteTests
{
    private static Exception? RunOnBackgroundThread(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { captured = ex; }
        })
        { IsBackground = true };
        thread.Start();
        thread.Join();
        return captured;
    }

    [Fact]
    public void UseR3_DesktopHeadless_DrivesFrameProviderAutomatically_AndIdlesWhenWorkCompletes()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 640;
        builder.Window.Height = 400;
        builder.UseR3();

        using var app = builder.Build();
        using var session = app.CreateSession();

        var frameProvider = app.Services.GetRequiredService<WowUiR3FrameProvider>();
        var baseFrameProvider = app.Services.GetRequiredService<FrameProvider>();
        Assert.Same(frameProvider, baseFrameProvider);
        Assert.Same(frameProvider, R3Ambient.TryGetFrameProvider(session.Arena));
        Assert.Same(frameProvider, R3Ambient.TryGetFrameProvider(session.Scheduler));

        // Initial render clears startup dirty flags; with zero R3 work items, pipeline goes idle.
        _ = session.RenderFrame(16.0);
        Assert.False(session.Context.HasActiveFrameDrivers);
        Assert.False(session.Pipeline.NeedsFrame(session.Context.Root, 640f, 400f, 1f));

        var bag = new DisposableBag();
        using var input = new Subject<string>();
        var debounced = input.DebounceFrame(3, frameProvider).ToSignal("init", ref bag, session.Scheduler);
        var delayed = input.DelayFrame(2, frameProvider).ToSignal("init", ref bag, session.Scheduler);
        var chunks = new List<string[]>();
        input.ChunkFrame(2, frameProvider).SubscribeWith(c => chunks.Add(c), ref bag, session.Scheduler);

        // Lazy operators stay idle until the first emission arrives; firing input immediately wakes the host loop.
        input.OnNext("a");
        Assert.True(frameProvider.HasActiveWorkItems);
        Assert.True(session.Context.HasActiveFrameDrivers);
        Assert.True(session.Pipeline.NeedsFrame(session.Context.Root, 640f, 400f, 1f));

        _ = session.RenderFrame(16.0);
        Assert.Equal("init", debounced.Value);
        Assert.Equal("init", delayed.Value);

        input.OnNext("b");
        _ = session.RenderFrame(16.0);
        Assert.Equal("a", delayed.Value); // DelayFrame(2) delivered on 2nd frame with zero lag
        Assert.Single(chunks);
        Assert.Equal(["a", "b"], chunks[0]);

        _ = session.RenderFrame(16.0);
        Assert.Equal("b", delayed.Value);
        Assert.Equal("init", debounced.Value); // Quiet window reset on "b", needs 2 more frames

        _ = session.RenderFrame(16.0);
        _ = session.RenderFrame(16.0);
        Assert.Equal("b", debounced.Value);
        Assert.Equal(16.0, frameProvider.LastDeltaMs);

        // Disposing subscriptions allows R3 to remove work items on the next tick and return window to 0% idle.
        bag.Dispose();
        _ = session.RenderFrame(16.0);
        Assert.Equal(0, frameProvider.ActiveWorkItemCount);
        Assert.False(session.Context.HasActiveFrameDrivers);
        Assert.False(session.Pipeline.NeedsFrame(session.Context.Root, 640f, 400f, 1f));
    }

    [Fact]
    public void UseR3_DesktopMultiWindow_IsolatesPrimaryAndSecondaryFrameProviders()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.UseR3();

        using var app = builder.Build();
        using var primary = app.CreateSession();
        using var secondary = app.Windows.OpenWindow(options: new WowUIWindowOpenOptions { Headless = true, Title = "Secondary" });

        var primaryProvider = R3Ambient.TryGetFrameProvider(primary.Arena);
        var secondaryProvider = R3Ambient.TryGetFrameProvider(secondary.Arena);

        Assert.NotNull(primaryProvider);
        Assert.NotNull(secondaryProvider);
        Assert.NotSame(primaryProvider, secondaryProvider);
        Assert.Same(primary.Scheduler, primaryProvider!.Scheduler);
        Assert.Same(secondary.Scheduler, secondaryProvider!.Scheduler);

        var primaryStart = primaryProvider.GetFrameCount();
        var secondaryStart = secondaryProvider.GetFrameCount();

        _ = primary.RenderFrame(16.0);
        Assert.Equal(primaryStart + 1, primaryProvider.GetFrameCount());
        Assert.Equal(secondaryStart, secondaryProvider.GetFrameCount());

        _ = secondary.RenderFrame(16.0);
        Assert.Equal(primaryStart + 1, primaryProvider.GetFrameCount());
        Assert.Equal(secondaryStart + 1, secondaryProvider.GetFrameCount());
    }

    [Fact]
    public void UseR3_MobileAndBrowserHosts_DriveFrameProviderDeterministically()
    {
        // Mobile host
        var mobBuilder = WowUIMobileApplication.CreateBuilder();
        mobBuilder.UseR3();
        using var mobApp = mobBuilder.Build();
        using var mobSession = mobApp.CreateSession();

        var mobProvider = R3Ambient.TryGetFrameProvider(mobSession.Arena);
        Assert.NotNull(mobProvider);
        var mobBag = new DisposableBag();
        var mobTicks = mobProvider!.IntervalFrame(2).Scan(0, static (n, _) => n + 1).ToSignal(0, ref mobBag, mobSession.Scheduler);
        Assert.True(mobSession.Context.HasActiveFrameDrivers);

        _ = mobSession.RenderFrame(forceRender: true, deltaMs: 16.0);
        _ = mobSession.RenderFrame(forceRender: true, deltaMs: 16.0);
        Assert.Equal(1, mobTicks.Value);
        mobBag.Dispose();
        _ = mobSession.RenderFrame(forceRender: true, deltaMs: 16.0);
        Assert.Equal(0, mobProvider.ActiveWorkItemCount);

        // Browser host
        var browserBuilder = WowUIBrowserApplication.CreateBuilder();
        browserBuilder.UseR3();
        using var browserApp = browserBuilder.Build();
        using var browserSession = browserApp.CreateSession();

        var browserProvider = R3Ambient.TryGetFrameProvider(browserSession.Arena);
        Assert.NotNull(browserProvider);
        var browserBag = new DisposableBag();
        var browserTicks = browserProvider!.IntervalFrame(2).Scan(0, static (n, _) => n + 1).ToSignal(0, ref browserBag, browserSession.Scheduler);
        Assert.True(browserSession.Context.HasActiveFrameDrivers);

        _ = browserSession.RenderFrame(deltaMs: 16.0, forceRender: true);
        _ = browserSession.RenderFrame(deltaMs: 16.0, forceRender: true);
        Assert.Equal(1, browserTicks.Value);
        browserBag.Dispose();
        _ = browserSession.RenderFrame(deltaMs: 16.0, forceRender: true);
        Assert.Equal(0, browserProvider.ActiveWorkItemCount);
    }

    [Fact]
    public void UseR3_BridgesUnhandledR3Exceptions_ToUiAsyncRuntime()
    {
        var captured = new List<Exception>();
        void Handler(Exception ex) => captured.Add(ex);
        UiAsyncRuntime.UnhandledException += Handler;
        try
        {
            var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
            builder.UseR3(o => o.BridgeUnhandledExceptions = true);

            using var app = builder.Build();
            using var session = app.CreateSession();
            using var subject = new Subject<int>();
            using var sub = subject.Subscribe(_ => { });

            subject.OnErrorResume(new InvalidOperationException("r3-unhandled-probe"));
            Assert.Contains(captured, static e => e.Message == "r3-unhandled-probe");
        }
        finally
        {
            UiAsyncRuntime.UnhandledException -= Handler;
        }
    }

    [Fact]
    public void SignalAndComputed_ToObservable_And_ToReadOnlyReactiveProperty_SyncAndDisposeCleanly()
    {
        var scheduler = new ReactiveScheduler();
        var count = new Signal<int>(5, scheduler);
        using var doubled = new Computed<int>(() => count.Value * 2, scheduler);

        var withInit = new List<int>();
        var withoutInit = new List<int>();
        var computedObserved = new List<int>();

        var sub1 = count.ToObservable(emitInitialValue: true).Subscribe(withInit.Add);
        var sub2 = count.ToObservable(emitInitialValue: false).Subscribe(withoutInit.Add);
        var sub3 = doubled.ToObservable(emitInitialValue: true).Subscribe(computedObserved.Add);

        Assert.Equal([5], withInit);
        Assert.Empty(withoutInit);
        Assert.Equal([10], computedObserved);

        var bag = new DisposableBag();
        var roProp = doubled.ToReadOnlyReactiveProperty(ref bag, scheduler);
        Assert.Equal(10, roProp.CurrentValue);

        count.Value = 8;
        scheduler.FlushFrame();

        Assert.Equal([5, 8], withInit);
        Assert.Equal([8], withoutInit);
        Assert.Equal([10, 16], computedObserved);
        Assert.Equal(16, roProp.CurrentValue);

        sub1.Dispose();
        sub2.Dispose();
        sub3.Dispose();
        bag.Dispose();

        Assert.Equal(0, count.SubscriberCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
    }

    [Fact]
    public void ReactiveProperty_ToTwoWaySignal_And_BindTwoWay_SyncBothDirections_WithoutEchoLoop_AcrossThreads()
    {
        var scheduler = new ReactiveScheduler();
        using var prop = new ReactiveProperty<int>(10);
        var propChanges = new List<int>();
        using var propWatcher = prop.Skip(1).Subscribe(propChanges.Add);

        var bag = new DisposableBag();
        var sig = prop.ToTwoWaySignal(ref bag, scheduler);
        Assert.Equal(10, sig.Value);

        // UI Signal -> R3 ReactiveProperty
        sig.Value = 25;
        scheduler.FlushFrame();
        Assert.Equal(25, prop.CurrentValue);
        Assert.Equal([25], propChanges);

        // Background thread R3 ReactiveProperty -> UI Signal (marshalled onto scheduler, zero echo back)
        var bgEx = RunOnBackgroundThread(() => prop.Value = 40);
        Assert.Null(bgEx);
        Assert.Equal(25, sig.Value); // Not mutated on background thread

        scheduler.FlushFrame();
        Assert.Equal(40, sig.Value);
        Assert.Equal([25, 40], propChanges); // No duplicate echo write!

        // Rapid concurrent background update sequence preserves latest without stale echo overwrite
        var bgEx2 = RunOnBackgroundThread(() =>
        {
            prop.Value = 41;
            prop.Value = 42;
        });
        Assert.Null(bgEx2);
        scheduler.FlushFrame();
        Assert.Equal(42, sig.Value);
        Assert.Equal(42, prop.CurrentValue);

        // Unmount / dispose leaves zero subscriptions and drops further writes
        bag.Dispose();
        prop.Value = 99;
        scheduler.FlushFrame();
        Assert.Equal(42, sig.Value);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
    }

    [Fact]
    public void ObserveOnFrame_MarshalsNextErrorResumeAndCompleted_IntoSchedulerScope_AndDropsAfterDispose()
    {
        var scheduler = new ReactiveScheduler();
        using var subject = new Subject<string>();

        var seenValues = new List<string>();
        var seenErrors = new List<string>();
        var completed = false;
        var allOnOwnerThread = true;
        var allInScope = true;

        var sub = subject
            .ObserveOnFrame(scheduler)
            .Subscribe(
                onNext: v =>
                {
                    if (Environment.CurrentManagedThreadId != scheduler.OwnerThreadId) allOnOwnerThread = false;
                    if (!ReferenceEquals(ReactiveScheduler.Current, scheduler)) allInScope = false;
                    seenValues.Add(v);
                },
                onErrorResume: ex =>
                {
                    if (Environment.CurrentManagedThreadId != scheduler.OwnerThreadId) allOnOwnerThread = false;
                    seenErrors.Add(ex.Message);
                },
                onCompleted: _ =>
                {
                    if (Environment.CurrentManagedThreadId != scheduler.OwnerThreadId) allOnOwnerThread = false;
                    completed = true;
                });

        var bgEx = RunOnBackgroundThread(() =>
        {
            subject.OnNext("bg-1");
            subject.OnErrorResume(new InvalidOperationException("recoverable-err"));
            subject.OnNext("bg-2");
            subject.OnCompleted();
        });
        Assert.Null(bgEx);
        Assert.Empty(seenValues);

        scheduler.FlushFrame();
        Assert.True(allOnOwnerThread);
        Assert.True(allInScope);
        Assert.Equal(["bg-1", "bg-2"], seenValues);
        Assert.Equal(["recoverable-err"], seenErrors);
        Assert.True(completed);
        sub.Dispose();

        // Stale queued notifications before dispose must be dropped cleanly
        using var subject2 = new Subject<int>();
        var staleCount = 0;
        var sub2 = subject2.ObserveOnFrame(scheduler).Subscribe(_ => staleCount++);
        subject2.OnNext(1);
        sub2.Dispose();
        scheduler.FlushFrame();
        Assert.Equal(0, staleCount);
    }

    [Fact]
    public void ToStreamState_TracksValueCountErrorRecoveryAndCompletion()
    {
        var scheduler = new ReactiveScheduler();
        using var subject = new Subject<string>();
        var bag = new DisposableBag();

        var state = subject.ToStreamState("initial", ref bag, scheduler);
        Assert.Equal("initial", state.Value.Value);
        Assert.False(state.HasValue.Value);
        Assert.Equal(0L, state.EmissionCount.Value);
        Assert.Null(state.LastError.Value);
        Assert.False(state.IsCompleted.Value);
        Assert.False(state.IsFaulted.Value);

        subject.OnNext("alpha");
        subject.OnErrorResume(new InvalidOperationException("transient"));
        subject.OnNext("beta");
        scheduler.FlushFrame();

        Assert.Equal("beta", state.Value.Value);
        Assert.True(state.HasValue.Value);
        Assert.Equal(2L, state.EmissionCount.Value);
        Assert.Equal("transient", state.LastError.Value?.Message);
        Assert.False(state.IsCompleted.Value);

        state.ClearError();
        Assert.Null(state.LastError.Value);

        subject.OnCompleted(Result.Failure(new InvalidOperationException("fatal")));
        scheduler.FlushFrame();

        Assert.True(state.IsCompleted.Value);
        Assert.True(state.IsFaulted.Value);
        Assert.Equal("fatal", state.LastError.Value?.Message);

        bag.Dispose();
    }

    [Fact]
    public void ReactiveCommand_And_WowR3AsyncCommand_SupportDropSwitchSequential_And_ArcButtonIntegration()
    {
        var scheduler = new ReactiveScheduler();
        var bag = new DisposableBag();
        var canRun = new Signal<bool>(false, scheduler);

        // 1. Signal -> R3 ReactiveCommand -> CanExecuteAsSignal
        var r3Cmd = canRun.ToReactiveCommand(ref bag, scheduler);
        var canExecSig = r3Cmd.CanExecuteAsSignal(ref bag, scheduler);
        Assert.False(r3Cmd.CanExecute());
        Assert.False(canExecSig.Value);

        var executedCount = 0;
        r3Cmd.Subscribe(_ => executedCount++).AddTo(ref bag);
        // Standard ICommand gating: CommandBinding / callers check CanExecute before Execute.
        if (((System.Windows.Input.ICommand)r3Cmd).CanExecute(null))
        {
            ((System.Windows.Input.ICommand)r3Cmd).Execute(null);
        }
        Assert.Equal(0, executedCount);

        canRun.Value = true;
        scheduler.FlushFrame();
        Assert.True(r3Cmd.CanExecute());
        Assert.True(canExecSig.Value);
        ((System.Windows.Input.ICommand)r3Cmd).Execute(null);
        Assert.Equal(1, executedCount);

        // 2. WowR3AsyncCommand Drop policy ignores overlapping triggers while running
        var dropGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var dropStarts = 0;
        using var dropCmd = new WowR3AsyncCommand(async ct =>
        {
            Interlocked.Increment(ref dropStarts);
            await dropGate.Task.WaitAsync(ct);
        }, canRun, AwaitOperation.Drop, scheduler);

        var canChangedCount = 0;
        dropCmd.CanExecuteChanged += (_, _) => canChangedCount++;

        Assert.True(dropCmd.Execute());
        scheduler.FlushFrame();
        Assert.True(dropCmd.IsRunning.Value);
        Assert.False(dropCmd.CanExecute());
        Assert.True(canChangedCount >= 1);

        // Second execute while running is dropped
        Assert.False(dropCmd.Execute());
        Assert.Equal(1, dropStarts);

        dropGate.SetResult();
        SpinWait.SpinUntil(() => { scheduler.FlushFrame(); return !dropCmd.IsRunning.Value; }, TimeSpan.FromSeconds(2));
        Assert.False(dropCmd.IsRunning.Value);
        Assert.Equal(1, dropCmd.ExecutionCount.Value);
        Assert.True(dropCmd.CanExecute());

        // 3. WowR3AsyncCommand Switch policy cancels previous in-flight run
        var gate1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runIndex = 0;
        using var switchCmd = new WowR3AsyncCommand(async ct =>
        {
            var idx = Interlocked.Increment(ref runIndex);
            var gate = idx == 1 ? gate1 : gate2;
            await gate.Task.WaitAsync(ct);
        }, canRun, AwaitOperation.Switch, scheduler);

        Assert.True(switchCmd.Execute());
        scheduler.FlushFrame();
        Assert.True(switchCmd.IsRunning.Value);

        Assert.True(switchCmd.Execute()); // Cancels run #1
        gate2.SetResult();
        SpinWait.SpinUntil(() => { scheduler.FlushFrame(); return switchCmd.ExecutionCount.Value == 1 && switchCmd.CanceledCount.Value == 1 && !switchCmd.IsRunning.Value; }, TimeSpan.FromSeconds(2));
        Assert.Equal(1, switchCmd.ExecutionCount.Value);
        Assert.Equal(1, switchCmd.CanceledCount.Value);

        // 4. Mount ArcButton bound to WowR3AsyncCommand ICommand
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        using var btn = new ArcButton { Text = "Deploy", Command = switchCmd };
        using (scheduler.EnterScope())
        {
            btn.Mount(arena, root);
        }
        canRun.Value = false;
        scheduler.FlushFrame();
        Assert.True((arena.GetState(btn.RootNode) & ElementStateFlags.Disabled) != 0);

        btn.Unmount(arena);
        bag.Dispose();
    }

    [Fact]
    public void WowComponent_AddDisposable_UseObservable_UseReactiveProperty_And_UseFrameProvider_UnmountZeroLeak()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var frameProvider = new WowUiR3FrameProvider(scheduler);
        using var ambientReg = R3Ambient.Register(arena, frameProvider);
        using var bus = new Subject<string>();
        using var rp = new ReactiveProperty<int>(7);

        using var comp = new ErgonomicR3Component(bus, rp);
        using (scheduler.EnterScope())
        {
            comp.Mount(arena, root);
        }

        Assert.True(frameProvider.HasActiveWorkItems);
        Assert.Equal("init|7|0", arena.GetText(comp.TextNode));

        bus.OnNext("hello");
        rp.Value = 42;
        frameProvider.AdvanceFrames(2);
        scheduler.FlushFrame();
        Assert.Equal("hello|42|1", arena.GetText(comp.TextNode));

        // Mutating component's two-way signal writes back to R3 ReactiveProperty
        comp.TwoWayNumber!.Value = 99;
        scheduler.FlushFrame();
        Assert.Equal(99, rp.CurrentValue);

        comp.Unmount(arena);
        frameProvider.AdvanceFrame();
        Assert.Equal(0, frameProvider.ActiveWorkItemCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(1, arena.ActiveCount);
    }

    [Fact]
    public void CompilerEmitter_QualifiesDisposableBag_AllowingUsingR3InWowUiTemplates()
    {
        const string source = """
            @namespace Demo.R3Check
            @using R3
            @using WowUI.Reactive.R3
            @param Observable<string>? Stream

            <template>
              <div class="box">
                <text>R3 Ready</text>
              </div>
            </template>
            """;

        var doc = WowUiParser.Parse("R3UsingSample.wowui", source);
        Assert.Empty(doc.Diagnostics);

        var code = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains("using R3;", code, StringComparison.Ordinal);
        Assert.Contains("ref global::WowUI.Core.DisposableBag disposables", code, StringComparison.Ordinal);
        Assert.DoesNotContain("ref DisposableBag ", code, StringComparison.Ordinal);
    }

    [Fact]
    public void DemoR3Arc_Workbench_MountsAllFourTabs_InteractsSwitchesThemes_AndUnmountsZeroLeak()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 1280;
        builder.Window.Height = 840;
        builder.UseR3();
        builder.UseArcDesign();
        builder.Services.AddSingleton<R3LabViewModel>();
        builder.Services.AddSingleton<CatalogSearchService>();

        using var app = builder.Build();
        using var session = app.CreateSession();

        var search = app.Services.GetRequiredService<CatalogSearchService>();
        search.SimulatedLatencyMs = 0;

        var workbench = ActivatorUtilities.CreateInstance<R3ArcWorkbench>(app.Services);
        workbench.DeployDelayMs = 0;

        var baselineNodes = session.Arena.ActiveCount;
        session.Mount(workbench, ownsComponent: false);

        // Tab 1: Live Telemetry ticks via UseR3() frame driver automatically
        for (var i = 0; i < 10; i++)
        {
            _ = session.RenderFrame(16.0);
        }
        Assert.True(workbench.TelemetrySampleCount >= 2);

        // Tab 2: Search & Switch via DebounceFrame + live latency slider
        workbench.SelectTab("search");
        workbench.SetSearchLatencyMs(240.0);
        Assert.Equal(240, search.SimulatedLatencyMs);
        workbench.SetSearchLatencyMs(0.0);
        Assert.Equal(0, search.SimulatedLatencyMs);
        workbench.SetSearchMode("debounce-frame");
        _ = session.RenderFrame(16.0);
        workbench.HandleSearchInput("Frame");
        for (var i = 0; i < 12; i++)
        {
            _ = session.RenderFrame(16.0);
        }
        Assert.True(search.CompletedRequests >= 1);

        // Tab 3: Two-Way ReactiveProperty + CombineLatest + all UI theme/accent/corner/runtime controls
        workbench.ShowRuntimeControls = true;
        workbench.SelectTab("form");
        workbench.SetProjectName("arc-r3-cluster");
        workbench.SetSeatCount(50.0);
        workbench.SetDeployDelayMs(600.0);
        Assert.Equal(600, workbench.DeployDelayMs);
        workbench.SetDeployDelayMs(0.0);
        workbench.SelectDark();
        workbench.SelectCompactDensity();
        workbench.SelectAccent(ArcAccentPreset.Coral);
        workbench.SelectCornerStyle(ArcCornerStyle.Square);
        _ = session.RenderFrame(16.0);
        Assert.Equal("arc-r3-cluster", workbench.ViewModel.ProjectName.CurrentValue);
        Assert.Equal(50, workbench.ViewModel.Pricing.CurrentValue.Seats);
        Assert.True(workbench.ViewModel.CanDeploy.CurrentValue);
        Assert.Equal(ArcAccentPreset.Coral, app.Services.GetRequiredService<ArcConfigProvider>().CurrentConfig.Accent);
        Assert.Equal(ArcCornerStyle.Square, app.Services.GetRequiredService<ArcConfigProvider>().CurrentConfig.CornerStyle);

        workbench.ResetThemeOptions();
        _ = session.RenderFrame(16.0);
        Assert.Equal(ArcAppearance.Light, app.Services.GetRequiredService<ArcConfigProvider>().CurrentConfig.Appearance);
        Assert.Equal(ArcAccentPreset.Blue, app.Services.GetRequiredService<ArcConfigProvider>().CurrentConfig.Accent);

        // Secondary isolated window component
        using (var secondary = app.Windows.OpenWindow(
            sp => ActivatorUtilities.CreateInstance<WowUI.Demo.R3Arc.Components.R3SecondaryWindowView>(sp),
            new WowUIWindowOpenOptions { Headless = true, Title = "R3 Secondary Test" }))
        {
            var secProvider = R3Ambient.TryGetFrameProvider(secondary.Arena);
            Assert.NotNull(secProvider);
            Assert.NotSame(workbench.FrameProvider, secProvider);
            for (var i = 0; i < 6; i++) _ = secondary.RenderFrame(16.0);
            Assert.True(secProvider!.GetFrameCount() >= 6);
        }

        // Tab 4: Dynamic Child Lifecycle & Zero-Leak Verification
        workbench.SelectTab("lifecycle");
        _ = session.RenderFrame(16.0);
        Assert.Equal(1, workbench.ActiveChildSubs);

        workbench.SendBusBroadcast();
        workbench.SendBusRecoverableError();
        _ = session.RenderFrame(16.0);

        workbench.SetChildMounted(false);
        workbench.SetStreamRunning(false);
        for (var i = 0; i < 3; i++)
        {
            _ = session.RenderFrame(16.0);
        }
        Assert.Equal(0, workbench.ActiveChildSubs);
        Assert.Equal(0, workbench.FrameProvider.ActiveWorkItemCount);
        Assert.False(session.Context.HasActiveFrameDrivers);

        workbench.Unmount(session.Arena);
        workbench.Dispose();
        workbench.FrameProvider.AdvanceFrame(16.0);

        Assert.Equal(0, session.Arena.ActiveCount - baselineNodes);
        Assert.Equal(0, workbench.FrameProvider.ActiveWorkItemCount);
    }

    private sealed class ErgonomicR3Component(Observable<string> bus, ReactiveProperty<int> number) : WowComponent
    {
        public NodeId TextNode { get; private set; } = NodeId.None;
        public Signal<int>? TwoWayNumber { get; private set; }

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var box = ctx.CreateElement(ElementTag.Div, "ErgonomicR3Box");
            TextNode = ctx.CreateText(box, "", "ErgonomicR3Text");

            var busSig = this.UseObservable(bus, "init");
            TwoWayNumber = this.UseTwoWayReactiveProperty(number);
            var ticks = this.UseObservable(
                this.UseFrameProvider().IntervalFrame(2).Scan(0, static (acc, _) => acc + 1),
                0);

            var arena = ctx.Arena;
            var textNode = TextNode;
            var numSig = TwoWayNumber;
            new ReactiveEffect(() => arena.SetText(textNode, $"{busSig.Value}|{numSig.Value}|{ticks.Value}")).AddTo(this);
            return box;
        }
    }
}

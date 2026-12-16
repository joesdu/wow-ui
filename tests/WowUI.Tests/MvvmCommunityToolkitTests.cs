extern alias WowUiCompiler;

using System.ComponentModel;
using System.Text;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using WowUI.AntDesign;
using WowUI.Compiler.Core;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.Mvvm;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

using ToolkitObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;
using ToolkitRelayCommand = CommunityToolkit.Mvvm.Input.RelayCommand;
using WowUiGeneratorSteps = WowUiCompiler::WowUI.Compiler.WowUiGeneratorSteps;
using WowUiSourceGenerator = WowUiCompiler::WowUI.Compiler.WowUiSourceGenerator;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive acceptance tests for M6-08 (D-06 Confirmed: direct <c>CommunityToolkit.Mvvm</c> compatibility):
/// zero-reflection <see cref="CompiledBinding.ToSignal"/>, multi-segment <see cref="CompiledBinding.BindPropertyPath"/>,
/// <see cref="IAsyncRelayCommand"/> <see cref="ElementStateFlags.Loading"/>/<see cref="ElementStateFlags.Disabled"/>/cancellation,
/// Roslyn-compiled <see cref="ToolkitProfileCard"/> end-to-end reactivity, and dual-generator incremental caching.
/// </summary>
public sealed partial class MvvmCommunityToolkitTests
{
    private static Exception? RunOnBackgroundThread(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        })
        {
            IsBackground = true
        };
        thread.Start();
        thread.Join();
        return captured;
    }

    private static void CompleteAndWaitForCommandNotification(
        IAsyncRelayCommand command,
        Task? executionTask,
        Action triggerCompletion)
    {
        using var idleEvent = new ManualResetEventSlim(false);
        void Handler(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(IAsyncRelayCommand.IsRunning) && !command.IsRunning)
            {
                idleEvent.Set();
            }
        }

        // Subscribing after CommandBinding / __InpcObserver guarantees FIFO notification order:
        // when idleEvent is signaled, all earlier listeners have already enqueued their PostToFrame actions.
        command.PropertyChanged += Handler;
        try
        {
            triggerCompletion();
            WaitIgnoringFaultOrCancel(executionTask);
            Assert.True(
                idleEvent.Wait(TimeSpan.FromSeconds(5)),
                "AsyncRelayCommand did not raise PropertyChanged(IsRunning) within 5s.");
        }
        finally
        {
            command.PropertyChanged -= Handler;
        }
    }

    private static void WaitIgnoringFaultOrCancel(Task? task)
    {
        if (task is null) return;
        try
        {
            Assert.True(task.Wait(TimeSpan.FromSeconds(5)), "Deterministic async command task did not settle within 5s.");
        }
        catch (AggregateException agg) when (agg.InnerExceptions.All(static ex => ex is OperationCanceledException or InvalidOperationException))
        {
            // Expected on deterministic cancellation or fault-injection paths.
        }
    }

    // =========================================================================
    // 1. [ObservableProperty] + [NotifyPropertyChangedFor] -> ToSignal & Computed
    // =========================================================================

    [Fact]
    public void ObservableProperty_FieldAndPartialStyles_ToSignalAndComputed_ReactAndMarshalCrossThreadWithZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        var disposables = new DisposableBag();

        var vm = new SampleToolkitCounterVm();
        var countSig = CompiledBinding.ToSignal(vm, nameof(vm.Count), static x => x.Count, ref disposables, scheduler);
        var labelSig = vm.ToSignal(nameof(vm.Summary), static x => x.Summary, ref disposables, scheduler);

        using var doubled = new Computed<int>(() => countSig.Value * 2, scheduler);
        var observedSummaries = new List<string>();
        using var effect = new ReactiveEffect(() => observedSummaries.Add($"{labelSig.Value} (2x={doubled.Value})"), scheduler);

        Assert.Equal(0, countSig.Value);
        Assert.Equal("Items: 0 [Init]", labelSig.Value);
        Assert.Equal(["Items: 0 [Init] (2x=0)"], observedSummaries);

        // Field-style [ObservableProperty] + [NotifyPropertyChangedFor(nameof(Summary))]
        vm.Count = 3;
        scheduler.FlushFrame();
        Assert.Equal(3, countSig.Value);
        Assert.Equal(6, doubled.Value);
        Assert.Equal("Items: 3 [Init]", labelSig.Value);
        Assert.Equal(["Items: 0 [Init] (2x=0)", "Items: 3 [Init] (2x=6)"], observedSummaries);

        // C# partial-property [ObservableProperty] + [NotifyPropertyChangedFor(nameof(Summary))]
        vm.Tag = "AOT";
        scheduler.FlushFrame();
        Assert.Equal("Items: 3 [AOT]", labelSig.Value);
        Assert.Equal(3, observedSummaries.Count);
        Assert.Equal("Items: 3 [AOT] (2x=6)", observedSummaries[^1]);

        // Cross-thread background mutation marshals cleanly via ReactiveScheduler.PostToFrame!
        var bgEx = RunOnBackgroundThread(() =>
        {
            vm.Count = 10;
            vm.Tag = "BG";
        });
        Assert.Null(bgEx);
        // Must NOT mutate UI-thread signals before FlushFrame
        Assert.Equal(3, countSig.Value);
        Assert.Equal("Items: 3 [AOT]", labelSig.Value);

        scheduler.FlushFrame();
        Assert.Equal(10, countSig.Value);
        Assert.Equal(20, doubled.Value);
        Assert.Equal("Items: 10 [BG]", labelSig.Value);
        Assert.Equal("Items: 10 [BG] (2x=20)", observedSummaries[^1]);

        // Queued mutation dropped when disposed before FlushFrame!
        vm.Count = 99;
        disposables.Dispose();
        scheduler.FlushFrame();
        Assert.Equal(10, countSig.Value);
        Assert.Equal(4, observedSummaries.Count);

        // Backward compatibility check for built-in WowUI.Mvvm.ObservableObject & WowUI.Mvvm.RelayCommand
        var legacyVm = new CounterViewModel();
        var legacyDisposables = new DisposableBag();
        var legacySummary = legacyVm.ToSignal(nameof(legacyVm.Summary), static x => x.Summary, ref legacyDisposables, scheduler);
        Assert.Equal("Count = 0", legacySummary.Value);
        legacyVm.IncrementCommand.Execute(null);
        scheduler.FlushFrame();
        Assert.Equal("Count = 1", legacySummary.Value);
        legacyDisposables.Dispose();
    }

    // =========================================================================
    // 2. Multi-segment BindPropertyPath & ToSignal (replacement, null, 0 leaks)
    // =========================================================================

    [Fact]
    public void BindPropertyPath_And_ToSignal_MultiSegment_HandlesIntermediateReplacementNullSafetyAndZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        var profile1 = new CountingProfileVm("Alice");
        var profile2 = new CountingProfileVm("Bob");
        var profile3 = new CountingProfileVm("Carol");
        var org1 = new CountingOrgVm("Acme", profile1);
        var org2 = new CountingOrgVm("Globex", profile2);
        var root = new CountingRootVm(org1, profile1);

        var applied2Seg = new List<string>();
        var binding2 = CompiledBinding.BindPropertyPath(
            root,
            nameof(root.Profile), static r => r.Profile,
            nameof(CountingProfileVm.DisplayName), static p => p.DisplayName,
            fallbackValue: "(none)",
            apply: v => applied2Seg.Add(v),
            scheduler: scheduler);

        var disposables = new DisposableBag();
        var sig3 = root.ToSignal(
            nameof(root.Org), static r => r.Org,
            nameof(CountingOrgVm.LeadProfile), static o => o.LeadProfile,
            nameof(CountingProfileVm.DisplayName), static p => p.DisplayName,
            fallbackValue: "(no-lead)",
            ref disposables,
            scheduler);

        // Both subscriptions attached accurately
        Assert.Equal(["Alice"], applied2Seg);
        Assert.Equal("Alice", sig3.Value);
        Assert.Equal(2, root.SubscriberCount);     // binding2 + sig3
        Assert.Equal(1, org1.SubscriberCount);     // sig3
        Assert.Equal(2, profile1.SubscriberCount); // binding2 + sig3

        // Leaf mutation triggers both observers via FlushFrame
        profile1.DisplayName = "Alice Cooper";
        scheduler.FlushFrame();
        Assert.Equal(["Alice", "Alice Cooper"], applied2Seg);
        Assert.Equal("Alice Cooper", sig3.Value);

        // Replace intermediate Profile on 2-segment path -> old profile1 IMMEDIATELY loses binding2 handler!
        root.Profile = profile2;
        Assert.Equal(1, profile1.SubscriberCount); // only sig3 (via org1) remains
        Assert.Equal(1, profile2.SubscriberCount); // binding2 attached to profile2
        scheduler.FlushFrame();
        Assert.Equal("Bob", applied2Seg[^1]);

        // Mutating old profile1 no longer triggers binding2 (only sig3 via org1!)
        var countBefore = applied2Seg.Count;
        profile1.DisplayName = "Alice Stale";
        scheduler.FlushFrame();
        Assert.Equal(countBefore, applied2Seg.Count);
        Assert.Equal("Alice Stale", sig3.Value);

        // Null safety on 2-segment path: setting root.Profile = null detaches profile2 and delivers fallback!
        root.Profile = null;
        Assert.Equal(0, profile2.SubscriberCount);
        scheduler.FlushFrame();
        Assert.Equal("(none)", applied2Seg[^1]);

        // Replace 3-segment top intermediate Org -> detaches org1 AND profile1, attaches org2 AND profile2!
        root.Org = org2;
        Assert.Equal(0, org1.SubscriberCount);
        Assert.Equal(0, profile1.SubscriberCount);
        Assert.Equal(1, org2.SubscriberCount);
        Assert.Equal(1, profile2.SubscriberCount);
        scheduler.FlushFrame();
        Assert.Equal("Bob", sig3.Value);

        // Null inner intermediate (org2.LeadProfile = null) -> detaches profile2 and emits fallback!
        org2.LeadProfile = null;
        Assert.Equal(0, profile2.SubscriberCount);
        scheduler.FlushFrame();
        Assert.Equal("(no-lead)", sig3.Value);

        // Re-populate inner intermediate from background thread -> re-attaches profile3 and marshals via PostToFrame!
        var bgEx = RunOnBackgroundThread(() =>
        {
            org2.LeadProfile = profile3;
            root.Profile = profile3;
        });
        Assert.Null(bgEx);
        Assert.Equal(2, profile3.SubscriberCount);
        // Signal value unchanged until UI thread FlushFrame!
        Assert.Equal("(no-lead)", sig3.Value);
        scheduler.FlushFrame();
        Assert.Equal("Carol", sig3.Value);
        Assert.Equal("Carol", applied2Seg[^1]);

        // Wildcard PropertyChanged("") re-evaluates cleanly without leaking duplicate subscriptions
        profile3.RaiseAllPropertiesChanged();
        scheduler.FlushFrame();
        Assert.Equal(2, profile3.SubscriberCount);

        // General N-segment PropertyPathStep[] overload
        var stepValues = new List<string>();
        var genericBinding = CompiledBinding.BindPropertyPath(
            root,
            [
                new PropertyPathStep(nameof(root.Org), static o => ((CountingRootVm)o).Org),
                new PropertyPathStep(nameof(CountingOrgVm.LeadProfile), static o => ((CountingOrgVm)o).LeadProfile),
                new PropertyPathStep(nameof(CountingProfileVm.DisplayName))
            ],
            static r => r.Org?.LeadProfile?.DisplayName ?? "(empty)",
            v => stepValues.Add(v),
            scheduler);

        Assert.Equal(["Carol"], stepValues);
        Assert.Equal(3, profile3.SubscriberCount);
        profile3.DisplayName = "Carol Danvers";
        scheduler.FlushFrame();
        Assert.Equal(["Carol", "Carol Danvers"], stepValues);

        // Dispose everything -> ZERO leaked PropertyChanged handlers anywhere in the object graph!
        binding2.Dispose();
        genericBinding.Dispose();
        disposables.Dispose();

        Assert.Equal(0, root.SubscriberCount);
        Assert.Equal(0, org1.SubscriberCount);
        Assert.Equal(0, org2.SubscriberCount);
        Assert.Equal(0, profile1.SubscriberCount);
        Assert.Equal(0, profile2.SubscriberCount);
        Assert.Equal(0, profile3.SubscriberCount);
    }

    // =========================================================================
    // 3. Sync [RelayCommand(CanExecute = ...)] + [NotifyCanExecuteChangedFor]
    // =========================================================================

    [Fact]
    public void SyncRelayCommand_CanExecuteAndNotifyCanExecuteChangedFor_TogglesDisabledAndExecutesWithParameter()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var saveBtn = arena.CreateNode(ElementTag.Button, "SaveBtn");
        var tagBtn = arena.CreateNode(ElementTag.Button, "TagBtn");
        arena.AppendChild(root, saveBtn);
        arena.AppendChild(root, tagBtn);

        var vm = new ToolkitProfileViewModel();
        var paramSignal = new Signal<string?>("beta", scheduler);
        var disposables = new DisposableBag();

        ReactiveSlotBindings.BindCommand(arena, saveBtn, ref disposables, vm.SaveCommand, scheduler: scheduler);
        ReactiveSlotBindings.BindCommand(
            arena, tagBtn, ref disposables,
            commandGetter: () => vm.ApplyTagCommand,
            parameterGetter: () => paramSignal.Value,
            scheduler: scheduler);

        // Initially enabled (FirstName="Ada", LastName="Lovelace")
        Assert.Equal(ElementStateFlags.None, arena.GetState(saveBtn) & ElementStateFlags.Disabled);
        arena.DispatchEvent(saveBtn, EventKind.Click);
        Assert.Equal(1, vm.SaveCount);
        Assert.Equal("Saved Ada Lovelace", vm.StatusText);

        // Clearing FirstName triggers [NotifyCanExecuteChangedFor(nameof(SaveCommand))] -> Disabled!
        vm.FirstName = "";
        Assert.True((arena.GetState(saveBtn) & ElementStateFlags.Disabled) != 0);
        arena.DispatchEvent(saveBtn, EventKind.Click);
        Assert.Equal(1, vm.SaveCount); // Blocked while disabled!

        // Restoring FirstName from background thread marshals CanExecuteChanged via PostToFrame!
        var bgEx = RunOnBackgroundThread(() => vm.FirstName = "Grace");
        Assert.Null(bgEx);
        Assert.True((arena.GetState(saveBtn) & ElementStateFlags.Disabled) != 0);
        scheduler.FlushFrame();
        Assert.Equal(ElementStateFlags.None, arena.GetState(saveBtn) & ElementStateFlags.Disabled);

        arena.DispatchEvent(saveBtn, EventKind.Click);
        Assert.Equal(2, vm.SaveCount);
        Assert.Equal("Saved Grace Lovelace", vm.StatusText);

        // Parameterized [RelayCommand(CanExecute = nameof(CanApplyTag))]
        Assert.Equal(ElementStateFlags.None, arena.GetState(tagBtn) & ElementStateFlags.Disabled);
        arena.DispatchEvent(tagBtn, EventKind.Click);
        Assert.Equal("beta", vm.LastAppliedTag);

        paramSignal.Value = "   ";
        scheduler.FlushFrame();
        Assert.True((arena.GetState(tagBtn) & ElementStateFlags.Disabled) != 0);
        arena.DispatchEvent(tagBtn, EventKind.Click);
        Assert.Equal("beta", vm.LastAppliedTag); // Blocked!

        paramSignal.Value = "v1.0";
        scheduler.FlushFrame();
        Assert.Equal(ElementStateFlags.None, arena.GetState(tagBtn) & ElementStateFlags.Disabled);
        arena.DispatchEvent(tagBtn, EventKind.Click);
        Assert.Equal("v1.0", vm.LastAppliedTag);

        disposables.Dispose();
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, paramSignal.SubscriberCount);
    }

    // =========================================================================
    // 4. Async [RelayCommand] (IAsyncRelayCommand): Loading/Disabled/Cancel/Fault/Unmount
    // =========================================================================

    [Fact]
    public void AsyncRelayCommand_TogglesLoadingAndDisabled_ClearsOnCompleteFaultCancel_AndZeroLeaksOnUnmount()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var syncBtn = arena.CreateNode(ElementTag.Button, "SyncBtn");
        var cancelBtn = arena.CreateNode(ElementTag.Button, "CancelBtn");
        arena.AppendChild(root, syncBtn);
        arena.AppendChild(root, cancelBtn);

        var vm = new ToolkitProfileViewModel();
        var syncSub = CommandBinding.BindCommand(arena, syncBtn, vm.SyncAsyncCommand, scheduler: scheduler);
        var cancelSub = CommandBinding.BindCancelCommand(arena, cancelBtn, vm.SyncAsyncCommand, scheduler: scheduler);

        // Initial state: not running, enabled sync, disabled cancel
        Assert.Equal(ElementStateFlags.None, arena.GetState(syncBtn) & (ElementStateFlags.Loading | ElementStateFlags.Disabled));
        Assert.True((arena.GetState(cancelBtn) & ElementStateFlags.Disabled) != 0);

        // --- Case 1: Normal completion + overlapping re-execution prevention ---
        arena.DispatchEvent(syncBtn, EventKind.Click);
        var exec1 = vm.SyncAsyncCommand.ExecutionTask;
        Assert.NotNull(exec1);
        Assert.True(vm.SyncAsyncCommand.IsRunning);
        Assert.True((arena.GetState(syncBtn) & ElementStateFlags.Loading) != 0);
        Assert.True((arena.GetState(syncBtn) & ElementStateFlags.Disabled) != 0);
        Assert.Equal(ElementStateFlags.None, arena.GetState(cancelBtn) & ElementStateFlags.Disabled);

        // Second click while running must NOT start a concurrent run!
        arena.DispatchEvent(syncBtn, EventKind.Click);
        Assert.Same(exec1, vm.SyncAsyncCommand.ExecutionTask);

        // Complete the deterministic gate (continuation runs on ThreadPool -> marshals via PostToFrame)
        CompleteAndWaitForCommandNotification(
            vm.SyncAsyncCommand,
            exec1,
            () => Assert.True(vm.CompleteActiveSync("Synced #1")));
        scheduler.FlushFrame();

        Assert.False(vm.SyncAsyncCommand.IsRunning);
        Assert.Equal(ElementStateFlags.None, arena.GetState(syncBtn) & (ElementStateFlags.Loading | ElementStateFlags.Disabled));
        Assert.True((arena.GetState(cancelBtn) & ElementStateFlags.Disabled) != 0);
        Assert.Equal(1, vm.SyncCount);
        Assert.Equal("Synced #1", vm.StatusText);

        // --- Case 2: Faulting Task clears Loading & Disabled without unhandled ThreadPool crash ---
        arena.DispatchEvent(syncBtn, EventKind.Click);
        var exec2 = vm.SyncAsyncCommand.ExecutionTask;
        Assert.True((arena.GetState(syncBtn) & ElementStateFlags.Loading) != 0);
        CompleteAndWaitForCommandNotification(
            vm.SyncAsyncCommand,
            exec2,
            () => Assert.True(vm.FailActiveSync(new InvalidOperationException("timeout"))));
        scheduler.FlushFrame();

        Assert.True(exec2!.IsFaulted);
        Assert.False(vm.SyncAsyncCommand.IsRunning);
        Assert.Equal(ElementStateFlags.None, arena.GetState(syncBtn) & (ElementStateFlags.Loading | ElementStateFlags.Disabled));
        Assert.Equal("Error: timeout", vm.StatusText);

        // --- Case 3: Cancellation via BindCancelCommand clears Loading & Disabled ---
        arena.DispatchEvent(syncBtn, EventKind.Click);
        var exec3 = vm.SyncAsyncCommand.ExecutionTask;
        Assert.True((arena.GetState(syncBtn) & ElementStateFlags.Loading) != 0);
        Assert.Equal(ElementStateFlags.None, arena.GetState(cancelBtn) & ElementStateFlags.Disabled);

        CompleteAndWaitForCommandNotification(
            vm.SyncAsyncCommand,
            exec3,
            () => arena.DispatchEvent(cancelBtn, EventKind.Click));
        scheduler.FlushFrame();

        Assert.True(exec3!.IsCanceled);
        Assert.False(vm.SyncAsyncCommand.IsRunning);
        Assert.Equal(ElementStateFlags.None, arena.GetState(syncBtn) & (ElementStateFlags.Loading | ElementStateFlags.Disabled));
        Assert.True((arena.GetState(cancelBtn) & ElementStateFlags.Disabled) != 0);
        Assert.Equal("Cancelled", vm.StatusText);

        // --- Case 4: TryCancel helper + cancelOnDispose on Unmount + zero leaked listeners ---
        syncSub.Dispose();
        cancelSub.Dispose();

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var trackedAsyncCmd = new TrackingAsyncRelayCommand(new AsyncRelayCommand(async ct =>
        {
            using var reg = ct.Register(static s => ((TaskCompletionSource)s!).TrySetCanceled(), gate);
            await gate.Task.ConfigureAwait(false);
        }));

        using var comp = new AsyncCommandProbeComponent(trackedAsyncCmd, cancelOnDispose: true, scheduler);
        comp.Mount(arena, root);
        Assert.Equal(1, trackedAsyncCmd.CanExecuteChangedSubscribers);
        Assert.Equal(1, trackedAsyncCmd.PropertyChangedSubscribers);

        // Start async command -> Loading + Disabled set
        arena.DispatchEvent(comp.ButtonNode, EventKind.Click);
        var inFlight = trackedAsyncCmd.ExecutionTask;
        Assert.True(trackedAsyncCmd.IsRunning);
        Assert.True((arena.GetState(comp.ButtonNode) & ElementStateFlags.Loading) != 0);
        Assert.True(trackedAsyncCmd.CanBeCanceled);

        // Unmount with cancelOnDispose: true cancels the in-flight command AND removes ALL listeners!
        comp.Unmount(arena);
        Assert.Equal(0, trackedAsyncCmd.CanExecuteChangedSubscribers);
        Assert.Equal(0, trackedAsyncCmd.PropertyChangedSubscribers);
        Assert.True(trackedAsyncCmd.IsCancellationRequested);
        WaitIgnoringFaultOrCancel(inFlight);
        scheduler.FlushFrame(); // Must not throw on dead nodes!

        // Verify CommandBinding.TryCancel helper on a fresh running command
        var gate2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelableCmd = new AsyncRelayCommand(async ct =>
        {
            using var reg = ct.Register(static s => ((TaskCompletionSource)s!).TrySetCanceled(), gate2);
            await gate2.Task.ConfigureAwait(false);
        });
        Assert.False(CommandBinding.TryCancel(cancelableCmd));
        Assert.False(CommandBinding.TryCancel(new ToolkitRelayCommand(() => { })));
        var task2 = cancelableCmd.ExecuteAsync(null);
        Assert.True(CommandBinding.TryCancel(cancelableCmd));
        WaitIgnoringFaultOrCancel(task2);
        Assert.True(task2.IsCanceled);

        // Verify AllowConcurrentExecutions keeps Loading=true while Disabled=false so overlapping clicks run!
        var concurrentGates = new List<TaskCompletionSource>();
        var concurrentCmd = new AsyncRelayCommand(
            async () =>
            {
                var g = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                concurrentGates.Add(g);
                await g.Task.ConfigureAwait(false);
            },
            AsyncRelayCommandOptions.AllowConcurrentExecutions);

        var concurrentBtn = arena.CreateNode(ElementTag.Button, "ConcurrentBtn");
        arena.AppendChild(root, concurrentBtn);
        using var concurrentSub = CommandBinding.BindCommand(arena, concurrentBtn, concurrentCmd, scheduler: scheduler);

        arena.DispatchEvent(concurrentBtn, EventKind.Click);
        Assert.Single(concurrentGates);
        Assert.True((arena.GetState(concurrentBtn) & ElementStateFlags.Loading) != 0);
        Assert.Equal(ElementStateFlags.None, arena.GetState(concurrentBtn) & ElementStateFlags.Disabled);

        arena.DispatchEvent(concurrentBtn, EventKind.Click);
        Assert.Equal(2, concurrentGates.Count);

        CompleteAndWaitForCommandNotification(
            concurrentCmd,
            concurrentCmd.ExecutionTask,
            () =>
            {
                foreach (var g in concurrentGates) g.TrySetResult();
            });
        scheduler.FlushFrame();
        Assert.Equal(ElementStateFlags.None, arena.GetState(concurrentBtn) & ElementStateFlags.Loading);
    }

    // =========================================================================
    // 5. Full Roslyn-compiled ToolkitProfileCard.wowui End-to-End Test
    // =========================================================================

    [Fact]
    public void ToolkitProfileCard_RoslynCompiledEndToEnd_ReactsToObservablePropertiesCommandsCssLoadingAndUnmountsCleanly()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var provider = new ConfigProvider();
        var theme = provider.Theme.Value;

        var vm = new ToolkitProfileViewModel();
        using var card = new ToolkitProfileCard { ViewModel = vm };
        card.Mount(arena, root);
        card.ApplyTheme(arena, in theme, provider.StyleCache);

        // 1. Initial bindings rendered cleanly
        Assert.Equal("Ada Lovelace", arena.GetText(card.FullNameRef));
        Assert.Equal("Ada (Lead)", arena.GetText(card.ProfileNameRef));
        Assert.Equal("Ready (saves: 0, syncs: 0)", arena.GetText(card.StatusRef));
        Assert.Equal("Ada", arena.GetText(card.FirstNameInputRef));
        Assert.Equal("Ada (Lead)", arena.GetText(card.ProfileNameInputRef));

        // 2. Field + Partial [ObservableProperty] + [NotifyPropertyChangedFor(nameof(FullName))]
        vm.FirstName = "Grace";
        vm.LastName = "Hopper";
        scheduler.FlushFrame();
        Assert.Equal("Grace Hopper", arena.GetText(card.FullNameRef));
        Assert.Equal("Grace", arena.GetText(card.FirstNameInputRef));

        // 3. Two-way bind:value={ViewModel.FirstName} -> updates VM + cascades to {ViewModel.FullName}!
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, card.FirstNameInputRef) { Text = "Margaret" });
        Assert.Equal("Margaret", vm.FirstName);
        scheduler.FlushFrame();
        Assert.Equal("Margaret Hopper", arena.GetText(card.FullNameRef));

        // 4. Multi-segment {ViewModel.Profile?.DisplayName} + bind:value={ViewModel.Profile.DisplayName}
        var originalProfile = vm.Profile!;
        originalProfile.DisplayName = "Director";
        scheduler.FlushFrame();
        Assert.Equal("Director", arena.GetText(card.ProfileNameRef));
        Assert.Equal("Director", arena.GetText(card.ProfileNameInputRef));

        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, card.ProfileNameInputRef) { Text = "VP Eng" });
        Assert.Equal("VP Eng", originalProfile.DisplayName);
        scheduler.FlushFrame();
        Assert.Equal("VP Eng", arena.GetText(card.ProfileNameRef));

        // Intermediate Profile replacement detaches old profile and subscribes new one!
        var nextProfile = new ToolkitUserProfile("Principal", "Fellow");
        vm.Profile = nextProfile;
        scheduler.FlushFrame();
        Assert.Equal("Principal", arena.GetText(card.ProfileNameRef));
        Assert.Equal("Principal", arena.GetText(card.ProfileNameInputRef));

        originalProfile.DisplayName = "Stale Old Profile";
        scheduler.FlushFrame();
        Assert.Equal("Principal", arena.GetText(card.ProfileNameRef));
        Assert.Equal("Principal", arena.GetText(card.ProfileNameInputRef));

        // Null-safe intermediate Profile -> renders fallback & empty input without throwing!
        vm.Profile = null;
        scheduler.FlushFrame();
        Assert.Equal("(no profile)", arena.GetText(card.ProfileNameRef));
        Assert.Equal(string.Empty, arena.GetText(card.ProfileNameInputRef));
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, card.ProfileNameInputRef) { Text = "IgnoredWhileNull" });

        // Restoring Profile re-attaches both one-way and two-way bindings!
        vm.Profile = new ToolkitUserProfile("Back Online");
        scheduler.FlushFrame();
        Assert.Equal("Back Online", arena.GetText(card.ProfileNameRef));
        Assert.Equal("Back Online", arena.GetText(card.ProfileNameInputRef));

        // 5. Sync [RelayCommand(CanExecute = nameof(CanSave))] + :disabled CSS
        vm.FirstName = "";
        Assert.True((arena.GetState(card.SaveBtnRef) & ElementStateFlags.Disabled) != 0);
        StyleResolver.ResolveTree(arena, root);
        Assert.Equal(theme.Alias.ColorBgContainerDisabled.Packed, arena.GetVisualStyle(card.SaveBtnRef).BackgroundRgba);
        Assert.Equal(theme.Alias.ColorTextDisabled.Packed, arena.GetVisualStyle(card.SaveBtnRef).TextColorRgba);

        arena.DispatchEvent(card.SaveBtnRef, EventKind.Click);
        Assert.Equal(0, vm.SaveCount);

        vm.FirstName = "Alan";
        Assert.Equal(ElementStateFlags.None, arena.GetState(card.SaveBtnRef) & ElementStateFlags.Disabled);
        StyleResolver.ResolveTree(arena, root);
        Assert.Equal(theme.Alias.ColorPrimary.Packed, arena.GetVisualStyle(card.SaveBtnRef).BackgroundRgba);

        arena.DispatchEvent(card.SaveBtnRef, EventKind.Click);
        scheduler.FlushFrame();
        Assert.Equal(1, vm.SaveCount);
        Assert.Equal("Saved Alan Hopper (saves: 1, syncs: 0)", arena.GetText(card.StatusRef));

        // 6. Parameterized command={ViewModel.ApplyTagCommand} commandParameter={ViewModel.SelectedTag}
        arena.DispatchEvent(card.TagBtnRef, EventKind.Click);
        Assert.Equal("release", vm.LastAppliedTag);

        vm.SelectedTag = "";
        scheduler.FlushFrame();
        Assert.True((arena.GetState(card.TagBtnRef) & ElementStateFlags.Disabled) != 0);
        arena.DispatchEvent(card.TagBtnRef, EventKind.Click);
        Assert.Equal("release", vm.LastAppliedTag);

        vm.SelectedTag = "lts-2026";
        scheduler.FlushFrame();
        Assert.Equal(ElementStateFlags.None, arena.GetState(card.TagBtnRef) & ElementStateFlags.Disabled);
        arena.DispatchEvent(card.TagBtnRef, EventKind.Click);
        Assert.Equal("lts-2026", vm.LastAppliedTag);

        // 7. Async [RelayCommand] + class:loading={ViewModel.SyncAsyncCommand.IsRunning} + :loading CSS
        var loadingAtom = CssAtomRegistry.Intern("loading");
        Assert.DoesNotContain(loadingAtom, arena.GetClassAtoms(card.CardRef));
        Assert.Equal(ElementStateFlags.None, arena.GetState(card.SyncBtnRef) & ElementStateFlags.Loading);
        Assert.True((arena.GetState(card.CancelBtnRef) & ElementStateFlags.Disabled) != 0);

        arena.DispatchEvent(card.SyncBtnRef, EventKind.Click);
        var syncTask1 = vm.SyncAsyncCommand.ExecutionTask;
        scheduler.FlushFrame();
        StyleResolver.ResolveTree(arena, root);

        Assert.Contains(loadingAtom, arena.GetClassAtoms(card.CardRef));
        Assert.Equal(theme.Alias.ColorPrimary.Packed, arena.GetVisualStyle(card.CardRef).BorderColorRgba);
        Assert.True((arena.GetState(card.SyncBtnRef) & ElementStateFlags.Loading) != 0);
        Assert.True((arena.GetState(card.SyncBtnRef) & ElementStateFlags.Disabled) != 0);
        Assert.Equal(theme.Alias.OpacityLoading, arena.GetVisualStyle(card.SyncBtnRef).Opacity, precision: 3);
        Assert.Equal(theme.Alias.ColorPrimaryHover.Packed, arena.GetVisualStyle(card.SyncBtnRef).BackgroundRgba);
        Assert.Equal(ElementStateFlags.None, arena.GetState(card.CancelBtnRef) & ElementStateFlags.Disabled);

        // Complete async sync -> clears class:loading, :loading, :disabled and updates status text!
        CompleteAndWaitForCommandNotification(
            vm.SyncAsyncCommand,
            syncTask1,
            () => Assert.True(vm.CompleteActiveSync("Cloud OK")));
        scheduler.FlushFrame();
        StyleResolver.ResolveTree(arena, root);

        Assert.DoesNotContain(loadingAtom, arena.GetClassAtoms(card.CardRef));
        Assert.Equal(ElementStateFlags.None, arena.GetState(card.SyncBtnRef) & (ElementStateFlags.Loading | ElementStateFlags.Disabled));
        Assert.Equal(1f, arena.GetVisualStyle(card.SyncBtnRef).Opacity, precision: 3);
        Assert.Equal(theme.Alias.ColorPrimary.Packed, arena.GetVisualStyle(card.SyncBtnRef).BackgroundRgba);
        Assert.True((arena.GetState(card.CancelBtnRef) & ElementStateFlags.Disabled) != 0);
        Assert.Equal("Cloud OK (saves: 1, syncs: 1)", arena.GetText(card.StatusRef));

        // Cancel async sync through generated SyncAsyncCancelCommand button
        arena.DispatchEvent(card.SyncBtnRef, EventKind.Click);
        var syncTask2 = vm.SyncAsyncCommand.ExecutionTask;
        scheduler.FlushFrame();
        Assert.True((arena.GetState(card.SyncBtnRef) & ElementStateFlags.Loading) != 0);

        CompleteAndWaitForCommandNotification(
            vm.SyncAsyncCommand,
            syncTask2,
            () => arena.DispatchEvent(card.CancelBtnRef, EventKind.Click));
        scheduler.FlushFrame();
        Assert.Equal(ElementStateFlags.None, arena.GetState(card.SyncBtnRef) & (ElementStateFlags.Loading | ElementStateFlags.Disabled));
        Assert.Equal("Cancelled (saves: 1, syncs: 1)", arena.GetText(card.StatusRef));

        // Fault async sync through deterministic TCS
        arena.DispatchEvent(card.SyncBtnRef, EventKind.Click);
        var syncTask3 = vm.SyncAsyncCommand.ExecutionTask;
        scheduler.FlushFrame();
        CompleteAndWaitForCommandNotification(
            vm.SyncAsyncCommand,
            syncTask3,
            () => Assert.True(vm.FailActiveSync(new InvalidOperationException("offline"))));
        scheduler.FlushFrame();
        Assert.Equal(ElementStateFlags.None, arena.GetState(card.SyncBtnRef) & (ElementStateFlags.Loading | ElementStateFlags.Disabled));
        Assert.Equal("Error: offline (saves: 1, syncs: 1)", arena.GetText(card.StatusRef));

        // 8. Replacing the @param ViewModel instance cleanly rewires all subscriptions to vm2!
        var vm2 = new ToolkitProfileViewModel { FirstName = "Linus", LastName = "Torvalds" };
        card.ViewModel = vm2;
        scheduler.FlushFrame();
        Assert.Equal("Linus Torvalds", arena.GetText(card.FullNameRef));

        vm.FirstName = "DetachedVm1";
        scheduler.FlushFrame();
        Assert.Equal("Linus Torvalds", arena.GetText(card.FullNameRef));

        // 9. Unmount leaves zero active effects and zero leaked nodes
        card.Unmount(arena);
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);

        // Mutating VMs after unmount must not throw
        vm2.FirstName = "AfterUnmount";
        scheduler.FlushFrame();
    }

    // =========================================================================
    // 6. Dual-Generator Co-existence & Incremental Caching + Snapshot Stability
    // =========================================================================

    [Fact]
    public void WowUiAndCommunityToolkitSourceGenerators_CoexistWithZeroWarningsAndFullIncrementalCaching()
    {
        const string vmSource = """
            using System.Threading;
            using System.Threading.Tasks;
            using CommunityToolkit.Mvvm.ComponentModel;
            using CommunityToolkit.Mvvm.Input;

            namespace Coexist.Demo;

            public sealed partial class NestedProfile : ObservableObject
            {
                [ObservableProperty]
                public partial string Name { get; set; }

                public NestedProfile() => Name = "Ada";
            }

            public sealed partial class CoexistViewModel : ObservableObject
            {
                [ObservableProperty]
                [NotifyPropertyChangedFor(nameof(Banner))]
                [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
                private string _userName = "Ada";

                [ObservableProperty]
                public partial int Count { get; set; }

                [ObservableProperty]
                public partial NestedProfile Profile { get; set; }

                public CoexistViewModel() => Profile = new NestedProfile();

                public string Banner => $"{UserName}#{Count}";

                private bool CanSave() => !string.IsNullOrWhiteSpace(UserName);

                [RelayCommand(CanExecute = nameof(CanSave))]
                private void Save() => Count++;

                [RelayCommand]
                private Task LoadAsync(CancellationToken ct) => Task.CompletedTask;
            }
            """;

        const string wowuiSource = """
            @namespace Coexist.Demo
            @using WowUI.Style
            @param CoexistViewModel ViewModel = new()
            <script>
            public CoexistViewModel vm => ViewModel;
            </script>
            <template>
              <div class="box" class:loading={ViewModel.LoadCommand.IsRunning}>
                <text class="cnt">{vm.Count}</text>
                <text class="prof">{ViewModel.Profile.Name}</text>
                <input class="inp" bind:value={ViewModel.UserName} />
                <button class="btn-save" command={ViewModel.SaveCommand}>Save</button>
                <button class="btn-load" command={ViewModel.LoadCommand}>Load</button>
              </div>
            </template>
            <style scoped token="AliasToken">
            .btn-load:loading {
              opacity: {token.OpacityLoading};
            }
            .btn-save:disabled {
              color: {token.ColorTextDisabled};
            }
            </style>
            """;

        const string unrelatedV1 = "namespace Coexist.Demo { public static class Marker { public const int V = 1; } }";
        const string unrelatedV2 = "namespace Coexist.Demo { public static class Marker { public const int V = 2; } }";

        // Verify deterministic snapshot across repeated parses & LF/CRLF
        var lfCode1 = WowUiCodeEmitter.EmitComponentCode(WowUiParser.Parse("CoexistCard.wowui", wowuiSource.Replace("\r\n", "\n", StringComparison.Ordinal)));
        var lfCode2 = WowUiCodeEmitter.EmitComponentCode(WowUiParser.Parse("CoexistCard.wowui", wowuiSource.Replace("\r\n", "\n", StringComparison.Ordinal)));
        var crlfCode = WowUiCodeEmitter.EmitComponentCode(WowUiParser.Parse("CoexistCard.wowui", wowuiSource.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal)));
        Assert.Equal(lfCode1, lfCode2);
        Assert.Equal(lfCode1, crlfCode);
        Assert.DoesNotContain("\r\n", lfCode1, StringComparison.Ordinal);
        Assert.Contains("ElementStateFlags.Loading", lfCode1, StringComparison.Ordinal);
        Assert.Contains("ElementStateFlags.Disabled", lfCode1, StringComparison.Ordinal);

        // Compile both WowUiSourceGenerator AND real CommunityToolkit.Mvvm.SourceGenerators via Roslyn AnalyzerFileReference!
        var analyzerRef = new Microsoft.CodeAnalysis.Diagnostics.AnalyzerFileReference(
            LocateCommunityToolkitGeneratorPath(),
            new DirectAnalyzerAssemblyLoader());
        var toolkitGenerators = analyzerRef.GetGenerators(LanguageNames.CSharp);
        Assert.NotEmpty(toolkitGenerators);

        var allGenerators = new List<ISourceGenerator>(1 + toolkitGenerators.Length)
        {
            new WowUiSourceGenerator().AsSourceGenerator()
        };
        allGenerators.AddRange(toolkitGenerators);

        var parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        var comp1 = CSharpCompilation.Create(
            assemblyName: "CoexistGeneratorTestAssembly",
            syntaxTrees:
            [
                CSharpSyntaxTree.ParseText(vmSource, parseOpts, path: "CoexistViewModel.cs"),
                CSharpSyntaxTree.ParseText(unrelatedV1, parseOpts, path: "Marker.cs")
            ],
            references: GetCompilationReferences(),
            options: new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                specificDiagnosticOptions:
                [
                    // Standard .NET SDK suppression for net8.0 NuGet assembly unified against net11.0 BCL
                    new KeyValuePair<string, ReportDiagnostic>("CS1701", ReportDiagnostic.Suppress),
                    new KeyValuePair<string, ReportDiagnostic>("CS1702", ReportDiagnostic.Suppress)
                ]));

        var driverOpts = new GeneratorDriverOptions(
            disabledOutputs: IncrementalGeneratorOutputKind.None,
            trackIncrementalGeneratorSteps: true);

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: allGenerators,
            additionalTexts: [new InMemoryAdditionalText("CoexistCard.wowui", wowuiSource)],
            parseOptions: parseOpts,
            driverOptions: driverOpts);

        // Run 1: Both generators emit cleanly and the combined compilation has 0 errors and 0 warnings!
        driver = driver.RunGeneratorsAndUpdateCompilation(comp1, out var outComp1, out var genDiags1);
        Assert.Empty(genDiags1.Where(d => d.Severity >= DiagnosticSeverity.Warning));
        var compDiags1 = outComp1.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).ToArray();
        Assert.Empty(compDiags1);

        var wowUiRun1 = driver.GetRunResult().Results[0];
        Assert.Single(wowUiRun1.GeneratedSources);

        // Run 2: Edit unrelated Marker.cs -> WowUiSourceGenerator MUST remain 100% Cached!
        var comp2 = comp1.ReplaceSyntaxTree(
            comp1.SyntaxTrees[1],
            CSharpSyntaxTree.ParseText(unrelatedV2, parseOpts, path: "Marker.cs"));

        driver = driver.RunGeneratorsAndUpdateCompilation(comp2, out var outComp2, out var genDiags2);
        Assert.Empty(genDiags2.Where(d => d.Severity >= DiagnosticSeverity.Warning));
        Assert.Empty(outComp2.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning));

        var wowUiRun2 = driver.GetRunResult().Results[0];
        Assert.Equal([IncrementalStepRunReason.Cached], GetStepReasons(wowUiRun2, WowUiGeneratorSteps.SourceInput));
        Assert.Equal([IncrementalStepRunReason.Cached], GetStepReasons(wowUiRun2, WowUiGeneratorSteps.EmittedOutput));
        Assert.Equal([IncrementalStepRunReason.Cached], GetStepReasons(wowUiRun2, WellKnownGeneratorOutputs.SourceOutput));
    }

    // =========================================================================
    // 7. Reactive Command Swap + Multi-Segment Value-Type bind:value & Control Flow
    // =========================================================================

    [Fact]
    public void ReactiveCommandBinding_SwappingRunningAsyncCommand_DetachesOldHandlersAndClearsLoading()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var btn = arena.CreateNode(ElementTag.Button, "SwapBtn");
        arena.AppendChild(root, btn);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asyncCmd = new TrackingAsyncRelayCommand(new AsyncRelayCommand(() => gate.Task));
        var syncExecutions = 0;
        var syncCmd = new ToolkitRelayCommand(() => syncExecutions++);

        var activeCmd = new Signal<ICommand?>(asyncCmd, scheduler);
        var disposables = new DisposableBag();
        ReactiveSlotBindings.BindCommand(arena, btn, ref disposables, () => activeCmd.Value, scheduler: scheduler);

        Assert.Equal(1, asyncCmd.CanExecuteChangedSubscribers);
        Assert.Equal(1, asyncCmd.PropertyChangedSubscribers);

        // Start async command -> Loading + Disabled set
        arena.DispatchEvent(btn, EventKind.Click);
        var runningTask = asyncCmd.ExecutionTask;
        Assert.True((arena.GetState(btn) & ElementStateFlags.Loading) != 0);
        Assert.True((arena.GetState(btn) & ElementStateFlags.Disabled) != 0);

        // Swap to syncCmd while asyncCmd is STILL running!
        activeCmd.Value = syncCmd;
        scheduler.FlushFrame();

        // Old async command MUST be detached immediately, Loading cleared, and syncCmd enabled!
        Assert.Equal(0, asyncCmd.CanExecuteChangedSubscribers);
        Assert.Equal(0, asyncCmd.PropertyChangedSubscribers);
        Assert.Equal(ElementStateFlags.None, arena.GetState(btn) & (ElementStateFlags.Loading | ElementStateFlags.Disabled));

        arena.DispatchEvent(btn, EventKind.Click);
        Assert.Equal(1, syncExecutions);

        // Completing old asyncCmd afterwards must not affect the button or throw
        gate.TrySetResult();
        WaitIgnoringFaultOrCancel(runningTask);
        scheduler.FlushFrame();
        Assert.Equal(ElementStateFlags.None, arena.GetState(btn) & ElementStateFlags.Loading);

        disposables.Dispose();
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, activeCmd.SubscriberCount);
    }

    [Fact]
    public void WowUiCodeEmitter_ToolkitProfileCard_ZeroReflectionAndExactInpcControlFlowCodegen()
    {
        const string source = """
            @namespace Codegen.Mvvm
            @using System.Collections.ObjectModel
            @using WowUI.Style
            @param MyRootVm ViewModel = new()
            <template>
              <div class="root" style:opacity={ViewModel.Opacity}>
                @if (ViewModel.IsAdmin) {
                  <text class="admin">Admin</text>
                }
                @switch (ViewModel.Mode) {
                  @case "edit":
                    <input class="age" bind:value={ViewModel.Profile.Age} />
                  @default:
                    <text class="view">{ViewModel.Profile?.DisplayName}</text>
                }
                @for (var item in ViewModel.Items; key: item.Id) {
                  <text class="row">{item.Title}</text>
                }
              </div>
            </template>
            <style scoped token="AliasToken">
            .root:loading { opacity: {token.OpacityLoading}; }
            </style>
            """;

        var doc = WowUiParser.Parse("AdminCard.wowui", source);
        Assert.Empty(doc.Diagnostics);

        var code = WowUiCodeEmitter.EmitComponentCode(doc);

        // Zero reflection guarantees in emitted C#
        Assert.DoesNotContain("GetProperty", code, StringComparison.Ordinal);
        Assert.DoesNotContain("Activator.CreateInstance", code, StringComparison.Ordinal);
        Assert.DoesNotContain("System.Reflection", code, StringComparison.Ordinal);

        // Watches emitted for style:opacity, @if, @switch, multi-segment bind:value, @for source, and @for item INPC!
        Assert.Contains(".Watch(ViewModel, \"Opacity\")", code, StringComparison.Ordinal);
        Assert.Contains(".Watch(ViewModel, \"IsAdmin\")", code, StringComparison.Ordinal);
        Assert.Contains(".Watch(ViewModel, \"Mode\")", code, StringComparison.Ordinal);
        Assert.Contains(".Watch(ViewModel, \"Items\")", code, StringComparison.Ordinal);
        Assert.Contains(".Watch(item, \"Title\")", code, StringComparison.Ordinal);
        Assert.Contains("\"Profile\"", code, StringComparison.Ordinal);
        Assert.Contains("\"Age\"", code, StringComparison.Ordinal);
        Assert.Contains("ElementStateFlags.Loading", code, StringComparison.Ordinal);
    }

    // =========================================================================
    // 8. Review Regression Tests: < / <= comparisons, Value properties,
    //    untracked __BindTwoWayCore, nameof/typeof, multi-declarator fields,
    //    and ToolkitMvvmAotSmoke
    // =========================================================================

    [Fact]
    public void ToolkitMvvmEdgeCaseCard_RoslynCompiled_HandlesComparisonsValuePropsUntrackedTwoWayAndMultiFieldDeclarators()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var vm = new ToolkitProfileViewModel();
        using var card = new ToolkitMvvmEdgeCaseCard { ViewModel = vm };
        card.Mount(arena, root);

        var lowAtom = CssAtomRegistry.Intern("low");

        // --- #2: '<' and '<=' comparisons keep INPC reactivity intact ---
        Assert.False(card.UnderTenRef.IsNone);
        Assert.True(card.TenPlusRef.IsNone);
        Assert.Equal("Under10:3", arena.GetText(card.UnderTenRef));
        Assert.Equal("Items", arena.GetText(card.CountLabelRef));
        Assert.DoesNotContain(lowAtom, arena.GetClassAtoms(card.AgeBadgeRef));

        vm.Count = 0;
        vm.Profile!.Age = 18;
        scheduler.FlushFrame();
        Assert.Equal("Under10:0", arena.GetText(card.UnderTenRef));
        Assert.Equal("Empty", arena.GetText(card.CountLabelRef));
        Assert.Contains(lowAtom, arena.GetClassAtoms(card.AgeBadgeRef));

        vm.Count = 10;
        vm.Profile.Age = 19;
        scheduler.FlushFrame();
        Assert.True(card.UnderTenRef.IsNone);
        Assert.False(card.TenPlusRef.IsNone);
        Assert.Equal("TenPlus:10", arena.GetText(card.TenPlusRef));
        Assert.Equal("Items", arena.GetText(card.CountLabelRef));
        Assert.DoesNotContain(lowAtom, arena.GetClassAtoms(card.AgeBadgeRef));

        // --- #3: bind:value for ViewModel properties literally named "Value" + multi-segment int Age ---
        Assert.Equal("root-v1", arena.GetText(card.VmValueInputRef));
        Assert.Equal("nested-v1", arena.GetText(card.NestedValueInputRef));
        Assert.Equal("19", arena.GetText(card.ProfileAgeInputRef));

        vm.Value = "root-v2";
        vm.Profile.Value = "nested-v2";
        vm.Profile.Age = 35;
        Assert.Equal("root-v2", arena.GetText(card.VmValueInputRef));
        Assert.Equal("nested-v2", arena.GetText(card.NestedValueInputRef));
        Assert.Equal("35", arena.GetText(card.ProfileAgeInputRef));

        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, card.VmValueInputRef) { Text = "typed-root" });
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, card.NestedValueInputRef) { Text = "typed-nested" });
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, card.ProfileAgeInputRef) { Text = "42" });
        Assert.Equal("typed-root", vm.Value);
        Assert.Equal("typed-nested", vm.Profile.Value);
        Assert.Equal(42, vm.Profile.Age);

        // Multi-segment Value + Age survive Profile replacement & null without throwing or showing "0"
        vm.Profile = null;
        Assert.Equal(string.Empty, arena.GetText(card.NestedValueInputRef));
        Assert.Equal(string.Empty, arena.GetText(card.ProfileAgeInputRef));
        vm.Profile = new ToolkitUserProfile("Next", "Lead", age: 21, value: "fresh-v3");
        Assert.Equal("fresh-v3", arena.GetText(card.NestedValueInputRef));
        Assert.Equal("21", arena.GetText(card.ProfileAgeInputRef));

        // --- #4: Mutating bound VM inside an unrelated ReactiveEffect MUST NOT leak @param Signal dependencies ---
        var trigger = new Signal<int>(1, scheduler);
        var unrelatedRuns = 0;
        using var unrelatedEffect = new ReactiveEffect(() =>
        {
            var t = trigger.Value;
            unrelatedRuns++;
            vm.Value = $"FromEffect-{t}";
            vm.Profile!.Age = 50 + t;
        }, scheduler);

        Assert.Equal(1, unrelatedRuns);
        Assert.Equal(1, unrelatedEffect.DependencyCount); // ONLY 'trigger', ZERO leaked @param/__sig_ViewModel!
        Assert.Equal("FromEffect-1", arena.GetText(card.VmValueInputRef));
        Assert.Equal("51", arena.GetText(card.ProfileAgeInputRef));

        // Swapping card.ViewModel mutates __sig_ViewModel -> unrelatedEffect MUST NOT re-run!
        var vm2 = new ToolkitProfileViewModel { Value = "vm2-val" };
        card.ViewModel = vm2;
        scheduler.FlushFrame();
        Assert.Equal(1, unrelatedRuns);
        Assert.Equal("vm2-val", arena.GetText(card.VmValueInputRef));

        // --- #5a & #5b: nameof(...) renders statically + second field _b after comma-separated object initializer is reactive ---
        Assert.Equal("DisplayName", arena.GetText(card.NameOfRef));
        Assert.Equal("InitB", arena.GetText(card.FieldBRef));
        card.FieldB.DisplayName = "UpdatedB";
        scheduler.FlushFrame();
        Assert.Equal("UpdatedB", arena.GetText(card.FieldBRef));

        unrelatedEffect.Dispose();
        card.Unmount(arena);
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
    }

    [Fact]
    public void WowUiCodeEmitter_NameOfTypeOfEmitZeroWatches_AndComparisonVsGenericCallDistinguished()
    {
        const string source = """
            @namespace Codegen.ScannerEdge
            @param MyVm ViewModel = new()
            <script>
            private MyVm _first = new() { Name = "A" }, _second = new() { Name = "B" };
            </script>
            <template>
              <div class="root">
                <text class="n1">{nameof(ViewModel.Profile.DisplayName)}</text>
                <text class="n2">{typeof(MyVm).Name}</text>
                <text class="c1">{ViewModel.Count < 10}</text>
                <text class="c2">{ViewModel.Profile.Age <= 18}</text>
                <text class="g1">{ViewModel.Items.Cast<string>().Count()}</text>
                <text class="f2">{_second.Name}</text>
                <input class="v1" bind:value={ViewModel.Value} />
                <input class="v2" bind:value={ViewModel.Profile.Value} />
              </div>
            </template>
            """;

        var doc = WowUiParser.Parse("ScannerEdgeCard.wowui", source);
        Assert.Empty(doc.Diagnostics);

        var code = WowUiCodeEmitter.EmitComponentCode(doc);

        // nameof(ViewModel.Profile.DisplayName) must NOT emit a Watch on DisplayName!
        Assert.DoesNotContain(".Watch(__w0_1, \"DisplayName\")", code, StringComparison.Ordinal);
        Assert.DoesNotContain("\"DisplayName\"", code, StringComparison.Ordinal);

        // '<' and '<=' MUST emit watches for Count and Profile.Age!
        Assert.Contains(".Watch(ViewModel, \"Count\")", code, StringComparison.Ordinal);
        Assert.Contains(".Watch(__w0_1, \"Age\")", code, StringComparison.Ordinal);

        // Generic method call '.Cast<string>()' MUST stop before 'Cast' (watches Items, never Cast)!
        Assert.Contains(".Watch(ViewModel, \"Items\")", code, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Cast\"", code, StringComparison.Ordinal);

        // Second field declarator '_second' after comma-separated object initializer MUST be watched!
        Assert.Contains(".Watch(_second, \"Name\")", code, StringComparison.Ordinal);

        // ViewModel.Value and ViewModel.Profile.Value MUST emit INPC watches (not mistaken for Signal.Value)!
        Assert.Contains("__o.Watch(ViewModel, \"Value\")", code, StringComparison.Ordinal);
        Assert.Contains("__o.Watch(__w0_1, \"Value\")", code, StringComparison.Ordinal);
    }

    [Fact]
    public void ToolkitMvvmAotSmoke_HeadlessHarnessPassesDeterministically()
    {
        var summary = ToolkitMvvmAotSmoke.Run();
        Assert.StartsWith("MvvmAotSmoke=PASS", summary, StringComparison.Ordinal);
    }

    // =========================================================================
    // Test Helpers & Fixtures
    // =========================================================================

    private sealed partial class SampleToolkitCounterVm : ToolkitObservableObject
    {
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Summary))]
        private int _count;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Summary))]
        public partial string Tag { get; set; }

        public SampleToolkitCounterVm() => Tag = "Init";

        public string Summary => $"Items: {Count} [{Tag}]";
    }

    private abstract class CountingNotifyBase : INotifyPropertyChanged
    {
        private PropertyChangedEventHandler? _propertyChanged;
        public int SubscriberCount { get; private set; }

        public event PropertyChangedEventHandler? PropertyChanged
        {
            add
            {
                _propertyChanged += value;
                SubscriberCount++;
            }
            remove
            {
                _propertyChanged -= value;
                SubscriberCount = Math.Max(0, SubscriberCount - 1);
            }
        }

        protected void RaisePropertyChanged(string? propertyName)
            => _propertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        public void RaiseAllPropertiesChanged() => RaisePropertyChanged(string.Empty);
    }

    private sealed class CountingProfileVm(string displayName) : CountingNotifyBase
    {
        private string _displayName = displayName;
        public string DisplayName
        {
            get => _displayName;
            set
            {
                if (_displayName == value) return;
                _displayName = value;
                RaisePropertyChanged(nameof(DisplayName));
            }
        }
    }

    private sealed class CountingOrgVm(string title, CountingProfileVm? leadProfile) : CountingNotifyBase
    {
        private string _title = title;
        private CountingProfileVm? _leadProfile = leadProfile;

        public string Title
        {
            get => _title;
            set
            {
                if (_title == value) return;
                _title = value;
                RaisePropertyChanged(nameof(Title));
            }
        }

        public CountingProfileVm? LeadProfile
        {
            get => _leadProfile;
            set
            {
                if (ReferenceEquals(_leadProfile, value)) return;
                _leadProfile = value;
                RaisePropertyChanged(nameof(LeadProfile));
            }
        }
    }

    private sealed class CountingRootVm(CountingOrgVm? org, CountingProfileVm? profile) : CountingNotifyBase
    {
        private CountingOrgVm? _org = org;
        private CountingProfileVm? _profile = profile;

        public CountingOrgVm? Org
        {
            get => _org;
            set
            {
                if (ReferenceEquals(_org, value)) return;
                _org = value;
                RaisePropertyChanged(nameof(Org));
            }
        }

        public CountingProfileVm? Profile
        {
            get => _profile;
            set
            {
                if (ReferenceEquals(_profile, value)) return;
                _profile = value;
                RaisePropertyChanged(nameof(Profile));
            }
        }
    }

    private sealed class TrackingAsyncRelayCommand(IAsyncRelayCommand inner) : IAsyncRelayCommand
    {
        public int CanExecuteChangedSubscribers { get; private set; }
        public int PropertyChangedSubscribers { get; private set; }

        public event EventHandler? CanExecuteChanged
        {
            add { inner.CanExecuteChanged += value; CanExecuteChangedSubscribers++; }
            remove { inner.CanExecuteChanged -= value; CanExecuteChangedSubscribers = Math.Max(0, CanExecuteChangedSubscribers - 1); }
        }

        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { inner.PropertyChanged += value; PropertyChangedSubscribers++; }
            remove { inner.PropertyChanged -= value; PropertyChangedSubscribers = Math.Max(0, PropertyChangedSubscribers - 1); }
        }

        public Task? ExecutionTask => inner.ExecutionTask;
        public bool CanBeCanceled => inner.CanBeCanceled;
        public bool IsCancellationRequested => inner.IsCancellationRequested;
        public bool IsRunning => inner.IsRunning;
        public bool CanExecute(object? parameter) => inner.CanExecute(parameter);
        public void Execute(object? parameter) => inner.Execute(parameter);
        public Task ExecuteAsync(object? parameter) => inner.ExecuteAsync(parameter);
        public void NotifyCanExecuteChanged() => inner.NotifyCanExecuteChanged();
        public void Cancel() => inner.Cancel();
    }

    private sealed class AsyncCommandProbeComponent(IAsyncRelayCommand command, bool cancelOnDispose, ReactiveScheduler scheduler) : WowComponent
    {
        public NodeId ButtonNode { get; private set; }

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var btn = ctx.CreateElement(ElementTag.Button, "AsyncProbeBtn");
            ButtonNode = btn;
            disposables.Add(CommandBinding.BindCommand(ctx.Arena, btn, command, scheduler: scheduler, cancelOnDispose: cancelOnDispose));
            return btn;
        }
    }

    private sealed class InMemoryAdditionalText(string path, string text) : AdditionalText
    {
        private readonly SourceText _sourceText = SourceText.From(text, Encoding.UTF8);
        public override string Path { get; } = path;
        public override SourceText? GetText(CancellationToken cancellationToken = default) => _sourceText;
    }

    private static IncrementalStepRunReason[] GetStepReasons(GeneratorRunResult runResult, string stepName)
    {
        Assert.True(runResult.TrackedSteps.TryGetValue(stepName, out var steps), $"Tracked step '{stepName}' not found.");
        return steps
            .SelectMany(static s => s.Outputs)
            .Select(static o => o.Reason)
            .ToArray();
    }

    private static MetadataReference[] GetCompilationReferences()
    {
        var trustedAssemblies = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);

        var refs = new List<MetadataReference>(trustedAssemblies.Length + 8);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var path in trustedAssemblies)
        {
            if (seen.Add(path) && File.Exists(path))
            {
                refs.Add(MetadataReference.CreateFromFile(path));
            }
        }

        Type[] anchorTypes =
        [
            typeof(NodeArena),
            typeof(ReactiveScheduler),
            typeof(AliasToken),
            typeof(ReactiveSlotBindings),
            typeof(CompiledBinding),
            typeof(ToolkitObservableObject)
        ];
        foreach (var t in anchorTypes)
        {
            var loc = t.Assembly.Location;
            if (!string.IsNullOrEmpty(loc) && seen.Add(loc) && File.Exists(loc))
            {
                refs.Add(MetadataReference.CreateFromFile(loc));
            }
        }

        return refs.ToArray();
    }

    private sealed class DirectAnalyzerAssemblyLoader : IAnalyzerAssemblyLoader
    {
        public void AddDependencyLocation(string fullPath) { }
        public System.Reflection.Assembly LoadFromPath(string fullPath) => System.Reflection.Assembly.LoadFrom(fullPath);
    }

    private static string LocateCommunityToolkitGeneratorPath()
    {
        var nugetRoot = Environment.GetEnvironmentVariable("NUGET_PACKAGES")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

        var pkgRoot = Path.Combine(nugetRoot, "communitytoolkit.mvvm");
        var versionDirs = new List<string>(2);

        // Resolve exact version from the loaded CommunityToolkit.Mvvm assembly metadata first
        var infoAttr = (System.Reflection.AssemblyInformationalVersionAttribute?)Attribute.GetCustomAttribute(
            typeof(ToolkitObservableObject).Assembly,
            typeof(System.Reflection.AssemblyInformationalVersionAttribute));
        var rawVersion = infoAttr?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(rawVersion))
        {
            var plus = rawVersion.IndexOf('+', StringComparison.Ordinal);
            var cleanVersion = plus > 0 ? rawVersion.Substring(0, plus) : rawVersion;
            var exactDir = Path.Combine(pkgRoot, cleanVersion);
            if (Directory.Exists(exactDir))
            {
                versionDirs.Add(exactDir);
            }
        }

        if (Directory.Exists(pkgRoot))
        {
            foreach (var dir in Directory.GetDirectories(pkgRoot).OrderByDescending(static d => d, StringComparer.OrdinalIgnoreCase))
            {
                if (!versionDirs.Contains(dir, StringComparer.OrdinalIgnoreCase))
                {
                    versionDirs.Add(dir);
                }
            }
        }

        foreach (var verDir in versionDirs)
        {
            var pkgDir = Path.Combine(verDir, "analyzers", "dotnet");
            string[] candidates =
            [
                Path.Combine(pkgDir, "roslyn4.12", "cs", "CommunityToolkit.Mvvm.SourceGenerators.dll"),
                Path.Combine(pkgDir, "roslyn4.3", "cs", "CommunityToolkit.Mvvm.SourceGenerators.dll"),
                Path.Combine(pkgDir, "cs", "CommunityToolkit.Mvvm.SourceGenerators.dll")
            ];

            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        throw new FileNotFoundException(
            $"Could not locate CommunityToolkit.Mvvm.SourceGenerators.dll under '{pkgRoot}'.");
    }
}

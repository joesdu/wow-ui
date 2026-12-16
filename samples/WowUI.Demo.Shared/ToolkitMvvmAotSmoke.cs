using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Mvvm;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.Demo.Shared;

/// <summary>
/// Deterministic, zero-reflection headless smoke harness rooting <c>CommunityToolkit.Mvvm</c>,
/// <see cref="CompiledBinding"/>, <see cref="CommandBinding"/>, <see cref="ToolkitProfileViewModel"/>,
/// and Roslyn-compiled <see cref="ToolkitProfileCard"/> inside Native AOT builds so ILC compiles
/// and verifies every MVVM code path with 0 <c>IL2xxx</c>/<c>IL3xxx</c> warnings.
/// </summary>
public static class ToolkitMvvmAotSmoke
{
    /// <summary>
    /// Executes the end-to-end MVVM smoke test (field &amp; partial <c>[ObservableProperty]</c>,
    /// <c>[NotifyPropertyChangedFor]</c>, <c>[NotifyCanExecuteChangedFor]</c>, <see cref="CompiledBinding.ToSignal"/>,
    /// multi-segment <see cref="CompiledBinding.BindPropertyPath"/> &amp; <c>bind:value</c>, and sync/async
    /// <c>[RelayCommand]</c> completion &amp; cancellation) and returns a telemetry summary string.
    /// </summary>
    public static string Run()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "MvvmAotRoot");
        var provider = new ConfigProvider();
        var theme = provider.Theme.Value;

        var vm = new ToolkitProfileViewModel();
        var disposables = new DisposableBag();

        // 1. CompiledBinding.ToSignal + Computed<string> + multi-segment BindPropertyPath
        var fullNameSig = vm.ToSignal(nameof(vm.FullName), static x => x.FullName, ref disposables, scheduler);
        using var greeting = new Computed<string>(() => $"Hello, {fullNameSig.Value}", scheduler);
        string latestProfilePath = string.Empty;
        disposables.Add(CompiledBinding.BindPropertyPath(
            vm,
            nameof(vm.Profile), static x => x.Profile,
            nameof(ToolkitUserProfile.DisplayName), static p => p.DisplayName,
            fallbackValue: "(none)",
            apply: v => latestProfilePath = v,
            scheduler: scheduler));

        // 2. Mount Roslyn-compiled ToolkitProfileCard.wowui with scoped theme
        using var card = new ToolkitProfileCard { ViewModel = vm };
        card.Mount(arena, root);
        card.ApplyTheme(arena, in theme, provider.StyleCache);

        Verify(arena.GetText(card.FullNameRef) == "Ada Lovelace", "Initial FullName mismatch.");
        Verify(greeting.Value == "Hello, Ada Lovelace", "Initial Computed<string> mismatch.");
        Verify(latestProfilePath == "Ada (Lead)", "Initial BindPropertyPath mismatch.");

        // 3. Field + partial [ObservableProperty] + [NotifyPropertyChangedFor] + multi-segment bind:value
        vm.FirstName = "Grace";
        vm.LastName = "Hopper";
        scheduler.FlushFrame();
        Verify(arena.GetText(card.FullNameRef) == "Grace Hopper", "Updated FullName mismatch.");
        Verify(greeting.Value == "Hello, Grace Hopper", "Updated Computed<string> mismatch.");

        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, card.FirstNameInputRef) { Text = "Ada" });
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, card.ProfileNameInputRef) { Text = "Principal" });
        scheduler.FlushFrame();
        Verify(vm.FirstName == "Ada", "Two-way FirstName write failed.");
        Verify(vm.Profile?.DisplayName == "Principal", "Multi-segment Profile.DisplayName write failed.");
        Verify(latestProfilePath == "Principal", "BindPropertyPath leaf update failed.");

        // Intermediate replacement & null safety
        vm.Profile = new ToolkitUserProfile("Fellow");
        scheduler.FlushFrame();
        Verify(arena.GetText(card.ProfileNameRef) == "Fellow", "Profile replacement failed.");
        Verify(latestProfilePath == "Fellow", "BindPropertyPath replacement failed.");

        vm.Profile = null;
        scheduler.FlushFrame();
        Verify(arena.GetText(card.ProfileNameRef) == "(no profile)", "Null fallback text failed.");
        Verify(latestProfilePath == "(none)", "BindPropertyPath null fallback failed.");

        // 4. Sync [RelayCommand(CanExecute)] + [NotifyCanExecuteChangedFor] + parameterized command
        vm.FirstName = string.Empty;
        Verify((arena.GetState(card.SaveBtnRef) & ElementStateFlags.Disabled) != 0, "SaveBtn should be disabled when FirstName is blank.");
        vm.FirstName = "Ada";
        Verify((arena.GetState(card.SaveBtnRef) & ElementStateFlags.Disabled) == 0, "SaveBtn should re-enable.");
        arena.DispatchEvent(card.SaveBtnRef, EventKind.Click);
        arena.DispatchEvent(card.TagBtnRef, EventKind.Click);
        scheduler.FlushFrame();
        Verify(vm.SaveCount == 1 && vm.LastAppliedTag == "release", "Sync/parameterized RelayCommand execution failed.");

        // 5. Async [RelayCommand] completion + :loading CSS + cancellation
        arena.DispatchEvent(card.SyncBtnRef, EventKind.Click);
        var syncTask1 = vm.SyncAsyncCommand.ExecutionTask;
        scheduler.FlushFrame();
        StyleResolver.ResolveTree(arena, root);
        Verify((arena.GetState(card.SyncBtnRef) & ElementStateFlags.Loading) != 0, "SyncBtn Loading flag not set.");
        Verify(MathF.Abs(arena.GetVisualStyle(card.SyncBtnRef).Opacity - theme.Alias.OpacityLoading) < 0.01f, ":loading CSS opacity not applied.");

        SettleAsyncCommand(vm.SyncAsyncCommand, syncTask1, () => Verify(vm.CompleteActiveSync("AOT OK"), "Failed to complete sync gate."));
        scheduler.FlushFrame();
        Verify((arena.GetState(card.SyncBtnRef) & ElementStateFlags.Loading) == 0, "SyncBtn Loading flag did not clear on completion.");
        Verify(vm.SyncCount == 1 && vm.StatusText == "AOT OK", "Async command completion state mismatch.");

        arena.DispatchEvent(card.SyncBtnRef, EventKind.Click);
        var syncTask2 = vm.SyncAsyncCommand.ExecutionTask;
        scheduler.FlushFrame();
        SettleAsyncCommand(vm.SyncAsyncCommand, syncTask2, () => arena.DispatchEvent(card.CancelBtnRef, EventKind.Click));
        scheduler.FlushFrame();
        Verify((arena.GetState(card.SyncBtnRef) & ElementStateFlags.Loading) == 0, "SyncBtn Loading flag did not clear on cancel.");
        Verify(vm.StatusText == "Cancelled", "Async command cancel status mismatch.");

        // 6. Teardown with zero leaks
        card.Unmount(arena);
        disposables.Dispose();
        Verify(arena.ActiveCount == 1, $"Expected 1 surviving root node after Unmount, got {arena.ActiveCount}.");
        Verify(scheduler.ActiveEffectsCount == 0, $"Expected 0 active effects after Unmount, got {scheduler.ActiveEffectsCount}.");

        return $"MvvmAotSmoke=PASS(Saves={vm.SaveCount},Syncs={vm.SyncCount},Tag={vm.LastAppliedTag})";
    }

    private static void SettleAsyncCommand(IAsyncRelayCommand command, Task? executionTask, Action trigger)
    {
        using var settled = new ManualResetEventSlim(false);
        void OnPropChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(IAsyncRelayCommand.IsRunning) && !command.IsRunning)
            {
                settled.Set();
            }
        }

        command.PropertyChanged += OnPropChanged;
        try
        {
            trigger();
            if (executionTask is not null)
            {
                try
                {
                    Verify(executionTask.Wait(TimeSpan.FromSeconds(5)), "Async command task timed out.");
                }
                catch (AggregateException agg) when (agg.InnerExceptions.All(static ex => ex is OperationCanceledException))
                {
                    // Expected for cancellation smoke path.
                }
            }

            Verify(settled.Wait(TimeSpan.FromSeconds(5)), "Async command IsRunning notification timed out.");
        }
        finally
        {
            command.PropertyChanged -= OnPropChanged;
        }
    }

    private static void Verify(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"[ToolkitMvvmAotSmoke] {message}");
        }
    }
}

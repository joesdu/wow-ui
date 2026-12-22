using System.Globalization;
using System.Runtime.CompilerServices;
using R3;
using WowUI.ArcDesign;
using WowUI.Core;
using WowUI.Demo.R3Arc.ViewModels;
using WowUI.Reactive;
using WowUI.Reactive.R3;
using WowUI.Style;
using DisposableBag = WowUI.Core.DisposableBag;

namespace WowUI.Demo.R3Arc.Components;

/// <summary>
/// Secondary desktop window demonstrating strict per-window <see cref="WowUiR3FrameProvider"/> and
/// <see cref="ReactiveScheduler"/> isolation while sharing an R3 <see cref="Subject{T}"/> bus with the main window.
/// </summary>
public partial class R3SecondaryWindowView
{
    private readonly R3LabViewModel _vm;
    private readonly WowUiR3FrameProvider _frameProvider;
    private Signal<bool>? _tickingSignal;
    private Signal<long>? _frameCountSignal;
    private Signal<int>? _workItemsSignal;
    private Signal<int>? _localTicksSignal;
    private IReadOnlySignal<string>? _lastBusSignal;
    private ActionDisposable? _activeTickSub;
    private int _sentCount;

    public R3SecondaryWindowView(
        ArcConfigProvider config,
        R3LabViewModel viewModel,
        WowUiR3FrameProvider frameProvider)
    {
        Config = config;
        _vm = viewModel;
        _frameProvider = frameProvider;
    }

    public WowUiR3FrameProvider FrameProvider => _frameProvider;

    private bool IsTicking => _tickingSignal?.Value ?? true;
    private string FrameCountText => string.Create(CultureInfo.InvariantCulture, $"#{_frameCountSignal?.Value ?? _frameProvider.GetFrameCount()}");
    private string WorkItemsDeltaText => string.Create(CultureInfo.InvariantCulture, $"{_workItemsSignal?.Value ?? _frameProvider.ActiveWorkItemCount} items");
    private string LocalTicksText => (_localTicksSignal?.Value ?? 0).ToString(CultureInfo.InvariantCulture);
    private string FrameBadgeText => (_workItemsSignal?.Value ?? _frameProvider.ActiveWorkItemCount) > 0
        ? string.Create(CultureInfo.InvariantCulture, $"Frame #{_frameCountSignal?.Value ?? 0} · Active")
        : string.Create(CultureInfo.InvariantCulture, $"Frame #{_frameCountSignal?.Value ?? 0} · Idle");

    private string IsolationDetailText => string.Create(
        CultureInfo.InvariantCulture,
        $"Provider=0x{RuntimeHelpers.GetHashCode(_frameProvider):X} | Scheduler=0x{RuntimeHelpers.GetHashCode(_frameProvider.Scheduler):X}");

    private string LastBusMessageText => $"SharedBus -> {_lastBusSignal?.Value ?? "Listening for main-window events..."}";

    public void SetTicking(bool running)
    {
        if (_tickingSignal is not null) _tickingSignal.Value = running;
    }

    public void BroadcastToMain()
    {
        var n = Interlocked.Increment(ref _sentCount);
        _vm.PublishBusEvent($"[{WindowLabel}] Ping #{n} @ LocalFrame #{_frameProvider.GetFrameCount()}");
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        var scheduler = ReactiveScheduler.Current;
        _tickingSignal = new Signal<bool>(true, scheduler);
        _frameCountSignal = new Signal<long>(_frameProvider.GetFrameCount(), scheduler);
        _workItemsSignal = new Signal<int>(_frameProvider.ActiveWorkItemCount, scheduler);
        _localTicksSignal = new Signal<int>(0, scheduler);

        _lastBusSignal = this.UseObservable(_vm.SharedBus, "Listening for main-window events...", scheduler);

        disposables.Add(new ReactiveEffect(() =>
        {
            var active = _tickingSignal.Value;
            RebuildLocalTick(active, scheduler);
        }, scheduler));

        new ActionDisposable(() =>
        {
            _activeTickSub?.Dispose();
            _activeTickSub = null;
        }).AddTo(this);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private void RebuildLocalTick(bool active, ReactiveScheduler scheduler)
    {
        _activeTickSub?.Dispose();
        _activeTickSub = null;

        if (!active)
        {
            RefreshStats();
            scheduler.PostToFrame(() => scheduler.PostToFrame(RefreshStats));
            return;
        }

        var bag = new DisposableBag();
        _frameProvider.IntervalFrame(5)
            .SubscribeWith(_ =>
            {
                if (_localTicksSignal is not null) _localTicksSignal.Value = _localTicksSignal.Peek() + 1;
                RefreshStats();
            }, ref bag, scheduler);

        _activeTickSub = new ActionDisposable(bag.Dispose);
        RefreshStats();
    }

    private void RefreshStats()
    {
        if (_frameCountSignal is not null) _frameCountSignal.Value = _frameProvider.GetFrameCount();
        if (_workItemsSignal is not null) _workItemsSignal.Value = _frameProvider.ActiveWorkItemCount;
    }
}

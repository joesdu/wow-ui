using System.Globalization;
using R3;
using WowUI.ArcDesign;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Reactive.R3;
using WowUI.Style;
using DisposableBag = WowUI.Core.DisposableBag;

namespace WowUI.Demo.R3Arc.Components;

/// <summary>
/// Dynamically mounted/unmounted child component demonstrating automatic R3 subscription teardown
/// via <see cref="R3SignalBridgeExtensions.UseStreamState{T}"/>, <see cref="WowUiR3Extensions.UseFrameProvider"/>,
/// and <see cref="WowUiR3Extensions.AddTo{T}(T, WowComponent)"/>.
/// </summary>
public partial class R3LiveChildWidget
{
    private R3StreamState<string>? _busState;
    private IReadOnlySignal<int>? _heartbeatCount;

    private string LatestBusMessage => _busState is { HasValue.Value: true }
        ? _busState.Value.Value
        : "Waiting for bus broadcast...";

    private string BusEmissionCountText => _busState is not null
        ? _busState.EmissionCount.Value.ToString(CultureInfo.InvariantCulture)
        : "0";

    private string HeartbeatCountText => _heartbeatCount is not null
        ? _heartbeatCount.Value.ToString(CultureInfo.InvariantCulture)
        : "0";

    private string? LastErrorText => _busState?.LastError.Value?.Message;

    private string StatusBadgeText => _busState?.LastError.Value is not null
        ? "Recovered (Alive)"
        : "Subscribed · Active";

    private ArcStatus StatusBadgeTone => _busState?.LastError.Value is not null
        ? ArcStatus.Warning
        : ArcStatus.Success;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);

        // 1. Subscribe to the shared R3 bus with full error/completion state tracking via UseStreamState.
        if (SharedBus is { } bus)
        {
            _busState = this.UseStreamState(bus, "Waiting...");
        }

        // 2. Attach a frame-driven heartbeat via the window's ambient WowUiR3FrameProvider (zero ThreadPool).
        var frameProvider = this.UseFrameProvider();
        _heartbeatCount = this.UseObservable(
            frameProvider.IntervalFrame(12).Scan(0, static (acc, _) => acc + 1),
            initialValue: 0);

        // 3. Notify parent of exact active-subscription count so the UI proves 1 -> 0 on unmount.
        var notify = OnActiveCountChanged;
        notify?.Invoke(1);
        new ActionDisposable(() =>
        {
            _busState = null;
            _heartbeatCount = null;
            notify?.Invoke(0);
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
}

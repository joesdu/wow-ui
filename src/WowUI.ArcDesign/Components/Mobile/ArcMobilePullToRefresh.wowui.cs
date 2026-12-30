using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Lifecycle state of <see cref="ArcMobilePullToRefresh"/>.</summary>
public enum ArcMobilePullState : byte
{
    Idle = 0,
    Pulling = 1,
    Refreshing = 2,
    Done = 3
}

/// <summary>
/// Mobile pull-to-refresh wrapper (<c>ArcMobilePullToRefresh.wowui</c> + <c>ArcMobilePullToRefresh.wowui.cs</c>)
/// with damped downward pull gesture, threshold detection, spinning refresh header, and programmatic
/// <see cref="TriggerRefresh"/> / <see cref="CompleteRefresh"/> lifecycle methods.
/// </summary>
public partial class ArcMobilePullToRefresh
{
    private const float PullDamping = 0.5f;
    private const float MaxPullMultiplier = 2.0f;

    private NodeId _bodyNode = NodeId.None;
    private bool _pulling;
    private int _capturedPointerId = -1;
    private float _pullStartY;

    /// <summary>Status label displayed once the pull distance exceeds <see cref="ThresholdPx"/>.</summary>
    public string ReleaseLabel { get; set; } = "Release to refresh";

    /// <summary>Status label displayed after <see cref="CompleteRefresh"/> transitions into <see cref="ArcMobilePullState.Done"/>.</summary>
    public string DoneLabel { get; set; } = "Updated";

    private float EffectiveThreshold => float.IsFinite(ThresholdPx) && ThresholdPx > 0f ? ThresholdPx : 56f;

    private bool IsPastThreshold => PullDistancePx >= EffectiveThreshold;

    private bool ShowHeader => State != ArcMobilePullState.Idle || PullDistancePx > 0f;

    private float HeaderHeightPx => State switch
    {
        ArcMobilePullState.Refreshing => MathF.Max(44f, EffectiveThreshold * 0.85f),
        ArcMobilePullState.Done => 40f,
        ArcMobilePullState.Pulling => Math.Clamp(PullDistancePx, 28f, EffectiveThreshold * 1.5f),
        _ => MathF.Max(0f, PullDistancePx)
    };

    private string StatusText => State switch
    {
        ArcMobilePullState.Refreshing => !string.IsNullOrEmpty(RefreshingLabel) ? RefreshingLabel : "Refreshing...",
        ArcMobilePullState.Done => !string.IsNullOrEmpty(DoneLabel) ? DoneLabel : "Updated",
        ArcMobilePullState.Pulling when IsPastThreshold => !string.IsNullOrEmpty(ReleaseLabel) ? ReleaseLabel : PullLabel,
        _ => !string.IsNullOrEmpty(PullLabel) ? PullLabel : "Pull to refresh"
    };

    /// <summary>Enters <see cref="ArcMobilePullState.Refreshing"/> and invokes <see cref="OnRefresh"/>.</summary>
    public void TriggerRefresh()
    {
        _pulling = false;
        State = ArcMobilePullState.Refreshing;
        PullDistancePx = EffectiveThreshold;
        OnRefresh?.Invoke();
    }

    /// <summary>Completes an active refresh cycle and transitions to <see cref="ArcMobilePullState.Done"/>.</summary>
    public void CompleteRefresh()
    {
        _pulling = false;
        State = ArcMobilePullState.Done;
        PullDistancePx = 0f;
    }

    /// <summary>Resets pull-to-refresh back to <see cref="ArcMobilePullState.Idle"/>.</summary>
    public void Reset()
    {
        _pulling = false;
        State = ArcMobilePullState.Idle;
        PullDistancePx = 0f;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = State;
            _ = PullDistancePx;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcMobileToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Pull to refresh",
            value: State.ToString(),
            helpText: StatusText,
            isEnabled: true);
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (evt.PointerButton != 0 || State == ArcMobilePullState.Refreshing) return;
        _pulling = true;
        _pullStartY = evt.PointerY;
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        if (!_pulling || State == ArcMobilePullState.Refreshing) return;
        var deltaY = evt.PointerY - _pullStartY;
        if (deltaY <= 0f)
        {
            PullDistancePx = 0f;
            if (State == ArcMobilePullState.Pulling)
            {
                State = ArcMobilePullState.Idle;
            }
            return;
        }

        if (_capturedPointerId < 0 && deltaY >= 4f && MountedArena is { } arena && !_bodyNode.IsNone && arena.IsAlive(_bodyNode))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(_bodyNode, evt.PointerId);
        }

        var damped = MathF.Min(deltaY * PullDamping, EffectiveThreshold * MaxPullMultiplier);
        PullDistancePx = damped;
        State = ArcMobilePullState.Pulling;
    }

    private void HandlePointerUp(RoutedEvent _)
    {
        if (!_pulling) return;
        // Leave the pulling state first: releasing capture synchronously raises LostPointerCapture, which would reset PullDistancePx.
        _pulling = false;
        ReleasePullCapture();

        if (PullDistancePx >= EffectiveThreshold)
        {
            TriggerRefresh();
        }
        else
        {
            Reset();
        }
    }

    private void HandlePointerCancel()
    {
        var wasPulling = _pulling;
        _pulling = false;
        ReleasePullCapture();
        if (!wasPulling) return;
        Reset();
    }

    private void ReleasePullCapture()
    {
        var pointerId = _capturedPointerId;
        _capturedPointerId = -1;
        if (pointerId >= 0 && MountedArena is { } arena && !_bodyNode.IsNone && arena.IsAlive(_bodyNode))
        {
            arena.ReleasePointerCapture(_bodyNode, pointerId);
        }
    }
}

using System.Globalization;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Press-and-hold confirmation button (<c>ArcHoldToConfirm.wowui</c> + <c>ArcHoldToConfirm.wowui.cs</c>)
/// featuring an animated progress fill overlay, pointer &amp; keyboard hold interaction, danger styling,
/// and a controllable <see cref="TimeProvider"/> for deterministic zero-wait testing.
/// </summary>
public partial class ArcHoldToConfirm
{
    private readonly ArcScopedState<float> _progress = new(0f);
    private readonly ArcScopedState<bool> _isHolding = new(false);
    private readonly ArcScopedState<bool> _isConfirmed = new(false);

    private TimeProvider _timeProvider = TimeProvider.System;
    private ReactiveScheduler? _mountedScheduler;
    private ITimer? _holdTimer;
    private NodeId _fillNode = NodeId.None;
    private long _holdStartTimestamp;
    private bool _mounted;

    /// <summary>Controllable clock driving hold duration timing.</summary>
    public TimeProvider TimeProvider
    {
        get => _timeProvider;
        set => _timeProvider = value ?? TimeProvider.System;
    }

    /// <summary>Normalized hold completion progress in <c>[0, 1]</c>.</summary>
    public float Progress => _progress.Value;

    /// <summary>True while the pointer or activation key is actively held down.</summary>
    public bool IsHolding => _isHolding.Value;

    /// <summary>True once the hold duration has completed and <see cref="OnConfirmed"/> fired.</summary>
    public bool IsConfirmed => _isConfirmed.Value;

    /// <summary>Current visible button label reflecting idle, holding, or confirmed state.</summary>
    public string ActiveLabel => _isConfirmed.Value
        ? ConfirmedLabel
        : (_isHolding.Value ? HoldingLabel : Label);

    private ArcIconName ActiveIcon => _isConfirmed.Value
        ? ArcIconName.Check
        : (Danger ? ArcIconName.TriangleAlert : ArcIconName.ShieldCheck);

    /// <summary>Starts a press-and-hold confirmation gesture.</summary>
    public void BeginHold()
    {
        if (Disabled || _isConfirmed.Peek() || _isHolding.Peek()) return;

        _holdStartTimestamp = _timeProvider.GetTimestamp();
        _isHolding.Value = true;
        _progress.Value = 0f;

        if (HoldDurationMs <= 0)
        {
            CompleteHold();
            return;
        }

        if (_mounted)
        {
            StartHoldTimer();
        }
    }

    /// <summary>Cancels an in-progress hold gesture before completion and resets <see cref="Progress"/> to <c>0</c>.</summary>
    public void CancelHold()
    {
        StopHoldTimer();
        if (!_isHolding.Peek()) return;

        _isHolding.Value = false;
        if (!_isConfirmed.Peek())
        {
            _progress.Value = 0f;
        }
    }

    /// <summary>Evaluates elapsed hold time against <see cref="TimeProvider"/> and completes if <see cref="HoldDurationMs"/> has elapsed.</summary>
    public float AdvanceHold()
    {
        if (_isConfirmed.Peek()) return 1f;
        if (!_isHolding.Peek()) return 0f;

        var durationMs = Math.Max(1, HoldDurationMs);
        var elapsedMs = _timeProvider.GetElapsedTime(_holdStartTimestamp).TotalMilliseconds;
        var ratio = (float)Math.Clamp(elapsedMs / durationMs, 0.0, 1.0);
        if (ratio >= 1f)
        {
            CompleteHold();
            return 1f;
        }

        _progress.Value = ratio;
        return ratio;
    }

    /// <summary>Resets confirmed and holding states back to idle (<c>Progress = 0</c>).</summary>
    public void Reset()
    {
        StopHoldTimer();
        _isHolding.Value = false;
        _isConfirmed.Value = false;
        _progress.Value = 0f;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _progress.Attach(ref disposables);
        _isHolding.Attach(ref disposables);
        _isConfirmed.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        _mountedScheduler = scheduler;
        _mounted = true;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = _progress.Value;
            _ = _isHolding.Value;
            _ = _isConfirmed.Value;
            _ = Danger;
            _ = Disabled;
            _ = Label;
            _ = HoldingLabel;
            _ = ConfirmedLabel;
            SyncFillWidth(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            _mounted = false;
            StopHoldTimer();
            _mountedScheduler = null;
            _fillNode = NodeId.None;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        SyncFillWidth(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var pct = MathF.Round(_progress.Peek() * 100f);
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Button,
            name: ActiveLabel,
            value: string.Create(CultureInfo.InvariantCulture, $"{pct:0}%"),
            isEnabled: !Disabled,
            isFocusable: !Disabled);
    }

    private void CompleteHold()
    {
        StopHoldTimer();
        _progress.Value = 1f;
        _isHolding.Value = false;
        _isConfirmed.Value = true;
        OnConfirmed?.Invoke();
    }

    private void StartHoldTimer()
    {
        if (_holdTimer is not null) return;
        var interval = TimeSpan.FromMilliseconds(16);
        _holdTimer = _timeProvider.CreateTimer(
            static state =>
            {
                var self = (ArcHoldToConfirm)state!;
                if (!self._isHolding.Peek() || self._isConfirmed.Peek()) return;
                if (self._mountedScheduler is { } sched)
                {
                    sched.PostToFrame(() =>
                    {
                        if (self._isHolding.Peek() && !self._isConfirmed.Peek())
                        {
                            _ = self.AdvanceHold();
                        }
                    });
                }
                else
                {
                    _ = self.AdvanceHold();
                }
            },
            this,
            interval,
            interval);
    }

    private void StopHoldTimer()
    {
        _holdTimer?.Dispose();
        _holdTimer = null;
    }

    private void SyncFillWidth(NodeArena arena)
    {
        if (_fillNode.IsNone || !arena.IsAlive(_fillNode)) return;
        var pct = Math.Clamp(_progress.Peek(), 0f, 1f) * 100f;
        LayoutStyleTable.Edit(arena, _fillNode).Width = LayoutLength.Percent(pct);
        arena.MarkDirty(_fillNode, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (Disabled || evt.PointerButton != 0) return;
        BeginHold();
    }

    private void HandlePointerUp() => CancelHold();

    private void HandlePointerCancel() => CancelHold();

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Space || key == VirtualKey.Enter)
        {
            evt.PreventDefault();
            BeginHold();
        }
    }

    private void HandleKeyUp(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Space || key == VirtualKey.Enter)
        {
            CancelHold();
        }
    }
}

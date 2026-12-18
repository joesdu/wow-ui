using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Action toast with live countdown bar and Undo callback (<c>ArcUndoToast.wowui</c> + <c>ArcUndoToast.wowui.cs</c>),
/// driven by a controllable <see cref="System.TimeProvider"/> for deterministic zero-wait expiry testing.
/// </summary>
public partial class ArcUndoToast
{
    private const int TickIntervalMs = 50;

    private ReactiveScheduler? _mountedScheduler;
    private ITimer? _countdownTimer;
    private long _lastTickTimestamp;
    private bool _mounted;

    /// <summary>Normalized remaining countdown fraction clamped to <c>[0, 1]</c>.</summary>
    public float RemainingRatio
    {
        get
        {
            var dur = Math.Max(1, DurationMs);
            var rem = Math.Clamp(RemainingMs, 0, dur);
            return (float)rem / dur;
        }
    }

    private CssLength BarWidthLength => CssLength.Percent(RemainingRatio * 100f);

    private global::System.TimeProvider EffectiveTimeProvider => TimeProvider ?? global::System.TimeProvider.System;

    /// <summary>Executes the undo action, cancels countdown, hides the toast, and invokes <see cref="OnUndo"/>.</summary>
    public void TriggerUndo()
    {
        if (!Visible) return;
        StopTimer();
        Visible = false;
        OnUndo?.Invoke();
    }

    /// <summary>Dismisses the toast without firing <see cref="OnUndo"/> or <see cref="OnExpire"/>.</summary>
    public void Dismiss()
    {
        StopTimer();
        Visible = false;
    }

    /// <summary>Shows the toast and resets <see cref="RemainingMs"/> to <see cref="DurationMs"/>.</summary>
    public void Show(string? message = null)
    {
        if (message is not null)
        {
            Message = message;
        }
        RemainingMs = Math.Max(0, DurationMs);
        Visible = true;
        if (_mounted)
        {
            SyncTimer();
        }
    }

    /// <summary>Deterministically decrements <see cref="RemainingMs"/> by <paramref name="deltaMs"/> milliseconds and expires when reaching <c>0</c>.</summary>
    public void Tick(int deltaMs)
    {
        if (!Visible || deltaMs <= 0) return;

        var next = Math.Max(0, RemainingMs - deltaMs);
        RemainingMs = next;
        if (next <= 0)
        {
            ExpireNow();
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        _mountedScheduler = scheduler;
        _mounted = true;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Visible;
            _ = DurationMs;
            _ = TimeProvider;
            SyncTimer();
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = RemainingMs;
            _ = DurationMs;
            _ = Visible;
            _ = Message;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            _mounted = false;
            StopTimer();
            _mountedScheduler = null;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcSpecialToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var remVal = string.Create(CultureInfo.InvariantCulture, $"{Math.Max(0, RemainingMs)}ms");
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: string.IsNullOrEmpty(Message) ? "Undo Toast" : Message,
            value: Visible ? remVal : "Hidden",
            isEnabled: Visible);
    }

    private void SyncTimer()
    {
        StopTimer();
        if (!_mounted || !Visible || DurationMs <= 0 || RemainingMs <= 0) return;

        var clock = EffectiveTimeProvider;
        _lastTickTimestamp = clock.GetTimestamp();
        var period = TimeSpan.FromMilliseconds(TickIntervalMs);
        _countdownTimer = clock.CreateTimer(
            static state =>
            {
                var self = (ArcUndoToast)state!;
                if (!self.Visible) return;
                if (self._mountedScheduler is { } sched && !sched.CheckAccess())
                {
                    sched.PostToFrame(self.AdvanceFromClock);
                }
                else
                {
                    self.AdvanceFromClock();
                }
            },
            this,
            period,
            period);
    }

    private void AdvanceFromClock()
    {
        if (!Visible) return;
        var clock = EffectiveTimeProvider;
        var now = clock.GetTimestamp();
        var elapsedMs = (int)Math.Round(clock.GetElapsedTime(_lastTickTimestamp, now).TotalMilliseconds);
        if (elapsedMs <= 0)
        {
            elapsedMs = TickIntervalMs;
        }
        _lastTickTimestamp = now;
        Tick(elapsedMs);
    }

    private void ExpireNow()
    {
        StopTimer();
        RemainingMs = 0;
        Visible = false;
        OnExpire?.Invoke();
    }

    private void StopTimer()
    {
        _countdownTimer?.Dispose();
        _countdownTimer = null;
    }
}

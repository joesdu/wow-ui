using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Controllable <see cref="System.TimeProvider"/>-driven animated KPI numeric counter
/// (<c>ArcAnimatedCounter.wowui</c> + <c>ArcAnimatedCounter.wowui.cs</c>) with cubic ease-out interpolation
/// and a synchronized native GPU vector progress bar.
/// </summary>
public partial class ArcAnimatedCounter
{
    private const float BarWidth = 96f;
    private const float BarHeight = 4f;

    private readonly ArcScopedState<double> _currentValue = new(0.0);
    private readonly ArcScopedState<double> _progress = new(1.0);
    private readonly ArcChartHoverTooltipHost _tooltip = new();
    private NodeId _accentPathNode = NodeId.None;
    private ReactiveScheduler? _mountedScheduler;
    private ITimer? _tickTimer;
    private double _animStartValue;
    private double _animTargetValue;
    private long _animStartTimestamp;
    private bool _animating;
    private bool _hasTargetInitialized;

    /// <summary>Current interpolated numeric value.</summary>
    public double CurrentValue => _currentValue.Value;

    /// <summary>Formatted numeric string without prefix/suffix.</summary>
    public string FormattedNumber
    {
        get
        {
            var fmt = string.IsNullOrWhiteSpace(Format) ? "N0" : Format;
            var v = ArcChartVectorHelper.Sanitize(_currentValue.Value);
            return v.ToString(fmt, CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Full formatted KPI string including <see cref="Prefix"/> and <see cref="Suffix"/>.</summary>
    public string FormattedText => $"{Prefix}{FormattedNumber}{Suffix}";

    /// <summary>Mounted GPU vector accent bar node.</summary>
    public NodeId AccentPathNode => _accentPathNode;

    /// <summary>Active floating hover tooltip payload, or <see langword="null"/> when hidden.</summary>
    public ArcChartTooltipInfo? HoveredTooltip => _tooltip.Current;

    private TimeProvider EffectiveTimeProvider => TimeProvider ?? global::System.TimeProvider.System;

    /// <summary>Advances the animation deterministically against <see cref="TimeProvider"/> and returns the updated value.</summary>
    public double Step()
    {
        if (!_animating)
        {
            return _currentValue.Peek();
        }

        var duration = Math.Max(0, DurationMs);
        if (duration <= 0 || !CurrentTheme.Alias.Map.Seed.Motion)
        {
            CompleteAnimation();
            return _currentValue.Peek();
        }

        var elapsedMs = EffectiveTimeProvider.GetElapsedTime(_animStartTimestamp).TotalMilliseconds;
        var linear = Math.Clamp(elapsedMs / duration, 0.0, 1.0);
        if (linear >= 1.0)
        {
            CompleteAnimation();
            return _currentValue.Peek();
        }

        // Cubic ease-out
        var inv = 1.0 - linear;
        var eased = 1.0 - inv * inv * inv;
        var next = _animStartValue + (_animTargetValue - _animStartValue) * eased;
        _currentValue.Value = next;
        _progress.Value = eased;
        if (MountedArena is { } arena)
        {
            SyncAccentBar(arena);
        }
        return next;
    }

    /// <summary>Replays the counter transition from <see cref="FromValue"/> to <see cref="Value"/>.</summary>
    public void Replay()
    {
        StartTransition(ArcChartVectorHelper.Sanitize(FromValue), ArcChartVectorHelper.Sanitize(Value));
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        var from = ArcChartVectorHelper.Sanitize(FromValue);
        var target = ArcChartVectorHelper.Sanitize(Value);
        _animStartValue = from;
        _animTargetValue = target;
        _hasTargetInitialized = true;

        var shouldAnimate = DurationMs > 0 && Math.Abs(target - from) > 1e-9 && CurrentTheme.Alias.Map.Seed.Motion;
        _currentValue.Value = shouldAnimate ? from : target;
        _progress.Value = shouldAnimate ? 0.0 : 1.0;
        _currentValue.Attach(ref disposables);
        _progress.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var barNode = _accentPathNode;
        var scheduler = ReactiveScheduler.Current;
        _mountedScheduler = scheduler;

        if (DurationMs > 0 && Math.Abs(_animTargetValue - _animStartValue) > 1e-9 && CurrentTheme.Alias.Map.Seed.Motion)
        {
            StartTransition(_animStartValue, _animTargetValue);
        }
        else
        {
            SyncAccentBar(arena);
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            var nextTarget = ArcChartVectorHelper.Sanitize(Value);
            _ = FromValue;
            _ = DurationMs;
            if (_hasTargetInitialized && Math.Abs(nextTarget - _animTargetValue) > 1e-9)
            {
                var startVal = _currentValue.Peek();
                StartTransition(startVal, nextTarget);
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = _currentValue.Value;
            _ = _progress.Value;
            _ = Prefix;
            _ = Suffix;
            _ = Format;
            SyncAccentBar(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncAccentBar(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            _tooltip.Dispose();
            StopTimer();
            _mountedScheduler = null;
            if (!barNode.IsNone && arena.IsAlive(barNode))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, barNode);
            }
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcChartToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        SyncAccentBar(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Text, name: "Animated counter", value: FormattedText);
    }

    private ArcChartToken ResolveCurrentChartToken()
    {
        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        return ArcChartToken.FromTheme(in theme, cfg, out _);
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || RootNode.IsNone || !arena.IsAlive(RootNode)) return;
        var token = ResolveCurrentChartToken();
        var exact = ArcChartVectorHelper.Sanitize(Value).ToString("G10", CultureInfo.InvariantCulture);
        var info = new ArcChartTooltipInfo(
            Title: FormattedText,
            Subtitle: "Click to replay",
            Items: [new ArcChartTooltipItem("Target", $"{Prefix}{exact}{Suffix}", token.Accent)],
            ViewportX: evt.PointerX,
            ViewportY: evt.PointerY);
        _tooltip.Show(arena, RootNode, in token, info);
    }

    private void HandlePointerLeave() => _tooltip.Hide();

    private void StartTransition(double startVal, double targetVal)
    {
        StopTimer();
        _animStartValue = startVal;
        _animTargetValue = targetVal;
        _animStartTimestamp = EffectiveTimeProvider.GetTimestamp();

        if (DurationMs <= 0 || Math.Abs(targetVal - startVal) <= 1e-9 || !CurrentTheme.Alias.Map.Seed.Motion)
        {
            CompleteAnimation();
            return;
        }

        _animating = true;
        _currentValue.Value = startVal;
        _progress.Value = 0.0;

        var interval = TimeSpan.FromMilliseconds(16);
        _tickTimer = EffectiveTimeProvider.CreateTimer(
            static state =>
            {
                var self = (ArcAnimatedCounter)state!;
                if (!self._animating) return;
                if (self._mountedScheduler is { } sched)
                {
                    sched.PostToFrame(() => { if (self._animating) _ = self.Step(); });
                }
                else
                {
                    _ = self.Step();
                }
            },
            this,
            interval,
            interval);
    }

    private void CompleteAnimation()
    {
        _animating = false;
        StopTimer();
        _currentValue.Value = _animTargetValue;
        _progress.Value = 1.0;
        if (MountedArena is { } arena)
        {
            SyncAccentBar(arena);
        }
    }

    private void StopTimer()
    {
        _tickTimer?.Dispose();
        _tickTimer = null;
    }

    private void SyncAccentBar(NodeArena arena)
    {
        if (_accentPathNode.IsNone || !arena.IsAlive(_accentPathNode)) return;

        var token = ResolveCurrentChartToken();
        var trackBuilder = new VectorPathBuilder(10);
        ArcChartVectorHelper.AppendRoundedRect(trackBuilder, 0f, 0f, BarWidth, BarHeight, BarHeight * 0.5f);

        var fillW = Math.Clamp((float)_progress.Peek(), 0.04f, 1f) * BarWidth;
        var fillBuilder = new VectorPathBuilder(10);
        ArcChartVectorHelper.AppendRoundedRect(fillBuilder, 0f, 0f, fillW, BarHeight, BarHeight * 0.5f);

        var spec = new NodeVectorPathSpec(
            ArcChartVectorHelper.CreateFillLayer(trackBuilder.Build(), BarWidth, BarHeight, token.Track, opacity: 0.55f),
            ArcChartVectorHelper.CreateFillLayer(fillBuilder.Build(), BarWidth, BarHeight, token.Accent));

        VectorPathTable.For(arena).Set(arena, _accentPathNode, spec);
    }
}

using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Live, controllable countdown timer (<c>ArcCountdown.wowui</c> + <c>ArcCountdown.wowui.cs</c>)
/// powered by an injectable <see cref="TimeProvider"/> with <see cref="Start"/>, <see cref="Pause"/>,
/// <see cref="Reset"/>, and deterministic <see cref="Refresh"/> without real-time waits.
/// </summary>
public partial class ArcCountdown
{
    private readonly ArcScopedState<TimeSpan> _currentRemaining = new(TimeSpan.Zero);
    private readonly ArcScopedState<bool> _isRunning = new(true);
    private readonly ArcScopedState<bool> _isFinished = new(false);

    private TimeProvider _timeProvider = TimeProvider.System;
    private ReactiveScheduler? _mountedScheduler;
    private ITimer? _tickTimer;
    private TimeSpan _baseRemaining = TimeSpan.Zero;
    private long _anchorTimestamp;
    private bool _mounted;

    /// <summary>Controllable clock driving elapsed countdown time and timer callbacks.</summary>
    public TimeProvider TimeProvider
    {
        get => _timeProvider;
        set => _timeProvider = value ?? TimeProvider.System;
    }

    /// <summary>When true, registers a 1-second periodic timer via <see cref="TimeProvider"/> while running.</summary>
    public bool AutoTick { get; set; } = true;

    /// <summary>Current remaining countdown duration.</summary>
    public TimeSpan CurrentRemaining => _currentRemaining.Value;

    /// <summary>True while the countdown is actively ticking.</summary>
    public bool IsRunning => _isRunning.Value;

    /// <summary>True once the countdown has reached zero.</summary>
    public bool IsFinished => _isFinished.Value;

    /// <summary>Formatted countdown display string (<c>DD:HH:mm:ss</c> or <c>HH:mm:ss</c>).</summary>
    public string FormattedDisplay => ShowDaysSegment
        ? $"{DaysText}:{HoursText}:{MinutesText}:{SecondsText}"
        : $"{HoursText}:{MinutesText}:{SecondsText}";

    private bool ShowDaysSegment => ShowDays || ClampRemaining(_currentRemaining.Value).Days > 0;

    private string DaysText => ClampRemaining(_currentRemaining.Value).Days.ToString("00", CultureInfo.InvariantCulture);

    private string HoursText
    {
        get
        {
            var r = ClampRemaining(_currentRemaining.Value);
            var hours = ShowDaysSegment ? r.Hours : (int)r.TotalHours;
            return hours.ToString("00", CultureInfo.InvariantCulture);
        }
    }

    private string MinutesText => ClampRemaining(_currentRemaining.Value).Minutes.ToString("00", CultureInfo.InvariantCulture);
    private string SecondsText => ClampRemaining(_currentRemaining.Value).Seconds.ToString("00", CultureInfo.InvariantCulture);

    /// <summary>Starts or resumes ticking from the current remaining duration.</summary>
    public void Start()
    {
        if (_isFinished.Peek()) return;
        _baseRemaining = ClampRemaining(_currentRemaining.Peek());
        _anchorTimestamp = _timeProvider.GetTimestamp();
        _isRunning.Value = true;
        Running = true;
        if (_mounted && AutoTick)
        {
            EnsureTimer();
        }
    }

    /// <summary>Pauses the countdown, preserving the current remaining duration.</summary>
    public void Pause()
    {
        if (_isRunning.Peek())
        {
            var snapshot = ComputeLiveRemaining();
            _baseRemaining = snapshot;
            _currentRemaining.Value = snapshot;
        }
        StopTimer();
        _isRunning.Value = false;
        Running = false;
    }

    /// <summary>Resets the countdown to <paramref name="duration"/> (or the configured <see cref="TargetUtc"/> / <see cref="Remaining"/>).</summary>
    public void Reset(TimeSpan? duration = null)
    {
        StopTimer();
        var next = duration.HasValue ? ClampRemaining(duration.Value) : ComputeInitialRemaining();
        _baseRemaining = next;
        _anchorTimestamp = _timeProvider.GetTimestamp();
        var finished = next <= TimeSpan.Zero;
        _isFinished.Value = finished;
        _currentRemaining.Value = next;
        _isRunning.Value = Running && !finished;
        if (_mounted && AutoTick && _isRunning.Peek())
        {
            EnsureTimer();
        }
    }

    /// <summary>Evaluates current elapsed time against <see cref="TimeProvider"/> and triggers <see cref="OnFinished"/> upon reaching zero.</summary>
    public TimeSpan Refresh()
    {
        if (_isFinished.Peek())
        {
            return TimeSpan.Zero;
        }

        if (!_isRunning.Peek())
        {
            return ClampRemaining(_currentRemaining.Peek());
        }

        var next = ComputeLiveRemaining();
        if (next <= TimeSpan.Zero)
        {
            _baseRemaining = TimeSpan.Zero;
            _currentRemaining.Value = TimeSpan.Zero;
            _isRunning.Value = false;
            _isFinished.Value = true;
            StopTimer();
            OnFinished?.Invoke();
            return TimeSpan.Zero;
        }

        _currentRemaining.Value = next;
        return next;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        var initial = ComputeInitialRemaining();
        var finished = initial <= TimeSpan.Zero;
        _baseRemaining = initial;
        _anchorTimestamp = _timeProvider.GetTimestamp();
        _currentRemaining.Value = initial;
        _isFinished.Value = finished;
        _isRunning.Value = Running && !finished;

        _currentRemaining.Attach(ref disposables);
        _isRunning.Attach(ref disposables);
        _isFinished.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        _mountedScheduler = scheduler;
        _mounted = true;

        if (AutoTick && _isRunning.Peek() && !_isFinished.Peek())
        {
            EnsureTimer();
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            var desiredRunning = Running;
            if (desiredRunning && !_isRunning.Peek() && !_isFinished.Peek())
            {
                _baseRemaining = ClampRemaining(_currentRemaining.Peek());
                _anchorTimestamp = _timeProvider.GetTimestamp();
                _isRunning.Value = true;
                if (AutoTick) EnsureTimer();
            }
            else if (!desiredRunning && _isRunning.Peek())
            {
                _baseRemaining = ComputeLiveRemaining();
                _currentRemaining.Value = _baseRemaining;
                _isRunning.Value = false;
                StopTimer();
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = _currentRemaining.Value;
            _ = Label;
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
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcProgressToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Text,
            name: !string.IsNullOrEmpty(Label) ? Label : "Countdown",
            value: FormattedDisplay);
    }

    private TimeSpan ComputeInitialRemaining()
    {
        if (TargetUtc.HasValue)
        {
            return ClampRemaining(TargetUtc.Value - _timeProvider.GetUtcNow());
        }
        return ClampRemaining(Remaining ?? TimeSpan.Zero);
    }

    private TimeSpan ComputeLiveRemaining()
    {
        if (TargetUtc.HasValue)
        {
            return ClampRemaining(TargetUtc.Value - _timeProvider.GetUtcNow());
        }
        var elapsed = _timeProvider.GetElapsedTime(_anchorTimestamp);
        return ClampRemaining(_baseRemaining - elapsed);
    }

    private void EnsureTimer()
    {
        if (_tickTimer is not null) return;
        var interval = TimeSpan.FromSeconds(1);
        _tickTimer = _timeProvider.CreateTimer(
            static state =>
            {
                var self = (ArcCountdown)state!;
                if (self._isFinished.Peek() || !self._isRunning.Peek()) return;
                if (self._mountedScheduler is { } sched)
                {
                    sched.PostToFrame(() =>
                    {
                        if (!self._isFinished.Peek() && self._isRunning.Peek())
                        {
                            _ = self.Refresh();
                        }
                    });
                }
                else
                {
                    _ = self.Refresh();
                }
            },
            this,
            interval,
            interval);
    }

    private void StopTimer()
    {
        _tickTimer?.Dispose();
        _tickTimer = null;
    }

    private static TimeSpan ClampRemaining(TimeSpan value)
        => value > TimeSpan.Zero ? value : TimeSpan.Zero;
}

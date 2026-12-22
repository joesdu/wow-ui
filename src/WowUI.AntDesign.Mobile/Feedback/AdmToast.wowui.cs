using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Built-in semantic icon variants for <see cref="AdmToast"/>.</summary>
public enum AdmToastIcon : byte
{
    /// <summary>Text-only toast.</summary>
    None = 0,

    /// <summary>Success checkmark icon.</summary>
    Success = 1,

    /// <summary>Failure cross icon.</summary>
    Fail = 2,

    /// <summary>Loading indicator icon.</summary>
    Loading = 3
}

/// <summary>Vertical viewport placement for <see cref="AdmToast"/>.</summary>
public enum AdmToastPosition : byte
{
    /// <summary>Centered in the viewport.</summary>
    Center = 0,

    /// <summary>Anchored near the top of the viewport.</summary>
    Top = 1,

    /// <summary>Anchored near the bottom of the viewport.</summary>
    Bottom = 2
}

/// <summary>Immutable state snapshot representing an active toast message inside <see cref="AdmToastHost"/>.</summary>
public readonly record struct AdmToastOptions(
    string Content,
    AdmToastIcon Icon = AdmToastIcon.None,
    AdmToastPosition Position = AdmToastPosition.Center,
    int Duration = 2000,
    Action? OnClose = null);

/// <summary>
/// Ant Design Mobile v5 Toast lightweight HUD notification (C+D <c>@component</c>) with deterministic
/// controllable <see cref="System.TimeProvider"/> auto-dismiss timer (zero wall-clock test flakiness).
/// </summary>
public partial class AdmToast
{
    private ITimer? _autoCloseTimer;
    private int _armedDurationMs;
    private ReactiveScheduler? _scheduler;

    /// <summary>Controllable clock used for <see cref="Duration"/> auto-dismiss timers (defaults to <see cref="TimeProvider.System"/>).</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <inheritdoc />
    public override ComponentStyleKey EffectiveStyleKey => StyleKey;

    private AdmIconName ResolveIconName() => Icon switch
    {
        AdmToastIcon.Success => AdmIconName.CheckOutline,
        AdmToastIcon.Fail => AdmIconName.CloseOutline,
        AdmToastIcon.Loading => AdmIconName.RedoOutline,
        _ => AdmIconName.InformationCircleFill
    };

    /// <summary>Displays the toast with the specified message, icon, position, and auto-dismiss duration (ms; <c>&lt;= 0</c> stays open until cleared).</summary>
    public void Show(
        string content,
        AdmToastIcon icon = AdmToastIcon.None,
        AdmToastPosition position = AdmToastPosition.Center,
        int duration = 2000)
    {
        CancelTimer();
        Content = content ?? string.Empty;
        Icon = icon;
        Position = position;
        Duration = duration;
        Visible = true;

        if (duration > 0)
        {
            ArmAutoCloseTimer(duration);
        }
    }

    private void ArmAutoCloseTimer(int durationMs)
    {
        CancelTimer();
        _armedDurationMs = durationMs;
        _autoCloseTimer = TimeProvider.CreateTimer(
            static state => ((AdmToast)state!).OnAutoCloseTimerElapsed(),
            this,
            TimeSpan.FromMilliseconds(durationMs),
            Timeout.InfiniteTimeSpan);
    }

    private void OnAutoCloseTimerElapsed()
    {
        var scheduler = _scheduler;
        if (scheduler is not null && !scheduler.CheckAccess())
        {
            scheduler.PostToFrame(Clear);
            return;
        }

        Clear();
    }

    /// <summary>Dismisses the toast immediately, cancels any active timer, and invokes <see cref="OnClose"/>.</summary>
    public void Clear()
    {
        CancelTimer();
        if (!Visible)
        {
            return;
        }

        Visible = false;
        OnClose?.Invoke();
    }

    private void CancelTimer()
    {
        _armedDurationMs = 0;
        var timer = Interlocked.Exchange(ref _autoCloseTimer, null);
        timer?.Dispose();
    }

    /// <inheritdoc />
    public override void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = ResolveThemeToken(in theme, out var patchHash);
        var sheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        if (sheet is not null)
        {
            ActiveStyleSheet = sheet;
            var root = ActiveRootNode;
            if (!root.IsNone && arena.IsAlive(root))
            {
                StyleResolver.ResolveTree(arena, root);
            }
        }
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        _scheduler = scheduler;
        disposables.Add(new ActionDisposable(() =>
        {
            CancelTimer();
            _scheduler = null;
        }));
        disposables.Add(new ReactiveEffect(() =>
        {
            if (rootNode.IsNone || !arena.IsAlive(rootNode))
            {
                return;
            }

            var boundaries = arena.GetBoundaries(rootNode);
            var next = MaskClickable
                ? (boundaries | NodeBoundaryFlags.IgnoreHitTest)
                : (boundaries & ~NodeBoundaryFlags.IgnoreHitTest);
            if (next != boundaries)
            {
                arena.SetBoundaries(rootNode, next);
            }
        }, scheduler));
        disposables.Add(new ReactiveEffect(() =>
        {
            var visible = Visible;
            var duration = Duration;
            if (!visible || duration <= 0)
            {
                CancelTimer();
                return;
            }

            if (_autoCloseTimer is null || _armedDurationMs != duration)
            {
                ArmAutoCloseTimer(duration);
            }
        }, scheduler));
        InitializeAdmRoot(
            arena,
            rootNode,
            ref disposables,
            defaultRole: SemanticsRole.Text,
            defaultNameGetter: () => Content);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        CancelTimer();
        base.OnUnmounting();
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CancelTimer();
        }
        base.Dispose(disposing);
    }
}

/// <summary>
/// Imperative host mounting and managing a single shared <see cref="AdmToast"/> instance with a controllable
/// <see cref="System.TimeProvider"/> for deterministic testing and zero leaked timers.
/// </summary>
public sealed class AdmToastHost : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmToastHost"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmToastHost");

    private readonly Signal<AdmToastOptions?> _current = new(null);
    private ITimer? _timer;
    private TimeProvider _timeProvider;
    private ReactiveScheduler? _scheduler;

    /// <summary>Creates an <see cref="AdmToastHost"/> using an optional controllable <paramref name="timeProvider"/>.</summary>
    public AdmToastHost(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Controllable clock governing toast auto-dismissal.</summary>
    public TimeProvider TimeProvider
    {
        get => _timeProvider;
        set => _timeProvider = value ?? TimeProvider.System;
    }

    /// <summary>Reactive signal holding the currently active toast payload, or <see langword="null"/> when idle.</summary>
    public IReadOnlySignal<AdmToastOptions?> Current => _current;

    /// <summary>True when a toast notification is currently displayed.</summary>
    public bool IsShowing => _current.Value.HasValue;

    /// <summary>Shows a toast using <paramref name="options"/>, replacing any previous toast and resetting the auto-dismiss timer.</summary>
    public void Show(AdmToastOptions options)
    {
        CancelTimer();
        _current.Value = options;
        if (options.Duration > 0)
        {
            _timer = _timeProvider.CreateTimer(
                static state => ((AdmToastHost)state!).OnTimerElapsed(),
                this,
                TimeSpan.FromMilliseconds(options.Duration),
                Timeout.InfiniteTimeSpan);
        }
    }

    private void OnTimerElapsed()
    {
        var scheduler = _scheduler;
        if (scheduler is not null && !scheduler.CheckAccess())
        {
            scheduler.PostToFrame(Clear);
            return;
        }

        Clear();
    }

    /// <summary>Convenience overload showing a toast message with optional icon, position, and duration.</summary>
    public void Show(
        string content,
        AdmToastIcon icon = AdmToastIcon.None,
        AdmToastPosition position = AdmToastPosition.Center,
        int duration = 2000,
        Action? onClose = null)
        => Show(new AdmToastOptions(content, icon, position, duration, onClose));

    /// <summary>Dismisses the active toast immediately, cancels any pending timer, and invokes its <see cref="AdmToastOptions.OnClose"/> callback.</summary>
    public void Clear()
    {
        CancelTimer();
        var prev = _current.Value;
        if (!prev.HasValue)
        {
            return;
        }

        _current.Value = null;
        prev.Value.OnClose?.Invoke();
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        _scheduler = ReactiveScheduler.Current;
        var root = Ui.Div("adm-toast-host-container", b =>
        {
            b.Component(() => new AdmToast { TimeProvider = _timeProvider })
             .Bind(toast =>
             {
                 var active = _current.Value;
                 if (active is { } opts)
                 {
                     toast.Content = opts.Content;
                     toast.Icon = opts.Icon;
                     toast.Position = opts.Position;
                     toast.Duration = 0; // Host owns the timer.
                     toast.Visible = true;
                 }
                 else
                 {
                     toast.Visible = false;
                 }
             });
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.None);
    }

    private void CancelTimer()
    {
        var timer = Interlocked.Exchange(ref _timer, null);
        timer?.Dispose();
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        CancelTimer();
        base.OnUnmounting();
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CancelTimer();
        }
        base.Dispose(disposing);
    }
}

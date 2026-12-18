using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Viewport anchor corner or edge for <see cref="ArcToastStack"/>.</summary>
public enum ArcToastPlacement : byte
{
    TopRight = 0,
    TopLeft = 1,
    TopCenter = 2,
    BottomRight = 3,
    BottomLeft = 4,
    BottomCenter = 5
}

/// <summary>Configuration options for enqueueing a toast notification inside <see cref="ArcToastStack"/>.</summary>
public sealed class ArcToastOptions
{
    /// <summary>Optional caller-specified unique toast identifier (auto-generated when null/empty).</summary>
    public string? Id { get; init; }

    /// <summary>Toast heading text.</summary>
    public required string Title { get; init; }

    /// <summary>Optional secondary body text.</summary>
    public string? Description { get; init; }

    /// <summary>Semantic status tone (default <see cref="ArcStatus.Info"/>).</summary>
    public ArcStatus Status { get; init; } = ArcStatus.Info;

    /// <summary>Optional inline action button label.</summary>
    public string? ActionLabel { get; init; }

    /// <summary>Whether to render the manual close button (default <see langword="true"/>).</summary>
    public bool Closable { get; init; } = true;

    /// <summary>Auto-dismiss timeout in ms (<see langword="null"/> uses stack default; <c>&lt;= 0</c> persists until manually dismissed).</summary>
    public int? DurationMs { get; init; }

    /// <summary>Optional callback invoked when the action button is clicked.</summary>
    public Action? OnAction { get; init; }

    /// <summary>Optional callback invoked when the toast is dismissed or expires.</summary>
    public Action? OnClose { get; init; }
}

/// <summary>Immutable snapshot of an active toast item in <see cref="ArcToastStack"/>.</summary>
public sealed record ArcToastItem(
    string Id,
    string Title,
    string? Description,
    ArcStatus Status,
    string? ActionLabel,
    bool Closable,
    Action? OnAction);

/// <summary>Handle returned by <see cref="ArcToastStack.Show(ArcToastOptions)"/> allowing manual dismissal.</summary>
public sealed class ArcToastHandle : IDisposable
{
    private readonly ArcToastStack _stack;

    internal ArcToastHandle(ArcToastStack stack, string id)
    {
        _stack = stack;
        Id = id;
    }

    /// <summary>Unique identifier of the enqueued toast.</summary>
    public string Id { get; }

    /// <summary>True while this toast remains active in the stack.</summary>
    public bool IsActive => _stack.Contains(Id);

    /// <summary>Dismisses this toast immediately.</summary>
    public void Dismiss() => _stack.Dismiss(Id);

    /// <inheritdoc />
    public void Dispose() => Dismiss();
}

/// <summary>
/// Arc Design toast notification host queue (<c>ArcToastStack.wowui</c> + <c>ArcToastStack.wowui.cs</c>)
/// supporting 6 viewport placements, <see cref="MaxCount"/> queue cap, controllable <see cref="TimeProvider"/>
/// auto-dismissal, and ergonomic <see cref="ArcToastHandle"/> dismissal handles.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Matches official TKCode.Arc ToastStack component name.")]
public partial class ArcToastStack
{
    private sealed class ToastEntry
    {
        public required ArcToastItem Item { get; init; }
        public required long CreatedTimestamp { get; init; }
        public required TimeSpan Duration { get; init; }
        public Action? OnClose { get; init; }
        public ITimer? Timer { get; set; }
    }

    private readonly List<ToastEntry> _entries = new(6);
    private readonly ArcScopedState<IReadOnlyList<ArcToastItem>> _visibleToasts = new(Array.Empty<ArcToastItem>());
    private ReactiveScheduler? _mountedScheduler;
    private long _nextSeq = 1;

    /// <summary>Controllable clock used for deterministic auto-dismiss scheduling (defaults to <see cref="TimeProvider.System"/>).</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Number of currently active toasts in the queue.</summary>
    public int ActiveCount => _entries.Count;

    /// <summary>Ordered reactive snapshot of currently visible toasts.</summary>
    public IReadOnlyList<ArcToastItem> VisibleToasts => _visibleToasts.Value;

    /// <summary>Returns <see langword="true"/> if a toast with <paramref name="id"/> is currently active.</summary>
    public bool Contains(string id)
    {
        if (string.IsNullOrEmpty(id)) return false;
        for (var i = 0; i < _entries.Count; i++)
        {
            if (string.Equals(_entries[i].Item.Id, id, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Enqueues and displays a toast notification using convenience parameters.</summary>
    public ArcToastHandle Show(
        string title,
        string? description = null,
        ArcStatus status = ArcStatus.Info,
        string? actionLabel = null,
        int? durationMs = null,
        bool closable = true,
        Action? onAction = null,
        Action? onClose = null)
        => Show(new ArcToastOptions
        {
            Title = title,
            Description = description,
            Status = status,
            ActionLabel = actionLabel,
            DurationMs = durationMs,
            Closable = closable,
            OnAction = onAction,
            OnClose = onClose
        });

    /// <summary>Enqueues and displays a toast notification according to <paramref name="options"/>.</summary>
    public ArcToastHandle Show(ArcToastOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var id = !string.IsNullOrWhiteSpace(options.Id)
            ? options.Id!
            : string.Create(CultureInfo.InvariantCulture, $"arc-toast-{_nextSeq++}");

        var effectiveDurationMs = options.DurationMs ?? DefaultDurationMs;
        var duration = effectiveDurationMs > 0
            ? TimeSpan.FromMilliseconds(effectiveDurationMs)
            : TimeSpan.Zero;

        var maxCap = Math.Max(1, MaxCount);
        while (_entries.Count >= maxCap)
        {
            RemoveEntryAt(0, publish: false);
        }

        var item = new ArcToastItem(
            id,
            options.Title,
            options.Description,
            options.Status,
            options.ActionLabel,
            options.Closable,
            options.OnAction);

        var entry = new ToastEntry
        {
            Item = item,
            CreatedTimestamp = TimeProvider.GetTimestamp(),
            Duration = duration,
            OnClose = options.OnClose
        };

        _entries.Add(entry);
        PublishSnapshot();

        if (duration > TimeSpan.Zero)
        {
            var scheduler = _mountedScheduler ?? ReactiveScheduler.Current;
            entry.Timer = TimeProvider.CreateTimer(
                static state =>
                {
                    var (stack, toastId, sched) = ((ArcToastStack, string, ReactiveScheduler))state!;
                    if (sched.CheckAccess())
                    {
                        _ = stack.Dismiss(toastId);
                    }
                    else
                    {
                        sched.PostToFrame(() => _ = stack.Dismiss(toastId));
                    }
                },
                (this, id, scheduler),
                duration,
                Timeout.InfiniteTimeSpan);
        }

        return new ArcToastHandle(this, id);
    }

    /// <summary>Dismisses the active toast with identifier <paramref name="id"/>.</summary>
    public bool Dismiss(string id)
    {
        if (string.IsNullOrEmpty(id)) return false;
        for (var i = 0; i < _entries.Count; i++)
        {
            if (string.Equals(_entries[i].Item.Id, id, StringComparison.Ordinal))
            {
                RemoveEntryAt(i, publish: true);
                return true;
            }
        }
        return false;
    }

    /// <summary>Evaluates elapsed durations against <see cref="TimeProvider"/> and dismisses expired toasts.</summary>
    public int ProcessExpired()
    {
        var dismissed = 0;
        var now = TimeProvider.GetTimestamp();
        for (var i = _entries.Count - 1; i >= 0; i--)
        {
            var e = _entries[i];
            if (e.Duration > TimeSpan.Zero && TimeProvider.GetElapsedTime(e.CreatedTimestamp, now) >= e.Duration)
            {
                RemoveEntryAt(i, publish: false);
                dismissed++;
            }
        }
        if (dismissed > 0)
        {
            PublishSnapshot();
        }
        return dismissed;
    }

    /// <summary>Dismisses all active toasts and disposes pending timers.</summary>
    public void Clear()
    {
        if (_entries.Count == 0) return;
        while (_entries.Count > 0)
        {
            RemoveEntryAt(_entries.Count - 1, publish: false);
        }
        PublishSnapshot();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _visibleToasts.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        _mountedScheduler = ReactiveScheduler.Current;
        disposables.Add(new ActionDisposable(() =>
        {
            Clear();
            _mountedScheduler = null;
        }));

        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Notifications");
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcMessageToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);

        var toastHandle = cache.GetOrCreate(in theme, ArcToast.StyleKey, in token, patchHash, ArcToast.GenerateStyles);
        if (cache.TryGetSheet(toastHandle, out var toastSheet) && toastSheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, toastSheet);
        }
    }

    private void RemoveEntryAt(int index, bool publish)
    {
        var entry = _entries[index];
        _entries.RemoveAt(index);
        entry.Timer?.Dispose();
        entry.Timer = null;
        if (publish)
        {
            PublishSnapshot();
        }
        entry.OnClose?.Invoke();
    }

    private void PublishSnapshot()
    {
        if (_entries.Count == 0)
        {
            _visibleToasts.Value = Array.Empty<ArcToastItem>();
            return;
        }
        var snapshot = new ArcToastItem[_entries.Count];
        for (var i = 0; i < _entries.Count; i++)
        {
            snapshot[i] = _entries[i].Item;
        }
        _visibleToasts.Value = snapshot;
    }
}

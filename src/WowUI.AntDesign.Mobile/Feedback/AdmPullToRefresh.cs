using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Lifecycle state machine for <see cref="AdmPullToRefresh"/>.</summary>
public enum AdmPullStatus : byte
{
    /// <summary>Pulling downward below release threshold.</summary>
    Pulling = 0,

    /// <summary>Pulled past <see cref="AdmPullToRefresh.Threshold"/>; releasing triggers refresh.</summary>
    CanRelease = 1,

    /// <summary>Async refresh callback is executing.</summary>
    Refreshing = 2,

    /// <summary>Refresh completed.</summary>
    Complete = 3
}

/// <summary>
/// Ant Design Mobile v5 PullToRefresh gesture container managing <see cref="AdmPullStatus"/> transitions,
/// threshold detection, async refresh execution, and localized head status text.
/// </summary>
public sealed class AdmPullToRefresh : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmPullToRefresh"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmPullToRefresh");

    private AdmPullStatus _status = AdmPullStatus.Pulling;
    private Signal<AdmPullStatus>? _statusSig;

    private float _pullDistance;
    private Signal<float>? _pullDistanceSig;

    private bool _disabled;
    private Signal<bool>? _disabledSig;

    private readonly NodeRef _headRef = new();
    private int _trackingPointerId = -1;
    private float _dragStartY;
    private bool _isPulling;
    private bool _hasPointerCapture;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Current pull-to-refresh state.</summary>
    public AdmPullStatus Status
    {
        get => _statusSig is { } sig && sig.Scheduler.CheckAccess() ? sig.Value : _status;
        set
        {
            _status = value;
            if (_statusSig is { } sig)
            {
                if (sig.Scheduler.CheckAccess())
                {
                    sig.Value = value;
                }
                else
                {
                    sig.Scheduler.PostToFrame(() =>
                    {
                        if (ReferenceEquals(_statusSig, sig))
                        {
                            sig.Value = _status;
                        }
                    });
                }
            }
        }
    }

    /// <summary>Current downward pull distance in logical pixels.</summary>
    public float PullDistance
    {
        get => _pullDistanceSig is { } sig && sig.Scheduler.CheckAccess() ? sig.Value : _pullDistance;
        private set
        {
            var clamped = float.IsFinite(value) ? MathF.Max(0f, value) : 0f;
            _pullDistance = clamped;
            if (_pullDistanceSig is { } sig)
            {
                if (sig.Scheduler.CheckAccess())
                {
                    sig.Value = clamped;
                }
                else
                {
                    sig.Scheduler.PostToFrame(() =>
                    {
                        if (ReferenceEquals(_pullDistanceSig, sig))
                        {
                            sig.Value = _pullDistance;
                        }
                    });
                }
            }
        }
    }

    /// <summary>Pull distance threshold in logical pixels required to enter <see cref="AdmPullStatus.CanRelease"/> (default <c>60</c>).</summary>
    public float Threshold { get; set; } = 60f;

    /// <summary>Disables pull gestures.</summary>
    public bool Disabled
    {
        get => _disabledSig is not null ? _disabledSig.Value : _disabled;
        set
        {
            if (_disabledSig is not null) _disabledSig.Value = value;
            _disabled = value;
        }
    }

    /// <summary>Optional custom status text for <see cref="AdmPullStatus.Pulling"/>.</summary>
    public string? PullingText { get; set; }

    /// <summary>Optional custom status text for <see cref="AdmPullStatus.CanRelease"/>.</summary>
    public string? CanReleaseText { get; set; }

    /// <summary>Optional custom status text for <see cref="AdmPullStatus.Refreshing"/>.</summary>
    public string? RefreshingText { get; set; }

    /// <summary>Optional custom status text for <see cref="AdmPullStatus.Complete"/>.</summary>
    public string? CompleteText { get; set; }

    /// <summary>Async refresh delegate invoked on release past threshold or via <see cref="TriggerRefreshAsync"/>.</summary>
    public Func<CancellationToken, Task>? OnRefreshAsync { get; set; }

    /// <summary>Localized head status text for the current <see cref="Status"/>.</summary>
    public string StatusText
    {
        get
        {
            var s = ResolvedConfig.Strings;
            return Status switch
            {
                AdmPullStatus.CanRelease => CanReleaseText ?? s.ReleaseToRefresh,
                AdmPullStatus.Refreshing => RefreshingText ?? s.Refreshing,
                AdmPullStatus.Complete => CompleteText ?? s.RefreshComplete,
                _ => PullingText ?? s.PullToRefresh
            };
        }
    }

    /// <summary>Updates the pull gesture offset and transitions between <see cref="AdmPullStatus.Pulling"/> and <see cref="AdmPullStatus.CanRelease"/>.</summary>
    public void PullBy(float distance)
    {
        if (Disabled || Status == AdmPullStatus.Refreshing) return;
        var prevStatus = Status;
        PullDistance = distance;
        var nextStatus = PullDistance >= MathF.Max(1f, Threshold) ? AdmPullStatus.CanRelease : AdmPullStatus.Pulling;
        Status = nextStatus;
        if (prevStatus != AdmPullStatus.CanRelease && nextStatus == AdmPullStatus.CanRelease)
        {
            _ = MobileHapticsAmbient.Trigger(MountedArena, MobileHapticFeedbackKind.MediumImpact);
        }
    }

    /// <summary>Releases an active pull gesture, triggering refresh if <see cref="Status"/> is <see cref="AdmPullStatus.CanRelease"/>.</summary>
    public async Task ReleaseAsync()
    {
        if (Disabled || Status == AdmPullStatus.Refreshing) return;

        if (Status == AdmPullStatus.CanRelease)
        {
            await TriggerRefreshAsync().ConfigureAwait(false);
        }
        else
        {
            PullDistance = 0f;
            Status = AdmPullStatus.Pulling;
        }
    }

    /// <summary>Programmatically executes <see cref="OnRefreshAsync"/> transitioning <c>Refreshing -&gt; Complete</c> with unmount cancellation safety.</summary>
    public async Task TriggerRefreshAsync()
    {
        if (Disabled || Status == AdmPullStatus.Refreshing) return;

        var ct = UnmountToken;
        Status = AdmPullStatus.Refreshing;
        PullDistance = MathF.Max(40f, Threshold * 0.75f);
        try
        {
            if (OnRefreshAsync is not null)
            {
                await OnRefreshAsync(ct).ConfigureAwait(false);
            }
            if (!ct.IsCancellationRequested)
            {
                Status = AdmPullStatus.Complete;
                _ = MobileHapticsAmbient.Trigger(MountedArena, MobileHapticFeedbackKind.Success);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch
        {
            if (!ct.IsCancellationRequested)
            {
                Status = AdmPullStatus.Pulling;
            }
            throw;
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                PullDistance = 0f;
            }
        }
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-pull-to-refresh")
           .FlexColumn()
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-pull-to-refresh-head")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .Height(0f)
           .Color(token.ColorWeak)
           .FontSize(token.FontSizeMD);

        css.Rule(".adm-pull-to-refresh-content")
           .FlexColumn()
           .Width(CssLength.Percent(100f));
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _statusSig = new Signal<AdmPullStatus>(_status, scheduler);
        _pullDistanceSig = new Signal<float>(_pullDistance, scheduler);
        _disabledSig = new Signal<bool>(_disabled, scheduler);

        var root = Ui.Div("adm-pull-to-refresh", b =>
        {
            b.Div("adm-pull-to-refresh-head", h =>
                h.Text(() => (PullDistance > 0.5f || Status == AdmPullStatus.Refreshing) ? StatusText : string.Empty))
                .Ref(_headRef)
                .StyleWhen(s =>
                {
                    var pull = PullDistance;
                    var status = Status;
                    var headHeight = (pull <= 0.5f && status != AdmPullStatus.Refreshing)
                        ? 0f
                        : MathF.Max(pull, status == AdmPullStatus.Refreshing ? 44f : 0f);
                    s.Height(headHeight);
                });

            b.Div("adm-pull-to-refresh-content", content => content.Slot());
        })
        .On(EventKind.PointerDown, HandlePointerDown)
        .On(EventKind.PointerMove, HandlePointerMove)
        .On(EventKind.PointerUp, HandlePointerUp)
        .On(EventKind.PointerCancel, HandlePointerCancel)
        .On(EventKind.LostPointerCapture, HandleLostPointerCapture)
        .On(EventKind.Scroll, HandleScroll);

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => StatusText);
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        var head = _headRef.Current;
        if (!head.IsNone && arena.IsAlive(head))
        {
            ref var ext = ref LayoutStyleTable.Edit(arena, head);
            ext.SetOverflow(OverflowMode.Hidden);
            ext.HasFlexShrink = true;
            ext.FlexShrink = 0f;
        }
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (Disabled || Status == AdmPullStatus.Refreshing || _trackingPointerId >= 0)
        {
            return;
        }

        var arena = MountedArena;
        if (arena is null || RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            return;
        }

        if (!IsAtScrollTop(arena, evt.Target))
        {
            return;
        }

        _trackingPointerId = evt.PointerId;
        _dragStartY = evt.PointerY;
        _isPulling = false;
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        if (_trackingPointerId < 0 || evt.PointerId != _trackingPointerId)
        {
            return;
        }

        if (Disabled || Status == AdmPullStatus.Refreshing)
        {
            ResetTracking(releaseCapture: true, snapBack: false);
            return;
        }

        var arena = MountedArena;
        if (arena is null || RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            ResetTracking(releaseCapture: false, snapBack: false);
            return;
        }

        var rawDy = evt.PointerY - _dragStartY;
        if (!_isPulling && rawDy < -4f)
        {
            // User scrolled upward into content away from top; abort pull tracking for this gesture
            // so reversing direction mid-scroll cannot abruptly re-engage pull-to-refresh.
            ResetTracking(releaseCapture: false, snapBack: false);
            return;
        }

        if (rawDy > 4f)
        {
            if (!_isPulling && !IsAtScrollTop(arena, evt.Target))
            {
                ResetTracking(releaseCapture: true, snapBack: false);
                return;
            }

            if (!_isPulling)
            {
                _isPulling = true;
                if (!_hasPointerCapture)
                {
                    arena.SetPointerCapture(RootNode, _trackingPointerId);
                    _hasPointerCapture = true;
                }
            }

            var damped = MathF.Min(MathF.Max(1f, Threshold) * 1.8f, rawDy * 0.5f);
            PullBy(damped);
            evt.PreventDefault();
        }
        else if (rawDy <= 0f)
        {
            if (_isPulling || PullDistance > 0f)
            {
                PullBy(0f);
                _isPulling = false;
                ReleaseTrackedCapture(arena);
            }
        }
        else if (_isPulling)
        {
            PullBy(rawDy * 0.5f);
            evt.PreventDefault();
        }
    }

    private void HandlePointerUp(RoutedEvent evt)
    {
        if (_trackingPointerId < 0 || evt.PointerId != _trackingPointerId)
        {
            return;
        }

        var arena = MountedArena;
        var hadPull = PullDistance > 0f;
        var canRelease = hadPull && Status == AdmPullStatus.CanRelease && !Disabled;

        ResetTracking(releaseCapture: true, snapBack: false, arenaOverride: arena);

        if (!hadPull)
        {
            return;
        }

        if (canRelease)
        {
            RunAsync(_ => ReleaseAsync());
        }
        else if (Status != AdmPullStatus.Refreshing)
        {
            PullBy(0f);
        }
    }

    private void HandlePointerCancel(RoutedEvent evt)
    {
        if (_trackingPointerId < 0 || evt.PointerId != _trackingPointerId)
        {
            return;
        }

        ResetTracking(releaseCapture: true, snapBack: true);
    }

    private void HandleLostPointerCapture(RoutedEvent evt)
    {
        if (!_hasPointerCapture || evt.PointerId != _trackingPointerId)
        {
            return;
        }

        _hasPointerCapture = false;
        ResetTracking(releaseCapture: false, snapBack: true);
    }

    private void HandleScroll(RoutedEvent evt)
    {
        if (Disabled || Status == AdmPullStatus.Refreshing)
        {
            return;
        }

        if (_isPulling || PullDistance > 0.5f)
        {
            evt.PreventDefault();
            return;
        }

        if (_trackingPointerId >= 0
            && evt.PointerId == _trackingPointerId
            && evt.DeltaY > 0f
            && MountedArena is { } arena
            && IsAtScrollTop(arena, evt.Target))
        {
            evt.PreventDefault();
        }
    }

    private void ResetTracking(bool releaseCapture, bool snapBack, NodeArena? arenaOverride = null)
    {
        if (releaseCapture)
        {
            ReleaseTrackedCapture(arenaOverride ?? MountedArena);
        }

        _trackingPointerId = -1;
        _dragStartY = 0f;
        _isPulling = false;
        _hasPointerCapture = false;

        if (snapBack && PullDistance > 0f && Status != AdmPullStatus.Refreshing)
        {
            PullBy(0f);
        }
    }

    private void ReleaseTrackedCapture(NodeArena? arena)
    {
        if (!_hasPointerCapture)
        {
            return;
        }

        var pointerId = _trackingPointerId;
        _hasPointerCapture = false;
        if (pointerId >= 0 && arena is not null && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            _ = arena.ReleasePointerCapture(RootNode, pointerId);
        }
    }

    private bool IsAtScrollTop(NodeArena arena, NodeId eventTarget)
    {
        var cur = eventTarget;
        while (!cur.IsNone && arena.IsAlive(cur) && cur != RootNode)
        {
            var ext = LayoutStyleTable.GetStyle(arena, cur);
            if (ext.IsScrollableY && LayoutStyleTable.GetScrollState(arena, cur).ScrollOffsetY > 0.5f)
            {
                return false;
            }
            cur = arena.GetTopology(cur).Parent;
        }

        cur = RootNode;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            var ext = LayoutStyleTable.GetStyle(arena, cur);
            if (ext.IsScrollableY && LayoutStyleTable.GetScrollState(arena, cur).ScrollOffsetY > 0.5f)
            {
                return false;
            }
            cur = arena.GetTopology(cur).Parent;
        }

        return !HasScrolledDescendant(arena, RootNode, maxDepth: 4);
    }

    private static bool HasScrolledDescendant(NodeArena arena, NodeId parent, int maxDepth)
    {
        if (maxDepth <= 0 || parent.IsNone || !arena.IsAlive(parent))
        {
            return false;
        }

        var child = arena.GetTopology(parent).FirstChild;
        while (!child.IsNone && arena.IsAlive(child))
        {
            var ext = LayoutStyleTable.GetStyle(arena, child);
            if (ext.IsScrollableY)
            {
                if (LayoutStyleTable.GetScrollState(arena, child).ScrollOffsetY > 0.5f)
                {
                    return true;
                }
            }
            else if (HasScrolledDescendant(arena, child, maxDepth - 1))
            {
                return true;
            }
            child = arena.GetTopology(child).NextSibling;
        }

        return false;
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        ResetTracking(releaseCapture: true, snapBack: false);
        base.OnUnmounting();
        _statusSig = null;
        _pullDistanceSig = null;
        _disabledSig = null;
    }
}

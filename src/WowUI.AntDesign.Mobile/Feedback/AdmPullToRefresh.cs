using WowUI.Controls;
using WowUI.Core;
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

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Current pull-to-refresh state.</summary>
    public AdmPullStatus Status
    {
        get => _statusSig is not null ? _statusSig.Value : _status;
        set
        {
            if (_statusSig is not null) _statusSig.Value = value;
            _status = value;
        }
    }

    /// <summary>Current downward pull distance in logical pixels.</summary>
    public float PullDistance
    {
        get => _pullDistanceSig is not null ? _pullDistanceSig.Value : _pullDistance;
        private set
        {
            var clamped = float.IsFinite(value) ? MathF.Max(0f, value) : 0f;
            if (_pullDistanceSig is not null) _pullDistanceSig.Value = clamped;
            _pullDistance = clamped;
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
        PullDistance = distance;
        Status = PullDistance >= MathF.Max(1f, Threshold) ? AdmPullStatus.CanRelease : AdmPullStatus.Pulling;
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
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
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
            b.If(
                () => PullDistance > 0f || Status is AdmPullStatus.Refreshing or AdmPullStatus.Complete,
                () => Ui.Div("adm-pull-to-refresh-head", h => h.Text(() => StatusText))
                    .StyleWhen(s => s.Height(MathF.Max(36f, PullDistance))));

            b.Div("adm-pull-to-refresh-content", content => content.Slot());
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => StatusText);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _statusSig = null;
        _pullDistanceSig = null;
        _disabledSig = null;
    }
}

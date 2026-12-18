using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Scroll-threshold floating back-to-top action button (<c>ArcBackToTop.wowui</c> + <c>ArcBackToTop.wowui.cs</c>)
/// appearing once <see cref="CurrentScrollY"/> reaches <see cref="VisibilityThreshold"/> (or when <see cref="Visible"/>
/// is explicitly overridden). Optionally attaches to a <see cref="ScrollViewController"/> for automatic scroll tracking.
/// </summary>
public partial class ArcBackToTop
{
    private readonly ArcScopedState<bool?> _explicitVisible = new(null);
    private NodeId _buttonNode = NodeId.None;
    private ScrollViewController? _targetScrollView;
    private bool _subscribedToScrollView;

    /// <summary>
    /// Gets whether the button is currently visible (explicit override if assigned, otherwise
    /// <see cref="CurrentScrollY"/> &gt;= <see cref="VisibilityThreshold"/>). Setting this property
    /// explicitly overrides threshold visibility until <see cref="ClearVisibleOverride"/> is called.
    /// </summary>
    public bool Visible
    {
        get
        {
            var overrideVal = _explicitVisible.Value;
            return overrideVal ?? (CurrentScrollY >= MathF.Max(0f, VisibilityThreshold));
        }
        set => _explicitVisible.Value = value;
    }

    /// <summary>Active button <see cref="NodeId"/> when visible, or <see cref="NodeId.None"/> when hidden.</summary>
    public NodeId ButtonNode => _buttonNode;

    /// <summary>Optional <see cref="ScrollViewController"/> observed for vertical scroll offsets and scrolled to top on click.</summary>
    public ScrollViewController? TargetScrollView
    {
        get => _targetScrollView;
        set
        {
            if (ReferenceEquals(_targetScrollView, value)) return;
            DetachScrollView();
            _targetScrollView = value;
            if (IsMountedAlive && _targetScrollView is not null)
            {
                AttachScrollView();
            }
        }
    }

    /// <summary>Clears any explicit <see cref="Visible"/> override so visibility resumes tracking <see cref="CurrentScrollY"/>.</summary>
    public void ClearVisibleOverride() => _explicitVisible.Value = null;

    /// <summary>Updates <see cref="CurrentScrollY"/> and returns the resulting visibility state.</summary>
    public bool UpdateScrollY(float scrollY)
    {
        CurrentScrollY = float.IsFinite(scrollY) ? MathF.Max(0f, scrollY) : 0f;
        return Visible;
    }

    /// <summary>Triggers back-to-top activation programmatically, scrolling any attached controller and invoking <see cref="OnClick"/>.</summary>
    public void Trigger() => HandleClick();

    private void HandleClick()
    {
        if (_targetScrollView is not null)
        {
            var motionEnabled = CurrentTheme.Alias.Map.Seed.Motion;
            _targetScrollView.ScrollTo(_targetScrollView.ScrollOffsetX, 0f, animated: motionEnabled);
            CurrentScrollY = _targetScrollView.ScrollOffsetY;
        }
        else
        {
            CurrentScrollY = 0f;
        }

        OnClick?.Invoke();
    }

    private void HandleKeyDown(RoutedEvent e)
    {
        var key = (VirtualKey)e.KeyCode;
        if (key is VirtualKey.Enter or VirtualKey.Space)
        {
            e.PreventDefault();
            HandleClick();
        }
    }

    private void OnTargetScrolled(float _, float offsetY)
    {
        CurrentScrollY = MathF.Max(0f, offsetY);
    }

    private void AttachScrollView()
    {
        if (_subscribedToScrollView || _targetScrollView is null) return;
        _targetScrollView.Scrolled += OnTargetScrolled;
        _subscribedToScrollView = true;
        CurrentScrollY = MathF.Max(0f, _targetScrollView.ScrollOffsetY);
    }

    private void DetachScrollView()
    {
        if (!_subscribedToScrollView || _targetScrollView is null) return;
        _targetScrollView.Scrolled -= OnTargetScrolled;
        _subscribedToScrollView = false;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _explicitVisible.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        if (_targetScrollView is not null)
        {
            AttachScrollView();
        }
        disposables.Add(new ActionDisposable(DetachScrollView));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Visible;
            _ = Label;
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
        var alias = theme.Alias;
        var globalPatch = config?.GlobalTokenOverride ?? default;
        var token = ArcLayoutToken.FromAlias(in alias, in globalPatch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, globalPatch.GetHash());
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;
        var label = !string.IsNullOrEmpty(Label) ? Label : "Back to top";
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Button,
            name: label,
            isHidden: !Visible);
    }
}

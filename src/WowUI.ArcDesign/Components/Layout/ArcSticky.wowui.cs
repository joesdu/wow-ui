using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Sticky-offset container (<c>ArcSticky.wowui</c> + <c>ArcSticky.wowui.cs</c>) tracking scroll threshold
/// and pinning its slotted content at <see cref="OffsetTop"/> via <see cref="LayoutStyleTable"/> whenever stuck.
/// </summary>
public partial class ArcSticky
{
    private readonly ArcScopedState<bool?> _explicitStuck = new(null);
    private NodeId _contentNode = NodeId.None;
    private ScrollViewController? _targetScrollView;
    private bool _subscribedToScrollView;
    private bool _lastNotifiedStuck;
    private bool _hasNotifiedStuck;

    /// <summary>
    /// True while content is pinned at <see cref="OffsetTop"/>. Can be explicitly set to override threshold tracking
    /// or driven automatically by <see cref="CurrentScrollY"/> and <see cref="OffsetTop"/>/<see cref="AnchorY"/>.
    /// </summary>
    public bool IsStuck
    {
        get
        {
            var overrideVal = _explicitStuck.Value;
            if (overrideVal.HasValue) return overrideVal.Value;
            return EvaluateStuck(CurrentScrollY, OffsetTop, AnchorY);
        }
        set
        {
            var prev = IsStuck;
            _explicitStuck.Value = value;
            ApplyStickyLayout(value);
            if (prev != value)
            {
                _lastNotifiedStuck = value;
                _hasNotifiedStuck = true;
                OnStuckChange?.Invoke(value);
            }
        }
    }

    /// <summary>Inner content node whose positioning toggles between <see cref="PositionType.Static"/> and <see cref="PositionType.Fixed"/>.</summary>
    public NodeId ContentNode => _contentNode;

    /// <summary>Optional <see cref="ScrollViewController"/> monitored for vertical scroll offset changes.</summary>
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

    /// <summary>Clears any explicit <see cref="IsStuck"/> override so sticky state resumes tracking scroll offset.</summary>
    public void ClearStuckOverride() => _explicitStuck.Value = null;

    /// <summary>Updates <see cref="CurrentScrollY"/> and returns the newly evaluated <see cref="IsStuck"/> state.</summary>
    public bool UpdateScroll(float scrollY)
    {
        CurrentScrollY = float.IsFinite(scrollY) ? MathF.Max(0f, scrollY) : 0f;
        var stuck = IsStuck;
        NotifyIfChanged(stuck);
        return stuck;
    }

    private static bool EvaluateStuck(float scrollY, float offsetTop, float anchorY)
    {
        if (!float.IsFinite(scrollY)) return false;
        var safeOffset = float.IsFinite(offsetTop) ? MathF.Max(0f, offsetTop) : 0f;
        var safeAnchor = float.IsFinite(anchorY) ? MathF.Max(0f, anchorY) : 0f;

        if (safeAnchor > 0f)
        {
            return scrollY + safeOffset >= safeAnchor;
        }
        return scrollY > 0f && scrollY >= safeOffset;
    }

    private void NotifyIfChanged(bool stuck)
    {
        if (!_hasNotifiedStuck)
        {
            _hasNotifiedStuck = true;
            _lastNotifiedStuck = stuck;
            return;
        }
        if (_lastNotifiedStuck != stuck)
        {
            _lastNotifiedStuck = stuck;
            OnStuckChange?.Invoke(stuck);
        }
    }

    private void OnTargetScrolled(float offsetX, float offsetY)
    {
        _ = offsetX;
        _ = UpdateScroll(offsetY);
    }

    private void AttachScrollView()
    {
        if (_subscribedToScrollView || _targetScrollView is null) return;
        _targetScrollView.Scrolled += OnTargetScrolled;
        _subscribedToScrollView = true;
        _ = UpdateScroll(_targetScrollView.ScrollOffsetY);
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
        _explicitStuck.Attach(ref disposables);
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
            var stuck = IsStuck;
            _ = OffsetTop;
            _ = ZIndex;
            ApplyStickyLayout(stuck);
            NotifyIfChanged(stuck);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    private void ApplyStickyLayout(bool stuck)
    {
        if (MountedArena is not { } arena || _contentNode.IsNone || !arena.IsAlive(_contentNode))
        {
            return;
        }

        var table = LayoutStyleTable.For(arena);
        ref var ext = ref table.GetMut(arena, _contentNode);
        if (stuck)
        {
            ext.Position = PositionType.Fixed;
            ext.InsetTop = LayoutLength.Px(MathF.Max(0f, OffsetTop));
            ext.SetZIndex(ZIndex);
        }
        else
        {
            ext.Position = PositionType.Static;
            ext.InsetTop = LayoutLength.Auto;
            ext.HasZIndex = false;
            ext.ZIndex = 0;
        }
        arena.MarkDirty(_contentNode, DirtyFlags.Layout);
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
        ApplyStickyLayout(IsStuck);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Sticky Container", value: IsStuck ? "Stuck" : "Flow");
    }
}

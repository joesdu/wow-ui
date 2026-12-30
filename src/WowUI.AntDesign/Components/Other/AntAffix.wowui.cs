using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 Affix (<c>AntAffix.wowui</c> + <c>AntAffix.wowui.cs</c>)
/// pinning its children to viewport top (<see cref="OffsetTop"/>) or bottom (<see cref="OffsetBottom"/>)
/// once scroll position passes the element's anchor threshold.
/// </summary>
public partial class AntAffix
{
    private readonly ScopedState<bool> _affixed = new(false);
    private ScrollViewController? _effectiveScrollView;
    private bool _subscribedToScrollView;

    /// <summary>Optional <see cref="ScrollViewController"/> monitored for scroll updates (auto-discovers nearest enclosing scroll view when unset).</summary>
    public ScrollViewController? TargetScrollView
    {
        get;
        set
        {
            if (ReferenceEquals(field, value)) return;
            DetachScrollView();
            field = value;
            if (IsMountedAlive)
            {
                AttachScrollView();
            }
        }
    }

    private void OnTargetScrolled(float _, float offsetY)
    {
        var activeSv = _effectiveScrollView ?? TargetScrollView;
        var vpHeight = activeSv?.Bounds.ViewportHeight ?? 0f;
        if (OffsetBottom.HasValue && vpHeight <= 0f)
        {
            // Before the first layout every element looks "below" a zero-height viewport; OnTargetBoundsChanged re-evaluates.
            return;
        }
        var elemHeight = MountedArena is { } arena && !ContentNode.IsNone && arena.IsAlive(ContentNode)
            ? arena.GetBoxModel(ContentNode).BorderBox.Height
            : 0f;
        UpdatePosition(offsetY, vpHeight, elemHeight);
    }

    /// <summary>Raised after a layout pass, which is the first moment the natural anchor and element height are measurable.</summary>
    private void OnTargetBoundsChanged(ScrollBounds bounds) => OnTargetScrolled(bounds.ScrollOffsetX, bounds.ScrollOffsetY);

    private void AttachScrollView()
    {
        if (_subscribedToScrollView) return;
        var target = TargetScrollView;
        if (target is null && MountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            target = ScrollViewController.FindNearestForNode(arena, RootNode);
        }
        if (target is null) return;

        _effectiveScrollView = target;
        target.Scrolled += OnTargetScrolled;
        target.BoundsChanged += OnTargetBoundsChanged;
        _subscribedToScrollView = true;
        OnTargetScrolled(target.ScrollOffsetX, target.ScrollOffsetY);
    }

    private void DetachScrollView()
    {
        if (!_subscribedToScrollView) return;
        if (_effectiveScrollView is not null)
        {
            _effectiveScrollView.Scrolled -= OnTargetScrolled;
            _effectiveScrollView.BoundsChanged -= OnTargetBoundsChanged;
            _effectiveScrollView = null;
        }
        _subscribedToScrollView = false;
    }

    /// <summary>True while the affix content is pinned with <see cref="PositionType.Fixed"/>.</summary>
    public bool IsAffixed => _affixed.Value;

    /// <summary>Inner node whose CSS positioning switches between <c>Static</c> and <c>Fixed</c>.</summary>
    public NodeId ContentNode { get; private set; } = NodeId.None;

    /// <summary>
    /// Resolves the scroll offset at which the affix meets the container edge. An explicit <see cref="AnchorY"/> wins; otherwise it is
    /// measured from the wrapper, which stays in normal flow while the content is pinned. Returns <see langword="false"/> while a scroll
    /// container is attached but not laid out yet, because a zero anchor would pin the content before its real position is known.
    /// </summary>
    private bool TryResolveAnchorY(out float anchorY, out bool measured)
    {
        anchorY = AnchorY;
        measured = false;
        var activeSv = _effectiveScrollView ?? TargetScrollView;
        if (AnchorY > 0f || activeSv is null)
        {
            return true;
        }

        if (MountedArena is not { } arena
            || RootNode.IsNone || !arena.IsAlive(RootNode)
            || ContentNode.IsNone || !arena.IsAlive(ContentNode)
            || activeSv.ScrollNode.IsNone || !arena.IsAlive(activeSv.ScrollNode))
        {
            return false;
        }

        var rootRect = OverlayPositioner.ComputeNodeViewportRect(arena, RootNode);
        var scrollRect = OverlayPositioner.ComputeNodeViewportRect(arena, activeSv.ScrollNode);
        // A pinned element whose placeholder height was never recorded has a zero-height wrapper; its own height still proves layout ran.
        var elementHeight = MathF.Max(rootRect.Height, arena.GetBoxModel(ContentNode).BorderBox.Height);
        if (scrollRect.Height <= 0f || elementHeight <= 0f)
        {
            return false;
        }

        anchorY = MathF.Max(0f, (rootRect.Y - scrollRect.Y) + activeSv.ScrollOffsetY);
        measured = true;
        return true;
    }

    /// <summary>
    /// Evaluates whether the affix should engage or release for the given scroll offset and viewport height,
    /// updating <see cref="LayoutStyleTable"/> positioning and raising <see cref="OnChange"/> on transitions.
    /// </summary>
    public bool UpdatePosition(float scrollOffsetY, float viewportHeight = 0f, float elementHeight = 0f)
    {
        if (!TryResolveAnchorY(out var effectiveAnchorY, out var measuredAnchor))
        {
            return _affixed.Peek();
        }

        bool shouldAffix;
        if (OffsetBottom.HasValue)
        {
            var bottomLimit = scrollOffsetY + viewportHeight - OffsetBottom.Value;
            shouldAffix = effectiveAnchorY + elementHeight > bottomLimit;
        }
        else
        {
            var topThreshold = OffsetTop ?? 0f;
            // A measured anchor pins only once the element would actually pass the edge, so content sitting at the very top can release again.
            shouldAffix = measuredAnchor
                ? scrollOffsetY + topThreshold > effectiveAnchorY
                : scrollOffsetY + topThreshold >= effectiveAnchorY;
        }

        var changed = _affixed.Peek() != shouldAffix;
        _affixed.Value = shouldAffix;
        ApplyAffixLayout(shouldAffix);

        if (changed)
        {
            OnChange?.Invoke(shouldAffix);
        }

        return shouldAffix;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _affixed.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        if (TargetScrollView is not null)
        {
            AttachScrollView();
        }
        else
        {
            ApplyAffixLayout(_affixed.Peek());
        }
        disposables.Add(new ActionDisposable(DetachScrollView));

        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void OnMounted()
    {
        base.OnMounted();
        if (!_subscribedToScrollView)
        {
            AttachScrollView();
        }
        if (!_subscribedToScrollView)
        {
            // Ancestors finish mounting (and create their scroll controllers) after their children, so look again once the tree is complete.
            ReactiveScheduler.Current.PostToFrame(() =>
            {
                if (IsMountedAlive)
                {
                    AttachScrollView();
                }
            });
        }
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var alias = theme.Alias;
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in alias, cache, 0u);
    }

    private void ApplyAffixLayout(bool affixed)
    {
        if (MountedArena is not { } arena || ContentNode.IsNone || !arena.IsAlive(ContentNode))
        {
            return;
        }

        var table = LayoutStyleTable.For(arena);
        if (affixed)
        {
            var wrapperRect = !RootNode.IsNone && arena.IsAlive(RootNode)
                ? OverlayPositioner.ComputeNodeViewportRect(arena, RootNode)
                : default;
            var contentHeight = arena.GetBoxModel(ContentNode).BorderBox.Height;
            if (!RootNode.IsNone && arena.IsAlive(RootNode) && contentHeight > 0f)
            {
                ref var wrapExt = ref table.GetMut(arena, RootNode);
                wrapExt.MinHeight = LayoutLength.Px(contentHeight);
            }

            ref var ext = ref table.GetMut(arena, ContentNode);
            ext.Position = PositionType.Fixed;
            ext.ZIndex = 10;
            if (wrapperRect.Width > 0f)
            {
                ext.InsetLeft = LayoutLength.Px(wrapperRect.X);
                ext.Width = LayoutLength.Px(wrapperRect.Width);
            }
            var containerTop = 0f;
            var containerBottomInset = 0f;
            var activeSv = _effectiveScrollView ?? TargetScrollView;
            if (activeSv is { } sv && !sv.ScrollNode.IsNone && arena.IsAlive(sv.ScrollNode))
            {
                var scrollRect = OverlayPositioner.ComputeNodeViewportRect(arena, sv.ScrollNode);
                if (scrollRect.Height > 0f)
                {
                    containerTop = MathF.Max(0f, scrollRect.Y);
                    var vp = ResolveViewportRect(default);
                    if (vp.Height > 0f)
                    {
                        containerBottomInset = MathF.Max(0f, vp.Height - (scrollRect.Y + scrollRect.Height));
                    }
                }
            }
            if (OffsetBottom.HasValue)
            {
                ext.InsetTop = LayoutLength.Auto;
                ext.InsetBottom = LayoutLength.Px(containerBottomInset + OffsetBottom.Value);
            }
            else
            {
                ext.InsetTop = LayoutLength.Px(containerTop + (OffsetTop ?? 0f));
                ext.InsetBottom = LayoutLength.Auto;
            }
        }
        else
        {
            if (!RootNode.IsNone && arena.IsAlive(RootNode))
            {
                ref var wrapExt = ref table.GetMut(arena, RootNode);
                wrapExt.MinHeight = LayoutLength.Auto;
            }
            ref var ext = ref table.GetMut(arena, ContentNode);
            ext.Position = PositionType.Static;
            ext.InsetTop = LayoutLength.Auto;
            ext.InsetBottom = LayoutLength.Auto;
            ext.InsetLeft = LayoutLength.Auto;
            ext.Width = LayoutLength.Auto;
        }
        arena.MarkDirty(ContentNode, DirtyFlags.Layout);
    }
}

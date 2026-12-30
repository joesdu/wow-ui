using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 FloatButton.BackTop (<c>AntBackTop.wowui</c> + <c>AntBackTop.wowui.cs</c>)
/// appearing when scroll offset reaches <see cref="VisibilityHeight"/> and scrolling back to top on click.
/// </summary>
public partial class AntBackTop
{
    private readonly ScopedState<float> _scrollOffsetY = new(0f);
    private ScrollViewController? _effectiveScrollView;
    private NodeId _fallbackScrollNode = NodeId.None;
    private NodeArena? _fallbackArena;
    private Action<float, float>? _fallbackOffsetListener;
    private ScrollBoundsChangedCallback? _fallbackBoundsListener;
    private bool _subscribedToScrollView;

    /// <summary>Optional bound <see cref="ScrollViewController"/> monitored and reset on click (auto-discovers nearest enclosing scroll view when unset).</summary>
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

    /// <summary>Reactive visibility flag (<c>true</c> when scroll Y >= <see cref="VisibilityHeight"/>).</summary>
    public bool IsVisible => _scrollOffsetY.Value >= VisibilityHeight;

    /// <summary>Updates the observed vertical scroll offset (automatically invoked when bound to a scroll view).</summary>
    public void NotifyScrollOffset(float scrollOffsetY)
    {
        _scrollOffsetY.Value = MathF.Max(0f, scrollOffsetY);
    }

    private void OnTargetScrolled(float _, float offsetY) => NotifyScrollOffset(offsetY);

    private void AttachScrollView()
    {
        if (_subscribedToScrollView) return;
        var target = TargetScrollView;
        if (target is null && MountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            target = ScrollViewController.FindNearestForNode(arena, RootNode);
        }

        if (target is not null)
        {
            _effectiveScrollView = target;
            target.Scrolled += OnTargetScrolled;
            _subscribedToScrollView = true;
            _scrollOffsetY.Value = MathF.Max(0f, target.ScrollOffsetY);
            return;
        }

        if (MountedArena is { } fallbackArena && !RootNode.IsNone && fallbackArena.IsAlive(RootNode))
        {
            var scrollNode = ScrollViewController.FindNearestScrollableNode(fallbackArena, RootNode);
            if (!scrollNode.IsNone)
            {
                _fallbackArena = fallbackArena;
                _fallbackScrollNode = scrollNode;
                // Layout reports clamped offsets through the bounds listener; wheel/touch/programmatic scrolling only changes the offset.
                _fallbackBoundsListener = (bounds, _) => NotifyScrollOffset(bounds.ScrollOffsetY);
                _fallbackOffsetListener = OnTargetScrolled;
                LayoutStyleTable.AddScrollBoundsListener(fallbackArena, scrollNode, _fallbackBoundsListener);
                LayoutStyleTable.AddScrollOffsetListener(fallbackArena, scrollNode, _fallbackOffsetListener);
                _subscribedToScrollView = true;
                _scrollOffsetY.Value = MathF.Max(0f, LayoutStyleTable.GetScrollState(fallbackArena, scrollNode).ScrollOffsetY);
            }
        }
    }

    private void DetachScrollView()
    {
        if (!_subscribedToScrollView) return;
        if (_effectiveScrollView is not null)
        {
            _effectiveScrollView.Scrolled -= OnTargetScrolled;
            _effectiveScrollView = null;
        }
        // Uses the arena captured on attach: MountedArena is already cleared when unmount disposables run.
        if (!_fallbackScrollNode.IsNone && _fallbackArena is { } arena)
        {
            if (_fallbackBoundsListener is not null)
            {
                LayoutStyleTable.RemoveScrollBoundsListener(arena, _fallbackScrollNode, _fallbackBoundsListener);
            }
            if (_fallbackOffsetListener is not null)
            {
                LayoutStyleTable.RemoveScrollOffsetListener(arena, _fallbackScrollNode, _fallbackOffsetListener);
            }
        }
        _fallbackArena = null;
        _fallbackScrollNode = NodeId.None;
        _fallbackBoundsListener = null;
        _fallbackOffsetListener = null;
        _subscribedToScrollView = false;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _scrollOffsetY.Attach(ref disposables);
        if (TargetScrollView is not null)
        {
            _scrollOffsetY.Value = MathF.Max(0f, TargetScrollView.ScrollOffsetY);
        }
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        AttachScrollView();
        disposables.Add(new ActionDisposable(DetachScrollView));
        ApplyRootSemantics(ctx.Arena, rootNode, role: SemanticsRole.Button, name: !string.IsNullOrEmpty(Description) ? Description : "Back to top", isFocusable: true);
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
            // Ancestors finish mounting (and resolve their overflow styles) after their children, so look again once the tree is complete.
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
        var token = FloatButtonToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void HandleBackTopClick()
    {
        var target = _effectiveScrollView ?? TargetScrollView;
        if (target is not null)
        {
            target.ScrollTo(target.ScrollOffsetX, 0f, animated: CurrentTheme.Alias.Map.Seed.Motion);
        }
        else if (!_fallbackScrollNode.IsNone && MountedArena is { } arena && arena.IsAlive(_fallbackScrollNode))
        {
            var cur = LayoutStyleTable.GetScrollState(arena, _fallbackScrollNode);
            LayoutStyleTable.SetScrollOffset(arena, _fallbackScrollNode, cur.ScrollOffsetX, 0f);
            arena.MarkDirty(_fallbackScrollNode, DirtyFlags.Paint);
        }
        _scrollOffsetY.Value = 0f;
        OnClick?.Invoke();
    }
}

using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 Layout.Sider (<c>AntLayoutSider.wowui</c> + <c>AntLayoutSider.wowui.cs</c>)
/// supporting collapsible width switching, Light/Dark themes, responsive breakpoint auto-collapse,
/// and custom <c>trigger</c> slot override.
/// </summary>
public partial class AntLayoutSider
{
    private static readonly ushort ClassLayout = CssAtomRegistry.Intern("ant-layout");
    private static readonly ushort ClassLayoutHasSider = CssAtomRegistry.Intern("ant-layout-has-sider");
    private static readonly ushort ClassSider = CssAtomRegistry.Intern("ant-layout-sider");

    private readonly ScopedState<bool> _uncontrolledCollapsed = new(false);
    private bool _breakpointBroken;

    /// <summary>Effective collapsed state (controlled <see cref="Collapsed"/> takes precedence).</summary>
    public bool IsCollapsed => Collapsed ?? _uncontrolledCollapsed.Value;

    /// <summary>Computed logical width based on collapsed state.</summary>
    public float EffectiveWidth => IsCollapsed ? CollapsedWidth : Width;

    private AntIconName TriggerIconName
    {
        get
        {
            var pointRight = IsCollapsed ^ ReverseArrow;
            return pointRight ? AntIconName.Right : AntIconName.Left;
        }
    }

    /// <summary>Toggles or sets the collapsed state programmatically.</summary>
    public void SetCollapsed(bool collapsed, AntSiderCollapseType type = AntSiderCollapseType.ClickTrigger)
    {
        if (!Collapsed.HasValue)
        {
            _uncontrolledCollapsed.Value = collapsed;
        }
        OnCollapse?.Invoke(collapsed, type);
    }

    /// <summary>Evaluates <see cref="Breakpoint"/> against <paramref name="viewportWidth"/> and collapses when below threshold.</summary>
    public bool EvaluateBreakpoint(float viewportWidth)
    {
        if (!Breakpoint.HasValue) return false;
        var threshold = Breakpoint.Value switch
        {
            AntBreakpoint.Xs => 480f,
            AntBreakpoint.Sm => 576f,
            AntBreakpoint.Md => 768f,
            AntBreakpoint.Lg => 992f,
            AntBreakpoint.Xl => 1200f,
            AntBreakpoint.Xxl => 1600f,
            _ => 768f
        };

        var broken = viewportWidth < threshold;
        if (broken != _breakpointBroken)
        {
            _breakpointBroken = broken;
            OnBreakpoint?.Invoke(broken);
            SetCollapsed(broken, AntSiderCollapseType.Responsive);
        }
        return broken;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledCollapsed.Value = DefaultCollapsed;
        _uncontrolledCollapsed.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void OnMounted()
    {
        base.OnMounted();
        if (MountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            var parent = arena.GetTopology(RootNode).Parent;
            if (!parent.IsNone && arena.IsAlive(parent)
                && arena.HasClassAtom(parent, ClassLayout)
                && !arena.HasClassAtom(parent, ClassLayoutHasSider))
            {
                arena.ToggleClass(parent, ClassLayoutHasSider, true);
                StyleResolver.ResolveNode(arena, parent);
            }
        }
    }

    protected override void OnUnmounting()
    {
        // Runs before the base class drops MountedArena and while RootNode is still attached to its parent.
        if (MountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            var parent = arena.GetTopology(RootNode).Parent;
            if (!parent.IsNone && arena.IsAlive(parent)
                && arena.HasClassAtom(parent, ClassLayoutHasSider)
                && !HasOtherSider(arena, parent)
                && !IsHasSiderExplicit(arena, parent))
            {
                arena.ToggleClass(parent, ClassLayoutHasSider, false);
                StyleResolver.ResolveNode(arena, parent);
            }
        }
        base.OnUnmounting();
    }

    private bool HasOtherSider(NodeArena arena, NodeId layoutNode)
    {
        var child = arena.GetTopology(layoutNode).FirstChild;
        while (!child.IsNone && arena.IsAlive(child))
        {
            if (child != RootNode && arena.HasClassAtom(child, ClassSider))
            {
                return true;
            }
            child = arena.GetTopology(child).NextSibling;
        }
        return false;
    }

    /// <summary>True when the owning <see cref="AntLayout"/> requested the horizontal layout itself, so a sider leaving must not revert it.</summary>
    private static bool IsHasSiderExplicit(NodeArena arena, NodeId layoutNode)
    {
        var mounted = arena.MountedComponents;
        for (var i = 0; i < mounted.Count; i++)
        {
            if (mounted[i] is AntLayout layout && layout.RootNode == layoutNode)
            {
                return layout.HasSider;
            }
        }
        return false;
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var token = LayoutToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void HandleToggleClick() => SetCollapsed(!IsCollapsed, AntSiderCollapseType.ClickTrigger);
}

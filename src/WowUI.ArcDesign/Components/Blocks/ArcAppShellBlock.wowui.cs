using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Full application shell layout block (<c>ArcAppShellBlock.wowui</c> + <c>ArcAppShellBlock.wowui.cs</c>)
/// providing a collapsible navigation sidebar, top header bar with <c>header-actions</c> named slot,
/// and main workspace content slot.
/// </summary>
public partial class ArcAppShellBlock
{
    internal sealed record IndexedNav(ArcAppNavItem Item, bool IsActive);

    private IReadOnlyList<ArcAppNavItem> SafeNavItems => NavItems ?? Array.Empty<ArcAppNavItem>();

    private string? ResolvedActiveKey
    {
        get
        {
            if (!string.IsNullOrEmpty(ActiveNavKey)) return ActiveNavKey;
            var list = SafeNavItems;
            for (var i = 0; i < list.Count; i++)
            {
                if (!list[i].Disabled) return list[i].Key;
            }
            return list.Count > 0 ? list[0].Key : null;
        }
    }

    private string ActiveNavLabel
    {
        get
        {
            var key = ResolvedActiveKey;
            var list = SafeNavItems;
            if (key is not null)
            {
                for (var i = 0; i < list.Count; i++)
                {
                    if (string.Equals(list[i].Key, key, StringComparison.Ordinal))
                    {
                        return list[i].Label;
                    }
                }
            }
            return AppTitle;
        }
    }

    internal IndexedNav[] IndexedNavItems
    {
        get
        {
            var list = SafeNavItems;
            var activeKey = ResolvedActiveKey;
            var result = new IndexedNav[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                var item = list[i];
                result[i] = new IndexedNav(item, string.Equals(item.Key, activeKey, StringComparison.Ordinal));
            }
            return result;
        }
    }

    /// <summary>Activates navigation item <paramref name="key"/> (when enabled) and invokes <see cref="OnNavigate"/>.</summary>
    public void SelectNav(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        var list = SafeNavItems;
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].Key, key, StringComparison.Ordinal))
            {
                if (list[i].Disabled) return;
                break;
            }
        }
        ActiveNavKey = key;
        OnNavigate?.Invoke(key);
    }

    /// <summary>Toggles <see cref="SidebarCollapsed"/> and invokes <see cref="OnToggleSidebar"/>.</summary>
    public void ToggleSidebar()
    {
        var next = !SidebarCollapsed;
        SidebarCollapsed = next;
        OnToggleSidebar?.Invoke(next);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = AppTitle;
            _ = ActiveNavLabel;
            _ = SidebarCollapsed;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: string.IsNullOrWhiteSpace(AppTitle) ? "Application Shell" : AppTitle,
            value: ActiveNavLabel,
            helpText: SidebarCollapsed ? "Sidebar collapsed" : "Sidebar expanded");
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcBlockToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }
}

using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Single hierarchical trail node rendered inside <see cref="ArcBreadcrumb"/>.</summary>
public sealed record ArcBreadcrumbItem(
    string Key,
    string Label,
    string? Href = null,
    ArcIconName Icon = ArcIconName.None,
    bool Disabled = false,
    Action? OnClick = null);

/// <summary>
/// Arc Design breadcrumb navigation trail (<c>ArcBreadcrumb.wowui</c> + <c>ArcBreadcrumb.wowui.cs</c>)
/// supporting custom separators, icon prefixes, <see cref="MaxItems"/> middle-item ellipsis collapse/expand,
/// and clickable navigation callbacks.
/// </summary>
public partial class ArcBreadcrumb
{
    internal sealed record BreadcrumbEntry(
        string Key,
        int Index,
        bool IsLast,
        bool IsEllipsis,
        ArcBreadcrumbItem? Item);

    private readonly ArcScopedState<bool> _expanded = new(false);

    /// <summary>True when collapsed middle breadcrumb items have been expanded.</summary>
    public bool IsExpanded => _expanded.Value;

    /// <summary>Expands any collapsed middle breadcrumb items.</summary>
    public void Expand() => _expanded.Value = true;

    /// <summary>Collapses middle breadcrumb items again when <see cref="MaxItems"/> is active.</summary>
    public void Collapse() => _expanded.Value = false;

    /// <summary>Programmatically navigates to <paramref name="item"/>.</summary>
    public void Navigate(ArcBreadcrumbItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Disabled) return;
        item.OnClick?.Invoke();
        OnNavigate?.Invoke(item);
    }

    internal IReadOnlyList<BreadcrumbEntry> VisibleEntries
    {
        get
        {
            var src = Items;
            if (src is null || src.Count == 0) return Array.Empty<BreadcrumbEntry>();

            var max = MaxItems;
            if (max >= 2 && src.Count > max && !_expanded.Value)
            {
                var tailCount = Math.Max(1, max - 1);
                var result = new List<BreadcrumbEntry>(tailCount + 2)
                {
                    new($"item-0-{src[0].Key}", 0, false, false, src[0]),
                    new("ellipsis", 1, false, true, null)
                };

                var startTail = Math.Max(1, src.Count - tailCount);
                for (var i = startTail; i < src.Count; i++)
                {
                    var outIdx = result.Count;
                    result.Add(new BreadcrumbEntry(
                        $"item-{i}-{src[i].Key}",
                        outIdx,
                        i == src.Count - 1,
                        false,
                        src[i]));
                }
                return result;
            }

            var all = new BreadcrumbEntry[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                all[i] = new BreadcrumbEntry(
                    $"item-{i}-{src[i].Key}",
                    i,
                    i == src.Count - 1,
                    false,
                    src[i]);
            }
            return all;
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _expanded.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        ApplyRootSemantics(ctx.Arena, rootNode, role: SemanticsRole.Group, name: "Breadcrumb");
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcNavigationToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private void HandleItemClick(ArcBreadcrumbItem item, bool isLast)
    {
        if (isLast || item.Disabled) return;
        Navigate(item);
    }
}

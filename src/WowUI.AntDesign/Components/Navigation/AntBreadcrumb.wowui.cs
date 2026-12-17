using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Single trail item rendered by <see cref="AntBreadcrumb"/>.</summary>
public sealed record AntBreadcrumbItem(
    string Title,
    string? Href = null,
    AntIconName Icon = AntIconName.None,
    IReadOnlyList<AntMenuItem>? MenuItems = null,
    Action? OnClick = null)
{
    public bool HasDropdown => MenuItems is { Count: > 0 };
}

/// <summary>Ant Design v5 Breadcrumb (<c>AntBreadcrumb.wowui</c> + <c>AntBreadcrumb.wowui.cs</c>).</summary>
public partial class AntBreadcrumb
{
    internal sealed record IndexedBreadcrumb(string Key, int Index, bool IsLast, AntBreadcrumbItem Item);

    private readonly ScopedState<IReadOnlyList<AntBreadcrumbItem>> _items = new(Array.Empty<AntBreadcrumbItem>());

    /// <summary>Ordered breadcrumb trail items.</summary>
    public IReadOnlyList<AntBreadcrumbItem> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? Array.Empty<AntBreadcrumbItem>();
    }

    internal IReadOnlyList<IndexedBreadcrumb> IndexedItems
    {
        get
        {
            var src = _items.Value;
            var res = new IndexedBreadcrumb[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                res[i] = new IndexedBreadcrumb($"{i}:{src[i].Title}", i, i == src.Count - 1, src[i]);
            }
            return res;
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _items.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = BreadcrumbToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void HandleClick(AntBreadcrumbItem item)
    {
        item.OnClick?.Invoke();
        OnItemClick?.Invoke(item);
    }
}

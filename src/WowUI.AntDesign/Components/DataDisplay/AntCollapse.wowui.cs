using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Position of the expand chevron inside <see cref="AntCollapse"/> headers.</summary>
public enum AntCollapseIconPosition : byte
{
    Start = 0,
    End = 1
}

/// <summary>Single collapsible panel descriptor for <see cref="AntCollapse"/>.</summary>
public sealed record AntCollapseItem(
    string Key,
    string Label,
    string Content = "",
    string? ExtraText = null,
    bool Disabled = false,
    bool ShowArrow = true);

/// <summary>Ant Design v5 Collapse (<c>AntCollapse.wowui</c> + <c>AntCollapse.wowui.cs</c>).</summary>
public partial class AntCollapse
{
    internal sealed record CollapsePanelState(AntCollapseItem Item, bool IsActive);

    private readonly ScopedState<IReadOnlyList<AntCollapseItem>> _items = new(Array.Empty<AntCollapseItem>());
    private readonly ScopedState<string[]> _activeKeys = new(Array.Empty<string>());

    /// <summary>Collapsible panel items.</summary>
    public IReadOnlyList<AntCollapseItem> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? Array.Empty<AntCollapseItem>();
    }

    /// <summary>Currently expanded panel keys.</summary>
    public IReadOnlyList<string> ActiveKeys
    {
        get => _activeKeys.Value;
        set => _activeKeys.Value = value is null ? Array.Empty<string>() : [.. value];
    }

    internal IReadOnlyList<CollapsePanelState> Panels
    {
        get
        {
            var src = _items.Value;
            var active = _activeKeys.Value;
            var res = new CollapsePanelState[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                res[i] = new CollapsePanelState(src[i], Array.IndexOf(active, src[i].Key) >= 0);
            }
            return res;
        }
    }

    /// <summary>Toggles expansion of panel <paramref name="key"/> (respecting <see cref="Accordion"/> and disabled state).</summary>
    public void ToggleKey(string key)
    {
        var src = _items.Peek();
        for (var i = 0; i < src.Count; i++)
        {
            if (string.Equals(src[i].Key, key, StringComparison.Ordinal) && src[i].Disabled)
            {
                return;
            }
        }

        var current = _activeKeys.Peek();
        var isOpen = Array.IndexOf(current, key) >= 0;
        string[] next;
        if (Accordion)
        {
            next = isOpen ? Array.Empty<string>() : [key];
        }
        else
        {
            var list = new List<string>(current);
            if (isOpen) list.Remove(key);
            else list.Add(key);
            next = list.ToArray();
        }

        _activeKeys.Value = next;
        OnChange?.Invoke(next);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _items.Attach(ref disposables);
        _activeKeys.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        ApplyRootSemantics(ctx.Arena, rootNode, role: SemanticsRole.Group, name: "Collapse");
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = CollapseToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}

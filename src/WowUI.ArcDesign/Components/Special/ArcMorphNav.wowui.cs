using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Expandable morphing navigation bar with sub-panel preview (<c>ArcMorphNav.wowui</c> + <c>ArcMorphNav.wowui.cs</c>),
/// supporting active section highlighting, collapsible preview surface, quick-jump grid, and keyboard navigation.
/// </summary>
public partial class ArcMorphNav
{
    internal readonly record struct MorphNavView(int Index, bool Active, ArcSpecialTabItem Item);

    /// <summary>Effective active navigation item key.</summary>
    public string? EffectiveActiveKey
    {
        get
        {
            var items = Items;
            if (items is null || items.Count == 0) return null;
            if (!string.IsNullOrEmpty(ActiveKey))
            {
                for (var i = 0; i < items.Count; i++)
                {
                    if (string.Equals(items[i].Key, ActiveKey, StringComparison.Ordinal))
                    {
                        return items[i].Key;
                    }
                }
            }
            for (var i = 0; i < items.Count; i++)
            {
                if (!items[i].Disabled) return items[i].Key;
            }
            return items[0].Key;
        }
    }

    /// <summary>Currently active navigation item descriptor, or <see langword="null"/> when empty.</summary>
    public ArcSpecialTabItem? ActiveItem
    {
        get
        {
            var items = Items;
            var key = EffectiveActiveKey;
            if (items is null || key is null) return null;
            for (var i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Key, key, StringComparison.Ordinal))
                {
                    return items[i];
                }
            }
            return null;
        }
    }

    private bool HasActiveItem => ActiveItem is not null;
    private ArcIconName ActiveItemIcon => ActiveItem?.Icon ?? ArcIconName.None;
    private string ActiveItemLabel => ActiveItem?.Label ?? string.Empty;
    private string? ActiveItemDescription => ActiveItem?.Description;

    internal MorphNavView[] NavItems
    {
        get
        {
            var items = Items;
            if (items is null || items.Count == 0) return Array.Empty<MorphNavView>();
            var active = EffectiveActiveKey;
            var arr = new MorphNavView[items.Count];
            for (var i = 0; i < items.Count; i++)
            {
                arr[i] = new MorphNavView(i, string.Equals(items[i].Key, active, StringComparison.Ordinal), items[i]);
            }
            return arr;
        }
    }

    /// <summary>Navigates to the enabled item matching <paramref name="key"/> and invokes <see cref="OnNavigate"/>.</summary>
    public bool Navigate(string key)
    {
        var items = Items;
        if (items is null || string.IsNullOrEmpty(key)) return false;

        for (var i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i].Key, key, StringComparison.Ordinal))
            {
                if (items[i].Disabled) return false;
                ActiveKey = key;
                OnNavigate?.Invoke(key);
                return true;
            }
        }
        return false;
    }

    /// <summary>Toggles the expanded sub-panel preview open or closed.</summary>
    public void ToggleExpanded() => Expanded = !Expanded;

    /// <summary>Expands the navigation sub-panel preview.</summary>
    public void Expand() => Expanded = true;

    /// <summary>Collapses the navigation sub-panel preview.</summary>
    public void Collapse() => Expanded = false;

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
            _ = Items;
            _ = ActiveKey;
            _ = Expanded;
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
        var token = ArcSpecialToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Morph Navigation",
            value: EffectiveActiveKey,
            isEnabled: true);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Escape && Expanded)
        {
            Collapse();
            evt.PreventDefault();
            return;
        }

        var items = Items;
        if (items is null || items.Count == 0) return;

        var step = key switch
        {
            VirtualKey.Right => 1,
            VirtualKey.Left => -1,
            _ => 0
        };
        if (step == 0) return;

        var cur = -1;
        var active = EffectiveActiveKey;
        for (var i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i].Key, active, StringComparison.Ordinal))
            {
                cur = i;
                break;
            }
        }

        var start = cur < 0 ? (step > 0 ? 0 : items.Count - 1) : (cur + step + items.Count) % items.Count;
        for (var attempt = 0; attempt < items.Count; attempt++)
        {
            var idx = (start + attempt * step + items.Count * 2) % items.Count;
            if (!items[idx].Disabled)
            {
                _ = Navigate(items[idx].Key);
                evt.PreventDefault();
                return;
            }
        }
    }
}

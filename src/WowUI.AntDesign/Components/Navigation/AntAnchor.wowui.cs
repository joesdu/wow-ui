using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Orientation of <see cref="AntAnchor"/>.</summary>
public enum AntAnchorDirection : byte
{
    Vertical = 0,
    Horizontal = 1
}

/// <summary>Single navigation link item inside <see cref="AntAnchor"/>.</summary>
public sealed record AntAnchorItem(
    string Key,
    string Href,
    string Title,
    IReadOnlyList<AntAnchorItem>? Children = null);

/// <summary>
/// Ant Design v5 Anchor (<c>AntAnchor.wowui</c> + <c>AntAnchor.wowui.cs</c>)
/// supporting vertical nested hierarchies, horizontal tabs, scroll-spy active key tracking, and click callbacks.
/// </summary>
public partial class AntAnchor
{
    internal sealed record FlatAnchorEntry(AntAnchorItem Item, int Depth)
    {
        public EdgeInsets IndentPadding => new(4f, 8f, 4f, 12f + Depth * 14f);
    }

    private readonly ScopedState<IReadOnlyList<AntAnchorItem>> _items = new(Array.Empty<AntAnchorItem>());
    private readonly ScopedState<string> _activeKey = new(string.Empty);

    /// <summary>Anchor navigation items (may contain nested <see cref="AntAnchorItem.Children"/>).</summary>
    public IReadOnlyList<AntAnchorItem> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? Array.Empty<AntAnchorItem>();
    }

    /// <summary>Currently highlighted anchor item key.</summary>
    public string ActiveKey
    {
        get => _activeKey.Value;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_activeKey.Peek(), next, StringComparison.Ordinal)) return;
            _activeKey.Value = next;
            OnChange?.Invoke(next);
        }
    }

    internal IReadOnlyList<FlatAnchorEntry> FlattenedItems
    {
        get
        {
            var source = _items.Value;
            var list = new List<FlatAnchorEntry>(source.Count);
            Flatten(source, 0, list);
            return list;
        }
    }

    /// <summary>Computes and activates the nearest anchor section matching <paramref name="scrollOffsetY"/>.</summary>
    public string UpdateActiveForScroll(float scrollOffsetY, IReadOnlyDictionary<string, float> sectionTopOffsets)
    {
        ArgumentNullException.ThrowIfNull(sectionTopOffsets);
        var threshold = scrollOffsetY + OffsetTop + Bounds;
        string? bestKey = null;
        var bestTop = float.NegativeInfinity;

        var flat = FlattenedItems;
        for (var i = 0; i < flat.Count; i++)
        {
            var item = flat[i].Item;
            if ((sectionTopOffsets.TryGetValue(item.Key, out var top) || sectionTopOffsets.TryGetValue(item.Href, out top))
                && top <= threshold
                && top >= bestTop)
            {
                bestTop = top;
                bestKey = item.Key;
            }
        }

        if (bestKey is not null)
        {
            ActiveKey = bestKey;
        }
        return ActiveKey;
    }

    /// <summary>Selects an anchor item programmatically.</summary>
    public void SelectItem(AntAnchorItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        ActiveKey = item.Key;
        OnClick?.Invoke(item);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _items.Attach(ref disposables);
        _activeKey.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        ApplyRootSemantics(ctx.Arena, rootNode, role: SemanticsRole.List, name: "Anchor");
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = AnchorToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void Flatten(IReadOnlyList<AntAnchorItem> items, int depth, List<FlatAnchorEntry> dest)
    {
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            dest.Add(new FlatAnchorEntry(item, Direction == AntAnchorDirection.Horizontal ? 0 : depth));
            if (Direction == AntAnchorDirection.Vertical && item.Children is { Count: > 0 })
            {
                Flatten(item.Children, depth + 1, dest);
            }
        }
    }
}

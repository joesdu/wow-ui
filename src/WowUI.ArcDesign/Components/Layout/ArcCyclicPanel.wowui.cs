using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Projected slot entry rendered inside <see cref="ArcCyclicPanel"/>.</summary>
public readonly record struct ArcCyclicSlotItem(int SlotOffset, int ItemIndex, string Label, bool IsActive);

/// <summary>
/// Cyclic wrap-around item container (<c>ArcCyclicPanel.wowui</c> + <c>ArcCyclicPanel.wowui.cs</c>)
/// presenting a rotating window of <see cref="VisibleCount"/> items with modulo next/previous wrap-around
/// and a default <c>&lt;slot /&gt;</c> for supplementary content.
/// </summary>
public partial class ArcCyclicPanel
{
    /// <summary>Total number of items currently configured.</summary>
    public int ItemCount => Items?.Count ?? 0;

    /// <summary>Active zero-based index normalized into <c>[0, ItemCount - 1]</c>, or <c>0</c> when empty.</summary>
    public int NormalizedActiveIndex => NormalizeIndex(ActiveIndex, ItemCount);

    /// <summary>Cyclic window of up to <see cref="VisibleCount"/> visible items starting from <see cref="NormalizedActiveIndex"/>.</summary>
    public IReadOnlyList<ArcCyclicSlotItem> VisibleItems
    {
        get
        {
            var src = Items;
            if (src is null || src.Count == 0)
            {
                return Array.Empty<ArcCyclicSlotItem>();
            }

            var count = src.Count;
            var start = NormalizeIndex(ActiveIndex, count);
            var take = Math.Min(Math.Max(1, VisibleCount), count);
            var list = new ArcCyclicSlotItem[take];
            for (var i = 0; i < take; i++)
            {
                var idx = (start + i) % count;
                list[i] = new ArcCyclicSlotItem(i, idx, src[idx] ?? string.Empty, IsActive: i == 0);
            }
            return list;
        }
    }

    /// <summary>Rotates forward by one item with cyclic wrap-around and invokes <see cref="OnActiveIndexChange"/>.</summary>
    public void Next()
    {
        var count = ItemCount;
        if (count == 0) return;
        GoTo(NormalizeIndex(ActiveIndex, count) + 1);
    }

    /// <summary>Rotates backward by one item with cyclic wrap-around and invokes <see cref="OnActiveIndexChange"/>.</summary>
    public void Previous()
    {
        var count = ItemCount;
        if (count == 0) return;
        GoTo(NormalizeIndex(ActiveIndex, count) - 1);
    }

    /// <summary>Rotates directly to <paramref name="index"/> (wrapped modulo <see cref="ItemCount"/>).</summary>
    public void GoTo(int index)
    {
        var count = ItemCount;
        if (count == 0) return;

        var normalized = NormalizeIndex(index, count);
        var previous = NormalizeIndex(ActiveIndex, count);
        ActiveIndex = normalized;
        if (normalized != previous)
        {
            OnActiveIndexChange?.Invoke(normalized);
        }
    }

    private static int NormalizeIndex(int index, int count)
    {
        if (count <= 0) return 0;
        var mod = index % count;
        return mod < 0 ? mod + count : mod;
    }

    private void HandleKeyDown(RoutedEvent e)
    {
        var key = (VirtualKey)e.KeyCode;
        if (key is VirtualKey.Right or VirtualKey.Down)
        {
            e.PreventDefault();
            Next();
        }
        else if (key is VirtualKey.Left or VirtualKey.Up)
        {
            e.PreventDefault();
            Previous();
        }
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
            _ = Items;
            _ = ActiveIndex;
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
        var alias = theme.Alias;
        var globalPatch = config?.GlobalTokenOverride ?? default;
        var token = ArcLayoutToken.FromAlias(in alias, in globalPatch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, globalPatch.GetHash());
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;
        var count = ItemCount;
        var val = count > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{NormalizedActiveIndex + 1} / {count}")
            : "Empty";
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Cyclic Panel", value: val);
    }
}

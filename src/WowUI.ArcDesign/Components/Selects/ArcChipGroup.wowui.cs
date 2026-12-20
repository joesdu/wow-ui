using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Selectable filter chip descriptor for <see cref="ArcChipGroup"/>.</summary>
public readonly record struct ArcChipItem(
    string Key,
    string Label,
    ArcIconName Icon = ArcIconName.None,
    bool Disabled = false);

/// <summary>
/// Wrap-layout selectable chip/tag filter group (<c>ArcChipGroup.wowui</c> + <c>ArcChipGroup.wowui.cs</c>)
/// supporting single or multi-selection, icons, and optional removable chips.
/// </summary>
public partial class ArcChipGroup
{
    internal readonly record struct ChipRow(ArcChipItem Item, bool IsSelected);

    internal IReadOnlyList<ChipRow> ChipRows
    {
        get
        {
            var items = Items;
            if (items is null || items.Count == 0) return Array.Empty<ChipRow>();
            var selected = new HashSet<string>(SelectedKeys ?? Array.Empty<string>(), StringComparer.Ordinal);
            var rows = new ChipRow[items.Count];
            for (var i = 0; i < items.Count; i++)
            {
                rows[i] = new ChipRow(items[i], selected.Contains(items[i].Key));
            }
            return rows;
        }
    }

    /// <summary>Toggles selection for <paramref name="key"/> according to <see cref="Multiple"/>.</summary>
    public void ToggleKey(string key)
    {
        if (Disabled || string.IsNullOrEmpty(key) || IsItemDisabled(key)) return;
        var existing = SelectedKeys ?? Array.Empty<string>();

        if (!Multiple)
        {
            var alreadySelected = existing.Count == 1 && string.Equals(existing[0], key, StringComparison.Ordinal);
            var singleNext = alreadySelected ? Array.Empty<string>() : new[] { key };
            SelectedKeys = singleNext;
            OnSelectionChange?.Invoke(singleNext);
            return;
        }

        var next = new List<string>(existing.Count + 1);
        var removed = false;
        for (var i = 0; i < existing.Count; i++)
        {
            if (string.Equals(existing[i], key, StringComparison.Ordinal))
            {
                removed = true;
            }
            else
            {
                next.Add(existing[i]);
            }
        }
        if (!removed)
        {
            next.Add(key);
        }
        SelectedKeys = next;
        OnSelectionChange?.Invoke(next);
    }

    /// <summary>Removes <paramref name="key"/> from the group and notifies <see cref="OnRemove"/>.</summary>
    public void RemoveKey(string key)
    {
        if (Disabled || !Removable || string.IsNullOrEmpty(key) || IsItemDisabled(key)) return;
        var existing = SelectedKeys;
        if (existing is { Count: > 0 })
        {
            var nextSel = new List<string>(existing.Count);
            var changed = false;
            for (var i = 0; i < existing.Count; i++)
            {
                if (string.Equals(existing[i], key, StringComparison.Ordinal))
                {
                    changed = true;
                }
                else
                {
                    nextSel.Add(existing[i]);
                }
            }
            if (changed)
            {
                SelectedKeys = nextSel;
                OnSelectionChange?.Invoke(nextSel);
            }
        }
        if (OnRemove is null && Items is { Count: > 0 } currentItems)
        {
            var remaining = new List<ArcChipItem>(currentItems.Count);
            for (var i = 0; i < currentItems.Count; i++)
            {
                if (!string.Equals(currentItems[i].Key, key, StringComparison.Ordinal))
                {
                    remaining.Add(currentItems[i]);
                }
            }
            if (remaining.Count != currentItems.Count)
            {
                Items = remaining;
            }
        }
        OnRemove?.Invoke(key);
    }

    private bool IsItemDisabled(string key)
    {
        var items = Items;
        if (items is null) return false;
        for (var i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i].Key, key, StringComparison.Ordinal))
            {
                return items[i].Disabled;
            }
        }
        return false;
    }

    /// <summary>Clears all selected chip keys.</summary>
    public void ClearSelection()
    {
        if (Disabled) return;
        SelectedKeys = Array.Empty<string>();
        OnSelectionChange?.Invoke(Array.Empty<string>());
    }

    private Action<RoutedEvent> CreateRemoveHandler(string key) => evt =>
    {
        evt.StopPropagation();
        RemoveKey(key);
    };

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
            if (!arena.IsAlive(rootNode)) return;
            var count = SelectedKeys?.Count ?? 0;
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "ChipGroup",
                value: string.Format(CultureInfo.InvariantCulture, "{0} selected", count),
                isEnabled: !Disabled);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var globalToken = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcSelectToken.FromGlobal(in globalToken);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }
}

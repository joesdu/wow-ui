using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Toggle button item descriptor for <see cref="ArcToggleGroup"/>.</summary>
public sealed record ArcToggleItem(
    string Key,
    string Label = "",
    ArcIconName Icon = ArcIconName.None,
    bool Disabled = false);

/// <summary>
/// Single- or multi-select toggle button group (<c>ArcToggleGroup.wowui</c> + <c>ArcToggleGroup.wowui.cs</c>)
/// supporting icon/label toggles, attached or spaced layout, keyboard arrow navigation, and deterministic selection ordering.
/// </summary>
public partial class ArcToggleGroup
{
    internal readonly record struct ToggleItemView(
        string Key,
        string Label,
        ArcIconName Icon,
        bool Selected,
        bool Disabled);

    /// <summary>When <see langword="false"/> in single-select mode, prevents deselecting the last active toggle.</summary>
    public bool AllowEmpty { get; set; } = true;

    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    private float ResolvedIconSize => Size switch
    {
        ArcControlSize.Small => 13f,
        ArcControlSize.Large => 18f,
        _ => 15f
    };

    internal IReadOnlyList<ToggleItemView> ItemViews
    {
        get
        {
            var items = Items;
            if (items is null || items.Count == 0) return Array.Empty<ToggleItemView>();

            var selected = SelectedKeys;
            var groupDisabled = EffectiveDisabled;
            var views = new ToggleItemView[items.Count];
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                views[i] = new ToggleItemView(
                    item.Key,
                    item.Label,
                    item.Icon,
                    ContainsKey(selected, item.Key),
                    groupDisabled || item.Disabled);
            }
            return views;
        }
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="key"/> is currently selected.</summary>
    public bool IsSelected(string key) => ContainsKey(SelectedKeys, key);

    /// <summary>Toggles selection state for <paramref name="key"/> and invokes <see cref="OnSelectionChange"/>.</summary>
    public bool ToggleKey(string key)
    {
        if (EffectiveDisabled || string.IsNullOrEmpty(key)) return false;
        var items = Items;
        if (items is null || items.Count == 0) return false;

        ArcToggleItem? target = null;
        for (var i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i].Key, key, StringComparison.Ordinal))
            {
                target = items[i];
                break;
            }
        }
        if (target is null || target.Disabled) return false;

        var current = SelectedKeys;
        var wasSelected = ContainsKey(current, key);
        string[] next;

        if (Multiple)
        {
            var list = new List<string>(items.Count);
            for (var i = 0; i < items.Count; i++)
            {
                var k = items[i].Key;
                var include = string.Equals(k, key, StringComparison.Ordinal)
                    ? !wasSelected
                    : ContainsKey(current, k);
                if (include) list.Add(k);
            }
            next = list.Count == 0 ? Array.Empty<string>() : list.ToArray();
        }
        else
        {
            if (wasSelected)
            {
                if (!AllowEmpty) return false;
                next = Array.Empty<string>();
            }
            else
            {
                next = [key];
            }
        }

        SelectedKeys = next;
        OnSelectionChange?.Invoke(next);
        return true;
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
            if (!arena.IsAlive(rootNode)) return;
            var keys = SelectedKeys;
            var valueText = keys is not null && keys.Count > 0 ? string.Join(",", keys) : string.Empty;
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "Toggle Group",
                value: valueText,
                isEnabled: !EffectiveDisabled);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var patch = config?.GlobalTokenOverride ?? default;
        var token = ArcToggleToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (EffectiveDisabled || Multiple) return;
        var items = Items;
        if (items is null || items.Count == 0) return;

        var key = (VirtualKey)evt.KeyCode;
        var step = key switch
        {
            VirtualKey.Right or VirtualKey.Down => 1,
            VirtualKey.Left or VirtualKey.Up => -1,
            _ => 0
        };
        if (step == 0) return;

        var curIdx = -1;
        var current = SelectedKeys;
        for (var i = 0; i < items.Count; i++)
        {
            if (ContainsKey(current, items[i].Key)) { curIdx = i; break; }
        }

        for (var attempt = 1; attempt <= items.Count; attempt++)
        {
            var nextIdx = (curIdx + step * attempt + items.Count * 2) % items.Count;
            if (!items[nextIdx].Disabled)
            {
                _ = ToggleKey(items[nextIdx].Key);
                evt.PreventDefault();
                return;
            }
        }
    }

    private static bool ContainsKey(IReadOnlyList<string>? list, string key)
    {
        if (list is null || list.Count == 0) return false;
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i], key, StringComparison.Ordinal)) return true;
        }
        return false;
    }
}

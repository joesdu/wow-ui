using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Translucent frosted floating menu panel (<c>ArcGlassMenu.wowui</c> + <c>ArcGlassMenu.wowui.cs</c>)
/// supporting icons, descriptions, shortcut chips, dividers, danger items, and full keyboard navigation.
/// </summary>
public partial class ArcGlassMenu
{
    internal readonly record struct GlassMenuRowView(
        string Key,
        string Label,
        ArcIconName Icon,
        string? Shortcut,
        string? Description,
        bool Danger,
        bool Disabled,
        bool IsDivider,
        bool Selected);

    private readonly ArcScopedState<string?> _uncontrolledKey = new(null);

    /// <summary>Effective selected item key combining controlled <see cref="SelectedKey"/> and internal selection.</summary>
    public string? EffectiveSelectedKey => SelectedKey ?? _uncontrolledKey.Value;

    internal GlassMenuRowView[] MenuRows
    {
        get
        {
            var src = Items;
            if (src is null || src.Count == 0) return Array.Empty<GlassMenuRowView>();

            var active = EffectiveSelectedKey;
            var rows = new GlassMenuRowView[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var item = src[i];
                var key = string.IsNullOrEmpty(item.Key)
                    ? string.Concat("divider-", i.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    : item.Key;
                rows[i] = new GlassMenuRowView(
                    key,
                    item.Label,
                    item.Icon,
                    item.Shortcut,
                    item.Description,
                    item.Danger,
                    item.Disabled,
                    item.IsDivider,
                    !item.IsDivider && string.Equals(item.Key, active, StringComparison.Ordinal));
            }
            return rows;
        }
    }

    /// <summary>Selects the enabled menu item identified by <paramref name="key"/> and invokes <see cref="OnSelect"/>.</summary>
    public bool SelectItem(string key)
    {
        var items = Items;
        if (items is null || string.IsNullOrEmpty(key)) return false;

        ArcSpecialMenuItem? target = null;
        for (var i = 0; i < items.Count; i++)
        {
            if (!items[i].IsDivider && string.Equals(items[i].Key, key, StringComparison.Ordinal))
            {
                target = items[i];
                break;
            }
        }
        if (target is null || target.Disabled) return false;

        _uncontrolledKey.Value = key;
        SelectedKey = key;
        OnSelect?.Invoke(key);
        return true;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledKey.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Items;
            _ = SelectedKey;
            _ = _uncontrolledKey.Value;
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
            role: SemanticsRole.List,
            name: "Glass Menu",
            value: EffectiveSelectedKey,
            isEnabled: true);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var items = Items;
        if (items is null || items.Count == 0) return;

        var key = (VirtualKey)evt.KeyCode;
        var active = EffectiveSelectedKey;
        var currentIdx = -1;
        for (var i = 0; i < items.Count; i++)
        {
            if (!items[i].IsDivider && string.Equals(items[i].Key, active, StringComparison.Ordinal))
            {
                currentIdx = i;
                break;
            }
        }

        if (key == VirtualKey.Home)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (!items[i].IsDivider && !items[i].Disabled)
                {
                    _ = SelectItem(items[i].Key);
                    evt.PreventDefault();
                    return;
                }
            }
            return;
        }

        if (key == VirtualKey.End)
        {
            for (var i = items.Count - 1; i >= 0; i--)
            {
                if (!items[i].IsDivider && !items[i].Disabled)
                {
                    _ = SelectItem(items[i].Key);
                    evt.PreventDefault();
                    return;
                }
            }
            return;
        }

        var step = key switch
        {
            VirtualKey.Down => 1,
            VirtualKey.Up => -1,
            _ => 0
        };
        if (step == 0) return;

        var start = currentIdx < 0 ? (step > 0 ? 0 : items.Count - 1) : (currentIdx + step + items.Count) % items.Count;
        for (var attempt = 0; attempt < items.Count; attempt++)
        {
            var idx = (start + attempt * step + items.Count * 2) % items.Count;
            if (!items[idx].IsDivider && !items[idx].Disabled)
            {
                _ = SelectItem(items[idx].Key);
                evt.PreventDefault();
                return;
            }
        }
    }
}

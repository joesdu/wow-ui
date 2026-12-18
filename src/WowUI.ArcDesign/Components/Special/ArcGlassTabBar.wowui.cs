using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Frosted translucent tab navigation bar (<c>ArcGlassTabBar.wowui</c> + <c>ArcGlassTabBar.wowui.cs</c>)
/// with top specular sheen, frosted active pill highlight, accent underline indicator, badges, and keyboard navigation.
/// </summary>
public partial class ArcGlassTabBar
{
    internal readonly record struct GlassTabView(int Index, bool Active, ArcSpecialTabItem Item);

    private readonly ArcScopedState<string?> _uncontrolledKey = new(null);

    /// <summary>Effective active tab key resolved from <see cref="ActiveKey"/> or first enabled tab.</summary>
    public string? EffectiveActiveKey => ResolveActiveKey(Items, ActiveKey ?? _uncontrolledKey.Value);

    internal GlassTabView[] TabViews
    {
        get
        {
            var items = Items;
            if (items is null || items.Count == 0) return Array.Empty<GlassTabView>();

            var active = EffectiveActiveKey;
            var arr = new GlassTabView[items.Count];
            for (var i = 0; i < items.Count; i++)
            {
                arr[i] = new GlassTabView(i, string.Equals(items[i].Key, active, StringComparison.Ordinal), items[i]);
            }
            return arr;
        }
    }

    /// <summary>Selects the enabled tab identified by <paramref name="key"/> and notifies <see cref="OnChange"/>.</summary>
    public bool SelectTab(string key)
    {
        var items = Items;
        if (items is null || string.IsNullOrEmpty(key)) return false;

        ArcSpecialTabItem? target = null;
        for (var i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i].Key, key, StringComparison.Ordinal))
            {
                target = items[i];
                break;
            }
        }
        if (target is null || target.Disabled) return false;

        var prev = EffectiveActiveKey;
        _uncontrolledKey.Value = key;
        ActiveKey = key;
        if (!string.Equals(prev, key, StringComparison.Ordinal))
        {
            OnChange?.Invoke(key);
        }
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
            _ = ActiveKey;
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
            role: SemanticsRole.Tab,
            name: "Glass Tab Bar",
            value: EffectiveActiveKey,
            isEnabled: true);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var items = Items;
        if (items is null || items.Count == 0) return;

        var key = (VirtualKey)evt.KeyCode;
        var active = EffectiveActiveKey;
        var cur = -1;
        for (var i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i].Key, active, StringComparison.Ordinal))
            {
                cur = i;
                break;
            }
        }

        if (key == VirtualKey.Home)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (!items[i].Disabled)
                {
                    _ = SelectTab(items[i].Key);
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
                if (!items[i].Disabled)
                {
                    _ = SelectTab(items[i].Key);
                    evt.PreventDefault();
                    return;
                }
            }
            return;
        }

        var step = key switch
        {
            VirtualKey.Right => 1,
            VirtualKey.Left => -1,
            _ => 0
        };
        if (step == 0) return;

        var start = cur < 0 ? (step > 0 ? 0 : items.Count - 1) : (cur + step + items.Count) % items.Count;
        for (var attempt = 0; attempt < items.Count; attempt++)
        {
            var idx = (start + attempt * step + items.Count * 2) % items.Count;
            if (!items[idx].Disabled)
            {
                _ = SelectTab(items[idx].Key);
                evt.PreventDefault();
                return;
            }
        }
    }

    private static string? ResolveActiveKey(IReadOnlyList<ArcSpecialTabItem>? items, string? candidate)
    {
        if (items is null || items.Count == 0) return null;
        if (!string.IsNullOrEmpty(candidate))
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Key, candidate, StringComparison.Ordinal) && !items[i].Disabled)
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

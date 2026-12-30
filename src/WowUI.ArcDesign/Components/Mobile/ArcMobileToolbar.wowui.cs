using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Single action button descriptor displayed inside <see cref="ArcMobileToolbar"/>.</summary>
public sealed record ArcMobileToolbarItem(
    string Key,
    string Label = "",
    ArcIconName Icon = ArcIconName.None,
    bool Active = false,
    bool Destructive = false,
    bool Disabled = false);

/// <summary>
/// Bottom or top mobile action toolbar (<c>ArcMobileToolbar.wowui</c> + <c>ArcMobileToolbar.wowui.cs</c>)
/// with touch-sized icon/label buttons, compact icon-only mode, active/destructive states,
/// and keyboard arrow focus navigation.
/// </summary>
public partial class ArcMobileToolbar
{
    private static readonly ArcMobileToolbarItem[] EmptyItems = [];

    private NodeId _barNode = NodeId.None;
    private int _focusedIndex;

    /// <summary>Optional <see cref="FocusManager"/> updated when navigating toolbar actions with keyboard arrows.</summary>
    public FocusManager? FocusManager { get; set; }

    private IReadOnlyList<ArcMobileToolbarItem> EffectiveItems => Items ?? EmptyItems;

    private float EffectiveIconSize => Compact ? 18f : 20f;

    /// <summary>Triggers the enabled toolbar item identified by <paramref name="key"/> via <see cref="OnItemClick"/>.</summary>
    public void TriggerItem(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        var items = Items;
        if (items is null) return;

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (string.Equals(item.Key, key, StringComparison.Ordinal))
            {
                if (item.Disabled) return;
                _focusedIndex = i;
                OnItemClick?.Invoke(key);
                return;
            }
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
            _ = Compact;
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
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcMobileToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Mobile toolbar",
            isEnabled: true);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var items = Items;
        if (items is null || items.Count == 0) return;

        var key = (VirtualKey)evt.KeyCode;
        switch (key)
        {
            case VirtualKey.Right:
                StepFocus(items, +1);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Left:
                StepFocus(items, -1);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Home:
                FocusEdge(items, fromStart: true);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.End:
                FocusEdge(items, fromStart: false);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
        }
    }

    private void StepFocus(IReadOnlyList<ArcMobileToolbarItem> items, int delta)
    {
        var count = items.Count;
        var start = (((_focusedIndex + delta) % count) + count) % count;
        for (var step = 0; step < count; step++)
        {
            var idx = (((start + (step * (delta >= 0 ? 1 : -1))) % count) + count) % count;
            if (!items[idx].Disabled)
            {
                _focusedIndex = idx;
                FocusButtonIndex(idx);
                return;
            }
        }
    }

    private void FocusEdge(IReadOnlyList<ArcMobileToolbarItem> items, bool fromStart)
    {
        if (fromStart)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (!items[i].Disabled)
                {
                    _focusedIndex = i;
                    FocusButtonIndex(i);
                    return;
                }
            }
        }
        else
        {
            for (var i = items.Count - 1; i >= 0; i--)
            {
                if (!items[i].Disabled)
                {
                    _focusedIndex = i;
                    FocusButtonIndex(i);
                    return;
                }
            }
        }
    }

    private void FocusButtonIndex(int targetIndex)
    {
        if (MountedArena is not { } arena || _barNode.IsNone || !arena.IsAlive(_barNode))
        {
            return;
        }
        var fm = FocusManager ?? WowUI.Controls.PortalOverlayManager.TryGetForArena(arena)?.FocusManager;
        if (fm is null)
        {
            return;
        }

        var idx = 0;
        var child = arena.GetTopology(_barNode).FirstChild;
        while (!child.IsNone)
        {
            if (idx == targetIndex && arena.IsAlive(child) && arena.IsFocusable(child))
            {
                _ = fm.Focus(child);
                return;
            }
            idx++;
            child = arena.GetTopology(child).NextSibling;
        }
    }
}

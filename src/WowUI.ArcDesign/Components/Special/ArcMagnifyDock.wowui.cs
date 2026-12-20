using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// macOS-style spring magnifying icon dock (<c>ArcMagnifyDock.wowui</c> + <c>ArcMagnifyDock.wowui.cs</c>)
/// computing smooth cosine proximity magnification across neighboring items, vertical lift, hover tooltip pill,
/// active indicator dot, badge counters, and Left/Right/Enter keyboard navigation.
/// </summary>
public partial class ArcMagnifyDock
{
    internal readonly record struct MagnifyDockEntry(
        int Index,
        ArcDockIconItem Item,
        bool Active,
        float Scale,
        float LiftY,
        ColorRgba TileBg);

    private readonly ArcScopedState<int> _themeRev = new(0);
    private NodeId _tooltipNode = NodeId.None;

    /// <summary>Sanitized peak magnification factor clamped to <c>[1.0, 2.2]</c>.</summary>
    public float EffectiveMagnificationScale
        => Math.Clamp(ArcSpecialVectorHelper.SanitizeFloat(MagnificationScale, 1.45f), 1f, 2.2f);

    /// <summary>Label of the currently hovered dock icon, or empty string when none is hovered.</summary>
    public string HoveredLabel
    {
        get
        {
            var items = Items;
            var idx = HoveredIndex;
            return items is not null && (uint)idx < (uint)items.Count ? items[idx].Label : string.Empty;
        }
    }

    internal MagnifyDockEntry[] DockEntries
    {
        get
        {
            _ = _themeRev.Value;
            var items = Items;
            if (items is null || items.Count == 0) return Array.Empty<MagnifyDockEntry>();

            var activeKey = ActiveKey;
            var g = CurrentArcToken;
            var entries = new MagnifyDockEntry[items.Count];
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var scale = ComputeScaleForIndex(i);
                var liftY = -((scale - 1f) * 18f);
                var tileBg = item.AccentColor.HasValue
                    ? ArcOklch.WithAlpha(item.AccentColor.Value, g.IsDark ? 0.24 : 0.16)
                    : g.SurfaceRaised;
                entries[i] = new MagnifyDockEntry(
                    i,
                    item,
                    string.Equals(item.Key, activeKey, StringComparison.Ordinal),
                    scale,
                    liftY,
                    tileBg);
            }
            return entries;
        }
    }

    /// <summary>Computes the smooth proximity magnification scale for the icon at <paramref name="index"/>.</summary>
    public float ComputeScaleForIndex(int index)
    {
        var hovered = HoveredIndex;
        if (hovered < 0) return 1f;
        var dist = Math.Abs(index - hovered);
        if (dist > 2) return 1f;
        var peak = EffectiveMagnificationScale;
        var falloff = MathF.Cos(dist * (MathF.PI / 6f));
        return 1f + (peak - 1f) * falloff * falloff;
    }

    /// <summary>Updates <see cref="HoveredIndex"/> to focus magnification around <paramref name="index"/>.</summary>
    public void SetHoveredIndex(int index)
    {
        var items = Items;
        if (items is null || (uint)index >= (uint)items.Count)
        {
            HoveredIndex = -1;
            return;
        }
        HoveredIndex = index;
    }

    /// <summary>Clears hover magnification back to resting scale <c>1.0</c>.</summary>
    public void ClearHover() => HoveredIndex = -1;

    /// <summary>Activates the enabled dock item matching <paramref name="key"/> and invokes <see cref="OnItemClick"/>.</summary>
    public bool ActivateItem(string key)
    {
        var items = Items;
        if (items is null || string.IsNullOrEmpty(key)) return false;

        for (var i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i].Key, key, StringComparison.Ordinal))
            {
                if (items[i].Disabled) return false;
                ActiveKey = key;
                OnItemClick?.Invoke(key);
                return true;
            }
        }
        return false;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _themeRev.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Items;
            _ = HoveredIndex;
            _ = ActiveKey;
            _ = MagnificationScale;
            if (!_tooltipNode.IsNone && arena.IsAlive(_tooltipNode))
            {
                arena.SetBoundaries(_tooltipNode, arena.GetBoundaries(_tooltipNode) | NodeBoundaryFlags.IgnoreHitTest);
            }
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
        if (IsMountedAlive)
        {
            _themeRev.Value = _themeRev.Peek() + 1;
        }
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Magnify Dock",
            value: ActiveKey ?? HoveredLabel,
            isEnabled: true);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var items = Items;
        if (items is null || items.Count == 0) return;

        var key = (VirtualKey)evt.KeyCode;
        var cur = HoveredIndex;
        if (cur < 0)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Key, ActiveKey, StringComparison.Ordinal))
                {
                    cur = i;
                    break;
                }
            }
        }

        if (key == VirtualKey.Right)
        {
            HoveredIndex = (cur + 1 + items.Count) % items.Count;
            evt.PreventDefault();
        }
        else if (key == VirtualKey.Left)
        {
            HoveredIndex = cur <= 0 ? items.Count - 1 : cur - 1;
            evt.PreventDefault();
        }
        else if ((key == VirtualKey.Enter || key == VirtualKey.Space) && (uint)cur < (uint)items.Count)
        {
            _ = ActivateItem(items[cur].Key);
            evt.PreventDefault();
        }
        else if (key == VirtualKey.Escape)
        {
            ClearHover();
            evt.PreventDefault();
        }
    }
}

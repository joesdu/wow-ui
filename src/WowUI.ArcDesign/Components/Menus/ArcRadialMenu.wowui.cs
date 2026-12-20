using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design circular/pie radial action menu (<c>ArcRadialMenu.wowui</c> + <c>ArcRadialMenu.wowui.cs</c>)
/// featuring a native GPU <see cref="VectorPath"/> ring &amp; active sector indicator, circularly positioned
/// action buttons, pointer hover preview, and full keyboard navigation.
/// </summary>
public partial class ArcRadialMenu
{
    private const float ItemButtonSizePx = 44f;
    private const float ItemButtonHalfPx = ItemButtonSizePx * 0.5f;

    internal sealed record RadialSlotItem(
        string Key,
        int Index,
        ArcMenuItem Item,
        float OffsetX,
        float OffsetY,
        string ShortLabel);

    private readonly ArcScopedState<bool> _uncontrolledOpen = new(false);
    private readonly ArcScopedState<int> _hoveredIndex = new(-1);
    private NodeId _ringNode = NodeId.None;

    /// <summary>Effective visibility state of the radial menu ring.</summary>
    public bool IsOpen => Open ?? _uncontrolledOpen.Value;

    /// <summary>Effective radius in logical pixels (minimum <c>48</c>).</summary>
    public float EffectiveRadiusPx => float.IsFinite(RadiusPx) && RadiusPx >= 48f ? RadiusPx : 76f;

    /// <summary>Outer diameter of the radial menu canvas in logical pixels.</summary>
    public float DiameterPx => EffectiveRadiusPx * 2f + ItemButtonSizePx + 16f;

    /// <summary>GPU vector ring node rendered via <see cref="VectorPathTable"/>.</summary>
    public NodeId RingNode => _ringNode;

    /// <summary>Currently hovered or selected item index, or <c>-1</c>.</summary>
    public int EffectiveActiveIndex => _hoveredIndex.Value >= 0 ? _hoveredIndex.Value : SelectedIndex;

    internal IReadOnlyList<RadialSlotItem> PositionedItems
    {
        get
        {
            var src = Items;
            if (src is null || src.Count == 0) return Array.Empty<RadialSlotItem>();

            var actionable = new List<ArcMenuItem>(src.Count);
            for (var i = 0; i < src.Count; i++)
            {
                if (!src[i].IsSeparator) actionable.Add(src[i]);
            }
            if (actionable.Count == 0) return Array.Empty<RadialSlotItem>();

            var r = EffectiveRadiusPx;
            var center = DiameterPx * 0.5f;
            var stepRad = (2f * MathF.PI) / actionable.Count;
            var result = new RadialSlotItem[actionable.Count];
            for (var i = 0; i < actionable.Count; i++)
            {
                var item = actionable[i];
                var angle = -MathF.PI * 0.5f + i * stepRad;
                var x = center + MathF.Cos(angle) * r - ItemButtonHalfPx;
                var y = center + MathF.Sin(angle) * r - ItemButtonHalfPx;
                result[i] = new RadialSlotItem(item.Key, i, item, x, y, BuildShortLabel(item.Label));
            }
            return result;
        }
    }

    /// <summary>Opens or closes the radial menu.</summary>
    public void SetOpen(bool open)
    {
        var prev = IsOpen;
        if (!Open.HasValue) _uncontrolledOpen.Value = open;
        if (!open) _hoveredIndex.Value = -1;
        if (prev != open) OnOpenChange?.Invoke(open);
    }

    /// <summary>Toggles radial menu visibility.</summary>
    public void Toggle() => SetOpen(!IsOpen);

    /// <summary>Selects the actionable item at <paramref name="index"/> and triggers <see cref="OnItemSelect"/>.</summary>
    public void SelectIndex(int index)
    {
        var items = PositionedItems;
        if ((uint)index >= (uint)items.Count) return;
        var item = items[index].Item;
        if (item.Disabled) return;

        SelectedIndex = index;
        _hoveredIndex.Value = index;
        item.OnSelect?.Invoke();
        OnItemSelect?.Invoke(item);
        SetOpen(false);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledOpen.Attach(ref disposables);
        _hoveredIndex.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        if (!_ringNode.IsNone && arena.IsAlive(_ringNode))
        {
            arena.SetBoundaries(_ringNode, arena.GetBoundaries(_ringNode) | NodeBoundaryFlags.IgnoreHitTest);
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = IsOpen;
            _ = EffectiveActiveIndex;
            _ = EffectiveRadiusPx;
            _ = Items;
            if (!arena.IsAlive(rootNode)) return;
            SyncRingVector(arena);
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.List,
                name: "Radial menu",
                value: IsOpen ? "expanded" : "collapsed");
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, _ =>
        {
            if (arena.IsAlive(rootNode)) SyncRingVector(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_ringNode.IsNone && arena.IsAlive(_ringNode))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, _ringNode);
            }
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcMenuToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        SyncRingVector(arena);
    }

    private void HoverIndex(int index) => _hoveredIndex.Value = index;

    private void ClearHover() => _hoveredIndex.Value = -1;

    private void HandleKeyDown(RoutedEvent evt)
    {
        var items = PositionedItems;
        var key = (VirtualKey)evt.KeyCode;
        switch (key)
        {
            case VirtualKey.Escape:
                if (IsOpen)
                {
                    SetOpen(false);
                    evt.PreventDefault();
                    evt.StopPropagation();
                }
                break;
            case VirtualKey.Right:
            case VirtualKey.Down:
                if (!IsOpen) SetOpen(true);
                StepRadial(items, +1);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Left:
            case VirtualKey.Up:
                if (!IsOpen) SetOpen(true);
                StepRadial(items, -1);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Enter:
            case VirtualKey.Space:
                if (!IsOpen)
                {
                    SetOpen(true);
                    evt.PreventDefault();
                    evt.StopPropagation();
                }
                else if (EffectiveActiveIndex >= 0)
                {
                    SelectIndex(EffectiveActiveIndex);
                    evt.PreventDefault();
                    evt.StopPropagation();
                }
                break;
        }
    }

    private void StepRadial(IReadOnlyList<RadialSlotItem> items, int delta)
    {
        if (items.Count == 0) return;
        var cur = EffectiveActiveIndex;
        var start = cur < 0 ? (delta >= 0 ? 0 : items.Count - 1) : ((cur + delta) % items.Count + items.Count) % items.Count;
        for (var step = 0; step < items.Count; step++)
        {
            var idx = ((start + step * (delta >= 0 ? 1 : -1)) % items.Count + items.Count) % items.Count;
            if (!items[idx].Item.Disabled)
            {
                _hoveredIndex.Value = idx;
                return;
            }
        }
    }

    private void SyncRingVector(NodeArena arena)
    {
        if (_ringNode.IsNone || !arena.IsAlive(_ringNode)) return;
        if (!IsOpen)
        {
            VectorPathTable.TryGetFor(arena)?.Clear(arena, _ringNode);
            return;
        }

        var theme = CurrentTheme;
        var global = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
        var token = ArcMenuToken.FromGlobal(in global);

        var vb = DiameterPx;
        var cx = vb * 0.5f;
        var cy = vb * 0.5f;
        var radius = EffectiveRadiusPx;

        var trackPath = VectorPath.CreateCircleArc(cx, cy, radius, 0f, 360f);
        var trackLayer = VectorPathLayer.Stroked(
            trackPath,
            viewBoxSize: vb,
            strokeRgba: token.RingTrackColor.Packed,
            strokeWidth: 2.5f,
            strokeCap: VectorStrokeCap.Round,
            strokeJoin: VectorStrokeJoin.Round,
            opacity: 0.7f);

        var items = PositionedItems;
        var activeIdx = EffectiveActiveIndex;
        if (items.Count > 0 && (uint)activeIdx < (uint)items.Count)
        {
            var stepDeg = 360f / items.Count;
            var sweepDeg = MathF.Min(stepDeg * 0.8f, 120f);
            var startDeg = -90f + activeIdx * stepDeg - sweepDeg * 0.5f;
            var activeArc = VectorPath.CreateCircleArc(cx, cy, radius, startDeg, sweepDeg);
            var activeLayer = VectorPathLayer.Stroked(
                activeArc,
                viewBoxSize: vb,
                strokeRgba: token.RingActiveColor.Packed,
                strokeWidth: 4f,
                strokeCap: VectorStrokeCap.Round,
                strokeJoin: VectorStrokeJoin.Round,
                opacity: 1f);

            VectorPathTable.For(arena).Set(arena, _ringNode, new NodeVectorPathSpec(trackLayer, activeLayer));
        }
        else
        {
            VectorPathTable.For(arena).SetLayer(arena, _ringNode, in trackLayer);
        }
    }

    private static string BuildShortLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return "•";
        var trimmed = label.Trim();
        return trimmed.Length <= 2 ? trimmed.ToUpperInvariant() : trimmed[..2].ToUpperInvariant();
    }
}

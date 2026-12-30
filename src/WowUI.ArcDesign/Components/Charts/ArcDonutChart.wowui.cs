using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Native GPU donut/pie chart (<c>ArcDonutChart.wowui</c> + <c>ArcDonutChart.wowui.cs</c>)
/// constructed from smooth cubic Bezier circle arcs via <see cref="VectorPath.CreateCircleArc"/>.
/// </summary>
public partial class ArcDonutChart
{
    private readonly record struct SliceArc(int Index, float StartDeg, float EndDeg, double Value);

    private readonly ArcScopedState<int> _selectedIndex = new(-1);
    private readonly ArcScopedState<int> _hoveredIndex = new(-1);
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private readonly ArcChartHoverTooltipHost _tooltip = new();
    private readonly List<SliceArc> _sliceArcs = [with(8)];
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode { get; private set; } = NodeId.None;

    /// <summary>Currently selected slice index, or <c>-1</c>.</summary>
    public int SelectedSliceIndex => _selectedIndex.Value;

    /// <summary>Currently hovered slice index, or <c>-1</c>.</summary>
    public int HoveredSliceIndex => _hoveredIndex.Value;

    /// <summary>Active floating hover tooltip payload, or <see langword="null"/> when hidden.</summary>
    public ArcChartTooltipInfo? HoveredTooltip => _tooltip.Current;

    /// <summary>Sum of all non-negative slice values.</summary>
    public double TotalValue
    {
        get
        {
            var list = Slices;
            if (list is null || list.Count == 0) return 0.0;
            var sum = 0.0;
            for (var i = 0; i < list.Count; i++)
            {
                sum += Math.Max(0.0, ArcChartVectorHelper.Sanitize(list[i].Value));
            }
            return sum;
        }
    }

    private float ResolvedSize => ArcChartVectorHelper.SanitizeDimension(SizePx, 180f, 48f);

    private float ClampedInnerRatio => float.IsFinite(InnerRatio) ? Math.Clamp(InnerRatio, 0f, 0.88f) : 0.62f;

    private bool ShowCenterOverlay => ClampedInnerRatio >= 0.32f
        && (!string.IsNullOrWhiteSpace(EffectiveCenterValue) || !string.IsNullOrWhiteSpace(CenterLabel));

    private string EffectiveCenterValue
    {
        get
        {
            var list = Slices;
            var active = _hoveredIndex.Value >= 0 ? _hoveredIndex.Value : _selectedIndex.Value;
            if (list is not null && (uint)active < (uint)list.Count)
            {
                return ArcChartVectorHelper.FormatCompact(Math.Max(0.0, ArcChartVectorHelper.Sanitize(list[active].Value)));
            }
            return !string.IsNullOrWhiteSpace(CenterValue)
                ? CenterValue
                : (TotalValue > 0.0 ? ArcChartVectorHelper.FormatCompact(TotalValue) : string.Empty);
        }
    }

    private string EffectiveCenterLabel
    {
        get
        {
            var list = Slices;
            var active = _hoveredIndex.Value >= 0 ? _hoveredIndex.Value : _selectedIndex.Value;
            if (list is not null && (uint)active < (uint)list.Count)
            {
                return list[active].Label;
            }
            return CenterLabel;
        }
    }

    /// <summary>Selects or deselects the slice at <paramref name="index"/>.</summary>
    public void SelectSlice(int index)
    {
        var list = Slices;
        if (list is null || index < 0 || index >= list.Count)
        {
            _selectedIndex.Value = -1;
            return;
        }
        _selectedIndex.Value = _selectedIndex.Peek() == index ? -1 : index;
    }

    internal IReadOnlyList<ArcChartLegendItem> LegendItems
    {
        get
        {
            _ = _themeRevision.Value;
            var list = Slices;
            if (list is null || list.Count == 0) return [];

            var token = ResolveCurrentChartToken();
            var total = TotalValue;
            var items = new ArcChartLegendItem[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                var pt = list[i];
                var positive = Math.Max(0.0, ArcChartVectorHelper.Sanitize(pt.Value));
                var pct = total > 1e-9 ? ArcChartVectorHelper.FormatPercent(positive / total) : "0%";
                items[i] = new ArcChartLegendItem(
                    Index: i,
                    Label: pt.Label,
                    ValueText: $"{ArcChartVectorHelper.FormatCompact(positive)} ({pct})",
                    SwatchColor: ArcChartVectorHelper.ResolvePointColor(pt, i, in token),
                    Selected: i == _selectedIndex.Value || i == _hoveredIndex.Value);
            }
            return items;
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _selectedIndex.Attach(ref disposables);
        _hoveredIndex.Attach(ref disposables);
        _themeRevision.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var pathNode = CanvasNode;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            _ = Slices;
            _ = SizePx;
            _ = InnerRatio;
            _ = CenterLabel;
            _ = CenterValue;
            _ = GapPx;
            _ = CornerRadiusPx;
            _ = _selectedIndex.Value;
            _ = _hoveredIndex.Value;
            _ = _themeRevision.Value;
            SyncVector(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            BumpThemeRevision(nextTheme.ThemeHash);
            SyncVector(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            _tooltip.Dispose();
            if (!pathNode.IsNone && arena.IsAlive(pathNode))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, pathNode);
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
        var token = ArcChartToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        BumpThemeRevision(theme.ThemeHash);
        SyncVector(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var count = Slices?.Count ?? 0;
        var name = string.IsNullOrWhiteSpace(Title) ? "Donut chart" : Title;
        var value = string.Format(
            CultureInfo.InvariantCulture,
            "{0} slices, total {1}",
            count,
            ArcChartVectorHelper.FormatCompact(TotalValue));
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: name, value: value);
    }

    private void BumpThemeRevision(uint themeHash)
    {
        if (_lastThemeHash != themeHash)
        {
            _lastThemeHash = themeHash;
            _themeRevision.Value = _themeRevision.Peek() + 1;
        }
    }

    private ArcChartToken ResolveCurrentChartToken()
    {
        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        return ArcChartToken.FromTheme(in theme, cfg, out _);
    }

    private int HitTestSlice(float localX, float localY)
    {
        if (_sliceArcs.Count == 0) return -1;
        var size = ResolvedSize;
        var cx = size * 0.5f;
        var cy = size * 0.5f;
        var outerR = MathF.Max(12f, size * 0.44f);
        var innerR = outerR * ClampedInnerRatio;
        var dx = localX - cx;
        var dy = localY - cy;
        var dist = MathF.Sqrt((dx * dx) + (dy * dy));
        if (dist < MathF.Max(0f, innerR - 2f) || dist > outerR + 4f) return -1;

        var deg = ArcChartHoverTooltipHost.NormalizePolarDegreesFromTop(dx, dy);
        for (var i = 0; i < _sliceArcs.Count; i++)
        {
            var s = _sliceArcs[i];
            if (deg >= s.StartDeg && deg <= s.EndDeg)
            {
                return s.Index;
            }
        }
        return -1;
    }

    private void HandleStagePointerDown(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || !ArcChartHoverTooltipHost.TryGetCanvasLocalPoint(arena, CanvasNode, ResolvedSize, ResolvedSize, evt, out var lx, out var ly))
        {
            return;
        }
        var idx = HitTestSlice(lx, ly);
        if (idx >= 0) SelectSlice(idx);
    }

    private void HandleStagePointerMove(RoutedEvent evt)
    {
        var list = Slices;
        if (list is null || list.Count == 0 || MountedArena is not { } arena || RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            HandleStagePointerLeave();
            return;
        }
        if (!ArcChartHoverTooltipHost.TryGetCanvasLocalPoint(arena, CanvasNode, ResolvedSize, ResolvedSize, evt, out var lx, out var ly))
        {
            HandleStagePointerLeave();
            return;
        }
        var idx = HitTestSlice(lx, ly);
        if (idx < 0 || idx >= list.Count)
        {
            HandleStagePointerLeave();
            return;
        }
        if (_hoveredIndex.Peek() != idx)
        {
            _hoveredIndex.Value = idx;
        }
        var pt = list[idx];
        var val = Math.Max(0.0, ArcChartVectorHelper.Sanitize(pt.Value));
        var total = TotalValue;
        var pct = total > 1e-9 ? ArcChartVectorHelper.FormatPercent(val / total) : "0%";
        var token = ResolveCurrentChartToken();
        var color = ArcChartVectorHelper.ResolvePointColor(pt, idx, in token);
        var info = new ArcChartTooltipInfo(
            Title: pt.Label,
            Subtitle: !string.IsNullOrWhiteSpace(Title) ? Title : "Share",
            Items: [new ArcChartTooltipItem("Value", $"{ArcChartVectorHelper.FormatCompact(val)} ({pct})", color)],
            ViewportX: evt.PointerX,
            ViewportY: evt.PointerY);
        _tooltip.Show(arena, RootNode, in token, info);
    }

    private void HandleStagePointerLeave()
    {
        if (_hoveredIndex.Peek() != -1)
        {
            _hoveredIndex.Value = -1;
        }
        _tooltip.Hide();
    }

    private void SyncVector(NodeArena arena)
    {
        if (CanvasNode.IsNone || !arena.IsAlive(CanvasNode)) return;

        var size = ResolvedSize;
        var token = ResolveCurrentChartToken();
        var cx = size * 0.5f;
        var cy = size * 0.5f;
        var outerR = MathF.Max(12f, size * 0.44f);
        var innerR = outerR * ClampedInnerRatio;

        var list = Slices;
        var layers = new List<VectorPathLayer>((list?.Count ?? 0) + 1);
        _sliceArcs.Clear();

        var total = TotalValue;
        var positiveCount = 0;
        if (list is not null)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (ArcChartVectorHelper.Sanitize(list[i].Value) > 1e-9) positiveCount++;
            }
        }

        if (list is null || total <= 1e-9 || positiveCount == 0)
        {
            // Seamless empty-state placeholder ring (only rendered when no positive slice data exists,
            // preventing gray track bleed inside active slice gaps).
            layers.Add(ArcChartVectorHelper.CreateAnnularSectorLayer(
                cx,
                cy,
                innerR,
                outerR,
                startAngleDeg: -90f,
                sweepAngleDeg: 360f,
                size,
                size,
                token.Track,
                opacity: 0.45f));
        }
        else
        {
            var activeIdx = _hoveredIndex.Value >= 0 ? _hoveredIndex.Value : _selectedIndex.Value;
            var hasActive = (uint)activeIdx < (uint)list.Count;
            var resolvedGap = positiveCount > 1 && float.IsFinite(GapPx) ? Math.Clamp(GapPx, 0f, 12f) : 0f;
            var resolvedCorner = positiveCount > 1 && float.IsFinite(CornerRadiusPx) ? Math.Clamp(CornerRadiusPx, 0f, 12f) : 0f;
            var cursorDeg = -90f;

            for (var i = 0; i < list.Count; i++)
            {
                var v = Math.Max(0.0, ArcChartVectorHelper.Sanitize(list[i].Value));
                if (v <= 1e-9) continue;

                var rawSweep = positiveCount == 1 ? 360f : (float)(v / total * 360.0);
                var sliceStart = cursorDeg;
                _sliceArcs.Add(new SliceArc(i, sliceStart, sliceStart + rawSweep, v));
                cursorDeg += rawSweep;

                var color = ArcChartVectorHelper.ResolvePointColor(list[i], i, in token);
                var isEmphasized = !hasActive || i == activeIdx;
                var sliceOuterR = i == activeIdx ? outerR + 3f : outerR;
                layers.Add(ArcChartVectorHelper.CreateAnnularSectorLayer(
                    cx,
                    cy,
                    innerR,
                    sliceOuterR,
                    sliceStart,
                    rawSweep,
                    size,
                    size,
                    color,
                    gapPx: resolvedGap,
                    cornerRadiusPx: resolvedCorner,
                    opacity: isEmphasized ? 1f : 0.38f));
            }
        }

        VectorPathTable.For(arena).Set(arena, CanvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}

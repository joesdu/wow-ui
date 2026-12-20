using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Polar wind-rose / radial bar chart (<c>ArcWindRoseChart.wowui</c> + <c>ArcWindRoseChart.wowui.cs</c>)
/// rendering concentric polar grid rings and proportional radial petals via <see cref="VectorPathTable"/>.
/// </summary>
public partial class ArcWindRoseChart
{
    private readonly ArcScopedState<int> _selectedSector = new(-1);
    private readonly ArcScopedState<int> _hoveredSector = new(-1);
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private readonly ArcChartHoverTooltipHost _tooltip = new();
    private NodeId _canvasNode = NodeId.None;
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Currently selected sector index, or <c>-1</c> when none is selected.</summary>
    public int SelectedSectorIndex => _selectedSector.Value;

    /// <summary>Currently hovered sector index, or <c>-1</c>.</summary>
    public int HoveredSectorIndex => _hoveredSector.Value;

    /// <summary>Active floating hover tooltip payload, or <see langword="null"/> when hidden.</summary>
    public ArcChartTooltipInfo? HoveredTooltip => _tooltip.Current;

    /// <summary>Maximum non-negative sector value across <see cref="Sectors"/>.</summary>
    public double MaxSectorValue
    {
        get
        {
            var list = Sectors;
            if (list is null || list.Count == 0) return 0.0;
            var max = 0.0;
            for (var i = 0; i < list.Count; i++)
            {
                var v = Math.Max(0.0, ArcChartVectorHelper.Sanitize(list[i].Value));
                if (v > max) max = v;
            }
            return max;
        }
    }

    private float ResolvedSize => ArcChartVectorHelper.SanitizeDimension(SizePx, 220f, 64f);
    private int EffectiveRings => Math.Clamp(Rings, 1, 10);

    private string SelectedReadout
    {
        get
        {
            var list = Sectors;
            var idx = _selectedSector.Value;
            if (list is null || idx < 0 || idx >= list.Count) return string.Empty;
            var pt = list[idx];
            return $"{pt.Label}: {ArcChartVectorHelper.FormatCompact(Math.Max(0.0, ArcChartVectorHelper.Sanitize(pt.Value)))}";
        }
    }

    internal ArcChartLegendItem[] LegendItems
    {
        get
        {
            _ = _themeRevision.Value;
            var list = Sectors;
            if (list is null || list.Count == 0) return Array.Empty<ArcChartLegendItem>();

            var token = ResolveCurrentChartToken();
            var selected = _selectedSector.Value;
            var items = new ArcChartLegendItem[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                var pt = list[i];
                var v = Math.Max(0.0, ArcChartVectorHelper.Sanitize(pt.Value));
                items[i] = new ArcChartLegendItem(
                    Index: i,
                    Label: pt.Label,
                    ValueText: ArcChartVectorHelper.FormatCompact(v),
                    SwatchColor: ArcChartVectorHelper.ResolvePointColor(pt, i, in token),
                    Selected: i == selected);
            }
            return items;
        }
    }

    /// <summary>Toggles selection on the polar sector at <paramref name="index"/>.</summary>
    public void SelectSector(int index)
    {
        var list = Sectors;
        if (list is null || index < 0 || index >= list.Count)
        {
            _selectedSector.Value = -1;
            return;
        }
        _selectedSector.Value = _selectedSector.Peek() == index ? -1 : index;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _selectedSector.Attach(ref disposables);
        _hoveredSector.Attach(ref disposables);
        _themeRevision.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var pathNode = _canvasNode;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            _ = Sectors;
            _ = SizePx;
            _ = Rings;
            _ = _selectedSector.Value;
            _ = _hoveredSector.Value;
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
        var count = Sectors?.Count ?? 0;
        var name = string.IsNullOrWhiteSpace(Title) ? "Wind rose chart" : Title;
        var value = !string.IsNullOrEmpty(SelectedReadout)
            ? SelectedReadout
            : string.Format(CultureInfo.InvariantCulture, "{0} sectors, max {1}", count, ArcChartVectorHelper.FormatCompact(MaxSectorValue));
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

    private int HitTestSector(float lx, float ly)
    {
        var list = Sectors;
        if (list is null || list.Count == 0) return -1;
        var size = ResolvedSize;
        var cx = size * 0.5f;
        var cy = size * 0.5f;
        var maxR = MathF.Max(18f, size * 0.44f);
        var innerR = MathF.Max(6f, maxR * 0.14f);
        var dx = lx - cx;
        var dy = ly - cy;
        var dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist < innerR || dist > maxR + 4f) return -1;

        var angle = MathF.Atan2(dy, dx) + MathF.PI * 0.5f;
        if (angle < 0f) angle += MathF.PI * 2f;
        var sectorSpan = (MathF.PI * 2f) / list.Count;
        var index = (int)(angle / sectorSpan) % list.Count;
        return index >= 0 && index < list.Count ? index : -1;
    }

    private void HandleCanvasPointerDown(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || !ArcChartHoverTooltipHost.TryGetCanvasLocalPoint(arena, _canvasNode, ResolvedSize, ResolvedSize, evt, out var lx, out var ly))
        {
            return;
        }
        var index = HitTestSector(lx, ly);
        if (index >= 0) SelectSector(index);
    }

    private void HandleCanvasPointerMove(RoutedEvent evt)
    {
        var list = Sectors;
        if (list is null || list.Count == 0 || MountedArena is not { } arena || RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            HandleCanvasPointerLeave();
            return;
        }
        if (!ArcChartHoverTooltipHost.TryGetCanvasLocalPoint(arena, _canvasNode, ResolvedSize, ResolvedSize, evt, out var lx, out var ly))
        {
            HandleCanvasPointerLeave();
            return;
        }
        var index = HitTestSector(lx, ly);
        if (index < 0 || index >= list.Count)
        {
            HandleCanvasPointerLeave();
            return;
        }
        if (_hoveredSector.Peek() != index)
        {
            _hoveredSector.Value = index;
        }

        var pt = list[index];
        var val = Math.Max(0.0, ArcChartVectorHelper.Sanitize(pt.Value));
        var max = Math.Max(1e-9, MaxSectorValue);
        var pct = ArcChartVectorHelper.FormatPercent(val / max);
        var token = ResolveCurrentChartToken();
        var color = ArcChartVectorHelper.ResolvePointColor(pt, index, in token);
        var info = new ArcChartTooltipInfo(
            Title: pt.Label,
            Subtitle: !string.IsNullOrWhiteSpace(Title) ? Title : "Wind Rose Sector",
            Items: [new ArcChartTooltipItem("Magnitude", $"{ArcChartVectorHelper.FormatCompact(val)} ({pct} of peak)", color)],
            ViewportX: evt.PointerX,
            ViewportY: evt.PointerY);
        _tooltip.Show(arena, RootNode, in token, info);
    }

    private void HandleCanvasPointerLeave()
    {
        if (_hoveredSector.Peek() != -1)
        {
            _hoveredSector.Value = -1;
        }
        _tooltip.Hide();
    }

    private void SyncVector(NodeArena arena)
    {
        if (_canvasNode.IsNone || !arena.IsAlive(_canvasNode)) return;

        var size = ResolvedSize;
        var token = ResolveCurrentChartToken();
        var cx = size * 0.5f;
        var cy = size * 0.5f;
        var maxR = MathF.Max(18f, size * 0.44f);
        var innerR = MathF.Max(6f, maxR * 0.14f);
        var ringCount = EffectiveRings;

        var list = Sectors;
        var count = list?.Count ?? 0;
        var layers = new List<VectorPathLayer>(ringCount + count + 4);

        // 1. Concentric polar grid rings
        for (var r = 1; r <= ringCount; r++)
        {
            var ringR = innerR + (maxR - innerR) * (r / (float)ringCount);
            var ringPath = VectorPath.CreateCircleArc(cx, cy, ringR, -90f, 360f);
            layers.Add(ArcChartVectorHelper.CreateStrokeLayer(ringPath, size, size, token.GridLine, 1f));
        }

        // 2. Radial sector grid spokes
        var spokeCount = Math.Max(4, count);
        var spokeStep = (MathF.PI * 2f) / spokeCount;
        var spokeBuilder = new VectorPathBuilder(spokeCount * 2);
        for (var s = 0; s < spokeCount; s++)
        {
            var ang = -MathF.PI * 0.5f + s * spokeStep;
            var cos = MathF.Cos(ang);
            var sin = MathF.Sin(ang);
            spokeBuilder.MoveTo(cx + innerR * cos, cy + innerR * sin)
                .LineTo(cx + maxR * cos, cy + maxR * sin);
        }
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(spokeBuilder.Build(), size, size, token.GridLine, 1f, opacity: 0.65f));

        // 3. Proportional radial petals
        if (list is not null && count > 0)
        {
            var maxVal = MaxSectorValue;
            if (maxVal <= 1e-9) maxVal = 1.0;

            var slotSpan = (MathF.PI * 2f) / count;
            var padRad = count > 1 ? slotSpan * 0.08f : 0f;
            var selected = _selectedSector.Value;
            var hovered = _hoveredSector.Value;
            var focusIdx = hovered >= 0 && hovered < count ? hovered : selected;
            var hasSelection = focusIdx >= 0 && focusIdx < count;

            for (var i = 0; i < count; i++)
            {
                var v = Math.Max(0.0, ArcChartVectorHelper.Sanitize(list[i].Value));
                if (v <= 1e-9) continue;

                var ratio = (float)Math.Clamp(v / maxVal, 0.0, 1.0);
                var petalR = innerR + MathF.Max(2f, ratio * (maxR - innerR));
                var a0 = -MathF.PI * 0.5f + i * slotSpan + padRad;
                var a1 = -MathF.PI * 0.5f + (i + 1) * slotSpan - padRad;

                var petalBuilder = new VectorPathBuilder(12);
                ArcAdvancedChartGeometry.AppendAnnularSector(petalBuilder, cx, cy, innerR, petalR, a0, a1);

                var color = ArcChartVectorHelper.ResolvePointColor(list[i], i, in token);
                var isSelected = i == selected || i == hovered;
                var fillAlpha = !hasSelection || isSelected ? (token.IsDark ? 0.80 : 0.72) : 0.24;

                layers.Add(ArcChartVectorHelper.CreateFillLayer(
                    petalBuilder.Build(),
                    size,
                    size,
                    ArcOklch.WithAlpha(color, fillAlpha),
                    strokeColor: isSelected ? token.Foreground : color,
                    strokeWidth: isSelected ? 1.75f : 1f));
            }
        }

        // 4. Inner hub ring
        var hubBuilder = new VectorPathBuilder(8);
        ArcChartVectorHelper.AppendCircle(hubBuilder, cx, cy, innerR);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(
            hubBuilder.Build(),
            size,
            size,
            token.Surface,
            strokeColor: token.AxisLine,
            strokeWidth: 1f));

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}

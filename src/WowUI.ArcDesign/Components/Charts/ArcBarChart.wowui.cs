using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Native GPU vector vertical/horizontal bar chart (<c>ArcBarChart.wowui</c> + <c>ArcBarChart.wowui.cs</c>)
/// rendering crisp bars, gridlines, baseline axis, and interactive bar selection via <see cref="VectorPathTable"/>.
/// </summary>
public partial class ArcBarChart
{
    private const float PadLeft = 10f;
    private const float PadRight = 10f;
    private const float PadTop = 10f;
    private const float PadBottom = 12f;

    private readonly ArcScopedState<int> _activeSelected = new(-1);
    private readonly ArcScopedState<int> _hoveredIndex = new(-1);
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private readonly ArcChartHoverTooltipHost _tooltip = new();
    private NodeId _canvasNode = NodeId.None;
    private int _lastExternalSelected = -1;
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Currently active selected bar index (<c>-1</c> when none selected).</summary>
    public int ActiveSelectedIndex => _activeSelected.Value;

    /// <summary>Currently hovered bar index (<c>-1</c> when pointer is outside bars).</summary>
    public int HoveredIndex => _hoveredIndex.Value;

    /// <summary>Active floating hover tooltip payload, or <see langword="null"/> when hidden.</summary>
    public ArcChartTooltipInfo? HoveredTooltip => _tooltip.Current;

    private float ResolvedWidth => ArcChartVectorHelper.SanitizeDimension(WidthPx, 320f, 32f);
    private float ResolvedHeight => ArcChartVectorHelper.SanitizeDimension(HeightPx, 180f, 32f);

    private string SelectedSummary
    {
        get
        {
            var pts = Points;
            var idx = _activeSelected.Value;
            if (pts is null || idx < 0 || idx >= pts.Count) return string.Empty;
            var pt = pts[idx];
            return $"{pt.Label}: {ArcChartVectorHelper.FormatCompact(pt.Value)}";
        }
    }

    internal IReadOnlyList<ArcChartLegendItem> LegendItems
    {
        get
        {
            _ = _themeRevision.Value;
            var pts = Points;
            if (pts is null || pts.Count == 0) return Array.Empty<ArcChartLegendItem>();

            var token = ResolveCurrentChartToken();
            var selected = _activeSelected.Value;
            var items = new ArcChartLegendItem[pts.Count];
            for (var i = 0; i < pts.Count; i++)
            {
                var pt = pts[i];
                items[i] = new ArcChartLegendItem(
                    Index: i,
                    Label: pt.Label,
                    ValueText: ArcChartVectorHelper.FormatCompact(pt.Value),
                    SwatchColor: ArcChartVectorHelper.ResolvePointColor(pt, i, in token),
                    Selected: i == selected);
            }
            return items;
        }
    }

    /// <summary>Selects (or toggles off) the bar at <paramref name="index"/> and invokes <see cref="OnPointSelect"/>.</summary>
    public void SelectPoint(int index)
    {
        var pts = Points;
        if (pts is null || index < 0 || index >= pts.Count)
        {
            _activeSelected.Value = -1;
            return;
        }

        if (_activeSelected.Peek() == index)
        {
            _activeSelected.Value = -1;
            return;
        }

        _activeSelected.Value = index;
        OnPointSelect?.Invoke(index, pts[index]);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastExternalSelected = SelectedIndex;
        _activeSelected.Value = SelectedIndex;
        _activeSelected.Attach(ref disposables);
        _hoveredIndex.Attach(ref disposables);
        _themeRevision.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var pathNode = _canvasNode;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var ext = SelectedIndex;
            if (ext != _lastExternalSelected)
            {
                _lastExternalSelected = ext;
                _activeSelected.Value = ext;
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            _ = Points;
            _ = WidthPx;
            _ = HeightPx;
            _ = Horizontal;
            _ = _activeSelected.Value;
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
        var count = Points?.Count ?? 0;
        var name = string.IsNullOrWhiteSpace(Title) ? "Bar chart" : Title;
        var value = !string.IsNullOrEmpty(SelectedSummary)
            ? SelectedSummary
            : string.Format(CultureInfo.InvariantCulture, "{0} bars", count);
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

    private int HitTestBarIndex(float localX, float localY)
    {
        var pts = Points;
        if (pts is null || pts.Count == 0) return -1;

        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var plotW = MathF.Max(8f, w - PadLeft - PadRight);
        var plotH = MathF.Max(8f, h - PadTop - PadBottom);
        if (localX < PadLeft || localX > PadLeft + plotW || localY < PadTop || localY > PadTop + plotH)
        {
            return -1;
        }

        var ratio = Horizontal
            ? (localY - PadTop) / plotH
            : (localX - PadLeft) / plotW;
        var idx = (int)MathF.Floor(Math.Clamp(ratio, 0f, 0.9999f) * pts.Count);
        return idx >= 0 && idx < pts.Count ? idx : -1;
    }

    private void HandleCanvasPointerDown(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || !ArcChartHoverTooltipHost.TryGetCanvasLocalPoint(arena, _canvasNode, ResolvedWidth, ResolvedHeight, evt, out var lx, out var ly))
        {
            return;
        }

        var index = HitTestBarIndex(lx, ly);
        if (index >= 0)
        {
            SelectPoint(index);
        }
    }

    private void HandleCanvasPointerMove(RoutedEvent evt)
    {
        var pts = Points;
        if (pts is null || pts.Count == 0 || MountedArena is not { } arena || RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            HandleCanvasPointerLeave();
            return;
        }

        if (!ArcChartHoverTooltipHost.TryGetCanvasLocalPoint(arena, _canvasNode, ResolvedWidth, ResolvedHeight, evt, out var lx, out var ly))
        {
            HandleCanvasPointerLeave();
            return;
        }

        var index = HitTestBarIndex(lx, ly);
        if (index < 0)
        {
            HandleCanvasPointerLeave();
            return;
        }

        if (_hoveredIndex.Peek() != index)
        {
            _hoveredIndex.Value = index;
        }

        var total = 0.0;
        for (var i = 0; i < pts.Count; i++) total += Math.Max(0.0, ArcChartVectorHelper.Sanitize(pts[i].Value));
        var pt = pts[index];
        var val = Math.Max(0.0, ArcChartVectorHelper.Sanitize(pt.Value));
        var token = ResolveCurrentChartToken();
        var color = ArcChartVectorHelper.ResolvePointColor(pt, index, in token);
        var pct = total > 1e-9 ? ArcChartVectorHelper.FormatPercent(val / total) : "0%";
        var subtitle = !string.IsNullOrWhiteSpace(Title) ? Title : "Bar";
        var info = new ArcChartTooltipInfo(
            Title: pt.Label,
            Subtitle: subtitle,
            Items: [new ArcChartTooltipItem("Value", $"{ArcChartVectorHelper.FormatCompact(val)} ({pct})", color)],
            ViewportX: evt.PointerX,
            ViewportY: evt.PointerY);
        _tooltip.Show(arena, RootNode, in token, info);
    }

    private void HandleCanvasPointerLeave()
    {
        if (_hoveredIndex.Peek() != -1)
        {
            _hoveredIndex.Value = -1;
        }
        _tooltip.Hide();
    }

    private void SyncVector(NodeArena arena)
    {
        if (_canvasNode.IsNone || !arena.IsAlive(_canvasNode)) return;

        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var token = ResolveCurrentChartToken();
        var pts = Points;
        var layers = new List<VectorPathLayer>((pts?.Count ?? 0) + 4);

        var plotX = PadLeft;
        var plotY = PadTop;
        var plotW = MathF.Max(8f, w - PadLeft - PadRight);
        var plotH = MathF.Max(8f, h - PadTop - PadBottom);

        // Subtle gridlines
        var gridBuilder = new VectorPathBuilder(16);
        const int gridSteps = 4;
        for (var g = 1; g <= gridSteps; g++)
        {
            var t = g / (float)gridSteps;
            if (Horizontal)
            {
                var gx = plotX + plotW * t;
                gridBuilder.MoveTo(gx, plotY).LineTo(gx, plotY + plotH);
            }
            else
            {
                var gy = plotY + plotH * (1f - t);
                gridBuilder.MoveTo(plotX, gy).LineTo(plotX + plotW, gy);
            }
        }
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(gridBuilder.Build(), w, h, token.GridLine, 1f));

        // Baseline axis
        var axisBuilder = new VectorPathBuilder(4);
        if (Horizontal)
        {
            axisBuilder.MoveTo(plotX, plotY).LineTo(plotX, plotY + plotH);
        }
        else
        {
            axisBuilder.MoveTo(plotX, plotY + plotH).LineTo(plotX + plotW, plotY + plotH);
        }
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(axisBuilder.Build(), w, h, token.AxisLine, 1.25f));

        if (pts is not null && pts.Count > 0)
        {
            var maxVal = 0.0;
            for (var i = 0; i < pts.Count; i++)
            {
                var v = Math.Max(0.0, ArcChartVectorHelper.Sanitize(pts[i].Value));
                if (v > maxVal) maxVal = v;
            }
            if (maxVal <= 1e-9) maxVal = 1.0;

            var selected = _activeSelected.Value;
            var hovered = _hoveredIndex.Value;
            var activeIdx = hovered >= 0 && hovered < pts.Count ? hovered : selected;
            var hasSelection = activeIdx >= 0 && activeIdx < pts.Count;
            var radius = MathF.Min(token.RadiusSM, 4f);

            if (Horizontal)
            {
                var slot = plotH / pts.Count;
                var barH = MathF.Max(4f, slot * 0.64f);
                var offset = (slot - barH) * 0.5f;

                for (var i = 0; i < pts.Count; i++)
                {
                    var val = Math.Max(0.0, ArcChartVectorHelper.Sanitize(pts[i].Value));
                    var barW = MathF.Max(2f, (float)(val / maxVal) * plotW);
                    var by = plotY + i * slot + offset;
                    var color = ArcChartVectorHelper.ResolvePointColor(pts[i], i, in token);
                    var isSel = i == selected || i == hovered;
                    var opacity = !hasSelection || isSel ? 1f : 0.42f;

                    var barBuilder = new VectorPathBuilder(12);
                    ArcChartVectorHelper.AppendRightRoundedRect(barBuilder, plotX, by, barW, barH, radius);
                    layers.Add(ArcChartVectorHelper.CreateFillLayer(
                        barBuilder.Build(),
                        w,
                        h,
                        color,
                        strokeColor: isSel ? token.Foreground : null,
                        strokeWidth: isSel ? 1.5f : 0f,
                        opacity: opacity));
                }
            }
            else
            {
                var slot = plotW / pts.Count;
                var barW = MathF.Max(4f, slot * 0.60f);
                var offset = (slot - barW) * 0.5f;

                for (var i = 0; i < pts.Count; i++)
                {
                    var val = Math.Max(0.0, ArcChartVectorHelper.Sanitize(pts[i].Value));
                    var barH = MathF.Max(2f, (float)(val / maxVal) * plotH);
                    var bx = plotX + i * slot + offset;
                    var by = plotY + plotH - barH;
                    var color = ArcChartVectorHelper.ResolvePointColor(pts[i], i, in token);
                    var isSel = i == selected || i == hovered;
                    var opacity = !hasSelection || isSel ? 1f : 0.42f;

                    var barBuilder = new VectorPathBuilder(12);
                    ArcChartVectorHelper.AppendTopRoundedRect(barBuilder, bx, by, barW, barH, radius);
                    layers.Add(ArcChartVectorHelper.CreateFillLayer(
                        barBuilder.Build(),
                        w,
                        h,
                        color,
                        strokeColor: isSel ? token.Foreground : null,
                        strokeWidth: isSel ? 1.5f : 0f,
                        opacity: opacity));
                }
            }
        }

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}

using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// 1D distribution beeswarm plot (<c>ArcBeeswarm.wowui</c> + <c>ArcBeeswarm.wowui.cs</c>)
/// computing deterministic collision-free vertical offset packing rendered as native GPU circles
/// via <see cref="VectorPathTable"/>.
/// </summary>
public partial class ArcBeeswarm
{
    private const float PadX = 14f;
    private const float PadTop = 12f;
    private const float PadBottomAxis = 18f;
    private const float PadBottomNoAxis = 12f;

    private readonly ArcScopedState<int> _selectedIndex = new(-1);
    private readonly ArcScopedState<int> _hoveredIndex = new(-1);
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private readonly ArcChartHoverTooltipHost _tooltip = new();
    private readonly List<ArcBeeswarmLayoutDot> _placedDots = new();
    private NodeId _canvasNode = NodeId.None;
    private uint _lastThemeHash;
    private double _minVal;
    private double _maxVal;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Currently selected point index, or <c>-1</c> when none is selected.</summary>
    public int SelectedIndex => _selectedIndex.Value;

    /// <summary>Currently hovered point index, or <c>-1</c>.</summary>
    public int HoveredIndex => _hoveredIndex.Value;

    /// <summary>Active floating hover tooltip payload, or <see langword="null"/> when hidden.</summary>
    public ArcChartTooltipInfo? HoveredTooltip => _tooltip.Current;

    /// <summary>Deterministic collision-free screen-space circle coordinates computed for <see cref="Items"/>.</summary>
    public IReadOnlyList<ArcBeeswarmLayoutDot> PlacedDots => _placedDots;

    /// <summary>Minimum finite value across <see cref="Items"/>.</summary>
    public double MinValue => _minVal;

    /// <summary>Maximum finite value across <see cref="Items"/>.</summary>
    public double MaxValue => _maxVal;

    private float ResolvedWidth => ArcChartVectorHelper.SanitizeDimension(WidthPx, 360f, 48f);
    private float ResolvedHeight => ArcChartVectorHelper.SanitizeDimension(HeightPx, 180f, 40f);
    private float ResolvedDotRadius => float.IsFinite(DotRadiusPx) ? Math.Clamp(DotRadiusPx, 2f, 24f) : 5f;
    private bool HasItems => Items is { Count: > 0 };

    private string MinAxisText
    {
        get
        {
            ComputeMinMax(Items, out var min, out _);
            return ArcChartVectorHelper.FormatCompact(min);
        }
    }

    private string MidAxisText
    {
        get
        {
            ComputeMinMax(Items, out var min, out var max);
            return ArcChartVectorHelper.FormatCompact((min + max) * 0.5);
        }
    }

    private string MaxAxisText
    {
        get
        {
            ComputeMinMax(Items, out _, out var max);
            return ArcChartVectorHelper.FormatCompact(max);
        }
    }

    private string SelectedReadout
    {
        get
        {
            var list = Items;
            var idx = _selectedIndex.Value;
            if (list is null || idx < 0 || idx >= list.Count) return string.Empty;
            var pt = list[idx];
            var groupPart = !string.IsNullOrWhiteSpace(pt.Group) ? $" ({pt.Group})" : string.Empty;
            return $"{pt.Label}{groupPart}: {ArcChartVectorHelper.FormatCompact(pt.Value)}";
        }
    }

    internal ArcAdvancedChartChip[] GroupChips
    {
        get
        {
            _ = _themeRevision.Value;
            var list = Items;
            if (list is null || list.Count == 0) return Array.Empty<ArcAdvancedChartChip>();

            var order = new List<string>(4);
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var firstColor = new Dictionary<string, ColorRgba?>(StringComparer.Ordinal);

            for (var i = 0; i < list.Count; i++)
            {
                var g = list[i].Group;
                if (string.IsNullOrWhiteSpace(g)) continue;
                if (!counts.TryGetValue(g, out var cnt))
                {
                    order.Add(g);
                    firstColor[g] = list[i].Color;
                }
                counts[g] = cnt + 1;
            }

            if (order.Count == 0) return Array.Empty<ArcAdvancedChartChip>();

            var token = ResolveCurrentChartToken();
            var result = new ArcAdvancedChartChip[order.Count];
            for (var i = 0; i < order.Count; i++)
            {
                var groupName = order[i];
                var color = firstColor[groupName] ?? token.ResolveSeriesColor(i);
                result[i] = new ArcAdvancedChartChip(
                    Index: i,
                    Key: $"grp:{groupName}",
                    Label: groupName,
                    ValueText: counts[groupName].ToString(CultureInfo.InvariantCulture),
                    SwatchColor: color,
                    Selected: false);
            }
            return result;
        }
    }

    /// <summary>Selects the dot at <paramref name="index"/> (or clears selection when out of range).</summary>
    public void SelectDot(int index)
    {
        var list = Items;
        if (list is null || index < 0 || index >= list.Count)
        {
            _selectedIndex.Value = -1;
            return;
        }
        _selectedIndex.Value = _selectedIndex.Peek() == index ? -1 : index;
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
        var pathNode = _canvasNode;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            _ = Items;
            _ = WidthPx;
            _ = HeightPx;
            _ = DotRadiusPx;
            _ = ShowAxis;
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
        var count = Items?.Count ?? 0;
        var name = string.IsNullOrWhiteSpace(Title) ? "Beeswarm plot" : Title;
        var value = !string.IsNullOrEmpty(SelectedReadout)
            ? SelectedReadout
            : string.Format(CultureInfo.InvariantCulture, "{0} points", count);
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

    private int HitTestDot(float lx, float ly)
    {
        var bestIdx = -1;
        var bestDistSq = float.PositiveInfinity;
        for (var i = 0; i < _placedDots.Count; i++)
        {
            var dot = _placedDots[i];
            var dx = lx - dot.X;
            var dy = ly - dot.Y;
            var hitR = dot.Radius + 7f;
            var dSq = dx * dx + dy * dy;
            if (dSq <= hitR * hitR && dSq < bestDistSq)
            {
                bestDistSq = dSq;
                bestIdx = dot.Index;
            }
        }
        return bestIdx;
    }

    private void HandleCanvasPointerDown(RoutedEvent evt)
    {
        if (_placedDots.Count == 0 || MountedArena is not { } arena || !ArcChartHoverTooltipHost.TryGetCanvasLocalPoint(arena, _canvasNode, ResolvedWidth, ResolvedHeight, evt, out var lx, out var ly))
        {
            return;
        }
        var bestIdx = HitTestDot(lx, ly);
        if (bestIdx >= 0) SelectDot(bestIdx);
    }

    private void HandleCanvasPointerMove(RoutedEvent evt)
    {
        var list = Items;
        if (list is null || list.Count == 0 || _placedDots.Count == 0 || MountedArena is not { } arena || RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            HandleCanvasPointerLeave();
            return;
        }
        if (!ArcChartHoverTooltipHost.TryGetCanvasLocalPoint(arena, _canvasNode, ResolvedWidth, ResolvedHeight, evt, out var lx, out var ly))
        {
            HandleCanvasPointerLeave();
            return;
        }

        var idx = HitTestDot(lx, ly);
        if (idx < 0 || idx >= list.Count)
        {
            HandleCanvasPointerLeave();
            return;
        }
        if (_hoveredIndex.Peek() != idx)
        {
            _hoveredIndex.Value = idx;
        }

        var pt = list[idx];
        var token = ResolveCurrentChartToken();
        var groupColorIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < list.Count; i++)
        {
            var g = list[i].Group;
            if (!string.IsNullOrWhiteSpace(g) && !groupColorIndex.ContainsKey(g))
            {
                groupColorIndex[g] = groupColorIndex.Count;
            }
        }
        var color = ResolveBeeswarmColor(pt, idx, groupColorIndex, in token);
        var info = new ArcChartTooltipInfo(
            Title: pt.Label,
            Subtitle: !string.IsNullOrWhiteSpace(pt.Group) ? pt.Group : (!string.IsNullOrWhiteSpace(Title) ? Title : "Point"),
            Items: [new ArcChartTooltipItem("Value", ArcChartVectorHelper.FormatCompact(pt.Value), color)],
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
        var r = ResolvedDotRadius;
        var token = ResolveCurrentChartToken();
        var list = Items;

        var padBottom = ShowAxis ? PadBottomAxis : PadBottomNoAxis;
        var plotLeft = PadX + r;
        var plotRight = MathF.Max(plotLeft + 4f, w - PadX - r);
        var plotTop = PadTop + r;
        var plotBottom = MathF.Max(plotTop + 4f, h - padBottom - r);
        var centerY = (plotTop + plotBottom) * 0.5f;
        var axisY = h - padBottom + 6f;

        var layers = new List<VectorPathLayer>((list?.Count ?? 0) + 4);

        // Subtle centerline guide
        var guideBuilder = new VectorPathBuilder(4);
        ArcChartVectorHelper.AppendDashedLine(guideBuilder, PadX, centerY, w - PadX, centerY, 4f, 4f);
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(guideBuilder.Build(), w, h, token.GridLine, 1f, opacity: 0.7f));

        if (ShowAxis)
        {
            var axisBuilder = new VectorPathBuilder(16);
            axisBuilder.MoveTo(PadX, axisY).LineTo(w - PadX, axisY);
            const int ticks = 4;
            for (var t = 0; t <= ticks; t++)
            {
                var tx = PadX + (w - PadX * 2f) * (t / (float)ticks);
                axisBuilder.MoveTo(tx, axisY - 3f).LineTo(tx, axisY + 3f);
            }
            layers.Add(ArcChartVectorHelper.CreateStrokeLayer(axisBuilder.Build(), w, h, token.AxisLine, 1.25f));
        }

        _placedDots.Clear();
        _minVal = 0.0;
        _maxVal = 0.0;

        if (list is not null && list.Count > 0)
        {
            ComputeMinMax(list, out _minVal, out _maxVal);
            var range = _maxVal - _minVal;
            var effectiveMin = _minVal;
            if (range <= 1e-9)
            {
                effectiveMin -= 1.0;
                range = 2.0;
            }

            // Build deterministic group color map preserving first-seen group order
            var groupColorIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < list.Count; i++)
            {
                var g = list[i].Group;
                if (!string.IsNullOrWhiteSpace(g) && !groupColorIndex.ContainsKey(g))
                {
                    groupColorIndex[g] = groupColorIndex.Count;
                }
            }

            // Sort point indices deterministically by value, then original index
            var sortedIndices = new int[list.Count];
            for (var i = 0; i < list.Count; i++) sortedIndices[i] = i;
            Array.Sort(sortedIndices, (a, b) =>
            {
                var cmp = ArcChartVectorHelper.Sanitize(list[a].Value).CompareTo(ArcChartVectorHelper.Sanitize(list[b].Value));
                return cmp != 0 ? cmp : a.CompareTo(b);
            });

            var minDist = r * 2f + 1.5f;
            var minDistSq = minDist * minDist;
            var usableW = plotRight - plotLeft;
            var candidates = new List<float>(32);

            for (var k = 0; k < sortedIndices.Length; k++)
            {
                var origIdx = sortedIndices[k];
                var v = ArcChartVectorHelper.Sanitize(list[origIdx].Value);
                var tx = (float)((v - effectiveMin) / range);
                var px = plotLeft + Math.Clamp(tx, 0f, 1f) * usableW;

                candidates.Clear();
                candidates.Add(centerY);

                for (var p = 0; p < _placedDots.Count; p++)
                {
                    var prev = _placedDots[p];
                    var dx = px - prev.X;
                    if (MathF.Abs(dx) >= minDist) continue;

                    var rem = minDistSq - dx * dx;
                    var offset = MathF.Sqrt(MathF.Max(0f, rem)) + 0.05f;
                    var upper = prev.Y - offset;
                    var lower = prev.Y + offset;
                    if (upper >= plotTop && upper <= plotBottom) candidates.Add(upper);
                    if (lower >= plotTop && lower <= plotBottom) candidates.Add(lower);
                }

                var preferUpper = (k & 1) == 0;
                candidates.Sort((y1, y2) =>
                {
                    var d1 = MathF.Abs(y1 - centerY);
                    var d2 = MathF.Abs(y2 - centerY);
                    var cmp = d1.CompareTo(d2);
                    if (MathF.Abs(d1 - d2) < 0.01f)
                    {
                        return preferUpper ? y1.CompareTo(y2) : y2.CompareTo(y1);
                    }
                    return cmp;
                });

                var chosenY = centerY;
                var foundFree = false;
                var bestMinClearance = float.NegativeInfinity;

                for (var c = 0; c < candidates.Count; c++)
                {
                    var cy = Math.Clamp(candidates[c], plotTop, plotBottom);
                    var nearestSq = float.PositiveInfinity;
                    var collides = false;

                    for (var p = 0; p < _placedDots.Count; p++)
                    {
                        var prev = _placedDots[p];
                        var dx = px - prev.X;
                        if (MathF.Abs(dx) >= minDist) continue;
                        var dy = cy - prev.Y;
                        var dSq = dx * dx + dy * dy;
                        if (dSq < nearestSq) nearestSq = dSq;
                        if (dSq < minDistSq - 0.02f)
                        {
                            collides = true;
                        }
                    }

                    if (!collides)
                    {
                        chosenY = cy;
                        foundFree = true;
                        break;
                    }

                    if (nearestSq > bestMinClearance)
                    {
                        bestMinClearance = nearestSq;
                        chosenY = cy;
                    }
                }

                if (!foundFree)
                {
                    chosenY = Math.Clamp(chosenY, plotTop, plotBottom);
                }

                _placedDots.Add(new ArcBeeswarmLayoutDot(origIdx, px, chosenY, r));
            }

            var selected = _selectedIndex.Value;
            var hovered = _hoveredIndex.Value;
            var focusIdx = hovered >= 0 && hovered < list.Count ? hovered : selected;
            var hasSelection = focusIdx >= 0 && focusIdx < list.Count;

            for (var i = 0; i < _placedDots.Count; i++)
            {
                var dot = _placedDots[i];
                var pt = list[dot.Index];
                var color = ResolveBeeswarmColor(pt, dot.Index, groupColorIndex, in token);
                var isSelected = dot.Index == selected || dot.Index == hovered;
                var opacity = !hasSelection || isSelected ? 1f : 0.36f;

                var dotBuilder = new VectorPathBuilder(8);
                ArcChartVectorHelper.AppendCircle(dotBuilder, dot.X, dot.Y, isSelected ? dot.Radius + 1.25f : dot.Radius);
                layers.Add(ArcChartVectorHelper.CreateFillLayer(
                    dotBuilder.Build(),
                    w,
                    h,
                    color,
                    strokeColor: isSelected ? token.Foreground : token.Surface,
                    strokeWidth: isSelected ? 2f : 1.25f,
                    opacity: opacity));
            }
        }

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }

    private static void ComputeMinMax(IReadOnlyList<ArcBeeswarmPoint>? list, out double minVal, out double maxVal)
    {
        if (list is null || list.Count == 0)
        {
            minVal = 0.0;
            maxVal = 0.0;
            return;
        }

        minVal = double.PositiveInfinity;
        maxVal = double.NegativeInfinity;
        for (var i = 0; i < list.Count; i++)
        {
            var v = ArcChartVectorHelper.Sanitize(list[i].Value);
            if (v < minVal) minVal = v;
            if (v > maxVal) maxVal = v;
        }

        if (!double.IsFinite(minVal) || !double.IsFinite(maxVal))
        {
            minVal = 0.0;
            maxVal = 0.0;
        }
    }

    private static ColorRgba ResolveBeeswarmColor(
        ArcBeeswarmPoint point,
        int index,
        Dictionary<string, int> groupColorIndex,
        in ArcChartToken token)
    {
        if (point.Color.HasValue) return point.Color.Value;
        if (!string.IsNullOrWhiteSpace(point.Group) && groupColorIndex.TryGetValue(point.Group, out var gIdx))
        {
            return token.ResolveSeriesColor(gIdx);
        }
        return token.ResolveSeriesColor(index % 4);
    }
}

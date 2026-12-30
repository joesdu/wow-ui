using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Circular relationship chord diagram (<c>ArcChordDiagram.wowui</c> + <c>ArcChordDiagram.wowui.cs</c>)
/// rendering outer circular group arcs via <see cref="VectorPath.CreateCircleArc"/> and smooth
/// cubic Bezier flow chords via <see cref="VectorPathBuilder"/>.
/// </summary>
public partial class ArcChordDiagram
{
    private readonly record struct ChordArcHit(int GroupIndex, float StartDeg, float EndDeg, double Total);
    private readonly record struct ChordRibbonHit(int I, int J, double ValIJ, double ValJI, (float X, float Y)[] Poly);

    private readonly ArcScopedState<int> _selectedGroup = new(-1);
    private readonly ArcScopedState<int> _hoveredGroup = new(-1);
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private readonly ArcChartHoverTooltipHost _tooltip = new();
    private readonly List<ChordArcHit> _arcHits = [with(8)];
    private readonly List<ChordRibbonHit> _ribbonHits = [with(16)];
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode { get; private set; } = NodeId.None;

    /// <summary>Currently focused group index, or <c>-1</c> when all chords are equally shown.</summary>
    public int SelectedGroupIndex => _selectedGroup.Value;

    /// <summary>Currently hovered group index, or <c>-1</c>.</summary>
    public int HoveredGroupIndex => _hoveredGroup.Value;

    /// <summary>Active floating hover tooltip payload, or <see langword="null"/> when hidden.</summary>
    public ArcChartTooltipInfo? HoveredTooltip => _tooltip.Current;

    /// <summary>Total positive flow across all cells of <see cref="Matrix"/>.</summary>
    public double TotalFlow
    {
        get
        {
            var totals = ComputeGroupTotals(Matrix);
            var sum = 0.0;
            for (var i = 0; i < totals.Length; i++) sum += totals[i];
            return sum;
        }
    }

    private float ResolvedSize => ArcChartVectorHelper.SanitizeDimension(SizePx, 240f, 64f);

    private string TotalFlowText => $"Total {ArcChartVectorHelper.FormatCompact(TotalFlow)}";

    internal ArcChartLegendItem[] LegendItems
    {
        get
        {
            _ = _themeRevision.Value;
            var totals = ComputeGroupTotals(Matrix);
            var n = totals.Length;
            if (n == 0) return [];

            var token = ResolveCurrentChartToken();
            var selected = _selectedGroup.Value;
            var items = new ArcChartLegendItem[n];
            for (var i = 0; i < n; i++)
            {
                var label = ResolveGroupLabel(Labels, i);
                items[i] = new ArcChartLegendItem(
                    Index: i,
                    Label: label,
                    ValueText: ArcChartVectorHelper.FormatCompact(totals[i]),
                    SwatchColor: token.ResolveSeriesColor(i),
                    Selected: i == selected);
            }
            return items;
        }
    }

    /// <summary>Toggles focus highlighting on group <paramref name="index"/> and its incident chords.</summary>
    public void SelectGroup(int index)
    {
        var n = Matrix?.Count ?? 0;
        if (index < 0 || index >= n)
        {
            _selectedGroup.Value = -1;
            return;
        }
        _selectedGroup.Value = _selectedGroup.Peek() == index ? -1 : index;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _selectedGroup.Attach(ref disposables);
        _hoveredGroup.Attach(ref disposables);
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
            _ = Labels;
            _ = Matrix;
            _ = SizePx;
            _ = _selectedGroup.Value;
            _ = _hoveredGroup.Value;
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
        var n = Matrix?.Count ?? 0;
        var name = string.IsNullOrWhiteSpace(Title) ? "Chord diagram" : Title;
        var value = string.Format(
            CultureInfo.InvariantCulture,
            "{0} groups, total flow {1}",
            n,
            ArcChartVectorHelper.FormatCompact(TotalFlow));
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

    private void HandleCanvasPointerDown(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || !ArcChartHoverTooltipHost.TryGetCanvasLocalPoint(arena, CanvasNode, ResolvedSize, ResolvedSize, evt, out var lx, out var ly))
        {
            return;
        }
        var hitGroup = HitTestOuterArc(lx, ly);
        if (hitGroup >= 0) SelectGroup(hitGroup);
    }

    private void HandleCanvasPointerMove(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            HandleCanvasPointerLeave();
            return;
        }
        if (!ArcChartHoverTooltipHost.TryGetCanvasLocalPoint(arena, CanvasNode, ResolvedSize, ResolvedSize, evt, out var lx, out var ly))
        {
            HandleCanvasPointerLeave();
            return;
        }

        var token = ResolveCurrentChartToken();
        var groupIdx = HitTestOuterArc(lx, ly);
        if (groupIdx >= 0)
        {
            if (_hoveredGroup.Peek() != groupIdx) _hoveredGroup.Value = groupIdx;
            var label = ResolveGroupLabel(Labels, groupIdx);
            var total = 0.0;
            for (var k = 0; k < _arcHits.Count; k++)
            {
                if (_arcHits[k].GroupIndex == groupIdx) { total = _arcHits[k].Total; break; }
            }
            var grand = TotalFlow;
            var share = grand > 1e-9 ? ArcChartVectorHelper.FormatPercent(total / grand) : "0%";
            var info = new ArcChartTooltipInfo(
                Title: label,
                Subtitle: !string.IsNullOrWhiteSpace(Title) ? Title : "Group Flow",
                Items: [new ArcChartTooltipItem("Outgoing", $"{ArcChartVectorHelper.FormatCompact(total)} ({share})", token.ResolveSeriesColor(groupIdx))],
                ViewportX: evt.PointerX,
                ViewportY: evt.PointerY);
            _tooltip.Show(arena, RootNode, in token, info);
            return;
        }

        for (var r = _ribbonHits.Count - 1; r >= 0; r--)
        {
            var rib = _ribbonHits[r];
            if (PointInPolygon(lx, ly, rib.Poly))
            {
                if (_hoveredGroup.Peek() != rib.I) _hoveredGroup.Value = rib.I;
                var labelI = ResolveGroupLabel(Labels, rib.I);
                var labelJ = ResolveGroupLabel(Labels, rib.J);
                var rows = new List<ArcChartTooltipItem>(2)
                {
                    new($"{labelI} → {labelJ}", ArcChartVectorHelper.FormatCompact(rib.ValIJ), token.ResolveSeriesColor(rib.I))
                };
                if (rib.I != rib.J && rib.ValJI > 1e-9)
                {
                    rows.Add(new($"{labelJ} → {labelI}", ArcChartVectorHelper.FormatCompact(rib.ValJI), token.ResolveSeriesColor(rib.J)));
                }
                var info = new ArcChartTooltipInfo(
                    Title: rib.I == rib.J ? labelI : $"{labelI} ↔ {labelJ}",
                    Subtitle: !string.IsNullOrWhiteSpace(Title) ? Title : "Chord Flow",
                    Items: rows,
                    ViewportX: evt.PointerX,
                    ViewportY: evt.PointerY);
                _tooltip.Show(arena, RootNode, in token, info);
                return;
            }
        }

        HandleCanvasPointerLeave();
    }

    private void HandleCanvasPointerLeave()
    {
        if (_hoveredGroup.Peek() != -1)
        {
            _hoveredGroup.Value = -1;
        }
        _tooltip.Hide();
    }

    private int HitTestOuterArc(float lx, float ly)
    {
        if (_arcHits.Count == 0) return -1;
        var size = ResolvedSize;
        var cx = size * 0.5f;
        var cy = size * 0.5f;
        var outerR = MathF.Max(20f, size * 0.45f);
        var arcThickness = MathF.Max(6f, outerR * 0.13f);
        var dx = lx - cx;
        var dy = ly - cy;
        var dist = MathF.Sqrt((dx * dx) + (dy * dy));
        if (dist < outerR - arcThickness - 3f || dist > outerR + 3f) return -1;

        var deg = ArcChartHoverTooltipHost.NormalizePolarDegreesFromTop(dx, dy);
        for (var i = 0; i < _arcHits.Count; i++)
        {
            var a = _arcHits[i];
            if (deg >= a.StartDeg && deg <= a.EndDeg) return a.GroupIndex;
        }
        return -1;
    }

    private static (float X, float Y)[] SampleChordPolygon(
        float cx, float cy, float chordR,
        float a1, float a2, float b1, float b2, float pull)
    {
        const int arcSteps = 4;
        const int bezSteps = 8;
        var pts = new List<(float X, float Y)>((arcSteps * 2) + (bezSteps * 2) + 2);
        for (var k = 0; k <= arcSteps; k++)
        {
            var a = a1 + ((a2 - a1) * (k / (float)arcSteps));
            pts.Add((cx + (chordR * MathF.Cos(a)), cy + (chordR * MathF.Sin(a))));
        }
        var ax2 = cx + (chordR * MathF.Cos(a2));
        var ay2 = cy + (chordR * MathF.Sin(a2));
        var bx1 = cx + (chordR * MathF.Cos(b1));
        var by1 = cy + (chordR * MathF.Sin(b1));
        var c1x = ax2 + ((cx - ax2) * pull);
        var c1y = ay2 + ((cy - ay2) * pull);
        var c2x = bx1 + ((cx - bx1) * pull);
        var c2y = by1 + ((cy - by1) * pull);
        for (var k = 1; k < bezSteps; k++)
        {
            pts.Add(EvalCubic(ax2, ay2, c1x, c1y, c2x, c2y, bx1, by1, k / (float)bezSteps));
        }
        for (var k = 0; k <= arcSteps; k++)
        {
            var b = b1 + ((b2 - b1) * (k / (float)arcSteps));
            pts.Add((cx + (chordR * MathF.Cos(b)), cy + (chordR * MathF.Sin(b))));
        }
        var bx2 = cx + (chordR * MathF.Cos(b2));
        var by2 = cy + (chordR * MathF.Sin(b2));
        var ax1 = cx + (chordR * MathF.Cos(a1));
        var ay1 = cy + (chordR * MathF.Sin(a1));
        var d1x = bx2 + ((cx - bx2) * pull);
        var d1y = by2 + ((cy - by2) * pull);
        var d2x = ax1 + ((cx - ax1) * pull);
        var d2y = ay1 + ((cy - ay1) * pull);
        for (var k = 1; k < bezSteps; k++)
        {
            pts.Add(EvalCubic(bx2, by2, d1x, d1y, d2x, d2y, ax1, ay1, k / (float)bezSteps));
        }
        return pts.ToArray();
    }

    private static (float X, float Y) EvalCubic(float x0, float y0, float x1, float y1, float x2, float y2, float x3, float y3, float t)
    {
        var u = 1f - t;
        var uu = u * u;
        var tt = t * t;
        return (
            (uu * u * x0) + (3f * uu * t * x1) + (3f * u * tt * x2) + (tt * t * x3),
            (uu * u * y0) + (3f * uu * t * y1) + (3f * u * tt * y2) + (tt * t * y3));
    }

    private static bool PointInPolygon(float px, float py, (float X, float Y)[] poly)
    {
        var inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
        {
            var xi = poly[i].X; var yi = poly[i].Y;
            var xj = poly[j].X; var yj = poly[j].Y;
            if (((yi > py) != (yj > py)) && (px < ((xj - xi) * (py - yi) / (yj - yi + 1e-6f)) + xi))
            {
                inside = !inside;
            }
        }
        return inside;
    }

    private void SyncVector(NodeArena arena)
    {
        if (CanvasNode.IsNone || !arena.IsAlive(CanvasNode)) return;

        var size = ResolvedSize;
        var token = ResolveCurrentChartToken();
        var cx = size * 0.5f;
        var cy = size * 0.5f;
        var outerR = MathF.Max(20f, size * 0.45f);
        var arcThickness = MathF.Max(6f, outerR * 0.13f);
        var outerInnerR = outerR - arcThickness;
        var chordR = MathF.Max(8f, outerInnerR - 3f);

        var mat = Matrix;
        var n = mat?.Count ?? 0;
        var layers = new List<VectorPathLayer>(Math.Max(4, (n * n) + n + 1));
        _arcHits.Clear();
        _ribbonHits.Clear();

        var hasActiveData = false;
        if (mat is not null && n > 0)
        {
            var groupTotals = ComputeGroupTotals(mat);
            var grandTotal = 0.0;
            var activeGroups = 0;
            for (var i = 0; i < n; i++)
            {
                grandTotal += groupTotals[i];
                if (groupTotals[i] > 1e-9) activeGroups++;
            }

            if (grandTotal > 1e-9 && activeGroups > 0)
            {
                hasActiveData = true;
                var gapDeg = activeGroups > 1 ? MathF.Min(5f, 40f / activeGroups) : 0f;
                var availDeg = MathF.Max(1f, 360f - (activeGroups * gapDeg));

                var groupStart = new float[n];
                var groupSweep = new float[n];
                var groupCursor = new float[n];
                var cursorDeg = -90f;

                for (var i = 0; i < n; i++)
                {
                    if (groupTotals[i] <= 1e-9)
                    {
                        groupStart[i] = cursorDeg;
                        groupSweep[i] = 0f;
                        groupCursor[i] = cursorDeg;
                        continue;
                    }

                    var sweep = (float)(groupTotals[i] / grandTotal * availDeg);
                    groupStart[i] = cursorDeg;
                    groupSweep[i] = sweep;
                    groupCursor[i] = cursorDeg;
                    cursorDeg += sweep + gapDeg;
                }

                var selected = _selectedGroup.Value;
                var hovered = _hoveredGroup.Value;
                var activeFocus = hovered >= 0 && hovered < n ? hovered : selected;
                var hasSelection = activeFocus >= 0 && activeFocus < n;

                // 1. Draw interior cubic Bezier chord ribbons first (beneath outer arcs)
                for (var i = 0; i < n; i++)
                {
                    for (var j = i; j < n; j++)
                    {
                        var vIJ = GetCell(mat, i, j);
                        var vJI = i == j ? 0.0 : GetCell(mat, j, i);
                        if (vIJ <= 1e-9 && vJI <= 1e-9) continue;

                        var sweepI = groupTotals[i] > 1e-9 ? (float)(vIJ / groupTotals[i]) * groupSweep[i] : 0f;
                        var a1Deg = groupCursor[i];
                        var a2Deg = a1Deg + sweepI;
                        groupCursor[i] = a2Deg;

                        float b1Deg;
                        float b2Deg;
                        if (i == j)
                        {
                            // Self-loop chord splits its own sub-arc into two halves
                            var half = sweepI * 0.5f;
                            a2Deg = a1Deg + half;
                            b1Deg = a2Deg;
                            b2Deg = a1Deg + sweepI;
                        }
                        else
                        {
                            var sweepJ = groupTotals[j] > 1e-9 ? (float)(vJI / groupTotals[j]) * groupSweep[j] : 0f;
                            b1Deg = groupCursor[j];
                            b2Deg = b1Deg + sweepJ;
                            groupCursor[j] = b2Deg;
                        }

                        var a1 = a1Deg * ArcAdvancedChartGeometry.DegToRad;
                        var a2 = a2Deg * ArcAdvancedChartGeometry.DegToRad;
                        var b1 = b1Deg * ArcAdvancedChartGeometry.DegToRad;
                        var b2 = b2Deg * ArcAdvancedChartGeometry.DegToRad;

                        var ax1 = cx + (chordR * MathF.Cos(a1));
                        var ay1 = cy + (chordR * MathF.Sin(a1));
                        var ax2 = cx + (chordR * MathF.Cos(a2));
                        var ay2 = cy + (chordR * MathF.Sin(a2));
                        var bx1 = cx + (chordR * MathF.Cos(b1));
                        var by1 = cy + (chordR * MathF.Sin(b1));
                        var bx2 = cx + (chordR * MathF.Cos(b2));
                        var by2 = cy + (chordR * MathF.Sin(b2));

                        const float pull = 0.72f;
                        var builder = new VectorPathBuilder(12);
                        ArcAdvancedChartGeometry.AppendCircularArc(builder, cx, cy, chordR, a1, a2, moveToStart: true);
                        builder.CubicTo(
                            ax2 + ((cx - ax2) * pull),
                            ay2 + ((cy - ay2) * pull),
                            bx1 + ((cx - bx1) * pull),
                            by1 + ((cy - by1) * pull),
                            bx1,
                            by1);
                        ArcAdvancedChartGeometry.AppendCircularArc(builder, cx, cy, chordR, b1, b2, moveToStart: false);
                        builder.CubicTo(
                            bx2 + ((cx - bx2) * pull),
                            by2 + ((cy - by2) * pull),
                            ax1 + ((cx - ax1) * pull),
                            ay1 + ((cy - ay1) * pull),
                            ax1,
                            ay1);
                        builder.Close();

                        var dominantGroup = vJI > vIJ ? j : i;
                        var color = token.ResolveSeriesColor(dominantGroup);
                        var isIncident = !hasSelection || i == activeFocus || j == activeFocus;
                        var fillAlpha = isIncident ? (token.IsDark ? 0.56 : 0.44) : 0.10;
                        var strokeAlpha = isIncident ? (token.IsDark ? 0.75 : 0.62) : 0.14;

                        _ribbonHits.Add(new ChordRibbonHit(i, j, vIJ, vJI, SampleChordPolygon(cx, cy, chordR, a1, a2, b1, b2, pull)));

                        layers.Add(ArcChartVectorHelper.CreateFillLayer(
                            builder.Build(),
                            size,
                            size,
                            ArcOklch.WithAlpha(color, fillAlpha),
                            strokeColor: ArcOklch.WithAlpha(color, strokeAlpha),
                            strokeWidth: 0.75f));
                    }
                }

                // 2. Draw outer group annular sectors with crisp rounded Arc Design caps
                for (var i = 0; i < n; i++)
                {
                    if (groupSweep[i] <= 0.1f) continue;

                    _arcHits.Add(new ChordArcHit(i, groupStart[i], groupStart[i] + groupSweep[i], groupTotals[i]));
                    var color = token.ResolveSeriesColor(i);
                    var isEmphasized = !hasSelection || i == activeFocus;
                    var opacity = isEmphasized ? 1f : 0.35f;
                    var segOuterR = isEmphasized && hasSelection ? outerR + 2f : outerR;
                    layers.Add(ArcChartVectorHelper.CreateAnnularSectorLayer(
                        cx,
                        cy,
                        outerInnerR,
                        segOuterR,
                        groupStart[i],
                        groupSweep[i],
                        size,
                        size,
                        color,
                        gapPx: 0f,
                        cornerRadiusPx: 2.5f,
                        opacity: opacity));
                }
            }
        }

        if (!hasActiveData)
        {
            layers.Add(ArcChartVectorHelper.CreateAnnularSectorLayer(
                cx,
                cy,
                outerInnerR,
                outerR,
                startAngleDeg: -90f,
                sweepAngleDeg: 360f,
                size,
                size,
                token.Track,
                opacity: 0.35f));
        }

        VectorPathTable.For(arena).Set(arena, CanvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }

    private static double GetCell(IReadOnlyList<IReadOnlyList<double>> mat, int row, int col)
    {
        if (row < 0 || row >= mat.Count) return 0.0;
        var r = mat[row];
        if (r is null || col < 0 || col >= r.Count) return 0.0;
        return Math.Max(0.0, ArcChartVectorHelper.Sanitize(r[col]));
    }

    private static double[] ComputeGroupTotals(IReadOnlyList<IReadOnlyList<double>>? mat)
    {
        if (mat is null || mat.Count == 0) return [];
        var n = mat.Count;
        var totals = new double[n];
        for (var i = 0; i < n; i++)
        {
            var rowSum = 0.0;
            for (var j = 0; j < n; j++)
            {
                rowSum += GetCell(mat, i, j);
            }
            totals[i] = rowSum;
        }
        return totals;
    }

    private static string ResolveGroupLabel(IReadOnlyList<string>? labels, int index)
        => labels is not null && index >= 0 && index < labels.Count && !string.IsNullOrWhiteSpace(labels[index])
            ? labels[index]
            : string.Format(CultureInfo.InvariantCulture, "Group {0}", index + 1);
}

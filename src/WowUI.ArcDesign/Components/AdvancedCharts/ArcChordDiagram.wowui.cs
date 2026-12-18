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
    private readonly ArcScopedState<int> _selectedGroup = new(-1);
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private NodeId _canvasNode = NodeId.None;
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Currently focused group index, or <c>-1</c> when all chords are equally shown.</summary>
    public int SelectedGroupIndex => _selectedGroup.Value;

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
            if (n == 0) return Array.Empty<ArcChartLegendItem>();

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
            _ = Labels;
            _ = Matrix;
            _ = SizePx;
            _ = _selectedGroup.Value;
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

    private void SyncVector(NodeArena arena)
    {
        if (_canvasNode.IsNone || !arena.IsAlive(_canvasNode)) return;

        var size = ResolvedSize;
        var token = ResolveCurrentChartToken();
        var cx = size * 0.5f;
        var cy = size * 0.5f;
        var outerR = MathF.Max(20f, size * 0.45f);
        var arcThickness = MathF.Max(6f, outerR * 0.13f);
        var outerMidR = outerR - arcThickness * 0.5f;
        var chordR = MathF.Max(8f, outerR - arcThickness - 3f);

        var mat = Matrix;
        var n = mat?.Count ?? 0;
        var layers = new List<VectorPathLayer>(Math.Max(4, n * n + n + 1));

        // Base circular track ring
        var trackPath = VectorPath.CreateCircleArc(cx, cy, outerMidR, -90f, 360f);
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(trackPath, size, size, token.Track, arcThickness, opacity: 0.35f, cap: VectorStrokeCap.Butt));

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
                var gapDeg = activeGroups > 1 ? MathF.Min(5f, 40f / activeGroups) : 0f;
                var availDeg = MathF.Max(1f, 360f - activeGroups * gapDeg);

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
                var hasSelection = selected >= 0 && selected < n;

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

                        var ax1 = cx + chordR * MathF.Cos(a1);
                        var ay1 = cy + chordR * MathF.Sin(a1);
                        var ax2 = cx + chordR * MathF.Cos(a2);
                        var ay2 = cy + chordR * MathF.Sin(a2);
                        var bx1 = cx + chordR * MathF.Cos(b1);
                        var by1 = cy + chordR * MathF.Sin(b1);
                        var bx2 = cx + chordR * MathF.Cos(b2);
                        var by2 = cy + chordR * MathF.Sin(b2);

                        const float pull = 0.72f;
                        var builder = new VectorPathBuilder(12);
                        ArcAdvancedChartGeometry.AppendCircularArc(builder, cx, cy, chordR, a1, a2, moveToStart: true);
                        builder.CubicTo(
                            ax2 + (cx - ax2) * pull,
                            ay2 + (cy - ay2) * pull,
                            bx1 + (cx - bx1) * pull,
                            by1 + (cy - by1) * pull,
                            bx1,
                            by1);
                        ArcAdvancedChartGeometry.AppendCircularArc(builder, cx, cy, chordR, b1, b2, moveToStart: false);
                        builder.CubicTo(
                            bx2 + (cx - bx2) * pull,
                            by2 + (cy - by2) * pull,
                            ax1 + (cx - ax1) * pull,
                            ay1 + (cy - ay1) * pull,
                            ax1,
                            ay1);
                        builder.Close();

                        var dominantGroup = vJI > vIJ ? j : i;
                        var color = token.ResolveSeriesColor(dominantGroup);
                        var isIncident = !hasSelection || i == selected || j == selected;
                        var fillAlpha = isIncident ? (token.IsDark ? 0.56 : 0.44) : 0.10;
                        var strokeAlpha = isIncident ? (token.IsDark ? 0.75 : 0.62) : 0.14;

                        layers.Add(ArcChartVectorHelper.CreateFillLayer(
                            builder.Build(),
                            size,
                            size,
                            ArcOklch.WithAlpha(color, fillAlpha),
                            strokeColor: ArcOklch.WithAlpha(color, strokeAlpha),
                            strokeWidth: 0.75f));
                    }
                }

                // 2. Draw outer group arcs via VectorPath.CreateCircleArc
                for (var i = 0; i < n; i++)
                {
                    if (groupSweep[i] <= 0.1f) continue;

                    var color = token.ResolveSeriesColor(i);
                    var isEmphasized = !hasSelection || i == selected;
                    var opacity = isEmphasized ? 1f : 0.35f;
                    var arcPath = VectorPath.CreateCircleArc(cx, cy, outerMidR, groupStart[i], groupSweep[i]);
                    layers.Add(ArcChartVectorHelper.CreateStrokeLayer(
                        arcPath,
                        size,
                        size,
                        color,
                        isEmphasized && hasSelection ? arcThickness + 2f : arcThickness,
                        opacity: opacity,
                        cap: VectorStrokeCap.Butt));
                }
            }
        }

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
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
        if (mat is null || mat.Count == 0) return Array.Empty<double>();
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

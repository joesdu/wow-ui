using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Hierarchical multi-ring sunburst chart (<c>ArcSunburst.wowui</c> + <c>ArcSunburst.wowui.cs</c>)
/// rendering concentric annular arc segments via <see cref="VectorPath.CreateCircleArc"/> with a live center readout.
/// </summary>
public partial class ArcSunburst
{
    private const int MaxHierarchyDepth = 8;

    private readonly record struct SunburstWedgeHit(
        string Label,
        string PathLabel,
        int Depth,
        int TopBranchIndex,
        float R0,
        float R1,
        float StartDeg,
        float EndDeg,
        double Value,
        ColorRgba Color);

    private readonly ArcScopedState<int> _focusedBranch = new(-1);
    private readonly ArcScopedState<int> _hoveredWedge = new(-1);
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private readonly ArcChartHoverTooltipHost _tooltip = new();
    private readonly List<SunburstWedgeHit> _wedgeHits = new(24);
    private NodeId _canvasNode = NodeId.None;
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Focused top-level branch index, or <c>-1</c> when showing the full root hierarchy.</summary>
    public int FocusedBranchIndex => _focusedBranch.Value;

    /// <summary>Currently hovered wedge index, or <c>-1</c>.</summary>
    public int HoveredWedgeIndex => _hoveredWedge.Value;

    /// <summary>Active floating hover tooltip payload, or <see langword="null"/> when hidden.</summary>
    public ArcChartTooltipInfo? HoveredTooltip => _tooltip.Current;

    /// <summary>Total hierarchical value under <see cref="Root"/>.</summary>
    public double TotalValue => Root is not null ? ComputeNodeValue(Root, 0) : 0.0;

    /// <summary>Maximum child ring depth beneath <see cref="Root"/>.</summary>
    public int MaxDepth => Root is not null ? ComputeMaxDepth(Root, 0) : 0;

    /// <summary>Label shown in the center hub readout.</summary>
    public string ActiveLabel
    {
        get
        {
            var root = Root;
            if (root is null) return string.Empty;
            var branchIdx = _focusedBranch.Value;
            if (root.Children is { Count: > 0 } children && branchIdx >= 0 && branchIdx < children.Count)
            {
                return children[branchIdx].Label ?? string.Empty;
            }
            return root.Label ?? string.Empty;
        }
    }

    /// <summary>Numeric value shown in the center hub readout.</summary>
    public double ActiveValue
    {
        get
        {
            var root = Root;
            if (root is null) return 0.0;
            var branchIdx = _focusedBranch.Value;
            if (root.Children is { Count: > 0 } children && branchIdx >= 0 && branchIdx < children.Count)
            {
                return ComputeNodeValue(children[branchIdx], 1);
            }
            return ComputeNodeValue(root, 0);
        }
    }

    private float ResolvedSize => ArcChartVectorHelper.SanitizeDimension(SizePx, 220f, 64f);
    private bool ShowCenterReadout => Root is not null && (ActiveValue > 0.0 || !string.IsNullOrWhiteSpace(ActiveLabel));
    private string CenterValueText => ActiveValue > 0.0 ? ArcChartVectorHelper.FormatCompact(ActiveValue) : "0";

    internal ArcChartLegendItem[] LegendItems
    {
        get
        {
            _ = _themeRevision.Value;
            var root = Root;
            if (root is null) return Array.Empty<ArcChartLegendItem>();

            var token = ResolveCurrentChartToken();
            var focused = _focusedBranch.Value;
            var total = TotalValue;

            if (root.Children is { Count: > 0 } children)
            {
                var items = new ArcChartLegendItem[children.Count];
                for (var i = 0; i < children.Count; i++)
                {
                    var child = children[i];
                    var val = ComputeNodeValue(child, 1);
                    var pct = total > 1e-9 ? ArcChartVectorHelper.FormatPercent(val / total) : "0%";
                    items[i] = new ArcChartLegendItem(
                        Index: i,
                        Label: child.Label,
                        ValueText: $"{ArcChartVectorHelper.FormatCompact(val)} ({pct})",
                        SwatchColor: child.Color ?? token.ResolveSeriesColor(i),
                        Selected: i == focused);
                }
                return items;
            }

            return
            [
                new ArcChartLegendItem(
                    Index: 0,
                    Label: root.Label,
                    ValueText: ArcChartVectorHelper.FormatCompact(total),
                    SwatchColor: root.Color ?? token.ResolveSeriesColor(0),
                    Selected: focused == 0)
            ];
        }
    }

    /// <summary>Toggles focus highlighting on top-level branch <paramref name="branchIndex"/>.</summary>
    public void FocusBranch(int branchIndex)
    {
        var count = Root?.Children?.Count ?? 0;
        if (count == 0 || branchIndex < 0 || branchIndex >= count)
        {
            _focusedBranch.Value = -1;
            return;
        }
        _focusedBranch.Value = _focusedBranch.Peek() == branchIndex ? -1 : branchIndex;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _focusedBranch.Attach(ref disposables);
        _hoveredWedge.Attach(ref disposables);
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
            _ = Root;
            _ = SizePx;
            _ = _focusedBranch.Value;
            _ = _hoveredWedge.Value;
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
        var name = string.IsNullOrWhiteSpace(Title) ? "Sunburst chart" : Title;
        var value = Root is not null
            ? string.Format(
                CultureInfo.InvariantCulture,
                "{0}: {1}, {2} levels",
                ActiveLabel,
                ArcChartVectorHelper.FormatCompact(ActiveValue),
                Math.Max(1, MaxDepth))
            : "Empty";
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

    private int HitTestWedge(float lx, float ly)
    {
        var size = ResolvedSize;
        var cx = size * 0.5f;
        var cy = size * 0.5f;
        var dx = lx - cx;
        var dy = ly - cy;
        var dist = MathF.Sqrt(dx * dx + dy * dy);
        var deg = ArcChartHoverTooltipHost.NormalizePolarDegreesFromTop(dx, dy);

        for (var i = _wedgeHits.Count - 1; i >= 0; i--)
        {
            var w = _wedgeHits[i];
            if (dist >= w.R0 - 1f && dist <= w.R1 + 1f && deg >= w.StartDeg && deg <= w.EndDeg)
            {
                return i;
            }
        }
        return -1;
    }

    private void HandleStagePointerDown(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || !ArcChartHoverTooltipHost.TryGetCanvasLocalPoint(arena, _canvasNode, ResolvedSize, ResolvedSize, evt, out var lx, out var ly))
        {
            return;
        }
        var hit = HitTestWedge(lx, ly);
        if (hit >= 0 && hit < _wedgeHits.Count)
        {
            var branch = _wedgeHits[hit].TopBranchIndex;
            if (branch >= 0) FocusBranch(branch);
        }
        else
        {
            var size = ResolvedSize;
            var dx = lx - size * 0.5f;
            var dy = ly - size * 0.5f;
            var holeR = MathF.Max(12f, MathF.Max(20f, size * 0.46f) * 0.32f);
            if (dx * dx + dy * dy <= holeR * holeR)
            {
                FocusBranch(-1);
            }
        }
    }

    private void HandleStagePointerMove(RoutedEvent evt)
    {
        var root = Root;
        if (root is null || MountedArena is not { } arena || RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            HandleStagePointerLeave();
            return;
        }
        if (!ArcChartHoverTooltipHost.TryGetCanvasLocalPoint(arena, _canvasNode, ResolvedSize, ResolvedSize, evt, out var lx, out var ly))
        {
            HandleStagePointerLeave();
            return;
        }

        var token = ResolveCurrentChartToken();
        var total = TotalValue;
        var hit = HitTestWedge(lx, ly);
        if (hit >= 0 && hit < _wedgeHits.Count)
        {
            if (_hoveredWedge.Peek() != hit) _hoveredWedge.Value = hit;
            var wedge = _wedgeHits[hit];
            var pct = total > 1e-9 ? ArcChartVectorHelper.FormatPercent(wedge.Value / total) : "0%";
            var info = new ArcChartTooltipInfo(
                Title: wedge.Label,
                Subtitle: wedge.PathLabel,
                Items: [new ArcChartTooltipItem($"Level {wedge.Depth}", $"{ArcChartVectorHelper.FormatCompact(wedge.Value)} ({pct})", wedge.Color)],
                ViewportX: evt.PointerX,
                ViewportY: evt.PointerY);
            _tooltip.Show(arena, RootNode, in token, info);
            return;
        }

        var size = ResolvedSize;
        var dx = lx - size * 0.5f;
        var dy = ly - size * 0.5f;
        var holeR = MathF.Max(12f, MathF.Max(20f, size * 0.46f) * 0.32f);
        if (dx * dx + dy * dy <= holeR * holeR)
        {
            if (_hoveredWedge.Peek() != -1) _hoveredWedge.Value = -1;
            var info = new ArcChartTooltipInfo(
                Title: string.IsNullOrWhiteSpace(root.Label) ? "Root" : root.Label,
                Subtitle: !string.IsNullOrWhiteSpace(Title) ? Title : "Total Hierarchy",
                Items: [new ArcChartTooltipItem("Total", ArcChartVectorHelper.FormatCompact(total), token.Accent)],
                ViewportX: evt.PointerX,
                ViewportY: evt.PointerY);
            _tooltip.Show(arena, RootNode, in token, info);
            return;
        }

        HandleStagePointerLeave();
    }

    private void HandleStagePointerLeave()
    {
        if (_hoveredWedge.Peek() != -1)
        {
            _hoveredWedge.Value = -1;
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
        var outerR = MathF.Max(20f, size * 0.46f);
        var holeR = MathF.Max(12f, outerR * 0.32f);

        var layers = new List<VectorPathLayer>(24);
        _wedgeHits.Clear();
        var root = Root;

        // Subtle base guide track
        var baseMidR = (holeR + outerR) * 0.5f;
        var baseTrack = VectorPath.CreateCircleArc(cx, cy, baseMidR, -90f, 360f);
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(baseTrack, size, size, token.Track, MathF.Max(2f, outerR - holeR), opacity: 0.20f, cap: VectorStrokeCap.Butt));

        if (root is not null)
        {
            var total = ComputeNodeValue(root, 0);
            if (total > 1e-9)
            {
                if (root.Children is { Count: > 0 } topChildren)
                {
                    var ringCount = Math.Max(1, ComputeMaxDepth(root, 0));
                    var ringGap = ringCount > 1 ? 2f : 0f;
                    var ringThickness = MathF.Max(4f, (outerR - holeR - ringGap * (ringCount - 1)) / ringCount);
                    var focused = _focusedBranch.Value;
                    var hasFocus = focused >= 0 && focused < topChildren.Count;

                    var hoveredWedge = _hoveredWedge.Value;
                    var effectiveFocus = hasFocus ? focused : -1;
                    EmitChildrenRings(
                        layers,
                        _wedgeHits,
                        topChildren,
                        depth: 1,
                        parentPath: string.IsNullOrWhiteSpace(root.Label) ? string.Empty : root.Label,
                        startDeg: -90f,
                        sweepDeg: 360f,
                        cx,
                        cy,
                        size,
                        holeR,
                        ringThickness,
                        ringGap,
                        inheritedColor: default,
                        topBranchIndex: -1,
                        focusedBranch: effectiveFocus,
                        hoveredWedgeIndex: hoveredWedge,
                        in token);
                }
                else
                {
                    var thickness = MathF.Max(4f, outerR - holeR);
                    var midR = holeR + thickness * 0.5f;
                    var arcPath = VectorPath.CreateCircleArc(cx, cy, midR, -90f, 360f);
                    var color = root.Color ?? token.ResolveSeriesColor(0);
                    _wedgeHits.Add(new SunburstWedgeHit(root.Label, root.Label, 1, 0, holeR, outerR, -90f, 270f, total, color));
                    layers.Add(ArcChartVectorHelper.CreateStrokeLayer(arcPath, size, size, color, thickness, cap: VectorStrokeCap.Butt));
                }
            }
        }

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }

    private static void EmitChildrenRings(
        List<VectorPathLayer> layers,
        List<SunburstWedgeHit> hits,
        IReadOnlyList<ArcSunburstNode> children,
        int depth,
        string parentPath,
        float startDeg,
        float sweepDeg,
        float cx,
        float cy,
        float size,
        float holeR,
        float ringThickness,
        float ringGap,
        ColorRgba inheritedColor,
        int topBranchIndex,
        int focusedBranch,
        int hoveredWedgeIndex,
        in ArcChartToken token)
    {
        if (depth > MaxHierarchyDepth || children.Count == 0 || sweepDeg <= 0.25f) return;

        var sum = 0.0;
        var vals = new double[children.Count];
        for (var i = 0; i < children.Count; i++)
        {
            vals[i] = ComputeNodeValue(children[i], depth);
            sum += vals[i];
        }
        if (sum <= 1e-9) return;

        var ringInner = holeR + (depth - 1) * (ringThickness + ringGap);
        var midR = ringInner + ringThickness * 0.5f;
        var angGap = children.Count > 1 ? 1.2f : 0f;
        var cursorDeg = startDeg;

        for (var i = 0; i < children.Count; i++)
        {
            var val = vals[i];
            if (val <= 1e-9) continue;

            var child = children[i];
            var branchIdx = depth == 1 ? i : topBranchIndex;
            var rawSweep = (float)(val / sum * sweepDeg);
            var effGap = rawSweep > angGap * 2.5f ? angGap : 0f;
            var drawStart = cursorDeg + effGap * 0.5f;
            var drawSweep = MathF.Max(0.4f, rawSweep - effGap);
            var wedgeStart = cursorDeg;
            var wedgeEnd = cursorDeg + rawSweep;
            cursorDeg += rawSweep;

            var baseColor = depth == 1
                ? (child.Color ?? token.ResolveSeriesColor(i))
                : (child.Color ?? inheritedColor);

            var fullPath = string.IsNullOrEmpty(parentPath) ? child.Label : $"{parentPath} / {child.Label}";
            var thisWedgeIdx = hits.Count;
            hits.Add(new SunburstWedgeHit(child.Label, fullPath, depth, branchIdx, ringInner, ringInner + ringThickness, wedgeStart, wedgeEnd, val, baseColor));

            var depthAlpha = Math.Clamp(1.0 - (depth - 1) * 0.16, 0.42, 1.0);
            var isHovered = thisWedgeIdx == hoveredWedgeIndex;
            var isFocused = (focusedBranch < 0 || branchIdx == focusedBranch) && (hoveredWedgeIndex < 0 || isHovered);
            var finalOpacity = isHovered ? 1f : (float)(isFocused ? depthAlpha : depthAlpha * 0.34);

            var arcPath = VectorPath.CreateCircleArc(cx, cy, midR, drawStart, drawSweep);
            layers.Add(ArcChartVectorHelper.CreateStrokeLayer(
                arcPath,
                size,
                size,
                baseColor,
                isHovered ? ringThickness + 2f : ringThickness,
                opacity: finalOpacity,
                cap: VectorStrokeCap.Butt));

            if (child.Children is { Count: > 0 } grandchildren && depth < MaxHierarchyDepth)
            {
                EmitChildrenRings(
                    layers,
                    hits,
                    grandchildren,
                    depth + 1,
                    fullPath,
                    drawStart,
                    drawSweep,
                    cx,
                    cy,
                    size,
                    holeR,
                    ringThickness,
                    ringGap,
                    baseColor,
                    branchIdx,
                    focusedBranch,
                    hoveredWedgeIndex,
                    in token);
            }
        }
    }

    private static double ComputeNodeValue(ArcSunburstNode node, int depth)
    {
        var own = Math.Max(0.0, ArcChartVectorHelper.Sanitize(node.Value));
        if (depth >= MaxHierarchyDepth || node.Children is null || node.Children.Count == 0)
        {
            return own;
        }

        var childSum = 0.0;
        for (var i = 0; i < node.Children.Count; i++)
        {
            childSum += ComputeNodeValue(node.Children[i], depth + 1);
        }
        return Math.Max(own, childSum);
    }

    private static int ComputeMaxDepth(ArcSunburstNode node, int depth)
    {
        if (depth >= MaxHierarchyDepth || node.Children is null || node.Children.Count == 0)
        {
            return depth;
        }

        var max = depth;
        for (var i = 0; i < node.Children.Count; i++)
        {
            var d = ComputeMaxDepth(node.Children[i], depth + 1);
            if (d > max) max = d;
        }
        return max;
    }
}

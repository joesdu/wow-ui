using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts MindMap relation graph arranging root branches symmetrically across left and
/// right sides with smooth cubic Bezier connectors and branch-colored rounded node cards.
/// </summary>
public sealed class MindMapGraph : ChartCanvasBase
{
    private readonly Signal<ChartHierarchyNode?> _rootSig = new(null);
    private readonly Signal<bool> _balancedSidesSig = new(true);
    private readonly Signal<float> _nodeWidthSig = new(74f);
    private readonly Signal<float> _nodeHeightSig = new(24f);

    /// <summary>Initializes a <see cref="MindMapGraph"/> with Cartesian axes and grid disabled by default.</summary>
    public MindMapGraph()
    {
        ShowAxes = false;
        ShowGrid = false;
    }

    /// <summary>Central mind-map topic and hierarchical idea branches.</summary>
    public ChartHierarchyNode? Root
    {
        get => _rootSig.Value;
        set => _rootSig.Value = value;
    }

    /// <summary>When <see langword="true"/>, balances top-level branches evenly onto left and right sides (default <see langword="true"/>).</summary>
    public bool BalancedSides
    {
        get => _balancedSidesSig.Value;
        set => _balancedSidesSig.Value = value;
    }

    /// <summary>Target node box width in logical pixels before automatic viewport fit (default <c>74</c>).</summary>
    public float NodeWidth
    {
        get => _nodeWidthSig.Value;
        set => _nodeWidthSig.Value = float.IsFinite(value) ? Math.Clamp(value, 28f, 160f) : 74f;
    }

    /// <summary>Target node box height in logical pixels before automatic viewport fit (default <c>24</c>).</summary>
    public float NodeHeight
    {
        get => _nodeHeightSig.Value;
        set => _nodeHeightSig.Value = float.IsFinite(value) ? Math.Clamp(value, 14f, 64f) : 24f;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (12f, 12f, 12f, 12f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var root = Root;
        if (root is null)
        {
            return;
        }

        var balanced = BalancedSides;
        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;

        var rightBranches = new List<(ChartHierarchyNode Node, int ColorIdx)>();
        var leftBranches = new List<(ChartHierarchyNode Node, int ColorIdx)>();

        if (root.Children is { Count: > 0 })
        {
            for (var i = 0; i < root.Children.Count; i++)
            {
                var ch = root.Children[i];
                context.RegisterLegendItem(ch.Id, ch.Label, context.Token.GetSeriesColor(i));
                if (!context.IsSeriesVisible(ch.Id))
                {
                    continue;
                }

                if (balanced && i % 2 == 1)
                {
                    leftBranches.Add((ch, i));
                }
                else
                {
                    rightBranches.Add((ch, i));
                }
            }
        }
        else
        {
            context.RegisterLegendItem(root.Id, root.Label, context.Token.GetSeriesColor(0));
        }

        var maxDepthRight = ComputeBranchDepth(rightBranches);
        var maxDepthLeft = ComputeBranchDepth(leftBranches);
        var maxSideDepth = Math.Max(1, Math.Max(maxDepthRight, maxDepthLeft));

        var rootCx = balanced && leftBranches.Count > 0
            ? plot.CenterX
            : plot.Left + MathF.Min(NodeWidth * 0.6f, plot.Width * 0.16f);
        var rootCy = plot.CenterY;

        var availRight = MathF.Max(20f, plot.Right - rootCx);
        var availLeft = MathF.Max(20f, rootCx - plot.Left);
        var stepRight = availRight / (maxDepthRight + 0.7f);
        var stepLeft = leftBranches.Count > 0 ? availLeft / (maxDepthLeft + 0.7f) : stepRight;
        var nodeW = MathF.Min(NodeWidth, MathF.Min(stepRight, stepLeft) * 0.72f);
        nodeW = MathF.Max(20f, nodeW);

        var totalRightLeaves = Math.Max(1, CountLeaves(rightBranches));
        var totalLeftLeaves = Math.Max(1, CountLeaves(leftBranches));
        var maxSideLeaves = Math.Max(totalRightLeaves, totalLeftLeaves);
        var nodeH = MathF.Min(NodeHeight, MathF.Max(10f, (plot.Height / Math.Max(1, maxSideLeaves)) * 0.72f));

        // Emit right side branches
        LayoutSide(
            context,
            rightBranches,
            rootCx,
            rootCy,
            dir: 1f,
            stepX: stepRight,
            plot.Top,
            plot.Height,
            nodeW,
            nodeH,
            rootHalfW: nodeW * 0.55f);

        // Emit left side branches
        if (leftBranches.Count > 0)
        {
            LayoutSide(
                context,
                leftBranches,
                rootCx,
                rootCy,
                dir: -1f,
                stepX: stepLeft,
                plot.Top,
                plot.Height,
                nodeW,
                nodeH,
                rootHalfW: nodeW * 0.55f);
        }

        // Draw central root node on top
        var rootW = MathF.Min(nodeW * 1.15f, plot.Width * 0.28f);
        var rootH = MathF.Min(nodeH * 1.25f, 34f);
        var rootColor = context.Token.GetSeriesColor(0);
        context.AddLayer(ChartPathBuilder.CreateRectLayer(
            rootCx - rootW * 0.5f,
            rootCy - rootH * 0.5f,
            rootW,
            rootH,
            vw,
            vh,
            rootColor,
            radius: 6f,
            strokeColor: context.Token.PlotBackgroundColor,
            strokeWidth: 1.5f));

        context.AddTextAnnotation(
            rootCx,
            rootCy,
            root.Label,
            10.5f,
            new ColorRgba(255, 255, 255, 255),
            ChartTextAlign.Center,
            fontWeight: 600,
            maxWidth: MathF.Max(20f, rootW - 6f),
            boxHeight: rootH);

        var rootTip = new ChartTooltipInfo(root.Label, root.Tag ?? "Root", root.Subtitle ?? $"{rightBranches.Count + leftBranches.Count} branches", rootCx, rootCy);
        context.AddHitRegion(new ChartHitRegion(rootCx - rootW * 0.5f, rootCy - rootH * 0.5f, rootW, rootH, rootTip, root.Id));
        _ = maxSideDepth;
    }

    private static void LayoutSide(
        ChartRenderContext context,
        List<(ChartHierarchyNode Node, int ColorIdx)> branches,
        float parentCx,
        float parentCy,
        float dir,
        float stepX,
        float bandTop,
        float bandHeight,
        float nodeW,
        float nodeH,
        float rootHalfW)
    {
        if (branches.Count == 0)
        {
            return;
        }

        var totalLeaves = Math.Max(1, CountLeaves(branches));
        var yCursor = bandTop;
        var parentAnchorX = parentCx + dir * rootHalfW;

        for (var i = 0; i < branches.Count; i++)
        {
            var (branch, colorIdx) = branches[i];
            var leaves = Math.Max(1, CountNodeLeaves(branch));
            var sliceH = bandHeight * (leaves / (float)totalLeaves);
            var childCy = yCursor + sliceH * 0.5f;
            var childCx = parentCx + dir * stepX;
            var color = context.Token.GetSeriesColor(colorIdx);

            EmitSubtree(
                context,
                branch,
                parentAnchorX,
                parentCy,
                childCx,
                childCy,
                dir,
                stepX,
                yCursor,
                sliceH,
                nodeW,
                nodeH,
                color,
                branch.Id,
                depth: 1);

            yCursor += sliceH;
        }
    }

    private static void EmitSubtree(
        ChartRenderContext context,
        ChartHierarchyNode node,
        float parentAnchorX,
        float parentY,
        float cx,
        float cy,
        float dir,
        float stepX,
        float bandTop,
        float bandHeight,
        float nodeW,
        float nodeH,
        ColorRgba branchColor,
        string topSeriesKey,
        int depth)
    {
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var boxW = MathF.Max(16f, nodeW * MathF.Pow(0.92f, depth - 1));
        var boxH = MathF.Max(10f, nodeH * MathF.Pow(0.94f, depth - 1));
        var targetAnchorX = cx - dir * (boxW * 0.5f);
        var midX = (parentAnchorX + targetAnchorX) * 0.5f;

        // Smooth cubic Bezier S-curve branch connector
        context.AddLayer(ChartPathBuilder.CreateCubicEdgeLayer(
            parentAnchorX,
            parentY,
            midX,
            parentY,
            midX,
            cy,
            targetAnchorX,
            cy,
            vw,
            vh,
            branchColor,
            strokeWidth: MathF.Max(1.2f, 2.4f - depth * 0.35f)));

        // Rounded node card with branch-colored left/right accent bar
        var rx = cx - boxW * 0.5f;
        var ry = cy - boxH * 0.5f;
        context.AddLayer(ChartPathBuilder.CreateRectLayer(
            rx,
            ry,
            boxW,
            boxH,
            vw,
            vh,
            branchColor.WithAlpha(depth == 1 ? 0.24f : 0.14f),
            radius: 4f,
            strokeColor: branchColor,
            strokeWidth: 1.2f));

        var accentX = dir > 0f ? rx : rx + boxW - 3f;
        context.AddLayer(ChartPathBuilder.CreateRectLayer(accentX, ry, 3f, boxH, vw, vh, branchColor, radius: 1.5f));

        context.AddTextAnnotation(
            cx + (dir > 0f ? 1.5f : -1.5f),
            cy,
            node.Label,
            depth == 1 ? 10f : 9f,
            context.Token.TitleColor,
            ChartTextAlign.Center,
            fontWeight: depth == 1 ? 600 : 400,
            maxWidth: MathF.Max(16f, boxW - 6f),
            boxHeight: boxH);

        var tip = new ChartTooltipInfo(
            node.Label,
            node.Tag ?? topSeriesKey,
            node.Subtitle ?? LinearScale.FormatValue(node.Value),
            cx,
            cy);
        context.AddHitRegion(new ChartHitRegion(rx, ry, boxW, boxH, tip, topSeriesKey));

        if (node.Children is null || node.Children.Count == 0)
        {
            return;
        }

        var totalLeaves = Math.Max(1, CountNodeLeaves(node));
        var yCursor = bandTop;
        var outAnchorX = cx + dir * (boxW * 0.5f);

        for (var i = 0; i < node.Children.Count; i++)
        {
            var child = node.Children[i];
            var leaves = Math.Max(1, CountNodeLeaves(child));
            var sliceH = bandHeight * (leaves / (float)totalLeaves);
            var childCy = yCursor + sliceH * 0.5f;
            var childCx = cx + dir * stepX;

            EmitSubtree(
                context,
                child,
                outAnchorX,
                cy,
                childCx,
                childCy,
                dir,
                stepX,
                yCursor,
                sliceH,
                nodeW,
                nodeH,
                branchColor,
                topSeriesKey,
                depth + 1);

            yCursor += sliceH;
        }
    }

    private static int CountLeaves(List<(ChartHierarchyNode Node, int ColorIdx)> list)
    {
        var total = 0;
        for (var i = 0; i < list.Count; i++) total += CountNodeLeaves(list[i].Node);
        return total;
    }

    private static int CountNodeLeaves(ChartHierarchyNode node)
    {
        if (node.Children is null || node.Children.Count == 0) return 1;
        var total = 0;
        for (var i = 0; i < node.Children.Count; i++) total += CountNodeLeaves(node.Children[i]);
        return Math.Max(1, total);
    }

    private static int ComputeBranchDepth(List<(ChartHierarchyNode Node, int ColorIdx)> list)
    {
        var maxD = 0;
        for (var i = 0; i < list.Count; i++)
        {
            var d = ComputeNodeDepth(list[i].Node);
            if (d > maxD) maxD = d;
        }

        return maxD;
    }

    private static int ComputeNodeDepth(ChartHierarchyNode node)
    {
        if (node.Children is null || node.Children.Count == 0) return 1;
        var maxD = 0;
        for (var i = 0; i < node.Children.Count; i++)
        {
            var d = ComputeNodeDepth(node.Children[i]);
            if (d > maxD) maxD = d;
        }

        return maxD + 1;
    }
}

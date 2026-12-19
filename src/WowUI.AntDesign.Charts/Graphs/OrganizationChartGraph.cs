using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts OrganizationChart relation graph performing a top-down tidy Reingold-Tilford-style
/// hierarchy layout with orthogonal stepped bus connectors and role-accented organizational cards.
/// </summary>
public sealed class OrganizationChartGraph : ChartCanvasBase
{
    private readonly Signal<ChartHierarchyNode?> _rootSig = new(null);
    private readonly Signal<float> _nodeWidthSig = new(86f);
    private readonly Signal<float> _nodeHeightSig = new(30f);

    /// <summary>Initializes an <see cref="OrganizationChartGraph"/> with Cartesian axes and grid disabled by default.</summary>
    public OrganizationChartGraph()
    {
        ShowAxes = false;
        ShowGrid = false;
    }

    /// <summary>Root executive/organization node.</summary>
    public ChartHierarchyNode? Root
    {
        get => _rootSig.Value;
        set => _rootSig.Value = value;
    }

    /// <summary>Maximum role card width in logical pixels (default <c>86</c>).</summary>
    public float NodeWidth
    {
        get => _nodeWidthSig.Value;
        set => _nodeWidthSig.Value = float.IsFinite(value) ? Math.Clamp(value, 32f, 180f) : 86f;
    }

    /// <summary>Maximum role card height in logical pixels (default <c>30</c>).</summary>
    public float NodeHeight
    {
        get => _nodeHeightSig.Value;
        set => _nodeHeightSig.Value = float.IsFinite(value) ? Math.Clamp(value, 16f, 64f) : 30f;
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

        if (root.Children is { Count: > 0 })
        {
            for (var i = 0; i < root.Children.Count; i++)
            {
                var dept = root.Children[i];
                context.RegisterLegendItem(dept.Id, dept.Label, context.Token.GetSeriesColor(i + 1));
            }
        }
        else
        {
            context.RegisterLegendItem(root.Id, root.Label, context.Token.GetSeriesColor(0));
        }

        var plot = context.PlotBounds;
        var totalLeaves = Math.Max(1, CountLeaves(root, depth: 0, context));
        var maxDepth = Math.Max(1, ComputeDepth(root, depth: 0, context));
        var levelCount = maxDepth + 1;

        var slotW = plot.Width / totalLeaves;
        var slotH = plot.Height / levelCount;
        var cardW = Math.Clamp(slotW * 0.80f, 22f, NodeWidth);
        var cardH = Math.Clamp(slotH * 0.52f, 14f, NodeHeight);

        _ = LayoutOrgNode(
            context,
            root,
            depth: 0,
            bandLeft: plot.Left,
            bandWidth: plot.Width,
            plotTop: plot.Top,
            slotH,
            cardW,
            cardH,
            colorIdx: 0,
            seriesKey: root.Id);
    }

    private static (float Cx, float Top, float Bottom) LayoutOrgNode(
        ChartRenderContext context,
        ChartHierarchyNode node,
        int depth,
        float bandLeft,
        float bandWidth,
        float plotTop,
        float slotH,
        float cardW,
        float cardH,
        int colorIdx,
        string seriesKey)
    {
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;

        var visibleChildren = new List<(ChartHierarchyNode Node, int Leaves, int ColorIdx, string Key)>();
        var childLeafSum = 0;
        if (node.Children is { Count: > 0 })
        {
            for (var i = 0; i < node.Children.Count; i++)
            {
                var ch = node.Children[i];
                if (depth == 0 && !context.IsSeriesVisible(ch.Id))
                {
                    continue;
                }

                var l = Math.Max(1, CountLeaves(ch, depth + 1, context));
                visibleChildren.Add((ch, l, depth == 0 ? i + 1 : colorIdx, depth == 0 ? ch.Id : seriesKey));
                childLeafSum += l;
            }
        }

        var top = plotTop + depth * slotH + (slotH - cardH) * 0.5f;
        var bottom = top + cardH;
        float cx;

        if (visibleChildren.Count == 0)
        {
            cx = bandLeft + bandWidth * 0.5f;
        }
        else
        {
            var childPositions = new (float Cx, float Top, float Bottom)[visibleChildren.Count];
            var xCursor = bandLeft;
            for (var i = 0; i < visibleChildren.Count; i++)
            {
                var (ch, leaves, cCol, cKey) = visibleChildren[i];
                var sliceW = bandWidth * (leaves / (float)Math.Max(1, childLeafSum));
                childPositions[i] = LayoutOrgNode(context, ch, depth + 1, xCursor, sliceW, plotTop, slotH, cardW, cardH, cCol, cKey);
                xCursor += sliceW;
            }

            // Center parent cleanly over first and last child (tidy tree rule)
            cx = (childPositions[0].Cx + childPositions[^1].Cx) * 0.5f;
            var busY = bottom + (childPositions[0].Top - bottom) * 0.5f;

            // Vertical stem down from parent to bus
            Span<(float X, float Y)> stem = [(cx, bottom), (cx, busY)];
            context.AddLayer(ChartPathBuilder.CreateLineLayer(stem, vw, vh, context.Token.AxisLineColor, 1.5f));

            // Horizontal bus spanning children
            if (childPositions.Length > 1)
            {
                Span<(float X, float Y)> bus = [(childPositions[0].Cx, busY), (childPositions[^1].Cx, busY)];
                context.AddLayer(ChartPathBuilder.CreateLineLayer(bus, vw, vh, context.Token.AxisLineColor, 1.5f));
            }

            // Vertical drops into each child card
            for (var i = 0; i < childPositions.Length; i++)
            {
                Span<(float X, float Y)> drop = [(childPositions[i].Cx, busY), (childPositions[i].Cx, childPositions[i].Top)];
                context.AddLayer(ChartPathBuilder.CreateLineLayer(drop, vw, vh, context.Token.AxisLineColor, 1.5f));
            }
        }

        var rx = cx - cardW * 0.5f;
        var color = context.Token.GetSeriesColor(colorIdx);

        // Role card body + colored top executive/department header stripe
        context.AddLayer(ChartPathBuilder.CreateRectLayer(
            rx,
            top,
            cardW,
            cardH,
            vw,
            vh,
            context.Token.PlotBackgroundColor,
            radius: 4f,
            strokeColor: color,
            strokeWidth: 1.4f));

        var stripeH = MathF.Min(5f, cardH * 0.25f);
        context.AddLayer(ChartPathBuilder.CreateRectLayer(
            rx,
            top,
            cardW,
            stripeH,
            vw,
            vh,
            color,
            radius: 2f));

        context.AddTextAnnotation(
            cx,
            top + stripeH + (cardH - stripeH) * 0.5f,
            node.Label,
            Math.Clamp(cardH * 0.34f, 8.5f, 10.5f),
            context.Token.TitleColor,
            ChartTextAlign.Center,
            fontWeight: depth == 0 ? 600 : 500,
            maxWidth: MathF.Max(16f, cardW - 6f),
            boxHeight: MathF.Max(12f, cardH - stripeH));

        var subtitle = !string.IsNullOrEmpty(node.Subtitle)
            ? node.Subtitle!
            : (!string.IsNullOrEmpty(node.Tag) ? node.Tag! : $"Level {depth}");
        var tip = new ChartTooltipInfo(node.Label, node.Tag ?? "Role", subtitle, cx, top + cardH * 0.5f);
        context.AddHitRegion(new ChartHitRegion(rx, top, cardW, cardH, tip, seriesKey));

        return (cx, top, bottom);
    }

    private static int CountLeaves(ChartHierarchyNode node, int depth, ChartRenderContext context)
    {
        if (node.Children is null || node.Children.Count == 0) return 1;
        var sum = 0;
        for (var i = 0; i < node.Children.Count; i++)
        {
            if (depth == 0 && !context.IsSeriesVisible(node.Children[i].Id)) continue;
            sum += CountLeaves(node.Children[i], depth + 1, context);
        }

        return Math.Max(1, sum);
    }

    private static int ComputeDepth(ChartHierarchyNode node, int depth, ChartRenderContext context)
    {
        if (node.Children is null || node.Children.Count == 0) return depth;
        var maxD = depth;
        for (var i = 0; i < node.Children.Count; i++)
        {
            if (depth == 0 && !context.IsSeriesVisible(node.Children[i].Id)) continue;
            var d = ComputeDepth(node.Children[i], depth + 1, context);
            if (d > maxD) maxD = d;
        }

        return maxD;
    }
}

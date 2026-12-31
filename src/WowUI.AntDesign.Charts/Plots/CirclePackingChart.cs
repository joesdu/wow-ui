using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts CirclePacking plot packing nested hierarchical circles proportionally
/// to leaf/subtree values inside enclosing parent boundaries.
/// </summary>
public sealed class CirclePackingChart : ChartCanvasBase
{
    private readonly Signal<ChartHierarchyNode?> _rootSig = new(null);
    private readonly Signal<float> _paddingSig = new(3f);
    private readonly Signal<float> _fillOpacitySig = new(0.32f);

    /// <summary>Initializes a <see cref="CirclePackingChart"/> with axes and grid disabled by default.</summary>
    public CirclePackingChart()
    {
        ShowAxes = false;
        ShowGrid = false;
    }

    /// <summary>Hierarchical root node whose subtree is packed into nested circles.</summary>
    public ChartHierarchyNode? Root
    {
        get => _rootSig.Value;
        set => _rootSig.Value = value;
    }

    /// <summary>Inner separation padding between sibling circles in logical pixels (default <c>3</c>).</summary>
    public float Padding
    {
        get => _paddingSig.Value;
        set => _paddingSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0f, 16f) : 3f;
    }

    /// <summary>Base circle fill opacity for container levels (default <c>0.32</c>).</summary>
    public float FillOpacity
    {
        get => _fillOpacitySig.Value;
        set => _fillOpacitySig.Value = float.IsFinite(value) ? Math.Clamp(value, 0.08f, 0.95f) : 0.32f;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (10f, 10f, 10f, 10f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var root = Root;
        if (root is null)
        {
            return;
        }

        var padding = Padding;
        var baseOpacity = FillOpacity;
        var plot = context.PlotBounds;
        var maxR = MathF.Max(12f, MathF.Min(plot.Width, plot.Height) * 0.48f);

        // Register top-level branches in legend
        if (root.Children is { Count: > 0 })
        {
            for (var i = 0; i < root.Children.Count; i++)
            {
                var child = root.Children[i];
                context.RegisterLegendItem(child.Id, child.Label, context.Token.GetSeriesColor(i));
            }
        }
        else
        {
            context.RegisterLegendItem(root.Id, root.Label, context.Token.GetSeriesColor(0));
        }

        PackAndEmit(
            context,
            root,
            plot.CenterX,
            plot.CenterY,
            maxR,
            depth: 0,
            branchColorIdx: 0,
            padding,
            baseOpacity);
    }

    private static void PackAndEmit(
        ChartRenderContext context,
        ChartHierarchyNode node,
        float cx,
        float cy,
        float radius,
        int depth,
        int branchColorIdx,
        float padding,
        float baseOpacity)
    {
        if (radius < 1.5f)
        {
            return;
        }

        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var isLeaf = node.Children is null || node.Children.Count == 0;
        var color = depth == 0
            ? context.Token.GetSeriesColor(2)
            : context.Token.GetSeriesColor(branchColorIdx);

        var opacity = isLeaf
            ? Math.Clamp(baseOpacity + 0.42f, 0.55f, 0.92f)
            : Math.Clamp(baseOpacity - (depth * 0.04f), 0.12f, 0.5f);

        context.AddLayer(ChartPathBuilder.CreateCircleLayer(
            cx,
            cy,
            radius,
            vw,
            vh,
            color.WithAlpha(opacity),
            strokeColor: color,
            strokeWidth: depth == 0 ? 1.5f : 1.2f));

        var totalVal = ComputeSubtreeValue(node);
        var tip = new ChartTooltipInfo(node.Label, node.Tag ?? $"Level {depth}", LinearScale.FormatValue(totalVal), cx, cy);
        var hitR = MathF.Max(6f, radius * 0.85f);
        context.AddHitRegion(new ChartHitRegion(cx - hitR, cy - hitR, hitR * 2f, hitR * 2f, tip, node.Id));

        if (isLeaf)
        {
            return;
        }

        var visibleChildren = new List<(ChartHierarchyNode Node, double Value, int ColorIdx)>(node.Children!.Count);
        for (var i = 0; i < node.Children.Count; i++)
        {
            var ch = node.Children[i];
            var colIdx = depth == 0 ? i : branchColorIdx;
            if (depth == 0 && !context.IsSeriesVisible(ch.Id))
            {
                continue;
            }

            var val = ComputeSubtreeValue(ch);
            if (val > 0.0)
            {
                visibleChildren.Add((ch, val, colIdx));
            }
        }

        if (visibleChildren.Count == 0)
        {
            return;
        }

        var innerAvailable = MathF.Max(2f, radius - padding);
        if (visibleChildren.Count == 1)
        {
            var only = visibleChildren[0];
            PackAndEmit(context, only.Node, cx, cy, innerAvailable * 0.88f, depth + 1, only.ColorIdx, padding * 0.7f, baseOpacity);
            return;
        }

        // Sort largest-first for deterministic tight packing (normalize by maxValue in double to prevent float overflow)
        visibleChildren.Sort(static (a, b) => b.Value.CompareTo(a.Value));
        var count = visibleChildren.Count;
        var maxChildVal = Math.Max(1e-12, visibleChildren[0].Value);
        var unitRadii = new float[count];
        for (var i = 0; i < count; i++)
        {
            var normVal = double.IsFinite(visibleChildren[i].Value) ? Math.Clamp(visibleChildren[i].Value / maxChildVal, 0.0, 1.0) : 0.0;
            unitRadii[i] = MathF.Max(0.05f, (float)Math.Sqrt(normVal));
        }

        // Deterministic tangent ring / spiral packing in local coordinates
        var placed = new (float X, float Y, float R)[count];
        placed[0] = (0f, 0f, unitRadii[0]);
        if (count >= 2)
        {
            placed[1] = (unitRadii[0] + unitRadii[1], 0f, unitRadii[1]);
        }

        for (var i = 2; i < count; i++)
        {
            var r = unitRadii[i];
            var bestX = 0f;
            var bestY = 0f;
            var bestDistSq = float.PositiveInfinity;

            // Search tangent candidates around already placed circles
            for (var a = 0; a < i; a++)
            {
                var stepCount = 24;
                var orbitR = placed[a].R + r;
                for (var s = 0; s < stepCount; s++)
                {
                    var ang = s * (2f * MathF.PI / stepCount);
                    var candX = placed[a].X + (orbitR * MathF.Cos(ang));
                    var candY = placed[a].Y + (orbitR * MathF.Sin(ang));
                    if (OverlapsPlaced(placed, i, candX, candY, r))
                    {
                        continue;
                    }

                    var dSq = (candX * candX) + (candY * candY);
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestX = candX;
                        bestY = candY;
                    }
                }
            }

            if (!float.IsFinite(bestDistSq))
            {
                var ang = i * 2.3999632f; // Golden angle fallback
                var dist = unitRadii[0] + (r * 2f);
                bestX = dist * MathF.Cos(ang);
                bestY = dist * MathF.Sin(ang);
            }

            placed[i] = (bestX, bestY, r);
        }

        // Compute enclosing bounding circle of placed children
        var minX = float.PositiveInfinity;
        var maxX = float.NegativeInfinity;
        var minY = float.PositiveInfinity;
        var maxY = float.NegativeInfinity;
        for (var i = 0; i < count; i++)
        {
            var p = placed[i];
            if (p.X - p.R < minX) minX = p.X - p.R;
            if (p.X + p.R > maxX) maxX = p.X + p.R;
            if (p.Y - p.R < minY) minY = p.Y - p.R;
            if (p.Y + p.R > maxY) maxY = p.Y + p.R;
        }

        var localCx = (minX + maxX) * 0.5f;
        var localCy = (minY + maxY) * 0.5f;
        var enclosingR = 0.001f;
        for (var i = 0; i < count; i++)
        {
            var p = placed[i];
            var dx = p.X - localCx;
            var dy = p.Y - localCy;
            var dist = MathF.Sqrt((dx * dx) + (dy * dy)) + p.R;
            if (dist > enclosingR) enclosingR = dist;
        }

        var scale = innerAvailable / enclosingR;
        for (var i = 0; i < count; i++)
        {
            var p = placed[i];
            var childCx = cx + ((p.X - localCx) * scale);
            var childCy = cy + ((p.Y - localCy) * scale);
            var childR = MathF.Max(1.5f, (p.R * scale) - (padding * 0.35f));
            PackAndEmit(context, visibleChildren[i].Node, childCx, childCy, childR, depth + 1, visibleChildren[i].ColorIdx, padding * 0.7f, baseOpacity);
        }
    }

    private static bool OverlapsPlaced((float X, float Y, float R)[] placed, int count, float x, float y, float r)
    {
        for (var i = 0; i < count; i++)
        {
            var dx = x - placed[i].X;
            var dy = y - placed[i].Y;
            var minDist = r + placed[i].R - 0.01f;
            if ((dx * dx) + (dy * dy) < minDist * minDist)
            {
                return true;
            }
        }

        return false;
    }

    private static double ComputeSubtreeValue(ChartHierarchyNode node)
    {
        if (node.Children is null || node.Children.Count == 0)
        {
            return double.IsFinite(node.Value) && node.Value > 0.0 ? node.Value : 1.0;
        }

        var sum = 0.0;
        for (var i = 0; i < node.Children.Count; i++)
        {
            sum += ComputeSubtreeValue(node.Children[i]);
        }

        return sum > 0.0 ? sum : Math.Max(1.0, node.Value);
    }
}

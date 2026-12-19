using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Fishbone (Ishikawa cause-and-effect) relation graph rendering a central
/// horizontal spine terminating in an effect head, alternating 60° primary cause ribs, and
/// horizontal secondary cause twigs.
/// </summary>
public sealed class FishboneGraph : ChartCanvasBase
{
    private readonly Signal<ChartHierarchyNode?> _rootSig = new(null);
    private readonly Signal<float> _ribAngleDegSig = new(60f);

    /// <summary>Initializes a <see cref="FishboneGraph"/> with Cartesian axes and grid disabled by default.</summary>
    public FishboneGraph()
    {
        ShowAxes = false;
        ShowGrid = false;
    }

    /// <summary>Root effect node (fish head) whose children represent primary and secondary causes.</summary>
    public ChartHierarchyNode? Root
    {
        get => _rootSig.Value;
        set => _rootSig.Value = value;
    }

    /// <summary>Acute rib angle in degrees relative to the central spine (default <c>60°</c>).</summary>
    public float RibAngleDeg
    {
        get => _ribAngleDegSig.Value;
        set => _ribAngleDegSig.Value = float.IsFinite(value) ? Math.Clamp(value, 30f, 80f) : 60f;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (16f, 16f, 16f, 16f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var root = Root;
        if (root is null)
        {
            return;
        }

        var ribAngleRad = RibAngleDeg * (MathF.PI / 180f);
        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;

        var headW = MathF.Min(78f, plot.Width * 0.20f);
        var headH = MathF.Min(34f, plot.Height * 0.22f);
        var spineY = plot.CenterY;
        var spineStartX = plot.Left + 8f;
        var spineEndX = plot.Right - headW - 6f;

        // Tail fin marker
        Span<(float X, float Y)> tailPts =
        [
            (spineStartX - 6f, spineY - 10f),
            (spineStartX + 4f, spineY),
            (spineStartX - 6f, spineY + 10f)
        ];
        context.AddLayer(ChartPathBuilder.CreatePolygonLayer(tailPts, vw, vh, context.Token.AxisLineColor));

        // Central spine arrow pointing into the effect head
        var (spineLine, spineArrow) = ChartPathBuilder.CreateDirectedArrowLayers(
            spineStartX,
            spineY,
            spineEndX,
            spineY,
            vw,
            vh,
            context.Token.TitleColor,
            strokeWidth: 2.5f,
            headSize: 8f);
        context.AddLayer(spineLine);
        context.AddLayer(spineArrow);

        // Effect head node box at the right end of the spine
        var headX = spineEndX + 4f;
        var headY = spineY - headH * 0.5f;
        var headColor = context.Token.GetSeriesColor(0);
        context.AddLayer(ChartPathBuilder.CreateRectLayer(headX, headY, headW, headH, vw, vh, headColor, radius: 6f));
        context.AddTextAnnotation(
            headX + headW * 0.5f,
            spineY,
            root.Label,
            10.5f,
            new WowUI.Style.ColorRgba(255, 255, 255, 255),
            ChartTextAlign.Center,
            fontWeight: 600,
            maxWidth: MathF.Max(20f, headW - 6f),
            boxHeight: headH);
        var headTip = new ChartTooltipInfo(root.Label, root.Tag ?? "Effect", root.Subtitle ?? "Primary Effect", headX + headW * 0.5f, spineY);
        context.AddHitRegion(new ChartHitRegion(headX, headY, headW, headH, headTip, root.Id));

        if (root.Children is null || root.Children.Count == 0)
        {
            return;
        }

        var visibleCauses = new List<(ChartHierarchyNode Node, int ColorIdx)>(root.Children.Count);
        for (var i = 0; i < root.Children.Count; i++)
        {
            var c = root.Children[i];
            context.RegisterLegendItem(c.Id, c.Label, context.Token.GetSeriesColor(i + 1));
            if (context.IsSeriesVisible(c.Id))
            {
                visibleCauses.Add((c, i + 1));
            }
        }

        if (visibleCauses.Count == 0)
        {
            return;
        }

        var ribLen = MathF.Max(22f, (plot.Height * 0.44f) / MathF.Sin(ribAngleRad));
        var ribDx = ribLen * MathF.Cos(ribAngleRad);
        var ribDy = ribLen * MathF.Sin(ribAngleRad);
        var usableSpineStart = spineStartX + ribDx * 0.85f;
        var usableSpineEnd = spineEndX - 18f;
        var pairs = (visibleCauses.Count + 1) / 2;
        var pairStep = pairs > 1 ? MathF.Max(16f, (usableSpineEnd - usableSpineStart) / (pairs - 1)) : 0f;

        for (var i = 0; i < visibleCauses.Count; i++)
        {
            var (cause, colorIdx) = visibleCauses[i];
            var isUpper = i % 2 == 0;
            var pairIdx = i / 2;
            var attachX = pairs > 1
                ? usableSpineEnd - pairIdx * pairStep
                : (usableSpineStart + usableSpineEnd) * 0.5f;
            var tipX = MathF.Max(plot.Left + 8f, attachX - ribDx);
            var tipY = isUpper ? spineY - ribDy : spineY + ribDy;
            var color = context.Token.GetSeriesColor(colorIdx);

            // Primary 60° angled rib bone
            Span<(float X, float Y)> ribPts = [(tipX, tipY), (attachX, spineY)];
            context.AddLayer(ChartPathBuilder.CreateLineLayer(ribPts, vw, vh, color, strokeWidth: 2.2f));

            // Cause badge at the outer tip of the rib
            var badgeW = MathF.Min(56f, plot.Width * 0.14f);
            var badgeH = 16f;
            var bx = Math.Clamp(tipX - badgeW * 0.5f, plot.Left, plot.Right - badgeW);
            var by = isUpper ? tipY - badgeH : tipY;
            context.AddLayer(ChartPathBuilder.CreateRectLayer(bx, by, badgeW, badgeH, vw, vh, color.WithAlpha(0.22f), radius: 3f, strokeColor: color, strokeWidth: 1.2f));
            context.AddTextAnnotation(
                bx + badgeW * 0.5f,
                by + badgeH * 0.5f,
                cause.Label,
                9.5f,
                context.Token.TitleColor,
                ChartTextAlign.Center,
                fontWeight: 600,
                maxWidth: MathF.Max(18f, badgeW - 4f),
                boxHeight: badgeH);

            var causeTip = new ChartTooltipInfo(cause.Label, "Cause", cause.Subtitle ?? $"{cause.Children?.Count ?? 0} sub-causes", tipX, tipY);
            context.AddHitRegion(new ChartHitRegion(bx, by, badgeW, badgeH, causeTip, cause.Id));

            // Horizontal secondary sub-cause twigs branching leftward off the primary rib
            if (cause.Children is { Count: > 0 })
            {
                var subCount = cause.Children.Count;
                var twigLen = MathF.Min(42f, MathF.Max(14f, pairStep * 0.42f));
                for (var s = 0; s < subCount; s++)
                {
                    var sub = cause.Children[s];
                    var frac = (s + 1f) / (subCount + 1f);
                    var sx = tipX + (attachX - tipX) * frac;
                    var sy = tipY + (spineY - tipY) * frac;
                    var ex = MathF.Max(plot.Left + 4f, sx - twigLen);

                    Span<(float X, float Y)> twigPts = [(ex, sy), (sx, sy)];
                    context.AddLayer(ChartPathBuilder.CreateLineLayer(twigPts, vw, vh, color, strokeWidth: 1.4f, opacity: 0.85f));
                    context.AddLayer(ChartPathBuilder.CreateCircleLayer(ex, sy, 3f, vw, vh, color));
                    context.AddTextAnnotation(
                        MathF.Max(plot.Left + 2f, ex - 4f),
                        sy,
                        sub.Label,
                        8.5f,
                        context.Token.LabelColor,
                        ChartTextAlign.Right,
                        fontWeight: 400,
                        maxWidth: MathF.Max(20f, ex - plot.Left - 4f),
                        boxHeight: 12f);

                    var subTip = new ChartTooltipInfo(sub.Label, cause.Label, sub.Subtitle ?? LinearScale.FormatValue(sub.Value), ex, sy);
                    context.AddPointHitRegion(ex, sy, 8f, subTip, cause.Id);
                }
            }
        }
    }
}

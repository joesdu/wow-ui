using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Venn diagram rendering overlapping translucent set circles whose radii
/// reflect set cardinalities and whose overlap centroids expose interactive intersection tooltips.
/// </summary>
public sealed class VennChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartVennSet>> _setsSig = new([]);
    private readonly Signal<float> _fillOpacitySig = new(0.42f);

    /// <summary>Initializes a <see cref="VennChart"/> with Cartesian axes and grid disabled by default.</summary>
    public VennChart()
    {
        ShowAxes = false;
        ShowGrid = false;
    }

    /// <summary>Single-set cardinalities (<c>Sets.Length == 1</c>) and intersection entries (<c>Sets.Length >= 2</c>).</summary>
    public IReadOnlyList<ChartVennSet> Sets
    {
        get => _setsSig.Value;
        set => _setsSig.Value = value ?? [];
    }

    /// <summary>Translucent circle fill opacity in <c>[0.15, 0.85]</c> (default <c>0.42</c>).</summary>
    public float FillOpacity
    {
        get => _fillOpacitySig.Value;
        set => _fillOpacitySig.Value = float.IsFinite(value) ? Math.Clamp(value, 0.15f, 0.85f) : 0.42f;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (14f, 14f, 14f, 14f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var sets = Sets;
        if (sets.Count == 0)
        {
            return;
        }

        var opacity = FillOpacity;
        var singleSets = new List<(string Id, string Label, double Size, int ColorIdx)>();
        var singleLookup = new Dictionary<string, int>(StringComparer.Ordinal);
        var intersections = new List<ChartVennSet>();

        for (var i = 0; i < sets.Count; i++)
        {
            var entry = sets[i];
            if (entry.Sets is null || entry.Sets.Length == 0 || !double.IsFinite(entry.Size) || entry.Size <= 0.0)
            {
                continue;
            }

            if (entry.Sets.Length == 1)
            {
                var id = entry.Sets[0];
                if (!singleLookup.ContainsKey(id))
                {
                    var idx = singleSets.Count;
                    singleLookup[id] = idx;
                    var label = string.IsNullOrEmpty(entry.Label) ? id : entry.Label!;
                    singleSets.Add((id, label, entry.Size, idx));
                    context.RegisterLegendItem(id, label, context.Token.GetSeriesColor(idx));
                }
            }
            else
            {
                intersections.Add(entry);
            }
        }

        if (singleSets.Count == 0)
        {
            return;
        }

        var visibleSingles = new List<(string Id, string Label, double Size, int ColorIdx)>(singleSets.Count);
        var maxSize = 0.0;
        for (var i = 0; i < singleSets.Count; i++)
        {
            if (!context.IsSeriesVisible(singleSets[i].Id))
            {
                continue;
            }

            visibleSingles.Add(singleSets[i]);
            if (singleSets[i].Size > maxSize) maxSize = singleSets[i].Size;
        }

        if (visibleSingles.Count == 0 || maxSize <= 1e-12)
        {
            return;
        }

        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var maxR = MathF.Min(plot.Width, plot.Height) * (visibleSingles.Count == 1 ? 0.42f : 0.30f);
        var orbit = visibleSingles.Count == 1 ? 0f : maxR * (visibleSingles.Count == 2 ? 0.56f : 0.58f);

        var positions = new Dictionary<string, (float Cx, float Cy, float R)>(visibleSingles.Count, StringComparer.Ordinal);
        for (var i = 0; i < visibleSingles.Count; i++)
        {
            var s = visibleSingles[i];
            var r = MathF.Max(14f, maxR * MathF.Sqrt((float)(s.Size / maxSize)));
            float cx;
            float cy;
            if (visibleSingles.Count == 1)
            {
                cx = plot.CenterX;
                cy = plot.CenterY;
            }
            else if (visibleSingles.Count == 2)
            {
                cx = plot.CenterX + (i == 0 ? -orbit : orbit);
                cy = plot.CenterY;
            }
            else
            {
                var ang = (-90f + i * (360f / visibleSingles.Count)) * (MathF.PI / 180f);
                cx = plot.CenterX + orbit * MathF.Cos(ang);
                cy = plot.CenterY + orbit * MathF.Sin(ang);
            }

            positions[s.Id] = (cx, cy, r);
            var color = context.Token.GetSeriesColor(s.ColorIdx);
            context.AddLayer(ChartPathBuilder.CreateCircleLayer(
                cx,
                cy,
                r,
                vw,
                vh,
                color.WithAlpha(opacity),
                strokeColor: color,
                strokeWidth: 2f));

            var dx = cx - plot.CenterX;
            var dy = cy - plot.CenterY;
            var dist = MathF.Sqrt(dx * dx + dy * dy);
            var lblX = dist > 1f ? cx + (dx / dist) * (r * 0.34f) : cx;
            var lblY = dist > 1f ? cy + (dy / dist) * (r * 0.34f) : cy;
            context.AddTextAnnotation(
                lblX,
                lblY,
                s.Label,
                10.5f,
                context.Token.TitleColor,
                ChartTextAlign.Center,
                fontWeight: 600,
                maxWidth: r * 1.5f);

            var tip = new ChartTooltipInfo(s.Label, s.Id, LinearScale.FormatValue(s.Size), cx, cy);
            context.AddPointHitRegion(cx, cy, r * 0.72f, tip, s.Id);
        }

        // Emit intersection centroid markers and hit regions on top so hovering overlap reports exact intersection size
        for (var i = 0; i < intersections.Count; i++)
        {
            var inter = intersections[i];
            var sumX = 0f;
            var sumY = 0f;
            var matched = 0;
            for (var j = 0; j < inter.Sets.Length; j++)
            {
                if (positions.TryGetValue(inter.Sets[j], out var pos))
                {
                    sumX += pos.Cx;
                    sumY += pos.Cy;
                    matched++;
                }
            }

            if (matched != inter.Sets.Length || matched < 2)
            {
                continue;
            }

            var ix = sumX / matched;
            var iy = sumY / matched;
            var label = string.IsNullOrEmpty(inter.Label) ? string.Join(" ∩ ", inter.Sets) : inter.Label!;

            context.AddLayer(ChartPathBuilder.CreateCircleLayer(
                ix,
                iy,
                4.5f,
                vw,
                vh,
                context.Token.TitleColor,
                strokeColor: context.Token.PlotBackgroundColor,
                strokeWidth: 1.5f));

            var tip = new ChartTooltipInfo(label, "Intersection", LinearScale.FormatValue(inter.Size), ix, iy);
            context.AddTextAnnotation(
                ix,
                iy - 10f,
                LinearScale.FormatValue(inter.Size),
                9.5f,
                context.Token.TitleColor,
                ChartTextAlign.Center,
                fontWeight: 600,
                maxWidth: 38f);
            context.AddPointHitRegion(ix, iy, 12f, tip, inter.Sets[0]);
        }
    }
}

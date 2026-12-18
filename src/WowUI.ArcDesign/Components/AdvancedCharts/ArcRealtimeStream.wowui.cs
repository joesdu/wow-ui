using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Rolling live time-series stream monitor (<c>ArcRealtimeStream.wowui</c> + <c>ArcRealtimeStream.wowui.cs</c>)
/// rendering a bounded FIFO polyline, translucent area fill, gridlines, and live endpoint marker
/// via <see cref="VectorPathTable"/>.
/// </summary>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Arc Design realtime time-series stream chart component name.")]
public partial class ArcRealtimeStream
{
    private const float PadX = 10f;
    private const float PadTop = 10f;
    private const float PadBottom = 12f;

    private readonly List<double> _samples = new(64);
    private readonly ArcScopedState<int> _revision = new(0);
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private NodeId _canvasNode = NodeId.None;
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Most recently pushed finite sample, or <c>0</c> when empty.</summary>
    public double LatestValue
    {
        get
        {
            _ = _revision.Value;
            return _samples.Count > 0 ? _samples[^1] : 0.0;
        }
    }

    /// <summary>Number of samples currently buffered in the rolling window.</summary>
    public int SampleCount
    {
        get
        {
            _ = _revision.Value;
            return _samples.Count;
        }
    }

    /// <summary>Snapshot of the current rolling sample buffer.</summary>
    public IReadOnlyList<double> Samples
    {
        get
        {
            _ = _revision.Value;
            return _samples.Count == 0 ? Array.Empty<double>() : _samples.ToArray();
        }
    }

    private float ResolvedWidth => ArcChartVectorHelper.SanitizeDimension(WidthPx, 360f, 48f);
    private float ResolvedHeight => ArcChartVectorHelper.SanitizeDimension(HeightPx, 150f, 36f);
    private int EffectiveMaxPoints => Math.Max(2, MaxPoints);

    private bool HasSamples
    {
        get
        {
            _ = _revision.Value;
            return _samples.Count > 0;
        }
    }

    private string LatestDisplayText
    {
        get
        {
            _ = _revision.Value;
            return _samples.Count > 0 ? ArcChartVectorHelper.FormatCompact(_samples[^1]) : "--";
        }
    }

    private string RangeSummaryText
    {
        get
        {
            _ = _revision.Value;
            if (_samples.Count == 0) return "Awaiting samples";
            ComputeMinMax(_samples, out var min, out var max);
            return $"Min {ArcChartVectorHelper.FormatCompact(min)} / Max {ArcChartVectorHelper.FormatCompact(max)}";
        }
    }

    private string SampleCountText
    {
        get
        {
            _ = _revision.Value;
            return string.Format(CultureInfo.InvariantCulture, "{0}/{1} pts", _samples.Count, EffectiveMaxPoints);
        }
    }

    private ColorRgba ActiveStrokeColor
    {
        get
        {
            _ = _themeRevision.Value;
            var token = ResolveCurrentChartToken();
            return ResolveStreamColor(Status, in token);
        }
    }

    /// <summary>Appends <paramref name="value"/> to the rolling window, evicting older points past <see cref="MaxPoints"/>.</summary>
    public void PushSample(double value)
    {
        var sanitized = ArcChartVectorHelper.Sanitize(value);
        var limit = EffectiveMaxPoints;
        _samples.Add(sanitized);
        if (_samples.Count > limit)
        {
            _samples.RemoveRange(0, _samples.Count - limit);
        }

        _revision.Value = _revision.Peek() + 1;
        if (MountedArena is { } arena)
        {
            SyncVector(arena);
        }
    }

    /// <summary>Clears all buffered samples from the rolling stream.</summary>
    public void Clear()
    {
        if (_samples.Count == 0) return;
        _samples.Clear();
        _revision.Value = _revision.Peek() + 1;
        if (MountedArena is { } arena)
        {
            SyncVector(arena);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _revision.Attach(ref disposables);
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
            _ = MaxPoints;
            _ = Unit;
            _ = WidthPx;
            _ = HeightPx;
            _ = Status;
            _ = _revision.Value;
            _ = _themeRevision.Value;

            var limit = EffectiveMaxPoints;
            if (_samples.Count > limit)
            {
                _samples.RemoveRange(0, _samples.Count - limit);
            }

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
        var name = string.IsNullOrWhiteSpace(Title) ? "Realtime stream" : Title;
        var value = _samples.Count > 0
            ? string.IsNullOrWhiteSpace(Unit)
                ? ArcChartVectorHelper.FormatCompact(_samples[^1])
                : $"{ArcChartVectorHelper.FormatCompact(_samples[^1])} {Unit}"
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

    private void SyncVector(NodeArena arena)
    {
        if (_canvasNode.IsNone || !arena.IsAlive(_canvasNode)) return;

        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var token = ResolveCurrentChartToken();
        var color = ResolveStreamColor(Status, in token);

        var plotX = PadX;
        var plotY = PadTop;
        var plotW = MathF.Max(12f, w - PadX * 2f);
        var plotH = MathF.Max(12f, h - PadTop - PadBottom);
        var baselineY = plotY + plotH;

        var layers = new List<VectorPathLayer>(6);

        // Horizontal + vertical grid
        var gridBuilder = new VectorPathBuilder(28);
        const int hRows = 4;
        for (var r = 1; r <= hRows; r++)
        {
            var gy = plotY + plotH * (1f - r / (float)hRows);
            gridBuilder.MoveTo(plotX, gy).LineTo(plotX + plotW, gy);
        }
        const int vCols = 6;
        for (var c = 1; c < vCols; c++)
        {
            var gx = plotX + plotW * (c / (float)vCols);
            gridBuilder.MoveTo(gx, plotY).LineTo(gx, baselineY);
        }
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(gridBuilder.Build(), w, h, token.GridLine, 1f, opacity: 0.7f));

        // Baseline axis
        var axisBuilder = new VectorPathBuilder(4);
        axisBuilder.MoveTo(plotX, baselineY).LineTo(plotX + plotW, baselineY);
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(axisBuilder.Build(), w, h, token.AxisLine, 1.25f));

        if (_samples.Count > 0)
        {
            ComputeMinMax(_samples, out var minVal, out var maxVal);
            var range = maxVal - minVal;
            if (range <= 1e-9)
            {
                minVal -= 1.0;
                maxVal += 1.0;
                range = 2.0;
            }
            else
            {
                var pad = range * 0.08;
                minVal -= pad;
                maxVal += pad;
                range = maxVal - minVal;
            }

            var cap = EffectiveMaxPoints;
            var count = _samples.Count;
            var pts = new (float X, float Y)[count];
            var slotOffset = cap - count;

            for (var i = 0; i < count; i++)
            {
                var tx = cap > 1 ? (slotOffset + i) / (float)(cap - 1) : 1f;
                var ty = (float)Math.Clamp((_samples[i] - minVal) / range, 0.0, 1.0);
                pts[i] = (plotX + tx * plotW, baselineY - ty * plotH);
            }

            if (count >= 2)
            {
                // Area fill beneath rolling trace
                var areaBuilder = new VectorPathBuilder(count + 4);
                areaBuilder.MoveTo(pts[0].X, baselineY);
                for (var i = 0; i < count; i++)
                {
                    areaBuilder.LineTo(pts[i].X, pts[i].Y);
                }
                areaBuilder.LineTo(pts[^1].X, baselineY).Close();
                layers.Add(ArcChartVectorHelper.CreateFillLayer(
                    areaBuilder.Build(),
                    w,
                    h,
                    ArcOklch.WithAlpha(color, token.IsDark ? 0.24 : 0.14)));

                // Crisp live polyline
                var lineBuilder = new VectorPathBuilder(count + 2);
                lineBuilder.MoveTo(pts[0].X, pts[0].Y);
                for (var i = 1; i < count; i++)
                {
                    lineBuilder.LineTo(pts[i].X, pts[i].Y);
                }
                layers.Add(ArcChartVectorHelper.CreateStrokeLayer(lineBuilder.Build(), w, h, color, token.SeriesStrokeWidth));
            }

            // Live endpoint halo + solid indicator dot
            var tip = pts[^1];
            var haloBuilder = new VectorPathBuilder(8);
            ArcChartVectorHelper.AppendCircle(haloBuilder, tip.X, tip.Y, token.MarkerRadius + 3f);
            layers.Add(ArcChartVectorHelper.CreateFillLayer(
                haloBuilder.Build(),
                w,
                h,
                ArcOklch.WithAlpha(color, 0.28)));

            var dotBuilder = new VectorPathBuilder(8);
            ArcChartVectorHelper.AppendCircle(dotBuilder, tip.X, tip.Y, token.MarkerRadius);
            layers.Add(ArcChartVectorHelper.CreateFillLayer(
                dotBuilder.Build(),
                w,
                h,
                color,
                strokeColor: token.Surface,
                strokeWidth: 1.5f));
        }

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }

    private static ColorRgba ResolveStreamColor(ArcStatus status, in ArcChartToken token)
        => status == ArcStatus.Default ? token.Series1 : token.ResolveStatusColor(status);

    private static void ComputeMinMax(List<double> samples, out double minVal, out double maxVal)
    {
        minVal = double.PositiveInfinity;
        maxVal = double.NegativeInfinity;
        for (var i = 0; i < samples.Count; i++)
        {
            var v = samples[i];
            if (v < minVal) minVal = v;
            if (v > maxVal) maxVal = v;
        }
        if (!double.IsFinite(minVal) || !double.IsFinite(maxVal))
        {
            minVal = 0.0;
            maxVal = 0.0;
        }
    }
}

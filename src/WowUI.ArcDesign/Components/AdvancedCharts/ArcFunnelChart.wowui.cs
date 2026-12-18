using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Conversion stage funnel chart (<c>ArcFunnelChart.wowui</c> + <c>ArcFunnelChart.wowui.cs</c>)
/// rendering centered tapered trapezoidal stages and conversion rates via <see cref="VectorPathTable"/>.
/// </summary>
public partial class ArcFunnelChart
{
    private const float PadX = 12f;
    private const float PadY = 10f;
    private const float StageGap = 4f;

    private readonly ArcScopedState<int> _selectedStage = new(-1);
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private NodeId _canvasNode = NodeId.None;
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Currently selected stage index, or <c>-1</c> when none is selected.</summary>
    public int SelectedStageIndex => _selectedStage.Value;

    /// <summary>Ratio of the final stage value to the initial stage value (<c>0.0..1.0</c>).</summary>
    public double OverallConversionRate
    {
        get
        {
            var list = Stages;
            if (list is null || list.Count == 0) return 0.0;
            var first = Math.Max(0.0, ArcChartVectorHelper.Sanitize(list[0].Value));
            if (first <= 1e-9) return 0.0;
            var last = Math.Max(0.0, ArcChartVectorHelper.Sanitize(list[^1].Value));
            return Math.Clamp(last / first, 0.0, 1.0);
        }
    }

    private float ResolvedWidth => ArcChartVectorHelper.SanitizeDimension(WidthPx, 340f, 48f);
    private float ResolvedHeight => ArcChartVectorHelper.SanitizeDimension(HeightPx, 220f, 48f);
    private bool HasStages => Stages is { Count: > 0 };

    private string OverallConversionText => $"Conversion {ArcChartVectorHelper.FormatPercent(OverallConversionRate)}";

    internal ArcChartLegendItem[] LegendItems
    {
        get
        {
            _ = _themeRevision.Value;
            var list = Stages;
            if (list is null || list.Count == 0) return Array.Empty<ArcChartLegendItem>();

            var token = ResolveCurrentChartToken();
            var selected = _selectedStage.Value;
            var firstVal = Math.Max(0.0, ArcChartVectorHelper.Sanitize(list[0].Value));
            var items = new ArcChartLegendItem[list.Count];

            for (var i = 0; i < list.Count; i++)
            {
                var pt = list[i];
                var v = Math.Max(0.0, ArcChartVectorHelper.Sanitize(pt.Value));
                var valStr = ArcChartVectorHelper.FormatCompact(v);
                if (ShowPercent && firstVal > 1e-9)
                {
                    var pct = ArcChartVectorHelper.FormatPercent(v / firstVal);
                    valStr = $"{valStr} ({pct})";
                }

                items[i] = new ArcChartLegendItem(
                    Index: i,
                    Label: pt.Label,
                    ValueText: valStr,
                    SwatchColor: ArcChartVectorHelper.ResolvePointColor(pt, i, in token),
                    Selected: i == selected);
            }
            return items;
        }
    }

    /// <summary>Toggles selection on the funnel stage at <paramref name="index"/>.</summary>
    public void SelectStage(int index)
    {
        var list = Stages;
        if (list is null || index < 0 || index >= list.Count)
        {
            _selectedStage.Value = -1;
            return;
        }
        _selectedStage.Value = _selectedStage.Peek() == index ? -1 : index;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _selectedStage.Attach(ref disposables);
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
            _ = Stages;
            _ = WidthPx;
            _ = HeightPx;
            _ = ShowPercent;
            _ = _selectedStage.Value;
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
        var count = Stages?.Count ?? 0;
        var name = string.IsNullOrWhiteSpace(Title) ? "Funnel chart" : Title;
        var value = string.Format(
            CultureInfo.InvariantCulture,
            "{0} stages, conversion {1}",
            count,
            ArcChartVectorHelper.FormatPercent(OverallConversionRate));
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
        var list = Stages;
        if (list is null || list.Count == 0 || MountedArena is not { } arena || _canvasNode.IsNone || !arena.IsAlive(_canvasNode))
        {
            return;
        }

        var box = OverlayPositioner.ComputeNodeViewportRect(arena, _canvasNode);
        var h = box.Height > 1f ? box.Height : ResolvedHeight;
        var localY = evt.PointerY - box.Y;
        var plotH = MathF.Max(1f, h - PadY * 2f);
        var ratio = Math.Clamp((localY - PadY) / plotH, 0f, 0.9999f);
        var index = (int)(ratio * list.Count);
        if (index >= 0 && index < list.Count)
        {
            SelectStage(index);
        }
    }

    private void SyncVector(NodeArena arena)
    {
        if (_canvasNode.IsNone || !arena.IsAlive(_canvasNode)) return;

        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var token = ResolveCurrentChartToken();
        var list = Stages;
        var layers = new List<VectorPathLayer>((list?.Count ?? 0) + 2);

        var plotW = MathF.Max(16f, w - PadX * 2f);
        var plotH = MathF.Max(16f, h - PadY * 2f);
        var cx = w * 0.5f;

        if (list is not null && list.Count > 0)
        {
            var maxVal = 0.0;
            for (var i = 0; i < list.Count; i++)
            {
                var v = Math.Max(0.0, ArcChartVectorHelper.Sanitize(list[i].Value));
                if (v > maxVal) maxVal = v;
            }
            if (maxVal <= 1e-9) maxVal = 1.0;

            var count = list.Count;
            var totalGaps = StageGap * Math.Max(0, count - 1);
            var stageH = MathF.Max(6f, (plotH - totalGaps) / count);
            var minW = MathF.Min(plotW * 0.14f, 28f);

            var selected = _selectedStage.Value;
            var hasSelection = selected >= 0 && selected < count;

            for (var i = 0; i < count; i++)
            {
                var v = Math.Max(0.0, ArcChartVectorHelper.Sanitize(list[i].Value));
                var topW = MathF.Max(minW, (float)(v / maxVal) * plotW);

                float botW;
                if (i + 1 < count)
                {
                    var nextV = Math.Max(0.0, ArcChartVectorHelper.Sanitize(list[i + 1].Value));
                    botW = MathF.Max(minW, (float)(nextV / maxVal) * plotW);
                }
                else
                {
                    botW = MathF.Max(minW * 0.72f, topW * 0.78f);
                }

                var y0 = PadY + i * (stageH + StageGap);
                var y1 = y0 + stageH;

                var builder = new VectorPathBuilder(6);
                builder.MoveTo(cx - topW * 0.5f, y0)
                    .LineTo(cx + topW * 0.5f, y0)
                    .LineTo(cx + botW * 0.5f, y1)
                    .LineTo(cx - botW * 0.5f, y1)
                    .Close();

                var color = ArcChartVectorHelper.ResolvePointColor(list[i], i, in token);
                var isSelected = i == selected;
                var opacity = !hasSelection || isSelected ? 0.92f : 0.34f;

                layers.Add(ArcChartVectorHelper.CreateFillLayer(
                    builder.Build(),
                    w,
                    h,
                    color,
                    strokeColor: isSelected ? token.Foreground : token.Surface,
                    strokeWidth: isSelected ? 1.75f : 1f,
                    opacity: opacity));
            }
        }
        else
        {
            // Subtle empty funnel placeholder trapezoid
            var placeholder = new VectorPathBuilder(6);
            placeholder.MoveTo(cx - plotW * 0.42f, PadY)
                .LineTo(cx + plotW * 0.42f, PadY)
                .LineTo(cx + plotW * 0.14f, PadY + plotH)
                .LineTo(cx - plotW * 0.14f, PadY + plotH)
                .Close();
            layers.Add(ArcChartVectorHelper.CreateFillLayer(placeholder.Build(), w, h, token.Track, opacity: 0.35f));
        }

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}

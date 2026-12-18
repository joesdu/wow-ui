using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Per-frame vector geometry accumulator passed into <see cref="ChartCanvasBase.BuildChart"/>.
/// Collects GPU <see cref="VectorPathLayer"/>s, deterministic <see cref="ChartHitRegion"/>s,
/// interactive legend entries, and axis tick labels without reflection.
/// </summary>
public sealed class ChartRenderContext
{
    private readonly List<VectorPathLayer> _layers = new(32);
    private readonly List<ChartHitRegion> _hitRegions = new(32);
    private readonly List<ChartLegendItem> _legendItems = new(8);
    private readonly HashSet<string> _registeredLegendKeys = new(StringComparer.Ordinal);
    private readonly List<string> _xAxisLabels = new(12);
    private readonly List<string> _yAxisLabels = new(8);
    private readonly HashSet<string> _hiddenSeries;

    internal ChartRenderContext(
        float canvasWidth,
        float canvasHeight,
        ChartPlotBounds plotBounds,
        in ChartThemeToken token,
        bool showGrid,
        bool showAxes,
        HashSet<string> hiddenSeries)
    {
        CanvasWidth = MathF.Max(16f, canvasWidth);
        CanvasHeight = MathF.Max(16f, canvasHeight);
        PlotBounds = plotBounds;
        Token = token;
        ShowGrid = showGrid;
        ShowAxes = showAxes;
        _hiddenSeries = hiddenSeries;
    }

    /// <summary>Canvas viewBox width in logical pixels.</summary>
    public float CanvasWidth { get; }

    /// <summary>Canvas viewBox height in logical pixels.</summary>
    public float CanvasHeight { get; }

    /// <summary>Inner plot rectangle after subtracting axis/padding margins.</summary>
    public ChartPlotBounds PlotBounds { get; }

    /// <summary>Resolved light/dark Ant Design Charts token set.</summary>
    public ChartThemeToken Token { get; }

    /// <summary>Whether chart gridlines should be drawn.</summary>
    public bool ShowGrid { get; }

    /// <summary>Whether chart axes and axis labels should be drawn.</summary>
    public bool ShowAxes { get; }

    /// <summary>Optional concise summary readout rendered below/beside the canvas (e.g. Liquid or Gauge percentage).</summary>
    public string? SummaryText { get; private set; }

    /// <summary>Accumulated GPU vector path layers in paint order.</summary>
    public IReadOnlyList<VectorPathLayer> Layers => _layers;

    /// <summary>Accumulated hit-test regions in paint order.</summary>
    public IReadOnlyList<ChartHitRegion> HitRegions => _hitRegions;

    /// <summary>Registered legend items for the interactive legend bar.</summary>
    public IReadOnlyList<ChartLegendItem> LegendItems => _legendItems;

    /// <summary>Ordered X-axis labels emitted by the chart.</summary>
    public IReadOnlyList<string> XAxisLabels => _xAxisLabels;

    /// <summary>Ordered Y-axis labels emitted by the chart.</summary>
    public IReadOnlyList<string> YAxisLabels => _yAxisLabels;

    /// <summary>Returns <see langword="true"/> when <paramref name="seriesKey"/> has not been hidden via legend toggle.</summary>
    public bool IsSeriesVisible(string seriesKey)
        => string.IsNullOrEmpty(seriesKey) || !_hiddenSeries.Contains(seriesKey);

    /// <summary>Registers a series entry for the interactive legend bar (deduplicated by <paramref name="seriesKey"/>).</summary>
    public void RegisterLegendItem(string seriesKey, string label, ColorRgba color)
    {
        if (string.IsNullOrEmpty(seriesKey) || !_registeredLegendKeys.Add(seriesKey))
        {
            return;
        }

        _legendItems.Add(new ChartLegendItem(
            seriesKey,
            string.IsNullOrEmpty(label) ? seriesKey : label,
            color,
            _hiddenSeries.Contains(seriesKey)));
    }

    /// <summary>Appends a non-empty GPU <see cref="VectorPathLayer"/> to the frame.</summary>
    public void AddLayer(in VectorPathLayer layer)
    {
        if (layer.Path is not null && layer.Path.VerbCount > 0)
        {
            _layers.Add(layer);
        }
    }

    /// <summary>Appends a deterministic hover/click <see cref="ChartHitRegion"/>.</summary>
    public void AddHitRegion(in ChartHitRegion region)
    {
        if (region.Width > 0f && region.Height > 0f)
        {
            _hitRegions.Add(region);
        }
    }

    /// <summary>Appends a hit region centered around (<paramref name="cx"/>, <paramref name="cy"/>) with radius <paramref name="radius"/>.</summary>
    public void AddPointHitRegion(float cx, float cy, float radius, ChartTooltipInfo tooltip, string seriesKey)
    {
        var r = MathF.Max(6f, radius);
        AddHitRegion(new ChartHitRegion(cx - r, cy - r, r * 2f, r * 2f, tooltip, seriesKey));
    }

    /// <summary>Appends a horizontal axis tick label.</summary>
    public void AddXAxisLabel(string label)
    {
        if (!string.IsNullOrEmpty(label))
        {
            _xAxisLabels.Add(label);
        }
    }

    /// <summary>Appends a vertical axis tick label.</summary>
    public void AddYAxisLabel(string label)
    {
        if (!string.IsNullOrEmpty(label))
        {
            _yAxisLabels.Add(label);
        }
    }

    /// <summary>Sets an optional concise summary readout text (e.g. <c>65%</c>).</summary>
    public void SetSummaryText(string? text) => SummaryText = text;

    internal VectorPathLayer[] ToLayerArray() => _layers.Count == 0 ? [] : _layers.ToArray();

    internal ChartHitRegion[] ToHitRegionArray() => _hitRegions.Count == 0 ? [] : _hitRegions.ToArray();

    internal ChartLegendItem[] ToLegendArray() => _legendItems.Count == 0 ? [] : _legendItems.ToArray();

    internal string[] ToXAxisLabelArray() => _xAxisLabels.Count == 0 ? [] : _xAxisLabels.ToArray();

    internal string[] ToYAxisLabelArray() => _yAxisLabels.Count == 0 ? [] : _yAxisLabels.ToArray();
}

/// <summary>
/// Base declarative component for all 37 Ant Design Charts visualizations.
/// Manages reactive sizing, Light/Dark <see cref="ChartThemeToken"/> resolution, interactive
/// legend series toggling, GPU <see cref="VectorPathTable"/> binding with deterministic
/// zero-leak unmount cleanup, and hover/click hit-testing with live tooltip cards.
/// </summary>
public abstract class ChartCanvasBase : DeclarativeComponent
{
    private static readonly ComponentStyleKey ChartStyleKey = ComponentStyleKey.Register("WowAntChart");

    private readonly Signal<float> _widthSig = new(480f);
    private readonly Signal<float> _heightSig = new(300f);
    private readonly Signal<string?> _titleSig = new(null);
    private readonly Signal<bool> _showLegendSig = new(true);
    private readonly Signal<bool> _showGridSig = new(true);
    private readonly Signal<bool> _showAxesSig = new(true);
    private readonly Signal<bool> _showTooltipSig = new(true);
    private readonly Signal<ResolvedTheme> _themeSig = new(ThemeEngine.Resolve());
    private readonly Signal<ChartThemeTokenPatch> _tokenPatchSig = new(default);
    private readonly Signal<int> _hiddenSeriesVersionSig = new(0);
    private readonly Signal<int> _manualRefreshVersionSig = new(0);
    private readonly Signal<ChartLegendItem[]> _legendItemsSig = new([]);
    private readonly Signal<string[]> _xAxisLabelsSig = new([]);
    private readonly Signal<string[]> _yAxisLabelsSig = new([]);
    private readonly Signal<string?> _summaryTextSig = new(null);

    private readonly HashSet<string> _hiddenSeries = new(StringComparer.Ordinal);
    private ThemeConfig? _themeConfig;
    private VectorPathLayer[] _lastRenderedLayers = [];
    private ChartHitRegion[] _hitRegions = [];
    private NodeId _canvasNode = NodeId.None;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ChartStyleKey;

    /// <summary>Canvas width in logical pixels (default <c>480</c>).</summary>
    public float Width
    {
        get => _widthSig.Value;
        set => _widthSig.Value = float.IsFinite(value) && value > 0f ? value : 480f;
    }

    /// <summary>Canvas height in logical pixels (default <c>300</c>).</summary>
    public float Height
    {
        get => _heightSig.Value;
        set => _heightSig.Value = float.IsFinite(value) && value > 0f ? value : 300f;
    }

    /// <summary>Optional chart header title.</summary>
    public string? Title
    {
        get => _titleSig.Value;
        set => _titleSig.Value = value;
    }

    /// <summary>Whether the interactive clickable series legend bar is rendered (default <see langword="true"/>).</summary>
    public bool ShowLegend
    {
        get => _showLegendSig.Value;
        set => _showLegendSig.Value = value;
    }

    /// <summary>Whether chart reference gridlines are rendered (default <see langword="true"/>).</summary>
    public bool ShowGrid
    {
        get => _showGridSig.Value;
        set => _showGridSig.Value = value;
    }

    /// <summary>Whether chart axis lines and label strip are rendered (default <see langword="true"/>).</summary>
    public bool ShowAxes
    {
        get => _showAxesSig.Value;
        set => _showAxesSig.Value = value;
    }

    /// <summary>Whether the hover/click tooltip card is rendered when <see cref="ActiveTooltip"/> is set (default <see langword="true"/>).</summary>
    public bool ShowTooltip
    {
        get => _showTooltipSig.Value;
        set => _showTooltipSig.Value = value;
    }

    /// <summary>Optional <see cref="ThemeConfig"/> whose resolution drives light/dark tokens and GPU vector colors.</summary>
    public ThemeConfig? ThemeConfig
    {
        get => _themeConfig;
        set
        {
            _themeConfig = value;
            _themeSig.Value = ThemeEngine.Resolve(value);
        }
    }

    /// <summary>Currently resolved theme driving both chart chrome and GPU vector layers.</summary>
    public ResolvedTheme CurrentTheme
    {
        get => _themeSig.Value;
        set => _themeSig.Value = value;
    }

    /// <summary>Optional component-level <see cref="ChartThemeTokenPatch"/> overrides.</summary>
    public ChartThemeTokenPatch ChartTokenPatch
    {
        get => _tokenPatchSig.Value;
        set => _tokenPatchSig.Value = value;
    }

    /// <summary>Resolved <see cref="ChartThemeToken"/> derived from <see cref="CurrentTheme"/> and <see cref="ChartTokenPatch"/>.</summary>
    public ChartThemeToken ChartToken => ChartThemeToken.FromAlias(_themeSig.Value.Alias, _tokenPatchSig.Value);

    /// <summary>Set of series keys currently hidden via interactive legend toggles.</summary>
    public IReadOnlySet<string> HiddenSeries => _hiddenSeries;

    /// <summary>Reactive signal holding the active hover/selected tooltip payload, or <see langword="null"/> when idle.</summary>
    public Signal<ChartTooltipInfo?> ActiveTooltip { get; } = new(null);

    /// <summary>Optional callback invoked when a chart geometry hit region is clicked.</summary>
    public Action<ChartTooltipInfo>? OnElementClick { get; set; }

    /// <summary>Most recently compiled GPU <see cref="VectorPathLayer"/> sequence.</summary>
    public IReadOnlyList<VectorPathLayer> LastRenderedLayers => _lastRenderedLayers;

    /// <summary>Most recently computed deterministic hit-test regions in paint order.</summary>
    public IReadOnlyList<ChartHitRegion> HitRegions => _hitRegions;

    /// <summary>Most recently generated legend items.</summary>
    public IReadOnlyList<ChartLegendItem> LegendItems => _legendItemsSig.Value;

    /// <summary>Most recently generated X-axis tick labels.</summary>
    public IReadOnlyList<string> XAxisLabels => _xAxisLabelsSig.Value;

    /// <summary>Most recently generated Y-axis tick labels.</summary>
    public IReadOnlyList<string> YAxisLabels => _yAxisLabelsSig.Value;

    /// <summary>Mounted GPU <see cref="ElementTag.Path"/> node holding this chart's <see cref="NodeVectorPathSpec"/>.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Applies <paramref name="theme"/> to both chart chrome stylesheets and GPU vector geometry.</summary>
    public new void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        _themeSig.Value = theme;
        base.ApplyTheme(arena, in theme, cache);
    }

    /// <summary>Updates the chart's active resolved theme without requiring an external <see cref="StyleSheetCache"/>.</summary>
    public void ApplyTheme(in ResolvedTheme theme) => _themeSig.Value = theme;

    /// <summary>Toggles visibility of <paramref name="seriesKey"/> and reactively rebuilds the chart.</summary>
    public bool ToggleSeries(string seriesKey)
    {
        ArgumentException.ThrowIfNullOrEmpty(seriesKey);
        var nowHidden = _hiddenSeries.Add(seriesKey);
        if (!nowHidden)
        {
            _hiddenSeries.Remove(seriesKey);
        }

        if (ActiveTooltip.Value is { } active && string.Equals(active.Series, seriesKey, StringComparison.Ordinal))
        {
            ActiveTooltip.Value = null;
        }

        _hiddenSeriesVersionSig.Value++;
        return nowHidden;
    }

    /// <summary>Explicitly shows or hides <paramref name="seriesKey"/>.</summary>
    public void SetSeriesHidden(string seriesKey, bool hidden)
    {
        ArgumentException.ThrowIfNullOrEmpty(seriesKey);
        var changed = hidden ? _hiddenSeries.Add(seriesKey) : _hiddenSeries.Remove(seriesKey);
        if (changed)
        {
            _hiddenSeriesVersionSig.Value++;
        }
    }

    /// <summary>Clears all hidden series filters and restores full visibility.</summary>
    public void ClearHiddenSeries()
    {
        if (_hiddenSeries.Count > 0)
        {
            _hiddenSeries.Clear();
            _hiddenSeriesVersionSig.Value++;
        }
    }

    /// <summary>
    /// Deterministically hit-tests (<paramref name="canvasX"/>, <paramref name="canvasY"/>) in reverse paint order
    /// (topmost layer wins) and returns the matching <see cref="ChartHitRegion"/>, or <see langword="null"/>.
    /// </summary>
    public ChartHitRegion? HitTest(float canvasX, float canvasY)
    {
        var regions = _hitRegions;
        for (var i = regions.Length - 1; i >= 0; i--)
        {
            if (regions[i].Contains(canvasX, canvasY))
            {
                return regions[i];
            }
        }

        return null;
    }

    /// <summary>Updates <see cref="ActiveTooltip"/> by hit-testing (<paramref name="canvasX"/>, <paramref name="canvasY"/>).</summary>
    public ChartTooltipInfo? HandlePointerMove(float canvasX, float canvasY)
    {
        var hit = HitTest(canvasX, canvasY);
        var tooltip = hit?.Tooltip;
        ActiveTooltip.Value = tooltip;
        return tooltip;
    }

    /// <summary>Clears <see cref="ActiveTooltip"/> when the pointer leaves the chart canvas.</summary>
    public void HandlePointerLeave() => ActiveTooltip.Value = null;

    /// <summary>Hit-tests a click at (<paramref name="canvasX"/>, <paramref name="canvasY"/>), updates <see cref="ActiveTooltip"/>, and raises <see cref="OnElementClick"/>.</summary>
    public ChartTooltipInfo? HandleCanvasClick(float canvasX, float canvasY)
    {
        var hit = HitTest(canvasX, canvasY);
        var tooltip = hit?.Tooltip;
        ActiveTooltip.Value = tooltip;
        if (tooltip is not null)
        {
            OnElementClick?.Invoke(tooltip);
        }

        return tooltip;
    }

    /// <summary>Forces an immediate geometry rebuild and GPU <see cref="VectorPathTable"/> sync.</summary>
    public void Refresh() => _manualRefreshVersionSig.Value++;

    /// <inheritdoc />
    public override void OnParametersUpdated()
    {
        base.OnParametersUpdated();
        _manualRefreshVersionSig.Value++;
    }

    /// <summary>
    /// Computes the current chart's GPU <see cref="VectorPathLayer"/>s and <see cref="ChartHitRegion"/>s synchronously.
    /// Useful for both reactive GPU updates and headless unit testing.
    /// </summary>
    public NodeVectorPathSpec RebuildGeometry()
    {
        // Touch shared chart signals so reactive callers subscribe automatically.
        var w = Width;
        var h = Height;
        var showGrid = ShowGrid;
        var showAxes = ShowAxes;
        var token = ChartToken;
        _ = _hiddenSeriesVersionSig.Value;
        _ = _manualRefreshVersionSig.Value;

        var (padL, padT, padR, padB) = GetPlotPadding();
        var maxPadX = MathF.Max(2f, w * 0.35f);
        var maxPadY = MathF.Max(2f, h * 0.35f);
        var left = Math.Clamp(padL, 0f, maxPadX);
        var right = Math.Clamp(padR, 0f, maxPadX);
        var top = Math.Clamp(padT, 0f, maxPadY);
        var bottom = Math.Clamp(padB, 0f, maxPadY);
        var plot = new ChartPlotBounds(
            left,
            top,
            MathF.Max(8f, w - left - right),
            MathF.Max(8f, h - top - bottom));

        var ctx = new ChartRenderContext(w, h, plot, in token, showGrid, showAxes, _hiddenSeries);
        BuildChart(ctx);

        var layers = ctx.ToLayerArray();
        var hitRegions = ctx.ToHitRegionArray();
        var legendItems = ctx.ToLegendArray();
        var xLabels = ctx.ToXAxisLabelArray();
        var yLabels = ctx.ToYAxisLabelArray();
        var summary = ctx.SummaryText;

        _lastRenderedLayers = layers;
        _hitRegions = hitRegions;

        _ = ReactiveScheduler.RunUntracked(() =>
        {
            _legendItemsSig.Value = legendItems;
            _xAxisLabelsSig.Value = xLabels;
            _yAxisLabelsSig.Value = yLabels;
            _summaryTextSig.Value = summary;
            return (byte)0;
        });

        return new NodeVectorPathSpec(layers);
    }

    /// <summary>Populates <paramref name="context"/> with real GPU vector layers and hit regions for this chart.</summary>
    protected abstract void BuildChart(ChartRenderContext context);

    /// <summary>Returns inner plot margins (<c>Left, Top, Right, Bottom</c>) in logical pixels.</summary>
    protected virtual (float Left, float Top, float Right, float Bottom) GetPlotPadding()
        => ShowAxes ? (32f, 16f, 16f, 22f) : (8f, 8f, 8f, 8f);

    /// <inheritdoc />
    protected override void BuildStyles(StyleSheetBuilder css, in AliasToken token)
    {
        ArgumentNullException.ThrowIfNull(css);
        var chartToken = ChartThemeToken.FromAlias(in token, _tokenPatchSig.Value);
        css.Rule(".wow-chart-root")
            .FlexColumn()
            .Background(chartToken.BackgroundColor)
            .Border(token.LineWidth, token.ColorBorderSecondary)
            .BorderRadius(chartToken.BorderRadius)
            .Padding(token.PaddingSM)
            .Gap(token.MarginXS);
        css.Rule(".wow-chart-title")
            .Color(chartToken.TitleColor)
            .FontSize(token.FontSizeLG)
            .FontWeight(token.FontWeightStrong);
        css.Rule(".wow-chart-legend")
            .FlexRow()
            .Gap(token.MarginSM)
            .AlignCenter();
        css.Rule(".wow-chart-tooltip")
            .FlexRow()
            .Background(chartToken.TooltipBackgroundColor)
            .Border(1f, chartToken.TooltipBorderColor)
            .BorderRadius(token.BorderRadiusSM)
            .Padding(6f, 10f)
            .Color(chartToken.TooltipTextColor)
            .FontSize(token.FontSizeSM);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        return Ui.Div("wow-chart-root")
            .DebugName(GetType().Name)
            .StyleWhen(s =>
            {
                var token = ChartToken;
                s.FlexColumn()
                 .Gap(6f)
                 .Padding(10f)
                 .Background(token.BackgroundColor)
                 .Border(1f, token.Alias.ColorBorderSecondary)
                 .BorderRadius(token.BorderRadius);
            })
            .Children(c =>
            {
                c.If(
                    () => !string.IsNullOrWhiteSpace(Title),
                    () => Ui.Div("wow-chart-header")
                        .Style(s => s.FlexRow().AlignCenter().Gap(8f))
                        .Child(
                            Ui.Text(() => Title)
                                .Class("wow-chart-title")
                                .StyleWhen(s =>
                                {
                                    var t = ChartToken;
                                    s.Color(t.TitleColor).FontSize(t.Alias.FontSizeLG).FontWeight(600);
                                })));

                c.If(
                    () => ShowLegend && _legendItemsSig.Value.Length > 0,
                    () => Ui.Div("wow-chart-legend")
                        .Style(s => s.FlexRow().Gap(10f).AlignCenter())
                        .Child(Ui.Dynamic(() => BuildLegendChips())));

                c.Div("wow-chart-stage")
                    .StyleWhen(s =>
                    {
                        var t = ChartToken;
                        s.FlexColumn()
                         .Background(t.PlotBackgroundColor)
                         .BorderRadius(MathF.Max(2f, t.BorderRadius - 2f));
                    })
                    .Child(Ui.Component(() => new ChartVectorSurface(this)));

                c.If(
                    () => ShowAxes && _xAxisLabelsSig.Value.Length > 0,
                    () => Ui.Div("wow-chart-axis-strip")
                        .Style(s => s.FlexRow().Gap(6f).AlignCenter())
                        .Child(Ui.Dynamic(() => BuildAxisStrip())));

                c.If(
                    () => !string.IsNullOrEmpty(_summaryTextSig.Value),
                    () => Ui.Text(() => _summaryTextSig.Value)
                        .Class("wow-chart-summary")
                        .StyleWhen(s =>
                        {
                            var t = ChartToken;
                            s.Color(t.LabelColor).FontSize(t.Alias.FontSizeSM);
                        }));

                c.If(
                    () => ShowTooltip && ActiveTooltip.Value is not null,
                    () => Ui.Div("wow-chart-tooltip")
                        .StyleWhen(s =>
                        {
                            var t = ChartToken;
                            s.FlexRow()
                             .Gap(8f)
                             .AlignCenter()
                             .Padding(4f, 8f)
                             .Background(t.TooltipBackgroundColor)
                             .Border(1f, t.TooltipBorderColor)
                             .BorderRadius(t.Alias.BorderRadiusSM);
                        })
                        .Children(
                            Ui.Text(() => ActiveTooltip.Value?.Title ?? string.Empty)
                                .Class("wow-chart-tooltip-title")
                                .StyleWhen(s => s.Color(ChartToken.TooltipTextColor).FontSize(12f).FontWeight(600)),
                            Ui.Text(() => FormatTooltipDetail(ActiveTooltip.Value))
                                .Class("wow-chart-tooltip-value")
                                .StyleWhen(s => s.Color(ChartToken.LabelColor).FontSize(12f))));
            });
    }

    private UiFragment BuildLegendChips()
    {
        var items = _legendItemsSig.Value;
        var token = ChartToken;
        return Ui.Fragment(b =>
        {
            for (var i = 0; i < items.Length; i++)
            {
                var item = items[i];
                var seriesKey = item.Key;
                b.Button(chip =>
                {
                    chip.Div("wow-chart-legend-swatch")
                        .Style(s => s.Width(10f).Height(10f).BorderRadius(5f).Background(item.Color));
                    chip.Text(item.Label)
                        .Style(s => s.Color(token.LegendTextColor).FontSize(12f));
                })
                .Class(item.IsHidden ? "wow-chart-legend-item wow-chart-legend-hidden" : "wow-chart-legend-item")
                .Data("series", seriesKey)
                .Style(s => s
                    .FlexRow()
                    .Gap(4f)
                    .AlignCenter()
                    .Padding(2f, 6f)
                    .BorderRadius(4f)
                    .Background(new ColorRgba(0, 0, 0, 0))
                    .Opacity(item.IsHidden ? 0.4f : 1f))
                .OnClick(() => ToggleSeries(seriesKey));
            }
        });
    }

    private UiFragment BuildAxisStrip()
    {
        var labels = _xAxisLabelsSig.Value;
        var token = ChartToken;
        var maxLabels = Math.Min(labels.Length, 12);
        var stride = labels.Length <= maxLabels ? 1 : (int)Math.Ceiling(labels.Length / (double)maxLabels);
        return Ui.Fragment(b =>
        {
            for (var i = 0; i < labels.Length; i += stride)
            {
                b.Text(labels[i])
                    .Class("wow-chart-axis-label")
                    .Style(s => s.Color(token.LabelColor).FontSize(11f).FlexGrow(1f));
            }
        });
    }

    private static string FormatTooltipDetail(ChartTooltipInfo? info)
    {
        if (info is null)
        {
            return string.Empty;
        }

        return string.IsNullOrEmpty(info.Series)
            ? info.FormattedValue
            : $"{info.Series}: {info.FormattedValue}";
    }

    internal void AttachCanvas(NodeId node) => _canvasNode = node;

    internal void DetachCanvas(NodeId node)
    {
        if (_canvasNode == node)
        {
            _canvasNode = NodeId.None;
        }
    }

    /// <summary>
    /// Internal retained <see cref="ElementTag.Path"/> host owning the <see cref="VectorPathTable"/> entry
    /// and pointer event bindings for <see cref="ChartCanvasBase"/>, guaranteeing zero-leak unmount cleanup.
    /// </summary>
    private sealed class ChartVectorSurface(ChartCanvasBase owner) : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var arena = ctx.Arena;
            var scheduler = ReactiveScheduler.Current;
            var node = ctx.CreateElement(ElementTag.Path, "chart-canvas");
            arena.SetBoundaries(node, NodeBoundaryFlags.RepaintBoundary);
            owner.AttachCanvas(node);

            // Register cleanup BEFORE ReactiveEffect so LIFO teardown disposes effect first, then clears VectorPathTable.
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(node))
                {
                    VectorPathTable.TryGetFor(arena)?.Clear(arena, node);
                }

                owner.DetachCanvas(node);
            }));

            disposables.Add(new ReactiveEffect(() =>
            {
                if (!arena.IsAlive(node))
                {
                    return;
                }

                var spec = owner.RebuildGeometry();
                StyleResolver.SetInlineStyle(arena, node, new StyleDeclaration
                {
                    Width = owner.Width,
                    Height = owner.Height
                });

                if (spec.Layers.Length > 0)
                {
                    VectorPathTable.For(arena).Set(arena, node, spec);
                }
                else
                {
                    VectorPathTable.TryGetFor(arena)?.Clear(arena, node);
                }
            }, scheduler));

            arena.AddEventListener(node, EventKind.PointerMove, e =>
            {
                var (lx, ly) = ToLocalCoords(arena, node, e.PointerX, e.PointerY);
                owner.HandlePointerMove(lx, ly);
            });

            arena.AddEventListener(node, EventKind.PointerLeave, _ =>
            {
                owner.HandlePointerLeave();
            });

            arena.AddEventListener(node, EventKind.Click, e =>
            {
                var (lx, ly) = ToLocalCoords(arena, node, e.PointerX, e.PointerY);
                owner.HandleCanvasClick(lx, ly);
            });

            return node;
        }

        private static (float X, float Y) ToLocalCoords(NodeArena arena, NodeId node, float pointerX, float pointerY)
        {
            if (arena.IsAlive(node))
            {
                var box = arena.GetBoxModel(node).ContentBox;
                if (box.Width > 0f && box.Height > 0f)
                {
                    return (pointerX - box.X, pointerY - box.Y);
                }
            }

            return (pointerX, pointerY);
        }
    }

    /// <summary>Shared utility extracting distinct ordered categories and series names from <see cref="ChartDatum"/> sequences.</summary>
    internal static (List<string> Categories, List<string> SeriesNames) ExtractCategoriesAndSeries(
        IReadOnlyList<ChartDatum> data,
        string defaultSeriesName = "Value")
    {
        var categories = new List<string>(data.Count);
        var categorySet = new HashSet<string>(StringComparer.Ordinal);
        var seriesNames = new List<string>(4);
        var seriesSet = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < data.Count; i++)
        {
            var d = data[i];
            if (categorySet.Add(d.Category))
            {
                categories.Add(d.Category);
            }

            var s = string.IsNullOrEmpty(d.Series) ? defaultSeriesName : d.Series;
            if (seriesSet.Add(s))
            {
                seriesNames.Add(s);
            }
        }

        return (categories, seriesNames);
    }

    /// <summary>Formats a ratio in <c>[0, 1]</c> as an invariant-culture percentage string (e.g. <c>65.0%</c>).</summary>
    internal static string FormatPercent(double ratio)
        => string.Create(CultureInfo.InvariantCulture, $"{Math.Clamp(ratio, 0.0, 1.0) * 100.0:0.#}%");
}

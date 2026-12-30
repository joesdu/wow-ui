using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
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
    private readonly List<VectorPathLayer> _layers = [with(32)];
    private readonly List<ChartHitRegion> _hitRegions = [with(32)];
    private readonly List<ChartHitShape> _hitShapes = [with(16)];
    private readonly List<ChartLegendItem> _legendItems = [with(8)];
    private readonly HashSet<string> _registeredLegendKeys = [with(StringComparer.Ordinal)];
    private readonly List<string> _xAxisLabels = [with(12)];
    private readonly List<string> _yAxisLabels = [with(8)];
    private readonly List<ChartTextAnnotation> _textAnnotations = [with(16)];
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

    /// <summary>When <see langword="true"/>, Y-axis labels map top-to-bottom across categorical bands rather than bottom-to-top numeric ticks.</summary>
    public bool YAxisIsCategorical { get; set; }

    /// <summary>When <see langword="true"/>, suppresses the bottom-left summary strip because the chart displays its KPI readout inside the canvas.</summary>
    public bool SuppressBottomSummary { get; set; }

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

    /// <summary>Positioned text annotations rendered cleanly on top of the vector canvas.</summary>
    public IReadOnlyList<ChartTextAnnotation> TextAnnotations => _textAnnotations;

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

    /// <summary>
    /// Appends an exact polar annular sector hit region covering every pixel inside
    /// <c>[innerRadius, outerRadius]</c> and <c>[startAngleDeg, startAngleDeg + sweepAngleDeg]</c>,
    /// while preserving a midpoint <see cref="ChartHitRegion"/> bounding box for deterministic inspection.
    /// </summary>
    public void AddPolarHitRegion(
        float centerX,
        float centerY,
        float innerRadius,
        float outerRadius,
        float startAngleDeg,
        float sweepAngleDeg,
        float anchorX,
        float anchorY,
        float fallbackRadius,
        ChartTooltipInfo tooltip,
        string seriesKey)
    {
        var r = MathF.Max(6f, fallbackRadius);
        var idx = _hitRegions.Count;
        AddHitRegion(new ChartHitRegion(anchorX - r, anchorY - r, r * 2f, r * 2f, tooltip, seriesKey));
        if (_hitRegions.Count > idx)
        {
            _hitShapes.Add(ChartHitShape.CreatePolar(
                idx,
                centerX,
                centerY,
                MathF.Max(0f, innerRadius),
                MathF.Max(innerRadius + 2f, outerRadius),
                startAngleDeg,
                sweepAngleDeg));
        }
    }

    /// <summary>
    /// Appends an exact cubic-interpolated Sankey ribbon hit region spanning from <paramref name="x0"/>
    /// to <paramref name="x1"/> while preserving a midpoint <see cref="ChartHitRegion"/>.
    /// </summary>
    public void AddSankeyRibbonHitRegion(
        float x0,
        float y0Top,
        float y0Bot,
        float x1,
        float y1Top,
        float y1Bot,
        float anchorX,
        float anchorY,
        float fallbackRadius,
        ChartTooltipInfo tooltip,
        string seriesKey)
    {
        var r = MathF.Max(6f, fallbackRadius);
        var idx = _hitRegions.Count;
        AddHitRegion(new ChartHitRegion(anchorX - r, anchorY - r, r * 2f, r * 2f, tooltip, seriesKey));
        if (_hitRegions.Count > idx)
        {
            _hitShapes.Add(ChartHitShape.CreateRibbon(idx, x0, y0Top, y0Bot, x1, y1Top, y1Bot));
        }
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

    /// <summary>Appends a positioned GPU text annotation overlaid on top of the vector canvas.</summary>
    public void AddTextAnnotation(in ChartTextAnnotation annotation)
    {
        if (!string.IsNullOrWhiteSpace(annotation.Text)
            && float.IsFinite(annotation.X)
            && float.IsFinite(annotation.Y))
        {
            _textAnnotations.Add(annotation);
        }
    }

    /// <summary>Appends a positioned GPU text annotation at (<paramref name="x"/>, <paramref name="y"/>) in canvas coordinates.</summary>
    public void AddTextAnnotation(
        float x,
        float y,
        string text,
        float fontSize,
        ColorRgba color,
        ChartTextAlign align = ChartTextAlign.Center,
        int fontWeight = 400,
        float maxWidth = 0f,
        float boxHeight = 0f)
    {
        if (!string.IsNullOrWhiteSpace(text) && float.IsFinite(x) && float.IsFinite(y))
        {
            _textAnnotations.Add(new ChartTextAnnotation(x, y, text, fontSize, color, align, fontWeight, maxWidth, boxHeight));
        }
    }

    internal VectorPathLayer[] ToLayerArray() => _layers.Count == 0 ? [] : _layers.ToArray();

    internal ChartHitRegion[] ToHitRegionArray() => _hitRegions.Count == 0 ? [] : _hitRegions.ToArray();

    internal ChartHitShape[] ToHitShapeArray() => _hitShapes.Count == 0 ? [] : _hitShapes.ToArray();

    internal ChartLegendItem[] ToLegendArray() => _legendItems.Count == 0 ? [] : _legendItems.ToArray();

    internal string[] ToXAxisLabelArray() => _xAxisLabels.Count == 0 ? [] : _xAxisLabels.ToArray();

    internal string[] ToYAxisLabelArray() => _yAxisLabels.Count == 0 ? [] : _yAxisLabels.ToArray();

    internal ChartTextAnnotation[] ToTextAnnotationArray() => _textAnnotations.Count == 0 ? [] : _textAnnotations.ToArray();
}

/// <summary>Optional nearest-point pointer hover snapping strategy used by <see cref="ChartCanvasBase.HandlePointerMove"/>.</summary>
public enum ChartHoverSnapMode : byte
{
    /// <summary>Require the pointer to fall strictly inside a registered <see cref="ChartHitRegion"/> or exact polar/ribbon shape.</summary>
    ExactOnly = 0,
    /// <summary>Snap to the nearest category X column (and nearest Y series within that column) while hovering inside the plot area.</summary>
    NearestXInPlot = 1,
    /// <summary>Snap to the nearest hit region center within <see cref="ChartCanvasBase.HoverSnapRadius"/> while hovering inside the plot area.</summary>
    NearestPointInPlot = 2
}

internal enum ChartHitShapeKind : byte
{
    PolarSector = 0,
    SankeyRibbon = 1
}

internal readonly record struct ChartHitShape(
    ChartHitShapeKind Kind,
    int RegionIndex,
    float A,
    float B,
    float C,
    float D,
    float E,
    float F)
{
    public static ChartHitShape CreatePolar(int regionIndex, float cx, float cy, float innerR, float outerR, float startDeg, float sweepDeg)
        => new(ChartHitShapeKind.PolarSector, regionIndex, cx, cy, innerR, outerR, startDeg, sweepDeg);

    public static ChartHitShape CreateRibbon(int regionIndex, float x0, float y0Top, float y0Bot, float x1, float y1Top, float y1Bot)
        => new(ChartHitShapeKind.SankeyRibbon, regionIndex, x0, y0Top, y0Bot, x1, y1Top, y1Bot);

    public bool Contains(float px, float py)
    {
        if (Kind == ChartHitShapeKind.PolarSector)
        {
            var dx = px - A;
            var dy = py - B;
            var distSq = (dx * dx) + (dy * dy);
            var minR = MathF.Max(0f, C - 2f);
            var maxR = D + 2f;
            if (distSq < minR * minR || distSq > maxR * maxR)
            {
                return false;
            }

            if (MathF.Abs(F) >= 359.5f)
            {
                return true;
            }

            var angleDeg = MathF.Atan2(dy, dx) * (180f / MathF.PI);
            var sweep = F;
            var start = E;
            if (sweep < 0f)
            {
                start += sweep;
                sweep = -sweep;
            }

            var delta = (angleDeg - start) % 360f;
            if (delta < 0f)
            {
                delta += 360f;
            }

            return delta <= sweep + 1.2f;
        }

        // SankeyRibbon: A=x0, B=y0Top, C=y0Bot, D=x1, E=y1Top, F=y1Bot
        var minX = MathF.Min(A, D);
        var maxX = MathF.Max(A, D);
        if (px < minX - 2f || px > maxX + 2f)
        {
            return false;
        }

        var spanX = D - A;
        var t = MathF.Abs(spanX) > 1e-4f ? Math.Clamp((px - A) / spanX, 0f, 1f) : 0.5f;
        // Smooth cubic Hermite interpolation closely matching the rendered cubic Bezier ribbon.
        var s = t * t * (3f - (2f * t));
        var topY = B + ((E - B) * s);
        var botY = C + ((F - C) * s);
        var lo = MathF.Min(topY, botY) - 4f;
        var hi = MathF.Max(topY, botY) + 4f;
        return py >= lo && py <= hi;
    }
}

/// <summary>
/// Base declarative component for all 37 Ant Design Charts visualizations.
/// Manages reactive sizing, Light/Dark <see cref="ChartThemeToken"/> resolution, interactive
/// legend series toggling, GPU <see cref="VectorPathTable"/> binding with deterministic
/// zero-leak unmount cleanup, and hover/click hit-testing with live tooltip cards.
/// </summary>
public abstract class ChartCanvasBase : DeclarativeComponent, IThemeableComponent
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
    private readonly Signal<ChartTextAnnotation[]> _textAnnotationsSig = new([]);
    private readonly Signal<ChartPlotBounds> _plotBoundsSig = new(new ChartPlotBounds(42f, 16f, 422f, 264f));
    private readonly Signal<bool> _yAxisIsCategoricalSig = new(false);
    private readonly Signal<bool> _suppressSummarySig = new(false);
    private readonly Signal<string?> _summaryTextSig = new(null);
    private readonly HashSet<string> _hiddenSeries = [with(StringComparer.Ordinal)];
    private readonly NodeRef _stageRef = new();
    private NodeId _tooltipNode = NodeId.None;
    private bool _hasExplicitTheme;
    private bool _hasExplicitPatch;
    private VectorPathLayer[] _lastRenderedLayers = [];
    private ChartHitRegion[] _hitRegions = [];
    private ChartHitShape[] _hitShapes = [];
    private NodeArena? _canvasArena;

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
        get;
        set
        {
            field = value;
            _hasExplicitTheme = value is not null;
            _themeSig.Value = ThemeEngine.Resolve(value);
        }
    }

    /// <summary>Currently resolved theme driving both chart chrome and GPU vector layers.</summary>
    public ResolvedTheme CurrentTheme
    {
        get => _themeSig.Value;
        set
        {
            _hasExplicitTheme = true;
            _themeSig.Value = value;
        }
    }

    /// <summary>Optional component-level <see cref="ChartThemeTokenPatch"/> overrides.</summary>
    public ChartThemeTokenPatch ChartTokenPatch
    {
        get => _tokenPatchSig.Value;
        set
        {
            _hasExplicitPatch = value.HasAnyOverride;
            _tokenPatchSig.Value = value;
        }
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

    /// <summary>Most recently generated positioned canvas text annotations.</summary>
    public IReadOnlyList<ChartTextAnnotation> TextAnnotations => _textAnnotationsSig.Value;

    /// <summary>Mounted GPU <see cref="ElementTag.Path"/> node holding this chart's <see cref="NodeVectorPathSpec"/>.</summary>
    public NodeId CanvasNode { get; private set; } = NodeId.None;

    /// <summary>Applies <paramref name="theme"/> to both chart chrome stylesheets and GPU vector geometry.</summary>
    public new void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        _hasExplicitTheme = true;
        _themeSig.Value = theme;
        base.ApplyTheme(arena, in theme, cache);
    }

    void IThemeableComponent.ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
        => ApplyTheme(arena, in theme, cache);

    /// <summary>Updates the chart's active resolved theme without requiring an external <see cref="StyleSheetCache"/>.</summary>
    public void ApplyTheme(in ResolvedTheme theme)
    {
        _hasExplicitTheme = true;
        _themeSig.Value = theme;
    }

    internal void SyncAmbientTheme(in ResolvedTheme theme, in ChartThemeTokenPatch patch)
    {
        if (!_hasExplicitTheme)
        {
            _themeSig.Value = theme;
        }
        if (!_hasExplicitPatch)
        {
            _tokenPatchSig.Value = patch;
        }
    }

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

    /// <summary>Enables two-finger <see cref="EventKind.PinchZoom"/> compositor zoom (and double-tap reset) on the chart canvas. Default <see langword="false"/>.</summary>
    public bool EnablePinchZoom { get; set; }

    /// <summary>Minimum pinch-zoom scale when <see cref="EnablePinchZoom"/> is enabled (default <c>1.0</c>).</summary>
    public float MinZoomScale { get; set => field = MathF.Max(0.5f, value); } = 1f;

    /// <summary>Maximum pinch-zoom scale when <see cref="EnablePinchZoom"/> is enabled (default <c>2.5</c>).</summary>
    public float MaxZoomScale { get; set => field = MathF.Max(MinZoomScale, value); } = 2.5f;

    /// <summary>Current compositor zoom scale applied to the chart canvas (<c>1.0</c> = unzoomed).</summary>
    public Signal<float> ZoomScale { get; } = new(1f);

    /// <summary>Raised when <see cref="ZoomScale"/> changes via two-finger pinch zoom or <see cref="ResetZoom"/>.</summary>
    public Action<float>? OnZoomChange { get; set; }

    /// <summary>Applies an incremental pinch scale factor to <see cref="ZoomScale"/> when <see cref="EnablePinchZoom"/> is enabled.</summary>
    public float ApplyPinchZoom(float scaleDelta)
    {
        if (!EnablePinchZoom || !float.IsFinite(scaleDelta) || scaleDelta <= 0f)
        {
            return ZoomScale.Peek();
        }

        var prev = ZoomScale.Peek();
        var next = Math.Clamp(prev * scaleDelta, MinZoomScale, MathF.Max(MinZoomScale, MaxZoomScale));
        if (MathF.Abs(next - prev) > 0.001f)
        {
            ZoomScale.Value = next;
            ApplyCanvasZoomTransform(next);
            OnZoomChange?.Invoke(next);
        }

        return next;
    }

    /// <summary>Resets <see cref="ZoomScale"/> back to <c>1.0</c>.</summary>
    public void ResetZoom()
    {
        if (MathF.Abs(ZoomScale.Peek() - 1f) > 0.001f)
        {
            ZoomScale.Value = 1f;
            ApplyCanvasZoomTransform(1f);
            OnZoomChange?.Invoke(1f);
        }
    }

    private void ApplyCanvasZoomTransform(float zoom)
    {
        var arena = _canvasArena;
        if (arena is null || CanvasNode.IsNone || !arena.IsAlive(CanvasNode))
        {
            return;
        }

        var stage = _stageRef.Current;
        if (!stage.IsNone && arena.IsAlive(stage) && zoom > 1.01f)
        {
            LayoutStyleTable.Edit(arena, stage).SetOverflow(OverflowMode.Hidden);
        }

        var transform = MathF.Abs(zoom - 1f) <= 0.001f
            ? NodeCompositorTransform.Identity
            : new NodeCompositorTransform(zoom, zoom, 0f, 0.5f, 0.5f);
        StyleResolver.SetCompositorTransform(arena, CanvasNode, in transform);
        arena.MarkDirty(CanvasNode, DirtyFlags.Compositor | DirtyFlags.Paint);
    }

    /// <summary>Hover snapping strategy used by <see cref="HandlePointerMove"/> when the pointer is near plot elements.</summary>
    protected virtual ChartHoverSnapMode HoverSnapMode => ChartHoverSnapMode.ExactOnly;

    /// <summary>Maximum distance in logical pixels used by <see cref="ChartHoverSnapMode.NearestPointInPlot"/>.</summary>
    protected virtual float HoverSnapRadius => 32f;

    /// <summary>
    /// Deterministically hit-tests (<paramref name="canvasX"/>, <paramref name="canvasY"/>) in reverse paint order
    /// (topmost layer wins), honoring exact polar sector and Sankey ribbon shapes when registered, and returns the
    /// matching <see cref="ChartHitRegion"/>, or <see langword="null"/>.
    /// </summary>
    public ChartHitRegion? HitTest(float canvasX, float canvasY)
    {
        var regions = _hitRegions;
        var shapes = _hitShapes;
        for (var i = regions.Length - 1; i >= 0; i--)
        {
            var hasExactShape = false;
            for (var s = shapes.Length - 1; s >= 0; s--)
            {
                if (shapes[s].RegionIndex == i)
                {
                    hasExactShape = true;
                    if (shapes[s].Contains(canvasX, canvasY))
                    {
                        return regions[i];
                    }
                    break;
                }
            }

            if (!hasExactShape && regions[i].Contains(canvasX, canvasY))
            {
                return regions[i];
            }
        }

        return null;
    }

    /// <summary>Updates <see cref="ActiveTooltip"/> by hit-testing (<paramref name="canvasX"/>, <paramref name="canvasY"/>) with optional plot hover snapping.</summary>
    public ChartTooltipInfo? HandlePointerMove(float canvasX, float canvasY)
    {
        var hit = HitTest(canvasX, canvasY) ?? FindHoverSnapRegion(canvasX, canvasY);
        var tooltip = hit?.Tooltip;
        ActiveTooltip.Value = tooltip;
        return tooltip;
    }

    private ChartHitRegion? FindHoverSnapRegion(float canvasX, float canvasY)
    {
        var mode = HoverSnapMode;
        var regions = _hitRegions;
        if (mode == ChartHoverSnapMode.ExactOnly || regions.Length == 0)
        {
            return null;
        }

        var plot = _plotBoundsSig.Peek();
        const float pad = 10f;
        if (canvasX < plot.Left - pad || canvasX > plot.Right + pad || canvasY < plot.Top - pad || canvasY > plot.Bottom + pad)
        {
            return null;
        }

        if (mode == ChartHoverSnapMode.NearestXInPlot)
        {
            var bestDx = float.PositiveInfinity;
            var bestDy = float.PositiveInfinity;
            var bestIdx = -1;
            var maxDx = MathF.Max(28f, plot.Width * 0.35f);

            for (var i = 0; i < regions.Length; i++)
            {
                var r = regions[i];
                var cx = r.X + (r.Width * 0.5f);
                var cy = r.Y + (r.Height * 0.5f);
                var dx = MathF.Abs(canvasX - cx);
                var dy = MathF.Abs(canvasY - cy);
                if (dx > maxDx)
                {
                    continue;
                }

                // Prefer the closest X category column; within 6px of the same column, pick the series closest vertically.
                if (dx + 6f < bestDx || (MathF.Abs(dx - bestDx) <= 6f && dy < bestDy))
                {
                    bestDx = dx;
                    bestDy = dy;
                    bestIdx = i;
                }
            }

            return bestIdx >= 0 ? regions[bestIdx] : null;
        }

        var maxDist = MathF.Max(12f, HoverSnapRadius);
        var maxDistSq = maxDist * maxDist;
        var nearestDistSq = float.PositiveInfinity;
        var nearestIdx = -1;
        for (var i = 0; i < regions.Length; i++)
        {
            var r = regions[i];
            var dx = canvasX - (r.X + (r.Width * 0.5f));
            var dy = canvasY - (r.Y + (r.Height * 0.5f));
            var distSq = (dx * dx) + (dy * dy);
            if (distSq <= maxDistSq && distSq < nearestDistSq)
            {
                nearestDistSq = distSq;
                nearestIdx = i;
            }
        }

        return nearestIdx >= 0 ? regions[nearestIdx] : null;
    }

    /// <summary>Clears <see cref="ActiveTooltip"/> when the pointer leaves the chart canvas.</summary>
    public void HandlePointerLeave() => ActiveTooltip.Value = null;

    /// <summary>Hit-tests a click at (<paramref name="canvasX"/>, <paramref name="canvasY"/>), updates <see cref="ActiveTooltip"/>, and raises <see cref="OnElementClick"/>.</summary>
    public ChartTooltipInfo? HandleCanvasClick(float canvasX, float canvasY)
    {
        var hit = HitTest(canvasX, canvasY) ?? FindHoverSnapRegion(canvasX, canvasY);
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
        var hitShapes = ctx.ToHitShapeArray();
        var legendItems = ctx.ToLegendArray();
        var xLabels = ctx.ToXAxisLabelArray();
        var yLabels = ctx.ToYAxisLabelArray();
        var annotations = ctx.ToTextAnnotationArray();
        var yCategorical = ctx.YAxisIsCategorical;
        var suppressSummary = ctx.SuppressBottomSummary;
        var summary = ctx.SummaryText;

        _lastRenderedLayers = layers;
        _hitRegions = hitRegions;
        _hitShapes = hitShapes;

        _ = ReactiveScheduler.RunUntracked(() =>
        {
            _legendItemsSig.Value = legendItems;
            _xAxisLabelsSig.Value = xLabels;
            _yAxisLabelsSig.Value = yLabels;
            _textAnnotationsSig.Value = annotations;
            _plotBoundsSig.Value = plot;
            _yAxisIsCategoricalSig.Value = yCategorical;
            _suppressSummarySig.Value = suppressSummary;
            _summaryTextSig.Value = summary;
            return (byte)0;
        });

        return new NodeVectorPathSpec(layers);
    }

    /// <summary>Populates <paramref name="context"/> with real GPU vector layers and hit regions for this chart.</summary>
    protected abstract void BuildChart(ChartRenderContext context);

    /// <summary>Returns inner plot margins (<c>Left, Top, Right, Bottom</c>) in logical pixels.</summary>
    protected virtual (float Left, float Top, float Right, float Bottom) GetPlotPadding()
        => ShowAxes ? (42f, 16f, 16f, 18f) : (8f, 8f, 8f, 8f);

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
                    .Ref(_stageRef)
                    .StyleWhen(s =>
                    {
                        var t = ChartToken;
                        s.FlexColumn()
                         .Width(Width)
                         .Height(Height)
                         .Background(t.PlotBackgroundColor)
                         .BorderRadius(MathF.Max(2f, t.BorderRadius - 2f));
                    })
                    .Children(stage =>
                    {
                        stage.Component(() => new ChartVectorSurface(this));
                        stage.If(
                            () => ShowTooltip && ActiveTooltip.Value is not null,
                            () => Ui.Div("wow-chart-tooltip")
                                .Ref(OnTooltipMounted)
                                .Boundary(NodeBoundaryFlags.IgnoreHitTest)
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
                        stage.Component(() => new ChartOverlaySurface(this));
                    });

                c.If(
                    () => ShowAxes && _xAxisLabelsSig.Value.Length > 0,
                    () => Ui.Div("wow-chart-axis-strip")
                        .StyleWhen(s =>
                        {
                            var plot = _plotBoundsSig.Value;
                            var rightPad = MathF.Max(0f, Width - plot.Right);
                            s.FlexRow()
                             .Width(Width)
                             .AlignCenter()
                             .Padding(new CssEdgeInsets(CssLength.Zero, CssLength.Px(rightPad), CssLength.Zero, CssLength.Px(plot.Left)));
                        })
                        .Child(Ui.Dynamic(() => BuildAxisStrip())));

                c.If(
                    () => !_suppressSummarySig.Value && !string.IsNullOrEmpty(_summaryTextSig.Value),
                    () => Ui.Text(() => _summaryTextSig.Value)
                        .Class("wow-chart-summary")
                        .StyleWhen(s =>
                        {
                            var t = ChartToken;
                            s.Color(t.LabelColor).FontSize(t.Alias.FontSizeSM);
                        }));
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
                var labelText = labels[i];
                b.Div("wow-chart-axis-slot", slot =>
                {
                    slot.Text(labelText)
                        .Class("wow-chart-axis-label")
                        .Style(s => s.Color(token.LabelColor).FontSize(10.5f));
                })
                .Style(s => s.FlexRow().JustifyCenter().AlignCenter().FlexGrow(1f));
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

    internal void AttachCanvas(NodeArena arena, NodeId node)
    {
        _canvasArena = arena;
        CanvasNode = node;
    }

    internal void DetachCanvas(NodeId node)
    {
        if (CanvasNode == node)
        {
            CanvasNode = NodeId.None;
            _canvasArena = null;
            _tooltipNode = NodeId.None;
        }
    }

    private void OnTooltipMounted(NodeId tipNode)
    {
        _tooltipNode = tipNode;
        var arena = _canvasArena;
        if (arena is null || tipNode.IsNone || !arena.IsAlive(tipNode))
        {
            return;
        }

        // Apply out-of-flow absolute positioning synchronously on mount so .wow-chart-tooltip
        // never participates transiently in .wow-chart-stage flex layout.
        ApplyTooltipPlacement(arena, tipNode, ReactiveScheduler.RunUntracked(() => ActiveTooltip.Value));
    }

    internal void ApplyTooltipPlacement(NodeArena arena, NodeId tipNode, ChartTooltipInfo? tip)
    {
        if (tipNode.IsNone || !arena.IsAlive(tipNode))
        {
            return;
        }

        ref var tipExt = ref LayoutStyleTable.Edit(arena, tipNode);
        tipExt.Position = PositionType.Absolute;
        tipExt.SetZIndex(20);

        if (tip is not null)
        {
            var canvasW = MathF.Max(1f, ReactiveScheduler.RunUntracked(() => Width));
            var canvasH = MathF.Max(1f, ReactiveScheduler.RunUntracked(() => Height));
            const float estTipW = 148f;
            const float estTipH = 28f;
            var left = tip.AnchorX + 10f;
            if (left + estTipW > canvasW - 4f)
            {
                left = tip.AnchorX - estTipW - 10f;
            }
            left = Math.Clamp(left, 4f, MathF.Max(4f, canvasW - estTipW - 4f));
            var top = Math.Clamp(tip.AnchorY - estTipH - 8f, 4f, MathF.Max(4f, canvasH - estTipH - 4f));
            var maxLeftPct = Math.Clamp((canvasW - MathF.Min(estTipW, canvasW * 0.7f) - 4f) / canvasW * 100f, 1f, 84f);

            tipExt.InsetLeft = LayoutLength.Percent(Math.Clamp(left / canvasW * 100f, 1f, maxLeftPct));
            tipExt.InsetTop = LayoutLength.Percent(Math.Clamp(top / canvasH * 100f, 2f, 82f));
        }

        arena.MarkDirty(tipNode, DirtyFlags.Layout | DirtyFlags.Paint);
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
            owner.AttachCanvas(arena, node);

            // Register cleanup BEFORE ReactiveEffect so LIFO teardown disposes effect first, then clears VectorPathTable.
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(node))
                {
                    VectorPathTable.TryGetFor(arena)?.Clear(arena, node);
                }

                owner.DetachCanvas(node);
            }));

            // Subscribe to ambient ChartConfigContext (if hosted via UseAntDesignCharts) before building geometry
            // so initial and updated host themes automatically repaint chart chrome and GPU vector paths.
            if (ChartConfigContext.TryGetForNode(arena, node) is { } ambientChart)
            {
                var chartScheduler = ambientChart.ThemeSignal switch
                {
                    Signal<ResolvedTheme> sig => sig.Scheduler,
                    Computed<ResolvedTheme> comp => comp.Scheduler,
                    _ => scheduler
                };
                var patchScheduler = ambientChart.TokenPatchSignal switch
                {
                    Signal<ChartThemeTokenPatch> pSig => pSig.Scheduler,
                    Computed<ChartThemeTokenPatch> pComp => pComp.Scheduler,
                    _ => null
                };
                if (!ReferenceEquals(chartScheduler, scheduler))
                {
                    var initTheme = ambientChart.CurrentTheme;
                    var initPatch = ambientChart.TokenPatch;
                    owner.SyncAmbientTheme(in initTheme, in initPatch);
                }
                if (chartScheduler.CheckAccess())
                {
                    disposables.Add(new ReactiveEffect(() =>
                    {
                        var nextTheme = ambientChart.ThemeSignal.Value;
                        var nextPatch = ReferenceEquals(patchScheduler, chartScheduler)
                            ? ambientChart.TokenPatchSignal.Value
                            : ambientChart.TokenPatch;
                        if (ReferenceEquals(chartScheduler, scheduler))
                        {
                            _ = ReactiveScheduler.RunUntracked(() =>
                            {
                                owner.SyncAmbientTheme(in nextTheme, in nextPatch);
                                return (byte)0;
                            });
                        }
                        else
                        {
                            scheduler.PostToFrame(() =>
                            {
                                using var scope = scheduler.EnterScope();
                                if (!arena.IsAlive(node)) return;
                                _ = ReactiveScheduler.RunUntracked(() =>
                                {
                                    owner.SyncAmbientTheme(in nextTheme, in nextPatch);
                                    return (byte)0;
                                });
                            });
                        }
                    }, chartScheduler));
                }
            }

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

            var pressedPointerId = -1;

            arena.AddEventListener(node, EventKind.PointerDown, e =>
            {
                pressedPointerId = e.PointerId;
            });

            arena.AddEventListener(node, EventKind.PointerMove, e =>
            {
                // Ignore PointerMove while a pointer is pressed/dragging (e.g. touch scroll gesture)
                // so scrolling over charts does not spuriously mount/reposition tooltips or trigger layout passes;
                // desktop mouse hover (no PointerDown) and tap/click inspection remain unaffected.
                if (pressedPointerId >= 0 && e.PointerId == pressedPointerId)
                {
                    return;
                }

                var (lx, ly) = ToLocalCoords(arena, node, owner.Width, owner.Height, e.PointerX, e.PointerY);
                owner.HandlePointerMove(lx, ly);
            });

            arena.AddEventListener(node, EventKind.PointerUp, e =>
            {
                if (e.PointerId == pressedPointerId)
                {
                    pressedPointerId = -1;
                }
            });

            arena.AddEventListener(node, EventKind.PointerCancel, e =>
            {
                if (e.PointerId == pressedPointerId)
                {
                    pressedPointerId = -1;
                }
                owner.HandlePointerLeave();
            });

            arena.AddEventListener(node, EventKind.Scroll, _ =>
            {
                if (owner.ActiveTooltip.Peek() is not null)
                {
                    owner.HandlePointerLeave();
                }
            });

            arena.AddEventListener(node, EventKind.PointerLeave, _ =>
            {
                owner.HandlePointerLeave();
            });

            arena.AddEventListener(node, EventKind.Click, e =>
            {
                var (lx, ly) = ToLocalCoords(arena, node, owner.Width, owner.Height, e.PointerX, e.PointerY);
                owner.HandleCanvasClick(lx, ly);
            });

            arena.AddEventListener(node, EventKind.PinchZoom, e =>
            {
                if (!owner.EnablePinchZoom)
                {
                    return;
                }

                _ = owner.ApplyPinchZoom(e.ScaleDelta);
                e.PreventDefault();
            });

            arena.AddEventListener(node, EventKind.DoubleClick, _ =>
            {
                if (owner.EnablePinchZoom && owner.ZoomScale.Peek() > 1.01f)
                {
                    owner.ResetZoom();
                }
            });

            return node;
        }

        private static (float X, float Y) ToLocalCoords(
            NodeArena arena,
            NodeId node,
            float canvasWidth,
            float canvasHeight,
            float pointerX,
            float pointerY)
        {
            if (arena.IsAlive(node))
            {
                var vpBorder = OverlayPositioner.ComputeNodeViewportRect(arena, node);
                var model = arena.GetBoxModel(node);
                var vpContentX = vpBorder.X + (model.ContentBox.X - model.BorderBox.X);
                var vpContentY = vpBorder.Y + (model.ContentBox.Y - model.BorderBox.Y);
                var vpContentW = model.ContentBox.Width > 0f ? model.ContentBox.Width : vpBorder.Width;
                var vpContentH = model.ContentBox.Height > 0f ? model.ContentBox.Height : vpBorder.Height;
                if (vpContentW > 0f && vpContentH > 0f)
                {
                    var localX = (pointerX - vpContentX) * (MathF.Max(1f, canvasWidth) / vpContentW);
                    var localY = (pointerY - vpContentY) * (MathF.Max(1f, canvasHeight) / vpContentH);
                    return (localX, localY);
                }
            }

            return (pointerX, pointerY);
        }
    }

    /// <summary>
    /// Internal non-hit-testing overlay surface inside <c>.wow-chart-stage</c> that configures
    /// relative positioning on the stage, renders Y-axis tick labels and positioned
    /// <see cref="ChartTextAnnotation"/>s, and anchors the floating <c>.wow-chart-tooltip</c> card.
    /// </summary>
    private sealed class ChartOverlaySurface(ChartCanvasBase owner) : WowComponent
    {
        private NodeArena? _mountedArena;

        protected override void OnMounted()
        {
            base.OnMounted();
            if (_mountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
            {
                var stage = arena.GetTopology(RootNode).Parent;
                if (!stage.IsNone && arena.IsAlive(stage))
                {
                    LayoutStyleTable.Edit(arena, stage).Position = PositionType.Relative;
                }
            }
        }

        protected override void OnUnmounting()
        {
            _mountedArena = null;
            base.OnUnmounting();
        }

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var arena = ctx.Arena;
            _mountedArena = arena;
            var scheduler = ReactiveScheduler.Current;
            var overlayRoot = ctx.CreateElement(ElementTag.Div, "chart-text-overlay");
            arena.SetBoundaries(overlayRoot, NodeBoundaryFlags.IgnoreHitTest);

            ref var ovExt = ref LayoutStyleTable.Edit(arena, overlayRoot);
            ovExt.Position = PositionType.Absolute;
            ovExt.SetInset(LayoutLength.Px(0f));
            ovExt.SetOverflow(OverflowMode.Hidden);
            ovExt.SetZIndex(10);

            var stageNode = owner._stageRef.Current;
            if (!stageNode.IsNone && arena.IsAlive(stageNode))
            {
                LayoutStyleTable.Edit(arena, stageNode).Position = PositionType.Relative;
            }

            // Effect 1: Rebuild Y-axis labels and canvas text annotations whenever chart geometry updates
            disposables.Add(new ReactiveEffect(() =>
            {
                if (!arena.IsAlive(overlayRoot))
                {
                    return;
                }

                // Destroy previous children cleanly before mounting updated labels
                var child = arena.GetTopology(overlayRoot).FirstChild;
                while (!child.IsNone)
                {
                    var next = arena.GetTopology(child).NextSibling;
                    arena.DestroySubtree(child);
                    child = next;
                }

                var stageNow = owner._stageRef.Current;
                if (stageNow.IsNone || !arena.IsAlive(stageNow))
                {
                    stageNow = arena.GetTopology(overlayRoot).Parent;
                }
                if (!stageNow.IsNone && arena.IsAlive(stageNow))
                {
                    LayoutStyleTable.Edit(arena, stageNow).Position = PositionType.Relative;
                }

                var token = owner.ChartToken;
                var plot = owner._plotBoundsSig.Value;
                var showAxes = owner.ShowAxes;
                var yLabels = owner._yAxisLabelsSig.Value;
                var yCategorical = owner._yAxisIsCategoricalSig.Value;
                var annotations = owner._textAnnotationsSig.Value;
                var canvasW = MathF.Max(1f, owner.Width);
                var canvasH = MathF.Max(1f, owner.Height);

                // 1. Render Y-axis tick/category labels aligned to plot gridlines/bands in viewBox-proportional % coords
                if (showAxes && yLabels.Length > 0 && plot.Left >= 18f)
                {
                    var yColPct = Math.Clamp((plot.Left - 5f) / canvasW * 100f, 4f, 45f);
                    var yCount = yLabels.Length;
                    for (var i = 0; i < yCount; i++)
                    {
                        float centerY;
                        if (yCategorical)
                        {
                            centerY = plot.Top + (((i + 0.5f) / yCount) * plot.Height);
                        }
                        else
                        {
                            var frac = yCount > 1 ? i / (float)(yCount - 1) : 0.5f;
                            centerY = plot.Bottom - (frac * plot.Height);
                        }

                        var topPct = Math.Clamp(centerY / canvasH * 100f, 0f, 100f);
                        var slotNode = arena.CreateNode(ElementTag.Div, "chart-y-tick");
                        arena.SetBoundaries(slotNode, NodeBoundaryFlags.IgnoreHitTest);
                        ref var sExt = ref LayoutStyleTable.Edit(arena, slotNode);
                        sExt.Position = PositionType.Absolute;
                        sExt.InsetLeft = LayoutLength.Px(2f);
                        sExt.InsetTop = LayoutLength.Percent(topPct);
                        sExt.Width = LayoutLength.Percent(yColPct);
                        sExt.HasJustifyContent = true;
                        sExt.JustifyContent = JustifyContent.End;
                        sExt.HasAlignItems = true;
                        sExt.AlignItems = AlignItems.Center;
                        sExt.SetOverflow(OverflowMode.Hidden);
                        StyleResolver.SetInlineStyle(arena, slotNode, new StyleDeclaration
                        {
                            IsFlexRow = true,
                            Height = 14f,
                            Margin = new EdgeInsets(-7f, 0f, 0f, 0f)
                        });
                        arena.AppendChild(overlayRoot, slotNode);

                        var txtNode = arena.CreateNode(ElementTag.Text, "chart-y-tick-text");
                        arena.SetBoundaries(txtNode, NodeBoundaryFlags.IgnoreHitTest);
                        arena.SetText(txtNode, yLabels[i]);
                        StyleResolver.SetInlineStyle(arena, txtNode, new StyleDeclaration
                        {
                            FontSize = 10f,
                            Color = token.LabelColor
                        });
                        arena.AppendChild(slotNode, txtNode);
                    }
                }

                // 2. Render positioned canvas text annotations using viewBox-proportional % coordinates
                // so overlaid labels track DrawPath viewBox scaling accurately under any container height/width.
                for (var i = 0; i < annotations.Length; i++)
                {
                    var ann = annotations[i];
                    var boxH = ann.BoxHeight > 0f ? ann.BoxHeight : MathF.Max(14f, ann.FontSize * 1.35f);
                    var estW = ann.MaxWidth > 0f
                        ? ann.MaxWidth
                        : MathF.Min(canvasW, MathF.Max(20f, (ann.Text.Length * ann.FontSize * 0.62f) + 8f));
                    var leftX = ann.Align switch
                    {
                        ChartTextAlign.Left => ann.X,
                        ChartTextAlign.Right => ann.X - estW,
                        _ => ann.X - (estW * 0.5f)
                    };
                    var leftPct = Math.Clamp(leftX / canvasW * 100f, 0f, 100f);
                    var widthPct = Math.Clamp(estW / canvasW * 100f, 1f, 100f - leftPct);
                    var centerYPct = Math.Clamp(ann.Y / canvasH * 100f, 0f, 100f);

                    var wrap = arena.CreateNode(ElementTag.Div, "chart-ann");
                    arena.SetBoundaries(wrap, NodeBoundaryFlags.IgnoreHitTest);
                    ref var wExt = ref LayoutStyleTable.Edit(arena, wrap);
                    wExt.Position = PositionType.Absolute;
                    wExt.InsetLeft = LayoutLength.Percent(leftPct);
                    wExt.InsetTop = LayoutLength.Percent(centerYPct);
                    wExt.Width = LayoutLength.Percent(widthPct);
                    wExt.HasJustifyContent = true;
                    wExt.JustifyContent = ann.Align switch
                    {
                        ChartTextAlign.Left => JustifyContent.Start,
                        ChartTextAlign.Right => JustifyContent.End,
                        _ => JustifyContent.Center
                    };
                    wExt.HasAlignItems = true;
                    wExt.AlignItems = AlignItems.Center;
                    wExt.SetOverflow(OverflowMode.Hidden);
                    StyleResolver.SetInlineStyle(arena, wrap, new StyleDeclaration
                    {
                        IsFlexRow = true,
                        Height = boxH,
                        Margin = new EdgeInsets(-boxH * 0.5f, 0f, 0f, 0f)
                    });
                    arena.AppendChild(overlayRoot, wrap);

                    var txt = arena.CreateNode(ElementTag.Text, "chart-ann-text");
                    arena.SetBoundaries(txt, NodeBoundaryFlags.IgnoreHitTest);
                    arena.SetText(txt, ann.Text);
                    StyleResolver.SetInlineStyle(arena, txt, new StyleDeclaration
                    {
                        FontSize = ann.FontSize,
                        FontWeight = ann.FontWeight,
                        Color = ann.Color
                    });
                    arena.AppendChild(wrap, txt);
                }

                StyleResolver.ResolveTree(arena, overlayRoot);
                arena.MarkDirty(overlayRoot, DirtyFlags.Layout | DirtyFlags.Paint);
            }, scheduler));

            // Effect 2: Anchor floating .wow-chart-tooltip inside .wow-chart-stage near hovered point
            disposables.Add(new ReactiveEffect(() =>
            {
                var tip = owner.ActiveTooltip.Value;
                var show = owner.ShowTooltip;
                _ = owner.Width;
                _ = owner.Height;
                if (!show || tip is null) return;

                var tipNode = owner._tooltipNode;
                if (tipNode.IsNone || !arena.IsAlive(tipNode)) return;

                owner.ApplyTooltipPlacement(arena, tipNode, tip);
            }, scheduler));

            return overlayRoot;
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

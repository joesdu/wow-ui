using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// GitHub-style calendar/grid intensity heatmap (<c>ArcActivityHeatmap.wowui</c> + <c>ArcActivityHeatmap.wowui.cs</c>)
/// batching cells into 5 perceptual OKLab intensity layers via <see cref="VectorPathTable"/>.
/// </summary>
public partial class ArcActivityHeatmap
{
    private readonly ArcScopedState<int> _hoveredCell = new(-1);
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private readonly ArcChartHoverTooltipHost _tooltip = new();
    private NodeId _canvasNode = NodeId.None;
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Hovered linear cell index (<c>col * EffectiveRows + row</c>), or <c>-1</c>.</summary>
    public int HoveredCellIndex => _hoveredCell.Value;

    /// <summary>Active floating hover tooltip payload, or <see langword="null"/> when hidden.</summary>
    public ArcChartTooltipInfo? HoveredTooltip => _tooltip.Current;

    private float ResolvedWidth => ArcChartVectorHelper.SanitizeDimension(WidthPx, 280f, 32f);
    private float ResolvedHeight => ArcChartVectorHelper.SanitizeDimension(HeightPx, 132f, 24f);
    private int EffectiveColumns => Math.Clamp(Columns, 1, 64);
    private int EffectiveRows => Math.Clamp(Rows, 1, 32);

    private string ActiveCellSummary
    {
        get
        {
            var data = Cells;
            if (data is null || data.Count == 0) return "0 active";
            var active = 0;
            var limit = Math.Min(data.Count, EffectiveColumns * EffectiveRows);
            for (var i = 0; i < limit; i++)
            {
                if (ArcChartVectorHelper.Sanitize(data[i]) > 0.0) active++;
            }
            return string.Format(CultureInfo.InvariantCulture, "{0} active", active);
        }
    }

    internal IReadOnlyList<ArcChartLegendItem> ScaleSwatches
    {
        get
        {
            _ = _themeRevision.Value;
            var token = ResolveCurrentChartToken();
            var palette = BuildIntensityRamp(in token);
            var swatches = new ArcChartLegendItem[palette.Length];
            for (var i = 0; i < palette.Length; i++)
            {
                swatches[i] = new ArcChartLegendItem(i, string.Empty, string.Empty, palette[i], false);
            }
            return swatches;
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _hoveredCell.Attach(ref disposables);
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
            _ = Cells;
            _ = Columns;
            _ = Rows;
            _ = WidthPx;
            _ = HeightPx;
            _ = _hoveredCell.Value;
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
        var name = string.IsNullOrWhiteSpace(Title) ? "Activity heatmap" : Title;
        var value = string.Format(
            CultureInfo.InvariantCulture,
            "{0}x{1} grid, {2}",
            EffectiveColumns,
            EffectiveRows,
            ActiveCellSummary);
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

    private static ColorRgba[] BuildIntensityRamp(in ArcChartToken token)
    {
        var empty = token.IsDark ? token.SurfaceMuted : token.BorderSubtle;
        var low = ArcOklch.MixOklab(empty, token.Series1, 0.32);
        var mid = ArcOklch.MixOklab(empty, token.Series1, 0.58);
        var high = token.Series1;
        var peak = token.AccentStrong;
        return [empty, low, mid, high, peak];
    }

    private void HandleCanvasPointerMove(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            HandleCanvasPointerLeave();
            return;
        }
        if (!ArcChartHoverTooltipHost.TryGetCanvasLocalPoint(arena, _canvasNode, ResolvedWidth, ResolvedHeight, evt, out var lx, out var ly))
        {
            HandleCanvasPointerLeave();
            return;
        }

        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var cols = EffectiveColumns;
        var rows = EffectiveRows;
        var token = ResolveCurrentChartToken();
        var gap = token.IsCompact ? 2.5f : 3.5f;
        var cellSize = MathF.Min(MathF.Max(2f, (w - gap * (cols - 1)) / cols), MathF.Max(2f, (h - gap * (rows - 1)) / rows));
        var step = cellSize + gap;
        var gridW = cols * cellSize + (cols - 1) * gap;
        var gridH = rows * cellSize + (rows - 1) * gap;
        var originX = (w - gridW) * 0.5f;
        var originY = (h - gridH) * 0.5f;

        var relX = lx - originX;
        var relY = ly - originY;
        if (relX < 0f || relY < 0f || relX > gridW || relY > gridH)
        {
            HandleCanvasPointerLeave();
            return;
        }

        var col = (int)(relX / step);
        var row = (int)(relY / step);
        if (col < 0 || col >= cols || row < 0 || row >= rows || (relX - col * step) > cellSize || (relY - row * step) > cellSize)
        {
            HandleCanvasPointerLeave();
            return;
        }

        var idx = col * rows + row;
        if (_hoveredCell.Peek() != idx)
        {
            _hoveredCell.Value = idx;
        }

        var data = Cells;
        var maxVal = 0.0;
        var totalSlots = cols * rows;
        if (data is not null)
        {
            var limit = Math.Min(data.Count, totalSlots);
            for (var i = 0; i < limit; i++)
            {
                var v = Math.Max(0.0, ArcChartVectorHelper.Sanitize(data[i]));
                if (v > maxVal) maxVal = v;
            }
        }
        var val = data is not null && idx < data.Count ? Math.Max(0.0, ArcChartVectorHelper.Sanitize(data[idx])) : 0.0;
        var level = (val <= 1e-9 || maxVal <= 1e-9) ? 0 : (val / maxVal) switch { <= 0.25 => 1, <= 0.50 => 2, <= 0.75 => 3, _ => 4 };
        var ramp = BuildIntensityRamp(in token);
        var info = new ArcChartTooltipInfo(
            Title: string.Format(CultureInfo.InvariantCulture, "Col {0}, Row {1}", col + 1, row + 1),
            Subtitle: !string.IsNullOrWhiteSpace(Title) ? Title : "Activity",
            Items: [new ArcChartTooltipItem($"Level {level}", ArcChartVectorHelper.FormatCompact(val), ramp[level])],
            ViewportX: evt.PointerX,
            ViewportY: evt.PointerY);
        _tooltip.Show(arena, RootNode, in token, info);
    }

    private void HandleCanvasPointerLeave()
    {
        if (_hoveredCell.Peek() != -1)
        {
            _hoveredCell.Value = -1;
        }
        _tooltip.Hide();
    }

    private void SyncVector(NodeArena arena)
    {
        if (_canvasNode.IsNone || !arena.IsAlive(_canvasNode)) return;

        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var cols = EffectiveColumns;
        var rows = EffectiveRows;
        var token = ResolveCurrentChartToken();
        var ramp = BuildIntensityRamp(in token);

        var gap = token.IsCompact ? 2.5f : 3.5f;
        var cellW = MathF.Max(2f, (w - gap * (cols - 1)) / cols);
        var cellH = MathF.Max(2f, (h - gap * (rows - 1)) / rows);
        var cellSize = MathF.Min(cellW, cellH);
        var gridW = cols * cellSize + (cols - 1) * gap;
        var gridH = rows * cellSize + (rows - 1) * gap;
        var originX = (w - gridW) * 0.5f;
        var originY = (h - gridH) * 0.5f;
        var radius = MathF.Min(token.RadiusXS, cellSize * 0.28f);

        var data = Cells;
        var maxVal = 0.0;
        var totalSlots = cols * rows;
        if (data is not null)
        {
            var limit = Math.Min(data.Count, totalSlots);
            for (var i = 0; i < limit; i++)
            {
                var v = Math.Max(0.0, ArcChartVectorHelper.Sanitize(data[i]));
                if (v > maxVal) maxVal = v;
            }
        }

        var builders = new VectorPathBuilder[5];
        for (var b = 0; b < 5; b++)
        {
            builders[b] = new VectorPathBuilder(Math.Max(16, totalSlots / 2));
        }

        for (var col = 0; col < cols; col++)
        {
            for (var row = 0; row < rows; row++)
            {
                var idx = col * rows + row;
                var val = data is not null && idx < data.Count
                    ? Math.Max(0.0, ArcChartVectorHelper.Sanitize(data[idx]))
                    : 0.0;

                int level;
                if (val <= 1e-9 || maxVal <= 1e-9)
                {
                    level = 0;
                }
                else
                {
                    var norm = val / maxVal;
                    level = norm switch
                    {
                        <= 0.25 => 1,
                        <= 0.50 => 2,
                        <= 0.75 => 3,
                        _ => 4
                    };
                }

                var cx = originX + col * (cellSize + gap);
                var cy = originY + row * (cellSize + gap);
                ArcChartVectorHelper.AppendRoundedRect(builders[level], cx, cy, cellSize, cellSize, radius);
            }
        }

        var layers = new List<VectorPathLayer>(5);
        for (var b = 0; b < 5; b++)
        {
            var path = builders[b].Build();
            if (path.VerbCount > 0)
            {
                layers.Add(ArcChartVectorHelper.CreateFillLayer(
                    path,
                    w,
                    h,
                    ramp[b],
                    strokeColor: b == 0 ? token.Border : null,
                    strokeWidth: b == 0 ? 0.5f : 0f));
            }
        }

        var hovered = _hoveredCell.Value;
        if (hovered >= 0 && hovered < totalSlots)
        {
            var hCol = hovered / rows;
            var hRow = hovered % rows;
            var hx = originX + hCol * (cellSize + gap);
            var hy = originY + hRow * (cellSize + gap);
            var hiBuilder = new VectorPathBuilder(12);
            ArcChartVectorHelper.AppendRoundedRect(hiBuilder, hx, hy, cellSize, cellSize, radius);
            layers.Add(ArcChartVectorHelper.CreateStrokeLayer(hiBuilder.Build(), w, h, token.Foreground, 1.5f));
        }

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}

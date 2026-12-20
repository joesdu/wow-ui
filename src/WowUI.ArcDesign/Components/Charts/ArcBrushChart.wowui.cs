using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Interactive overview chart with a draggable brush range window (<c>ArcBrushChart.wowui</c> + <c>ArcBrushChart.wowui.cs</c>)
/// rendered via <see cref="VectorPathTable"/> with left/right resize handles and window panning.
/// </summary>
public partial class ArcBrushChart
{
    private enum BrushDragMode : byte
    {
        None = 0,
        ResizeStart = 1,
        ResizeEnd = 2,
        PanWindow = 3
    }

    private const float PadX = 8f;
    private const float PadY = 8f;
    private const double MinWindowSpan = 0.04;

    private readonly ArcScopedState<(double Start, double End)> _selection = new((0.2, 0.8));
    private readonly ArcScopedState<int> _hoveredIndex = new(-1);
    private readonly ArcChartHoverTooltipHost _tooltip = new();
    private NodeId _canvasNode = NodeId.None;
    private double _lastExternalStart = 0.2;
    private double _lastExternalEnd = 0.8;
    private BrushDragMode _dragMode;
    private double _panAnchorRatio;
    private double _panStartOffset;
    private double _panSpan;
    private int _capturedPointerId = -1;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Active normalized brush selection window in <c>[0, 1]</c>.</summary>
    public (double Start, double End) ActiveSelection => _selection.Value;

    /// <summary>Currently hovered sample index, or <c>-1</c>.</summary>
    public int HoveredIndex => _hoveredIndex.Value;

    /// <summary>Active floating hover tooltip payload, or <see langword="null"/> when hidden.</summary>
    public ArcChartTooltipInfo? HoveredTooltip => _tooltip.Current;

    private float ResolvedWidth => ArcChartVectorHelper.SanitizeDimension(WidthPx, 320f, 64f);
    private float ResolvedHeight => ArcChartVectorHelper.SanitizeDimension(HeightPx, 96f, 36f);

    private string RangeSummary
    {
        get
        {
            var (s, e) = _selection.Value;
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0:0}% – {1:0}%",
                s * 100.0,
                e * 100.0);
        }
    }

    /// <summary>Updates the active brush selection window and fires <see cref="OnSelectionChange"/>.</summary>
    public void SetSelection(double start, double end)
    {
        var normalized = NormalizeRange(start, end);
        var prev = _selection.Peek();
        _selection.Value = normalized;
        if (Math.Abs(normalized.Start - prev.Start) > 1e-6 || Math.Abs(normalized.End - prev.End) > 1e-6)
        {
            OnSelectionChange?.Invoke(normalized.Start, normalized.End);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastExternalStart = SelectionStart;
        _lastExternalEnd = SelectionEnd;
        _selection.Value = NormalizeRange(SelectionStart, SelectionEnd);
        _selection.Attach(ref disposables);
        _hoveredIndex.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var pathNode = _canvasNode;
        var scheduler = ReactiveScheduler.Current;

        if (!pathNode.IsNone && arena.IsAlive(pathNode))
        {
            void OnLostCapture(RoutedEvent _)
            {
                _dragMode = BrushDragMode.None;
                _capturedPointerId = -1;
            }
            arena.AddEventListener(pathNode, EventKind.LostPointerCapture, OnLostCapture);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(pathNode))
                {
                    arena.RemoveEventListener(pathNode, EventKind.LostPointerCapture, OnLostCapture);
                }
            }));
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            var extS = SelectionStart;
            var extE = SelectionEnd;
            if (Math.Abs(extS - _lastExternalStart) > 1e-6 || Math.Abs(extE - _lastExternalEnd) > 1e-6)
            {
                _lastExternalStart = extS;
                _lastExternalEnd = extE;
                _selection.Value = NormalizeRange(extS, extE);
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Values;
            _ = WidthPx;
            _ = HeightPx;
            _ = _selection.Value;
            _ = _hoveredIndex.Value;
            SyncVector(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncVector(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            _tooltip.Dispose();
            _dragMode = BrushDragMode.None;
            _capturedPointerId = -1;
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
        SyncVector(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Brush chart", value: RangeSummary);
    }

    private ArcChartToken ResolveCurrentChartToken()
    {
        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        return ArcChartToken.FromTheme(in theme, cfg, out _);
    }

    private static (double Start, double End) NormalizeRange(double rawStart, double rawEnd)
    {
        var a = Math.Clamp(ArcChartVectorHelper.Sanitize(rawStart), 0.0, 1.0);
        var b = Math.Clamp(ArcChartVectorHelper.Sanitize(rawEnd), 0.0, 1.0);
        if (a > b) (a, b) = (b, a);
        if (b - a < MinWindowSpan)
        {
            b = Math.Min(1.0, a + MinWindowSpan);
            a = Math.Max(0.0, b - MinWindowSpan);
        }
        return (a, b);
    }

    private double PointerToRatio(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || _canvasNode.IsNone || !arena.IsAlive(_canvasNode))
        {
            return 0.0;
        }

        var box = OverlayPositioner.ComputeNodeViewportRect(arena, _canvasNode);
        var width = box.Width > 1f ? box.Width : ResolvedWidth;
        var plotW = MathF.Max(8f, width - PadX * 2f);
        var localX = evt.PointerX - box.X - PadX;
        return Math.Clamp(localX / plotW, 0.0, 1.0);
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        var ratio = PointerToRatio(evt);
        var (s, e) = _selection.Peek();
        const double handleTolerance = 0.05;

        var distStart = Math.Abs(ratio - s);
        var distEnd = Math.Abs(ratio - e);
        if (distStart <= handleTolerance && distStart <= distEnd)
        {
            _dragMode = BrushDragMode.ResizeStart;
        }
        else if (distEnd <= handleTolerance)
        {
            _dragMode = BrushDragMode.ResizeEnd;
        }
        else if (ratio > s && ratio < e)
        {
            _dragMode = BrushDragMode.PanWindow;
            _panAnchorRatio = ratio;
            _panStartOffset = s;
            _panSpan = e - s;
        }
        else
        {
            var span = Math.Max(MinWindowSpan, e - s);
            var nextStart = Math.Clamp(ratio - span * 0.5, 0.0, 1.0 - span);
            SetSelection(nextStart, nextStart + span);
            _dragMode = BrushDragMode.PanWindow;
            _panAnchorRatio = ratio;
            _panStartOffset = nextStart;
            _panSpan = span;
        }

        if (MountedArena is { } arena && !_canvasNode.IsNone && arena.IsAlive(_canvasNode))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(_canvasNode, evt.PointerId);
        }
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        var ratio = PointerToRatio(evt);
        if (_dragMode != BrushDragMode.None)
        {
            var (s, e) = _selection.Peek();
            switch (_dragMode)
            {
                case BrushDragMode.ResizeStart:
                    SetSelection(Math.Min(ratio, e - MinWindowSpan), e);
                    break;
                case BrushDragMode.ResizeEnd:
                    SetSelection(s, Math.Max(ratio, s + MinWindowSpan));
                    break;
                case BrushDragMode.PanWindow:
                    var delta = ratio - _panAnchorRatio;
                    var nextStart = Math.Clamp(_panStartOffset + delta, 0.0, 1.0 - _panSpan);
                    SetSelection(nextStart, nextStart + _panSpan);
                    break;
            }
        }

        UpdateHoverTooltip(evt, ratio);
    }

    private void UpdateHoverTooltip(RoutedEvent evt, double ratio)
    {
        var vals = Values;
        if (vals is null || vals.Count == 0 || MountedArena is not { } arena || RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            HandlePointerLeave();
            return;
        }

        var idx = vals.Count == 1 ? 0 : (int)Math.Round(Math.Clamp(ratio, 0.0, 1.0) * (vals.Count - 1));
        if (_hoveredIndex.Peek() != idx)
        {
            _hoveredIndex.Value = idx;
        }
        var token = ResolveCurrentChartToken();
        var v = ArcChartVectorHelper.Sanitize(vals[idx]);
        var info = new ArcChartTooltipInfo(
            Title: string.Format(CultureInfo.InvariantCulture, "Sample #{0}", idx + 1),
            Subtitle: $"Window {RangeSummary}",
            Items: [new ArcChartTooltipItem("Value", ArcChartVectorHelper.FormatCompact(v), token.Series1)],
            ViewportX: evt.PointerX,
            ViewportY: evt.PointerY);
        _tooltip.Show(arena, RootNode, in token, info);
    }

    private void HandlePointerLeave()
    {
        if (_hoveredIndex.Peek() != -1)
        {
            _hoveredIndex.Value = -1;
        }
        _tooltip.Hide();
    }

    private void HandlePointerUp(RoutedEvent evt)
    {
        if (_capturedPointerId >= 0 && evt.PointerId == _capturedPointerId && MountedArena is { } arena && !_canvasNode.IsNone && arena.IsAlive(_canvasNode))
        {
            arena.ReleasePointerCapture(_canvasNode, _capturedPointerId);
            _capturedPointerId = -1;
        }
        _dragMode = BrushDragMode.None;
    }

    private void SyncVector(NodeArena arena)
    {
        if (_canvasNode.IsNone || !arena.IsAlive(_canvasNode)) return;

        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var token = ResolveCurrentChartToken();
        var plotX = PadX;
        var plotY = PadY;
        var plotW = MathF.Max(12f, w - PadX * 2f);
        var plotH = MathF.Max(12f, h - PadY * 2f);
        var bottomY = plotY + plotH;

        var layers = new List<VectorPathLayer>(8);

        // Backdrop surface
        var bgBuilder = new VectorPathBuilder(12);
        ArcChartVectorHelper.AppendRoundedRect(bgBuilder, plotX, plotY, plotW, plotH, token.RadiusSM);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(bgBuilder.Build(), w, h, token.SurfaceMuted, token.BorderSubtle, 1f));

        // Overview sparkline / area series
        var vals = Values;
        if (vals is not null && vals.Count > 0)
        {
            var minVal = double.PositiveInfinity;
            var maxVal = double.NegativeInfinity;
            for (var i = 0; i < vals.Count; i++)
            {
                var v = ArcChartVectorHelper.Sanitize(vals[i]);
                if (v < minVal) minVal = v;
                if (v > maxVal) maxVal = v;
            }
            var span = maxVal - minVal;
            if (span <= 1e-9)
            {
                minVal -= 1.0;
                span = 2.0;
            }

            var pts = new (float X, float Y)[vals.Count];
            for (var i = 0; i < vals.Count; i++)
            {
                var tx = vals.Count == 1 ? 0.5f : i / (float)(vals.Count - 1);
                var ty = (float)((ArcChartVectorHelper.Sanitize(vals[i]) - minVal) / span);
                pts[i] = (plotX + tx * plotW, bottomY - 4f - ty * (plotH - 10f));
            }

            if (pts.Length == 1)
            {
                var dot = new VectorPathBuilder(8);
                ArcChartVectorHelper.AppendCircle(dot, pts[0].X, pts[0].Y, 3f);
                layers.Add(ArcChartVectorHelper.CreateFillLayer(dot.Build(), w, h, token.Series1));
            }
            else if (pts.Length >= 2)
            {
                var areaBuilder = new VectorPathBuilder(pts.Length + 4);
                areaBuilder.MoveTo(pts[0].X, bottomY);
                for (var i = 0; i < pts.Length; i++) areaBuilder.LineTo(pts[i].X, pts[i].Y);
                areaBuilder.LineTo(pts[^1].X, bottomY).Close();
                layers.Add(ArcChartVectorHelper.CreateFillLayer(
                    areaBuilder.Build(),
                    w,
                    h,
                    ArcOklch.WithAlpha(token.Series1, token.IsDark ? 0.24 : 0.16)));

                var lineBuilder = new VectorPathBuilder(pts.Length + 2);
                lineBuilder.MoveTo(pts[0].X, pts[0].Y);
                for (var i = 1; i < pts.Length; i++) lineBuilder.LineTo(pts[i].X, pts[i].Y);
                layers.Add(ArcChartVectorHelper.CreateStrokeLayer(lineBuilder.Build(), w, h, token.Series1, 1.75f));
            }

            var hi = _hoveredIndex.Value;
            if (hi >= 0 && hi < pts.Length)
            {
                var hDot = new VectorPathBuilder(8);
                ArcChartVectorHelper.AppendCircle(hDot, pts[hi].X, pts[hi].Y, 3.4f);
                layers.Add(ArcChartVectorHelper.CreateFillLayer(hDot.Build(), w, h, token.Accent, strokeColor: token.Surface, strokeWidth: 1.25f));
            }
        }

        // Brush selection window + dimmed exterior masks + handles
        var (selStart, selEnd) = _selection.Peek();
        var winLeft = plotX + (float)selStart * plotW;
        var winRight = plotX + (float)selEnd * plotW;
        var winW = MathF.Max(4f, winRight - winLeft);

        var scrimColor = ArcOklch.WithAlpha(token.Background, token.IsDark ? 0.55 : 0.52);
        var maskBuilder = new VectorPathBuilder(16);
        if (winLeft > plotX + 0.5f)
        {
            ArcChartVectorHelper.AppendRoundedRect(maskBuilder, plotX, plotY, winLeft - plotX, plotH, 0f);
        }
        if (winRight < plotX + plotW - 0.5f)
        {
            ArcChartVectorHelper.AppendRoundedRect(maskBuilder, winRight, plotY, (plotX + plotW) - winRight, plotH, 0f);
        }
        var maskPath = maskBuilder.Build();
        if (maskPath.VerbCount > 0)
        {
            layers.Add(ArcChartVectorHelper.CreateFillLayer(maskPath, w, h, scrimColor));
        }

        var selBuilder = new VectorPathBuilder(12);
        ArcChartVectorHelper.AppendRoundedRect(selBuilder, winLeft, plotY, winW, plotH, token.RadiusXS);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(
            selBuilder.Build(),
            w,
            h,
            ArcOklch.WithAlpha(token.Accent, token.IsDark ? 0.18 : 0.12),
            strokeColor: token.Accent,
            strokeWidth: 1.5f));

        // Left & right brush handles
        const float handleW = 6f;
        var handleH = MathF.Min(24f, plotH * 0.58f);
        var handleY = plotY + (plotH - handleH) * 0.5f;
        var handlesBuilder = new VectorPathBuilder(24);
        ArcChartVectorHelper.AppendRoundedRect(handlesBuilder, winLeft - handleW * 0.5f, handleY, handleW, handleH, 2.5f);
        ArcChartVectorHelper.AppendRoundedRect(handlesBuilder, winRight - handleW * 0.5f, handleY, handleW, handleH, 2.5f);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(
            handlesBuilder.Build(),
            w,
            h,
            token.Surface,
            strokeColor: token.Accent,
            strokeWidth: 1.5f));

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}

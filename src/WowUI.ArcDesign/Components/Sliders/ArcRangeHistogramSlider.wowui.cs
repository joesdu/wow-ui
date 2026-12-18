using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Dual-handle range slider paired with native GPU <see cref="VectorPath"/> distribution histogram bars
/// (<c>ArcRangeHistogramSlider.wowui</c> + <c>ArcRangeHistogramSlider.wowui.cs</c>), highlighting
/// in-range buckets with <see cref="ArcSliderToken.HistogramBarActiveBg"/>.
/// </summary>
public partial class ArcRangeHistogramSlider
{
    private readonly ArcScopedState<int> _activeThumb = new(-1);
    private NodeId _rootNode = NodeId.None;
    private NodeId _histogramNode = NodeId.None;
    private NodeId _railNode = NodeId.None;
    private int _capturedPointerId = -1;

    /// <summary>Width of the histogram and slider track in logical pixels (default 260px).</summary>
    public float TrackLengthPx { get; set; } = 260f;

    /// <summary>Height of the GPU histogram canvas in logical pixels (default 56px).</summary>
    public float HistogramHeightPx { get; set; } = 56f;

    /// <summary>Optional snapping step for range endpoints (<c>0</c> disables snapping).</summary>
    public double Step { get; set; } = 1.0;

    /// <summary>Active thumb index (<c>0</c> = start, <c>1</c> = end, <c>-1</c> = idle).</summary>
    public int ActiveThumb => _activeThumb.Value;

    /// <summary>GPU histogram vector path node.</summary>
    public NodeId HistogramNode => _histogramNode;

    private double EffectiveMin => Math.Min(Min, Max);
    private double EffectiveMax => Math.Max(Min, Max);
    private double Span => Math.Max(0.000001, EffectiveMax - EffectiveMin);
    private float RailWidth => MathF.Max(80f, TrackLengthPx);

    /// <summary>Normalized lower endpoint clamped to <c>[Min, Max]</c>.</summary>
    public double CurrentStart => Math.Min(SnapAndClamp(Start), SnapAndClamp(End));

    /// <summary>Normalized upper endpoint clamped to <c>[Min, Max]</c>.</summary>
    public double CurrentEnd => Math.Max(SnapAndClamp(Start), SnapAndClamp(End));

    private double StartRatio => Math.Clamp((CurrentStart - EffectiveMin) / Span, 0.0, 1.0);
    private double EndRatio => Math.Clamp((CurrentEnd - EffectiveMin) / Span, 0.0, 1.0);
    private float StartThumbX => (float)(StartRatio * RailWidth);
    private float EndThumbX => (float)(EndRatio * RailWidth);
    private float FillOffsetX => StartThumbX;
    private float FillWidth => MathF.Max(0f, EndThumbX - StartThumbX);

    private string RangeLabel => string.Format(CultureInfo.InvariantCulture, "{0:0.##} – {1:0.##}", CurrentStart, CurrentEnd);

    private string BucketSummary
    {
        get
        {
            var count = Buckets?.Count ?? 0;
            return string.Format(CultureInfo.InvariantCulture, "{0} buckets", count);
        }
    }

    /// <summary>Updates the selected range endpoints and refreshes the histogram highlight.</summary>
    public void SetRange(double start, double end)
    {
        var a = SnapAndClamp(start);
        var b = SnapAndClamp(end);
        if (a > b) (a, b) = (b, a);
        Start = a;
        End = b;
        OnRangeChange?.Invoke(a, b);
    }

    private double SnapAndClamp(double raw)
    {
        var lo = EffectiveMin;
        var hi = EffectiveMax;
        var clamped = Math.Clamp(raw, lo, hi);
        if (Step > 0.0)
        {
            clamped = lo + Math.Round((clamped - lo) / Step) * Step;
            clamped = Math.Clamp(clamped, lo, hi);
        }
        return clamped;
    }

    private double ValueFromPointer(RoutedEvent evt)
    {
        if (MountedArena is not { } arena) return EffectiveMin;
        var target = !_railNode.IsNone && arena.IsAlive(_railNode) ? _railNode : _rootNode;
        if (target.IsNone || !arena.IsAlive(target)) return EffectiveMin;
        var box = OverlayPositioner.ComputeNodeViewportRect(arena, target);
        var w = box.Width > 1f ? box.Width : RailWidth;
        var ratio = Math.Clamp((evt.PointerX - box.X) / w, 0.0, 1.0);
        return EffectiveMin + ratio * Span;
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        var raw = ValueFromPointer(evt);
        var s = CurrentStart;
        var e = CurrentEnd;
        var chosen = Math.Abs(raw - s) <= Math.Abs(raw - e) ? 0 : 1;
        _activeThumb.Value = chosen;

        if (MountedArena is { } arena && !_rootNode.IsNone && arena.IsAlive(_rootNode))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(_rootNode, evt.PointerId);
        }

        if (chosen == 0) SetRange(raw, e);
        else SetRange(s, raw);
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        var active = _activeThumb.Peek();
        if (active < 0) return;
        var raw = SnapAndClamp(ValueFromPointer(evt));
        if (active == 0)
        {
            if (raw > CurrentEnd) _activeThumb.Value = 1;
            SetRange(raw, CurrentEnd);
        }
        else
        {
            if (raw < CurrentStart) _activeThumb.Value = 0;
            SetRange(CurrentStart, raw);
        }
    }

    private void HandlePointerUp()
    {
        if (_capturedPointerId >= 0 && MountedArena is { } arena && !_rootNode.IsNone && arena.IsAlive(_rootNode))
        {
            arena.ReleasePointerCapture(_rootNode, _capturedPointerId);
            _capturedPointerId = -1;
        }
        _activeThumb.Value = -1;
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var delta = Step > 0.0 ? Step : Span * 0.02;
        var key = (VirtualKey)evt.KeyCode;
        switch (key)
        {
            case VirtualKey.Right:
            case VirtualKey.Up:
                SetRange(CurrentStart, CurrentEnd + delta);
                evt.PreventDefault();
                break;
            case VirtualKey.Left:
            case VirtualKey.Down:
                SetRange(CurrentStart, Math.Max(CurrentStart, CurrentEnd - delta));
                evt.PreventDefault();
                break;
            case VirtualKey.Home:
                SetRange(EffectiveMin, CurrentEnd);
                evt.PreventDefault();
                break;
            case VirtualKey.End:
                SetRange(CurrentStart, EffectiveMax);
                evt.PreventDefault();
                break;
        }
    }

    private void SyncHistogramVector(NodeArena arena, NodeId node)
    {
        if (node.IsNone || !arena.IsAlive(node)) return;
        var buckets = Buckets;
        if (buckets is null || buckets.Count == 0)
        {
            VectorPathTable.TryGetFor(arena)?.Clear(arena, node);
            return;
        }

        double maxBucket = 0.0;
        for (var i = 0; i < buckets.Count; i++)
        {
            var v = buckets[i];
            if (double.IsFinite(v) && v > maxBucket) maxBucket = v;
        }
        if (maxBucket <= 0.0) maxBucket = 1.0;

        var vw = RailWidth;
        var vh = MathF.Max(20f, HistogramHeightPx);
        var slotW = vw / buckets.Count;
        var gap = MathF.Min(2f, slotW * 0.2f);
        var barW = MathF.Max(1.5f, slotW - gap);

        var inactiveBuilder = new VectorPathBuilder(buckets.Count * 5);
        var activeBuilder = new VectorPathBuilder(buckets.Count * 5);
        var startVal = CurrentStart;
        var endVal = CurrentEnd;
        var lo = EffectiveMin;
        var span = Span;

        for (var i = 0; i < buckets.Count; i++)
        {
            var rawVal = double.IsFinite(buckets[i]) ? Math.Max(0.0, buckets[i]) : 0.0;
            var h = MathF.Max(2f, (float)(rawVal / maxBucket) * (vh - 2f));
            var x = i * slotW + gap * 0.5f;
            var y = vh - h;

            var bucketCenter = lo + ((i + 0.5) / buckets.Count) * span;
            var inRange = bucketCenter >= startVal - 1e-6 && bucketCenter <= endVal + 1e-6;
            var targetBuilder = inRange ? activeBuilder : inactiveBuilder;
            targetBuilder
                .MoveTo(x, vh)
                .LineTo(x, y)
                .LineTo(x + barW, y)
                .LineTo(x + barW, vh)
                .Close();
        }

        var sliderToken = ArcSliderToken.FromGlobal(CurrentArcToken);
        var layers = new List<VectorPathLayer>(2);

        var inactivePath = inactiveBuilder.Build();
        if (inactivePath.VerbCount > 0)
        {
            layers.Add(new VectorPathLayer(
                inactivePath,
                ViewBoxWidth: vw,
                ViewBoxHeight: vh,
                FillRgba: sliderToken.HistogramBarBg.Packed,
                UseCurrentColorForFill: false));
        }

        var activePath = activeBuilder.Build();
        if (activePath.VerbCount > 0)
        {
            layers.Add(new VectorPathLayer(
                activePath,
                ViewBoxWidth: vw,
                ViewBoxHeight: vh,
                FillRgba: sliderToken.HistogramBarActiveBg.Packed,
                UseCurrentColorForFill: false));
        }

        if (layers.Count == 0)
        {
            VectorPathTable.TryGetFor(arena)?.Clear(arena, node);
            return;
        }

        VectorPathTable.For(arena).Set(arena, node, new NodeVectorPathSpec(layers.ToArray()));
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _activeThumb.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        var histNode = _histogramNode;

        if (!_rootNode.IsNone && arena.IsAlive(_rootNode))
        {
            var node = _rootNode;
            void OnLostCapture(RoutedEvent _)
            {
                _activeThumb.Value = -1;
                _capturedPointerId = -1;
            }
            arena.AddEventListener(node, EventKind.LostPointerCapture, OnLostCapture);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(node)) arena.RemoveEventListener(node, EventKind.LostPointerCapture, OnLostCapture);
            }));
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            SyncHistogramVector(arena, histNode);
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "RangeHistogramSlider",
                value: RangeLabel,
                isEnabled: true,
                isFocusable: true);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, _ =>
        {
            if (arena.IsAlive(histNode)) SyncHistogramVector(arena, histNode);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            if (arena.IsAlive(histNode)) VectorPathTable.TryGetFor(arena)?.Clear(arena, histNode);
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var globalToken = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcSliderToken.FromGlobal(in globalToken);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        if (!_histogramNode.IsNone && arena.IsAlive(_histogramNode))
        {
            SyncHistogramVector(arena, _histogramNode);
        }
    }
}

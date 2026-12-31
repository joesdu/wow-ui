using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Precision horizontal ruler tick-mark slider (<c>ArcRulerSlider.wowui</c> + <c>ArcRulerSlider.wowui.cs</c>)
/// rendering calibrated major/minor tick marks and an active needle indicator via GPU <see cref="VectorPath"/>.
/// </summary>
public partial class ArcRulerSlider
{
    internal readonly record struct RulerLabelEntry(int Index, float OffsetX, string Text);

    private NodeId _rootNode = NodeId.None;
    private NodeId _rulerBoxNode = NodeId.None;
    private bool _dragging;
    private int _capturedPointerId = -1;

    /// <summary>Ruler track width in logical pixels (default 280px).</summary>
    public float TrackLengthPx { get; set; } = 280f;

    /// <summary>Height of the tick-mark GPU canvas in logical pixels (default 32px).</summary>
    public float RulerHeightPx { get; set; } = 32f;

    /// <summary>GPU tick-mark vector node.</summary>
    public NodeId RulerPathNode { get; private set; } = NodeId.None;

    private double EffectiveMin => Math.Min(Min, Max);
    private double EffectiveMax => Math.Max(Min, Max);
    private double Span => Math.Max(0.000001, EffectiveMax - EffectiveMin);
    private float RailWidth => MathF.Max(80f, TrackLengthPx);

    private double EffectiveMajorStep
    {
        get
        {
            if (MajorStep > 0.0 && double.IsFinite(MajorStep)) return MajorStep;
            return Span * 0.2;
        }
    }

    private double MinorStep => EffectiveMajorStep / Math.Max(1, MinorTicks + 1);

    /// <summary>Effective value clamped to <c>[Min, Max]</c> and snapped to minor tick intervals.</summary>
    public double CurrentValue => SnapAndClamp(Value);

    private string FormattedReadout => string.IsNullOrWhiteSpace(Unit)
        ? string.Format(CultureInfo.InvariantCulture, "{0:0.##}", CurrentValue)
        : string.Format(CultureInfo.InvariantCulture, "{0:0.##} {1}", CurrentValue, Unit.Trim());

    internal IReadOnlyList<RulerLabelEntry> MajorLabels
    {
        get
        {
            var step = EffectiveMajorStep;
            var lo = EffectiveMin;
            var hi = EffectiveMax;
            var rawCount = Math.Floor(Span / step) + 1.0;
            if (!double.IsFinite(rawCount) || rawCount <= 0.0) return [];

            var stride = rawCount > 12.0 ? Math.Ceiling(rawCount / 10.0) : 1.0;
            var labels = new List<RulerLabelEntry>(14);
            var idx = 0;
            for (var i = 0.0; i < rawCount && labels.Count < 16; i += stride)
            {
                var v = Math.Min(hi, lo + (i * step));
                var ratio = Math.Clamp((v - lo) / Span, 0.0, 1.0);
                labels.Add(new RulerLabelEntry(idx++, (float)(ratio * RailWidth), string.Format(CultureInfo.InvariantCulture, "{0:0.##}", v)));
            }
            return labels;
        }
    }

    /// <summary>Sets the ruler value snapped to minor tick precision.</summary>
    public void SetValue(double value)
    {
        if (Disabled) return;
        var next = SnapAndClamp(value);
        if (Math.Abs(next - Value) < 1e-6) return;
        Value = next;
        OnChange?.Invoke(next);
    }

    private double SnapAndClamp(double raw)
    {
        var lo = EffectiveMin;
        var hi = EffectiveMax;
        var clamped = Math.Clamp(raw, lo, hi);
        var step = MinorStep;
        if (step > 0.0)
        {
            clamped = lo + (Math.Round((clamped - lo) / step) * step);
            clamped = Math.Clamp(clamped, lo, hi);
        }
        return clamped;
    }

    private double ValueFromPointer(RoutedEvent evt)
    {
        if (MountedArena is not { } arena) return EffectiveMin;
        var target = !_rulerBoxNode.IsNone && arena.IsAlive(_rulerBoxNode) ? _rulerBoxNode : _rootNode;
        if (target.IsNone || !arena.IsAlive(target)) return EffectiveMin;
        var box = OverlayPositioner.ComputeNodeViewportRect(arena, target);
        var w = box.Width > 1f ? box.Width : RailWidth;
        var ratio = Math.Clamp((evt.PointerX - box.X) / w, 0.0, 1.0);
        return EffectiveMin + (ratio * Span);
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (Disabled) return;
        _dragging = true;
        if (MountedArena is { } arena && !_rootNode.IsNone && arena.IsAlive(_rootNode))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(_rootNode, evt.PointerId);
        }
        SetValue(ValueFromPointer(evt));
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        if (!_dragging || Disabled) return;
        SetValue(ValueFromPointer(evt));
    }

    private void HandlePointerUp()
    {
        if (_capturedPointerId >= 0 && MountedArena is { } arena && !_rootNode.IsNone && arena.IsAlive(_rootNode))
        {
            arena.ReleasePointerCapture(_rootNode, _capturedPointerId);
            _capturedPointerId = -1;
        }
        _dragging = false;
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var minor = MinorStep;
        var major = EffectiveMajorStep;
        var key = (VirtualKey)evt.KeyCode;
        switch (key)
        {
            case VirtualKey.Right:
            case VirtualKey.Up:
                SetValue(CurrentValue + minor);
                evt.PreventDefault();
                break;
            case VirtualKey.Left:
            case VirtualKey.Down:
                SetValue(CurrentValue - minor);
                evt.PreventDefault();
                break;
            case VirtualKey.PageUp:
                SetValue(CurrentValue + major);
                evt.PreventDefault();
                break;
            case VirtualKey.PageDown:
                SetValue(CurrentValue - major);
                evt.PreventDefault();
                break;
            case VirtualKey.Home:
                SetValue(EffectiveMin);
                evt.PreventDefault();
                break;
            case VirtualKey.End:
                SetValue(EffectiveMax);
                evt.PreventDefault();
                break;
        }
    }

    private void SyncRulerVector(NodeArena arena, NodeId node)
    {
        if (node.IsNone || !arena.IsAlive(node)) return;

        var vw = RailWidth;
        var vh = MathF.Max(20f, RulerHeightPx);
        var lo = EffectiveMin;
        var span = Span;
        var majorStep = EffectiveMajorStep;
        var minorDivs = Math.Clamp(MinorTicks + 1, 1, 10);
        var rawMajor = Math.Floor(span / majorStep);
        var totalMajor = double.IsFinite(rawMajor) ? (int)Math.Clamp(rawMajor, 0.0, 64.0) : 0;

        var minorBuilder = new VectorPathBuilder(Math.Max(16, totalMajor * minorDivs * 2));
        var majorBuilder = new VectorPathBuilder(Math.Max(16, (totalMajor + 2) * 2));

        var totalTicks = totalMajor * minorDivs;
        for (var t = 0; t <= totalTicks; t++)
        {
            var v = lo + ((t / (double)minorDivs) * majorStep);
            if (v > EffectiveMax + 1e-6) break;
            var x = (float)(Math.Clamp((v - lo) / span, 0.0, 1.0) * (vw - 4f)) + 2f;
            var isMajor = t % minorDivs == 0;
            if (isMajor)
            {
                majorBuilder.MoveTo(x, vh).LineTo(x, vh - 16f);
            }
            else
            {
                minorBuilder.MoveTo(x, vh).LineTo(x, vh - 9f);
            }
        }

        var needleX = (float)(Math.Clamp((CurrentValue - lo) / span, 0.0, 1.0) * (vw - 4f)) + 2f;
        var needleBuilder = new VectorPathBuilder(4);
        needleBuilder.MoveTo(needleX, vh).LineTo(needleX, 2f);

        var sliderToken = ArcSliderToken.FromGlobal(CurrentArcToken);
        var layers = new List<VectorPathLayer>(3);

        var minorPath = minorBuilder.Build();
        if (minorPath.VerbCount > 0)
        {
            layers.Add(new VectorPathLayer(
                minorPath,
                ViewBoxWidth: vw,
                ViewBoxHeight: vh,
                FillRgba: 0u,
                UseCurrentColorForFill: false,
                StrokeRgba: sliderToken.TickColor.Packed,
                UseCurrentColorForStroke: false,
                StrokeWidth: 1f,
                StrokeCap: VectorStrokeCap.Round));
        }

        var majorPath = majorBuilder.Build();
        if (majorPath.VerbCount > 0)
        {
            layers.Add(new VectorPathLayer(
                majorPath,
                ViewBoxWidth: vw,
                ViewBoxHeight: vh,
                FillRgba: 0u,
                UseCurrentColorForFill: false,
                StrokeRgba: sliderToken.TickMajorColor.Packed,
                UseCurrentColorForStroke: false,
                StrokeWidth: 1.5f,
                StrokeCap: VectorStrokeCap.Round));
        }

        layers.Add(new VectorPathLayer(
            needleBuilder.Build(),
            ViewBoxWidth: vw,
            ViewBoxHeight: vh,
            FillRgba: 0u,
            UseCurrentColorForFill: false,
            StrokeRgba: sliderToken.FillBg.Packed,
            UseCurrentColorForStroke: false,
            StrokeWidth: 2.5f,
            StrokeCap: VectorStrokeCap.Round));

        VectorPathTable.For(arena).Set(arena, node, new NodeVectorPathSpec(layers.ToArray()));
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        var pathNode = RulerPathNode;

        if (!_rootNode.IsNone && arena.IsAlive(_rootNode))
        {
            var node = _rootNode;
            void OnLostCapture(RoutedEvent _)
            {
                _dragging = false;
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
            SyncRulerVector(arena, pathNode);
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "RulerSlider",
                value: FormattedReadout,
                isEnabled: !Disabled,
                isFocusable: !Disabled);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, _ =>
        {
            if (arena.IsAlive(pathNode)) SyncRulerVector(arena, pathNode);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            if (arena.IsAlive(pathNode)) VectorPathTable.TryGetFor(arena)?.Clear(arena, pathNode);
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
        if (!RulerPathNode.IsNone && arena.IsAlive(RulerPathNode))
        {
            SyncRulerVector(arena, RulerPathNode);
        }
    }
}

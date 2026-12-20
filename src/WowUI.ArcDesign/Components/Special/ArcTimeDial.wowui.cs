using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Circular analog/dial time selector (<c>ArcTimeDial.wowui</c> + <c>ArcTimeDial.wowui.cs</c>) rendered
/// via GPU <see cref="VectorPath"/> with 12-hour major ticks, 60-minute minor ticks, sweep arc,
/// articulated hour &amp; minute hands, interactive polar pointer dragging, and 12h/24h support.
/// </summary>
public partial class ArcTimeDial
{
    private readonly ArcScopedState<bool> _selectingMinute = new(false);
    private NodeId _dialStageNode = NodeId.None;
    private NodeId _dialCanvasNode = NodeId.None;
    private bool _dragging;
    private int _capturedPointerId = -1;

    /// <summary>Mounted GPU dial vector canvas node.</summary>
    public NodeId DialCanvasNode => _dialCanvasNode;

    /// <summary>True when the dial pointer/step controls adjust minutes; false when adjusting hours.</summary>
    public bool SelectingMinute => _selectingMinute.Value;

    /// <summary>Normalized hour in <c>[0, 23]</c>.</summary>
    public int NormalizedHour => ((Hour % 24) + 24) % 24;

    /// <summary>Normalized minute in <c>[0, 59]</c>.</summary>
    public int NormalizedMinute => ((Minute % 60) + 60) % 60;

    /// <summary>Human-readable formatted time string (e.g. <c>09:30</c> or <c>09:30 AM</c>).</summary>
    public string FormattedTime => Use24Hour
        ? string.Create(CultureInfo.InvariantCulture, $"{NormalizedHour:00}:{NormalizedMinute:00}")
        : string.Create(CultureInfo.InvariantCulture, $"{Display12Hour:00}:{NormalizedMinute:00} {MeridiemLabel}");

    private int Display12Hour
    {
        get
        {
            var h = NormalizedHour % 12;
            return h == 0 ? 12 : h;
        }
    }

    private string HourDisplay => Use24Hour
        ? NormalizedHour.ToString("00", CultureInfo.InvariantCulture)
        : Display12Hour.ToString("00", CultureInfo.InvariantCulture);

    private string MinuteDisplay => NormalizedMinute.ToString("00", CultureInfo.InvariantCulture);

    private string MeridiemLabel => NormalizedHour >= 12 ? "PM" : "AM";

    private float ResolvedSize => ArcSpecialVectorHelper.SanitizeDimension(SizePx, 180f, 108f);

    /// <summary>Updates normalized <see cref="Hour"/> and <see cref="Minute"/> and invokes <see cref="OnTimeChange"/>.</summary>
    public void SetTime(int hour, int minute)
    {
        var nh = ((hour % 24) + 24) % 24;
        var nm = ((minute % 60) + 60) % 60;
        var changed = nh != NormalizedHour || nm != NormalizedMinute;
        Hour = nh;
        Minute = nm;
        if (changed)
        {
            OnTimeChange?.Invoke(nh, nm);
        }
    }

    /// <summary>Switches dial interaction mode to hour selection.</summary>
    public void SelectHourMode() => _selectingMinute.Value = false;

    /// <summary>Switches dial interaction mode to minute selection.</summary>
    public void SelectMinuteMode() => _selectingMinute.Value = true;

    /// <summary>Toggles AM/PM by shifting the active hour by 12 hours.</summary>
    public void ToggleMeridiem() => SetTime((NormalizedHour + 12) % 24, NormalizedMinute);

    /// <summary>Increments the active component (hour or minute) by one step.</summary>
    public void StepUp()
    {
        if (_selectingMinute.Peek()) SetTime(NormalizedHour, NormalizedMinute + 1);
        else SetTime(NormalizedHour + 1, NormalizedMinute);
    }

    /// <summary>Decrements the active component (hour or minute) by one step.</summary>
    public void StepDown()
    {
        if (_selectingMinute.Peek()) SetTime(NormalizedHour, NormalizedMinute - 1);
        else SetTime(NormalizedHour - 1, NormalizedMinute);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _selectingMinute.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var canvas = _dialCanvasNode;
        var scheduler = ReactiveScheduler.Current;

        var stage = _dialStageNode;
        if (!stage.IsNone && arena.IsAlive(stage))
        {
            void OnLostCapture(RoutedEvent _)
            {
                _dragging = false;
                _capturedPointerId = -1;
            }
            arena.AddEventListener(stage, EventKind.LostPointerCapture, OnLostCapture);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(stage)) arena.RemoveEventListener(stage, EventKind.LostPointerCapture, OnLostCapture);
            }));
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Hour;
            _ = Minute;
            _ = SizePx;
            _ = Use24Hour;
            _ = _selectingMinute.Value;
            SyncDialVector(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncDialVector(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            ReleaseCaptureIfHeld();
            if (!canvas.IsNone && arena.IsAlive(canvas))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, canvas);
            }
            _dialStageNode = NodeId.None;
            _dialCanvasNode = NodeId.None;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcSpecialToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        SyncDialVector(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Time Dial",
            value: FormattedTime,
            isEnabled: true,
            isFocusable: true);
    }

    private void ApplyPointerAngle(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || _dialStageNode.IsNone || !arena.IsAlive(_dialStageNode)) return;

        var box = OverlayPositioner.ComputeNodeViewportRect(arena, _dialStageNode);
        var w = box.Width > 1f ? box.Width : ResolvedSize;
        var h = box.Height > 1f ? box.Height : ResolvedSize;
        var dx = evt.PointerX - (box.X + w * 0.5f);
        var dy = evt.PointerY - (box.Y + h * 0.5f);
        var angleDeg = MathF.Atan2(dy, dx) * (180f / MathF.PI) + 90f;
        if (angleDeg < 0f) angleDeg += 360f;

        if (_selectingMinute.Peek())
        {
            var nextMin = (int)MathF.Round(angleDeg / 6f) % 60;
            SetTime(NormalizedHour, nextMin);
        }
        else
        {
            var slot12 = (int)MathF.Round(angleDeg / 30f) % 12;
            var isPm = NormalizedHour >= 12;
            if (Use24Hour)
            {
                var dist = MathF.Sqrt(dx * dx + dy * dy);
                var innerRing = dist < MathF.Min(w, h) * 0.30f;
                var nextHour = innerRing ? (slot12 + 12) % 24 : slot12;
                SetTime(nextHour, NormalizedMinute);
            }
            else
            {
                var nextHour = isPm ? (slot12 + 12) % 24 : slot12;
                SetTime(nextHour, NormalizedMinute);
            }
        }
    }

    private void HandleDialPointerDown(RoutedEvent evt)
    {
        if (evt.PointerButton != 0) return;
        _dragging = true;
        if (MountedArena is { } arena && !_dialStageNode.IsNone && arena.IsAlive(_dialStageNode))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(_dialStageNode, evt.PointerId);
        }
        ApplyPointerAngle(evt);
    }

    private void HandleDialPointerMove(RoutedEvent evt)
    {
        if (!_dragging) return;
        ApplyPointerAngle(evt);
    }

    private void HandleDialPointerUp()
    {
        _dragging = false;
        ReleaseCaptureIfHeld();
    }

    private void ReleaseCaptureIfHeld()
    {
        if (_capturedPointerId >= 0 && MountedArena is { } arena && !_dialStageNode.IsNone && arena.IsAlive(_dialStageNode))
        {
            arena.ReleasePointerCapture(_dialStageNode, _capturedPointerId);
        }
        _capturedPointerId = -1;
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        switch (key)
        {
            case VirtualKey.Up:
            case VirtualKey.Right:
                StepUp();
                evt.PreventDefault();
                break;
            case VirtualKey.Down:
            case VirtualKey.Left:
                StepDown();
                evt.PreventDefault();
                break;
            case VirtualKey.Enter:
            case VirtualKey.Space:
                _selectingMinute.Value = !_selectingMinute.Peek();
                evt.PreventDefault();
                break;
        }
    }

    private void SyncDialVector(NodeArena arena)
    {
        if (_dialCanvasNode.IsNone || !arena.IsAlive(_dialCanvasNode)) return;

        var size = ResolvedSize;
        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        var token = ArcSpecialToken.FromTheme(in theme, cfg, out _);

        var cx = size * 0.5f;
        var cy = size * 0.5f;
        var radius = size * 0.44f;
        var nh = NormalizedHour;
        var nm = NormalizedMinute;
        var selectingMin = _selectingMinute.Peek();

        var layers = new List<VectorPathLayer>(8);

        // Dial face circle
        var face = new VectorPathBuilder(8);
        ArcSpecialVectorHelper.AppendCircle(face, cx, cy, radius);
        layers.Add(ArcSpecialVectorHelper.CreateFillLayer(face.Build(), size, size, token.SurfaceMuted, strokeColor: token.Border, strokeWidth: 1.5f));

        if (Use24Hour && !selectingMin)
        {
            var innerRing = new VectorPathBuilder(8);
            ArcSpecialVectorHelper.AppendCircle(innerRing, cx, cy, radius * 0.60f);
            layers.Add(ArcSpecialVectorHelper.CreateStrokeLayer(innerRing.Build(), size, size, token.BorderStrong, 1f, opacity: 0.45f));
        }

        // 12 major ticks + 48 minor ticks
        var majorTicks = new VectorPathBuilder(24);
        var minorTicks = new VectorPathBuilder(96);
        for (var i = 0; i < 60; i++)
        {
            var rad = (i * 6f - 90f) * (MathF.PI / 180f);
            var cos = MathF.Cos(rad);
            var sin = MathF.Sin(rad);
            var outer = radius - 4f;
            if (i % 5 == 0)
            {
                var inner = outer - 8f;
                majorTicks.MoveTo(cx + cos * inner, cy + sin * inner)
                    .LineTo(cx + cos * outer, cy + sin * outer);
            }
            else
            {
                var inner = outer - 3.5f;
                minorTicks.MoveTo(cx + cos * inner, cy + sin * inner)
                    .LineTo(cx + cos * outer, cy + sin * outer);
            }
        }
        layers.Add(ArcSpecialVectorHelper.CreateStrokeLayer(minorTicks.Build(), size, size, token.BorderStrong, 1f, opacity: 0.45f));
        layers.Add(ArcSpecialVectorHelper.CreateStrokeLayer(majorTicks.Build(), size, size, token.TextSecondary, 1.8f, opacity: 0.85f));

        // Active sweep arc for current selection mode
        var hourAngleDeg = ((nh % 12) + nm / 60f) * 30f;
        var minAngleDeg = nm * 6f;
        var activeSweep = selectingMin ? minAngleDeg : hourAngleDeg;
        if (activeSweep >= 0.5f)
        {
            var sweepArc = VectorPath.CreateCircleArc(cx, cy, radius - 2f, -90f, activeSweep);
            layers.Add(ArcSpecialVectorHelper.CreateStrokeLayer(sweepArc, size, size, token.Accent, 3f, opacity: 0.85f));
        }

        // Hour hand
        var hourRad = (hourAngleDeg - 90f) * (MathF.PI / 180f);
        var hourLen = radius * 0.52f;
        var hourHand = new VectorPathBuilder(2);
        hourHand.MoveTo(cx, cy).LineTo(cx + MathF.Cos(hourRad) * hourLen, cy + MathF.Sin(hourRad) * hourLen);
        layers.Add(ArcSpecialVectorHelper.CreateStrokeLayer(
            hourHand.Build(),
            size,
            size,
            selectingMin ? token.TextSecondary : token.Accent,
            selectingMin ? 2.6f : 3.4f));

        // Minute hand
        var minRad = (minAngleDeg - 90f) * (MathF.PI / 180f);
        var minLen = radius * 0.74f;
        var minHand = new VectorPathBuilder(2);
        minHand.MoveTo(cx, cy).LineTo(cx + MathF.Cos(minRad) * minLen, cy + MathF.Sin(minRad) * minLen);
        layers.Add(ArcSpecialVectorHelper.CreateStrokeLayer(
            minHand.Build(),
            size,
            size,
            selectingMin ? token.Accent : token.Foreground,
            selectingMin ? 2.8f : 2f));

        // Active handle tip knob
        var knobRad = selectingMin ? minRad : hourRad;
        var knobLen = selectingMin ? minLen : hourLen;
        var knob = new VectorPathBuilder(8);
        ArcSpecialVectorHelper.AppendCircle(knob, cx + MathF.Cos(knobRad) * knobLen, cy + MathF.Sin(knobRad) * knobLen, 4.5f);
        layers.Add(ArcSpecialVectorHelper.CreateFillLayer(knob.Build(), size, size, token.Accent, strokeColor: token.SurfaceRaised, strokeWidth: 1.5f));

        // Center pivot
        var pivot = new VectorPathBuilder(8);
        ArcSpecialVectorHelper.AppendCircle(pivot, cx, cy, 4f);
        layers.Add(ArcSpecialVectorHelper.CreateFillLayer(pivot.Build(), size, size, token.SurfaceRaised, strokeColor: token.Accent, strokeWidth: 2f));

        VectorPathTable.For(arena).Set(arena, _dialCanvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}

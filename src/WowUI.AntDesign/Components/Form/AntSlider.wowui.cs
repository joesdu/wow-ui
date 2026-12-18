using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 Slider (<c>AntSlider.wowui</c> + <c>AntSlider.wowui.cs</c>)
/// supporting single &amp; dual-handle range values, horizontal &amp; vertical orientation,
/// step snapping, marks, pointer dragging, and keyboard Left/Right/Home/End navigation.
/// </summary>
public partial class AntSlider
{
    internal readonly record struct SliderMarkEntry(string Key, float Value, string Label, float OffsetX);

    private readonly ScopedState<float> _uncontrolledValue = new(0f);
    private readonly ScopedState<(float Start, float End)> _rangeValue = new((0f, 50f));
    private NodeId _sliderNode = NodeId.None;
    private NodeId _railNode = NodeId.None;
    private int _activeDragHandle = -1; // 0 = start handle, 1 = end/single handle
    private int _capturedPointerId = -1;

    /// <summary>Optional initial/controlled range tuple when <see cref="Range"/> is <see langword="true"/>.</summary>
    public (float Start, float End)? RangeValue
    {
        get => _controlledRange;
        set { _controlledRange = value; if (value.HasValue) _rangeValue.Value = NormalizeRange(value.Value); }
    }
    private (float Start, float End)? _controlledRange;

    /// <summary>Initial range value when uncontrolled.</summary>
    public (float Start, float End) DefaultRangeValue { get; set; } = (20f, 50f);

    /// <summary>Optional tick mark labels keyed by numeric value.</summary>
    public IReadOnlyDictionary<float, string>? Marks { get; set; }

    /// <summary>Root slider node.</summary>
    public NodeId SliderNode => _sliderNode;

    /// <summary>Effective single value clamped to <c>[Min, Max]</c>.</summary>
    public float CurrentValue => SnapAndClamp(Value ?? _uncontrolledValue.Value);

    /// <summary>Effective ordered range tuple <c>(Start, End)</c>.</summary>
    public (float Start, float End) CurrentRange => NormalizeRange(_controlledRange ?? _rangeValue.Value);

    private float EffectiveMin => MathF.Min(Min, Max);
    private float EffectiveMax => MathF.Max(Min, Max);
    private float Span => MathF.Max(0.0001f, EffectiveMax - EffectiveMin);
    private float RailWidth => Vertical ? 4f : MathF.Max(32f, TrackLengthPx);
    private float RailHeight => Vertical ? MathF.Max(32f, TrackLengthPx) : 4f;
    private float StartRatio => Range ? Math.Clamp((CurrentRange.Start - EffectiveMin) / Span, 0f, 1f) : 0f;
    private float EndRatio => Range
        ? Math.Clamp((CurrentRange.End - EffectiveMin) / Span, 0f, 1f)
        : Math.Clamp((CurrentValue - EffectiveMin) / Span, 0f, 1f);

    private float TrackOffsetX => Vertical ? 0f : StartRatio * RailWidth;
    private float TrackOffsetY => Vertical ? (1f - EndRatio) * RailHeight : 0f;
    private float TrackWidth => Vertical ? 4f : MathF.Max(0f, (EndRatio - StartRatio) * RailWidth);
    private float TrackHeight => Vertical ? MathF.Max(0f, (EndRatio - StartRatio) * RailHeight) : 4f;
    private float StartHandleX => Vertical ? 0f : StartRatio * RailWidth;
    private float StartHandleY => Vertical ? (1f - StartRatio) * RailHeight : 0f;
    private float EndHandleX => Vertical ? 0f : EndRatio * RailWidth;
    private float EndHandleY => Vertical ? (1f - EndRatio) * RailHeight : 0f;
    private bool HasMarks => Marks is { Count: > 0 };

    internal IReadOnlyList<SliderMarkEntry> MarkEntries
    {
        get
        {
            if (Marks is null || Marks.Count == 0) return Array.Empty<SliderMarkEntry>();
            var list = new List<SliderMarkEntry>(Marks.Count);
            foreach (var kv in Marks)
            {
                var ratio = Math.Clamp((kv.Key - EffectiveMin) / Span, 0f, 1f);
                list.Add(new SliderMarkEntry(kv.Key.ToString(CultureInfo.InvariantCulture), kv.Key, kv.Value, ratio * RailWidth));
            }
            list.Sort((a, b) => a.Value.CompareTo(b.Value));
            return list;
        }
    }

    /// <summary>Sets the single slider value (snapped to <see cref="Step"/> and clamped to <c>[Min, Max]</c>).</summary>
    public void SetValue(float value)
    {
        if (Disabled) return;
        var next = SnapAndClamp(value);
        if (MathF.Abs(next - CurrentValue) < 0.0001f) return;
        if (!Value.HasValue) _uncontrolledValue.Value = next;
        OnChange?.Invoke(next);
    }

    /// <summary>Sets the range slider tuple <c>(start, end)</c> (ordered, snapped, and clamped).</summary>
    public void SetRange(float start, float end)
    {
        if (Disabled) return;
        var next = NormalizeRange((start, end));
        if (_controlledRange is null) _rangeValue.Value = next;
        OnRangeChange?.Invoke(next);
    }

    /// <summary>Updates the active handle from a normalized <c>[0, 1]</c> track ratio.</summary>
    public void SetNormalized(float ratio, int handleIndex = -1)
    {
        if (Disabled) return;
        var t = Math.Clamp(ratio, 0f, 1f);
        var raw = EffectiveMin + t * Span;
        if (!Range)
        {
            SetValue(raw);
            return;
        }

        var (s, e) = CurrentRange;
        var chosen = handleIndex;
        if (chosen < 0)
        {
            chosen = MathF.Abs(raw - s) <= MathF.Abs(raw - e) ? 0 : 1;
        }

        // When dragging one handle past the other, swap _activeDragHandle so continuous drag follows the crossed handle smoothly.
        var snapped = SnapAndClamp(raw);
        if (chosen == 0)
        {
            if (_activeDragHandle == 0 && snapped > e)
            {
                _activeDragHandle = 1;
            }
            SetRange(snapped, e);
        }
        else
        {
            if (_activeDragHandle == 1 && snapped < s)
            {
                _activeDragHandle = 0;
            }
            SetRange(s, snapped);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledValue.Value = SnapAndClamp(DefaultValue);
        _rangeValue.Value = NormalizeRange(_controlledRange ?? DefaultRangeValue);
        _uncontrolledValue.Attach(ref disposables);
        _rangeValue.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (!_sliderNode.IsNone && arena.IsAlive(_sliderNode))
        {
            var slider = _sliderNode;
            void OnLostCapture(RoutedEvent _)
            {
                _activeDragHandle = -1;
                _capturedPointerId = -1;
            }
            arena.AddEventListener(slider, EventKind.LostPointerCapture, OnLostCapture);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(slider)) arena.RemoveEventListener(slider, EventKind.LostPointerCapture, OnLostCapture);
            }));
        }
        var scheduler = WowUI.Reactive.ReactiveScheduler.Current;
        disposables.Add(new WowUI.Reactive.ReactiveEffect(() =>
        {
            var valText = Range
                ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.##}..{1:0.##}", CurrentRange.Start, CurrentRange.End)
                : string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.##}", CurrentValue);
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "Slider",
                value: valText,
                isEnabled: !Disabled,
                isFocusable: !Disabled);
        }, scheduler));
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = SliderToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private float SnapAndClamp(float v)
    {
        var lo = EffectiveMin;
        var hi = EffectiveMax;
        var clamped = Math.Clamp(v, lo, hi);
        if (Step > 0f)
        {
            clamped = lo + MathF.Round((clamped - lo) / Step) * Step;
            clamped = Math.Clamp(clamped, lo, hi);
        }
        return clamped;
    }

    private (float Start, float End) NormalizeRange((float Start, float End) raw)
    {
        var a = SnapAndClamp(raw.Start);
        var b = SnapAndClamp(raw.End);
        return a <= b ? (a, b) : (b, a);
    }

    private float RatioFromPointer(RoutedEvent evt)
    {
        if (MountedArena is not { } arena) return 0f;
        var target = !_railNode.IsNone && arena.IsAlive(_railNode)
            ? _railNode
            : (!_sliderNode.IsNone && arena.IsAlive(_sliderNode) ? _sliderNode : NodeId.None);
        if (target.IsNone) return 0f;

        var box = OverlayPositioner.ComputeNodeViewportRect(arena, target);
        if (Vertical)
        {
            var len = box.Height > 1f ? box.Height : RailHeight;
            return 1f - Math.Clamp((evt.PointerY - box.Y) / len, 0f, 1f);
        }
        var w = box.Width > 1f ? box.Width : RailWidth;
        return Math.Clamp((evt.PointerX - box.X) / w, 0f, 1f);
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var ratio = RatioFromPointer(evt);
        if (Range)
        {
            var raw = EffectiveMin + ratio * Span;
            var (s, e) = CurrentRange;
            _activeDragHandle = MathF.Abs(raw - s) <= MathF.Abs(raw - e) ? 0 : 1;
        }
        else
        {
            _activeDragHandle = 1;
        }
        if (MountedArena is { } arena && !_sliderNode.IsNone && arena.IsAlive(_sliderNode))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(_sliderNode, evt.PointerId);
        }
        SetNormalized(ratio, _activeDragHandle);
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        if (_activeDragHandle < 0 || Disabled) return;
        SetNormalized(RatioFromPointer(evt), _activeDragHandle);
    }

    private void HandlePointerUp(RoutedEvent evt)
    {
        if (_capturedPointerId >= 0 && MountedArena is { } arena && !_sliderNode.IsNone && arena.IsAlive(_sliderNode))
        {
            arena.ReleasePointerCapture(_sliderNode, _capturedPointerId);
            _capturedPointerId = -1;
        }
        if (_activeDragHandle < 0) return;
        _activeDragHandle = -1;
        if (!Range) OnChangeComplete?.Invoke(CurrentValue);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var delta = Step > 0f ? Step : 1f;
        var key = (VirtualKey)evt.KeyCode;
        switch (key)
        {
            case VirtualKey.Right:
            case VirtualKey.Up:
                if (Range) SetRange(CurrentRange.Start, CurrentRange.End + delta);
                else SetValue(CurrentValue + delta);
                evt.PreventDefault();
                break;
            case VirtualKey.Left:
            case VirtualKey.Down:
                if (Range) SetRange(CurrentRange.Start, CurrentRange.End - delta);
                else SetValue(CurrentValue - delta);
                evt.PreventDefault();
                break;
            case VirtualKey.Home:
                if (Range) SetRange(EffectiveMin, CurrentRange.End);
                else SetValue(EffectiveMin);
                evt.PreventDefault();
                break;
            case VirtualKey.End:
                if (Range) SetRange(CurrentRange.Start, EffectiveMax);
                else SetValue(EffectiveMax);
                evt.PreventDefault();
                break;
        }
    }
}

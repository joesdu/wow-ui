using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 Slider (<c>AntSlider.wowui</c> + <c>AntSlider.wowui.cs</c>)
/// supporting single &amp; dual-handle range values, horizontal &amp; vertical orientation,
/// fixed (<see cref="TrackLengthPx"/>) or adaptive parent-width (<c>TrackLengthPx = null</c>) layout,
/// step snapping, marks, pointer dragging, and keyboard Left/Right/Home/End navigation.
/// </summary>
public partial class AntSlider
{
    internal readonly record struct SliderMarkEntry(string Key, float Value, string Label, float OffsetX);

    private readonly ScopedState<float> _uncontrolledValue = new(0f);
    private readonly ScopedState<(float Start, float End)> _rangeValue = new((0f, 50f));
    private NodeId _trackNode = NodeId.None;
    private NodeId _startHandleNode = NodeId.None;
    private NodeId _endHandleNode = NodeId.None;
    private NodeId _marksNode = NodeId.None;
    private int _activeDragHandle = -1; // 0 = start handle, 1 = end/single handle
    private int _capturedPointerId = -1;

    /// <summary>Optional initial/controlled range tuple when <see cref="Range"/> is <see langword="true"/>.</summary>
    public (float Start, float End)? RangeValue
    {
        get => _controlledRange;
        set
        {
            _controlledRange = value;
            if (value.HasValue)
            {
                _rangeValue.Value = NormalizeRange(value.Value);
            }
            if (MountedArena is { } arena)
            {
                SyncSliderGeometry(arena, StartRatio, EndRatio);
            }
        }
    }
    private (float Start, float End)? _controlledRange;

    /// <summary>Initial range value when uncontrolled.</summary>
    public (float Start, float End) DefaultRangeValue { get; set; } = (20f, 50f);

    /// <summary>Optional tick mark labels keyed by numeric value.</summary>
    public IReadOnlyDictionary<float, string>? Marks { get; set; }

    /// <summary>Root slider node.</summary>
    public NodeId SliderNode { get; private set; } = NodeId.None;

    /// <summary>Inner rail node whose laid-out length drives adaptive slider dragging.</summary>
    public NodeId RailNode { get; private set; } = NodeId.None;

    /// <summary>True when <see cref="TrackLengthPx"/> is <see langword="null"/> and the rail adapts to its parent container's width/height.</summary>
    public bool IsAdaptiveLength => !TrackLengthPx.HasValue;

    /// <summary>
    /// Effective rail length in logical pixels: returns the actual laid-out rail width/height when available
    /// in adaptive mode, or the configured <see cref="TrackLengthPx"/> (default 240px fallback before first layout).
    /// </summary>
    public float EffectiveTrackLengthPx
    {
        get
        {
            if (TrackLengthPx is { } fixedLen)
            {
                return MathF.Max(32f, fixedLen);
            }
            if (MountedArena is { } arena && !RailNode.IsNone && arena.IsAlive(RailNode))
            {
                var box = arena.GetBoxModel(RailNode).BorderBox;
                var measured = Vertical ? box.Height : box.Width;
                if (measured > 1f)
                {
                    return measured;
                }
            }
            return 240f;
        }
    }

    /// <summary>Effective single value clamped to <c>[Min, Max]</c>.</summary>
    public float CurrentValue => SnapAndClamp(Value ?? _uncontrolledValue.Value);

    /// <summary>Effective ordered range tuple <c>(Start, End)</c>.</summary>
    public (float Start, float End) CurrentRange
    {
        get
        {
            var unctrl = _rangeValue.Value;
            return NormalizeRange(_controlledRange ?? unctrl);
        }
    }

    private float EffectiveMin => MathF.Min(Min, Max);
    private float EffectiveMax => MathF.Max(Min, Max);
    private float Span => MathF.Max(0.0001f, EffectiveMax - EffectiveMin);
    private float StartRatio => Range ? Math.Clamp((CurrentRange.Start - EffectiveMin) / Span, 0f, 1f) : 0f;
    private float EndRatio => Range
        ? Math.Clamp((CurrentRange.End - EffectiveMin) / Span, 0f, 1f)
        : Math.Clamp((CurrentValue - EffectiveMin) / Span, 0f, 1f);
    private bool HasMarks => Marks is { Count: > 0 };

    internal IReadOnlyList<SliderMarkEntry> MarkEntries
    {
        get
        {
            if (Marks is null || Marks.Count == 0) return [];
            var railLength = EffectiveTrackLengthPx;
            var list = new List<SliderMarkEntry>(Marks.Count);
            foreach (var kv in Marks)
            {
                var ratio = Math.Clamp((kv.Key - EffectiveMin) / Span, 0f, 1f);
                list.Add(new SliderMarkEntry(kv.Key.ToString(CultureInfo.InvariantCulture), kv.Key, kv.Value, ratio * railLength));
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
        if (MountedArena is { } arena) SyncSliderGeometry(arena, StartRatio, EndRatio);
        OnChange?.Invoke(next);
    }

    /// <summary>Sets the range slider tuple <c>(start, end)</c> (ordered, snapped, and clamped).</summary>
    public void SetRange(float start, float end)
    {
        if (Disabled) return;
        var next = NormalizeRange((start, end));
        if (_controlledRange is null) _rangeValue.Value = next;
        if (MountedArena is { } arena) SyncSliderGeometry(arena, StartRatio, EndRatio);
        OnRangeChange?.Invoke(next);
    }

    /// <summary>Updates the active handle from a normalized <c>[0, 1]</c> track ratio.</summary>
    public void SetNormalized(float ratio, int handleIndex = -1)
    {
        if (Disabled) return;
        var t = Math.Clamp(ratio, 0f, 1f);
        var raw = EffectiveMin + (t * Span);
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
        if (!SliderNode.IsNone && arena.IsAlive(SliderNode))
        {
            var slider = SliderNode;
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
            // Track all reactive layout/value dependencies so rail, track, handles, and semantics update together.
            _ = Vertical;
            _ = TrackLengthPx;
            _ = Included;
            _ = Range;
            var startRatio = StartRatio;
            var endRatio = EndRatio;
            SyncSliderGeometry(arena, startRatio, endRatio);

            var valText = Range
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.##}..{1:0.##}", CurrentRange.Start, CurrentRange.End)
                : string.Format(CultureInfo.InvariantCulture, "{0:0.##}", CurrentValue);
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
        SyncSliderGeometry(arena, StartRatio, EndRatio);
    }

    private void SyncSliderGeometry(NodeArena arena, float startRatio, float endRatio)
    {
        var vertical = Vertical;
        var fixedLength = TrackLengthPx;

        if (!RailNode.IsNone && arena.IsAlive(RailNode))
        {
            ref var railExt = ref LayoutStyleTable.Edit(arena, RailNode);
            if (vertical)
            {
                railExt.Width = LayoutLength.Px(4f);
                railExt.Height = fixedLength.HasValue
                    ? LayoutLength.Px(MathF.Max(32f, fixedLength.Value))
                    : LayoutLength.Percent(100f);
            }
            else
            {
                railExt.Width = fixedLength.HasValue
                    ? LayoutLength.Px(MathF.Max(32f, fixedLength.Value))
                    : LayoutLength.Percent(100f);
                railExt.Height = LayoutLength.Px(4f);
            }
            arena.MarkDirty(RailNode, DirtyFlags.Layout | DirtyFlags.Paint);
        }

        if (!_trackNode.IsNone && arena.IsAlive(_trackNode))
        {
            ref var trackExt = ref LayoutStyleTable.Edit(arena, _trackNode);
            trackExt.Position = PositionType.Absolute;
            var spanPct = MathF.Max(0f, (endRatio - startRatio) * 100f);
            if (vertical)
            {
                trackExt.InsetLeft = LayoutLength.Px(0f);
                trackExt.InsetTop = LayoutLength.Percent((1f - endRatio) * 100f);
                trackExt.Width = LayoutLength.Px(4f);
                trackExt.Height = LayoutLength.Percent(spanPct);
            }
            else
            {
                trackExt.InsetLeft = LayoutLength.Percent(startRatio * 100f);
                trackExt.InsetTop = LayoutLength.Px(0f);
                trackExt.Width = LayoutLength.Percent(spanPct);
                trackExt.Height = LayoutLength.Px(4f);
            }
            arena.MarkDirty(_trackNode, DirtyFlags.Layout | DirtyFlags.Paint);
        }

        ApplyHandleGeometry(arena, _startHandleNode, startRatio, vertical);
        ApplyHandleGeometry(arena, _endHandleNode, endRatio, vertical);

        if (!_marksNode.IsNone && arena.IsAlive(_marksNode))
        {
            ref var marksExt = ref LayoutStyleTable.Edit(arena, _marksNode);
            marksExt.Width = fixedLength.HasValue
                ? LayoutLength.Px(MathF.Max(32f, fixedLength.Value))
                : LayoutLength.Percent(100f);
            arena.MarkDirty(_marksNode, DirtyFlags.Layout | DirtyFlags.Paint);
        }
    }

    private static void ApplyHandleGeometry(NodeArena arena, NodeId handleNode, float ratio, bool vertical)
    {
        if (handleNode.IsNone || !arena.IsAlive(handleNode)) return;
        ref var ext = ref LayoutStyleTable.Edit(arena, handleNode);
        ext.Position = PositionType.Absolute;
        if (vertical)
        {
            ext.InsetLeft = LayoutLength.Px(-4f);
            ext.InsetTop = LayoutLength.Percent((1f - ratio) * 100f);
            StyleResolver.SetInlineStyle(arena, handleNode, new StyleDeclaration { TranslateX = 0f, TranslateY = -6f });
        }
        else
        {
            ext.InsetLeft = LayoutLength.Percent(ratio * 100f);
            ext.InsetTop = LayoutLength.Px(-4f);
            StyleResolver.SetInlineStyle(arena, handleNode, new StyleDeclaration { TranslateX = -6f, TranslateY = 0f });
        }
        arena.MarkDirty(handleNode, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    private float SnapAndClamp(float v)
    {
        var lo = EffectiveMin;
        var hi = EffectiveMax;
        var clamped = Math.Clamp(v, lo, hi);
        if (Step > 0f)
        {
            clamped = lo + (MathF.Round((clamped - lo) / Step) * Step);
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
        var target = !RailNode.IsNone && arena.IsAlive(RailNode)
            ? RailNode
            : (!SliderNode.IsNone && arena.IsAlive(SliderNode) ? SliderNode : NodeId.None);
        if (target.IsNone) return 0f;

        var box = OverlayPositioner.ComputeNodeViewportRect(arena, target);
        if (Vertical)
        {
            var len = box.Height > 1f ? box.Height : EffectiveTrackLengthPx;
            return 1f - Math.Clamp((evt.PointerY - box.Y) / len, 0f, 1f);
        }
        var w = box.Width > 1f ? box.Width : EffectiveTrackLengthPx;
        return Math.Clamp((evt.PointerX - box.X) / w, 0f, 1f);
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var ratio = RatioFromPointer(evt);
        if (Range)
        {
            var raw = EffectiveMin + (ratio * Span);
            var (s, e) = CurrentRange;
            _activeDragHandle = MathF.Abs(raw - s) <= MathF.Abs(raw - e) ? 0 : 1;
        }
        else
        {
            _activeDragHandle = 1;
        }
        if (MountedArena is { } arena && !SliderNode.IsNone && arena.IsAlive(SliderNode))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(SliderNode, evt.PointerId);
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
        if (_capturedPointerId >= 0 && MountedArena is { } arena && !SliderNode.IsNone && arena.IsAlive(SliderNode))
        {
            arena.ReleasePointerCapture(SliderNode, _capturedPointerId);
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

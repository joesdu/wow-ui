using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Rubber-band elastic boundary slider (<c>ArcElasticSlider.wowui</c> + <c>ArcElasticSlider.wowui.cs</c>)
/// providing asymptotic over-drag resistance feedback beyond <see cref="Min"/> / <see cref="Max"/>
/// and spring snap-back upon release.
/// </summary>
public partial class ArcElasticSlider
{
    private const float MaxOverDragShiftPx = 22f;
    private const float MaxOverDragStretchPx = 14f;

    private readonly ArcScopedState<double> _overDrag = new(0.0);
    private NodeId _sliderNode = NodeId.None;
    private NodeId _railNode = NodeId.None;
    private bool _dragging;
    private int _capturedPointerId = -1;

    /// <summary>Base rail width in logical pixels (default 240px).</summary>
    public float TrackLengthPx { get; set; } = 240f;

    /// <summary>Spring preset characterizing snap-back elasticity.</summary>
    public ArcSpringSpec SnapBackSpring { get; set; } = ArcMotionPresets.Snappy;

    /// <summary>Signed damped over-drag ratio in <c>[-1, 1]</c> while stretching past slider bounds.</summary>
    public double OverDragAmount => _overDrag.Value;

    /// <summary>True while the pointer is pulling beyond either boundary.</summary>
    public bool IsOverDragging => Math.Abs(_overDrag.Value) > 0.001;

    private double EffectiveMin => Math.Min(Min, Max);
    private double EffectiveMax => Math.Max(Min, Max);
    private double Span => Math.Max(0.000001, EffectiveMax - EffectiveMin);
    private float BaseWidth => MathF.Max(64f, TrackLengthPx);

    /// <summary>Effective value clamped to <c>[Min, Max]</c>.</summary>
    public double CurrentValue => Math.Clamp(Value, EffectiveMin, EffectiveMax);

    private double NormalizedValue => Math.Clamp((CurrentValue - EffectiveMin) / Span, 0.0, 1.0);
    private float ElasticTranslateX => (float)(_overDrag.Value * MaxOverDragShiftPx);
    private float StretchedTrackWidth => BaseWidth + (float)(Math.Abs(_overDrag.Value) * MaxOverDragStretchPx);
    private float FillWidth => (float)(NormalizedValue * StretchedTrackWidth);
    private float ThumbX => FillWidth;
    private string FormattedValue => string.Format(CultureInfo.InvariantCulture, "{0:0.##}", CurrentValue);

    /// <summary>Updates slider value and rubber-band over-drag resistance from an unclamped pointer ratio.</summary>
    public void SetFromPointerRatio(double rawRatio)
    {
        if (Disabled) return;
        var elasticity = Math.Clamp(Elasticity, 0.0, 1.0);
        if (rawRatio < 0.0)
        {
            _overDrag.Value = -Math.Tanh(Math.Abs(rawRatio) * 2.5) * elasticity;
            CommitValue(EffectiveMin);
        }
        else if (rawRatio > 1.0)
        {
            _overDrag.Value = Math.Tanh((rawRatio - 1.0) * 2.5) * elasticity;
            CommitValue(EffectiveMax);
        }
        else
        {
            _overDrag.Value = 0.0;
            CommitValue(EffectiveMin + rawRatio * Span);
        }
    }

    /// <summary>Releases any elastic stretch back to resting zero displacement.</summary>
    public void ReleaseElasticity()
    {
        _overDrag.Value = 0.0;
    }

    private void CommitValue(double next)
    {
        var clamped = Math.Clamp(next, EffectiveMin, EffectiveMax);
        if (Math.Abs(clamped - Value) < 1e-6) return;
        Value = clamped;
        OnChange?.Invoke(clamped);
    }

    private double UnclampedRatioFromPointer(RoutedEvent evt)
    {
        if (MountedArena is not { } arena) return 0.0;
        var target = !_railNode.IsNone && arena.IsAlive(_railNode) ? _railNode : _sliderNode;
        if (target.IsNone || !arena.IsAlive(target)) return 0.0;

        var box = OverlayPositioner.ComputeNodeViewportRect(arena, target);
        var width = box.Width > 1f ? box.Width : BaseWidth;
        return (evt.PointerX - box.X) / width;
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (Disabled) return;
        _dragging = true;
        if (MountedArena is { } arena && !_sliderNode.IsNone && arena.IsAlive(_sliderNode))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(_sliderNode, evt.PointerId);
        }
        SetFromPointerRatio(UnclampedRatioFromPointer(evt));
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        if (!_dragging || Disabled) return;
        SetFromPointerRatio(UnclampedRatioFromPointer(evt));
    }

    private void HandlePointerUp()
    {
        if (_capturedPointerId >= 0 && MountedArena is { } arena && !_sliderNode.IsNone && arena.IsAlive(_sliderNode))
        {
            arena.ReleasePointerCapture(_sliderNode, _capturedPointerId);
            _capturedPointerId = -1;
        }
        _dragging = false;
        ReleaseElasticity();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var step = Span * 0.02;
        var key = (VirtualKey)evt.KeyCode;
        switch (key)
        {
            case VirtualKey.Right:
            case VirtualKey.Up:
                CommitValue(CurrentValue + step);
                evt.PreventDefault();
                break;
            case VirtualKey.Left:
            case VirtualKey.Down:
                CommitValue(CurrentValue - step);
                evt.PreventDefault();
                break;
            case VirtualKey.Home:
                CommitValue(EffectiveMin);
                evt.PreventDefault();
                break;
            case VirtualKey.End:
                CommitValue(EffectiveMax);
                evt.PreventDefault();
                break;
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _overDrag.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (!_sliderNode.IsNone && arena.IsAlive(_sliderNode))
        {
            var slider = _sliderNode;
            void OnLostCapture(RoutedEvent _)
            {
                _dragging = false;
                _capturedPointerId = -1;
                ReleaseElasticity();
            }
            arena.AddEventListener(slider, EventKind.LostPointerCapture, OnLostCapture);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(slider)) arena.RemoveEventListener(slider, EventKind.LostPointerCapture, OnLostCapture);
            }));
        }

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "ElasticSlider",
                value: FormattedValue,
                isEnabled: !Disabled,
                isFocusable: !Disabled);
        }, scheduler));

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
    }
}

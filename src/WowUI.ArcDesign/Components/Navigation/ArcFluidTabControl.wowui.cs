using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design fluid gliding-indicator tab control (<c>ArcFluidTabControl.wowui</c> + <c>ArcFluidTabControl.wowui.cs</c>)
/// pairing a spring-tracked highlight capsule (<see cref="ArcSpringSolver"/> + compositor-only <see cref="AnimationController"/>)
/// with keyboard navigation and a <c>&lt;slot /&gt;</c> content host.
/// </summary>
public partial class ArcFluidTabControl
{
    private const float TrackInsetPx = 3f;

    internal sealed record IndexedFluidTab(int Index, bool IsActive, ArcTabItem Item);

    private readonly ArcScopedState<string?> _uncontrolledKey = new(null);
    private readonly ArcScopedState<float> _indicatorX = new(TrackInsetPx);
    private readonly ArcScopedState<float> _indicatorWidth = new(96f);
    private NodeId _trackNode = NodeId.None;
    private NodeId _indicatorNode = NodeId.None;
    private float _fromX = TrackInsetPx;
    private float _fromWidth = 96f;
    private double _springElapsed;
    private bool _hasInitializedIndicator;

    /// <summary>Spring preset driving highlight glide calculations (default <see cref="ArcSpring.Snappy"/>).</summary>
    public ArcSpring SpringPreset { get; set; } = ArcSpring.Snappy;

    /// <summary>Optional <see cref="AnimationController"/> for GPU compositor-only highlight glide transitions.</summary>
    public AnimationController? Animations { get; set; }

    /// <summary>Optional <see cref="FocusManager"/> updated during keyboard arrow navigation.</summary>
    public FocusManager? FocusManager { get; set; }

    /// <summary>Resolved active tab key.</summary>
    public string? EffectiveActiveKey => ResolveEffectiveKey(Items, ActiveKey ?? _uncontrolledKey.Value);

    /// <summary>Index of the currently active tab, or <c>-1</c> if empty.</summary>
    public int ActiveIndex
    {
        get
        {
            var items = Items;
            var key = EffectiveActiveKey;
            if (items is null || key is null) return -1;
            for (var i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Key, key, StringComparison.Ordinal)) return i;
            }
            return -1;
        }
    }

    /// <summary>Current gliding indicator horizontal offset in logical pixels.</summary>
    public float IndicatorX => _indicatorX.Value;

    /// <summary>Current gliding indicator width in logical pixels.</summary>
    public float IndicatorWidth => _indicatorWidth.Value;

    /// <summary>Target horizontal offset in logical pixels for the active tab.</summary>
    public float TargetIndicatorX { get; private set; } = TrackInsetPx;

    /// <summary>Target width in logical pixels for the active tab.</summary>
    public float TargetIndicatorWidth { get; private set; } = 96f;

    /// <summary>True when the indicator spring has settled at the target tab bounds.</summary>
    public bool IsSpringSettled { get; private set; } = true;

    private float IconSizePx => Size switch
    {
        ArcControlSize.Small => 13f,
        ArcControlSize.Large => 17f,
        _ => 15f
    };

    private float DefaultSlotWidthPx => Size switch
    {
        ArcControlSize.Small => 78f,
        ArcControlSize.Large => 112f,
        _ => 96f
    };

    internal IReadOnlyList<IndexedFluidTab> IndexedItems
    {
        get
        {
            var src = Items;
            if (src is null || src.Count == 0) return [];
            var active = EffectiveActiveKey;
            var arr = new IndexedFluidTab[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                arr[i] = new IndexedFluidTab(i, string.Equals(src[i].Key, active, StringComparison.Ordinal), src[i]);
            }
            return arr;
        }
    }

    /// <summary>Selects the enabled tab identified by <paramref name="key"/> and glides the highlight pill.</summary>
    public void SelectTab(string key)
    {
        var items = Items;
        if (items is null || string.IsNullOrEmpty(key)) return;

        ArcTabItem? target = null;
        for (var i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i].Key, key, StringComparison.Ordinal))
            {
                target = items[i];
                break;
            }
        }
        if (target is null || target.Disabled) return;

        var prev = EffectiveActiveKey;
        if (ActiveKey is null)
        {
            _uncontrolledKey.Value = key;
        }
        else
        {
            ActiveKey = key;
        }

        if (!string.Equals(prev, key, StringComparison.Ordinal))
        {
            OnChange?.Invoke(key);
        }
    }

    /// <summary>
    /// Advances the analytical <see cref="ArcSpringSolver"/> indicator interpolation by <paramref name="deltaSeconds"/>.
    /// Returns <see langword="true"/> while still in motion, or <see langword="false"/> once settled.
    /// </summary>
    public bool StepSpring(double deltaSeconds)
    {
        if (IsSpringSettled) return false;
        if (deltaSeconds <= 0.0 || !double.IsFinite(deltaSeconds)) return true;

        var spec = ArcMotionPresets.Get(SpringPreset);
        _springElapsed += deltaSeconds;
        var (disp, vel) = ArcSpringSolver.Evaluate(in spec, -1.0, 0.0, _springElapsed);
        var progress = 1.0 + disp;

        if (Math.Abs(disp) <= 0.002 && Math.Abs(vel) <= 0.01)
        {
            SnapIndicator();
            return false;
        }

        _indicatorX.Value = (float)(_fromX + ((TargetIndicatorX - _fromX) * progress));
        _indicatorWidth.Value = MathF.Max(24f, (float)(_fromWidth + ((TargetIndicatorWidth - _fromWidth) * progress)));
        return true;
    }

    /// <summary>Immediately snaps the highlight pill to its active target bounds.</summary>
    public void SnapIndicator()
    {
        _indicatorX.Value = TargetIndicatorX;
        _indicatorWidth.Value = TargetIndicatorWidth;
        IsSpringSettled = true;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledKey.Attach(ref disposables);
        _indicatorX.Attach(ref disposables);
        _indicatorWidth.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        if (!_trackNode.IsNone && arena.IsAlive(_trackNode))
        {
            SemanticsTree.SetSemantics(arena, _trackNode, role: SemanticsRole.Tab, name: "Fluid tabs");
        }

        var hasScheduledInitialMeasure = false;
        disposables.Add(new ReactiveEffect(() =>
        {
            var idx = ActiveIndex;
            _ = Size;
            _ = FullWidth;
            _ = Items;
            if (!arena.IsAlive(rootNode)) return;

            UpdateIndicatorTarget(arena, idx);
            ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Fluid tabs", value: EffectiveActiveKey);
            if (!hasScheduledInitialMeasure && idx >= 0 && !HasMeasuredTabWidth(arena, idx))
            {
                hasScheduledInitialMeasure = true;
                scheduler.PostToFrame(() =>
                {
                    if (arena.IsAlive(rootNode) && ActiveIndex >= 0)
                    {
                        _hasInitializedIndicator = false;
                        UpdateIndicatorTarget(arena, ActiveIndex);
                    }
                });
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_indicatorNode.IsNone)
            {
                (Animations ?? StyleResolver.GetAnimationController(arena))?.CancelAll(_indicatorNode);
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
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcNavigationToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private void UpdateIndicatorTarget(NodeArena arena, int activeIdx)
    {
        if (activeIdx < 0)
        {
            TargetIndicatorX = TrackInsetPx;
            TargetIndicatorWidth = 0f;
            SnapIndicator();
            return;
        }

        ComputeTabBounds(arena, activeIdx, out var nextX, out var nextWidth);
        var prevX = _indicatorX.Peek();
        var prevWidth = _indicatorWidth.Peek();

        _fromX = prevX;
        _fromWidth = prevWidth;
        TargetIndicatorX = nextX;
        TargetIndicatorWidth = nextWidth;
        _springElapsed = 0.0;

        var motionEnabled = CurrentTheme.Alias.Map.Seed.Motion;
        if (!_hasInitializedIndicator || !motionEnabled)
        {
            _hasInitializedIndicator = true;
            SnapIndicator();
            return;
        }

        IsSpringSettled = MathF.Abs(TargetIndicatorX - _fromX) < 0.25f && MathF.Abs(TargetIndicatorWidth - _fromWidth) < 0.25f;
        _indicatorX.Value = TargetIndicatorX;
        _indicatorWidth.Value = TargetIndicatorWidth;

        var controller = Animations ?? StyleResolver.GetAnimationController(arena);
        if (controller is not null && !_indicatorNode.IsNone && arena.IsAlive(_indicatorNode) && !IsSpringSettled)
        {
            var durationMs = MathF.Max(120f, CurrentArcToken.DurationStandardMs);
            _ = controller.StartTransition(
                arena,
                _indicatorNode,
                AnimatableProperty.TranslateX,
                from: prevX,
                to: nextX,
                durationMs: durationMs,
                easing: ArcEasings.SpringSnappy);
        }
    }

    private bool HasMeasuredTabWidth(NodeArena arena, int targetIndex)
    {
        if (_trackNode.IsNone || !arena.IsAlive(_trackNode)) return false;
        var btnIdx = 0;
        var child = arena.GetTopology(_trackNode).FirstChild;
        while (!child.IsNone)
        {
            if (child != _indicatorNode && arena.IsAlive(child))
            {
                if (btnIdx == targetIndex)
                {
                    return arena.GetBoxModel(child).BorderBox.Width > 0f;
                }
                btnIdx++;
            }
            child = arena.GetTopology(child).NextSibling;
        }
        return false;
    }

    private void ComputeTabBounds(NodeArena arena, int targetIndex, out float x, out float width)
    {
        if (!_trackNode.IsNone && arena.IsAlive(_trackNode))
        {
            var trackBox = arena.GetBoxModel(_trackNode).BorderBox;
            var btnIdx = 0;
            var child = arena.GetTopology(_trackNode).FirstChild;
            while (!child.IsNone)
            {
                if (child != _indicatorNode && arena.IsAlive(child))
                {
                    if (btnIdx == targetIndex)
                    {
                        var box = arena.GetBoxModel(child).BorderBox;
                        if (box.Width > 0f)
                        {
                            x = MathF.Max(TrackInsetPx, box.X - trackBox.X);
                            width = box.Width;
                            return;
                        }
                        break;
                    }
                    btnIdx++;
                }
                child = arena.GetTopology(child).NextSibling;
            }
        }

        var slotW = DefaultSlotWidthPx;
        x = TrackInsetPx + (targetIndex * slotW);
        width = slotW;
    }

    private void HandleTrackKeyDown(RoutedEvent evt)
    {
        var items = Items;
        if (items is null || items.Count == 0) return;

        var key = (VirtualKey)evt.KeyCode;
        switch (key)
        {
            case VirtualKey.Right:
                StepTab(items, +1);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Left:
                StepTab(items, -1);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Home:
                SelectEdgeTab(items, fromStart: true);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.End:
                SelectEdgeTab(items, fromStart: false);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
        }
    }

    private void StepTab(IReadOnlyList<ArcTabItem> items, int delta)
    {
        var count = items.Count;
        var cur = ActiveIndex;
        var start = cur < 0 ? (delta >= 0 ? 0 : count - 1) : (((cur + delta) % count) + count) % count;
        for (var step = 0; step < count; step++)
        {
            var idx = (((start + (step * (delta >= 0 ? 1 : -1))) % count) + count) % count;
            if (!items[idx].Disabled)
            {
                SelectTab(items[idx].Key);
                FocusTabIndex(idx);
                return;
            }
        }
    }

    private void SelectEdgeTab(IReadOnlyList<ArcTabItem> items, bool fromStart)
    {
        if (fromStart)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (!items[i].Disabled)
                {
                    SelectTab(items[i].Key);
                    FocusTabIndex(i);
                    return;
                }
            }
        }
        else
        {
            for (var i = items.Count - 1; i >= 0; i--)
            {
                if (!items[i].Disabled)
                {
                    SelectTab(items[i].Key);
                    FocusTabIndex(i);
                    return;
                }
            }
        }
    }

    private void FocusTabIndex(int targetIndex)
    {
        if (MountedArena is not { } arena || _trackNode.IsNone || !arena.IsAlive(_trackNode))
        {
            return;
        }
        var fm = FocusManager ?? WowUI.Controls.PortalOverlayManager.TryGetForArena(arena)?.FocusManager;
        if (fm is null)
        {
            return;
        }

        var idx = 0;
        var child = arena.GetTopology(_trackNode).FirstChild;
        while (!child.IsNone)
        {
            if (child != _indicatorNode)
            {
                if (idx == targetIndex && arena.IsAlive(child) && arena.IsFocusable(child))
                {
                    _ = fm.Focus(child);
                    return;
                }
                idx++;
            }
            child = arena.GetTopology(child).NextSibling;
        }
    }

    private static string? ResolveEffectiveKey(IReadOnlyList<ArcTabItem>? items, string? candidate)
    {
        if (items is null || items.Count == 0) return null;
        if (!string.IsNullOrEmpty(candidate))
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Key, candidate, StringComparison.Ordinal) && !items[i].Disabled)
                {
                    return items[i].Key;
                }
            }
        }
        for (var i = 0; i < items.Count; i++)
        {
            if (!items[i].Disabled) return items[i].Key;
        }
        return items[0].Key;
    }
}

using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Fluid spring-sliding pill tab bar (<c>ArcLiquidTabBar.wowui</c> + <c>ArcLiquidTabBar.wowui.cs</c>)
/// pairing an analytical <see cref="ArcSpringSolver"/> (<see cref="ArcSpring.Morph"/>) capsule with optional
/// compositor <see cref="AnimationController"/> transitions and keyboard navigation.
/// </summary>
public partial class ArcLiquidTabBar
{
    private const float TrackInsetPx = 4f;
    private const float DefaultSlotWidthPx = 92f;

    internal readonly record struct LiquidTabView(int Index, bool Active, ArcSpecialTabItem Item);

    private readonly ArcScopedState<string?> _uncontrolledKey = new(null);
    private readonly ArcScopedState<float> _indicatorX = new(TrackInsetPx);
    private readonly ArcScopedState<float> _indicatorWidth = new(DefaultSlotWidthPx);
    private NodeId _trackNode = NodeId.None;
    private NodeId _pillNode = NodeId.None;
    private float _fromX = TrackInsetPx;
    private float _targetX = TrackInsetPx;
    private float _fromWidth = DefaultSlotWidthPx;
    private float _targetWidth = DefaultSlotWidthPx;
    private double _springElapsed;
    private bool _springSettled = true;
    private bool _hasInitialized;

    /// <summary>Spring preset controlling liquid pill glide feel (default <see cref="ArcSpring.Morph"/>).</summary>
    public ArcSpring SpringPreset { get; set; } = ArcSpring.Morph;

    /// <summary>Optional <see cref="AnimationController"/> driving GPU compositor glide transitions.</summary>
    public AnimationController? Animations { get; set; }

    /// <summary>Effective active tab key resolved from <see cref="ActiveKey"/> or first enabled tab.</summary>
    public string? EffectiveActiveKey => ResolveActiveKey(Items, ActiveKey ?? _uncontrolledKey.Value);

    /// <summary>Zero-based index of the active tab, or <c>-1</c> when empty.</summary>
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

    /// <summary>Current gliding pill X offset in logical pixels.</summary>
    public float IndicatorX => _indicatorX.Value;

    /// <summary>Current gliding pill width in logical pixels.</summary>
    public float IndicatorWidth => _indicatorWidth.Value;

    /// <summary>True when the liquid spring has settled at the target tab bounds.</summary>
    public bool IsSpringSettled => _springSettled;

    internal LiquidTabView[] TabViews
    {
        get
        {
            var items = Items;
            if (items is null || items.Count == 0) return Array.Empty<LiquidTabView>();

            var active = EffectiveActiveKey;
            var arr = new LiquidTabView[items.Count];
            for (var i = 0; i < items.Count; i++)
            {
                arr[i] = new LiquidTabView(i, string.Equals(items[i].Key, active, StringComparison.Ordinal), items[i]);
            }
            return arr;
        }
    }

    /// <summary>Selects the enabled tab matching <paramref name="key"/> and glides the liquid pill.</summary>
    public bool SelectTab(string key)
    {
        var items = Items;
        if (items is null || string.IsNullOrEmpty(key)) return false;

        ArcSpecialTabItem? target = null;
        for (var i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i].Key, key, StringComparison.Ordinal))
            {
                target = items[i];
                break;
            }
        }
        if (target is null || target.Disabled) return false;

        var prev = EffectiveActiveKey;
        _uncontrolledKey.Value = key;
        ActiveKey = key;
        if (!string.Equals(prev, key, StringComparison.Ordinal))
        {
            OnChange?.Invoke(key);
        }
        return true;
    }

    /// <summary>Advances the analytical liquid pill spring by <paramref name="deltaSeconds"/>.</summary>
    public bool StepSpring(double deltaSeconds)
    {
        if (_springSettled) return false;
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

        _indicatorX.Value = (float)(_fromX + (_targetX - _fromX) * progress);
        _indicatorWidth.Value = MathF.Max(28f, (float)(_fromWidth + (_targetWidth - _fromWidth) * progress));
        return true;
    }

    /// <summary>Immediately snaps the liquid pill to the active tab target bounds.</summary>
    public void SnapIndicator()
    {
        _indicatorX.Value = _targetX;
        _indicatorWidth.Value = _targetWidth;
        _springSettled = true;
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

        var hasMeasuredInitial = false;
        disposables.Add(new ReactiveEffect(() =>
        {
            var idx = ActiveIndex;
            _ = Items;
            if (!arena.IsAlive(rootNode)) return;
            UpdateIndicatorTarget(arena, idx);
            SyncSemantics(arena, rootNode);
            if (!hasMeasuredInitial && idx >= 0 && !HasMeasuredTabWidth(arena, idx))
            {
                hasMeasuredInitial = true;
                scheduler.PostToFrame(() =>
                {
                    if (arena.IsAlive(rootNode) && ActiveIndex >= 0)
                    {
                        _hasInitialized = false;
                        UpdateIndicatorTarget(arena, ActiveIndex);
                    }
                });
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_pillNode.IsNone)
            {
                (Animations ?? StyleResolver.GetAnimationController(arena))?.CancelAll(_pillNode);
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
        var token = ArcSpecialToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Tab,
            name: "Liquid Tab Bar",
            value: EffectiveActiveKey,
            isEnabled: true);
    }

    private void UpdateIndicatorTarget(NodeArena arena, int activeIdx)
    {
        if (activeIdx < 0)
        {
            _targetX = TrackInsetPx;
            _targetWidth = 0f;
            SnapIndicator();
            return;
        }

        ComputeTabBounds(arena, activeIdx, out var nextX, out var nextWidth);
        var prevX = _indicatorX.Peek();
        var prevWidth = _indicatorWidth.Peek();
        _fromX = prevX;
        _fromWidth = prevWidth;
        _targetX = nextX;
        _targetWidth = nextWidth;
        _springElapsed = 0.0;

        var motionEnabled = CurrentTheme.Alias.Map.Seed.Motion;
        if (!_hasInitialized || !motionEnabled)
        {
            _hasInitialized = true;
            SnapIndicator();
            return;
        }

        _springSettled = MathF.Abs(_targetX - _fromX) < 0.25f && MathF.Abs(_targetWidth - _fromWidth) < 0.25f;
        _indicatorX.Value = _targetX;
        _indicatorWidth.Value = _targetWidth;

        var controller = Animations ?? StyleResolver.GetAnimationController(arena);
        if (controller is not null && !_pillNode.IsNone && arena.IsAlive(_pillNode) && !_springSettled)
        {
            var durationMs = MathF.Max(140f, CurrentArcToken.DurationStandardMs);
            _ = controller.StartTransition(
                arena,
                _pillNode,
                AnimatableProperty.TranslateX,
                from: prevX,
                to: nextX,
                durationMs: durationMs,
                easing: ArcEasings.SpringMorph);
        }
    }

    private bool HasMeasuredTabWidth(NodeArena arena, int targetIndex)
    {
        if (_trackNode.IsNone || !arena.IsAlive(_trackNode)) return false;
        var btnIdx = 0;
        var child = arena.GetTopology(_trackNode).FirstChild;
        while (!child.IsNone)
        {
            if (child != _pillNode && arena.IsAlive(child))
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
                if (child != _pillNode && arena.IsAlive(child))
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

        x = TrackInsetPx + targetIndex * DefaultSlotWidthPx;
        width = DefaultSlotWidthPx;
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var items = Items;
        if (items is null || items.Count == 0) return;

        var key = (VirtualKey)evt.KeyCode;
        var cur = ActiveIndex;
        if (key == VirtualKey.Home)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (!items[i].Disabled)
                {
                    _ = SelectTab(items[i].Key);
                    evt.PreventDefault();
                    return;
                }
            }
            return;
        }
        if (key == VirtualKey.End)
        {
            for (var i = items.Count - 1; i >= 0; i--)
            {
                if (!items[i].Disabled)
                {
                    _ = SelectTab(items[i].Key);
                    evt.PreventDefault();
                    return;
                }
            }
            return;
        }

        var step = key switch
        {
            VirtualKey.Right => 1,
            VirtualKey.Left => -1,
            _ => 0
        };
        if (step == 0) return;

        var start = cur < 0 ? (step > 0 ? 0 : items.Count - 1) : (cur + step + items.Count) % items.Count;
        for (var attempt = 0; attempt < items.Count; attempt++)
        {
            var idx = (start + attempt * step + items.Count * 2) % items.Count;
            if (!items[idx].Disabled)
            {
                _ = SelectTab(items[idx].Key);
                evt.PreventDefault();
                return;
            }
        }
    }

    private static string? ResolveActiveKey(IReadOnlyList<ArcSpecialTabItem>? items, string? candidate)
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

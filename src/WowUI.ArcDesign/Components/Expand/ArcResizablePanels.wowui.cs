using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Split axis for <see cref="ArcResizablePanels"/>.</summary>
public enum ArcSplitOrientation : byte
{
    Horizontal = 0,
    Vertical = 1
}

/// <summary>
/// Two-pane split container with draggable divider, keyboard nudging, min/max clamping, and optional collapse toggle
/// (<c>ArcResizablePanels.wowui</c> + <c>ArcResizablePanels.wowui.cs</c>).
/// </summary>
public partial class ArcResizablePanels
{
    private const float DividerThicknessPx = 8f;
    private const float KeyboardStep = 0.05f;

    private readonly ArcScopedState<float> _ratio = new(0.5f);
    private readonly ArcScopedState<bool> _dragging = new(false);
    private readonly ArcScopedState<bool> _collapsed = new(false);
    private float _lastSyncedSplitRatio;
    private float _savedRatioBeforeCollapse = 0.5f;
    private float _dragStartCoord;
    private float _dragStartRatio;
    private int _capturedPointerId = -1;

    private NodeId _rootNode = NodeId.None;
    private NodeId _firstPaneNode = NodeId.None;
    private NodeId _dividerNode = NodeId.None;
    private NodeId _secondPaneNode = NodeId.None;

    /// <summary>Named slot rendered inside the first pane.</summary>
    public WowSlot? FirstSlot
    {
        get => GetSlot("first");
        set => SetSlot("first", value);
    }

    /// <summary>Named slot rendered inside the second pane.</summary>
    public WowSlot? SecondSlot
    {
        get => GetSlot("second");
        set => SetSlot("second", value);
    }

    /// <summary>First pane container node.</summary>
    public NodeId FirstPaneNode => _firstPaneNode;

    /// <summary>Second pane container node.</summary>
    public NodeId SecondPaneNode => _secondPaneNode;

    /// <summary>Draggable divider node.</summary>
    public NodeId DividerNode => _dividerNode;

    /// <summary>Current split ratio (<c>0.0</c> when collapsed, otherwise within <c>[MinRatio, MaxRatio]</c>).</summary>
    public float CurrentRatio => _ratio.Value;

    /// <summary>True while the divider is actively being dragged.</summary>
    public bool IsDragging => _dragging.Value;

    /// <summary>True when the first pane is collapsed via the collapse toggle.</summary>
    public bool IsCollapsed => _collapsed.Value;

    internal ArcIconName CollapseIconName => Orientation == ArcSplitOrientation.Vertical
        ? (_collapsed.Value ? ArcIconName.ChevronDown : ArcIconName.ChevronUp)
        : (_collapsed.Value ? ArcIconName.ChevronRight : ArcIconName.ChevronLeft);

    /// <summary>Sets the active split ratio clamped to configured <see cref="MinRatio"/>/<see cref="MaxRatio"/> bounds.</summary>
    public void SetSplitRatio(float ratio)
    {
        var clamped = ClampRatio(ratio);
        _collapsed.Value = false;
        if (MathF.Abs(_ratio.Peek() - clamped) > 0.0001f)
        {
            _ratio.Value = clamped;
            ApplyPaneLayout();
            OnSplitChange?.Invoke(clamped);
        }
    }

    /// <summary>Toggles collapse/restore on the first pane when <see cref="Collapsible"/> is enabled.</summary>
    public void ToggleCollapseFirst()
    {
        if (!Collapsible) return;
        if (!_collapsed.Peek())
        {
            _savedRatioBeforeCollapse = ClampRatio(_ratio.Peek());
            _collapsed.Value = true;
            _ratio.Value = 0f;
            ApplyPaneLayout();
            OnSplitChange?.Invoke(0f);
        }
        else
        {
            var restored = ClampRatio(_savedRatioBeforeCollapse);
            _collapsed.Value = false;
            _ratio.Value = restored;
            ApplyPaneLayout();
            OnSplitChange?.Invoke(restored);
        }
    }

    /// <summary>Begins dragging the divider at logical coordinate <paramref name="pointerCoord"/>.</summary>
    public void BeginDrag(float pointerCoord)
    {
        _dragging.Value = true;
        _dragStartCoord = pointerCoord;
        _dragStartRatio = _collapsed.Peek() ? 0f : _ratio.Peek();
    }

    /// <summary>Updates the active divider drag using logical coordinate <paramref name="pointerCoord"/>.</summary>
    public void UpdateDrag(float pointerCoord)
    {
        if (!_dragging.Peek()) return;
        var available = ResolveAvailableExtent();
        if (available <= 1f) return;

        var deltaRatio = (pointerCoord - _dragStartCoord) / available;
        var next = ClampRatio(_dragStartRatio + deltaRatio);
        if (_collapsed.Peek()) _collapsed.Value = false;
        if (MathF.Abs(_ratio.Peek() - next) > 0.0001f)
        {
            _ratio.Value = next;
            ApplyPaneLayout();
            OnSplitChange?.Invoke(next);
        }
    }

    /// <summary>Ends the active divider drag gesture.</summary>
    public void EndDrag()
    {
        if (_capturedPointerId >= 0 && MountedArena is { } arena && !_rootNode.IsNone && arena.IsAlive(_rootNode))
        {
            arena.ReleasePointerCapture(_rootNode, _capturedPointerId);
            _capturedPointerId = -1;
        }
        if (_dragging.Peek())
        {
            _dragging.Value = false;
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastSyncedSplitRatio = SplitRatio;
        var initial = ClampRatio(SplitRatio);
        _ratio.Value = initial;
        _savedRatioBeforeCollapse = initial;
        _ratio.Attach(ref disposables);
        _dragging.Attach(ref disposables);
        _collapsed.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var next = SplitRatio;
            if (MathF.Abs(next - _lastSyncedSplitRatio) > 0.0001f)
            {
                _lastSyncedSplitRatio = next;
                _collapsed.Value = false;
                _ratio.Value = ClampRatio(next);
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = _ratio.Value;
            _ = _dragging.Value;
            _ = _collapsed.Value;
            _ = Orientation;
            ApplyPaneLayout();
        }, scheduler));

        if (!_rootNode.IsNone && arena.IsAlive(_rootNode))
        {
            var container = _rootNode;
            void OnLostCapture(RoutedEvent _) => EndDrag();
            arena.AddEventListener(container, EventKind.LostPointerCapture, OnLostCapture);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(container))
                {
                    arena.RemoveEventListener(container, EventKind.LostPointerCapture, OnLostCapture);
                }
            }));
        }

        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Resizable Panels");
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        ApplyPaneLayout();
    }

    private float ClampRatio(float raw)
    {
        var lo = Math.Clamp(float.IsFinite(MinRatio) ? MinRatio : 0.1f, 0.05f, 0.95f);
        var hi = Math.Clamp(float.IsFinite(MaxRatio) ? MaxRatio : 0.9f, lo, 0.95f);
        var safe = float.IsFinite(raw) ? raw : 0.5f;
        return Math.Clamp(safe, lo, hi);
    }

    private float ResolveAvailableExtent()
    {
        var isVertical = Orientation == ArcSplitOrientation.Vertical;
        if (MountedArena is { } arena && !_rootNode.IsNone && arena.IsAlive(_rootNode))
        {
            var contentBox = arena.GetBoxModel(_rootNode).ContentBox;
            var measured = isVertical ? contentBox.Height : contentBox.Width;
            if (measured > DividerThicknessPx + 1f)
            {
                return measured - DividerThicknessPx;
            }
        }
        var fallback = float.IsFinite(ContainerSizePx) && ContainerSizePx > DividerThicknessPx + 1f ? ContainerSizePx : 600f;
        return fallback - DividerThicknessPx;
    }

    private void ApplyPaneLayout()
    {
        if (MountedArena is not { } arena || _firstPaneNode.IsNone || !arena.IsAlive(_firstPaneNode))
        {
            return;
        }

        var isVertical = Orientation == ArcSplitOrientation.Vertical;
        var ratio = Math.Clamp(_ratio.Peek(), 0f, 1f);
        var percent = ratio * 100f;

        ref var firstExt = ref LayoutStyleTable.Edit(arena, _firstPaneNode);
        firstExt.FlexBasis = LayoutLength.Percent(percent);
        firstExt.HasFlexShrink = true;
        firstExt.FlexShrink = 0f;
        if (isVertical)
        {
            firstExt.Height = LayoutLength.Percent(percent);
            firstExt.Width = LayoutLength.Auto;
        }
        else
        {
            firstExt.Width = LayoutLength.Percent(percent);
            firstExt.Height = LayoutLength.Auto;
        }
        arena.MarkDirty(_firstPaneNode, DirtyFlags.Layout);
    }

    private void HandleDividerPointerDown(RoutedEvent evt)
    {
        var coord = Orientation == ArcSplitOrientation.Vertical ? evt.PointerY : evt.PointerX;
        BeginDrag(coord);
        if (MountedArena is { } arena && !_rootNode.IsNone && arena.IsAlive(_rootNode))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(_rootNode, evt.PointerId);
        }
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        if (!_dragging.Peek()) return;
        var coord = Orientation == ArcSplitOrientation.Vertical ? evt.PointerY : evt.PointerX;
        UpdateDrag(coord);
    }

    private void HandlePointerUp(RoutedEvent _) => EndDrag();
    private void HandlePointerCancel(RoutedEvent _) => EndDrag();

    private static void StopCollapsePointerDown(RoutedEvent evt) => evt.StopPropagation();

    private void HandleCollapseClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        ToggleCollapseFirst();
    }

    private void HandleDividerKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        var isVertical = Orientation == ArcSplitOrientation.Vertical;
        if ((!isVertical && key == VirtualKey.Left) || (isVertical && key == VirtualKey.Up))
        {
            evt.PreventDefault();
            SetSplitRatio(_ratio.Peek() - KeyboardStep);
        }
        else if ((!isVertical && key == VirtualKey.Right) || (isVertical && key == VirtualKey.Down))
        {
            evt.PreventDefault();
            SetSplitRatio(_ratio.Peek() + KeyboardStep);
        }
    }
}

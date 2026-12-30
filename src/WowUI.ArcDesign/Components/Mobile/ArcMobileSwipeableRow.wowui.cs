using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Mobile touch-swipeable list row (<c>ArcMobileSwipeableRow.wowui</c> + <c>ArcMobileSwipeableRow.wowui.cs</c>)
/// revealing touch-sized leading or trailing action buttons via horizontal swipe gesture,
/// <see cref="ToggleReveal"/>, or keyboard arrows.
/// </summary>
public partial class ArcMobileSwipeableRow
{
    private const float SwipeThresholdPx = 36f;

    private readonly ArcScopedState<bool> _showingLeading = new(false);
    private NodeId _contentNode = NodeId.None;
    private bool _dragging;
    private int _capturedPointerId = -1;
    private float _dragStartX;
    private float _lastDragX;

    private bool HasLeadingAction => !string.IsNullOrEmpty(LeadingActionLabel);
    private bool HasTrailingAction => !string.IsNullOrEmpty(TrailingActionLabel);

    private bool ShowLeadingAction => Revealed && HasLeadingAction && (_showingLeading.Value || !HasTrailingAction);
    private bool ShowTrailingAction => Revealed && HasTrailingAction && !_showingLeading.Value;

    /// <summary>Toggles revealed state of the row's swipe action tray.</summary>
    public void ToggleReveal()
    {
        if (Revealed)
        {
            _showingLeading.Value = false;
            Revealed = false;
            return;
        }

        _showingLeading.Value = !HasTrailingAction && HasLeadingAction;
        Revealed = true;
    }

    /// <summary>Reveals the leading action button when <see cref="LeadingActionLabel"/> is configured.</summary>
    public void RevealLeading()
    {
        if (!HasLeadingAction) return;
        _showingLeading.Value = true;
        Revealed = true;
    }

    /// <summary>Reveals the trailing action button when <see cref="TrailingActionLabel"/> is configured.</summary>
    public void RevealTrailing()
    {
        if (!HasTrailingAction) return;
        _showingLeading.Value = false;
        Revealed = true;
    }

    /// <summary>Collapses any revealed action button.</summary>
    public void Close()
    {
        _showingLeading.Value = false;
        Revealed = false;
    }

    /// <summary>Invokes <see cref="OnLeadingAction"/> and closes the revealed tray.</summary>
    public void TriggerLeadingAction()
    {
        OnLeadingAction?.Invoke();
        Close();
    }

    /// <summary>Invokes <see cref="OnTrailingAction"/> and closes the revealed tray.</summary>
    public void TriggerTrailingAction()
    {
        OnTrailingAction?.Invoke();
        Close();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _showingLeading.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Revealed;
            _ = LeadingActionLabel;
            _ = TrailingActionLabel;
            _ = _showingLeading.Value;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcMobileToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.ListItem,
            name: "Swipeable row",
            value: Revealed ? (ShowLeadingAction ? "Leading" : "Trailing") : "Closed",
            isEnabled: true,
            isFocusable: true);
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (evt.PointerButton != 0) return;
        _dragging = true;
        _dragStartX = evt.PointerX;
        _lastDragX = evt.PointerX;
        var captureTarget = !_contentNode.IsNone ? _contentNode : RootNode;
        if (MountedArena is { } arena && !captureTarget.IsNone && arena.IsAlive(captureTarget))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(captureTarget, evt.PointerId);
        }
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        if (!_dragging) return;
        _lastDragX = evt.PointerX;
    }

    private void HandlePointerUp(RoutedEvent evt)
    {
        // Leave the drag first: releasing capture synchronously raises LostPointerCapture, which also clears _dragging.
        var wasDragging = _dragging;
        _dragging = false;
        ReleaseRowCapture();
        if (!wasDragging) return;
        var endX = evt.PointerX != 0f || _lastDragX == 0f ? evt.PointerX : _lastDragX;
        var deltaX = endX - _dragStartX;

        if (deltaX <= -SwipeThresholdPx)
        {
            if (ShowLeadingAction) Close();
            else RevealTrailing();
        }
        else if (deltaX >= SwipeThresholdPx)
        {
            if (ShowTrailingAction) Close();
            else RevealLeading();
        }
    }

    private void HandlePointerCancel()
    {
        _dragging = false;
        ReleaseRowCapture();
    }

    private void ReleaseRowCapture()
    {
        var pointerId = _capturedPointerId;
        _capturedPointerId = -1;
        var captureTarget = !_contentNode.IsNone ? _contentNode : RootNode;
        if (pointerId >= 0 && MountedArena is { } arena && !captureTarget.IsNone && arena.IsAlive(captureTarget))
        {
            arena.ReleasePointerCapture(captureTarget, pointerId);
        }
    }

    private void HandleLostPointerCapture()
    {
        _capturedPointerId = -1;
        _dragging = false;
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Left)
        {
            evt.PreventDefault();
            if (ShowLeadingAction) Close();
            else RevealTrailing();
        }
        else if (key == VirtualKey.Right)
        {
            evt.PreventDefault();
            if (ShowTrailingAction) Close();
            else RevealLeading();
        }
        else if (key == VirtualKey.Escape && Revealed)
        {
            evt.PreventDefault();
            Close();
        }
    }

    private void HandleLeadingKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            TriggerLeadingAction();
        }
    }

    private void HandleTrailingKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            TriggerTrailingAction();
        }
    }
}

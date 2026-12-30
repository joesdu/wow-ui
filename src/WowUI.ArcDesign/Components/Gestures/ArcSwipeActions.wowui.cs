using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Revealed action tray side for <see cref="ArcSwipeActions"/>.</summary>
public enum ArcSwipeSide : byte
{
    None = 0,
    Leading = 1,
    Trailing = 2
}

/// <summary>Action button descriptor revealed on the leading or trailing side of <see cref="ArcSwipeActions"/>.</summary>
public sealed record ArcSwipeAction(
    string Key,
    string Label,
    ArcIconName Icon = ArcIconName.None,
    ArcStatus Status = ArcStatus.Default,
    bool CloseOnTrigger = true);

/// <summary>
/// Swipeable and keyboard-revealable action row (<c>ArcSwipeActions.wowui</c> + <c>ArcSwipeActions.wowui.cs</c>)
/// supporting leading and trailing semantic action trays, pointer drag threshold detection, and default slot content.
/// </summary>
public partial class ArcSwipeActions
{
    private readonly ArcScopedState<IReadOnlyList<ArcSwipeAction>> _leadingActions = new([]);
    private readonly ArcScopedState<IReadOnlyList<ArcSwipeAction>> _trailingActions = new([]);

    private NodeId _contentNode = NodeId.None;
    private bool _isDragging;
    private int _capturedPointerId = -1;
    private float _dragStartX;
    private float _lastDragX;

    /// <summary>Action buttons revealed when swiping right (leading side).</summary>
    public IReadOnlyList<ArcSwipeAction> LeadingActions
    {
        get => _leadingActions.Value;
        set => _leadingActions.Value = value ?? [];
    }

    /// <summary>Action buttons revealed when swiping left (trailing side).</summary>
    public IReadOnlyList<ArcSwipeAction> TrailingActions
    {
        get => _trailingActions.Value;
        set => _trailingActions.Value = value ?? [];
    }

    /// <summary>Opens the leading action tray when at least one leading action is configured.</summary>
    public void RevealLeading()
    {
        if (_leadingActions.Peek().Count > 0)
        {
            RevealedSide = ArcSwipeSide.Leading;
        }
    }

    /// <summary>Opens the trailing action tray when at least one trailing action is configured.</summary>
    public void RevealTrailing()
    {
        if (_trailingActions.Peek().Count > 0)
        {
            RevealedSide = ArcSwipeSide.Trailing;
        }
    }

    /// <summary>Closes any open action tray.</summary>
    public void Close()
    {
        RevealedSide = ArcSwipeSide.None;
    }

    /// <summary>Executes <paramref name="action"/> via <see cref="OnAction"/> and closes the tray when <see cref="ArcSwipeAction.CloseOnTrigger"/> is true.</summary>
    public void TriggerAction(ArcSwipeAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        OnAction?.Invoke(action);
        if (action.CloseOnTrigger)
        {
            RevealedSide = ArcSwipeSide.None;
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _leadingActions.Attach(ref disposables);
        _trailingActions.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = RevealedSide;
            _ = _leadingActions.Value;
            _ = _trailingActions.Value;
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
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Swipe actions",
            value: RevealedSide.ToString(),
            isEnabled: true,
            isFocusable: true);
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (evt.PointerButton != 0) return;
        _isDragging = true;
        _dragStartX = evt.PointerX;
        _lastDragX = evt.PointerX;
        if (MountedArena is { } arena && !_contentNode.IsNone && arena.IsAlive(_contentNode))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(_contentNode, evt.PointerId);
        }
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        if (!_isDragging) return;
        _lastDragX = evt.PointerX;
    }

    private void HandlePointerUp(RoutedEvent evt)
    {
        if (!_isDragging) return;
        ReleaseDragCapture();
        _isDragging = false;
        var deltaX = (evt.PointerX != 0f || _lastDragX == 0f ? evt.PointerX : _lastDragX) - _dragStartX;
        var threshold = SwipeThresholdPx > 0f ? SwipeThresholdPx : 36f;

        if (deltaX >= threshold)
        {
            if (RevealedSide == ArcSwipeSide.Trailing)
            {
                Close();
            }
            else
            {
                RevealLeading();
            }
        }
        else if (deltaX <= -threshold)
        {
            if (RevealedSide == ArcSwipeSide.Leading)
            {
                Close();
            }
            else
            {
                RevealTrailing();
            }
        }
    }

    private void HandlePointerCancel()
    {
        ReleaseDragCapture();
        _isDragging = false;
    }

    private void ReleaseDragCapture()
    {
        if (_capturedPointerId >= 0 && MountedArena is { } arena && !_contentNode.IsNone && arena.IsAlive(_contentNode))
        {
            arena.ReleasePointerCapture(_contentNode, _capturedPointerId);
        }
        _capturedPointerId = -1;
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Right)
        {
            evt.PreventDefault();
            if (RevealedSide == ArcSwipeSide.Trailing) Close();
            else RevealLeading();
        }
        else if (key == VirtualKey.Left)
        {
            evt.PreventDefault();
            if (RevealedSide == ArcSwipeSide.Leading) Close();
            else RevealTrailing();
        }
        else if (key == VirtualKey.Escape && RevealedSide != ArcSwipeSide.None)
        {
            evt.PreventDefault();
            Close();
        }
    }

    private void HandleActionKeyDown(RoutedEvent evt, ArcSwipeAction action)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            TriggerAction(action);
        }
    }
}

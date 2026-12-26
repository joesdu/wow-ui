using WowUI.Core;
using WowUI.Hosting;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Desktop;

/// <summary>
/// Routes native window pointer, wheel, keyboard and text events into the WowUI node tree: hit testing, hover/active
/// state, focus and Tab navigation, overlay light-dismiss, click synthesis and cursor feedback.
/// </summary>
public sealed class WowUIDesktopInputRouter
{
    private const float PixelsPerWheelNotch = 64f;

    private readonly WowUIContext _context;
    private readonly RenderFramePipeline _pipeline;
    private readonly IReadOnlyList<IWowUIDesignSystem> _designSystems;
    private readonly INativeDesktopWindow _window;
    private readonly ReactiveScheduler? _scopedScheduler;
    private readonly DragDropCoordinator _dragDrop;

    private NodeId _hoveredNode = NodeId.None;
    private NodeId _pressedNode = NodeId.None;
    private NodeId _activeStateNode = NodeId.None;

    public WowUIDesktopInputRouter(
        WowUIContext context,
        RenderFramePipeline pipeline,
        INativeDesktopWindow window,
        IReadOnlyList<IWowUIDesignSystem> designSystems)
        : this(context, pipeline, window, designSystems, scopedScheduler: null)
    {
    }

    internal WowUIDesktopInputRouter(
        WowUIContext context,
        RenderFramePipeline pipeline,
        INativeDesktopWindow window,
        IReadOnlyList<IWowUIDesignSystem> designSystems,
        ReactiveScheduler? scopedScheduler)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(designSystems);
        _context = context;
        _pipeline = pipeline;
        _window = window;
        _designSystems = designSystems;
        _scopedScheduler = scopedScheduler;
        _dragDrop = new DragDropCoordinator(context.Arena, (x, y) => context.Layout.HitTest(context.Arena, context.Root, x, y), context.Root);
    }

    /// <summary>Optional predicate returning <see langword="true"/> when input to this window is suppressed (e.g. an active modal child window).</summary>
    internal Func<bool>? IsInputBlocked { get; set; }

    /// <summary>Optional fallback key event target node (e.g. mounted root component node) used when <see cref="FocusManager.FocusedNode"/> is unset.</summary>
    internal NodeId FallbackKeyTargetNode { get; set; } = NodeId.None;

    /// <summary>Optional Debug-only developer tools hook for F12 toggle, Ctrl+Shift+C element picker, and panel scrolling.</summary>
    internal IWowUIDeveloperToolsAttachment? DeveloperToolsHook { get; set; }

    /// <summary>Most recently hovered node.</summary>
    public NodeId HoveredNode => _hoveredNode;

    /// <summary>Node pressed during the active pointer gesture.</summary>
    public NodeId PressedNode => _pressedNode;

    /// <summary>Per-window drag-and-drop coordinator handling internal cross-node drags and OS external drops.</summary>
    public DragDropCoordinator DragDrop => _dragDrop;

    private NodeArena Arena => _context.Arena;
    private NodeId Root => _context.Root;

    internal void Attach()
    {
        _window.PointerMoved += OnPointerMoved;
        _window.PointerExited += OnPointerExited;
        _window.PointerDown += OnPointerDown;
        _window.PointerUp += OnPointerUp;
        _window.PointerDoubleClick += OnPointerDoubleClick;
        _window.PointerButtonDown += OnPointerButtonDown;
        _window.PointerButtonUp += OnPointerButtonUp;
        _window.PointerButtonDoubleClick += OnPointerButtonDoubleClick;
        _window.PointerCaptureLost += OnPointerCaptureLost;
        _window.MouseWheel += OnMouseWheel;
        _window.VirtualKeyDown += OnVirtualKeyDown;
        _window.VirtualKeyUp += OnVirtualKeyUp;
        _window.TextInput += OnTextInput;
        _window.ExternalDragDrop += OnExternalDragDrop;
    }

    internal void Detach()
    {
        _window.PointerMoved -= OnPointerMoved;
        _window.PointerExited -= OnPointerExited;
        _window.PointerDown -= OnPointerDown;
        _window.PointerUp -= OnPointerUp;
        _window.PointerDoubleClick -= OnPointerDoubleClick;
        _window.PointerButtonDown -= OnPointerButtonDown;
        _window.PointerButtonUp -= OnPointerButtonUp;
        _window.PointerButtonDoubleClick -= OnPointerButtonDoubleClick;
        _window.PointerCaptureLost -= OnPointerCaptureLost;
        _window.MouseWheel -= OnMouseWheel;
        _window.VirtualKeyDown -= OnVirtualKeyDown;
        _window.VirtualKeyUp -= OnVirtualKeyUp;
        _window.TextInput -= OnTextInput;
        _window.ExternalDragDrop -= OnExternalDragDrop;
    }

    internal void CancelActiveInteraction()
    {
        using var scope = EnterScope();
        _ = _dragDrop.CancelActiveDrag();
        var active = _activeStateNode;
        _pressedNode = NodeId.None;
        _activeStateNode = NodeId.None;
        _window.ReleasePointer();
        if (IsAlive(active)) Arena.SetStateFlag(active, ElementStateFlags.Active, false);
        if (IsAlive(_hoveredNode))
        {
            Arena.UpdatePointerHover(NodeId.None, 0f, 0f);
            _hoveredNode = NodeId.None;
            _window.SetCursor(CursorKind.Default);
        }
        Invalidate();
    }

    public void OnPointerMoved(float x, float y)
    {
        if (IsInputBlocked?.Invoke() == true) return;
        using var scope = EnterScope();
        var hit = _context.Layout.HitTest(Arena, Root, x, y);
        if (_dragDrop.OnPointerMove(hit, x, y))
        {
            _window.SetCursor(MapDragCursor(_dragDrop.CurrentEffect));
            Invalidate();
            return;
        }

        var notificationsBefore = _context.Scheduler.TotalNotifications;
        var activeCountBefore = Arena.ActiveCount;
        var modifiers = _window.CurrentModifiers;
        if (IsAlive(_pressedNode))
        {
            Arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, _pressedNode) { PointerX = x, PointerY = y, Modifiers = modifiers });
            Invalidate();
        }
        else if (IsAlive(hit))
        {
            Arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, hit) { PointerX = x, PointerY = y, Modifiers = modifiers });
        }

        if (hit != _hoveredNode)
        {
            Arena.UpdatePointerHover(hit, x, y);
            _hoveredNode = hit;
            _window.SetCursor(IsAlive(hit) ? ResolveCursor(hit) : CursorKind.Default);
            var stats = StyleResolver.ResolveDirtyTree(Arena, Root);
            if (stats.Impact != StyleChangeImpact.None)
            {
                _pipeline.RequestFrame();
            }
        }

        if (_context.Scheduler.TotalNotifications != notificationsBefore
            || _context.Scheduler.HasPendingFrameActions
            || Arena.ActiveCount != activeCountBefore
            || Arena.GetDirty(Root) != DirtyFlags.None)
        {
            _pipeline.RequestFrame();
        }

        if (WowUIDesktopFeatureSwitches.IsDevToolsSupported && DeveloperToolsHook is not null)
        {
            _ = DeveloperToolsHook.HandlePointerMoved(hit);
        }
    }

    public void OnPointerExited()
    {
        if (IsInputBlocked?.Invoke() == true) return;
        using var scope = EnterScope();
        if (!IsAlive(_hoveredNode)) return;
        Arena.UpdatePointerHover(NodeId.None, -1f, -1f);
        _hoveredNode = NodeId.None;
        _window.SetCursor(CursorKind.Default);
        Invalidate();
    }

    public void OnPointerDown(float x, float y)
    {
        if (IsInputBlocked?.Invoke() == true) return;
        using var scope = EnterScope();

        if (WowUIDesktopFeatureSwitches.IsDevToolsSupported && DeveloperToolsHook is not null)
        {
            var pickHit = _context.Layout.HitTest(Arena, Root, x, y);
            if (DeveloperToolsHook.HandlePointerDown(pickHit))
            {
                Invalidate();
                return;
            }
        }

        if (_context.Overlays.HandlePointerDown(x, y))
        {
            Invalidate();
            return;
        }

        var hit = _context.Layout.HitTest(Arena, Root, x, y);
        _pressedNode = hit;
        if (!IsAlive(hit)) return;

        _window.CapturePointer();
        var focusTarget = FindNearestFocusable(hit);
        if (focusTarget.IsNone) focusTarget = FindContainedFocusableInput(hit);
        _activeStateNode = focusTarget.IsNone ? hit : focusTarget;
        Arena.SetStateFlag(_activeStateNode, ElementStateFlags.Active, true);
        if (focusTarget.IsNone) _context.Focus.ClearFocus();
        else _context.Focus.Focus(focusTarget, FocusOrigin.PointerInput);

        var modifiers = _window.CurrentModifiers;
        Arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, hit) { PointerX = x, PointerY = y, PointerButton = 0, Modifiers = modifiers });
        _dragDrop.OnPointerDown(hit, x, y);
        Invalidate();
    }

    public void OnPointerDoubleClick(float x, float y)
        => OnPointerButtonDoubleClick(new DesktopPointerEvent(x, y, Button: 0, Modifiers: _window.CurrentModifiers, ClickCount: 2));

    public void OnPointerButtonDown(DesktopPointerEvent evt)
    {
        if (evt.Button == 0)
        {
            OnPointerDown(evt.LogicalX, evt.LogicalY);
            return;
        }
        if (IsInputBlocked?.Invoke() == true) return;
        using var scope = EnterScope();

        if (_context.Overlays.HandlePointerDown(evt.LogicalX, evt.LogicalY))
        {
            Invalidate();
            // Right-clicking outside an open menu closes it and allows opening a new context menu at the target.
            if (evt.Button != 2) return;
        }

        var hit = _context.Layout.HitTest(Arena, Root, evt.LogicalX, evt.LogicalY);
        if (!IsAlive(hit)) return;

        Arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, hit)
        {
            PointerX = evt.LogicalX,
            PointerY = evt.LogicalY,
            PointerButton = evt.Button,
            ClickCount = evt.ClickCount,
            Modifiers = evt.Modifiers
        });
        Invalidate();
    }

    public void OnPointerButtonUp(DesktopPointerEvent evt)
    {
        if (evt.Button == 0)
        {
            OnPointerUp(evt.LogicalX, evt.LogicalY);
            return;
        }
        if (IsInputBlocked?.Invoke() == true) return;
        using var scope = EnterScope();

        var hit = _context.Layout.HitTest(Arena, Root, evt.LogicalX, evt.LogicalY);
        if (!IsAlive(hit)) return;

        Arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, hit)
        {
            PointerX = evt.LogicalX,
            PointerY = evt.LogicalY,
            PointerButton = evt.Button,
            ClickCount = evt.ClickCount,
            Modifiers = evt.Modifiers
        });
        Invalidate();
    }

    public void OnPointerButtonDoubleClick(DesktopPointerEvent evt)
    {
        if (IsInputBlocked?.Invoke() == true) return;
        using var scope = EnterScope();

        var hit = _context.Layout.HitTest(Arena, Root, evt.LogicalX, evt.LogicalY);
        if (!IsAlive(hit)) return;

        Arena.DispatchEvent(new RoutedEvent(EventKind.DoubleClick, hit)
        {
            PointerX = evt.LogicalX,
            PointerY = evt.LogicalY,
            PointerButton = evt.Button,
            ClickCount = Math.Max(2, evt.ClickCount),
            Modifiers = evt.Modifiers
        });
        Invalidate();
    }

    public void OnPointerUp(float x, float y)
    {
        if (IsInputBlocked?.Invoke() == true) return;
        using var scope = EnterScope();
        if (WowUIDesktopFeatureSwitches.IsDevToolsSupported && DeveloperToolsHook is not null && DeveloperToolsHook.HandlePointerUp())
        {
            return;
        }
        // Clear capture state before ReleasePointer(): Win32 ReleaseCapture() synchronously raises PointerCaptureLost.
        var released = _pressedNode;
        var active = _activeStateNode;
        _pressedNode = NodeId.None;
        _activeStateNode = NodeId.None;
        var hit = _context.Layout.HitTest(Arena, Root, x, y);
        var endedDrag = _dragDrop.OnPointerUp(hit, x, y);
        _window.ReleasePointer();

        if (IsAlive(active)) Arena.SetStateFlag(active, ElementStateFlags.Active, false);
        if (endedDrag)
        {
            _window.SetCursor(IsAlive(hit) ? ResolveCursor(hit) : CursorKind.Default);
            if (IsAlive(released))
            {
                Arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, released) { PointerX = x, PointerY = y });
            }
            Invalidate();
            return;
        }
        if (!IsAlive(released)) return;

        var modifiers = _window.CurrentModifiers;
        Arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, released) { PointerX = x, PointerY = y, PointerButton = 0, Modifiers = modifiers });
        var clickTarget = FindCommonAncestor(released, hit);
        if (clickTarget != Root && IsAlive(clickTarget))
        {
            Arena.DispatchEvent(new RoutedEvent(EventKind.Click, clickTarget) { PointerX = x, PointerY = y, PointerButton = 0, Modifiers = modifiers });
        }
        Invalidate();
    }

    public void OnPointerCaptureLost()
    {
        using var scope = EnterScope();
        _ = _dragDrop.CancelActiveDrag();
        var captured = _pressedNode;
        var active = _activeStateNode;
        _pressedNode = NodeId.None;
        _activeStateNode = NodeId.None;
        if (IsAlive(active)) Arena.SetStateFlag(active, ElementStateFlags.Active, false);
        if (!IsAlive(captured)) return;
        Arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, captured));
        Invalidate();
    }

    public void OnMouseWheel(MouseWheelEvent wheel)
    {
        if (IsInputBlocked?.Invoke() == true) return;
        using var scope = EnterScope();
        var hit = _context.Layout.HitTest(Arena, Root, wheel.LogicalX, wheel.LogicalY);
        if (!IsAlive(hit)) return;
        if (WowUIDesktopFeatureSwitches.IsDevToolsSupported && DeveloperToolsHook is not null && DeveloperToolsHook.HandleMouseWheel(wheel, hit))
        {
            return;
        }
        var scrollEvt = new RoutedEvent(EventKind.Scroll, hit)
        {
            PointerX = wheel.LogicalX,
            PointerY = wheel.LogicalY,
            DeltaX = wheel.DeltaX * PixelsPerWheelNotch,
            DeltaY = -wheel.DeltaY * PixelsPerWheelNotch
        };
        Arena.DispatchEvent(scrollEvt);
        if (!scrollEvt.IsDefaultPrevented && !scrollEvt.IsPropagationStopped)
        {
            TryPerformDefaultWheelScroll(hit, scrollEvt.DeltaX, scrollEvt.DeltaY);
        }
        if (_context.Overlays.HasOpenOverlays)
        {
            _ = _context.Overlays.SyncActiveAnchors(new LayoutRect(0f, 0f, _window.LogicalWidth, _window.LogicalHeight));
        }
        _pipeline.RequestFrame();
    }

    public void OnVirtualKeyDown(VirtualKey key, KeyModifiers modifiers)
    {
        if (IsInputBlocked?.Invoke() == true) return;
        using var scope = EnterScope();
        if (WowUIDesktopFeatureSwitches.IsDevToolsSupported && DeveloperToolsHook is not null && DeveloperToolsHook.HandleKeyDown(key, modifiers))
        {
            Invalidate();
            return;
        }
        if (key == VirtualKey.Escape && _dragDrop.CancelActiveDrag())
        {
            _window.SetCursor(CursorKind.Default);
            Invalidate();
            return;
        }
        if (key == VirtualKey.Escape && _context.Overlays.HandleKeyDown(VirtualKey.Escape, modifiers))
        {
            Invalidate();
            return;
        }

        if (key == VirtualKey.Tab)
        {
            _ = (modifiers & KeyModifiers.Shift) == 0
                ? _context.Focus.MoveFocusNext(Root)
                : _context.Focus.MoveFocusPrevious(Root);
            Invalidate();
            return;
        }

        var target = ResolveKeyEventTarget();
        if (!IsAlive(target)) return;
        Arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, target) { KeyCode = (ushort)key, Modifiers = modifiers });
        Invalidate();
    }

    public void OnVirtualKeyUp(VirtualKey key, KeyModifiers modifiers)
    {
        if (IsInputBlocked?.Invoke() == true) return;
        using var scope = EnterScope();
        var target = ResolveKeyEventTarget();
        if (!IsAlive(target)) return;
        Arena.DispatchEvent(new RoutedEvent(EventKind.KeyUp, target) { KeyCode = (ushort)key, Modifiers = modifiers });
        Invalidate();
    }

    private NodeId ResolveKeyEventTarget()
    {
        var focused = _context.Focus.FocusedNode;
        if (IsAlive(focused)) return focused;
        if (IsAlive(FallbackKeyTargetNode)) return FallbackKeyTargetNode;
        return Root;
    }

    public void OnTextInput(string text)
    {
        if (IsInputBlocked?.Invoke() == true) return;
        using var scope = EnterScope();
        var focused = _context.Focus.FocusedNode;
        if (!IsAlive(focused) || string.IsNullOrEmpty(text)) return;
        Arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, focused) { Text = text, IsIncrementalTextInput = true });
        Invalidate();
    }

    /// <summary>Routes external OS drag-and-drop events (Win32 <c>IDropTarget</c>, macOS <c>NSDraggingDestination</c>, Linux Wayland/X11) into the WowUI node tree.</summary>
    public void OnExternalDragDrop(ExternalDragEventArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (IsInputBlocked?.Invoke() == true)
        {
            args.ResultEffect = DragDropEffect.None;
            return;
        }

        using var scope = EnterScope();
        switch (args.Phase)
        {
            case ExternalDragPhase.Enter:
                args.ResultEffect = _dragDrop.HandleExternalDragEnter(args.LogicalX, args.LogicalY, args.Data, args.Modifiers);
                break;
            case ExternalDragPhase.Over:
                args.ResultEffect = _dragDrop.HandleExternalDragOver(args.LogicalX, args.LogicalY, args.Data, args.Modifiers);
                break;
            case ExternalDragPhase.Leave:
                _dragDrop.HandleExternalDragLeave();
                args.ResultEffect = DragDropEffect.None;
                break;
            case ExternalDragPhase.Drop:
                args.ResultEffect = _dragDrop.HandleExternalDrop(args.LogicalX, args.LogicalY, args.Data, args.Modifiers);
                break;
        }
        Invalidate();
    }

    private static CursorKind MapDragCursor(DragDropEffect effect) => effect switch
    {
        DragDropEffect.None => CursorKind.NotAllowed,
        DragDropEffect.Move => CursorKind.Move,
        DragDropEffect.Copy => CursorKind.Hand,
        DragDropEffect.Link => CursorKind.Hand,
        _ => CursorKind.Move
    };

    private ReactiveSchedulerScope EnterScope() => _scopedScheduler is not null ? _scopedScheduler.EnterScope() : default;

    private void Invalidate()
    {
        StyleResolver.ResolveDirtyTree(Arena, Root);
        _pipeline.RequestFrame();
    }

    private void TryPerformDefaultWheelScroll(NodeId startNode, float deltaX, float deltaY)
    {
        var cur = startNode;
        while (IsAlive(cur))
        {
            var ext = LayoutStyleTable.GetStyle(Arena, cur);
            if (ext.IsScrollContainer)
            {
                var applyDx = ext.IsScrollableX ? deltaX : 0f;
                var applyDy = ext.IsScrollableY ? deltaY : 0f;
                if ((applyDx != 0f || applyDy != 0f)
                    && LayoutStyleTable.ScrollBy(Arena, cur, applyDx, applyDy))
                {
                    return;
                }
            }
            cur = Arena.GetTopology(cur).Parent;
        }
    }

    private bool IsAlive(NodeId node) => !node.IsNone && Arena.IsAlive(node);

    private CursorKind ResolveCursor(NodeId hit)
    {
        if (WowUIDesktopFeatureSwitches.IsDevToolsSupported && DeveloperToolsHook is not null && DeveloperToolsHook.ResolveCursor(hit) is { } devCursor)
        {
            return devCursor;
        }
        for (var i = 0; i < _designSystems.Count; i++)
        {
            if (_designSystems[i].ResolveCursor(Arena, hit) is { } custom) return custom;
        }

        var cur = hit;
        while (IsAlive(cur))
        {
            var tag = Arena.GetTag(cur);
            if (tag == ElementTag.Input) return CursorKind.Text;
            if (tag == ElementTag.Button) return CursorKind.Hand;
            if (HasDirectFocusableInputChild(cur)) return CursorKind.Text;
            if (Arena.IsFocusable(cur)) return CursorKind.Hand;
            cur = Arena.GetTopology(cur).Parent;
        }
        return CursorKind.Default;
    }

    private NodeId FindNearestFocusable(NodeId node)
    {
        var cur = node;
        while (IsAlive(cur))
        {
            if (Arena.IsFocusable(cur)) return cur;
            cur = Arena.GetTopology(cur).Parent;
        }
        return NodeId.None;
    }

    private NodeId FindCommonAncestor(NodeId a, NodeId b)
    {
        if (a == b) return a;
        if (!IsAlive(a) || !IsAlive(b)) return NodeId.None;
        var curA = a;
        while (IsAlive(curA))
        {
            var curB = b;
            while (IsAlive(curB))
            {
                if (curA == curB) return curA;
                curB = Arena.GetTopology(curB).Parent;
            }
            curA = Arena.GetTopology(curA).Parent;
        }
        return NodeId.None;
    }

    // Clicking padding or a prefix inside an input wrapper focuses its inner <input>.
    private NodeId FindContainedFocusableInput(NodeId node)
    {
        var cur = node;
        for (var depth = 0; depth < 3 && IsAlive(cur); depth++)
        {
            var child = FindDirectFocusableInputChild(cur);
            if (!child.IsNone) return child;
            cur = Arena.GetTopology(cur).Parent;
        }
        return NodeId.None;
    }

    private bool HasDirectFocusableInputChild(NodeId node) => !FindDirectFocusableInputChild(node).IsNone;

    private NodeId FindDirectFocusableInputChild(NodeId node)
    {
        var child = Arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            if (Arena.IsAlive(child) && Arena.GetTag(child) == ElementTag.Input && Arena.IsFocusable(child)) return child;
            child = Arena.GetTopology(child).NextSibling;
        }
        return NodeId.None;
    }
}

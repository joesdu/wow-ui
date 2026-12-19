using WowUI.Core;
using WowUI.DevTools;
using WowUI.Hosting;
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
    }

    /// <summary>Optional predicate returning <see langword="true"/> when input to this window is suppressed (e.g. an active modal child window).</summary>
    internal Func<bool>? IsInputBlocked { get; set; }

    /// <summary>Optional Debug-only developer tools hook for F12 toggle, Ctrl+Shift+C element picker, and panel scrolling.</summary>
    internal IWowUIDeveloperToolsAttachment? DeveloperToolsHook { get; set; }

    /// <summary>Most recently hovered node.</summary>
    public NodeId HoveredNode => _hoveredNode;

    /// <summary>Node pressed during the active pointer gesture.</summary>
    public NodeId PressedNode => _pressedNode;

    private NodeArena Arena => _context.Arena;
    private NodeId Root => _context.Root;

    internal void Attach()
    {
        _window.PointerMoved += OnPointerMoved;
        _window.PointerDown += OnPointerDown;
        _window.PointerUp += OnPointerUp;
        _window.PointerCaptureLost += OnPointerCaptureLost;
        _window.MouseWheel += OnMouseWheel;
        _window.VirtualKeyDown += OnVirtualKeyDown;
        _window.TextInput += OnTextInput;
    }

    internal void Detach()
    {
        _window.PointerMoved -= OnPointerMoved;
        _window.PointerDown -= OnPointerDown;
        _window.PointerUp -= OnPointerUp;
        _window.PointerCaptureLost -= OnPointerCaptureLost;
        _window.MouseWheel -= OnMouseWheel;
        _window.VirtualKeyDown -= OnVirtualKeyDown;
        _window.TextInput -= OnTextInput;
    }

    internal void CancelActiveInteraction()
    {
        using var scope = EnterScope();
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
        if (IsAlive(_pressedNode))
        {
            Arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, _pressedNode) { PointerX = x, PointerY = y });
            Invalidate();
        }
        else if (IsAlive(hit))
        {
            Arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, hit) { PointerX = x, PointerY = y });
        }

        if (hit != _hoveredNode)
        {
            Arena.UpdatePointerHover(hit, x, y);
            _hoveredNode = hit;
            _window.SetCursor(IsAlive(hit) ? ResolveCursor(hit) : CursorKind.Default);
            Invalidate();
        }

        if (DevToolsFeature.IsSupported && DeveloperToolsHook is not null)
        {
            _ = DeveloperToolsHook.HandlePointerMoved(hit);
        }
    }

    public void OnPointerDown(float x, float y)
    {
        if (IsInputBlocked?.Invoke() == true) return;
        using var scope = EnterScope();

        if (DevToolsFeature.IsSupported && DeveloperToolsHook is not null)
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

        Arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, hit) { PointerX = x, PointerY = y });
        Invalidate();
    }

    public void OnPointerUp(float x, float y)
    {
        if (IsInputBlocked?.Invoke() == true) return;
        using var scope = EnterScope();
        if (DevToolsFeature.IsSupported && DeveloperToolsHook is not null && DeveloperToolsHook.HandlePointerUp())
        {
            return;
        }
        // Clear capture state before ReleasePointer(): Win32 ReleaseCapture() synchronously raises PointerCaptureLost.
        var released = _pressedNode;
        var active = _activeStateNode;
        _pressedNode = NodeId.None;
        _activeStateNode = NodeId.None;
        _window.ReleasePointer();

        if (IsAlive(active)) Arena.SetStateFlag(active, ElementStateFlags.Active, false);
        if (!IsAlive(released)) return;

        var hit = _context.Layout.HitTest(Arena, Root, x, y);
        Arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, released) { PointerX = x, PointerY = y });
        var clickTarget = FindCommonAncestor(released, hit);
        if (clickTarget != Root && IsAlive(clickTarget))
        {
            Arena.DispatchEvent(new RoutedEvent(EventKind.Click, clickTarget) { PointerX = x, PointerY = y });
        }
        Invalidate();
    }

    public void OnPointerCaptureLost()
    {
        using var scope = EnterScope();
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
        if (DevToolsFeature.IsSupported && DeveloperToolsHook is not null && DeveloperToolsHook.HandleMouseWheel(wheel, hit))
        {
            return;
        }
        Arena.DispatchEvent(new RoutedEvent(EventKind.Scroll, hit)
        {
            PointerX = wheel.LogicalX,
            PointerY = wheel.LogicalY,
            DeltaX = wheel.DeltaX * PixelsPerWheelNotch,
            DeltaY = -wheel.DeltaY * PixelsPerWheelNotch
        });
        _pipeline.RequestFrame();
    }

    public void OnVirtualKeyDown(VirtualKey key, KeyModifiers modifiers)
    {
        if (IsInputBlocked?.Invoke() == true) return;
        using var scope = EnterScope();
        if (DevToolsFeature.IsSupported && DeveloperToolsHook is not null && DeveloperToolsHook.HandleKeyDown(key, modifiers))
        {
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

        var focused = _context.Focus.FocusedNode;
        if (!IsAlive(focused)) return;
        Arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, focused) { KeyCode = (ushort)key, Modifiers = modifiers });
        Invalidate();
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

    private ReactiveSchedulerScope EnterScope() => _scopedScheduler is not null ? _scopedScheduler.EnterScope() : default;

    private void Invalidate()
    {
        StyleResolver.ResolveDirtyTree(Arena, Root);
        _pipeline.RequestFrame();
    }

    private bool IsAlive(NodeId node) => !node.IsNone && Arena.IsAlive(node);

    private CursorKind ResolveCursor(NodeId hit)
    {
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

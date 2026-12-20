using WowUI.Controls;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Demo.Gallery;

/// <summary>
/// Production desktop input router wiring <see cref="INativeDesktopWindow"/> pointer, wheel, keyboard, and text
/// events into <see cref="NodeArena"/>, <see cref="FlexLayoutEngine"/>, <see cref="FocusManager"/>,
/// <see cref="PortalOverlayManager"/>, and <see cref="GalleryApp"/>.
/// </summary>
public sealed class GalleryInputRouter
{
    private readonly NodeArena _arena;
    private readonly NodeId _root;
    private readonly FlexLayoutEngine _layout;
    private readonly RenderFramePipeline _pipeline;
    private readonly FocusManager _focus;
    private readonly PortalOverlayManager _overlays;
    private readonly GalleryApp _gallery;
    private readonly Action<CursorKind>? _setCursor;
    private readonly Action? _capturePointer;
    private readonly Action? _releasePointer;
    private readonly Action? _requestClose;
    private readonly WowUIDesktopSession? _session;

    private NodeId _hoveredNode = NodeId.None;
    private NodeId _pressedNode = NodeId.None;
    private NodeId _activeStateNode = NodeId.None;

    public GalleryInputRouter(
        NodeArena arena,
        NodeId root,
        FlexLayoutEngine layout,
        RenderFramePipeline pipeline,
        FocusManager focus,
        PortalOverlayManager overlays,
        GalleryApp gallery,
        Action<CursorKind>? setCursor = null,
        Action? capturePointer = null,
        Action? releasePointer = null,
        Action? requestClose = null,
        WowUIDesktopSession? session = null)
    {
        _arena = arena;
        _root = root;
        _layout = layout;
        _pipeline = pipeline;
        _focus = focus;
        _overlays = overlays;
        _gallery = gallery;
        _setCursor = setCursor;
        _capturePointer = capturePointer;
        _releasePointer = releasePointer;
        _requestClose = requestClose;
        _session = session;
    }

    /// <summary>Most recently hovered node from pointer motion hit-testing.</summary>
    public NodeId HoveredNode => _hoveredNode;

    /// <summary>Node currently pressed during an active pointer press/drag gesture.</summary>
    public NodeId PressedNode => _pressedNode;

    /// <summary>Attaches this router to all input events of <paramref name="window"/>.</summary>
    public void AttachToWindow(INativeDesktopWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.PointerMoved += OnPointerMoved;
        window.PointerDown += OnPointerDown;
        window.PointerUp += OnPointerUp;
        window.PointerDoubleClick += OnPointerDoubleClick;
        window.PointerCaptureLost += OnPointerCaptureLost;
        window.MouseWheel += OnMouseWheel;
        window.VirtualKeyDown += OnVirtualKeyDown;
        window.TextInput += OnTextInput;
    }

    public void OnPointerMoved(float lx, float ly)
    {
        var hit = _layout.HitTest(_arena, _root, lx, ly);
        if (!_pressedNode.IsNone && _arena.IsAlive(_pressedNode))
        {
            _arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, _pressedNode) { PointerX = lx, PointerY = ly });
            StyleResolver.ResolveDirtyTree(_arena, _root);
            _pipeline.RequestFrame();
        }
        else if (!hit.IsNone && _arena.IsAlive(hit))
        {
            _arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, hit) { PointerX = lx, PointerY = ly });
            if (hit == _hoveredNode && _arena.GetTag(hit) == ElementTag.Path)
            {
                StyleResolver.ResolveDirtyTree(_arena, _root);
                _pipeline.RequestFrame();
            }
        }

        if (hit != _hoveredNode)
        {
            _arena.UpdatePointerHover(hit, lx, ly);
            _hoveredNode = hit;
            StyleResolver.ResolveDirtyTree(_arena, _root);
            var devCursor = !hit.IsNone && _arena.IsAlive(hit) ? _session?.TryResolveDevToolsCursor(hit) : null;
            _setCursor?.Invoke(devCursor ?? (!hit.IsNone && _arena.IsAlive(hit)
                ? ResolveCursorForHit(_arena, hit)
                : CursorKind.Default));
            _pipeline.RequestFrame();
        }
        _ = _session?.TryHandleDevToolsPointerMoved(hit);
    }

    public void OnPointerDown(float lx, float ly)
    {
        if (_session is not null)
        {
            var pickHit = _layout.HitTest(_arena, _root, lx, ly);
            if (_session.TryHandleDevToolsPointerDown(pickHit))
            {
                StyleResolver.ResolveDirtyTree(_arena, _root);
                _pipeline.RequestFrame();
                return;
            }
        }
        if (_overlays.HandlePointerDown(lx, ly))
        {
            StyleResolver.ResolveDirtyTree(_arena, _root);
            _pipeline.RequestFrame();
            return;
        }

        var hit = _layout.HitTest(_arena, _root, lx, ly);
        _pressedNode = hit;
        if (!hit.IsNone && _arena.IsAlive(hit))
        {
            _capturePointer?.Invoke();
            var focusTarget = FindNearestFocusable(_arena, hit);
            if (focusTarget.IsNone)
            {
                focusTarget = FindContainedFocusableInput(_arena, hit);
            }
            _activeStateNode = !focusTarget.IsNone ? focusTarget : hit;
            _arena.SetStateFlag(_activeStateNode, ElementStateFlags.Active, true);
            if (!focusTarget.IsNone)
            {
                _focus.Focus(focusTarget, FocusOrigin.PointerInput);
            }
            else
            {
                _focus.ClearFocus();
            }
            _arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, hit) { PointerX = lx, PointerY = ly });
            StyleResolver.ResolveDirtyTree(_arena, _root);
            _pipeline.RequestFrame();
        }
    }

    public void OnPointerUp(float lx, float ly)
    {
        if (_session?.TryHandleDevToolsPointerUp() == true)
        {
            return;
        }
        // Snapshot and clear capture state BEFORE invoking Win32 ReleaseCapture(), because ReleaseCapture()
        // synchronously delivers WM_CAPTURECHANGED -> OnPointerCaptureLost before returning.
        var releasedNode = _pressedNode;
        var activeNode = _activeStateNode;
        _pressedNode = NodeId.None;
        _activeStateNode = NodeId.None;
        _releasePointer?.Invoke();

        if (!activeNode.IsNone && _arena.IsAlive(activeNode))
        {
            _arena.SetStateFlag(activeNode, ElementStateFlags.Active, false);
        }

        if (!releasedNode.IsNone && _arena.IsAlive(releasedNode))
        {
            var hit = _layout.HitTest(_arena, _root, lx, ly);
            _arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, releasedNode) { PointerX = lx, PointerY = ly });
            var clickTarget = FindCommonAncestor(_arena, releasedNode, hit);
            if (!clickTarget.IsNone && clickTarget != _root && clickTarget != _gallery.ShellNode && _arena.IsAlive(clickTarget))
            {
                _arena.DispatchEvent(new RoutedEvent(EventKind.Click, clickTarget) { PointerX = lx, PointerY = ly });
            }
            StyleResolver.ResolveDirtyTree(_arena, _root);
            _pipeline.RequestFrame();
        }
    }

    public void OnPointerDoubleClick(float lx, float ly)
    {
        var hit = _layout.HitTest(_arena, _root, lx, ly);
        if (!hit.IsNone && _arena.IsAlive(hit))
        {
            _arena.DispatchEvent(new RoutedEvent(EventKind.DoubleClick, hit) { PointerX = lx, PointerY = ly, ClickCount = 2 });
            StyleResolver.ResolveDirtyTree(_arena, _root);
            _pipeline.RequestFrame();
        }
    }

    public void OnPointerCaptureLost()
    {
        var captured = _pressedNode;
        var activeNode = _activeStateNode;
        _pressedNode = NodeId.None;
        _activeStateNode = NodeId.None;

        if (!activeNode.IsNone && _arena.IsAlive(activeNode))
        {
            _arena.SetStateFlag(activeNode, ElementStateFlags.Active, false);
        }
        if (!captured.IsNone && _arena.IsAlive(captured))
        {
            _arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, captured));
            StyleResolver.ResolveDirtyTree(_arena, _root);
            _pipeline.RequestFrame();
        }
    }

    public void OnMouseWheel(MouseWheelEvent wheel)
    {
        const float PixelsPerWheelNotch = 64f;
        var hit = _layout.HitTest(_arena, _root, wheel.LogicalX, wheel.LogicalY);
        if (!hit.IsNone && _arena.IsAlive(hit))
        {
            if (_session?.TryHandleDevToolsMouseWheel(wheel, hit) == true)
            {
                return;
            }
            var evt = new RoutedEvent(EventKind.Scroll, hit)
            {
                PointerX = wheel.LogicalX,
                PointerY = wheel.LogicalY,
                DeltaX = wheel.DeltaX * PixelsPerWheelNotch,
                DeltaY = -wheel.DeltaY * PixelsPerWheelNotch
            };
            _arena.DispatchEvent(evt);
            _gallery.SyncAfterLayout();
            _pipeline.RequestFrame();
        }
    }

    public void OnVirtualKeyDown(VirtualKey vk, KeyModifiers mods)
    {
        if (_session?.TryHandleDevToolsKeyDown(vk, mods) == true)
        {
            StyleResolver.ResolveDirtyTree(_arena, _root);
            _pipeline.RequestFrame();
            return;
        }
        if (vk == VirtualKey.Escape)
        {
            if (_overlays.HandleKeyDown(VirtualKey.Escape, mods))
            {
                StyleResolver.ResolveDirtyTree(_arena, _root);
                _pipeline.RequestFrame();
                return;
            }
        }

        if (vk == VirtualKey.Tab)
        {
            _ = (mods & KeyModifiers.Shift) == 0
                ? _focus.MoveFocusNext(_root)
                : _focus.MoveFocusPrevious(_root);
            StyleResolver.ResolveDirtyTree(_arena, _root);
            _pipeline.RequestFrame();
            return;
        }

        var focused = _focus.FocusedNode;
        var editingText = IsTextEditingNode(_arena, focused);
        if (!focused.IsNone && _arena.IsAlive(focused))
        {
            var keyEvt = new RoutedEvent(EventKind.KeyDown, focused)
            {
                KeyCode = (ushort)vk,
                Modifiers = mods
            };
            _arena.DispatchEvent(keyEvt);
            StyleResolver.ResolveDirtyTree(_arena, _root);
            _pipeline.RequestFrame();
            if (keyEvt.IsDefaultPrevented)
            {
                return;
            }
        }

        if (vk == VirtualKey.Escape && !editingText)
        {
            _requestClose?.Invoke();
            return;
        }

        if (vk == VirtualKey.T && mods == KeyModifiers.None && !editingText)
        {
            var nextMode = _gallery.ThemeMode switch
            {
                GalleryThemeMode.Light => GalleryThemeMode.Dark,
                GalleryThemeMode.Dark => GalleryThemeMode.DarkCompact,
                _ => GalleryThemeMode.Light
            };
            var nextPrimary = nextMode == GalleryThemeMode.DarkCompact
                ? ColorRgba.FromHex("#722ED1")
                : ColorRgba.FromHex("#1677FF");
            _gallery.SetTheme(nextMode, nextPrimary);
        }
    }

    public void OnTextInput(string text)
    {
        var focused = _focus.FocusedNode;
        if (!focused.IsNone && _arena.IsAlive(focused) && !string.IsNullOrEmpty(text))
        {
            _arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, focused) { Text = text, IsIncrementalTextInput = true });
            StyleResolver.ResolveDirtyTree(_arena, _root);
            _pipeline.RequestFrame();
        }
    }

    private static NodeId FindNearestFocusable(NodeArena arena, NodeId node)
    {
        var cur = node;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            if (arena.IsFocusable(cur))
            {
                return cur;
            }
            cur = arena.GetTopology(cur).Parent;
        }
        return NodeId.None;
    }

    private static NodeId FindCommonAncestor(NodeArena arena, NodeId a, NodeId b)
    {
        if (a == b) return a;
        if (a.IsNone || b.IsNone || !arena.IsAlive(a) || !arena.IsAlive(b)) return NodeId.None;

        var curA = a;
        while (!curA.IsNone && arena.IsAlive(curA))
        {
            var curB = b;
            while (!curB.IsNone && arena.IsAlive(curB))
            {
                if (curA == curB) return curA;
                curB = arena.GetTopology(curB).Parent;
            }
            curA = arena.GetTopology(curA).Parent;
        }
        return NodeId.None;
    }

    private static NodeId FindContainedFocusableInput(NodeArena arena, NodeId node)
    {
        // Clicking padding, prefix, or empty area inside an input wrapper (AntInput, AntTextArea,
        // AntInputPassword, AntInputNumber, AntAutoComplete, AntMentions) focuses its inner <input>.
        var cur = node;
        for (var depth = 0; depth < 3 && !cur.IsNone && arena.IsAlive(cur); depth++)
        {
            var child = arena.GetTopology(cur).FirstChild;
            while (!child.IsNone)
            {
                if (arena.IsAlive(child) && arena.GetTag(child) == ElementTag.Input && arena.IsFocusable(child))
                {
                    return child;
                }
                child = arena.GetTopology(child).NextSibling;
            }
            cur = arena.GetTopology(cur).Parent;
        }
        return NodeId.None;
    }

    private static bool HasDirectFocusableInputChild(NodeArena arena, NodeId node)
    {
        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            if (arena.IsAlive(child) && arena.GetTag(child) == ElementTag.Input && arena.IsFocusable(child))
            {
                return true;
            }
            child = arena.GetTopology(child).NextSibling;
        }
        return false;
    }

    private static CursorKind ResolveCursorForHit(NodeArena arena, NodeId hit)
    {
        var cur = hit;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            var tag = arena.GetTag(cur);
            if (tag == ElementTag.Input) return CursorKind.Text;
            if (tag == ElementTag.Button) return CursorKind.Hand;
            var name = arena.GetDebugName(cur);
            if (string.Equals(name, "ant-splitter-bar", StringComparison.Ordinal)) return CursorKind.ResizeEW;
            if (name is not null && name.Contains("ant-otp", StringComparison.Ordinal) && arena.IsFocusable(cur)) return CursorKind.Text;
            if (HasDirectFocusableInputChild(arena, cur)) return CursorKind.Text;
            if (arena.IsFocusable(cur)) return CursorKind.Hand;
            cur = arena.GetTopology(cur).Parent;
        }
        return CursorKind.Default;
    }

    private static bool IsTextEditingNode(NodeArena arena, NodeId node)
    {
        if (node.IsNone || !arena.IsAlive(node)) return false;
        if (arena.GetTag(node) == ElementTag.Input) return true;
        var name = arena.GetDebugName(node);
        return name is not null && name.Contains("ant-otp", StringComparison.Ordinal);
    }
}

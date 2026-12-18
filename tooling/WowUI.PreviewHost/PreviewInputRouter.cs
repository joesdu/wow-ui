using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.PreviewHost;

/// <summary>
/// Headless interactive input router forwarding IDE Webview / WPF pointer, wheel, keyboard, and text
/// events directly into <see cref="NodeArena"/>, <see cref="FlexLayoutEngine"/>, <see cref="FocusManager"/>,
/// and <see cref="PortalOverlayManager"/>.
/// </summary>
internal sealed class PreviewInputRouter
{
    private readonly NodeArena _arena;
    private readonly NodeId _root;
    private readonly FlexLayoutEngine _layout;
    private readonly RenderFramePipeline _pipeline;
    private readonly FocusManager _focus;
    private readonly PortalOverlayManager _overlays;

    private NodeId _hoveredNode = NodeId.None;
    private NodeId _pressedNode = NodeId.None;
    private NodeId _activeStateNode = NodeId.None;
    private string _cursor = "default";

    public PreviewInputRouter(
        NodeArena arena,
        NodeId root,
        FlexLayoutEngine layout,
        RenderFramePipeline pipeline,
        FocusManager focus,
        PortalOverlayManager overlays)
    {
        _arena = arena;
        _root = root;
        _layout = layout;
        _pipeline = pipeline;
        _focus = focus;
        _overlays = overlays;
    }

    public string Cursor => _cursor;
    public NodeId HoveredNode => _hoveredNode;

    public bool OnPointerMove(float x, float y)
    {
        var dirty = false;
        var hit = _layout.HitTest(_arena, _root, x, y);

        if (!_pressedNode.IsNone && _arena.IsAlive(_pressedNode))
        {
            _arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, _pressedNode) { PointerX = x, PointerY = y });
            StyleResolver.ResolveDirtyTree(_arena, _root);
            _pipeline.RequestFrame();
            dirty = true;
        }
        else if (!hit.IsNone && _arena.IsAlive(hit))
        {
            _arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, hit) { PointerX = x, PointerY = y });
        }

        if (hit != _hoveredNode)
        {
            _arena.UpdatePointerHover(hit, x, y);
            _hoveredNode = hit;
            StyleResolver.ResolveDirtyTree(_arena, _root);
            _cursor = !hit.IsNone && _arena.IsAlive(hit) ? ResolveCursor(_arena, hit) : "default";
            _pipeline.RequestFrame();
            dirty = true;
        }

        return dirty;
    }

    public bool OnPointerLeave()
    {
        if (_hoveredNode.IsNone) return false;
        _arena.UpdatePointerHover(NodeId.None, -1f, -1f);
        _hoveredNode = NodeId.None;
        _cursor = "default";
        StyleResolver.ResolveDirtyTree(_arena, _root);
        _pipeline.RequestFrame();
        return true;
    }

    public bool OnPointerDown(float x, float y)
    {
        if (_overlays.HandlePointerDown(x, y))
        {
            StyleResolver.ResolveDirtyTree(_arena, _root);
            _pipeline.RequestFrame();
            return true;
        }

        var hit = _layout.HitTest(_arena, _root, x, y);
        _pressedNode = hit;
        if (hit.IsNone || !_arena.IsAlive(hit))
        {
            _focus.ClearFocus();
            StyleResolver.ResolveDirtyTree(_arena, _root);
            _pipeline.RequestFrame();
            return true;
        }

        var focusTarget = FindNearestFocusable(_arena, hit);
        if (focusTarget.IsNone)
        {
            focusTarget = FindContainedInput(_arena, hit);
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

        _arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, hit) { PointerX = x, PointerY = y });
        StyleResolver.ResolveDirtyTree(_arena, _root);
        _pipeline.RequestFrame();
        return true;
    }

    public bool OnPointerUp(float x, float y)
    {
        var released = _pressedNode;
        var active = _activeStateNode;
        _pressedNode = NodeId.None;
        _activeStateNode = NodeId.None;

        if (!active.IsNone && _arena.IsAlive(active))
        {
            _arena.SetStateFlag(active, ElementStateFlags.Active, false);
        }

        if (!released.IsNone && _arena.IsAlive(released))
        {
            var hit = _layout.HitTest(_arena, _root, x, y);
            _arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, released) { PointerX = x, PointerY = y });
            var clickTarget = FindCommonAncestor(_arena, released, hit);
            if (!clickTarget.IsNone && clickTarget != _root && _arena.IsAlive(clickTarget))
            {
                _arena.DispatchEvent(new RoutedEvent(EventKind.Click, clickTarget) { PointerX = x, PointerY = y });
            }
        }

        StyleResolver.ResolveDirtyTree(_arena, _root);
        _pipeline.RequestFrame();
        return true;
    }

    public bool OnWheel(float x, float y, float deltaX, float deltaY)
    {
        var hit = _layout.HitTest(_arena, _root, x, y);
        if (hit.IsNone || !_arena.IsAlive(hit))
        {
            return false;
        }

        var evt = new RoutedEvent(EventKind.Scroll, hit)
        {
            PointerX = x,
            PointerY = y,
            DeltaX = deltaX,
            DeltaY = deltaY
        };
        _arena.DispatchEvent(evt);

        // Also apply native scroll offset on the nearest scrollable ancestor if not already prevented.
        if (!evt.IsDefaultPrevented && LayoutStyleTable.TryGetTable(_arena, out var table) && table is not null)
        {
            var cur = hit;
            while (!cur.IsNone && _arena.IsAlive(cur))
            {
                if (table.TryGetOverflowAndScroll(cur, out var ox, out var oy, out _, out _, out _))
                {
                    if (oy == OverflowMode.Scroll || ox == OverflowMode.Scroll)
                    {
                        if (LayoutStyleTable.ScrollBy(_arena, cur, ox == OverflowMode.Scroll ? deltaX : 0f, oy == OverflowMode.Scroll ? deltaY : 0f))
                        {
                            break;
                        }
                    }
                }
                cur = _arena.GetTopology(cur).Parent;
            }
        }

        StyleResolver.ResolveDirtyTree(_arena, _root);
        _pipeline.RequestFrame();
        return true;
    }

    public bool OnKeyDown(string? key, bool ctrl, bool shift, bool alt, bool meta)
    {
        var vk = MapKey(key);
        if (vk == VirtualKey.None)
        {
            return false;
        }

        var mods = KeyModifiers.None;
        if (ctrl) mods |= KeyModifiers.Control;
        if (shift) mods |= KeyModifiers.Shift;
        if (alt) mods |= KeyModifiers.Alt;
        if (meta) mods |= KeyModifiers.Meta;

        if (vk == VirtualKey.Escape && _overlays.HandleKeyDown(VirtualKey.Escape, mods))
        {
            StyleResolver.ResolveDirtyTree(_arena, _root);
            _pipeline.RequestFrame();
            return true;
        }

        if (vk == VirtualKey.Tab)
        {
            if (shift) _focus.MoveFocusPrevious(_root);
            else _focus.MoveFocusNext(_root);
            StyleResolver.ResolveDirtyTree(_arena, _root);
            _pipeline.RequestFrame();
            return true;
        }

        var target = !_focus.FocusedNode.IsNone && _arena.IsAlive(_focus.FocusedNode)
            ? _focus.FocusedNode
            : _root;
        _arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, target)
        {
            KeyCode = (ushort)vk,
            Modifiers = mods
        });

        StyleResolver.ResolveDirtyTree(_arena, _root);
        _pipeline.RequestFrame();
        return true;
    }

    public bool OnTextInput(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        var target = !_focus.FocusedNode.IsNone && _arena.IsAlive(_focus.FocusedNode)
            ? _focus.FocusedNode
            : _root;
        _arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, target) { Text = text });
        StyleResolver.ResolveDirtyTree(_arena, _root);
        _pipeline.RequestFrame();
        return true;
    }

    private static string ResolveCursor(NodeArena arena, NodeId hit)
    {
        var cur = hit;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            var tag = arena.GetTag(cur);
            if (tag == ElementTag.Input) return "text";
            if (tag == ElementTag.Button) return "pointer";
            cur = arena.GetTopology(cur).Parent;
        }
        return "default";
    }

    private static NodeId FindNearestFocusable(NodeArena arena, NodeId start)
    {
        var cur = start;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            var tag = arena.GetTag(cur);
            if (tag is ElementTag.Input or ElementTag.Button || arena.GetTabIndex(cur) >= 0)
            {
                return cur;
            }
            cur = arena.GetTopology(cur).Parent;
        }
        return NodeId.None;
    }

    private static NodeId FindContainedInput(NodeArena arena, NodeId container)
    {
        var child = arena.GetTopology(container).FirstChild;
        while (!child.IsNone && arena.IsAlive(child))
        {
            if (arena.GetTag(child) == ElementTag.Input) return child;
            child = arena.GetTopology(child).NextSibling;
        }
        return NodeId.None;
    }

    private static NodeId FindCommonAncestor(NodeArena arena, NodeId a, NodeId b)
    {
        if (a.IsNone || b.IsNone) return NodeId.None;
        if (a == b) return a;

        var ancestors = new HashSet<uint>();
        var cur = a;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            ancestors.Add(cur.RawValue);
            cur = arena.GetTopology(cur).Parent;
        }

        cur = b;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            if (ancestors.Contains(cur.RawValue)) return cur;
            cur = arena.GetTopology(cur).Parent;
        }

        return NodeId.None;
    }

    private static VirtualKey MapKey(string? key)
    {
        if (string.IsNullOrEmpty(key)) return VirtualKey.None;
        return key switch
        {
            "Backspace" => VirtualKey.Backspace,
            "Tab" => VirtualKey.Tab,
            "Enter" or "Return" => VirtualKey.Enter,
            "Escape" or "Esc" => VirtualKey.Escape,
            " " or "Space" or "Spacebar" => VirtualKey.Space,
            "PageUp" => VirtualKey.PageUp,
            "PageDown" => VirtualKey.PageDown,
            "End" => VirtualKey.End,
            "Home" => VirtualKey.Home,
            "ArrowLeft" or "Left" => VirtualKey.Left,
            "ArrowUp" or "Up" => VirtualKey.Up,
            "ArrowRight" or "Right" => VirtualKey.Right,
            "ArrowDown" or "Down" => VirtualKey.Down,
            "Insert" => VirtualKey.Insert,
            "Delete" => VirtualKey.Delete,
            _ when key.Length == 1 && key[0] is >= 'a' and <= 'z' => (VirtualKey)(0x41 + (key[0] - 'a')),
            _ when key.Length == 1 && key[0] is >= 'A' and <= 'Z' => (VirtualKey)(0x41 + (key[0] - 'A')),
            _ when key.Length == 1 && key[0] is >= '0' and <= '9' => (VirtualKey)(0x30 + (key[0] - '0')),
            "F1" => VirtualKey.F1,
            "F2" => VirtualKey.F2,
            "F3" => VirtualKey.F3,
            "F4" => VirtualKey.F4,
            "F5" => VirtualKey.F5,
            "F6" => VirtualKey.F6,
            "F7" => VirtualKey.F7,
            "F8" => VirtualKey.F8,
            "F9" => VirtualKey.F9,
            "F10" => VirtualKey.F10,
            "F11" => VirtualKey.F11,
            "F12" => VirtualKey.F12,
            _ => VirtualKey.None
        };
    }
}

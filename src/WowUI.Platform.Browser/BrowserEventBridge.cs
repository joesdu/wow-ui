using System.Text.Json;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.Platform.Browser;

/// <summary>Normalized browser pointer event type forwarded from DOM <c>PointerEvent</c>.</summary>
public enum BrowserPointerEventKind : byte
{
    Move = 1,
    Down = 2,
    Up = 3,
    Cancel = 4,
    Leave = 5
}

/// <summary>Normalized browser keyboard event payload.</summary>
public readonly record struct BrowserKeyEvent(
    bool IsDown,
    string Code,
    string Key,
    ushort VirtualKeyCode,
    KeyModifiers Modifiers);

/// <summary>
/// Normalizes browser DOM pointer, wheel, and keyboard events into WowUI events and optionally dispatches
/// hit-tested hover/active/click/scroll/key state directly into a <see cref="NodeArena"/> + <see cref="FlexLayoutEngine"/>.
/// </summary>
public sealed class BrowserEventBridge
{
    private readonly IBrowserJsHost _jsHost;
    private NodeArena? _arena;
    private FlexLayoutEngine? _layout;
    private NodeId _root = NodeId.None;
    private NodeId _hoveredNode = NodeId.None;
    private NodeId _pressedNode = NodeId.None;
    private NodeId _focusedNode = NodeId.None;
    private FocusManager? _focusManager;
    private DragDropCoordinator? _dragDrop;

    /// <summary>Creates a browser event bridge bound to <paramref name="jsHost"/>.</summary>
    public BrowserEventBridge(IBrowserJsHost jsHost)
    {
        ArgumentNullException.ThrowIfNull(jsHost);
        _jsHost = jsHost;
    }

    /// <summary>Currently hovered node when attached to a <see cref="NodeArena"/>.</summary>
    public NodeId HoveredNode => _hoveredNode;

    /// <summary>Currently pressed node when attached to a <see cref="NodeArena"/>.</summary>
    public NodeId PressedNode => _pressedNode;

    /// <summary>Currently focused keyboard target node (prefers attached <see cref="FocusManager"/> when present).</summary>
    public NodeId FocusedNode
    {
        get
        {
            if (_focusManager is not null && !_focusManager.FocusedNode.IsNone)
            {
                return _focusManager.FocusedNode;
            }
            return !_focusedNode.IsNone && _arena is not null && _arena.IsAlive(_focusedNode) ? _focusedNode : NodeId.None;
        }
    }

    /// <summary>Optional <see cref="FocusManager"/> used to synchronize pointer focus and keyboard dispatch.</summary>
    public FocusManager? FocusManager
    {
        get => _focusManager;
        set => _focusManager = value;
    }

    /// <summary>Explicitly sets the fallback focused node when no <see cref="FocusManager"/> is attached.</summary>
    public void SetFocusedNode(NodeId node) => _focusedNode = node;

    /// <summary>Raised on normalized pointer move/down/up/cancel/leave events.</summary>
    public event Action<BrowserPointerEventKind, int, float, float, int, KeyModifiers>? PointerEventReceived;

    /// <summary>Raised on normalized mouse wheel / touchpad scroll events.</summary>
    public event Action<MouseWheelEvent>? WheelEventReceived;

    /// <summary>Active drag-and-drop coordinator when a scene is attached.</summary>
    public DragDropCoordinator? DragDrop => _dragDrop;

    /// <summary>Raised on normalized keyboard keydown/keyup events.</summary>
    public event Action<BrowserKeyEvent>? KeyEventReceived;

    /// <summary>Raised on normalized DOM <c>dragenter</c>/<c>dragover</c>/<c>dragleave</c>/<c>drop</c> events.</summary>
    public event Action<ExternalDragEventArgs>? ExternalDragDropReceived;

    /// <summary>Attaches a <see cref="NodeArena"/> and <see cref="FlexLayoutEngine"/> for automatic hit-testing and routed event dispatch.</summary>
    public void AttachScene(NodeArena arena, FlexLayoutEngine layout, NodeId root)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(layout);
        _arena = arena;
        _layout = layout;
        _root = root;
        _hoveredNode = NodeId.None;
        _pressedNode = NodeId.None;
        _dragDrop = new DragDropCoordinator(arena, (x, y) => layout.HitTest(arena, root, x, y), root);
    }

    /// <summary>Detaches any attached scene.</summary>
    public void DetachScene()
    {
        _dragDrop?.CancelActiveDrag();
        _dragDrop = null;
        _arena = null;
        _layout = null;
        _root = NodeId.None;
        _hoveredNode = NodeId.None;
        _pressedNode = NodeId.None;
        _focusedNode = NodeId.None;
    }

    /// <summary>Handles a normalized DOM pointer event in logical canvas coordinates.</summary>
    public void HandlePointerEvent(
        BrowserPointerEventKind kind,
        int pointerId,
        float logicalX,
        float logicalY,
        int clickCount = 1,
        KeyModifiers modifiers = KeyModifiers.None)
    {
        PointerEventReceived?.Invoke(kind, pointerId, logicalX, logicalY, clickCount, modifiers);

        if (_arena is null || _layout is null || _root.IsNone || !_arena.IsAlive(_root))
        {
            return;
        }

        if (kind is BrowserPointerEventKind.Leave or BrowserPointerEventKind.Cancel)
        {
            _dragDrop?.CancelActiveDrag();
            ClearHoverAndPress();
            return;
        }

        var hit = _layout.HitTest(_arena, _root, logicalX, logicalY);
        switch (kind)
        {
            case BrowserPointerEventKind.Move:
                if (_dragDrop is not null && _dragDrop.OnPointerMove(hit, logicalX, logicalY, modifiers))
                {
                    StyleResolver.ResolveDirtyTree(_arena, _root);
                    _jsHost.SetCursor(_dragDrop.CurrentEffect == DragDropEffect.None ? CursorKind.NotAllowed : CursorKind.Move);
                    return;
                }
                UpdateHover(hit);
                if (!hit.IsNone && _arena.IsAlive(hit))
                {
                    var ev = new RoutedEvent(EventKind.PointerMove, hit)
                    {
                        PointerId = pointerId,
                        PointerX = logicalX,
                        PointerY = logicalY,
                        Modifiers = modifiers
                    };
                    _ = _arena.DispatchEvent(ev);
                }
                break;

            case BrowserPointerEventKind.Down:
                UpdateHover(hit);
                _pressedNode = hit;
                if (!hit.IsNone && _arena.IsAlive(hit))
                {
                    if (_focusManager is not null)
                    {
                        _ = _focusManager.HandlePointerDown(hit);
                    }
                    else
                    {
                        _focusedNode = ResolveFocusableAncestor(_arena, hit);
                    }
                    _arena.SetStateFlag(hit, ElementStateFlags.Active, true);
                    StyleResolver.ResolveNode(_arena, hit);
                    var ev = new RoutedEvent(EventKind.PointerDown, hit)
                    {
                        PointerId = pointerId,
                        PointerX = logicalX,
                        PointerY = logicalY,
                        ClickCount = Math.Max(1, clickCount),
                        Modifiers = modifiers
                    };
                    _ = _arena.DispatchEvent(ev);
                    _dragDrop?.OnPointerDown(hit, logicalX, logicalY, modifiers);
                }
                break;

            case BrowserPointerEventKind.Up:
                var endedDrag = _dragDrop is not null && _dragDrop.OnPointerUp(hit, logicalX, logicalY, modifiers);
                if (!_pressedNode.IsNone && _arena.IsAlive(_pressedNode))
                {
                    var previousPressed = _pressedNode;
                    _arena.SetStateFlag(previousPressed, ElementStateFlags.Active, false);
                    StyleResolver.ResolveNode(_arena, previousPressed);

                    var upEv = new RoutedEvent(EventKind.PointerUp, hit.IsNone ? previousPressed : hit)
                    {
                        PointerId = pointerId,
                        PointerX = logicalX,
                        PointerY = logicalY,
                        ClickCount = Math.Max(1, clickCount),
                        Modifiers = modifiers
                    };
                    _ = _arena.DispatchEvent(upEv);

                    if (!endedDrag && previousPressed == hit)
                    {
                        _ = _arena.DispatchEvent(hit, EventKind.Click);
                        if (clickCount >= 2)
                        {
                            _ = _arena.DispatchEvent(hit, EventKind.DoubleClick);
                        }
                        StyleResolver.ResolveNode(_arena, hit);
                    }
                }
                if (endedDrag)
                {
                    StyleResolver.ResolveDirtyTree(_arena, _root);
                    _jsHost.SetCursor(CursorKind.Default);
                }
                _pressedNode = NodeId.None;
                break;
        }
    }

    /// <summary>Handles a normalized DOM <c>wheel</c> event in logical canvas coordinates.</summary>
    public void HandleWheelEvent(float logicalX, float logicalY, float deltaX, float deltaY)
    {
        var isHorizontal = MathF.Abs(deltaX) > MathF.Abs(deltaY);
        var rawDelta = (short)Math.Clamp((int)MathF.Round((isHorizontal ? -deltaX : -deltaY) * 1.2f), short.MinValue, short.MaxValue);
        var wheel = new MouseWheelEvent(logicalX, logicalY, deltaX, deltaY, rawDelta, isHorizontal);
        WheelEventReceived?.Invoke(wheel);

        if (_arena is null || _layout is null || _root.IsNone || !_arena.IsAlive(_root))
        {
            return;
        }

        var hit = _layout.HitTest(_arena, _root, logicalX, logicalY);
        var target = !hit.IsNone && _arena.IsAlive(hit) ? hit : _root;
        var ev = new RoutedEvent(EventKind.Scroll, target)
        {
            PointerX = logicalX,
            PointerY = logicalY,
            DeltaX = deltaX,
            DeltaY = deltaY
        };
        _ = _arena.DispatchEvent(ev);
    }

    /// <summary>Handles a browser DOM <c>keydown</c> or <c>keyup</c> event.</summary>
    public void HandleKeyEvent(bool isDown, string code, string key, KeyModifiers modifiers = KeyModifiers.None)
    {
        var vk = MapDomCodeToVirtualKey(code, key);
        var keyEvent = new BrowserKeyEvent(isDown, code ?? string.Empty, key ?? string.Empty, vk, modifiers);
        KeyEventReceived?.Invoke(keyEvent);

        if (_arena is null || _root.IsNone || !_arena.IsAlive(_root))
        {
            return;
        }

        var focused = FocusedNode;
        var target = !focused.IsNone && _arena.IsAlive(focused) ? focused : _root;
        var ev = new RoutedEvent(isDown ? EventKind.KeyDown : EventKind.KeyUp, target)
        {
            KeyCode = vk,
            Modifiers = modifiers,
            Text = key is { Length: 1 } ? key : null
        };
        _ = _arena.DispatchEvent(ev);
    }

    /// <summary>Handles an external browser DOM drag-and-drop event with already-parsed <see cref="DragDataTransfer"/>.</summary>
    public DragDropEffect HandleExternalDragDrop(
        ExternalDragPhase phase,
        float logicalX,
        float logicalY,
        DragDataTransfer data,
        KeyModifiers modifiers = KeyModifiers.None)
    {
        ArgumentNullException.ThrowIfNull(data);
        var args = new ExternalDragEventArgs(phase, logicalX, logicalY, data, modifiers);
        if (_dragDrop is not null && _arena is not null && !_root.IsNone && _arena.IsAlive(_root))
        {
            args.ResultEffect = phase switch
            {
                ExternalDragPhase.Enter => _dragDrop.HandleExternalDragEnter(logicalX, logicalY, data, modifiers),
                ExternalDragPhase.Over => _dragDrop.HandleExternalDragOver(logicalX, logicalY, data, modifiers),
                ExternalDragPhase.Drop => _dragDrop.HandleExternalDrop(logicalX, logicalY, data, modifiers),
                ExternalDragPhase.Leave => HandleBrowserDragLeave(),
                _ => DragDropEffect.None
            };
            StyleResolver.ResolveDirtyTree(_arena, _root);
        }

        ExternalDragDropReceived?.Invoke(args);
        return args.ResultEffect;
    }

    /// <summary>
    /// Decodes a JSON-serialized browser <c>DataTransfer</c> file array (from <c>wowui-skwasm.js</c>) and
    /// routes the external drag-and-drop event into the attached WowUI scene.
    /// </summary>
    public DragDropEffect HandleExternalDragDropJson(
        ExternalDragPhase phase,
        float logicalX,
        float logicalY,
        KeyModifiers modifiers,
        string? filesJson,
        string? text = null)
    {
        IReadOnlyList<DroppedFile> files = Array.Empty<DroppedFile>();
        if (!string.IsNullOrWhiteSpace(filesJson))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize(filesJson, BrowserInteropJsonContext.Default.BrowserSelectedFilePayloadArray);
                if (parsed is { Length: > 0 })
                {
                    var list = new DroppedFile[parsed.Length];
                    for (var i = 0; i < parsed.Length; i++)
                    {
                        var item = parsed[i];
                        var path = string.IsNullOrWhiteSpace(item.Path) ? item.Name : item.Path;
                        list[i] = new DroppedFile(path, item.Name, item.SizeBytes, item.ContentType);
                    }
                    files = list;
                }
            }
            catch (JsonException)
            {
                // Ignore malformed JSON payloads from external scripts.
            }
        }

        var dt = new DragDataTransfer(DragDropOrigin.ExternalOs, NodeId.None, DragDropEffect.Copy, files);
        if (!string.IsNullOrEmpty(text))
        {
            dt.SetData(DragDataTransfer.TextPlainFormat, text);
        }
        return HandleExternalDragDrop(phase, logicalX, logicalY, dt, modifiers);
    }

    private DragDropEffect HandleBrowserDragLeave()
    {
        _dragDrop?.HandleExternalDragLeave();
        return DragDropEffect.None;
    }

    private static NodeId ResolveFocusableAncestor(NodeArena arena, NodeId start)
    {
        var cur = start;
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

    /// <summary>Maps standard W3C DOM <c>KeyboardEvent.code</c> / <c>key</c> strings to Win32-aligned virtual key codes.</summary>
    public static ushort MapDomCodeToVirtualKey(string? code, string? key = null)
    {
        if (!string.IsNullOrEmpty(code))
        {
            if (code.Length == 4 && code.StartsWith("Key", StringComparison.Ordinal) && code[3] is >= 'A' and <= 'Z')
            {
                return code[3];
            }
            if (code.Length == 6 && code.StartsWith("Digit", StringComparison.Ordinal) && code[5] is >= '0' and <= '9')
            {
                return code[5];
            }

            switch (code)
            {
                case "Backspace": return 0x08;
                case "Tab": return 0x09;
                case "Enter":
                case "NumpadEnter": return 0x0D;
                case "ShiftLeft":
                case "ShiftRight": return 0x10;
                case "ControlLeft":
                case "ControlRight": return 0x11;
                case "AltLeft":
                case "AltRight": return 0x12;
                case "Escape": return 0x1B;
                case "Space": return 0x20;
                case "PageUp": return 0x21;
                case "PageDown": return 0x22;
                case "End": return 0x23;
                case "Home": return 0x24;
                case "ArrowLeft": return 0x25;
                case "ArrowUp": return 0x26;
                case "ArrowRight": return 0x27;
                case "ArrowDown": return 0x28;
                case "Delete": return 0x2E;
                case "F1": return 0x70;
                case "F2": return 0x71;
                case "F3": return 0x72;
                case "F4": return 0x73;
                case "F5": return 0x74;
                case "F6": return 0x75;
                case "F7": return 0x76;
                case "F8": return 0x77;
                case "F9": return 0x78;
                case "F10": return 0x79;
                case "F11": return 0x7A;
                case "F12": return 0x7B;
            }
        }

        if (key is { Length: 1 })
        {
            var ch = char.ToUpperInvariant(key[0]);
            if (ch is (>= 'A' and <= 'Z') or (>= '0' and <= '9'))
            {
                return ch;
            }
        }

        return 0;
    }

    private void UpdateHover(NodeId hit)
    {
        if (hit == _hoveredNode || _arena is null) return;

        if (!_hoveredNode.IsNone && _arena.IsAlive(_hoveredNode))
        {
            _arena.SetStateFlag(_hoveredNode, ElementStateFlags.Hover, false);
            StyleResolver.ResolveNode(_arena, _hoveredNode);
        }

        _hoveredNode = hit;
        if (!_hoveredNode.IsNone && _arena.IsAlive(_hoveredNode))
        {
            _arena.SetStateFlag(_hoveredNode, ElementStateFlags.Hover, true);
            StyleResolver.ResolveNode(_arena, _hoveredNode);

            var tag = _arena.GetTag(_hoveredNode);
            _jsHost.SetCursor(tag switch
            {
                ElementTag.Button => CursorKind.Hand,
                ElementTag.Input => CursorKind.Text,
                _ => CursorKind.Default
            });
        }
        else
        {
            _jsHost.SetCursor(CursorKind.Default);
        }
    }

    private void ClearHoverAndPress()
    {
        if (_arena is null) return;

        if (!_hoveredNode.IsNone && _arena.IsAlive(_hoveredNode))
        {
            _arena.SetStateFlag(_hoveredNode, ElementStateFlags.Hover, false);
            StyleResolver.ResolveNode(_arena, _hoveredNode);
        }
        if (!_pressedNode.IsNone && _arena.IsAlive(_pressedNode))
        {
            _arena.SetStateFlag(_pressedNode, ElementStateFlags.Active, false);
            StyleResolver.ResolveNode(_arena, _pressedNode);
        }
        _hoveredNode = NodeId.None;
        _pressedNode = NodeId.None;
        _jsHost.SetCursor(CursorKind.Default);
    }
}

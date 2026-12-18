using System.Globalization;
using System.Text;

namespace WowUI.Core;

/// <summary>Platform-neutral virtual key codes aligned with Win32 VK_* constants.</summary>
public enum VirtualKey : ushort
{
    None = 0,
    Backspace = 0x08,
    Tab = 0x09,
    Enter = 0x0D,
    Escape = 0x1B,
    Space = 0x20,
    PageUp = 0x21,
    PageDown = 0x22,
    End = 0x23,
    Home = 0x24,
    Left = 0x25,
    Up = 0x26,
    Right = 0x27,
    Down = 0x28,
    Insert = 0x2D,
    Delete = 0x2E,

    D0 = 0x30,
    D1 = 0x31,
    D2 = 0x32,
    D3 = 0x33,
    D4 = 0x34,
    D5 = 0x35,
    D6 = 0x36,
    D7 = 0x37,
    D8 = 0x38,
    D9 = 0x39,

    A = 0x41,
    B = 0x42,
    C = 0x43,
    D = 0x44,
    E = 0x45,
    F = 0x46,
    G = 0x47,
    H = 0x48,
    I = 0x49,
    J = 0x4A,
    K = 0x4B,
    L = 0x4C,
    M = 0x4D,
    N = 0x4E,
    O = 0x4F,
    P = 0x50,
    Q = 0x51,
    R = 0x52,
    S = 0x53,
    T = 0x54,
    U = 0x55,
    V = 0x56,
    W = 0x57,
    X = 0x58,
    Y = 0x59,
    Z = 0x5A,

    F1 = 0x70,
    F2 = 0x71,
    F3 = 0x72,
    F4 = 0x73,
    F5 = 0x74,
    F6 = 0x75,
    F7 = 0x76,
    F8 = 0x77,
    F9 = 0x78,
    F10 = 0x79,
    F11 = 0x7A,
    F12 = 0x7B
}

/// <summary>Input modality that caused a focus transition (controls <c>:focus-visible</c>).</summary>
public enum FocusOrigin : byte
{
    Programmatic = 0,
    PointerInput = 1,
    Keyboard = 2
}

/// <summary>Value-type keyboard shortcut descriptor pairing a <see cref="VirtualKey"/> with <see cref="KeyModifiers"/>.</summary>
public readonly record struct KeyGesture(VirtualKey Key, KeyModifiers Modifiers = KeyModifiers.None)
{
    /// <summary>Returns true when <paramref name="key"/> and <paramref name="modifiers"/> match this gesture.</summary>
    public bool Matches(VirtualKey key, KeyModifiers modifiers)
        => Key == key && Modifiers == modifiers;

    /// <summary>Returns true when a keyboard <see cref="RoutedEvent"/> matches this gesture.</summary>
    public bool Matches(RoutedEvent keyEvent)
    {
        ArgumentNullException.ThrowIfNull(keyEvent);
        return keyEvent.KeyCode == (ushort)Key && keyEvent.Modifiers == Modifiers;
    }

    public override string ToString()
    {
        if (Modifiers == KeyModifiers.None)
        {
            return FormatKey(Key);
        }

        var sb = new StringBuilder(24);
        if ((Modifiers & KeyModifiers.Control) != 0) sb.Append("Ctrl+");
        if ((Modifiers & KeyModifiers.Alt) != 0) sb.Append("Alt+");
        if ((Modifiers & KeyModifiers.Shift) != 0) sb.Append("Shift+");
        if ((Modifiers & KeyModifiers.Meta) != 0) sb.Append("Meta+");
        sb.Append(FormatKey(Key));
        return sb.ToString();
    }

    /// <summary>Parses a zero-reflection human-readable gesture string such as <c>"Ctrl+Shift+Z"</c> or <c>"Alt+F4"</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out KeyGesture gesture)
    {
        gesture = default;
        text = text.Trim();
        if (text.IsEmpty) return false;

        var modifiers = KeyModifiers.None;
        var key = VirtualKey.None;

        var remaining = text;
        while (!remaining.IsEmpty)
        {
            var plus = remaining.IndexOf('+');
            ReadOnlySpan<char> token;
            if (plus >= 0)
            {
                token = remaining[..plus].Trim();
                remaining = remaining[(plus + 1)..];
            }
            else
            {
                token = remaining.Trim();
                remaining = default;
            }

            if (token.IsEmpty) return false;

            if (token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)
                || token.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= KeyModifiers.Control;
            }
            else if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= KeyModifiers.Shift;
            }
            else if (token.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= KeyModifiers.Alt;
            }
            else if (token.Equals("Meta", StringComparison.OrdinalIgnoreCase)
                || token.Equals("Cmd", StringComparison.OrdinalIgnoreCase)
                || token.Equals("Win", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= KeyModifiers.Meta;
            }
            else
            {
                if (key != VirtualKey.None || !TryParseKey(token, out key))
                {
                    return false;
                }
            }
        }

        if (key == VirtualKey.None) return false;
        gesture = new KeyGesture(key, modifiers);
        return true;
    }

    private static string FormatKey(VirtualKey key) => key switch
    {
        >= VirtualKey.D0 and <= VirtualKey.D9 => ((char)('0' + (key - VirtualKey.D0))).ToString(),
        _ => key.ToString()
    };

    private static bool TryParseKey(ReadOnlySpan<char> token, out VirtualKey key)
    {
        key = VirtualKey.None;
        if (token.Length == 1)
        {
            var c = char.ToUpperInvariant(token[0]);
            if (c is >= 'A' and <= 'Z')
            {
                key = (VirtualKey)c;
                return true;
            }
            if (c is >= '0' and <= '9')
            {
                key = (VirtualKey)c;
                return true;
            }
            return false;
        }

        if (token.Length == 2 && (token[0] == 'D' || token[0] == 'd') && token[1] is >= '0' and <= '9')
        {
            key = (VirtualKey)token[1];
            return true;
        }

        if ((token.Length == 2 || token.Length == 3) && (token[0] == 'F' || token[0] == 'f'))
        {
            if (int.TryParse(token[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var fn) && fn is >= 1 and <= 12)
            {
                key = (VirtualKey)((int)VirtualKey.F1 + (fn - 1));
                return true;
            }
            return false;
        }

        if (token.Equals("Tab", StringComparison.OrdinalIgnoreCase)) { key = VirtualKey.Tab; return true; }
        if (token.Equals("Enter", StringComparison.OrdinalIgnoreCase) || token.Equals("Return", StringComparison.OrdinalIgnoreCase)) { key = VirtualKey.Enter; return true; }
        if (token.Equals("Esc", StringComparison.OrdinalIgnoreCase) || token.Equals("Escape", StringComparison.OrdinalIgnoreCase)) { key = VirtualKey.Escape; return true; }
        if (token.Equals("Space", StringComparison.OrdinalIgnoreCase)) { key = VirtualKey.Space; return true; }
        if (token.Equals("Backspace", StringComparison.OrdinalIgnoreCase)) { key = VirtualKey.Backspace; return true; }
        if (token.Equals("Delete", StringComparison.OrdinalIgnoreCase) || token.Equals("Del", StringComparison.OrdinalIgnoreCase)) { key = VirtualKey.Delete; return true; }
        if (token.Equals("Insert", StringComparison.OrdinalIgnoreCase) || token.Equals("Ins", StringComparison.OrdinalIgnoreCase)) { key = VirtualKey.Insert; return true; }
        if (token.Equals("Home", StringComparison.OrdinalIgnoreCase)) { key = VirtualKey.Home; return true; }
        if (token.Equals("End", StringComparison.OrdinalIgnoreCase)) { key = VirtualKey.End; return true; }
        if (token.Equals("PageUp", StringComparison.OrdinalIgnoreCase)) { key = VirtualKey.PageUp; return true; }
        if (token.Equals("PageDown", StringComparison.OrdinalIgnoreCase)) { key = VirtualKey.PageDown; return true; }
        if (token.Equals("Left", StringComparison.OrdinalIgnoreCase)) { key = VirtualKey.Left; return true; }
        if (token.Equals("Right", StringComparison.OrdinalIgnoreCase)) { key = VirtualKey.Right; return true; }
        if (token.Equals("Up", StringComparison.OrdinalIgnoreCase)) { key = VirtualKey.Up; return true; }
        if (token.Equals("Down", StringComparison.OrdinalIgnoreCase)) { key = VirtualKey.Down; return true; }
        return false;
    }
}

/// <summary>
/// Manages keyboard focus, HTML-compliant <c>tabindex</c> Tab / Shift+Tab navigation,
/// automatic <c>:focus</c> / <c>:focus-visible</c> pseudo-class flags, and scoped/global shortcut routing.
/// </summary>
public sealed class FocusManager
{
    private readonly NodeArena _arena;
    private readonly Dictionary<KeyGesture, Action<RoutedEvent>> _globalShortcuts = new();
    private readonly Dictionary<NodeId, Dictionary<KeyGesture, Action<RoutedEvent>>> _scopedShortcuts = new();
    private NodeId _focusedNode = NodeId.None;
    private FocusOrigin _lastFocusOrigin = FocusOrigin.Programmatic;
    private int _focusTransitionVersion;
    private bool _subscribedToNodeDestroy;

    public FocusManager(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _arena = arena;
    }

    /// <summary>Currently focused alive node, or <see cref="NodeId.None"/> if no node is focused or the focused node was destroyed/disabled.</summary>
    public NodeId FocusedNode
    {
        get
        {
            if (!_focusedNode.IsNone && !_arena.IsFocusable(_focusedNode))
            {
                if (_arena.IsAlive(_focusedNode))
                {
                    _arena.SetStateFlag(_focusedNode, ElementStateFlags.Focus | ElementStateFlags.FocusVisible, false);
                }
                _focusedNode = NodeId.None;
            }
            return _focusedNode;
        }
    }

    /// <summary>Origin modality of the most recent focus change.</summary>
    public FocusOrigin LastFocusOrigin => _lastFocusOrigin;

    /// <summary>Raised whenever focus transitions from <c>(previous, next, origin)</c>.</summary>
    public event Action<NodeId, NodeId, FocusOrigin>? FocusChanged;

    /// <summary>
    /// Moves focus to <paramref name="node"/> if it is alive and focusable.
    /// Sets <see cref="ElementStateFlags.Focus"/> always, and sets <see cref="ElementStateFlags.FocusVisible"/>
    /// when <paramref name="origin"/> is <see cref="FocusOrigin.Keyboard"/> (or overridden via <paramref name="showFocusVisible"/>).
    /// Dispatches non-bubbling <see cref="EventKind.Blur"/> on the previous owner and <see cref="EventKind.Focus"/> on <paramref name="node"/>.
    /// </summary>
    public bool Focus(NodeId node, FocusOrigin origin = FocusOrigin.Programmatic, bool? showFocusVisible = null)
    {
        if (!_arena.IsFocusable(node))
        {
            return false;
        }

        var focusVisible = showFocusVisible ?? (origin == FocusOrigin.Keyboard);
        var previous = FocusedNode;

        if (previous == node)
        {
            _lastFocusOrigin = origin;
            _arena.SetStateFlag(node, ElementStateFlags.Focus, true);
            _arena.SetStateFlag(node, ElementStateFlags.FocusVisible, focusVisible);
            return true;
        }

        if (!previous.IsNone && _arena.IsAlive(previous))
        {
            _arena.SetStateFlag(previous, ElementStateFlags.Focus | ElementStateFlags.FocusVisible, false);
        }

        // Clear _focusedNode before dispatching Blur so any re-entrant Focus()/ClearFocus() call
        // inside a Blur handler never observes the not-yet-focused target or fires phantom Blur events.
        var transitionVersion = ++_focusTransitionVersion;
        _focusedNode = NodeId.None;
        _lastFocusOrigin = origin;

        if (!previous.IsNone && _arena.IsAlive(previous))
        {
            var blurEvt = new RoutedEvent(EventKind.Blur, previous, bubbles: false, cancelable: false)
            {
                RelatedTarget = node
            };
            _ = _arena.DispatchEvent(blurEvt);
        }

        // Re-check in case a Blur handler re-entered Focus()/ClearFocus().
        if (_focusTransitionVersion != transitionVersion)
        {
            return false;
        }

        // If Blur destroyed or disabled the target without redirecting focus, notify the transition to None.
        if (!_arena.IsFocusable(node))
        {
            if (!previous.IsNone)
            {
                FocusChanged?.Invoke(previous, NodeId.None, origin);
            }
            return false;
        }

        _focusedNode = node;
        _lastFocusOrigin = origin;
        _arena.SetStateFlag(node, ElementStateFlags.Focus, true);
        _arena.SetStateFlag(node, ElementStateFlags.FocusVisible, focusVisible);

        var focusEvt = new RoutedEvent(EventKind.Focus, node, bubbles: false, cancelable: false)
        {
            RelatedTarget = previous
        };
        _ = _arena.DispatchEvent(focusEvt);

        if (_focusTransitionVersion == transitionVersion)
        {
            FocusChanged?.Invoke(previous, node, origin);
        }
        return true;
    }

    /// <summary>Clears focus from the currently focused node, clearing <c>:focus</c>/<c>:focus-visible</c> and dispatching <see cref="EventKind.Blur"/>.</summary>
    public bool ClearFocus()
    {
        var previous = FocusedNode;
        if (previous.IsNone)
        {
            return false;
        }

        var transitionVersion = ++_focusTransitionVersion;
        _focusedNode = NodeId.None;
        if (_arena.IsAlive(previous))
        {
            _arena.SetStateFlag(previous, ElementStateFlags.Focus | ElementStateFlags.FocusVisible, false);
            var blurEvt = new RoutedEvent(EventKind.Blur, previous, bubbles: false, cancelable: false)
            {
                RelatedTarget = NodeId.None
            };
            _ = _arena.DispatchEvent(blurEvt);
        }

        if (_focusTransitionVersion == transitionVersion)
        {
            FocusChanged?.Invoke(previous, NodeId.None, FocusOrigin.Programmatic);
        }
        return true;
    }

    /// <summary>
    /// Handles a pointer press on <paramref name="hitNode"/>: focuses the nearest focusable ancestor with
    /// <see cref="FocusOrigin.PointerInput"/> (setting <see cref="ElementStateFlags.Focus"/> without <see cref="ElementStateFlags.FocusVisible"/>),
    /// or clears focus when no focusable ancestor exists and <paramref name="clearFocusWhenNoneFocusable"/> is true.
    /// </summary>
    public bool HandlePointerDown(NodeId hitNode, bool clearFocusWhenNoneFocusable = true)
    {
        var current = hitNode;
        while (!current.IsNone && _arena.IsAlive(current))
        {
            if (_arena.IsFocusable(current))
            {
                return Focus(current, FocusOrigin.PointerInput);
            }
            current = _arena.GetTopology(current).Parent;
        }

        if (clearFocusWhenNoneFocusable)
        {
            _ = ClearFocus();
        }
        return false;
    }

    /// <summary>
    /// Computes the ordered list of tabbable nodes under <paramref name="root"/> following HTML sequential focus navigation rules:
    /// positive <c>tabindex</c> ascending (ties broken by pre-order document order), followed by <c>tabindex == 0</c>
    /// and naturally focusable controls in pre-order document order. Disabled nodes and negative <c>tabindex</c> nodes are excluded.
    /// </summary>
    public NodeId[] GetTabOrder(NodeId root)
    {
        if (!_arena.IsAlive(root))
        {
            return [];
        }

        var entries = new List<TabEntry>(16);
        var docOrder = 0;
        CollectTabbable(root, entries, ref docOrder, NodeId.None, out _);
        if (entries.Count == 0)
        {
            return [];
        }

        entries.Sort(CompareTabEntries);
        var result = new NodeId[entries.Count];
        for (var i = 0; i < entries.Count; i++)
        {
            result[i] = entries[i].Node;
        }
        return result;
    }

    /// <summary>Moves focus forward (Tab) within <paramref name="root"/>, setting <see cref="FocusOrigin.Keyboard"/> (<c>:focus-visible</c>).</summary>
    public NodeId MoveFocusNext(NodeId root, bool wrap = true)
        => MoveFocusSequential(root, forward: true, wrap);

    /// <summary>Moves focus backward (Shift+Tab) within <paramref name="root"/>, setting <see cref="FocusOrigin.Keyboard"/> (<c>:focus-visible</c>).</summary>
    public NodeId MoveFocusPrevious(NodeId root, bool wrap = true)
        => MoveFocusSequential(root, forward: false, wrap);

    /// <summary>Registers a shortcut scoped to <paramref name="scopeNode"/> (fires when focus is on or inside <paramref name="scopeNode"/>).</summary>
    public void RegisterShortcut(NodeId scopeNode, KeyGesture gesture, Action<RoutedEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (!_arena.IsAlive(scopeNode))
        {
            throw new InvalidOperationException($"Node {scopeNode} is not alive in NodeArena.");
        }

        if (!_scopedShortcuts.TryGetValue(scopeNode, out var map))
        {
            map = new Dictionary<KeyGesture, Action<RoutedEvent>>();
            _scopedShortcuts[scopeNode] = map;
            EnsureNodeDestroySubscription();
        }
        map[gesture] = handler;
    }

    /// <summary>Registers a parameterless shortcut scoped to <paramref name="scopeNode"/>.</summary>
    public void RegisterShortcut(NodeId scopeNode, KeyGesture gesture, Action handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        RegisterShortcut(scopeNode, gesture, _ => handler());
    }

    /// <summary>Unregisters a node-scoped shortcut.</summary>
    public bool UnregisterShortcut(NodeId scopeNode, KeyGesture gesture)
    {
        if (!_scopedShortcuts.TryGetValue(scopeNode, out var map))
        {
            return false;
        }

        var removed = map.Remove(gesture);
        if (map.Count == 0)
        {
            _scopedShortcuts.Remove(scopeNode);
            ReleaseNodeDestroySubscriptionIfEmpty();
        }
        return removed;
    }

    /// <summary>Removes all scoped shortcuts registered on <paramref name="scopeNode"/>.</summary>
    public int UnregisterShortcuts(NodeId scopeNode)
    {
        if (!_scopedShortcuts.Remove(scopeNode, out var map))
        {
            return 0;
        }

        ReleaseNodeDestroySubscriptionIfEmpty();
        return map.Count;
    }

    /// <summary>Removes scoped shortcut entries belonging to nodes that are no longer alive in the arena.</summary>
    public int PruneDeadShortcuts()
    {
        if (_scopedShortcuts.Count == 0)
        {
            return 0;
        }

        List<NodeId>? deadNodes = null;
        foreach (var node in _scopedShortcuts.Keys)
        {
            if (!_arena.IsAlive(node))
            {
                deadNodes ??= new List<NodeId>();
                deadNodes.Add(node);
            }
        }

        if (deadNodes is null)
        {
            return 0;
        }

        for (var i = 0; i < deadNodes.Count; i++)
        {
            _scopedShortcuts.Remove(deadNodes[i]);
        }

        ReleaseNodeDestroySubscriptionIfEmpty();
        return deadNodes.Count;
    }

    private void EnsureNodeDestroySubscription()
    {
        if (!_subscribedToNodeDestroy)
        {
            _arena.NodeDestroyed += OnArenaNodeDestroyed;
            _subscribedToNodeDestroy = true;
        }
    }

    private void ReleaseNodeDestroySubscriptionIfEmpty()
    {
        if (_subscribedToNodeDestroy && _scopedShortcuts.Count == 0)
        {
            _arena.NodeDestroyed -= OnArenaNodeDestroyed;
            _subscribedToNodeDestroy = false;
        }
    }

    private void OnArenaNodeDestroyed(NodeId destroyed)
    {
        if (_scopedShortcuts.Remove(destroyed))
        {
            ReleaseNodeDestroySubscriptionIfEmpty();
        }
    }

    /// <summary>Registers a window/global shortcut evaluated after node-scoped shortcuts.</summary>
    public void RegisterGlobalShortcut(KeyGesture gesture, Action<RoutedEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _globalShortcuts[gesture] = handler;
    }

    /// <summary>Registers a parameterless global shortcut.</summary>
    public void RegisterGlobalShortcut(KeyGesture gesture, Action handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        RegisterGlobalShortcut(gesture, _ => handler());
    }

    /// <summary>Unregisters a global shortcut.</summary>
    public bool UnregisterGlobalShortcut(KeyGesture gesture)
        => _globalShortcuts.Remove(gesture);

    /// <summary>
    /// Routes a key-down press through:
    /// (1) 3-phase <see cref="EventKind.KeyDown"/> dispatch to <see cref="FocusedNode"/> (falling back to <paramref name="root"/>),
    /// (2) innermost-to-root node-scoped shortcuts, (3) global shortcuts, and (4) built-in Tab / Shift+Tab focus navigation.
    /// Listeners calling <see cref="RoutedEvent.PreventDefault"/> suppress shortcuts and built-in Tab traversal.
    /// </summary>
    public bool HandleKeyDown(NodeId root, VirtualKey key, KeyModifiers modifiers = KeyModifiers.None)
    {
        var target = FocusedNode;
        if (target.IsNone)
        {
            if (!_arena.IsAlive(root))
            {
                return false;
            }
            target = root;
        }

        var keyEvent = new RoutedEvent(EventKind.KeyDown, target, bubbles: true, cancelable: true)
        {
            KeyCode = (ushort)key,
            Modifiers = modifiers
        };

        return HandleKeyDown(root, keyEvent);
    }

    /// <summary>Routes a pre-constructed <see cref="EventKind.KeyDown"/> <see cref="RoutedEvent"/> through event dispatch, shortcuts, and Tab navigation.</summary>
    public bool HandleKeyDown(NodeId root, RoutedEvent keyEvent)
    {
        ArgumentNullException.ThrowIfNull(keyEvent);
        if (keyEvent.Target.IsNone || !_arena.IsAlive(keyEvent.Target))
        {
            var fallback = !FocusedNode.IsNone ? FocusedNode : root;
            if (!_arena.IsAlive(fallback))
            {
                return false;
            }
            keyEvent.Target = fallback;
        }

        _ = _arena.DispatchEvent(keyEvent);
        if (keyEvent.IsDefaultPrevented)
        {
            return true;
        }

        var key = (VirtualKey)keyEvent.KeyCode;
        var modifiers = keyEvent.Modifiers;
        var gesture = new KeyGesture(key, modifiers);

        // 1. Node-scoped shortcuts from focused/target node up to root.
        if (_scopedShortcuts.Count > 0)
        {
            var current = !FocusedNode.IsNone ? FocusedNode : keyEvent.Target;
            while (!current.IsNone && _arena.IsAlive(current))
            {
                if (_scopedShortcuts.TryGetValue(current, out var map) && map.TryGetValue(gesture, out var scopedHandler))
                {
                    keyEvent.CurrentTarget = current;
                    keyEvent.Handled = true;
                    scopedHandler(keyEvent);
                    keyEvent.CurrentTarget = NodeId.None;
                    return true;
                }
                if (current == root) break;
                current = _arena.GetTopology(current).Parent;
            }
        }

        // 2. Global shortcuts.
        if (_globalShortcuts.TryGetValue(gesture, out var globalHandler))
        {
            keyEvent.Handled = true;
            globalHandler(keyEvent);
            return true;
        }

        // 3. Built-in Tab / Shift+Tab sequential focus traversal.
        if (key == VirtualKey.Tab && (modifiers & ~KeyModifiers.Shift) == KeyModifiers.None)
        {
            var next = (modifiers & KeyModifiers.Shift) != 0
                ? MoveFocusPrevious(root)
                : MoveFocusNext(root);
            if (!next.IsNone)
            {
                keyEvent.Handled = true;
                return true;
            }
        }

        return keyEvent.Handled;
    }

    private NodeId MoveFocusSequential(NodeId root, bool forward, bool wrap)
    {
        if (!_arena.IsAlive(root))
        {
            return NodeId.None;
        }

        var current = FocusedNode;
        var entries = new List<TabEntry>(16);
        var docOrder = 0;
        CollectTabbable(root, entries, ref docOrder, current, out var currentDocOrder);
        if (entries.Count == 0)
        {
            return NodeId.None;
        }

        entries.Sort(CompareTabEntries);

        var currentIndex = -1;
        if (!current.IsNone)
        {
            for (var i = 0; i < entries.Count; i++)
            {
                if (entries[i].Node == current)
                {
                    currentIndex = i;
                    break;
                }
            }
        }

        NodeId target;
        if (currentIndex >= 0)
        {
            var nextIndex = forward ? currentIndex + 1 : currentIndex - 1;
            if (nextIndex < 0 || nextIndex >= entries.Count)
            {
                if (!wrap)
                {
                    return NodeId.None;
                }
                nextIndex = forward ? 0 : entries.Count - 1;
            }
            target = entries[nextIndex].Node;
        }
        else if (currentDocOrder >= 0)
        {
            // Focused node is in the tree with tabindex < 0 (focusable, not tabbable): jump to adjacent document-order tabbable node.
            target = FindAdjacentByDocumentOrder(entries, currentDocOrder, forward, wrap);
        }
        else
        {
            target = forward ? entries[0].Node : entries[^1].Node;
        }

        if (target.IsNone)
        {
            return NodeId.None;
        }

        return Focus(target, FocusOrigin.Keyboard) ? target : NodeId.None;
    }

    private static NodeId FindAdjacentByDocumentOrder(List<TabEntry> sortedEntries, int anchorDocOrder, bool forward, bool wrap)
    {
        var best = NodeId.None;
        var bestDocOrder = forward ? int.MaxValue : int.MinValue;

        for (var i = 0; i < sortedEntries.Count; i++)
        {
            var entry = sortedEntries[i];
            if (forward)
            {
                if (entry.DocOrder > anchorDocOrder && entry.DocOrder < bestDocOrder)
                {
                    bestDocOrder = entry.DocOrder;
                    best = entry.Node;
                }
            }
            else
            {
                if (entry.DocOrder < anchorDocOrder && entry.DocOrder > bestDocOrder)
                {
                    bestDocOrder = entry.DocOrder;
                    best = entry.Node;
                }
            }
        }

        if (!best.IsNone)
        {
            return best;
        }

        if (!wrap)
        {
            return NodeId.None;
        }

        return forward ? sortedEntries[0].Node : sortedEntries[^1].Node;
    }

    private void CollectTabbable(NodeId node, List<TabEntry> entries, ref int docOrder, NodeId trackedNode, out int trackedDocOrder)
    {
        trackedDocOrder = -1;
        CollectTabbableCore(node, entries, ref docOrder, trackedNode, ref trackedDocOrder);
    }

    private void CollectTabbableCore(NodeId node, List<TabEntry> entries, ref int docOrder, NodeId trackedNode, ref int trackedDocOrder)
    {
        var order = docOrder++;
        if (node == trackedNode)
        {
            trackedDocOrder = order;
        }

        if (_arena.IsTabbable(node))
        {
            var tabIndex = _arena.GetTabIndex(node) ?? 0;
            entries.Add(new TabEntry(node, tabIndex, order));
        }

        var child = _arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            if (_arena.IsAlive(child))
            {
                CollectTabbableCore(child, entries, ref docOrder, trackedNode, ref trackedDocOrder);
            }
            child = _arena.GetTopology(child).NextSibling;
        }
    }

    private static int CompareTabEntries(TabEntry a, TabEntry b)
    {
        var aPos = a.TabIndex > 0;
        var bPos = b.TabIndex > 0;
        if (aPos != bPos)
        {
            return aPos ? -1 : 1;
        }

        if (aPos)
        {
            var cmp = a.TabIndex.CompareTo(b.TabIndex);
            if (cmp != 0) return cmp;
        }

        return a.DocOrder.CompareTo(b.DocOrder);
    }

    private readonly record struct TabEntry(NodeId Node, int TabIndex, int DocOrder);
}

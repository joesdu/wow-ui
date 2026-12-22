namespace WowUI.Core;

/// <summary>
/// Mutable event payload flowing through the 3-phase (Capture -&gt; Target -&gt; Bubble) event dispatch pipeline.
/// Can be reused across dispatches via <see cref="Reset"/> to avoid per-event heap allocations on hot paths.
/// </summary>
public sealed class RoutedEvent
{
    public RoutedEvent(
        EventKind kind,
        NodeId target,
        bool? bubbles = null,
        bool cancelable = true)
    {
        Kind = kind;
        Target = target;
        Bubbles = bubbles ?? DefaultBubbles(kind);
        Cancelable = cancelable;
    }

    /// <summary>Event type being dispatched.</summary>
    public EventKind Kind { get; private set; }

    /// <summary>Original (or pointer-capture retargeted) destination node for this event.</summary>
    public NodeId Target { get; internal set; }

    /// <summary>Node whose listeners are currently being invoked.</summary>
    public NodeId CurrentTarget { get; internal set; }

    /// <summary>Secondary node involved in transition events (e.g. previous/next hovered or focused node).</summary>
    public NodeId RelatedTarget { get; set; }

    /// <summary>Active propagation phase (Capture, Target, or Bubble).</summary>
    public EventPhase Phase { get; internal set; }

    /// <summary>Whether the event ascends from target to root during the Bubble phase.</summary>
    public bool Bubbles { get; private set; }

    /// <summary>Whether <see cref="PreventDefault"/> can cancel default host behavior.</summary>
    public bool Cancelable { get; private set; }

    /// <summary>True once <see cref="StopPropagation"/> or <see cref="StopImmediatePropagation"/> is called.</summary>
    public bool IsPropagationStopped { get; private set; }

    /// <summary>True once <see cref="StopImmediatePropagation"/> is called.</summary>
    public bool IsImmediatePropagationStopped { get; private set; }

    /// <summary>True once <see cref="PreventDefault"/> is called on a cancelable event.</summary>
    public bool IsDefaultPrevented { get; private set; }

    /// <summary>True if at least one listener or legacy handler executed or propagation/default was intercepted.</summary>
    public bool Handled { get; internal set; }

    /// <summary>Pointer identifier (0 for primary mouse pointer).</summary>
    public int PointerId { get; set; }

    /// <summary>Logical X coordinate relative to the window client area.</summary>
    public float PointerX { get; set; }

    /// <summary>Logical Y coordinate relative to the window client area.</summary>
    public float PointerY { get; set; }

    /// <summary>Consecutive click count (1 for single click, 2 for double-click).</summary>
    public int ClickCount { get; set; }

    /// <summary>Horizontal scroll delta (for <see cref="EventKind.Scroll"/>).</summary>
    public float DeltaX { get; set; }

    /// <summary>Vertical scroll delta (for <see cref="EventKind.Scroll"/>).</summary>
    public float DeltaY { get; set; }

    /// <summary>Incremental two-finger pinch scale multiplier (for <see cref="EventKind.PinchZoom"/>; 1.0 = no change).</summary>
    public float ScaleDelta { get; set; } = 1f;

    /// <summary>Cumulative two-finger pinch scale since gesture start (for <see cref="EventKind.PinchZoom"/>).</summary>
    public float CumulativeScale { get; set; } = 1f;

    /// <summary>Pointer button index (0 = primary/left, 1 = auxiliary/middle, 2 = secondary/right).</summary>
    public int PointerButton { get; set; }

    /// <summary>Platform-neutral or Win32 virtual key code (for keyboard events).</summary>
    public ushort KeyCode { get; set; }

    /// <summary>Active keyboard modifier bitmask.</summary>
    public KeyModifiers Modifiers { get; set; }

    /// <summary>Committed or preedit text payload (for text/IME events).</summary>
    public string? Text { get; set; }

    /// <summary>
    /// True when a <see cref="EventKind.TextInput"/> event carries an incremental character/composition chunk
    /// (e.g. from OS <c>WM_CHAR</c> or IME commit) rather than a full-value replacement payload.
    /// </summary>
    public bool IsIncrementalTextInput { get; set; }

    /// <summary>Drag-and-drop data transfer payload attached to <see cref="EventKind.DragStart"/> through <see cref="EventKind.DragEnd"/> events.</summary>
    public DragDataTransfer? DataTransfer { get; set; }

    /// <summary>
    /// Prevents the event from advancing to subsequent nodes in the propagation path while still allowing
    /// remaining listeners on <see cref="CurrentTarget"/> to execute.
    /// </summary>
    public void StopPropagation()
    {
        IsPropagationStopped = true;
        Handled = true;
    }

    /// <summary>
    /// Immediately stops event dispatch, preventing both remaining listeners on <see cref="CurrentTarget"/>
    /// and all subsequent nodes from executing.
    /// </summary>
    public void StopImmediatePropagation()
    {
        IsPropagationStopped = true;
        IsImmediatePropagationStopped = true;
        Handled = true;
    }

    /// <summary>Cancels the default action associated with this event when <see cref="Cancelable"/> is true.</summary>
    public void PreventDefault()
    {
        if (Cancelable)
        {
            IsDefaultPrevented = true;
            Handled = true;
        }
    }

    /// <summary>Resets all state and payload fields so this instance can be reused without allocating.</summary>
    public void Reset(EventKind kind, NodeId target, bool? bubbles = null, bool cancelable = true)
    {
        Kind = kind;
        Target = target;
        CurrentTarget = NodeId.None;
        RelatedTarget = NodeId.None;
        Phase = EventPhase.None;
        Bubbles = bubbles ?? DefaultBubbles(kind);
        Cancelable = cancelable;
        IsPropagationStopped = false;
        IsImmediatePropagationStopped = false;
        IsDefaultPrevented = false;
        Handled = false;
        PointerId = 0;
        PointerButton = 0;
        PointerX = 0f;
        PointerY = 0f;
        ClickCount = 0;
        DeltaX = 0f;
        DeltaY = 0f;
        ScaleDelta = 1f;
        CumulativeScale = 1f;
        KeyCode = 0;
        Modifiers = KeyModifiers.None;
        Text = null;
        IsIncrementalTextInput = false;
        DataTransfer = null;
    }

    /// <summary>Returns the W3C-aligned default bubbling behavior for an <see cref="EventKind"/>.</summary>
    public static bool DefaultBubbles(EventKind kind) => kind switch
    {
        EventKind.PointerEnter => false,
        EventKind.PointerLeave => false,
        EventKind.DragEnter => false,
        EventKind.DragLeave => false,
        EventKind.Focus => false,
        EventKind.Blur => false,
        _ => true
    };

    /// <summary>Returns true for pointer events that are retargeted to the active pointer-capture owner.</summary>
    internal static bool IsCaptureRedirectedPointerEvent(EventKind kind) => kind switch
    {
        EventKind.PointerMove => true,
        EventKind.PointerDown => true,
        EventKind.PointerUp => true,
        EventKind.PointerCancel => true,
        EventKind.Click => true,
        EventKind.DoubleClick => true,
        _ => false
    };
}

internal readonly record struct RoutedEventListener(Action<RoutedEvent> Handler, bool UseCapture);

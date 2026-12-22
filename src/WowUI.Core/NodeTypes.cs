using System.Diagnostics.CodeAnalysis;

namespace WowUI.Core;

/// <summary>
/// Generational 32-bit handle (24-bit slot index + 8-bit generation) preventing dangling node references.
/// </summary>
public readonly record struct NodeId(uint RawValue)
{
    public static readonly NodeId None = new(0);

    public NodeId(int index, byte generation)
        : this(((uint)generation << 24) | ((uint)index & 0x00FF_FFFFu))
    {
    }

    public int Index => (int)(RawValue & 0x00FF_FFFFu);
    public byte Generation => (byte)(RawValue >> 24);
    public bool IsNone => RawValue == 0;

    public override string ToString() => IsNone ? "NodeId(None)" : $"NodeId({Index}#{Generation})";
}

public enum ElementTag : ushort
{
    Root = 0,
    Div = 1,
    Span = 2,
    Text = 3,
    Button = 4,
    Input = 5,
    Image = 6,
    ScrollView = 7,
    VirtualList = 8,
    Portal = 9,
    Overlay = 10,
    Path = 11,
    Custom = 100
}

[Flags]
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Bitmask enum name is part of the documented architecture and emitted by WowUI.Compiler generated code.")]
public enum ElementStateFlags : uint
{
    None = 0,
    Hover = 1 << 0,
    Active = 1 << 1,
    Focus = 1 << 2,
    FocusVisible = 1 << 3,
    Disabled = 1 << 4,
    Checked = 1 << 5,
    Selected = 1 << 6,
    Loading = 1 << 7,
    Dragging = 1 << 8,
    DragOver = 1 << 9
}

[Flags]
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Bitmask enum name is part of the documented architecture (dirty-flag propagation).")]
public enum DirtyFlags : byte
{
    None = 0,
    Style = 1 << 0,
    Layout = 1 << 1,
    Paint = 1 << 2,
    Compositor = 1 << 3,
    SubtreeDirty = 1 << 4,
    All = Style | Layout | Paint | Compositor
}

[Flags]
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Bitmask enum name is part of the documented architecture (relayout/repaint boundaries).")]
public enum NodeBoundaryFlags : byte
{
    None = 0,
    RelayoutBoundary = 1 << 0,
    RepaintBoundary = 1 << 1,
    /// <summary>Excludes this node and its subtree from pointer hit-testing (CSS <c>pointer-events: none</c>).</summary>
    IgnoreHitTest = 1 << 2,
    /// <summary>Marks this node as an explicit drag source for pointer-initiated drag-and-drop.</summary>
    Draggable = 1 << 3
}

public enum EventKind : byte
{
    PointerEnter = 1,
    PointerLeave = 2,
    PointerDown = 3,
    PointerUp = 4,
    Click = 5,
    Focus = 6,
    Blur = 7,
    TextInput = 8,
    KeyDown = 9,
    Scroll = 10,
    PointerMove = 11,
    DoubleClick = 12,
    KeyUp = 13,
    PointerCancel = 14,
    GotPointerCapture = 15,
    LostPointerCapture = 16,
    CompositionStart = 17,
    CompositionUpdate = 18,
    CompositionEnd = 19,
    DragStart = 20,
    DragMove = 21,
    DragEnter = 22,
    DragOver = 23,
    DragLeave = 24,
    Drop = 25,
    DragEnd = 26,
    PinchZoom = 27
}

/// <summary>Phase of a 3-phase routed event dispatch (Capture -> Target -> Bubble).</summary>
public enum EventPhase : byte
{
    None = 0,
    Capture = 1,
    Target = 2,
    Bubble = 3
}

/// <summary>Keyboard modifier bitmask attached to keyboard and pointer input events.</summary>
[Flags]
public enum KeyModifiers : byte
{
    None = 0,
    Shift = 1 << 0,
    Control = 1 << 1,
    Alt = 1 << 2,
    Meta = 1 << 3
}

public enum RenderExecutionMode : byte
{
    /// <summary>Single-threaded synchronous pipeline (default for WebAssembly without SharedArrayBuffer).</summary>
    SingleThreaded = 0,
    /// <summary>UI thread builds immutable DisplayList; Raster thread submits to Impeller GPU queue.</summary>
    DualThreadPipelined = 1
}

/// <summary>Inherited inline layout direction (CSS <c>direction: ltr | rtl</c>) shared by Style, Flexbox/Grid layout, and i18n.</summary>
public enum LayoutDirection : byte
{
    Ltr = 0,
    Rtl = 1
}

public readonly record struct LayoutRect(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;
    public float Bottom => Y + Height;

    public bool Contains(float px, float py)
        => px >= X && px <= Right && py >= Y && py <= Bottom;
}

public readonly record struct EdgeInsets(float Top, float Right, float Bottom, float Left)
{
    public static readonly EdgeInsets Zero = new(0, 0, 0, 0);
    public static EdgeInsets All(float value) => new(value, value, value, value);
    public static EdgeInsets Symmetric(float vertical, float horizontal) => new(vertical, horizontal, vertical, horizontal);
    public float Horizontal => Left + Right;
    public float Vertical => Top + Bottom;
}

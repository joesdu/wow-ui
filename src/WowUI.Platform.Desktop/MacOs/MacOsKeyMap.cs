using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.MacOs;

/// <summary>
/// Pure C# macOS Carbon/AppKit hardware virtual keycode (<c>kVK_*</c>), modifier flag,
/// Cocoa coordinate-flip, cursor selector, and scroll wheel decoders (unit-testable on any OS).
/// </summary>
public static class MacOsKeyMap
{
    // NSEventModifierFlags bitmasks from AppKit/NSEvent.h
    public const nuint ModifierFlagShift = 1u << 17;
    public const nuint ModifierFlagControl = 1u << 18;
    public const nuint ModifierFlagOption = 1u << 19;
    public const nuint ModifierFlagCommand = 1u << 20;

    /// <summary>Maps a macOS hardware virtual keycode (<c>NSEvent.keyCode</c>, <c>HIToolbox/Events.h</c>) to <see cref="VirtualKey"/>.</summary>
    public static VirtualKey MapKeyCode(ushort keyCode) => keyCode switch
    {
        // ANSI letters
        0x00 => VirtualKey.A,
        0x01 => VirtualKey.S,
        0x02 => VirtualKey.D,
        0x03 => VirtualKey.F,
        0x04 => VirtualKey.H,
        0x05 => VirtualKey.G,
        0x06 => VirtualKey.Z,
        0x07 => VirtualKey.X,
        0x08 => VirtualKey.C,
        0x09 => VirtualKey.V,
        0x0B => VirtualKey.B,
        0x0C => VirtualKey.Q,
        0x0D => VirtualKey.W,
        0x0E => VirtualKey.E,
        0x0F => VirtualKey.R,
        0x10 => VirtualKey.Y,
        0x11 => VirtualKey.T,
        0x1F => VirtualKey.O,
        0x20 => VirtualKey.U,
        0x22 => VirtualKey.I,
        0x23 => VirtualKey.P,
        0x25 => VirtualKey.L,
        0x26 => VirtualKey.J,
        0x28 => VirtualKey.K,
        0x2D => VirtualKey.N,
        0x2E => VirtualKey.M,

        // ANSI top-row digits
        0x12 => VirtualKey.D1,
        0x13 => VirtualKey.D2,
        0x14 => VirtualKey.D3,
        0x15 => VirtualKey.D4,
        0x16 => VirtualKey.D6,
        0x17 => VirtualKey.D5,
        0x19 => VirtualKey.D9,
        0x1A => VirtualKey.D7,
        0x1C => VirtualKey.D8,
        0x1D => VirtualKey.D0,

        // Control & editing keys
        0x24 => VirtualKey.Enter,      // kVK_Return
        0x4C => VirtualKey.Enter,      // kVK_ANSI_KeypadEnter
        0x30 => VirtualKey.Tab,        // kVK_Tab
        0x31 => VirtualKey.Space,      // kVK_Space
        0x33 => VirtualKey.Backspace,  // kVK_Delete (macOS Backspace)
        0x35 => VirtualKey.Escape,     // kVK_Escape
        0x72 => VirtualKey.Insert,     // kVK_Help
        0x73 => VirtualKey.Home,       // kVK_Home
        0x74 => VirtualKey.PageUp,     // kVK_PageUp
        0x75 => VirtualKey.Delete,     // kVK_ForwardDelete
        0x77 => VirtualKey.End,        // kVK_End
        0x79 => VirtualKey.PageDown,   // kVK_PageDown
        0x7B => VirtualKey.Left,       // kVK_LeftArrow
        0x7C => VirtualKey.Right,      // kVK_RightArrow
        0x7D => VirtualKey.Down,       // kVK_DownArrow
        0x7E => VirtualKey.Up,         // kVK_UpArrow

        // Function keys F1..F12
        0x7A => VirtualKey.F1,
        0x78 => VirtualKey.F2,
        0x63 => VirtualKey.F3,
        0x76 => VirtualKey.F4,
        0x60 => VirtualKey.F5,
        0x61 => VirtualKey.F6,
        0x62 => VirtualKey.F7,
        0x64 => VirtualKey.F8,
        0x65 => VirtualKey.F9,
        0x6D => VirtualKey.F10,
        0x67 => VirtualKey.F11,
        0x6F => VirtualKey.F12,

        _ => VirtualKey.None
    };

    /// <summary>Maps AppKit <c>NSEventModifierFlags</c> to WowUI <see cref="KeyModifiers"/>.</summary>
    public static KeyModifiers MapModifiers(nuint modifierFlags)
    {
        var mods = KeyModifiers.None;
        if ((modifierFlags & ModifierFlagShift) != 0) mods |= KeyModifiers.Shift;
        if ((modifierFlags & ModifierFlagControl) != 0) mods |= KeyModifiers.Control;
        if ((modifierFlags & ModifierFlagOption) != 0) mods |= KeyModifiers.Alt;
        if ((modifierFlags & ModifierFlagCommand) != 0) mods |= KeyModifiers.Meta;
        return mods;
    }

    /// <summary>Converts a Cocoa bottom-left content coordinate into WowUI top-left logical coordinates.</summary>
    public static (float LogicalX, float LogicalY) CocoaPointToLogical(CGPoint cocoaPoint, double contentHeight)
        => ((float)cocoaPoint.X, (float)(contentHeight - cocoaPoint.Y));

    /// <summary>Converts Cocoa <c>NSEvent</c> scroll deltas into a normalized WowUI <see cref="MouseWheelEvent"/>.</summary>
    public static MouseWheelEvent DecodeScrollWheel(
        float logicalX,
        float logicalY,
        double scrollingDeltaX,
        double scrollingDeltaY,
        bool hasPreciseDeltas)
    {
        // Trackpad precise deltas are already in logical points; mouse wheel deltas are in scroll lines (~120 per notch).
        var scale = hasPreciseDeltas ? (1f / 12f) : 1f;
        var dx = (float)(scrollingDeltaX * scale);
        var dy = (float)(scrollingDeltaY * scale);
        var isHorizontal = MathF.Abs(dx) > MathF.Abs(dy);
        var dominant = isHorizontal ? dx : dy;
        var rawDelta = (short)Math.Clamp((int)MathF.Round(dominant * 120f), short.MinValue, short.MaxValue);
        return new MouseWheelEvent(logicalX, logicalY, dx, dy, rawDelta, isHorizontal);
    }

    /// <summary>Maps a WowUI <see cref="CursorKind"/> to the corresponding AppKit <c>NSCursor</c> class selector name.</summary>
    public static string GetCursorSelectorName(CursorKind cursor) => cursor switch
    {
        CursorKind.Hand => "pointingHandCursor",
        CursorKind.Text => "IBeamCursor",
        CursorKind.Crosshair => "crosshairCursor",
        CursorKind.NotAllowed => "operationNotAllowedCursor",
        CursorKind.ResizeNS => "resizeUpDownCursor",
        CursorKind.ResizeEW => "resizeLeftRightCursor",
        CursorKind.Move => "closedHandCursor",
        _ => "arrowCursor"
    };
}

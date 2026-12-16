using System.Globalization;
using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.Linux;

/// <summary>
/// Pure C# Linux keyboard, pointer, scroll, cursor, and HiDPI decoders covering both
/// X11 (<c>KeySym</c>, <c>Xft.dpi</c>, button 4/5/6/7) and Wayland (Linux <c>evdev</c> keycodes,
/// <c>wl_pointer.axis</c>, <c>wl_output.scale</c> / <c>wp_fractional_scale_v1</c>).
/// </summary>
public static class LinuxKeyMap
{
    // X11 modifier state bitmasks (<X11/X.h>)
    public const uint X11ShiftMask = 1u << 0;
    public const uint X11ControlMask = 1u << 2;
    public const uint X11Mod1Mask = 1u << 3;  // Alt
    public const uint X11Mod4Mask = 1u << 6;  // Super / Meta

    // Wayland / XKB common modifier bitmasks
    public const uint XkbShiftMask = 1u << 0;
    public const uint XkbControlMask = 1u << 2;
    public const uint XkbAltMask = 1u << 3;
    public const uint XkbMetaMask = 1u << 6;

    // Wayland wl_pointer.axis enum
    public const uint WaylandAxisVerticalScroll = 0u;
    public const uint WaylandAxisHorizontalScroll = 1u;

    // X11 standard font cursor shape IDs (<X11/cursorfont.h>)
    public const uint XcCrosshair = 34u;
    public const uint XcFleur = 52u;
    public const uint XcHand2 = 60u;
    public const uint XcLeftPtr = 68u;
    public const uint XcPirate = 88u;
    public const uint XcSbHDoubleArrow = 108u;
    public const uint XcSbVDoubleArrow = 116u;
    public const uint XcWatch = 150u;
    public const uint XcXterm = 152u;

    /// <summary>Maps an X11 <c>KeySym</c> (<c>&lt;X11/keysymdef.h&gt;</c>) to WowUI <see cref="VirtualKey"/>.</summary>
    public static VirtualKey MapX11KeySym(uint keySym)
    {
        if (keySym is >= 0x0061u and <= 0x007Au)
        {
            return (VirtualKey)((ushort)VirtualKey.A + (keySym - 0x0061u));
        }

        if (keySym is >= 0x0041u and <= 0x005Au)
        {
            return (VirtualKey)((ushort)VirtualKey.A + (keySym - 0x0041u));
        }

        if (keySym is >= 0x0030u and <= 0x0039u)
        {
            return (VirtualKey)((ushort)VirtualKey.D0 + (keySym - 0x0030u));
        }

        if (keySym is >= 0xFFBEu and <= 0xFFC9u)
        {
            return (VirtualKey)((ushort)VirtualKey.F1 + (keySym - 0xFFBEu));
        }

        return keySym switch
        {
            0x0020u => VirtualKey.Space,      // XK_space
            0xFF08u => VirtualKey.Backspace,  // XK_BackSpace
            0xFF09u => VirtualKey.Tab,        // XK_Tab
            0xFF0Du => VirtualKey.Enter,      // XK_Return
            0xFF8Du => VirtualKey.Enter,      // XK_KP_Enter
            0xFF1Bu => VirtualKey.Escape,     // XK_Escape
            0xFF50u => VirtualKey.Home,       // XK_Home
            0xFF51u => VirtualKey.Left,       // XK_Left
            0xFF52u => VirtualKey.Up,         // XK_Up
            0xFF53u => VirtualKey.Right,      // XK_Right
            0xFF54u => VirtualKey.Down,       // XK_Down
            0xFF55u => VirtualKey.PageUp,     // XK_Page_Up
            0xFF56u => VirtualKey.PageDown,   // XK_Page_Down
            0xFF57u => VirtualKey.End,        // XK_End
            0xFF63u => VirtualKey.Insert,     // XK_Insert
            0xFFFFu => VirtualKey.Delete,     // XK_Delete
            _ => VirtualKey.None
        };
    }

    /// <summary>
    /// Maps a Linux <c>evdev</c> hardware keycode (<c>&lt;linux/input-event-codes.h&gt;</c>,
    /// delivered directly by Wayland <c>wl_keyboard.key</c>) to WowUI <see cref="VirtualKey"/>.
    /// </summary>
    public static VirtualKey MapEvdevKeyCode(uint evdevKeyCode) => evdevKeyCode switch
    {
        1u => VirtualKey.Escape,       // KEY_ESC
        2u => VirtualKey.D1,
        3u => VirtualKey.D2,
        4u => VirtualKey.D3,
        5u => VirtualKey.D4,
        6u => VirtualKey.D5,
        7u => VirtualKey.D6,
        8u => VirtualKey.D7,
        9u => VirtualKey.D8,
        10u => VirtualKey.D9,
        11u => VirtualKey.D0,
        14u => VirtualKey.Backspace,   // KEY_BACKSPACE
        15u => VirtualKey.Tab,         // KEY_TAB
        16u => VirtualKey.Q,
        17u => VirtualKey.W,
        18u => VirtualKey.E,
        19u => VirtualKey.R,
        20u => VirtualKey.T,
        21u => VirtualKey.Y,
        22u => VirtualKey.U,
        23u => VirtualKey.I,
        24u => VirtualKey.O,
        25u => VirtualKey.P,
        28u => VirtualKey.Enter,       // KEY_ENTER
        30u => VirtualKey.A,
        31u => VirtualKey.S,
        32u => VirtualKey.D,
        33u => VirtualKey.F,
        34u => VirtualKey.G,
        35u => VirtualKey.H,
        36u => VirtualKey.J,
        37u => VirtualKey.K,
        38u => VirtualKey.L,
        44u => VirtualKey.Z,
        45u => VirtualKey.X,
        46u => VirtualKey.C,
        47u => VirtualKey.V,
        48u => VirtualKey.B,
        49u => VirtualKey.N,
        50u => VirtualKey.M,
        57u => VirtualKey.Space,       // KEY_SPACE
        59u => VirtualKey.F1,
        60u => VirtualKey.F2,
        61u => VirtualKey.F3,
        62u => VirtualKey.F4,
        63u => VirtualKey.F5,
        64u => VirtualKey.F6,
        65u => VirtualKey.F7,
        66u => VirtualKey.F8,
        67u => VirtualKey.F9,
        68u => VirtualKey.F10,
        87u => VirtualKey.F11,
        88u => VirtualKey.F12,
        96u => VirtualKey.Enter,       // KEY_KPENTER
        102u => VirtualKey.Home,       // KEY_HOME
        103u => VirtualKey.Up,         // KEY_UP
        104u => VirtualKey.PageUp,     // KEY_PAGEUP
        105u => VirtualKey.Left,       // KEY_LEFT
        106u => VirtualKey.Right,      // KEY_RIGHT
        107u => VirtualKey.End,        // KEY_END
        108u => VirtualKey.Down,       // KEY_DOWN
        109u => VirtualKey.PageDown,   // KEY_PAGEDOWN
        110u => VirtualKey.Insert,     // KEY_INSERT
        111u => VirtualKey.Delete,     // KEY_DELETE
        _ => VirtualKey.None
    };

    /// <summary>Maps an X11 event <c>state</c> mask to WowUI <see cref="KeyModifiers"/>.</summary>
    public static KeyModifiers MapX11Modifiers(uint x11State)
    {
        var mods = KeyModifiers.None;
        if ((x11State & X11ShiftMask) != 0) mods |= KeyModifiers.Shift;
        if ((x11State & X11ControlMask) != 0) mods |= KeyModifiers.Control;
        if ((x11State & X11Mod1Mask) != 0) mods |= KeyModifiers.Alt;
        if ((x11State & X11Mod4Mask) != 0) mods |= KeyModifiers.Meta;
        return mods;
    }

    /// <summary>Maps Wayland / XKB depressed modifier mask to WowUI <see cref="KeyModifiers"/>.</summary>
    public static KeyModifiers MapXkbModifiers(uint depressedMods)
    {
        var mods = KeyModifiers.None;
        if ((depressedMods & XkbShiftMask) != 0) mods |= KeyModifiers.Shift;
        if ((depressedMods & XkbControlMask) != 0) mods |= KeyModifiers.Control;
        if ((depressedMods & XkbAltMask) != 0) mods |= KeyModifiers.Alt;
        if ((depressedMods & XkbMetaMask) != 0) mods |= KeyModifiers.Meta;
        return mods;
    }

    /// <summary>
    /// Parses <c>Xft.dpi</c> from an X11 resource manager string (<c>XResourceManagerString</c>) into a scale factor
    /// (<c>dpi / 96f</c>, clamped to <c>[0.5, 4.0]</c>).
    /// </summary>
    public static float ParseXftDpiScale(string? xResourcesString, float fallback = 1f)
    {
        if (string.IsNullOrWhiteSpace(xResourcesString))
        {
            return Math.Clamp(fallback, 0.5f, 4f);
        }

        var span = xResourcesString.AsSpan();
        while (!span.IsEmpty)
        {
            var nl = span.IndexOf('\n');
            var line = nl >= 0 ? span[..nl] : span;
            span = nl >= 0 ? span[(nl + 1)..] : ReadOnlySpan<char>.Empty;

            var trimmed = line.Trim();
            if (!trimmed.StartsWith("Xft.dpi:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var valueSpan = trimmed["Xft.dpi:".Length..].Trim();
            if (float.TryParse(valueSpan, NumberStyles.Float, CultureInfo.InvariantCulture, out var dpi)
                && float.IsFinite(dpi)
                && dpi >= 48f
                && dpi <= 480f)
            {
                return Math.Clamp(dpi / 96f, 0.5f, 4f);
            }
        }

        return Math.Clamp(fallback, 0.5f, 4f);
    }

    /// <summary>Computes the effective Wayland scale factor from integer <c>wl_output.scale</c> or <c>wp_fractional_scale_v1</c> (in 1/120ths).</summary>
    public static float ComputeWaylandScaleFactor(int wlOutputScale, uint fractionalScale120 = 0)
    {
        if (fractionalScale120 >= 60u && fractionalScale120 <= 480u)
        {
            return fractionalScale120 / 120f;
        }

        return Math.Clamp(wlOutputScale > 0 ? (float)wlOutputScale : 1f, 0.5f, 4f);
    }

    /// <summary>Decodes X11 scroll button presses (4=up, 5=down, 6=left, 7=right) into a <see cref="MouseWheelEvent"/>.</summary>
    public static bool TryDecodeX11ScrollButton(uint button, float logicalX, float logicalY, out MouseWheelEvent wheelEvent)
    {
        switch (button)
        {
            case 4u:
                wheelEvent = new MouseWheelEvent(logicalX, logicalY, 0f, 1f, 120, IsHorizontal: false);
                return true;
            case 5u:
                wheelEvent = new MouseWheelEvent(logicalX, logicalY, 0f, -1f, -120, IsHorizontal: false);
                return true;
            case 6u:
                wheelEvent = new MouseWheelEvent(logicalX, logicalY, -1f, 0f, -120, IsHorizontal: true);
                return true;
            case 7u:
                wheelEvent = new MouseWheelEvent(logicalX, logicalY, 1f, 0f, 120, IsHorizontal: true);
                return true;
            default:
                wheelEvent = default;
                return false;
        }
    }

    /// <summary>Decodes a Wayland <c>wl_pointer.axis</c> event (wl_fixed / 256.0 logical surface units) into <see cref="MouseWheelEvent"/>.</summary>
    public static MouseWheelEvent DecodeWaylandAxisScroll(uint axis, double axisValue, float logicalX, float logicalY)
    {
        // Wayland vertical positive axis value scrolls down; WowUI convention matches Win32 (+Y scrolls up).
        var notches = (float)(-axisValue / 15.0);
        var isHorizontal = axis == WaylandAxisHorizontalScroll;
        var dx = isHorizontal ? -notches : 0f;
        var dy = isHorizontal ? 0f : notches;
        var dominant = isHorizontal ? dx : dy;
        var rawDelta = (short)Math.Clamp((int)MathF.Round(dominant * 120f), short.MinValue, short.MaxValue);
        return new MouseWheelEvent(logicalX, logicalY, dx, dy, rawDelta, isHorizontal);
    }

    /// <summary>Maps a WowUI <see cref="CursorKind"/> to an X11 standard cursor font glyph constant (<c>XC_*</c>).</summary>
    public static uint GetX11FontCursorShape(CursorKind cursor) => cursor switch
    {
        CursorKind.Hand => XcHand2,
        CursorKind.Text => XcXterm,
        CursorKind.Crosshair => XcCrosshair,
        CursorKind.Wait => XcWatch,
        CursorKind.NotAllowed => XcPirate,
        CursorKind.ResizeNS => XcSbVDoubleArrow,
        CursorKind.ResizeEW => XcSbHDoubleArrow,
        CursorKind.Move => XcFleur,
        _ => XcLeftPtr
    };
}

using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;

namespace WowUI.Platform.Desktop;

/// <summary>Thread-safe handle-to-window registry backed by <see cref="ConcurrentDictionary{TKey, TValue}"/>.</summary>
public sealed class NativeWindowRegistry<TWindow> where TWindow : class
{
    private readonly ConcurrentDictionary<nint, TWindow> _entries = new();

    public int Count => _entries.Count;

    public bool TryRegister(nint handle, TWindow window)
        => handle != 0 && _entries.TryAdd(handle, window);

    public void RegisterOrReplace(nint handle, TWindow window)
    {
        if (handle != 0)
        {
            _entries[handle] = window;
        }
    }

    public bool TryGet(nint handle, out TWindow? window)
        => _entries.TryGetValue(handle, out window);

    public bool TryUnregister(nint handle)
        => handle != 0 && _entries.TryRemove(handle, out _);
}

/// <summary>Decoded Win32 mouse pointer message kind.</summary>
public enum Win32PointerMessageKind : byte
{
    None = 0,
    Move = 1,
    LeftDown = 2,
    LeftUp = 3,
    LeftDoubleClick = 4
}

/// <summary>Pure C# Win32 input message decoding helpers (unit-testable without OS windows).</summary>
public static class Win32InputDecoder
{
    public const int WheelDelta = 120;
    public const int HitTestClient = 1;

    public const uint CsVRedraw = 0x0001;
    public const uint CsHRedraw = 0x0002;
    public const uint CsDblClks = 0x0008;
    public const uint CsOwnDc = 0x0020;

    /// <summary>Window class style flags used by <see cref="Win32NativeWindow"/> (includes <c>CS_DBLCLKS</c>).</summary>
    public const uint DefaultWindowClassStyle = CsHRedraw | CsVRedraw | CsDblClks | CsOwnDc;

    public const uint WmMouseMove = 0x0200;
    public const uint WmLeftButtonDown = 0x0201;
    public const uint WmLeftButtonUp = 0x0202;
    public const uint WmLeftButtonDoubleClick = 0x0203;
    public const uint WmRightButtonDown = 0x0204;
    public const uint WmRightButtonUp = 0x0205;
    public const uint WmRightButtonDoubleClick = 0x0206;
    public const uint WmMiddleButtonDown = 0x0207;
    public const uint WmMiddleButtonUp = 0x0208;
    public const uint WmMiddleButtonDoubleClick = 0x0209;
    public const uint WmCaptureChanged = 0x0215;

    public const int IdcArrow = 32512;
    public const int IdcIBeam = 32513;
    public const int IdcWait = 32514;
    public const int IdcCross = 32515;
    public const int IdcSizeNwSe = 32642;
    public const int IdcSizeNeSw = 32643;
    public const int IdcSizeWe = 32644;
    public const int IdcSizeNs = 32645;
    public const int IdcSizeAll = 32646;
    public const int IdcNo = 32648;
    public const int IdcHand = 32649;

    /// <summary>Extracts signed 16-bit (X, Y) coordinates from a Win32 <c>lParam</c> (preserving negative multi-monitor coords).</summary>
    public static (int X, int Y) DecodeSignedPoint(nint lParam)
    {
        var raw = unchecked((long)lParam);
        var x = unchecked((short)(raw & 0xFFFF));
        var y = unchecked((short)((raw >> 16) & 0xFFFF));
        return (x, y);
    }

    /// <summary>Converts a Win32 pointer message <c>lParam</c> to logical window coordinates using <paramref name="scaleFactor"/>.</summary>
    public static (float LogicalX, float LogicalY) DecodeLogicalPoint(nint lParam, float scaleFactor)
    {
        var (px, py) = DecodeSignedPoint(lParam);
        var invScale = 1f / MathF.Max(0.5f, scaleFactor);
        return (px * invScale, py * invScale);
    }

    /// <summary>Decodes Win32 client-area pointer messages (<c>WM_MOUSEMOVE</c>, <c>WM_LBUTTONDOWN</c>, <c>WM_LBUTTONUP</c>, <c>WM_LBUTTONDBLCLK</c>).</summary>
    public static bool TryDecodePointerMessage(
        uint msg,
        nint lParam,
        float scaleFactor,
        out Win32PointerMessageKind kind,
        out float logicalX,
        out float logicalY)
    {
        kind = msg switch
        {
            WmMouseMove => Win32PointerMessageKind.Move,
            WmLeftButtonDown => Win32PointerMessageKind.LeftDown,
            WmLeftButtonUp => Win32PointerMessageKind.LeftUp,
            WmLeftButtonDoubleClick => Win32PointerMessageKind.LeftDoubleClick,
            _ => Win32PointerMessageKind.None
        };

        if (kind == Win32PointerMessageKind.None)
        {
            logicalX = 0f;
            logicalY = 0f;
            return false;
        }

        (logicalX, logicalY) = DecodeLogicalPoint(lParam, scaleFactor);
        return true;
    }

    /// <summary>Extracts signed wheel delta and normalized notch count (<c>raw / 120f</c>) from <c>WM_MOUSEWHEEL</c> / <c>WM_MOUSEHWHEEL</c> <c>wParam</c>.</summary>
    public static (short RawDelta, float Notches) DecodeWheelDelta(nuint wParam)
    {
        var rawDelta = unchecked((short)((wParam >> 16) & 0xFFFF));
        return (rawDelta, rawDelta / (float)WheelDelta);
    }

    /// <summary>Returns true when <c>WM_SETCURSOR</c> hit-test code targets the client area (<c>HTCLIENT</c>).</summary>
    public static bool IsClientAreaHitTest(nint lParam)
        => unchecked((short)(lParam & 0xFFFF)) == HitTestClient;

    /// <summary>Maps a platform-neutral <see cref="CursorKind"/> to its Win32 <c>IDC_*</c> system cursor resource identifier.</summary>
    public static nint MapCursorResourceId(CursorKind kind) => kind switch
    {
        CursorKind.Hand => IdcHand,
        CursorKind.Text => IdcIBeam,
        CursorKind.Crosshair => IdcCross,
        CursorKind.Wait => IdcWait,
        CursorKind.NotAllowed => IdcNo,
        CursorKind.ResizeNS => IdcSizeNs,
        CursorKind.ResizeEW => IdcSizeWe,
        CursorKind.ResizeNESW => IdcSizeNeSw,
        CursorKind.ResizeNWSE => IdcSizeNwSe,
        CursorKind.Move => IdcSizeAll,
        _ => IdcArrow
    };

    /// <summary>
    /// Decodes a UTF-16 <c>WM_CHAR</c> code unit, combining UTF-16 surrogate pairs into a single string
    /// and filtering non-printable control characters (<c>&lt; 0x20</c>, <c>0x7F</c>).
    /// </summary>
    public static bool TryDecodeWmChar(nuint wParam, ref char pendingHighSurrogate, out string? text)
    {
        var codeUnit = unchecked((char)(wParam & 0xFFFF));
        text = null;

        if (char.IsHighSurrogate(codeUnit))
        {
            pendingHighSurrogate = codeUnit;
            return false;
        }

        if (char.IsLowSurrogate(codeUnit))
        {
            if (pendingHighSurrogate != '\0')
            {
                var high = pendingHighSurrogate;
                pendingHighSurrogate = '\0';
                if (Rune.TryCreate(high, codeUnit, out _))
                {
                    text = string.Create(2, (high, codeUnit), static (span, pair) =>
                    {
                        span[0] = pair.high;
                        span[1] = pair.codeUnit;
                    });
                    return true;
                }
            }
            return false;
        }

        pendingHighSurrogate = '\0';
        if (char.IsControl(codeUnit))
        {
            return false;
        }

        text = codeUnit.ToString();
        return true;
    }

    /// <summary>Decodes a Win32 <c>WM_KEYDOWN</c> / <c>WM_SYSKEYDOWN</c> <c>wParam</c> into a <see cref="VirtualKey"/>.</summary>
    public static bool TryDecodeVirtualKey(nuint wParam, out VirtualKey key)
    {
        var raw = unchecked((ushort)(wParam & 0xFFFF));
        key = raw switch
        {
            (ushort)VirtualKey.Backspace => VirtualKey.Backspace,
            (ushort)VirtualKey.Tab => VirtualKey.Tab,
            (ushort)VirtualKey.Enter => VirtualKey.Enter,
            (ushort)VirtualKey.Escape => VirtualKey.Escape,
            (ushort)VirtualKey.Space => VirtualKey.Space,
            (ushort)VirtualKey.PageUp => VirtualKey.PageUp,
            (ushort)VirtualKey.PageDown => VirtualKey.PageDown,
            (ushort)VirtualKey.End => VirtualKey.End,
            (ushort)VirtualKey.Home => VirtualKey.Home,
            (ushort)VirtualKey.Left => VirtualKey.Left,
            (ushort)VirtualKey.Up => VirtualKey.Up,
            (ushort)VirtualKey.Right => VirtualKey.Right,
            (ushort)VirtualKey.Down => VirtualKey.Down,
            (ushort)VirtualKey.Insert => VirtualKey.Insert,
            (ushort)VirtualKey.Delete => VirtualKey.Delete,
            >= (ushort)VirtualKey.D0 and <= (ushort)VirtualKey.D9 => (VirtualKey)raw,
            >= (ushort)VirtualKey.A and <= (ushort)VirtualKey.Z => (VirtualKey)raw,
            >= (ushort)VirtualKey.F1 and <= (ushort)VirtualKey.F12 => (VirtualKey)raw,
            _ => VirtualKey.None
        };
        return key != VirtualKey.None;
    }

    /// <summary>Builds a <see cref="KeyModifiers"/> bitmask from Win32 <c>GetKeyState</c> high-bit press flags.</summary>
    public static KeyModifiers DecodeKeyModifiers(bool ctrlDown, bool shiftDown, bool altDown, bool metaDown)
    {
        var modifiers = KeyModifiers.None;
        if (ctrlDown) modifiers |= KeyModifiers.Control;
        if (shiftDown) modifiers |= KeyModifiers.Shift;
        if (altDown) modifiers |= KeyModifiers.Alt;
        if (metaDown) modifiers |= KeyModifiers.Meta;
        return modifiers;
    }
}

public enum DesktopKey : ushort
{
    Unknown = 0,
    Escape = 0x1B,
    Space = 0x20,
    Enter = 0x0D,
    KeyL = 0x4C,
    KeyT = 0x54,
    F12 = 0x7B
}

/// <summary>Frame pacing strategy controlling desktop render loop cadence.</summary>
public enum FramePaceMode : byte
{
    /// <summary>Synchronizes each frame with Windows DWM VBlank (native display refresh rate).</summary>
    VSync = 0,
    /// <summary>High-resolution 120 Hz pacing (8.33 ms target frame interval).</summary>
    Fps120 = 1,
    /// <summary>High-resolution 240 Hz pacing (4.17 ms target frame interval).</summary>
    Fps240 = 2,
    /// <summary>No frame pacing wait; submits frames at maximum GPU/swapchain throughput.</summary>
    Uncapped = 3
}

/// <summary>Physical screen-space integer rectangle (<c>Left &lt;= Right</c>, <c>Top &lt;= Bottom</c>).</summary>
public readonly struct Win32ScreenRect(int left, int top, int right, int bottom)
{
    public int Left { get; } = left;
    public int Top { get; } = top;
    public int Right { get; } = right;
    public int Bottom { get; } = bottom;
    public int Width => Math.Max(0, Right - Left);
    public int Height => Math.Max(0, Bottom - Top);
    public bool IsEmpty => Right <= Left || Bottom <= Top;

    public bool Intersects(Win32ScreenRect other)
        => !IsEmpty && !other.IsEmpty
            && Left < other.Right && Right > other.Left
            && Top < other.Bottom && Bottom > other.Top;
}

/// <summary>
/// Pure C# screen-capture reliability validator used by <see cref="Win32NativeWindow"/> when falling back to
/// desktop <c>BitBlt</c> (unit-testable headless without Win32 windows or monitors).
/// </summary>
public static class Win32ScreenCaptureValidator
{
    /// <summary>
    /// Verifies that <paramref name="clientRect"/> is visible, fully opaque, completely contained within
    /// <paramref name="monitorRects"/> (handling non-rectangular multi-monitor layouts), and not intersected by
    /// any higher Z-order window in <paramref name="higherZOrderWindowRects"/>.
    /// </summary>
    public static bool TryValidateUnoccludedOnScreen(
        Win32ScreenRect clientRect,
        ReadOnlySpan<Win32ScreenRect> monitorRects,
        ReadOnlySpan<Win32ScreenRect> higherZOrderWindowRects,
        bool isVisible,
        bool isMinimized,
        bool isCloaked,
        float windowOpacity,
        out string? failureReason)
    {
        if (!isVisible || isMinimized || isCloaked)
        {
            failureReason = "Target window is hidden, minimized, or DWM-cloaked and cannot be reliably captured from screen.";
            return false;
        }

        if (clientRect.IsEmpty)
        {
            failureReason = "Target window client area has zero width or height.";
            return false;
        }

        if (!float.IsFinite(windowOpacity) || windowOpacity < 0.999f)
        {
            failureReason = "Target window native opacity is below 1.0; screen BitBlt would blend pixels from underlying windows.";
            return false;
        }

        if (!IsRectCoveredByUnion(clientRect, monitorRects))
        {
            failureReason = "Target window client area extends outside visible monitor bounds; screen BitBlt would be clipped.";
            return false;
        }

        for (var i = 0; i < higherZOrderWindowRects.Length; i++)
        {
            if (clientRect.Intersects(higherZOrderWindowRects[i]))
            {
                failureReason = "Target window client area is occluded by a higher Z-order window; screen BitBlt would capture foreign pixels.";
                return false;
            }
        }

        failureReason = null;
        return true;
    }

    /// <summary>
    /// Returns <see langword="true"/> when every pixel of <paramref name="target"/> is covered by the union of
    /// <paramref name="coverRects"/> (exact recursive sub-rectangle subtraction, supporting arbitrary multi-monitor layouts).
    /// </summary>
    public static bool IsRectCoveredByUnion(Win32ScreenRect target, ReadOnlySpan<Win32ScreenRect> coverRects)
    {
        if (target.IsEmpty) return false;
        if (coverRects.IsEmpty) return false;
        return IsCoveredRecursive(target, coverRects, 0);
    }

    private static bool IsCoveredRecursive(Win32ScreenRect rect, ReadOnlySpan<Win32ScreenRect> rects, int startIndex)
    {
        if (rect.IsEmpty) return true;

        for (var i = startIndex; i < rects.Length; i++)
        {
            var c = rects[i];
            if (!rect.Intersects(c)) continue;

            var ix0 = Math.Max(rect.Left, c.Left);
            var iy0 = Math.Max(rect.Top, c.Top);
            var ix1 = Math.Min(rect.Right, c.Right);
            var iy1 = Math.Min(rect.Bottom, c.Bottom);

            // Split the uncovered remainder of 'rect' into up to 4 disjoint strips around the intersection [ix0..ix1, iy0..iy1].
            if (iy0 > rect.Top && !IsCoveredRecursive(new Win32ScreenRect(rect.Left, rect.Top, rect.Right, iy0), rects, i + 1))
                return false;
            if (iy1 < rect.Bottom && !IsCoveredRecursive(new Win32ScreenRect(rect.Left, iy1, rect.Right, rect.Bottom), rects, i + 1))
                return false;
            if (ix0 > rect.Left && !IsCoveredRecursive(new Win32ScreenRect(rect.Left, iy0, ix0, iy1), rects, i + 1))
                return false;
            if (ix1 < rect.Right && !IsCoveredRecursive(new Win32ScreenRect(ix1, iy0, rect.Right, iy1), rects, i + 1))
                return false;

            return true;
        }

        return false;
    }
}

/// <summary>Pure C# helpers for Win32 window activation decoding and foreground-stealing protection.</summary>
public static class Win32ActivationDecoder
{
    public const uint WmActivate = 0x0006;
    public const ushort WaInactive = 0;

    /// <summary>Decodes <c>WM_ACTIVATE</c> <c>LOWORD(wParam)</c>: <see langword="true"/> for <c>WA_ACTIVE</c>/<c>WA_CLICKACTIVE</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsActivatedWParam(nuint wParam)
        => unchecked((ushort)(wParam & 0xFFFF)) != WaInactive;

    /// <summary>
    /// Determines whether programmatic activation is permitted without stealing foreground from another application.
    /// Allows activation when no foreground window exists, when our process owns the foreground window, or when our UI
    /// thread currently owns an active window (in which case Win32 <c>SetActiveWindow</c> updates thread activation
    /// without stealing system foreground from an external process).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool CanActivateWithoutStealingForeground(
        bool hasForegroundWindow,
        bool foregroundBelongsToCurrentProcess,
        bool threadHasManagedActiveWindow)
        => !hasForegroundWindow || foregroundBelongsToCurrentProcess || threadHasManagedActiveWindow;
}

/// <summary>
/// Zero-reflection Native AOT Win32 window host (Per-Monitor DPI v2 aware) using [LibraryImport] and [UnmanagedCallersOnly].
/// </summary>
public sealed unsafe partial class Win32NativeWindow : IDisposable
{
    private const uint WS_OVERLAPPEDWINDOW = 0x00CF0000;
    private const uint WS_CLIPCHILDREN = 0x02000000;
    private const uint WS_DISABLED = 0x08000000;
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_LAYERED = 0x00080000;
    private const uint LWA_ALPHA = 0x00000002;
    private const int CW_USEDEFAULT = unchecked((int)0x80000000);
    private const int SW_MAXIMIZE = 3;
    private const int SW_SHOWNOACTIVATE = 4;
    private const int SW_SHOW = 5;
    private const int SW_MINIMIZE = 6;
    private const int SW_RESTORE = 9;
    private const uint PM_NOREMOVE = 0x0000;
    private const uint PM_REMOVE = 0x0001;
    private const int IDC_ARROW = 32512;

    private const nuint SIZE_MINIMIZED = 1;
    private const nuint SIZE_MAXIMIZED = 2;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;
    private const uint MONITOR_DEFAULTTONEAREST = 2u;
    private const uint MONITOR_DEFAULTTOPRIMARY = 1u;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const int DWMWA_CLOAKED = 14;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const uint GW_HWNDPREV = 3u;
    private const uint GA_ROOT = 2u;
    private const int DWMWCP_DONOTROUND = 1;
    private const int DWMWCP_ROUND = 2;

    private const uint WM_DESTROY = 0x0002;
    private const uint WM_MOVE = 0x0003;
    private const uint WM_SIZE = 0x0005;
    private const uint WM_PAINT = 0x000F;
    private const uint WM_CLOSE = 0x0010;
    private const uint WM_QUIT = 0x0012;
    private const uint WM_ERASEBKGND = 0x0014;
    private const uint WM_SETCURSOR = 0x0020;
    private const uint WM_GETMINMAXINFO = 0x0024;
    private const uint WM_GETOBJECT = 0x003D;
    private const uint WM_DISPLAYCHANGE = 0x007E;
    private const uint WM_NCCALCSIZE = 0x0083;
    private const uint WM_NCHITTEST = 0x0084;
    private const uint WM_NCLBUTTONDOWN = 0x00A1;
    private const uint WM_NCLBUTTONUP = 0x00A2;
    private const uint WM_NCRBUTTONDOWN = 0x00A4;
    private const uint WM_NCMOUSELEAVE = 0x02A2;
    private const uint WM_KEYDOWN = 0x0100;
    private const uint WM_CHAR = 0x0102;
    private const uint WM_KEYUP = 0x0101;
    private const uint WM_SYSKEYDOWN = 0x0104;
    private const uint WM_SYSKEYUP = 0x0105;
    private const uint WM_MOUSELEAVE = 0x02A3;
    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12;
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;
    private const uint WM_TIMER = 0x0113;
    private const uint WM_ENTERMENULOOP = 0x0211;
    private const uint WM_EXITMENULOOP = 0x0212;
    private const uint WM_ENTERSIZEMOVE = 0x0231;
    private const uint WM_EXITSIZEMOVE = 0x0232;
    private const nuint HTCLIENT = 1;
    private const nuint HTCAPTION = 2;
    private const nuint HTSYSMENU = 3;
    private const nuint HTMINBUTTON = 8;
    private const nuint HTMAXBUTTON = 9;
    private const nuint HTLEFT = 10;
    private const nuint HTRIGHT = 11;
    private const nuint HTTOP = 12;
    private const nuint HTTOPLEFT = 13;
    private const nuint HTTOPRIGHT = 14;
    private const nuint HTBOTTOM = 15;
    private const nuint HTBOTTOMLEFT = 16;
    private const nuint HTBOTTOMRIGHT = 17;
    private const nuint HTCLOSE = 20;
    private const nuint SizeMoveTimerId = 0x574F5731;
    private const uint CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 0x00000002;
    private const uint TIMER_ALL_ACCESS = 0x001F0003;
    private const uint WM_IME_STARTCOMPOSITION = Win32ImeDecoder.WmImeStartComposition;
    private const uint WM_IME_ENDCOMPOSITION = Win32ImeDecoder.WmImeEndComposition;
    private const uint WM_IME_COMPOSITION = Win32ImeDecoder.WmImeComposition;
    private const uint WM_IME_SETCONTEXT = Win32ImeDecoder.WmImeSetContext;
    private const uint WM_MOUSEMOVE = Win32InputDecoder.WmMouseMove;
    private const uint WM_LBUTTONDOWN = Win32InputDecoder.WmLeftButtonDown;
    private const uint WM_LBUTTONUP = Win32InputDecoder.WmLeftButtonUp;
    private const uint WM_LBUTTONDBLCLK = Win32InputDecoder.WmLeftButtonDoubleClick;
    private const uint WM_RBUTTONDOWN = Win32InputDecoder.WmRightButtonDown;
    private const uint WM_RBUTTONUP = Win32InputDecoder.WmRightButtonUp;
    private const uint WM_RBUTTONDBLCLK = Win32InputDecoder.WmRightButtonDoubleClick;
    private const uint WM_MBUTTONDOWN = Win32InputDecoder.WmMiddleButtonDown;
    private const uint WM_MBUTTONUP = Win32InputDecoder.WmMiddleButtonUp;
    private const uint WM_MBUTTONDBLCLK = Win32InputDecoder.WmMiddleButtonDoubleClick;
    private const uint WM_MOUSEWHEEL = 0x020A;
    private const uint WM_MOUSEHWHEEL = 0x020E;
    private const uint WM_CAPTURECHANGED = Win32InputDecoder.WmCaptureChanged;
    private const uint WM_DPICHANGED = 0x02E0;
    private const uint WM_APP_WAKE = 0x8001;
    private const uint WM_APP_UIA_DISPATCH = 0x8002;
    private const uint WM_APP_MODAL_TICK = 0x8003;
    private const uint SMTO_ABORTIFHUNG = 0x0002;
    private const uint SMTO_ERRORONEXIT = 0x0020;

    private const uint QS_ALLINPUT = 0x04FF;
    private const uint MWMO_INPUTAVAILABLE = 0x0004;
    private const uint WAIT_OBJECT_0 = 0x00000000;
    private const uint WAIT_TIMEOUT = 0x00000102;
    private const uint INFINITE = 0xFFFF_FFFFu;

    private static readonly NativeWindowRegistry<Win32NativeWindow> _windows = new();
    private static readonly ConcurrentDictionary<CursorKind, nint> _systemCursors = new();
    private static readonly Lock _classRegistrationLock = new();
    private static ushort _registeredClassAtom;
    private static nint _registeredBackgroundBrush;

    private readonly string _className = "WowUI_Win32_NativeWindow";
    private readonly Win32CallbackExceptionTrap _callbackExceptions = new();
    private readonly ConcurrentDictionary<nint, UiDispatchState> _pendingUiDispatches = new();
    private readonly float _minLogicalWidth;
    private readonly float _minLogicalHeight;
    private readonly float _resizeBorderThickness;
    private readonly float _resizeCornerThickness;
    private readonly nint _ownerHwnd;
    private readonly bool _isModal;
    private readonly bool _activateOnShow;
    private bool _shown;
    private int _ownerRestored;
    private bool _closeConfirmed;
    private bool _isMaximizeNcHovered;
    private bool _isMaximizeNcPressed;
    private bool _isTrackingNcMouseLeave;
    private bool _isTrackingClientMouseLeave;
    private long _nextUiDispatchToken;
    private CursorKind _cursor = CursorKind.Default;
    private LayoutRect _lastImeCaretRect;
    private bool _hasImeCaretRect;
    private char _pendingHighSurrogate;
    private int _destroyingNotified;
    private bool _sizeMoveTimerActive;
    private bool _inModalTick;
    private int _modalHeartbeatDepth;
    private int _modalStop;
    private readonly Lock _modalThreadLock = new();
    private ManualResetEventSlim? _modalActiveEvent;
    private Thread? _modalHeartbeatThread;
    private long _lastModalResizeTickTimestamp;
    private nint _highResWaitableTimer;
    private int _cachedRefreshRateHz;
    private bool _disposed;

    public int UiThreadId { get; }
    public nint HInstance { get; }
    public nint Hwnd { get; private set; }
    /// <summary>Active Windows DirectComposition + DXGI quantized presentation surface when enabled and supported.</summary>
    public Win32DirectCompositionSurface? CompositionSurface { get; private set; }
    /// <summary>True when the Windows DirectComposition + DXGI zero-rebuild presentation layer is active for this window.</summary>
    public bool IsDirectCompositionActive => CompositionSurface is { IsDirectCompositionActive: true };
    /// <summary>HWND bound to Vulkan <c>VkSurfaceKHR</c> (oversized DirectComposition child HWND when active, otherwise <see cref="Hwnd"/>).</summary>
    public nint PresentationHwnd => CompositionSurface is { SurfaceHwnd: not 0 } surface ? surface.SurfaceHwnd : Hwnd;
    /// <summary>Physical width of the active Vulkan backing surface (oversized bucket when DirectComposition is active).</summary>
    public int BackingPhysicalWidth => CompositionSurface is { BackingPhysicalWidth: > 0 } surface ? surface.BackingPhysicalWidth : PhysicalWidth;
    /// <summary>Physical height of the active Vulkan backing surface (oversized bucket when DirectComposition is active).</summary>
    public int BackingPhysicalHeight => CompositionSurface is { BackingPhysicalHeight: > 0 } surface ? surface.BackingPhysicalHeight : PhysicalHeight;
    public int PhysicalWidth { get; private set; }
    public int PhysicalHeight { get; private set; }
    public float ScaleFactor { get; private set; } = 1f;
    public float LogicalWidth => PhysicalWidth / MathF.Max(0.5f, ScaleFactor);
    public bool IsInSizeMoveModalLoop { get; private set; }
    /// <summary>True whenever Win32 is inside any modal window tracking loop (title bar hold, caption min/max/close hold, drag, resize, or system menu).</summary>
    public bool IsInModalLoop => Volatile.Read(ref _modalHeartbeatDepth) > 0;
    /// <summary>Target heartbeat cadence in milliseconds during Win32 modal tracking loops (default 8 ms ≈ 125 Hz).</summary>
    public int ModalTickIntervalMs { get; set; } = 8;
    public float LogicalHeight => PhysicalHeight / MathF.Max(0.5f, ScaleFactor);
    public bool IsMinimized { get; private set; }
    public bool IsClosing { get; private set; }

    /// <summary>Current cursor shape used for the client area during <c>WM_SETCURSOR</c>.</summary>
    public CursorKind Cursor
    {
        get => _cursor;
        set => SetCursor(value);
    }

    /// <summary>Optional dynamic resolver invoked on <c>WM_SETCURSOR</c> (client area) to determine cursor shape.</summary>
    public Func<CursorKind>? CursorResolver { get; set; }

    /// <summary>
    /// Optional render-surface capture callback invoked first by <see cref="TryCaptureClientArea"/> and
    /// <see cref="CaptureClientAreaBmp"/> before falling back to attached Impeller Vulkan readback or verified screen capture.
    /// </summary>
    public Func<FrameCaptureResult>? SurfaceCaptureProvider { get; set; }

    /// <summary>Diagnostic reason from the most recent failed <see cref="TryCaptureClientArea"/> / <see cref="CaptureClientAreaBmp"/> call.</summary>
    public string? LastCaptureFailureReason { get; private set; }

    /// <summary>
    /// Optional <c>WM_GETOBJECT</c> handler (e.g. Windows UI Automation provider). Return a non-null <c>LRESULT</c>
    /// to handle the message, or <see langword="null"/> to delegate to <c>DefWindowProcW</c>.
    /// </summary>
    public Func<nint, nuint, nint, nint?>? GetObjectHandler { get; set; }

    /// <summary>Raised before the window closes, allowing listeners to cancel closing.</summary>
    public event Action<WindowClosingEventArgs>? Closing;

    /// <summary>Raised once just before the native HWND is destroyed (during <c>WM_DESTROY</c> or <see cref="Dispose"/>).</summary>
    public event Action? Destroying;

    public event Action<int, int, float>? Resized;
    public event Action<bool>? MinimizedStateChanged;
    public event Action<float>? DpiChanged;
    public event Action<float, float>? PointerMoved;
    public event Action? PointerExited;
    public event Action<float, float>? PointerDown;
    public event Action<float, float>? PointerUp;
    public event Action<float, float>? PointerDoubleClick;
    public event Action<DesktopPointerEvent>? PointerButtonDown;
    public event Action<DesktopPointerEvent>? PointerButtonUp;
    public event Action<DesktopPointerEvent>? PointerButtonDoubleClick;
    public event Action? PointerCaptureLost;

    /// <inheritdoc />
    public KeyModifiers CurrentModifiers => ReadCurrentKeyModifiers();
    public event Action<MouseWheelEvent>? MouseWheel;
    public event Action<DesktopKey>? KeyDown;
    public event Action<VirtualKey, KeyModifiers>? VirtualKeyDown;
    public event Action<VirtualKey, KeyModifiers>? VirtualKeyUp;
    public event Action<string>? TextInput;
    public event Action<char>? CharReceived;
    public event Action? ImeCompositionStarted;
    public event Action<ImeCompositionUpdate>? ImeCompositionUpdated;
    public event Action<string>? ImeCompositionCommitted;
    public event Action? ImeCompositionCanceled;
    /// <summary>Active Win32 OLE <c>IDropTarget</c> (or <c>WM_DROPFILES</c> fallback) bridge for external OS drag-and-drop.</summary>
    public Win32DropTarget? DropTarget { get; private set; }

    public event Action? ImeCompositionEnded;
    public event Action<ExternalDragEventArgs>? ExternalDragDrop;
    public event Action? PaintRequested;
    /// <summary>
    /// Raised periodically during Win32's modal window drag/resize loop (<c>WM_ENTERSIZEMOVE</c>..
    /// <c>WM_EXITSIZEMOVE</c>) and on live <c>WM_SIZE</c> events so animations and resized frames
    /// continue rendering smoothly without freezing.
    /// </summary>
    public event Action? ModalTickRequested;
    /// <summary>Raised with <see langword="true"/> on <c>WM_ENTERSIZEMOVE</c> and <see langword="false"/> on <c>WM_EXITSIZEMOVE</c>.</summary>
    public event Action<bool>? LiveResizeStateChanged;

    /// <summary>True when this window is running in frameless borderless chrome mode.</summary>
    public WindowChromeMode ChromeMode { get; }

    /// <inheritdoc />
    public WindowVisualState WindowState { get; private set; } = WindowVisualState.Normal;

    /// <inheritdoc />
    public bool IsMaximized => WindowState == WindowVisualState.Maximized;

    /// <inheritdoc />
    public bool IsActive { get; private set; }

    /// <inheritdoc />
    public bool IsVisible => OperatingSystem.IsWindows() && Hwnd != 0 && !IsClosing && !_disposed && IsWindowVisible(Hwnd) != 0;

    /// <inheritdoc />
    public bool SupportsActivation => OperatingSystem.IsWindows() && Hwnd != 0 && !IsClosing && !_disposed;

    /// <inheritdoc />
    public event Action<bool>? ActivatedChanged;

    /// <summary>
    /// True during a <c>WM_ACTIVATE(WA_INACTIVE)</c> notification when Win32 is transferring activation directly
    /// to another live <see cref="Win32NativeWindow"/> on this thread (allowing window managers to coalesce transitions).
    /// </summary>
    internal bool IsDeactivatingToSiblingWindow { get; private set; }

    /// <summary>
    /// When <see langword="true"/> (set by <c>WowUIDesktopSession</c>), <see cref="RestoreModalOwnerOnce"/> re-enables
    /// the modal owner HWND without calling <c>SetActiveWindow</c> directly so the desktop window manager controls
    /// close activation handoff according to its policy.
    /// </summary>
    internal bool SuppressDefaultModalOwnerActivation { get; set; }

    /// <inheritdoc />
    public bool SupportsWindowOpacity => OperatingSystem.IsWindows() && Hwnd != 0 && !_disposed;

    /// <inheritdoc />
    public float WindowOpacity { get; private set; } = 1f;

    /// <inheritdoc />
    public event Action<float>? WindowOpacityChanged;

    /// <inheritdoc />
    public bool UsesNativeTrafficLights => false;

    /// <inheritdoc />
    public float NativeTitleBarHeight => 0f;

    /// <inheritdoc />
    public event Action<WindowVisualState>? WindowStateChanged;

    /// <inheritdoc />
    public Func<LayoutRect?>? MaximizeButtonRectProvider { get; set; }

    /// <inheritdoc />
    public event Action<bool>? MaximizeButtonNcHoverChanged;

    public Win32NativeWindow(
        string title,
        int logicalWidth = 960,
        int logicalHeight = 640,
        bool enableDirectComposition = true,
        WindowCreateOptions? options = null)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Win32NativeWindow is only supported on Windows.");

        UiThreadId = Environment.CurrentManagedThreadId;
        ChromeMode = options?.ChromeMode ?? WindowChromeMode.System;
        _minLogicalWidth = MathF.Max(0f, options?.MinLogicalWidth ?? 0f);
        _minLogicalHeight = MathF.Max(0f, options?.MinLogicalHeight ?? 0f);
        _resizeBorderThickness = MathF.Max(2f, options?.ResizeBorderThickness ?? 5f);
        _resizeCornerThickness = MathF.Max(_resizeBorderThickness, options?.ResizeCornerThickness ?? 10f);

        // Enable Per-Monitor DPI Awareness v2 before creating window (ignore error if already set)
        _ = SetProcessDpiAwarenessContext((nint)(-4));

        HInstance = GetModuleHandleW(null);
        EnsureWindowClassRegistered(HInstance, _className);

        var initialDpi = GetDpiForSystem();
        ScaleFactor = initialDpi > 0 ? initialDpi / 96f : 1f;

        var clientRect = new RECT
        {
            Left = 0,
            Top = 0,
            Right = (int)MathF.Round(logicalWidth * ScaleFactor),
            Bottom = (int)MathF.Round(logicalHeight * ScaleFactor)
        };
        var requestedClient = clientRect;
        if (ChromeMode == WindowChromeMode.System && AdjustWindowRectEx(&clientRect, WS_OVERLAPPEDWINDOW, 0, 0) == 0)
        {
            // Frame size unknown: create the window with the client size; the client area ends up slightly smaller.
            clientRect = requestedClient;
        }

        var winWidth = clientRect.Right - clientRect.Left;
        var winHeight = clientRect.Bottom - clientRect.Top;
        var posX = CW_USEDEFAULT;
        var posY = CW_USEDEFAULT;

        _ownerHwnd = options?.OwnerWindowHandle ?? 0;
        _isModal = options?.IsModal == true && _ownerHwnd != 0;
        _activateOnShow = options?.ActivateOnShow ?? true;

        if (options?.CenterOnScreen == true)
        {
            RECT ownerRect = default;
            var hasOwnerRect = _ownerHwnd != 0 && GetWindowRect(_ownerHwnd, &ownerRect) != 0;
            var monitor = hasOwnerRect
                ? MonitorFromWindow(_ownerHwnd, MONITOR_DEFAULTTONEAREST)
                : MonitorFromPoint(default, MONITOR_DEFAULTTOPRIMARY);
            var monInfo = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
            if (monitor != 0 && GetMonitorInfoW(monitor, &monInfo) != 0)
            {
                var work = monInfo.rcWork;
                if (hasOwnerRect)
                {
                    var ownerW = ownerRect.Right - ownerRect.Left;
                    var ownerH = ownerRect.Bottom - ownerRect.Top;
                    var desiredX = ownerRect.Left + ((ownerW - winWidth) / 2);
                    var desiredY = ownerRect.Top + ((ownerH - winHeight) / 2);
                    posX = Math.Clamp(desiredX, work.Left, Math.Max(work.Left, work.Right - winWidth));
                    posY = Math.Clamp(desiredY, work.Top, Math.Max(work.Top, work.Bottom - winHeight));
                }
                else
                {
                    var workW = work.Right - work.Left;
                    var workH = work.Bottom - work.Top;
                    posX = work.Left + Math.Max(0, (workW - winWidth) / 2);
                    posY = work.Top + Math.Max(0, (workH - winHeight) / 2);
                }
            }
        }

        var deferShow = options?.DeferShow == true;
        var initialOpacity = 1f;
        var hasInitialOpacity = options is not null
            && WindowOpacityMath.TryNormalize(options.Opacity, out initialOpacity)
            && WindowOpacityMath.ToAlphaByte(initialOpacity) < 255;
        if (!hasInitialOpacity)
        {
            initialOpacity = 1f;
        }
        // Always create initially hidden so _windows registration, borderless WM_NCCALCSIZE, DirectComposition,
        // and initial opacity finish BEFORE Show() emits WM_ACTIVATE / WM_SETFOCUS into StaticWndProc.
        const uint initialStyle = WS_OVERLAPPEDWINDOW | WS_CLIPCHILDREN;

        fixed (char* pClass = _className)
        fixed (char* pTitle = title)
        {
            Hwnd = CreateWindowExW(
                0,
                pClass,
                pTitle,
                initialStyle,
                posX,
                posY,
                winWidth,
                winHeight,
                _ownerHwnd,
                0,
                HInstance,
                0);
        }

        if (Hwnd == 0)
            throw new InvalidOperationException($"CreateWindowExW failed with Win32 error {Marshal.GetLastPInvokeError()}.");

        _windows.RegisterOrReplace(Hwnd, this);

        var dpi = GetDpiForWindow(Hwnd);
        if (dpi > 0) ScaleFactor = dpi / 96f;

        if (ChromeMode == WindowChromeMode.Borderless)
        {
            // Trigger WM_NCCALCSIZE now that Hwnd is registered so the OS titlebar & frame disappear before ShowWindow.
            _ = SetWindowPos(Hwnd, 0, 0, 0, winWidth, winHeight, SWP_FRAMECHANGED | SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE);
            ApplyWin11CornerPreference();
        }

        RECT actualClient;
        if (GetClientRect(Hwnd, &actualClient) != 0)
        {
            PhysicalWidth = Math.Max(1, actualClient.Right - actualClient.Left);
            PhysicalHeight = Math.Max(1, actualClient.Bottom - actualClient.Top);
        }
        else
        {
            PhysicalWidth = Math.Max(1, requestedClient.Right);
            PhysicalHeight = Math.Max(1, requestedClient.Bottom);
        }

        if (enableDirectComposition)
        {
            CompositionSurface = Win32DirectCompositionSurface.TryCreate(HInstance, Hwnd, PhysicalWidth, PhysicalHeight);
        }

        DropTarget = Win32DropTarget.TryAttach(this);

        if (hasInitialOpacity)
        {
            _ = TrySetWindowOpacity(initialOpacity);
        }

        if (!deferShow)
        {
            Show();
        }
    }

    /// <summary>Reveals a window created with <see cref="WindowCreateOptions.DeferShow"/> after its initial GPU frame is ready.</summary>
    public void Show()
    {
        if (Hwnd == 0 || IsClosing || _shown)
        {
            return;
        }
        _shown = true;
        // ShowWindow returns the previous visibility state and UpdateWindow only forces an initial WM_PAINT;
        // neither result indicates a failure that needs handling.
        _ = ShowWindow(Hwnd, _activateOnShow ? SW_SHOW : SW_SHOWNOACTIVATE);
        _ = UpdateWindow(Hwnd);
        if (_activateOnShow)
        {
            if (GetActiveWindow() != Hwnd)
            {
                _ = TryActivate();
            }
            SetActiveState(GetActiveWindow() == Hwnd);
        }
        if (_isModal && _ownerHwnd != 0)
        {
            _ = EnableWindow(_ownerHwnd, 0);
        }
        // When WS_CLIPCHILDREN + DirectComposition child surface covers the full client area, UpdateWindow(Hwnd)
        // skips WM_PAINT on the host HWND; explicitly notify listeners so a visible post-show frame is presented.
        PaintRequested?.Invoke();
    }

    /// <inheritdoc />
    public bool TryActivate()
    {
        var hwnd = Hwnd;
        if (!OperatingSystem.IsWindows() || hwnd == 0 || IsClosing || _disposed || Environment.CurrentManagedThreadId != UiThreadId)
        {
            return false;
        }

        if (IsWindowVisible(hwnd) == 0 || IsIconic(hwnd) != 0 || ((uint)GetWindowLongW(hwnd, GWL_STYLE) & WS_DISABLED) != 0)
        {
            return false;
        }

        var fg = GetForegroundWindow();
        var fgIsSelf = fg != 0 && _windows.TryGet(fg, out _);
        var threadActive = GetActiveWindow();
        var threadHasActive = threadActive != 0 && _windows.TryGet(threadActive, out _);
        if (!Win32ActivationDecoder.CanActivateWithoutStealingForeground(fg != 0, fgIsSelf, threadHasActive))
        {
            return false;
        }

        _ = SetActiveWindow(hwnd);
        var activeNow = GetActiveWindow() == hwnd;
        SetActiveState(activeNow);
        return activeNow;
    }

    private void HandleWmActivate(nuint wParam, nint lParam)
    {
        var nextActive = Win32ActivationDecoder.IsActivatedWParam(wParam);
        IsDeactivatingToSiblingWindow = !nextActive
            && lParam != 0
            && _windows.TryGet(lParam, out var sibling)
            && sibling is not null
            && !sibling.IsClosing;
        SetActiveState(nextActive);
        IsDeactivatingToSiblingWindow = false;
    }

    private void SetActiveState(bool active)
    {
        if (IsActive == active) return;
        IsActive = active;
        ActivatedChanged?.Invoke(active);
    }

    public void SetTitle(string title)
    {
        if (Hwnd == 0) return;
        fixed (char* pTitle = title)
        {
            // Best effort: a failed title update is cosmetic only.
            _ = SetWindowTextW(Hwnd, pTitle);
        }
    }

    /// <summary>
    /// Updates the native Win32 window-level opacity using <c>WS_EX_LAYERED</c> and <c>SetLayeredWindowAttributes(LWA_ALPHA)</c>.
    /// Restoring <c>1.0</c> clears <c>WS_EX_LAYERED</c> so fully opaque windows incur no DWM layered redirection overhead.
    /// </summary>
    public bool TrySetWindowOpacity(float opacity)
    {
        var hwnd = Hwnd;
        if (!OperatingSystem.IsWindows() || hwnd == 0 || IsClosing || _disposed)
        {
            return false;
        }

        if (!WindowOpacityMath.TryNormalize(opacity, out var normalized))
        {
            return false;
        }

        var alphaByte = WindowOpacityMath.ToAlphaByte(normalized);
        var exStyle = GetWindowLongW(hwnd, GWL_EXSTYLE);
        var isLayered = (exStyle & WS_EX_LAYERED) != 0;

        if (alphaByte < 255)
        {
            if (!isLayered)
            {
                _ = SetWindowLongW(hwnd, GWL_EXSTYLE, exStyle | WS_EX_LAYERED);
            }

            if (SetLayeredWindowAttributes(hwnd, 0u, alphaByte, LWA_ALPHA) == 0)
            {
                if (!isLayered)
                {
                    _ = SetWindowLongW(hwnd, GWL_EXSTYLE, exStyle);
                }
                return false;
            }
        }
        else if (isLayered)
        {
            _ = SetLayeredWindowAttributes(hwnd, 0u, 255, LWA_ALPHA);
            _ = SetWindowLongW(hwnd, GWL_EXSTYLE, exStyle & ~WS_EX_LAYERED);
        }

        if (MathF.Abs(WindowOpacity - normalized) > 1e-6f)
        {
            WindowOpacity = normalized;
            WindowOpacityChanged?.Invoke(normalized);
        }
        else
        {
            WindowOpacity = normalized;
        }

        return true;
    }

    /// <summary>
    /// Queries the current OS-level Win32 layered window state and alpha byte for this window (diagnostic/verification helper).
    /// </summary>
    public bool TryGetNativeLayeredAlpha(out byte alpha, out bool isLayered)
    {
        var hwnd = Hwnd;
        if (!OperatingSystem.IsWindows() || hwnd == 0 || _disposed)
        {
            alpha = 255;
            isLayered = false;
            return false;
        }

        var exStyle = GetWindowLongW(hwnd, GWL_EXSTYLE);
        isLayered = (exStyle & WS_EX_LAYERED) != 0;
        if (!isLayered)
        {
            alpha = 255;
            return true;
        }

        uint crKey = 0;
        byte bAlpha = 255;
        uint flags = 0;
        if (GetLayeredWindowAttributes(hwnd, &crKey, &bAlpha, &flags) == 0)
        {
            alpha = 255;
            return false;
        }

        alpha = (flags & LWA_ALPHA) != 0 ? bAlpha : (byte)255;
        return true;
    }

    /// <summary>Updates the active client-area cursor shape and applies it immediately via Win32 <c>SetCursor</c>.</summary>
    public void SetCursor(CursorKind cursor)
    {
        if (_cursor == cursor) return;
        _cursor = cursor;
        if (Hwnd != 0 && !IsClosing)
        {
            var handle = GetSystemCursorHandle(cursor);
            if (handle != 0)
            {
                _ = SetCursorNative(handle);
            }
        }
    }

    /// <summary>Captures mouse input to this Win32 window so drag gestures keep receiving pointer events outside the client area.</summary>
    public void CapturePointer()
    {
        if (Hwnd != 0 && !IsClosing)
        {
            _ = SetCapture(Hwnd);
        }
    }

    /// <summary>Releases Win32 mouse capture previously acquired by this window.</summary>
    public void ReleasePointer()
    {
        if (Hwnd != 0)
        {
            _ = ReleaseCapture();
        }
    }

    /// <summary>
    /// Updates Win32 IMM32 composition and candidate window coordinates to track <paramref name="logicalCaretRect"/>
    /// (scaled to physical client pixels using <see cref="ScaleFactor"/>).
    /// </summary>
    public bool UpdateImeWindowPosition(LayoutRect logicalCaretRect)
    {
        _lastImeCaretRect = logicalCaretRect;
        _hasImeCaretRect = true;

        var hwnd = Hwnd;
        if (!OperatingSystem.IsWindows() || hwnd == 0 || IsClosing)
        {
            return false;
        }

        var himc = ImmGetContext(hwnd);
        if (himc == 0)
        {
            return false;
        }

        try
        {
            Win32ImeDecoder.CreateImeForms(logicalCaretRect, ScaleFactor, out var compForm, out var candForm);
            var compOk = ImmSetCompositionWindow(himc, &compForm) != 0;
            var candOk = ImmSetCandidateWindow(himc, &candForm) != 0;
            return compOk || candOk;
        }
        finally
        {
            _ = ImmReleaseContext(hwnd, himc);
        }
    }

    /// <summary>Cancels any active IMM32 composition session on this window.</summary>
    public bool CancelImeComposition()
    {
        var hwnd = Hwnd;
        if (!OperatingSystem.IsWindows() || hwnd == 0 || IsClosing)
        {
            return false;
        }

        var himc = ImmGetContext(hwnd);
        if (himc == 0)
        {
            return false;
        }

        try
        {
            return ImmNotifyIME(himc, Win32ImeDecoder.NiCompositionStr, Win32ImeDecoder.CpsCancel, 0) != 0;
        }
        finally
        {
            _ = ImmReleaseContext(hwnd, himc);
        }
    }

    /// <summary>Sends a raw Win32 message directly to this window's HWND (intended for automated platform verification).</summary>
    public nint SendNativeMessage(uint msg, nuint wParam, nint lParam)
    {
        var hwnd = Hwnd;
        if (hwnd == 0) return 0;
        var res = SendMessageW(hwnd, msg, wParam, lParam);
        _callbackExceptions.ThrowIfCaptured();
        return res;
    }

    /// <summary>Returns the physical screen coordinates of the client area's top-left origin <c>(0, 0)</c>.</summary>
    public bool TryGetClientScreenOrigin(out int screenX, out int screenY)
    {
        var hwnd = Hwnd;
        if (!OperatingSystem.IsWindows() || hwnd == 0)
        {
            screenX = 0;
            screenY = 0;
            return false;
        }

        var pt = new POINT { X = 0, Y = 0 };
        if (ClientToScreen(hwnd, &pt) == 0)
        {
            screenX = 0;
            screenY = 0;
            return false;
        }

        screenX = pt.X;
        screenY = pt.Y;
        return true;
    }

    /// <summary>
    /// Executes <paramref name="action"/> synchronously on this window's UI thread (inline if already on the UI thread,
    /// otherwise marshaled via <c>SendMessageTimeoutW</c> so off-thread UIA callers respect UI-thread affinity).
    /// </summary>
    public bool TryInvokeOnUiThread(Func<int> action, out int result, uint timeoutMs = 5000u)
    {
        ArgumentNullException.ThrowIfNull(action);
        var hwnd = Hwnd;
        if (!OperatingSystem.IsWindows() || hwnd == 0 || IsClosing || Volatile.Read(ref _destroyingNotified) != 0)
        {
            result = 0;
            return false;
        }

        if (Environment.CurrentManagedThreadId == UiThreadId)
        {
            result = action();
            return true;
        }

        var state = new UiDispatchState(action);
        var token = unchecked((nint)Interlocked.Increment(ref _nextUiDispatchToken));
        if (token == 0)
        {
            token = unchecked((nint)Interlocked.Increment(ref _nextUiDispatchToken));
        }

        _pendingUiDispatches[token] = state;
        try
        {
            hwnd = Hwnd;
            if (hwnd == 0 || IsClosing || Volatile.Read(ref _destroyingNotified) != 0)
            {
                result = 0;
                return false;
            }

            nint msgResult = 0;
            var sent = SendMessageTimeoutW(
                hwnd,
                WM_APP_UIA_DISPATCH,
                0,
                token,
                SMTO_ABORTIFHUNG | SMTO_ERRORONEXIT,
                timeoutMs,
                &msgResult);

            if (sent == 0 || !Volatile.Read(ref state.Executed))
            {
                result = 0;
                return false;
            }

            result = unchecked((int)msgResult);
            return true;
        }
        finally
        {
            _ = _pendingUiDispatches.TryRemove(token, out _);
        }
    }

    /// <summary>
    /// Captures this window's own client-area pixels to a 24-bit BMP file.
    /// Prefers direct GPU render-surface readback from the attached Impeller Vulkan swapchain (immune to overlapping
    /// windows, off-screen clipping, and window opacity). When no GPU surface capture is available, falls back to
    /// desktop <c>BitBlt</c> ONLY after verifying the client area is visible, fully on-screen, opaque, and unoccluded
    /// by any higher Z-order window; returns <see langword="false"/> without writing a file if reliable capture is impossible.
    /// </summary>
    public bool CaptureClientAreaBmp(string filePath) => TryCaptureClientAreaBmp(filePath, out _);

    /// <summary>
    /// Captures this window's own client-area pixels to a 24-bit BMP file and reports a diagnostic
    /// <paramref name="failureReason"/> if capture cannot be performed reliably.
    /// </summary>
    public bool TryCaptureClientAreaBmp(string filePath, out string? failureReason)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            failureReason = "Output BMP file path is null or empty.";
            LastCaptureFailureReason = failureReason;
            return false;
        }

        if (!TryCaptureClientArea(out var capture))
        {
            failureReason = capture.FailureReason ?? LastCaptureFailureReason ?? "Window capture failed.";
            LastCaptureFailureReason = failureReason;
            return false;
        }

        if (!capture.Frame.TrySaveBmp24(filePath, out failureReason))
        {
            LastCaptureFailureReason = failureReason;
            return false;
        }

        LastCaptureFailureReason = null;
        return true;
    }

    /// <summary>
    /// Captures this window's own client-area pixels directly from its attached GPU render surface when available,
    /// or via strict occlusion-verified desktop <c>BitBlt</c> fallback otherwise. Never returns pixels from overlapping
    /// foreign windows.
    /// </summary>
    public bool TryCaptureClientArea(out FrameCaptureResult result)
    {
        var hwnd = Hwnd;
        if (!OperatingSystem.IsWindows() || hwnd == 0 || PhysicalWidth <= 0 || PhysicalHeight <= 0 || IsMinimized || _disposed)
        {
            result = FrameCaptureResult.Failure("Target window is not available or is minimized.");
            LastCaptureFailureReason = result.FailureReason;
            return false;
        }

        string? surfaceFailure = null;
        if (SurfaceCaptureProvider is { } customProvider)
        {
            var customResult = customProvider();
            if (customResult.Succeeded)
            {
                LastCaptureFailureReason = null;
                result = customResult;
                return true;
            }
            surfaceFailure = customResult.FailureReason;
        }
        else if (Win32SurfaceCaptureRegistry.TryCaptureAttachedSurface(PresentationHwnd, out var gpuResult))
        {
            LastCaptureFailureReason = null;
            result = gpuResult;
            return true;
        }
        else
        {
            surfaceFailure = gpuResult.FailureReason;
        }

        if (!TryValidateScreenCaptureFallback(hwnd, out var clientRect, out var screenFailure))
        {
            var combined = string.IsNullOrWhiteSpace(surfaceFailure)
                ? screenFailure!
                : $"Direct GPU surface capture unavailable ({surfaceFailure}); screen fallback rejected ({screenFailure})";
            result = FrameCaptureResult.Failure(combined);
            LastCaptureFailureReason = result.FailureReason;
            return false;
        }

        result = CaptureVerifiedScreenRegion(clientRect);
        LastCaptureFailureReason = result.Succeeded ? null : result.FailureReason;
        return result.Succeeded;
    }

    /// <summary>
    /// Checks whether this window's client area is currently visible, fully on-screen, opaque, and unoccluded by any
    /// higher Z-order window so a desktop <c>BitBlt</c> fallback would read only this window's pixels.
    /// </summary>
    public bool IsClientAreaUnoccludedOnScreen(out string? failureReason)
    {
        var hwnd = Hwnd;
        if (!OperatingSystem.IsWindows() || hwnd == 0 || PhysicalWidth <= 0 || PhysicalHeight <= 0 || _disposed)
        {
            failureReason = "Target window is not available or has empty client bounds.";
            return false;
        }

        return TryValidateScreenCaptureFallback(hwnd, out _, out failureReason);
    }

    private bool TryValidateScreenCaptureFallback(nint hwnd, out Win32ScreenRect clientRect, out string? failureReason)
    {
        clientRect = default;
        var topLeft = new POINT { X = 0, Y = 0 };
        if (ClientToScreen(hwnd, &topLeft) == 0)
        {
            failureReason = "ClientToScreen failed while resolving window client coordinates.";
            return false;
        }

        clientRect = new Win32ScreenRect(topLeft.X, topLeft.Y, topLeft.X + PhysicalWidth, topLeft.Y + PhysicalHeight);
        var isVisible = IsWindowVisible(hwnd) != 0;
        var isMinimized = IsMinimized || IsIconic(hwnd) != 0;
        var cloaked = 0;
        var isCloaked = DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, &cloaked, sizeof(int)) == 0 && cloaked != 0;

        Span<Win32ScreenRect> monitorRects = stackalloc Win32ScreenRect[32];
        int monitorCount;
        fixed (Win32ScreenRect* pMonitors = monitorRects)
        {
            var collector = new MonitorRectCollector
            {
                Buffer = pMonitors,
                Capacity = monitorRects.Length,
                Count = 0
            };
            _ = EnumDisplayMonitors(0, null, &CollectMonitorRectCallback, (nint)(&collector));
            monitorCount = collector.Count;
        }

        Span<Win32ScreenRect> occluder = stackalloc Win32ScreenRect[1];
        var occluderCount = 0;
        var rootHwnd = GetAncestor(hwnd, GA_ROOT);
        if (rootHwnd == 0) rootHwnd = hwnd;

        var higher = GetWindow(rootHwnd, GW_HWNDPREV);
        var guard = 0;
        while (higher != 0 && guard++ < 4096)
        {
            if (IsWindowVisible(higher) != 0 && IsIconic(higher) == 0)
            {
                var otherCloaked = 0;
                var cloakedOk = DwmGetWindowAttribute(higher, DWMWA_CLOAKED, &otherCloaked, sizeof(int)) == 0;
                if (!cloakedOk || otherCloaked == 0)
                {
                    var skipZeroAlpha = false;
                    var exStyle = GetWindowLongW(higher, GWL_EXSTYLE);
                    if ((exStyle & WS_EX_LAYERED) != 0)
                    {
                        uint crKey = 0;
                        byte alpha = 255;
                        uint lwaFlags = 0;
                        if (GetLayeredWindowAttributes(higher, &crKey, &alpha, &lwaFlags) != 0
                            && (lwaFlags & LWA_ALPHA) != 0
                            && alpha == 0)
                        {
                            skipZeroAlpha = true;
                        }
                    }

                    if (!skipZeroAlpha)
                    {
                        RECT otherBounds = default;
                        var hasBounds = DwmGetWindowAttribute(higher, DWMWA_EXTENDED_FRAME_BOUNDS, &otherBounds, sizeof(RECT)) == 0
                            || GetWindowRect(higher, &otherBounds) != 0;
                        if (hasBounds)
                        {
                            var r = new Win32ScreenRect(otherBounds.Left, otherBounds.Top, otherBounds.Right, otherBounds.Bottom);
                            if (clientRect.Intersects(r))
                            {
                                occluder[0] = r;
                                occluderCount = 1;
                                break;
                            }
                        }
                    }
                }
            }

            higher = GetWindow(higher, GW_HWNDPREV);
        }

        return Win32ScreenCaptureValidator.TryValidateUnoccludedOnScreen(
            clientRect,
            monitorRects[..monitorCount],
            occluder[..occluderCount],
            isVisible,
            isMinimized,
            isCloaked,
            WindowOpacity,
            out failureReason);
    }

    private static FrameCaptureResult CaptureVerifiedScreenRegion(Win32ScreenRect clientRect)
    {
        var w = clientRect.Width;
        var h = clientRect.Height;
        if (w <= 0 || h <= 0)
        {
            return FrameCaptureResult.Failure("Client area dimensions are empty.");
        }

        var screenDc = GetDC(0);
        if (screenDc == 0)
        {
            return FrameCaptureResult.Failure("Win32 GetDC(0) failed.");
        }

        nint memDc = 0;
        nint dib = 0;
        nint oldObj = 0;
        try
        {
            memDc = CreateCompatibleDC(screenDc);
            if (memDc == 0)
            {
                return FrameCaptureResult.Failure("Win32 CreateCompatibleDC failed.");
            }

            var bmi = new BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(BITMAPINFOHEADER),
                biWidth = w,
                biHeight = -h, // top-down DIB
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0
            };

            void* pBits = null;
            dib = CreateDIBSection(memDc, &bmi, 0, &pBits, 0, 0);
            if (dib == 0 || pBits == null)
            {
                return FrameCaptureResult.Failure("Win32 CreateDIBSection failed.");
            }

            oldObj = SelectObject(memDc, dib);
            if (BitBlt(memDc, 0, 0, w, h, screenDc, clientRect.Left, clientRect.Top, 0x00CC0020) == 0)
            {
                return FrameCaptureResult.Failure("Win32 BitBlt failed.");
            }

            var byteCount = checked(w * h * 4);
            var bgra = new byte[byteCount];
            new ReadOnlySpan<byte>(pBits, byteCount).CopyTo(bgra);
            // GDI 32-bit BI_RGB BitBlt leaves the high byte at 0; normalize alpha channel to 255 for opaque capture.
            for (var i = 3; i < bgra.Length; i += 4)
            {
                bgra[i] = 255;
            }

            return FrameCaptureResult.Success(new CapturedFrame(w, h, CapturedPixelFormat.Bgra8888, bgra));
        }
        finally
        {
            if (oldObj != 0 && memDc != 0) _ = SelectObject(memDc, oldObj);
            if (dib != 0) _ = DeleteObject(dib);
            if (memDc != 0) _ = DeleteDC(memDc);
            _ = ReleaseDC(0, screenDc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorRectCollector
    {
        public Win32ScreenRect* Buffer;
        public int Capacity;
        public int Count;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CollectMonitorRectCallback(nint hMonitor, nint hdcMonitor, RECT* lprcMonitor, nint dwData)
    {
        if (lprcMonitor != null && dwData != 0)
        {
            var collector = (MonitorRectCollector*)dwData;
            if (collector->Count < collector->Capacity)
            {
                var r = new Win32ScreenRect(lprcMonitor->Left, lprcMonitor->Top, lprcMonitor->Right, lprcMonitor->Bottom);
                if (!r.IsEmpty)
                {
                    collector->Buffer[collector->Count++] = r;
                }
            }
        }
        return 1;
    }

    /// <summary>Processes all pending Win32 messages without blocking. Returns false when window is closing.</summary>
    public bool PollEvents()
    {
        _callbackExceptions.ThrowIfCaptured();
        MSG msg;
        while (PeekMessageW(&msg, 0, 0, 0, PM_REMOVE) != 0)
        {
            if (msg.message == WM_QUIT)
            {
                IsClosing = true;
                return false;
            }
            // Coalesce consecutive queued WM_MOUSEMOVE messages for the same window without reordering clicks or keys.
            if (msg.message == WM_MOUSEMOVE)
            {
                MSG next;
                while (PeekMessageW(&next, 0, 0, 0, PM_NOREMOVE) != 0
                    && next.message == WM_MOUSEMOVE
                    && next.hwnd == msg.hwnd)
                {
                    if (PeekMessageW(&msg, 0, 0, 0, PM_REMOVE) == 0)
                    {
                        break;
                    }
                }
            }
            // TranslateMessage returns whether a WM_CHAR was produced, not an error code.
            _ = TranslateMessage(&msg);
            DispatchMessageW(&msg);
            _callbackExceptions.ThrowIfCaptured();
        }
        return !IsClosing;
    }

    /// <summary>Blocks the UI thread with ~0% CPU until a Win32 event, wake-up message, or optional timeout occurs.</summary>
    public bool WaitForEvents(int timeoutMs = Timeout.Infinite)
    {
        if (IsClosing) return false;
        var waitMs = timeoutMs < 0 ? INFINITE : (uint)timeoutMs;
        var result = MsgWaitForMultipleObjectsEx(0, null, waitMs, QS_ALLINPUT, MWMO_INPUTAVAILABLE);
        return result != WAIT_TIMEOUT;
    }

    /// <summary>Posts a lightweight wake-up message from any thread so an idle <see cref="WaitForEvents"/> returns immediately.</summary>
    public void PostWakeUp()
    {
        var hwnd = Hwnd;
        if (hwnd != 0 && !IsClosing)
        {
            // Best-effort wakeup; if the message queue is already full the UI thread is already awake.
            _ = PostMessageW(hwnd, WM_APP_WAKE, 0, 0);
        }
    }

    /// <summary>Waits for Desktop Window Manager Vsync for smooth, low-CPU frame pacing.</summary>
    public static void WaitForVsync()
    {
        if (!OperatingSystem.IsWindows())
        {
            Thread.Sleep(8);
            return;
        }

        var hr = DwmFlush();
        if (hr != 0)
        {
            Thread.Sleep(8);
        }
    }

    /// <summary>
    /// Queries the native refresh rate in Hz of the display monitor currently hosting this window
    /// (e.g. 60, 120, 144, 165, 240 Hz), cached and automatically refreshed across monitor moves and display changes.
    /// </summary>
    public int GetDisplayRefreshRateHz()
    {
        var cached = Volatile.Read(ref _cachedRefreshRateHz);
        if (cached > 0)
        {
            return cached;
        }

        if (!OperatingSystem.IsWindows())
        {
            return 60;
        }

        var resolved = 60;
        var hwnd = Hwnd;
        var monitor = hwnd != 0
            ? MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST)
            : MonitorFromPoint(default, MONITOR_DEFAULTTOPRIMARY);
        if (monitor != 0)
        {
            var infoEx = new MONITORINFOEXW { cbSize = (uint)sizeof(MONITORINFOEXW) };
            if (GetMonitorInfoW(monitor, (MONITORINFO*)&infoEx) != 0)
            {
                var devMode = new DEVMODEW { dmSize = (ushort)sizeof(DEVMODEW) };
                if (EnumDisplaySettingsW(infoEx.szDevice, ENUM_CURRENT_SETTINGS, &devMode) != 0
                    && devMode.dmDisplayFrequency > 1)
                {
                    resolved = Math.Clamp((int)devMode.dmDisplayFrequency, 30, 500);
                }
            }
        }

        Volatile.Write(ref _cachedRefreshRateHz, resolved);
        return resolved;
    }

    private void InvalidateCachedRefreshRate() => Volatile.Write(ref _cachedRefreshRateHz, 0);

    /// <summary>
    /// Paces the desktop render loop according to <paramref name="mode"/> using Windows DWM VBlank
    /// or a high-resolution waitable timer (<c>CREATE_WAITABLE_TIMER_HIGH_RESOLUTION</c>) for accurate
    /// 120 Hz / 240 Hz timing with minimal CPU overhead.
    /// </summary>
    public void WaitForFramePace(FramePaceMode mode, ref long lastFrameTimestamp)
    {
        if (mode == FramePaceMode.Uncapped)
        {
            lastFrameTimestamp = Stopwatch.GetTimestamp();
            return;
        }

        if (mode == FramePaceMode.VSync)
        {
            WaitForVsync();
            lastFrameTimestamp = Stopwatch.GetTimestamp();
            return;
        }

        WaitForTargetFps(mode == FramePaceMode.Fps240 ? 240.0 : 120.0, ref lastFrameTimestamp);
    }

    /// <summary>
    /// Paces the desktop render loop to an arbitrary positive <paramref name="targetFps"/> using a Windows
    /// high-resolution waitable timer (<c>CREATE_WAITABLE_TIMER_HIGH_RESOLUTION</c>) with short spin-finish
    /// for sub-millisecond timing accuracy and minimal CPU overhead.
    /// </summary>
    public void WaitForTargetFps(double targetFps, ref long lastFrameTimestamp)
    {
        var now = Stopwatch.GetTimestamp();
        if (targetFps <= 0.0 || !double.IsFinite(targetFps))
        {
            lastFrameTimestamp = now;
            return;
        }

        var intervalTicks = Math.Max(1L, (long)Math.Round(Stopwatch.Frequency / targetFps));
        if (lastFrameTimestamp == 0)
        {
            lastFrameTimestamp = now;
            return;
        }

        var targetTimestamp = lastFrameTimestamp + intervalTicks;
        var remainingTicks = targetTimestamp - now;
        if (remainingTicks <= 0)
        {
            // Catch up without accumulating drift if a frame ran longer than budget.
            lastFrameTimestamp = now;
            return;
        }

        var remainingMs = remainingTicks * 1000.0 / Stopwatch.Frequency;
        if (remainingMs > 1.2)
        {
            var timer = EnsureHighResTimer();
            if (timer != 0)
            {
                // Relative dueTime in negative 100ns units; wake ~0.7ms early and spin-finish for sub-0.1ms accuracy.
                var sleepMs = remainingMs - 0.7;
                var sleep100Ns = -(long)(sleepMs * 10_000.0);
                var timeoutMs = (uint)Math.Clamp((int)Math.Ceiling(sleepMs) + 16, 25, 10_000);
                if (sleep100Ns < -1000 && SetWaitableTimer(timer, &sleep100Ns, 0, 0, 0, 0) != 0)
                {
                    _ = WaitForSingleObject(timer, timeoutMs);
                }
            }
            else if (remainingMs > 2.5)
            {
                Thread.Sleep((int)(remainingMs - 1.5));
            }
        }

        while (Stopwatch.GetTimestamp() < targetTimestamp)
        {
            Thread.SpinWait(16);
        }

        lastFrameTimestamp = targetTimestamp;
    }

    /// <summary>
    /// Waits until <paramref name="targetTimestamp"/> (from <see cref="Stopwatch.GetTimestamp"/>) using a
    /// high-resolution waitable timer, waking immediately if Win32 input messages arrive so the UI thread
    /// can pump and coalesce events without stalling even under low manual FPS locks.
    /// Returns <see langword="true"/> if woken early by incoming OS input, or <see langword="false"/> once
    /// the target timestamp has been reached.
    /// </summary>
    public bool WaitUntilTimestampOrInput(long targetTimestamp)
    {
        if (IsClosing) return true;

        var now = Stopwatch.GetTimestamp();
        var remainingTicks = targetTimestamp - now;
        if (remainingTicks <= 0) return false;

        var remainingMs = remainingTicks * 1000.0 / Stopwatch.Frequency;
        if (remainingMs > 1.2)
        {
            var timer = EnsureHighResTimer();
            if (timer != 0)
            {
                var sleepMs = remainingMs - 0.7;
                var sleep100Ns = -(long)(sleepMs * 10_000.0);
                var timeoutMs = (uint)Math.Clamp((int)Math.Ceiling(sleepMs) + 16, 25, 10_000);
                if (sleep100Ns < -1000 && SetWaitableTimer(timer, &sleep100Ns, 0, 0, 0, 0) != 0)
                {
                    var result = MsgWaitForMultipleObjectsEx(1, &timer, timeoutMs, QS_ALLINPUT, MWMO_INPUTAVAILABLE);
                    if (result == WAIT_OBJECT_0 + 1)
                    {
                        return true;
                    }
                }
            }
            else if (remainingMs > 2.5)
            {
                if (WaitForEvents((int)(remainingMs - 1.5)))
                {
                    return true;
                }
            }
        }

        while (Stopwatch.GetTimestamp() < targetTimestamp)
        {
            Thread.SpinWait(16);
        }

        return false;
    }

    private nint EnsureHighResTimer()
    {
        if (_highResWaitableTimer != 0) return _highResWaitableTimer;
        var h = CreateWaitableTimerExW(null, null, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
        if (h == 0)
        {
            h = CreateWaitableTimerExW(null, null, 0, TIMER_ALL_ACCESS);
        }
        _highResWaitableTimer = h;
        return h;
    }

    private void InvokeModalTick()
    {
        if (_inModalTick || IsClosing || IsMinimized || _disposed) return;
        _inModalTick = true;
        try
        {
            _lastModalResizeTickTimestamp = Stopwatch.GetTimestamp();
            ModalTickRequested?.Invoke();
        }
        finally
        {
            _inModalTick = false;
        }
    }

    private void InvokeThrottledModalTick()
    {
        var now = Stopwatch.GetTimestamp();
        var minIntervalMs = Math.Clamp(ModalTickIntervalMs, 4, 33);
        var minTicks = (long)(Stopwatch.Frequency * (minIntervalMs * 0.8 / 1000.0));
        if (now - _lastModalResizeTickTimestamp >= minTicks)
        {
            InvokeModalTick();
        }
    }

    private static bool IsModalNonClientHitTest(nuint hitTest)
        => hitTest is HTCAPTION
            or HTSYSMENU
            or HTMINBUTTON
            or HTMAXBUTTON
            or HTCLOSE
            or >= HTLEFT and <= HTBOTTOMRIGHT;

    private void EnterModalHeartbeat()
    {
        if (IsClosing || _disposed || Volatile.Read(ref _modalStop) != 0) return;

        if (Interlocked.Increment(ref _modalHeartbeatDepth) == 1)
        {
            EnsureModalHeartbeatThread();
            _modalActiveEvent?.Set();
        }
    }

    private void ExitModalHeartbeat()
    {
        var remaining = Interlocked.Decrement(ref _modalHeartbeatDepth);
        if (remaining <= 0)
        {
            Volatile.Write(ref _modalHeartbeatDepth, 0);
            _modalActiveEvent?.Reset();
        }
    }

    private void StopModalHeartbeat()
    {
        Volatile.Write(ref _modalStop, 1);
        Volatile.Write(ref _modalHeartbeatDepth, 0);
        try
        {
            _modalActiveEvent?.Set();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed during shutdown.
        }
    }

    private void EnsureModalHeartbeatThread()
    {
        if (_modalHeartbeatThread is not null) return;
        lock (_modalThreadLock)
        {
            if (_modalHeartbeatThread is not null || Volatile.Read(ref _modalStop) != 0) return;
            _modalActiveEvent ??= new ManualResetEventSlim(false);
            var t = new Thread(ModalHeartbeatThreadProc)
            {
                IsBackground = true,
                Name = "WowUI-Win32ModalHeartbeat"
            };
            _modalHeartbeatThread = t;
            t.Start();
        }
    }

    private void ModalHeartbeatThreadProc()
    {
        var timer = CreateWaitableTimerExW(null, null, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
        if (timer == 0)
        {
            timer = CreateWaitableTimerExW(null, null, 0, TIMER_ALL_ACCESS);
        }

        try
        {
            var activeEvent = _modalActiveEvent;
            while (Volatile.Read(ref _modalStop) == 0 && activeEvent is not null)
            {
                try
                {
                    activeEvent.Wait();
                }
                catch (ObjectDisposedException)
                {
                    break;
                }

                if (Volatile.Read(ref _modalStop) != 0) break;

                while (Volatile.Read(ref _modalStop) == 0 && Volatile.Read(ref _modalHeartbeatDepth) > 0)
                {
                    var intervalMs = Math.Clamp(ModalTickIntervalMs, 4, 33);
                    if (timer != 0)
                    {
                        var due100Ns = -(long)intervalMs * 10_000L;
                        if (SetWaitableTimer(timer, &due100Ns, 0, 0, 0, 0) != 0)
                        {
                            _ = WaitForSingleObject(timer, 50);
                        }
                    }
                    else
                    {
                        Thread.Sleep(intervalMs);
                    }

                    if (Volatile.Read(ref _modalStop) != 0 || Volatile.Read(ref _modalHeartbeatDepth) <= 0)
                    {
                        break;
                    }

                    var hwnd = Hwnd;
                    if (hwnd == 0 || IsClosing || IsMinimized || Volatile.Read(ref _destroyingNotified) != 0)
                    {
                        break;
                    }

                    // Inter-thread SendMessageTimeoutW delivers WM_APP_MODAL_TICK immediately inside ANY Win32
                    // modal GetMessage/PeekMessage loop (including caption min/max/close button holds and title bar holds),
                    // bypassing message-range filters and WM_TIMER starvation while never deadlocking teardown.
                    nint ignoredResult = 0;
                    _ = SendMessageTimeoutW(
                        hwnd,
                        WM_APP_MODAL_TICK,
                        0,
                        0,
                        SMTO_ABORTIFHUNG | SMTO_ERRORONEXIT,
                        40u,
                        &ignoredResult);
                }
            }
        }
        finally
        {
            if (timer != 0)
            {
                _ = CloseHandle(timer);
            }
        }
    }

    public void RequestClose() => _ = TryRequestClose(WindowCloseReason.Programmatic);

    /// <inheritdoc />
    public bool TryRequestClose(WindowCloseReason reason = WindowCloseReason.Programmatic)
    {
        if (Hwnd == 0 || IsClosing) return true;

        var args = new WindowClosingEventArgs(reason);
        Closing?.Invoke(args);
        if (args.Cancel)
        {
            return false;
        }

        _closeConfirmed = true;
        IsClosing = true;
        // PostMessageW only fails when the queue is full; IsClosing already stops the frame loop in that case.
        _ = PostMessageW(Hwnd, WM_CLOSE, 0, 0);
        return true;
    }

    /// <summary>Programmatically resizes the client area to the specified logical dimensions (scaled by current DPI).</summary>
    public bool SetClientSize(int logicalWidth, int logicalHeight)
    {
        if (Hwnd == 0 || IsClosing || logicalWidth <= 0 || logicalHeight <= 0) return false;

        var dpi = (uint)Math.Clamp((int)MathF.Round(ScaleFactor * 96f), 48, 480);
        var rect = new RECT
        {
            Left = 0,
            Top = 0,
            Right = Math.Max(1, (int)MathF.Round(logicalWidth * ScaleFactor)),
            Bottom = Math.Max(1, (int)MathF.Round(logicalHeight * ScaleFactor))
        };
        var requested = rect;
        if (ChromeMode == WindowChromeMode.System
            && AdjustWindowRectExForDpi(&rect, WS_OVERLAPPEDWINDOW, 0, 0, dpi) == 0
            && AdjustWindowRectEx(&rect, WS_OVERLAPPEDWINDOW, 0, 0) == 0)
        {
            rect = requested;
        }

        return SetWindowPos(
            Hwnd,
            0,
            0,
            0,
            rect.Right - rect.Left,
            rect.Bottom - rect.Top,
            SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE) != 0;
    }

    /// <summary>Minimizes the window via Win32 <c>ShowWindow(SW_MINIMIZE)</c>.</summary>
    public void Minimize()
    {
        if (Hwnd != 0 && !IsClosing)
        {
            _ = ShowWindow(Hwnd, SW_MINIMIZE);
        }
    }

    /// <summary>Maximizes the window via Win32 <c>ShowWindow(SW_MAXIMIZE)</c>.</summary>
    public void Maximize()
    {
        if (Hwnd != 0 && !IsClosing)
        {
            _ = ShowWindow(Hwnd, SW_MAXIMIZE);
        }
    }

    /// <summary>Restores the window from minimized/maximized state via Win32 <c>ShowWindow(SW_RESTORE)</c>.</summary>
    public void Restore()
    {
        if (Hwnd != 0 && !IsClosing)
        {
            _ = ShowWindow(Hwnd, SW_RESTORE);
        }
    }

    /// <summary>Hints the Windows memory manager to trim unused working-set pages (useful when hiding to system tray).</summary>
    public static void TrimProcessWorkingSet()
    {
        if (!OperatingSystem.IsWindows()) return;
        _ = SetProcessWorkingSetSizeEx(GetCurrentProcess(), (nint)(-1), (nint)(-1), 0u);
    }

    /// <summary>Toggles between maximized and normal window state.</summary>
    public void ToggleMaximize()
    {
        if (IsMaximized || (Hwnd != 0 && IsZoomed(Hwnd) != 0))
        {
            Restore();
        }
        else
        {
            Maximize();
        }
    }

    /// <summary>Starts the native Win32 caption drag loop (preserving Windows 11 Aero Snap and live modal rendering).</summary>
    public void BeginMoveDrag()
    {
        if (Hwnd == 0 || IsClosing || !OperatingSystem.IsWindows()) return;
        _ = ReleaseCapture();
        _ = SendMessageW(Hwnd, WM_NCLBUTTONDOWN, HTCAPTION, PackCurrentCursorScreenLParam());
    }

    /// <summary>Starts a native Win32 border/corner resize loop along <paramref name="edge"/>.</summary>
    public void BeginResizeDrag(WindowResizeEdge edge)
    {
        if (Hwnd == 0 || IsClosing || edge == WindowResizeEdge.None || !OperatingSystem.IsWindows()) return;
        var ht = MapResizeEdgeToHitTest(edge);
        if (ht == HTCLIENT) return;
        _ = ReleaseCapture();
        _ = SendMessageW(Hwnd, WM_NCLBUTTONDOWN, ht, PackCurrentCursorScreenLParam());
    }

    private static nint PackCurrentCursorScreenLParam()
    {
        POINT pt = default;
        if (GetCursorPos(&pt) == 0) return 0;
        var packed = ((uint)(ushort)(short)pt.Y << 16) | (ushort)(short)pt.X;
        return unchecked((nint)packed);
    }

    /// <summary>
    /// Evaluates borderless Win32 <c>WM_NCHITTEST</c> hit codes in logical client coordinates (pure C#, testable headless).
    /// </summary>
    public static nuint EvaluateBorderlessHitTest(
        float logicalX,
        float logicalY,
        float logicalWidth,
        float logicalHeight,
        bool isMaximized,
        float resizeBorderThickness,
        float resizeCornerThickness,
        LayoutRect? maximizeButtonRect)
    {
        if (!isMaximized && logicalWidth > 0f && logicalHeight > 0f)
        {
            var edge = MathF.Max(2f, resizeBorderThickness);
            var corner = MathF.Max(edge, resizeCornerThickness);

            var onLeft = logicalX >= 0f && logicalX < edge;
            var onRight = logicalX <= logicalWidth && logicalX >= logicalWidth - edge;
            var onTop = logicalY >= 0f && logicalY < edge;
            var onBottom = logicalY <= logicalHeight && logicalY >= logicalHeight - edge;

            var nearLeft = logicalX >= 0f && logicalX < corner;
            var nearRight = logicalX <= logicalWidth && logicalX >= logicalWidth - corner;
            var nearTop = logicalY >= 0f && logicalY < corner;
            var nearBottom = logicalY <= logicalHeight && logicalY >= logicalHeight - corner;

            if ((onLeft && nearTop) || (onTop && nearLeft)) return HTTOPLEFT;
            if ((onRight && nearTop) || (onTop && nearRight)) return HTTOPRIGHT;
            if ((onLeft && nearBottom) || (onBottom && nearLeft)) return HTBOTTOMLEFT;
            if ((onRight && nearBottom) || (onBottom && nearRight)) return HTBOTTOMRIGHT;
            if (onTop) return HTTOP;
            if (onBottom) return HTBOTTOM;
            if (onLeft) return HTLEFT;
            if (onRight) return HTRIGHT;
        }

        if (maximizeButtonRect is { Width: > 0f, Height: > 0f } maxRect
            && maxRect.Contains(logicalX, logicalY))
        {
            return HTMAXBUTTON;
        }

        return HTCLIENT;
    }

    /// <summary>Maps a <see cref="WindowResizeEdge"/> bitmask to its corresponding Win32 <c>HT*</c> hit-test code.</summary>
    public static nuint MapResizeEdgeToHitTest(WindowResizeEdge edge) => edge switch
    {
        WindowResizeEdge.TopLeft => HTTOPLEFT,
        WindowResizeEdge.TopRight => HTTOPRIGHT,
        WindowResizeEdge.BottomLeft => HTBOTTOMLEFT,
        WindowResizeEdge.BottomRight => HTBOTTOMRIGHT,
        WindowResizeEdge.Top => HTTOP,
        WindowResizeEdge.Bottom => HTBOTTOM,
        WindowResizeEdge.Left => HTLEFT,
        WindowResizeEdge.Right => HTRIGHT,
        _ => HTCLIENT
    };

    private void ApplyWin11CornerPreference()
    {
        if (ChromeMode != WindowChromeMode.Borderless || Hwnd == 0 || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            return;
        }

        var isFlat = WindowState is WindowVisualState.Maximized or WindowVisualState.FullScreen || IsZoomed(Hwnd) != 0;
        var pref = isFlat ? DWMWCP_DONOTROUND : DWMWCP_ROUND;
        _ = DwmSetWindowAttribute(Hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, &pref, sizeof(int));
    }

    private void UpdateMaximizeNcHover(bool hovered)
    {
        if (_isMaximizeNcHovered == hovered) return;
        _isMaximizeNcHovered = hovered;
        MaximizeButtonNcHoverChanged?.Invoke(hovered);
    }

    private void UpdateWindowState(WindowVisualState next)
    {
        if (WindowState == next) return;
        WindowState = next;
        WindowStateChanged?.Invoke(next);
    }

    /// <summary>
    /// Dispatches a real <c>WM_DPICHANGED</c> message with an appropriately scaled suggested window rectangle,
    /// exercising the exact Per-Monitor DPI v2 resize/scale code path in automated tests.
    /// </summary>
    public bool SimulateDpiChange(uint newDpi)
    {
        if (Hwnd == 0 || IsClosing || newDpi < 48 || newDpi > 480) return false;

        var newScale = newDpi / 96f;
        var targetLogicalW = LogicalWidth > 0f ? LogicalWidth : 960f;
        var targetLogicalH = LogicalHeight > 0f ? LogicalHeight : 540f;

        RECT currentWin;
        if (GetWindowRect(Hwnd, &currentWin) == 0)
        {
            currentWin = new RECT { Left = 80, Top = 80 };
        }

        var suggested = new RECT
        {
            Left = 0,
            Top = 0,
            Right = Math.Max(1, (int)MathF.Round(targetLogicalW * newScale)),
            Bottom = Math.Max(1, (int)MathF.Round(targetLogicalH * newScale))
        };
        var fallback = suggested;
        if (ChromeMode == WindowChromeMode.System
            && AdjustWindowRectExForDpi(&suggested, WS_OVERLAPPEDWINDOW, 0, 0, newDpi) == 0
            && AdjustWindowRectEx(&suggested, WS_OVERLAPPEDWINDOW, 0, 0) == 0)
        {
            suggested = fallback;
        }

        var width = suggested.Right - suggested.Left;
        var height = suggested.Bottom - suggested.Top;
        var screenSuggested = new RECT
        {
            Left = currentWin.Left,
            Top = currentWin.Top,
            Right = currentWin.Left + width,
            Bottom = currentWin.Top + height
        };

        var wParam = (nuint)((newDpi << 16) | (newDpi & 0xFFFF));
        _ = SendMessageW(Hwnd, WM_DPICHANGED, wParam, (nint)(&screenSuggested));
        return true;
    }

    /// <summary>
    /// Exercises a real Win32 modal drag/resize message sequence (<c>WM_ENTERSIZEMOVE</c> -&gt;
    /// <c>WM_MOVE</c> -&gt; live <c>WM_SIZE</c> -&gt; <c>WM_MOVE</c> -&gt; <c>WM_EXITSIZEMOVE</c>)
    /// for deterministic regression testing of <see cref="ModalTickRequested"/>.
    /// </summary>
    public bool SimulateSizeMoveCycle(int targetLogicalWidth, int targetLogicalHeight)
    {
        if (Hwnd == 0 || IsClosing || targetLogicalWidth <= 0 || targetLogicalHeight <= 0) return false;

        _ = SendMessageW(Hwnd, WM_ENTERSIZEMOVE, 0, 0);
        try
        {
            _ = SendMessageW(Hwnd, WM_MOVE, 0, 0);
            Thread.Sleep(6);
            _ = SetClientSize(targetLogicalWidth, targetLogicalHeight);
            Thread.Sleep(6);
            _ = SendMessageW(Hwnd, WM_MOVE, 0, 0);
        }
        finally
        {
            _ = SendMessageW(Hwnd, WM_EXITSIZEMOVE, 0, 0);
        }

        return true;
    }

    /// <summary>
    /// Simulates holding down a Win32 caption button or title bar without moving the mouse for
    /// <paramref name="durationMs"/> milliseconds by entering a filtered modal <c>PeekMessage</c> loop
    /// that only checks mouse messages (matching Windows' caption button tracking loop), proving that
    /// inter-thread <c>SendMessageTimeoutW(WM_APP_MODAL_TICK)</c> still wakes <see cref="ModalTickRequested"/>.
    /// </summary>
    public bool SimulateStationaryModalHold(int durationMs = 120)
        => SimulateStationaryModalHold(durationMs, stopWhen: null);

    /// <summary>
    /// Same as <see cref="SimulateStationaryModalHold(int)"/>, but returns as soon as <paramref name="stopWhen"/>
    /// reports <see langword="true"/> so callers can wait for an expected number of ticks with a generous ceiling
    /// instead of asserting a tick rate over a fixed wall-clock window.
    /// </summary>
    public bool SimulateStationaryModalHold(int durationMs, Func<bool>? stopWhen)
    {
        if (Hwnd == 0 || IsClosing || durationMs <= 0) return false;

        EnterModalHeartbeat();
        try
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < durationMs && !IsClosing && !(stopWhen?.Invoke() ?? false))
            {
                // Mimic Windows' private HTCLOSE/HTMAXBUTTON/HTMINBUTTON tracking loop which filters
                // only WM_MOUSEFIRST..WM_MOUSELAST (starving WM_TIMER), yet must still deliver sent WM_APP_MODAL_TICK!
                MSG msg;
                while (PeekMessageW(&msg, 0, 0x0200, 0x020E, PM_REMOVE) != 0)
                {
                    _ = TranslateMessage(&msg);
                    _ = DispatchMessageW(&msg);
                }
                Thread.Sleep(2);
            }
        }
        finally
        {
            ExitModalHeartbeat();
        }

        return true;
    }

    private nint HandleMessage(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        switch (msg)
        {
            case Win32ActivationDecoder.WmActivate:
                HandleWmActivate(wParam, lParam);
                break; // Delegate to DefWindowProcW so Win32 assigns keyboard focus (SetFocus) on activation.

            case WM_ERASEBKGND:
                if (CompositionSurface is null && wParam != 0 && _registeredBackgroundBrush != 0)
                {
                    var backgroundRect = new RECT();
                    if (GetClientRect(hwnd, &backgroundRect) != 0)
                    {
                        _ = FillRect((nint)wParam, &backgroundRect, _registeredBackgroundBrush);
                    }
                }
                return 1; // GPU backends clear and draw over the opaque startup background

            case WM_PAINT:
                _ = ValidateRect(hwnd, null);
                PaintRequested?.Invoke();
                if (IsInSizeMoveModalLoop)
                {
                    InvokeModalTick();
                }
                return 0;

            case WM_NCCALCSIZE when ChromeMode == WindowChromeMode.Borderless && wParam != 0 && lParam != 0:
                // Extend client area across the entire window while retaining native DWM frame & Snap semantics.
                // When maximized, resolve the target monitor from the proposed rect (rgrc[0]) so cross-monitor
                // maximize (Win+Shift+Arrow / drag) uses the destination monitor's work area, and inset by 2px on
                // the auto-hide taskbar edge when rcWork == rcMonitor so the user can still summon the taskbar.
                if (IsZoomed(hwnd) != 0)
                {
                    var proposed = (RECT*)lParam;
                    var monitor = MonitorFromRect(proposed, MONITOR_DEFAULTTONEAREST);
                    if (monitor == 0)
                    {
                        monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
                    }
                    var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
                    if (monitor != 0 && GetMonitorInfoW(monitor, &info) != 0)
                    {
                        var work = info.rcWork;
                        if (work.Left == info.rcMonitor.Left
                            && work.Top == info.rcMonitor.Top
                            && work.Right == info.rcMonitor.Right
                            && work.Bottom == info.rcMonitor.Bottom)
                        {
                            AdjustMaximizedRectForAutoHideTaskbar(ref work);
                        }
                        *proposed = work;
                    }
                }
                return 0;

            case WM_GETMINMAXINFO when lParam != 0 && (_minLogicalWidth > 0f || _minLogicalHeight > 0f):
                var mmi = (MINMAXINFO*)lParam;
                if (_minLogicalWidth > 0f)
                {
                    mmi->ptMinTrackSize.X = Math.Max(1, (int)MathF.Round(_minLogicalWidth * ScaleFactor));
                }
                if (_minLogicalHeight > 0f)
                {
                    mmi->ptMinTrackSize.Y = Math.Max(1, (int)MathF.Round(_minLogicalHeight * ScaleFactor));
                }
                return 0;

            case WM_NCHITTEST when ChromeMode == WindowChromeMode.Borderless:
                var (screenX, screenY) = Win32InputDecoder.DecodeSignedPoint(lParam);
                var hitPt = new POINT { X = screenX, Y = screenY };
                _ = ScreenToClient(hwnd, &hitPt);
                var invHitScale = 1f / MathF.Max(0.5f, ScaleFactor);
                var htResult = EvaluateBorderlessHitTest(
                    hitPt.X * invHitScale,
                    hitPt.Y * invHitScale,
                    LogicalWidth,
                    LogicalHeight,
                    isMaximized: WindowState == WindowVisualState.Maximized || IsZoomed(hwnd) != 0,
                    _resizeBorderThickness,
                    _resizeCornerThickness,
                    MaximizeButtonRectProvider?.Invoke());
                var isMaxHover = htResult == HTMAXBUTTON;
                UpdateMaximizeNcHover(isMaxHover);
                if (isMaxHover && !_isTrackingNcMouseLeave)
                {
                    var tme = new TRACKMOUSEEVENT
                    {
                        cbSize = (uint)sizeof(TRACKMOUSEEVENT),
                        dwFlags = TME_NONCLIENT | TME_LEAVE,
                        hwndTrack = hwnd,
                        dwHoverTime = 0
                    };
                    if (TrackMouseEvent(&tme) != 0)
                    {
                        _isTrackingNcMouseLeave = true;
                    }
                }
                return (nint)htResult;

            case WM_NCMOUSELEAVE when ChromeMode == WindowChromeMode.Borderless:
                _isTrackingNcMouseLeave = false;
                _isMaximizeNcPressed = false;
                UpdateMaximizeNcHover(false);
                break;

            case WM_NCLBUTTONDOWN:
                if (ChromeMode == WindowChromeMode.Borderless && wParam == HTMAXBUTTON)
                {
                    _isMaximizeNcPressed = true;
                    return 0;
                }
                if (IsModalNonClientHitTest(wParam))
                {
                    EnterModalHeartbeat();
                    try
                    {
                        return DefWindowProcW(hwnd, msg, wParam, lParam);
                    }
                    finally
                    {
                        ExitModalHeartbeat();
                    }
                }
                break;

            case WM_NCLBUTTONUP when ChromeMode == WindowChromeMode.Borderless && wParam == HTMAXBUTTON:
                var wasPressedOnMax = _isMaximizeNcPressed;
                _isMaximizeNcPressed = false;
                UpdateMaximizeNcHover(false);
                if (wasPressedOnMax)
                {
                    ToggleMaximize();
                }
                return 0;

            case WM_NCRBUTTONDOWN:
                if (wParam is HTCAPTION or HTSYSMENU)
                {
                    EnterModalHeartbeat();
                    try
                    {
                        return DefWindowProcW(hwnd, msg, wParam, lParam);
                    }
                    finally
                    {
                        ExitModalHeartbeat();
                    }
                }
                break;

            case WM_ENTERMENULOOP:
                EnterModalHeartbeat();
                return 0;

            case WM_EXITMENULOOP:
                ExitModalHeartbeat();
                InvokeModalTick();
                return 0;

            case WM_ENTERSIZEMOVE:
                IsInSizeMoveModalLoop = true;
                LiveResizeStateChanged?.Invoke(true);
                EnterModalHeartbeat();
                if (!_sizeMoveTimerActive)
                {
                    _sizeMoveTimerActive = SetTimer(hwnd, SizeMoveTimerId, 8, 0) != 0;
                }
                return 0;

            case WM_EXITSIZEMOVE:
                if (_sizeMoveTimerActive)
                {
                    _ = KillTimer(hwnd, SizeMoveTimerId);
                    _sizeMoveTimerActive = false;
                }
                IsInSizeMoveModalLoop = false;
                ExitModalHeartbeat();
                if (CompositionSurface is not null
                    && !IsMinimized
                    && PhysicalWidth > 0
                    && PhysicalHeight > 0
                    && CompositionSurface.UpdateHostSize(PhysicalWidth, PhysicalHeight, allowShrink: true))
                {
                    Resized?.Invoke(PhysicalWidth, PhysicalHeight, ScaleFactor);
                }
                LiveResizeStateChanged?.Invoke(false);
                InvokeModalTick();
                return 0;

            case WM_TIMER:
                if (wParam == SizeMoveTimerId && IsInModalLoop)
                {
                    InvokeThrottledModalTick();
                    return 0;
                }
                break;

            case WM_APP_MODAL_TICK:
                if (IsInModalLoop)
                {
                    InvokeThrottledModalTick();
                }
                return 0;

            case WM_APP_WAKE:
                return 0;

            case WM_APP_UIA_DISPATCH:
                if (lParam != 0 && _pendingUiDispatches.TryRemove(lParam, out var dispatchState))
                {
                    if (IsClosing || Volatile.Read(ref _destroyingNotified) != 0)
                    {
                        return 0;
                    }
                    var dispatchResult = dispatchState.Action();
                    Volatile.Write(ref dispatchState.Executed, true);
                    return dispatchResult;
                }
                return 0;

            case WM_GETOBJECT:
                var getObjectHandler = GetObjectHandler;
                if (getObjectHandler is not null)
                {
                    var objectResult = getObjectHandler(hwnd, wParam, lParam);
                    if (objectResult.HasValue)
                    {
                        return objectResult.Value;
                    }
                }
                break;

            case Win32DropTargetDecoder.WmDropFiles:
                if (OperatingSystem.IsWindows())
                {
                    DropTarget?.HandleWmDropFiles(unchecked((nint)wParam));
                }
                return 0;

            case WM_DISPLAYCHANGE:
                InvalidateCachedRefreshRate();
                break;

            case WM_MOVE:
                InvalidateCachedRefreshRate();
                if (IsInSizeMoveModalLoop && !IsMinimized)
                {
                    var moveNow = Stopwatch.GetTimestamp();
                    var minMoveTicks = Stopwatch.Frequency / 120L;
                    if (moveNow - _lastModalResizeTickTimestamp >= minMoveTicks)
                    {
                        _lastModalResizeTickTimestamp = moveNow;
                        InvokeModalTick();
                    }
                }
                return 0;

            case WM_SIZE:
                InvalidateCachedRefreshRate();
                var w = (int)(lParam & 0xFFFF);
                var h = (int)((lParam >> 16) & 0xFFFF);
                if (wParam == SIZE_MINIMIZED || w == 0 || h == 0)
                {
                    var changed = !IsMinimized || PhysicalWidth != 0 || PhysicalHeight != 0;
                    IsMinimized = true;
                    UpdateWindowState(WindowVisualState.Minimized);
                    PhysicalWidth = 0;
                    PhysicalHeight = 0;
                    _ = CompositionSurface?.UpdateHostSize(0, 0, allowShrink: false);
                    if (changed)
                    {
                        MinimizedStateChanged?.Invoke(true);
                        Resized?.Invoke(0, 0, ScaleFactor);
                    }
                }
                else
                {
                    var wasMinimized = IsMinimized;
                    IsMinimized = false;
                    var nextState = (wParam == SIZE_MAXIMIZED || IsZoomed(hwnd) != 0)
                        ? WindowVisualState.Maximized
                        : WindowVisualState.Normal;
                    UpdateWindowState(nextState);
                    ApplyWin11CornerPreference();
                    if (wasMinimized || w != PhysicalWidth || h != PhysicalHeight)
                    {
                        PhysicalWidth = w;
                        PhysicalHeight = h;
                        _ = CompositionSurface?.UpdateHostSize(PhysicalWidth, PhysicalHeight, allowShrink: !IsInSizeMoveModalLoop);
                        if (wasMinimized)
                        {
                            MinimizedStateChanged?.Invoke(false);
                        }
                        Resized?.Invoke(PhysicalWidth, PhysicalHeight, ScaleFactor);
                        if (IsInSizeMoveModalLoop)
                        {
                            var now = Stopwatch.GetTimestamp();
                            var minTicks = Stopwatch.Frequency / 120L;
                            if (now - _lastModalResizeTickTimestamp >= minTicks)
                            {
                                _lastModalResizeTickTimestamp = now;
                                InvokeModalTick();
                            }
                        }
                    }
                }
                return 0;

            case WM_DPICHANGED:
                InvalidateCachedRefreshRate();
                var newDpi = (uint)(wParam & 0xFFFF);
                if (newDpi > 0)
                {
                    var newScale = newDpi / 96f;
                    var prevW = PhysicalWidth;
                    var prevH = PhysicalHeight;
                    ScaleFactor = newScale;

                    if (lParam != 0)
                    {
                        var suggested = (RECT*)lParam;
                        var sw = Math.Max(1, suggested->Right - suggested->Left);
                        var sh = Math.Max(1, suggested->Bottom - suggested->Top);
                        // SetWindowPos synchronously triggers WM_SIZE when the client area dimensions change.
                        _ = SetWindowPos(Hwnd, 0, suggested->Left, suggested->Top, sw, sh, SWP_NOZORDER | SWP_NOACTIVATE);
                    }

                    DpiChanged?.Invoke(ScaleFactor);
                    if (PhysicalWidth == prevW && PhysicalHeight == prevH)
                    {
                        Resized?.Invoke(PhysicalWidth, PhysicalHeight, ScaleFactor);
                        if (IsInSizeMoveModalLoop)
                        {
                            var now = Stopwatch.GetTimestamp();
                            var minTicks = Stopwatch.Frequency / 120L;
                            if (now - _lastModalResizeTickTimestamp >= minTicks)
                            {
                                _lastModalResizeTickTimestamp = now;
                                InvokeModalTick();
                            }
                        }
                    }
                }
                return 0;

            case WM_SETCURSOR:
                if (Win32InputDecoder.IsClientAreaHitTest(lParam))
                {
                    var kind = CursorResolver?.Invoke() ?? _cursor;
                    var handle = GetSystemCursorHandle(kind);
                    if (handle != 0)
                    {
                        _ = SetCursorNative(handle);
                        return 1;
                    }
                }
                break;

            case WM_MOUSEMOVE:
            case WM_LBUTTONDOWN:
            case WM_LBUTTONUP:
            case WM_LBUTTONDBLCLK:
                if (Win32InputDecoder.TryDecodePointerMessage(msg, lParam, ScaleFactor, out var ptrKind, out var lx, out var ly))
                {
                    switch (ptrKind)
                    {
                        case Win32PointerMessageKind.Move:
                            if (!_isTrackingClientMouseLeave)
                            {
                                var tme = new TRACKMOUSEEVENT
                                {
                                    cbSize = (uint)sizeof(TRACKMOUSEEVENT),
                                    dwFlags = TME_LEAVE,
                                    hwndTrack = hwnd,
                                    dwHoverTime = 0
                                };
                                if (TrackMouseEvent(&tme) != 0)
                                {
                                    _isTrackingClientMouseLeave = true;
                                }
                            }
                            PointerMoved?.Invoke(lx, ly);
                            break;
                        case Win32PointerMessageKind.LeftDown:
                            PointerDown?.Invoke(lx, ly);
                            break;
                        case Win32PointerMessageKind.LeftUp:
                            PointerUp?.Invoke(lx, ly);
                            break;
                        case Win32PointerMessageKind.LeftDoubleClick:
                            // Win32 replaces the second WM_LBUTTONDOWN with WM_LBUTTONDBLCLK; preserve press/release pairing before raising double-click.
                            PointerDown?.Invoke(lx, ly);
                            PointerDoubleClick?.Invoke(lx, ly);
                            break;
                    }
                }
                return 0;

            case WM_RBUTTONDOWN:
            case WM_RBUTTONUP:
            case WM_RBUTTONDBLCLK:
            case WM_MBUTTONDOWN:
            case WM_MBUTTONUP:
            case WM_MBUTTONDBLCLK:
                var (auxX, auxY) = Win32InputDecoder.DecodeLogicalPoint(lParam, ScaleFactor);
                var auxBtn = msg is WM_RBUTTONDOWN or WM_RBUTTONUP or WM_RBUTTONDBLCLK ? 2 : 1;
                var auxMods = ReadCurrentKeyModifiers();
                if (msg is WM_RBUTTONDOWN or WM_MBUTTONDOWN)
                {
                    PointerButtonDown?.Invoke(new DesktopPointerEvent(auxX, auxY, auxBtn, auxMods, ClickCount: 1));
                }
                else if (msg is WM_RBUTTONUP or WM_MBUTTONUP)
                {
                    PointerButtonUp?.Invoke(new DesktopPointerEvent(auxX, auxY, auxBtn, auxMods, ClickCount: 1));
                }
                else
                {
                    PointerButtonDown?.Invoke(new DesktopPointerEvent(auxX, auxY, auxBtn, auxMods, ClickCount: 2));
                    PointerButtonDoubleClick?.Invoke(new DesktopPointerEvent(auxX, auxY, auxBtn, auxMods, ClickCount: 2));
                }
                return 0;

            case WM_MOUSELEAVE:
                _isTrackingClientMouseLeave = false;
                PointerExited?.Invoke();
                return 0;

            case WM_CAPTURECHANGED:
                PointerCaptureLost?.Invoke();
                return 0;

            case WM_MOUSEWHEEL:
            case WM_MOUSEHWHEEL:
                HandleMouseWheel(wParam, lParam, isHorizontal: msg == WM_MOUSEHWHEEL);
                return 0;

            case WM_KEYDOWN:
            case WM_SYSKEYDOWN:
                var vk = (DesktopKey)(ushort)(wParam & 0xFFFF);
                if (msg == WM_KEYDOWN)
                {
                    KeyDown?.Invoke(vk);
                }
                if (Win32InputDecoder.TryDecodeVirtualKey(wParam, out var virtualKey))
                {
                    VirtualKeyDown?.Invoke(virtualKey, ReadCurrentKeyModifiers());
                }
                if (msg == WM_SYSKEYDOWN)
                {
                    break;
                }
                return 0;

            case WM_KEYUP:
            case WM_SYSKEYUP:
                if (Win32InputDecoder.TryDecodeVirtualKey(wParam, out var upVirtualKey))
                {
                    VirtualKeyUp?.Invoke(upVirtualKey, ReadCurrentKeyModifiers());
                }
                if (msg == WM_SYSKEYUP)
                {
                    break;
                }
                return 0;

            case WM_CHAR:
                var rawChar = unchecked((char)(wParam & 0xFFFF));
                CharReceived?.Invoke(rawChar);
                if (Win32InputDecoder.TryDecodeWmChar(wParam, ref _pendingHighSurrogate, out var text) && text is not null)
                {
                    TextInput?.Invoke(text);
                }
                return 0;

            case WM_IME_SETCONTEXT:
                var filteredSetContext = Win32ImeDecoder.FilterSetContextLParam(lParam, HasInlinePreeditRenderer);
                return DefWindowProcW(hwnd, msg, wParam, filteredSetContext);

            case WM_IME_STARTCOMPOSITION:
                var suppressStartUi = HasInlinePreeditRenderer;
                if (_hasImeCaretRect)
                {
                    _ = UpdateImeWindowPosition(_lastImeCaretRect);
                }
                ImeCompositionStarted?.Invoke();
                if (suppressStartUi)
                {
                    return 0;
                }
                break;

            case WM_IME_COMPOSITION:
                if (HandleImeComposition(hwnd, wParam, lParam, out var imeResult))
                {
                    return imeResult;
                }
                break;

            case WM_IME_ENDCOMPOSITION:
                var suppressEndUi = HasInlinePreeditRenderer;
                ImeCompositionEnded?.Invoke();
                if (suppressEndUi)
                {
                    return 0;
                }
                break;

            case WM_CLOSE:
                if (!_closeConfirmed)
                {
                    var closeArgs = new WindowClosingEventArgs(WindowCloseReason.User);
                    Closing?.Invoke(closeArgs);
                    if (closeArgs.Cancel)
                    {
                        return 0;
                    }
                }
                _closeConfirmed = true;
                IsClosing = true;
                StopModalHeartbeat();
                EnableModalOwnerOnce();
                NotifyDestroyingOnce();
                // Failure leaves the window alive but IsClosing already ends the frame loop.
                _ = DestroyWindow(hwnd);
                return 0;

            case WM_DESTROY:
                IsClosing = true;
                StopModalHeartbeat();
                EnableModalOwnerOnce();
                NotifyDestroyingOnce();
                DropTarget?.Dispose();
                DropTarget = null;
                CompositionSurface?.Dispose();
                CompositionSurface = null;
                _ = _windows.TryUnregister(hwnd);
                Hwnd = 0;
                SetActiveState(false);
                // Only quit the thread message loop when the last registered window has been destroyed.
                if (_windows.Count == 0)
                {
                    PostQuitMessage(0);
                }
                return 0;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    /// <summary>True only when an inline preedit renderer (<see cref="ImeCompositionUpdated"/>) is attached.</summary>
    private bool HasInlinePreeditRenderer => ImeCompositionUpdated is not null;

    private bool HandleImeComposition(nint hwnd, nuint wParam, nint lParam, out nint result)
    {
        result = 0;
        var flags = Win32ImeDecoder.ClassifyCompositionFlags(lParam);

        // Snapshot listeners BEFORE reading/invoking so delivery accounting cannot drift if callbacks unsubscribe.
        var commitHandler = ImeCompositionCommitted;
        var updateHandler = ImeCompositionUpdated;
        var cancelHandler = ImeCompositionCanceled;
        var hasInlinePreedit = updateHandler is not null;

        string? committedText = null;
        string? preeditText = null;
        var preeditCursor = 0;
        var hasPreeditPayload = false;

        if (!flags.IsCancelOrClear
            && (flags.HasResultString || flags.HasCompositionString || flags.HasCursorPosition))
        {
            var himc = ImmGetContext(hwnd);
            if (himc != 0)
            {
                try
                {
                    // Process GCS_RESULTSTR before GCS_COMPSTR/GCS_CURSORPOS for multi-clause commit+continue messages.
                    if (flags.HasResultString && commitHandler is not null)
                    {
                        committedText = ReadImmCompositionString(himc, Win32ImeDecoder.GcsResultStr);
                    }

                    if ((flags.HasCompositionString || flags.HasCursorPosition) && updateHandler is not null)
                    {
                        preeditText = ReadImmCompositionString(himc, Win32ImeDecoder.GcsCompStr);
                        if (preeditText is not null)
                        {
                            var rawCursor = ImmGetCompositionStringW(himc, Win32ImeDecoder.GcsCursorPos, null, 0);
                            preeditCursor = Win32ImeDecoder.DecodeCompositionCursor(rawCursor, preeditText.Length);
                            hasPreeditPayload = true;
                        }
                    }
                }
                finally
                {
                    // Always release HIMC before invoking managed callbacks so callbacks can safely update caret coordinates.
                    _ = ImmReleaseContext(hwnd, himc);
                }
            }
        }

        var deliveredResult = false;
        var deliveredComposition = false;
        var deliveredCancel = false;

        if (flags.IsCancelOrClear)
        {
            if (cancelHandler is not null)
            {
                cancelHandler();
                deliveredCancel = true;
            }
        }
        else
        {
            if (commitHandler is not null && committedText is not null)
            {
                if (committedText.Length > 0)
                {
                    commitHandler(committedText);
                }
                deliveredResult = true;
            }

            if (updateHandler is not null && hasPreeditPayload && preeditText is not null)
            {
                updateHandler(new ImeCompositionUpdate(preeditText, preeditCursor));
                deliveredComposition = true;
            }
        }

        Win32ImeDecoder.ComputeCompositionForwardFlags(
            lParam,
            hasInlinePreedit,
            deliveredResult,
            deliveredComposition,
            deliveredCancel,
            out var shouldForward,
            out var forwardLParam);

        if (!shouldForward)
        {
            result = 0;
            return true;
        }

        if (forwardLParam == lParam)
        {
            return false;
        }

        result = DefWindowProcW(hwnd, WM_IME_COMPOSITION, wParam, forwardLParam);
        return true;
    }

    private static string? ReadImmCompositionString(nint himc, uint index)
    {
        var byteLen = ImmGetCompositionStringW(himc, index, null, 0);
        if (byteLen is < 0 or > Win32ImeDecoder.MaxImeStringBytes)
        {
            return null;
        }
        if (byteLen == 0)
        {
            return string.Empty;
        }

        if (byteLen <= 512)
        {
            Span<byte> stackBuf = stackalloc byte[byteLen];
            fixed (byte* pBuf = stackBuf)
            {
                var actualBytes = ImmGetCompositionStringW(himc, index, pBuf, (uint)byteLen);
                if (actualBytes < 0 || actualBytes > byteLen)
                {
                    return null;
                }
                return Win32ImeDecoder.DecodeCompositionString(stackBuf[..actualBytes]);
            }
        }

        var rented = ArrayPool<byte>.Shared.Rent(byteLen);
        try
        {
            fixed (byte* pBuf = rented)
            {
                var actualBytes = ImmGetCompositionStringW(himc, index, pBuf, (uint)byteLen);
                if (actualBytes < 0 || actualBytes > byteLen)
                {
                    return null;
                }
                return Win32ImeDecoder.DecodeCompositionString(rented.AsSpan(0, actualBytes));
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private void HandleMouseWheel(nuint wParam, nint lParam, bool isHorizontal)
    {
        // WM_MOUSEWHEEL / WM_MOUSEHWHEEL carry screen coordinates in lParam; convert to client space before DPI scaling.
        var (sx, sy) = Win32InputDecoder.DecodeSignedPoint(lParam);
        var pt = new POINT { X = sx, Y = sy };
        _ = ScreenToClient(Hwnd, &pt);

        var invScale = 1f / MathF.Max(0.5f, ScaleFactor);
        var lx = pt.X * invScale;
        var ly = pt.Y * invScale;
        var (rawDelta, notches) = Win32InputDecoder.DecodeWheelDelta(wParam);
        var evt = isHorizontal
            ? new MouseWheelEvent(lx, ly, DeltaX: notches, DeltaY: 0f, rawDelta, IsHorizontal: true)
            : new MouseWheelEvent(lx, ly, DeltaX: 0f, DeltaY: notches, rawDelta, IsHorizontal: false);
        MouseWheel?.Invoke(evt);
    }

    private static nint GetSystemCursorHandle(CursorKind kind)
    {
        return _systemCursors.GetOrAdd(kind, static k =>
        {
            var resId = Win32InputDecoder.MapCursorResourceId(k);
            return LoadCursorW(0, resId);
        });
    }

    private static void EnsureWindowClassRegistered(nint hInstance, string className)
    {
        if (Volatile.Read(ref _registeredClassAtom) != 0) return;

        lock (_classRegistrationLock)
        {
            if (_registeredClassAtom != 0) return;

            fixed (char* pClass = className)
            {
                _registeredBackgroundBrush = CreateSolidBrush(0x00141414u);
                var wc = new WNDCLASSEXW
                {
                    cbSize = (uint)sizeof(WNDCLASSEXW),
                    style = Win32InputDecoder.DefaultWindowClassStyle,
                    lpfnWndProc = &StaticWndProc,
                    hInstance = hInstance,
                    hCursor = LoadCursorW(0, (nint)IDC_ARROW),
                    hbrBackground = _registeredBackgroundBrush,
                    lpszClassName = pClass
                };
                var atom = RegisterClassExW(&wc);
                if (atom == 0)
                    throw new InvalidOperationException($"RegisterClassExW failed with error {Marshal.GetLastPInvokeError()}.");
                Volatile.Write(ref _registeredClassAtom, atom);
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint StaticWndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        if (_windows.TryGet(hwnd, out var window) && window is not null)
        {
            try
            {
                return window.HandleMessage(hwnd, msg, wParam, lParam);
            }
            catch (Exception ex)
            {
                // Never allow managed exceptions to cross an [UnmanagedCallersOnly] reverse P/Invoke boundary in Native AOT.
                window._callbackExceptions.Capture(ex);
                return 0;
            }
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    internal void EnableModalOwnerOnce()
    {
        if (_isModal && _ownerHwnd != 0 && Interlocked.Exchange(ref _ownerRestored, 1) == 0)
        {
            _ = EnableWindow(_ownerHwnd, 1);
            if (!SuppressDefaultModalOwnerActivation && GetActiveWindow() == Hwnd)
            {
                _ = SetActiveWindow(_ownerHwnd);
            }
        }
    }

    private void NotifyDestroyingOnce()
    {
        if (Interlocked.Exchange(ref _destroyingNotified, 1) == 0)
        {
            _pendingUiDispatches.Clear();
            Destroying?.Invoke();
        }
    }

    internal void RaiseExternalDragDrop(ExternalDragEventArgs args)
        => ExternalDragDrop?.Invoke(args);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopModalHeartbeat();
        if (_highResWaitableTimer != 0)
        {
            _ = CloseHandle(_highResWaitableTimer);
            _highResWaitableTimer = 0;
        }
        if (Hwnd != 0)
        {
            if (_sizeMoveTimerActive)
            {
                _ = KillTimer(Hwnd, SizeMoveTimerId);
                _sizeMoveTimerActive = false;
            }
            IsInSizeMoveModalLoop = false;
            IsClosing = true;
            EnableModalOwnerOnce();
            NotifyDestroyingOnce();
            DropTarget?.Dispose();
            DropTarget = null;
            CompositionSurface?.Dispose();
            CompositionSurface = null;
            _ = _windows.TryUnregister(Hwnd);
            // Best effort during teardown; the OS reclaims the window when the owning thread exits.
            _ = DestroyWindow(Hwnd);
            Hwnd = 0;
            SetActiveState(false);
        }
        else
        {
            DropTarget?.Dispose();
            DropTarget = null;
            CompositionSurface?.Dispose();
            CompositionSurface = null;
            SetActiveState(false);
        }
        if (_modalHeartbeatThread is { } hbThread && hbThread.ManagedThreadId != Environment.CurrentManagedThreadId)
        {
            _ = hbThread.Join(200);
            _modalHeartbeatThread = null;
        }
        _modalActiveEvent?.Dispose();
        _modalActiveEvent = null;
    }

    private sealed class UiDispatchState(Func<int> action)
    {
        public Func<int> Action { get; } = action;
        public bool Executed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFOEXW
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        public fixed char szDevice[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVMODEW
    {
        public fixed char dmDeviceName[32];
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        public fixed char dmFormName[32];
        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }

    private const int ENUM_CURRENT_SETTINGS = -1;

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public nint hwnd;
        public uint message;
        public nuint wParam;
        public nint lParam;
        public uint time;
        public POINT pt;
        public uint lPrivate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public char* lpszMenuName;
        public char* lpszClassName;
        public nint hIconSm;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint GetModuleHandleW(char* lpModuleName);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial ushort RegisterClassExW(WNDCLASSEXW* lpwcx);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint CreateWindowExW(
        uint dwExStyle, char* lpClassName, char* lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight, nint hWndParent, nint hMenu, nint hInstance, nint lpParam);

    private static KeyModifiers ReadCurrentKeyModifiers()
    {
        if (!OperatingSystem.IsWindows())
        {
            return KeyModifiers.None;
        }

        return Win32InputDecoder.DecodeKeyModifiers(
            ctrlDown: (GetKeyState(VK_CONTROL) & 0x8000) != 0,
            shiftDown: (GetKeyState(VK_SHIFT) & 0x8000) != 0,
            altDown: (GetKeyState(VK_MENU) & 0x8000) != 0,
            metaDown: ((GetKeyState(VK_LWIN) | GetKeyState(VK_RWIN)) & 0x8000) != 0);
    }

    [LibraryImport("user32.dll")]
    private static partial short GetKeyState(int nVirtKey);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll")]
    private static partial int SetProcessWorkingSetSizeEx(nint hProcess, nint dwMinimumWorkingSetSize, nint dwMaximumWorkingSetSize, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int ShowWindow(nint hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    private static partial int UpdateWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int DestroyWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int PostMessageW(nint hWnd, uint msg, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial nint SendMessageW(nint hWnd, uint msg, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial nint SendMessageTimeoutW(
        nint hWnd,
        uint msg,
        nuint wParam,
        nint lParam,
        uint fuFlags,
        uint uTimeout,
        nint* lpdwResult);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowRect(nint hWnd, RECT* lpRect);

    [LibraryImport("user32.dll")]
    private static partial void PostQuitMessage(int nExitCode);

    [LibraryImport("user32.dll")]
    private static partial int PeekMessageW(MSG* lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    [LibraryImport("user32.dll")]
    private static partial uint MsgWaitForMultipleObjectsEx(uint nCount, nint* pHandles, uint dwMilliseconds, uint dwWakeMask, uint dwFlags);

    [LibraryImport("user32.dll")]
    private static partial int TranslateMessage(MSG* lpMsg);

    [LibraryImport("user32.dll")]
    private static partial nint DispatchMessageW(MSG* lpMsg);

    [LibraryImport("user32.dll")]
    private static partial nint DefWindowProcW(nint hWnd, uint msg, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial nint LoadCursorW(nint hInstance, nint lpCursorName);

    [LibraryImport("user32.dll", EntryPoint = "SetCursor")]
    private static partial nint SetCursorNative(nint hCursor);

    [LibraryImport("user32.dll")]
    private static partial nint SetCapture(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseCapture();

    [LibraryImport("user32.dll")]
    private static partial int IsZoomed(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint hWnd, uint dwFlags);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromRect(RECT* lprc, uint dwFlags);

    [LibraryImport("user32.dll")]
    private static partial int GetCursorPos(POINT* lpPoint);

    [LibraryImport("user32.dll")]
    private static partial int TrackMouseEvent(TRACKMOUSEEVENT* lpEventTrack);

    [LibraryImport("shell32.dll")]
    private static partial nuint SHAppBarMessage(uint dwMessage, APPBARDATA* pData);

    private const uint TME_LEAVE = 0x00000002;
    private const uint TME_NONCLIENT = 0x00000010;
    private const uint ABM_GETSTATE = 0x00000004;
    private const uint ABM_GETTASKBARPOS = 0x00000005;
    private const uint ABS_AUTOHIDE = 0x00000001;
    private const uint ABE_LEFT = 0;
    private const uint ABE_TOP = 1;
    private const uint ABE_RIGHT = 2;
    private const uint ABE_BOTTOM = 3;

    private static void AdjustMaximizedRectForAutoHideTaskbar(ref RECT work)
    {
        var abd = new APPBARDATA { cbSize = (uint)sizeof(APPBARDATA) };
        var state = SHAppBarMessage(ABM_GETSTATE, &abd);
        if ((state & ABS_AUTOHIDE) == 0) return;

        var posData = new APPBARDATA { cbSize = (uint)sizeof(APPBARDATA) };
        if (SHAppBarMessage(ABM_GETTASKBARPOS, &posData) == 0)
        {
            work.Bottom -= 2;
            return;
        }

        switch (posData.uEdge)
        {
            case ABE_LEFT: work.Left += 2; break;
            case ABE_TOP: work.Top += 2; break;
            case ABE_RIGHT: work.Right -= 2; break;
            default: work.Bottom -= 2; break;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TRACKMOUSEEVENT
    {
        public uint cbSize;
        public uint dwFlags;
        public nint hwndTrack;
        public uint dwHoverTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public uint cbSize;
        public nint hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public nint lParam;
    }

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromPoint(POINT pt, uint dwFlags);

    [LibraryImport("user32.dll")]
    private static partial int GetMonitorInfoW(nint hMonitor, MONITORINFO* lpmi);

    [LibraryImport("user32.dll")]
    private static partial int EnumDisplaySettingsW(char* lpszDeviceName, int iModeNum, DEVMODEW* lpDevMode);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, int dwAttribute, int* pvAttribute, int cbAttribute);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(nint hwnd, int dwAttribute, void* pvAttribute, int cbAttribute);

    [LibraryImport("user32.dll")]
    private static partial int IsWindowVisible(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int IsIconic(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint hWnd, uint uCmd);

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint hWnd, uint gaFlags);

    [LibraryImport("user32.dll")]
    private static partial int EnumDisplayMonitors(
        nint hdc,
        RECT* lprcClip,
        delegate* unmanaged[Stdcall]<nint, nint, RECT*, nint, int> lpfnEnum,
        nint dwData);

    [LibraryImport("imm32.dll")]
    private static partial nint ImmGetContext(nint hWnd);

    [LibraryImport("imm32.dll")]
    private static partial int ImmReleaseContext(nint hWnd, nint hIMC);

    [LibraryImport("imm32.dll")]
    private static partial int ImmGetCompositionStringW(nint hIMC, uint dwIndex, void* lpBuf, uint dwBufLen);

    [LibraryImport("imm32.dll")]
    private static partial int ImmSetCompositionWindow(nint hIMC, Win32CompositionForm* lpCompForm);

    [LibraryImport("imm32.dll")]
    private static partial int ImmSetCandidateWindow(nint hIMC, Win32CandidateForm* lpCandidate);

    [LibraryImport("imm32.dll")]
    private static partial int ImmNotifyIME(nint hIMC, uint dwAction, uint dwIndex, uint dwValue);

    [LibraryImport("user32.dll")]
    private static partial int ScreenToClient(nint hWnd, POINT* lpPoint);

    [LibraryImport("user32.dll")]
    private static partial int GetClientRect(nint hWnd, RECT* lpRect);

    [LibraryImport("user32.dll")]
    private static partial int AdjustWindowRectEx(RECT* lpRect, uint dwStyle, int bMenu, uint dwExStyle);

    [LibraryImport("user32.dll")]
    private static partial int AdjustWindowRectExForDpi(RECT* lpRect, uint dwStyle, int bMenu, uint dwExStyle, uint dpi);

    [LibraryImport("user32.dll")]
    private static partial int ValidateRect(nint hWnd, RECT* lpRect);

    [LibraryImport("user32.dll")]
    private static partial int EnableWindow(nint hWnd, int bEnable);

    [LibraryImport("user32.dll")]
    private static partial nint SetActiveWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial nint GetActiveWindow();

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial int SetWindowTextW(nint hWnd, char* lpString);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowLongW(nint hWnd, int nIndex);

    [LibraryImport("user32.dll")]
    private static partial int SetWindowLongW(nint hWnd, int nIndex, int dwNewLong);

    [LibraryImport("user32.dll")]
    private static partial int SetLayeredWindowAttributes(nint hWnd, uint crKey, byte bAlpha, uint dwFlags);

    [LibraryImport("user32.dll")]
    private static partial int GetLayeredWindowAttributes(nint hWnd, uint* pcrKey, byte* pbAlpha, uint* pdwFlags);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForSystem();

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial int SetProcessDpiAwarenessContext(nint value);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmFlush();

    [LibraryImport("user32.dll")]
    private static partial nuint SetTimer(nint hWnd, nuint nIDEvent, uint uElapse, nint lpTimerFunc);

    [LibraryImport("user32.dll")]
    private static partial int KillTimer(nint hWnd, nuint uIDEvent);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint CreateWaitableTimerExW(void* lpTimerAttributes, char* lpTimerName, uint dwFlags, uint dwDesiredAccess);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int SetWaitableTimer(nint hTimer, long* lpDueTime, int lPeriod, nint pfnCompletionRoutine, nint lpArgToCompletionRoutine, int fResume);

    [LibraryImport("kernel32.dll")]
    private static partial uint WaitForSingleObject(nint hHandle, uint dwMilliseconds);

    [LibraryImport("kernel32.dll")]
    private static partial int CloseHandle(nint hObject);

    [LibraryImport("user32.dll")]
    private static partial int ClientToScreen(nint hWnd, POINT* lpPoint);

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint hWnd, nint hDC);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateSolidBrush(uint colorRef);

    [LibraryImport("user32.dll")]
    private static partial int FillRect(nint hDC, RECT* lprc, nint hbr);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint hdc, nint h);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteObject(nint ho);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateDIBSection(nint hdc, BITMAPINFOHEADER* pbmi, uint usage, void** ppvBits, nint hSection, uint offset);

    [LibraryImport("gdi32.dll")]
    private static partial int BitBlt(nint hdc, int x, int y, int cx, int cy, nint hdcSrc, int x1, int y1, uint rop);

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }
}

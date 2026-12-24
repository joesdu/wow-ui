using System.Runtime.InteropServices;
using System.Text;
using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.Linux;

/// <summary>
/// Pure native, zero-external-dependency Linux X11/Xlib window host (<c>libX11.so.6</c>)
/// using <see cref="LibraryImportAttribute"/> (Native AOT safe).
/// </summary>
public sealed unsafe partial class LinuxX11Window : INativeDesktopWindow
{
    private const string LibX11 = "libX11.so.6";
    private const string LibC = "libc";
    private const short PollIn = 0x0001;

    // X11 Event Masks (<X11/X.h>)
    private const nint KeyPressMask = 1 << 0;
    private const nint ButtonPressMask = 1 << 2;
    private const nint ButtonReleaseMask = 1 << 3;
    private const nint PointerMotionMask = 1 << 6;
    private const nint ExposureMask = 1 << 15;
    private const nint StructureNotifyMask = 1 << 17;
    private const nint FocusChangeMask = 1 << 21;
    private const nint DefaultEventMask =
        KeyPressMask | ButtonPressMask | ButtonReleaseMask | PointerMotionMask |
        ExposureMask | StructureNotifyMask | FocusChangeMask;

    // X11 Event Types (<X11/X.h>)
    private const int KeyPressEventType = 2;
    private const int ButtonPressEventType = 4;
    private const int ButtonReleaseEventType = 5;
    private const int MotionNotifyEventType = 6;
    private const int FocusInEventType = 9;
    private const int FocusOutEventType = 10;
    private const int ExposeEventType = 12;
    private const int UnmapNotifyEventType = 18;
    private const int MapNotifyEventType = 19;
    private const int ConfigureNotifyEventType = 22;
    private const int ClientMessageEventType = 33;

    private const uint DoubleClickThresholdMs = 450u;
    private static int s_xlibThreadsInitialized;
    private static readonly Lock s_liveWindowsLock = new();
    private static readonly HashSet<nuint> s_liveWindows = [];

    private readonly WindowChromeMode _chromeMode;
    private readonly bool _activateOnShow;
    private readonly int _screen;
    private readonly nuint _wmProtocolsAtom;
    private readonly nuint _wmDeleteWindowAtom;
    private readonly nuint _netWmStateAtom;
    private readonly nuint _netWmStateMaxHAtom;
    private readonly nuint _netWmStateMaxVAtom;
    private readonly nuint _netWmMoveResizeAtom;
    private readonly nuint _netWmWindowOpacityAtom;
    private readonly nuint _netWmCmAtom;
    private readonly nuint _netActiveWindowAtom;
    private readonly nuint _xdndAwareAtom;
    private readonly nuint _xdndEnterAtom;
    private readonly nuint _xdndPositionAtom;
    private readonly nuint _xdndStatusAtom;
    private readonly nuint _xdndLeaveAtom;
    private readonly nuint _xdndDropAtom;
    private readonly nuint _xdndFinishedAtom;
    private readonly nuint _xdndActionCopyAtom;
    private readonly nuint _xdndActionMoveAtom;
    private readonly nuint _xdndActionLinkAtom;
    private nuint _xdndSourceWindow;
    private float _xdndLogicalX;
    private float _xdndLogicalY;
    private WindowVisualState _windowState = WindowVisualState.Normal;
    private float _windowOpacity = 1f;
    private int _lastRootPointerX;
    private int _lastRootPointerY;
    private readonly int _wakeReadFd = -1;
    private readonly int _wakeWriteFd = -1;
    private nint _display;
    private nuint _window;
    private nuint _activeFontCursor;
    private CursorKind _cursor = CursorKind.Default;
    private nuint _lastClickTimeMs;
    private float _lastClickX;
    private float _lastClickY;
    private bool _pointerCaptured;
    private bool _shown;
    private bool _isMapped;
    private bool _isActive;
    private int _destroyingNotified;
    private bool _disposed;

    public TargetPlatformKind Platform => TargetPlatformKind.Linux;
    public WindowChromeMode ChromeMode => _chromeMode;
    public WindowVisualState WindowState => _windowState;
    public bool IsMaximized => _windowState == WindowVisualState.Maximized;
    public bool IsActive => _isActive;
    public bool IsVisible => OperatingSystem.IsLinux() && !_disposed && !IsClosing && _window != 0 && _isMapped && !IsMinimized;
    public bool SupportsActivation =>
        OperatingSystem.IsLinux()
        && !_disposed
        && !IsClosing
        && _display != 0
        && _window != 0
        && _netActiveWindowAtom != 0;
    public bool SupportsWindowOpacity =>
        OperatingSystem.IsLinux()
        && !_disposed
        && _display != 0
        && _window != 0
        && _netWmWindowOpacityAtom != 0
        && _netWmCmAtom != 0
        && XGetSelectionOwner(_display, _netWmCmAtom) != 0;
    public float WindowOpacity => _windowOpacity;
    public bool UsesNativeTrafficLights => false;
    public float NativeTitleBarHeight => 0f;
    public nint NativeWindowHandle => unchecked((nint)_window);
    public nint XDisplay => _display;
    public nuint XWindow => _window;
    public int UiThreadId { get; }
    public int PhysicalWidth { get; private set; }
    public int PhysicalHeight { get; private set; }
    public float ScaleFactor { get; private set; } = 1f;
    public float LogicalWidth => PhysicalWidth / MathF.Max(0.5f, ScaleFactor);
    public float LogicalHeight => PhysicalHeight / MathF.Max(0.5f, ScaleFactor);
    public bool IsMinimized { get; private set; }
    public bool IsClosing { get; private set; }

    public CursorKind Cursor
    {
        get => _cursor;
        set => SetCursor(value);
    }

    public Func<CursorKind>? CursorResolver { get; set; }

    public event Action<WindowClosingEventArgs>? Closing;
    public event Action? Destroying;
    public event Action<WindowVisualState>? WindowStateChanged;
    public event Action<bool>? ActivatedChanged;
    public event Action<float>? WindowOpacityChanged;
    public Func<LayoutRect?>? MaximizeButtonRectProvider { get; set; }
    public event Action<bool>? MaximizeButtonNcHoverChanged;
    public event Action<int, int, float>? Resized;
    public event Action<bool>? MinimizedStateChanged;
    public event Action<float>? DpiChanged;
    public event Action<float, float>? PointerMoved;
    public event Action<float, float>? PointerDown;
    public event Action<float, float>? PointerUp;
    public event Action<float, float>? PointerDoubleClick;
    public event Action? PointerCaptureLost;
    public event Action<MouseWheelEvent>? MouseWheel;
    public event Action<DesktopKey>? KeyDown;
    public event Action<VirtualKey, KeyModifiers>? VirtualKeyDown;
    public event Action<string>? TextInput;
    public event Action? ImeCompositionStarted;
    public event Action<ImeCompositionUpdate>? ImeCompositionUpdated;
    public event Action<string>? ImeCompositionCommitted;
    public event Action? ImeCompositionCanceled;
    public event Action? ImeCompositionEnded;
    public event Action<ExternalDragEventArgs>? ExternalDragDrop;
    public event Action? PaintRequested;

    public LinuxX11Window(string title, int logicalWidth = 960, int logicalHeight = 640, WindowCreateOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("LinuxX11Window is only supported on Linux.");
        }

        UiThreadId = Environment.CurrentManagedThreadId;
        _chromeMode = options?.ChromeMode ?? WindowChromeMode.System;
        _activateOnShow = options?.ActivateOnShow ?? true;

        var pipeFds = stackalloc int[2];
        if (pipe(pipeFds) == 0)
        {
            _wakeReadFd = pipeFds[0];
            _wakeWriteFd = pipeFds[1];
        }

        // Xlib requires XInitThreads() before any other X11 call (including XOpenDisplay) when multiple threads
        // (UI event thread + dedicated Impeller Vulkan Raster thread) share Display*.
        _ = EnsureXlibThreadsInitialized(ref s_xlibThreadsInitialized, XInitThreads);

        _display = XOpenDisplay(null);
        if (_display == 0)
        {
            Dispose();
            throw new InvalidOperationException("XOpenDisplay(NULL) returned null. Verify DISPLAY is set and an X11 server is running.");
        }

        try
        {
            _screen = XDefaultScreen(_display);
            var root = XRootWindow(_display, _screen);

            var resPtr = XResourceManagerString(_display);
            var resStr = resPtr != 0 ? Marshal.PtrToStringUTF8(resPtr) : null;
            ScaleFactor = LinuxKeyMap.ParseXftDpiScale(resStr, fallback: 1f);

            PhysicalWidth = Math.Max(1, (int)MathF.Round(Math.Max(1, logicalWidth) * ScaleFactor));
            PhysicalHeight = Math.Max(1, (int)MathF.Round(Math.Max(1, logicalHeight) * ScaleFactor));

            _window = XCreateSimpleWindow(_display, root, 80, 80, (uint)PhysicalWidth, (uint)PhysicalHeight, 0, 0, 0);
            if (_window == 0)
            {
                throw new InvalidOperationException("XCreateSimpleWindow returned 0.");
            }

            _wmProtocolsAtom = InternAtom("WM_PROTOCOLS");
            _wmDeleteWindowAtom = InternAtom("WM_DELETE_WINDOW");
            _netWmStateAtom = InternAtom("_NET_WM_STATE");
            _netWmStateMaxHAtom = InternAtom("_NET_WM_STATE_MAXIMIZED_HORZ");
            _netWmStateMaxVAtom = InternAtom("_NET_WM_STATE_MAXIMIZED_VERT");
            _netWmMoveResizeAtom = InternAtom("_NET_WM_MOVERESIZE");
            _netWmWindowOpacityAtom = InternAtom("_NET_WM_WINDOW_OPACITY");
            _netWmCmAtom = InternAtom($"_NET_WM_CM_S{_screen}");
            _netActiveWindowAtom = InternAtom("_NET_ACTIVE_WINDOW");
            _xdndAwareAtom = InternAtom("XdndAware");
            _xdndEnterAtom = InternAtom("XdndEnter");
            _xdndPositionAtom = InternAtom("XdndPosition");
            _xdndStatusAtom = InternAtom("XdndStatus");
            _xdndLeaveAtom = InternAtom("XdndLeave");
            _xdndDropAtom = InternAtom("XdndDrop");
            _xdndFinishedAtom = InternAtom("XdndFinished");
            _xdndActionCopyAtom = InternAtom("XdndActionCopy");
            _xdndActionMoveAtom = InternAtom("XdndActionMove");
            _xdndActionLinkAtom = InternAtom("XdndActionLink");
            if (_xdndAwareAtom != 0)
            {
                nuint xdndVer = LinuxDragDropProtocol.XdndProtocolVersion;
                _ = XChangeProperty(_display, _window, _xdndAwareAtom, 4 /* XA_ATOM */, 32, 0, (byte*)&xdndVer, 1);
            }
            var deleteAtom = _wmDeleteWindowAtom;
            _ = XSetWMProtocols(_display, _window, &deleteAtom, 1);

            if (_chromeMode == WindowChromeMode.Borderless)
            {
                ApplyMotifBorderlessHints();
            }

            _ = XSelectInput(_display, _window, DefaultEventMask);
            SetTitle(title);
            if (options is not null
                && WindowOpacityMath.TryNormalize(options.Opacity, out var initialOpacity)
                && initialOpacity < 1f)
            {
                _ = TrySetWindowOpacity(initialOpacity);
            }
            lock (s_liveWindowsLock)
            {
                s_liveWindows.Add(_window);
            }
            if (options?.DeferShow != true)
            {
                Show();
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public void Show()
    {
        if (_disposed || IsClosing || _display == 0 || _window == 0 || _shown || !OperatingSystem.IsLinux())
        {
            return;
        }
        _shown = true;
        _isMapped = true;
        _ = XMapWindow(_display, _window);
        _ = XFlush(_display);
        if (_activateOnShow)
        {
            _ = TryActivate();
        }
    }

    /// <inheritdoc />
    public bool TryActivate()
    {
        if (!SupportsActivation || !_isMapped || IsMinimized)
        {
            return false;
        }

        nuint focusedWindow = 0;
        var revertTo = 0;
        _ = XGetInputFocus(_display, &focusedWindow, &revertTo);
        if (!CanActivateWithX11Focus(focusedWindow))
        {
            return false;
        }

        var root = XRootWindow(_display, _screen);
        var ev = new XEvent
        {
            ClientMessage = new XClientMessageEvent
            {
                Type = ClientMessageEventType,
                Window = _window,
                MessageType = _netActiveWindowAtom,
                Format = 32,
                Data0 = 1, // Normal application source indication (EWMH)
                Data1 = 0, // CurrentTime
                Data2 = unchecked((nint)focusedWindow)
            }
        };
        _ = XSendEvent(_display, root, 0, (1 << 19) | (1 << 20), &ev);
        _ = XRaiseWindow(_display, _window);
        _ = XFlush(_display);
        return true;
    }

    internal static bool CanActivateWithX11Focus(nuint focusedWindow, Func<nuint, bool>? isOwnWindow = null)
    {
        // X11 None (0) or PointerRoot (1) means no external application window explicitly holds input focus.
        if (focusedWindow <= 1) return true;
        if (isOwnWindow is not null) return isOwnWindow(focusedWindow);
        lock (s_liveWindowsLock)
        {
            return s_liveWindows.Contains(focusedWindow);
        }
    }

    private void SetActiveState(bool active)
    {
        if (_isActive == active) return;
        _isActive = active;
        ActivatedChanged?.Invoke(active);
    }

    /// <summary>
    /// Ensures Xlib thread-safety initialization (<c>XInitThreads</c>) is invoked exactly once prior to <c>XOpenDisplay</c>.
    /// </summary>
    public static bool EnsureXlibThreadsInitialized(ref int initializedFlag, Func<int> initThreads)
    {
        ArgumentNullException.ThrowIfNull(initThreads);
        if (Interlocked.Exchange(ref initializedFlag, 1) != 0)
        {
            return true;
        }

        return initThreads() != 0;
    }

    /// <summary>Creates a <see cref="LinuxVulkanSurfaceProvider"/> targeting this X11 display and window.</summary>
    public LinuxVulkanSurfaceProvider CreateVulkanSurfaceProvider()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return LinuxVulkanSurfaceProvider.CreateForX11(_display, _window);
    }

    public void SetTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (_disposed || _display == 0 || _window == 0 || !OperatingSystem.IsLinux()) return;

        var maxBytes = Encoding.UTF8.GetByteCount(title) + 1;
        Span<byte> buf = maxBytes <= 256 ? stackalloc byte[maxBytes] : new byte[maxBytes];
        var written = Encoding.UTF8.GetBytes(title.AsSpan(), buf);
        buf[written] = 0;

        fixed (byte* pTitle = buf)
        {
            _ = XStoreName(_display, _window, pTitle);
        }
        _ = XFlush(_display);
    }

    public bool TrySetWindowOpacity(float opacity)
    {
        if (IsClosing || !SupportsWindowOpacity || !WindowOpacityMath.TryNormalize(opacity, out var normalized))
        {
            return false;
        }

        if (normalized >= 1f)
        {
            _ = XDeleteProperty(_display, _window, _netWmWindowOpacityAtom);
        }
        else
        {
            nuint cardinal = WindowOpacityMath.ToX11Cardinal(normalized);
            _ = XChangeProperty(_display, _window, _netWmWindowOpacityAtom, 6 /* XA_CARDINAL */, 32, 0, (byte*)&cardinal, 1);
        }

        _ = XFlush(_display);
        if (MathF.Abs(_windowOpacity - normalized) > 1e-6f)
        {
            _windowOpacity = normalized;
            WindowOpacityChanged?.Invoke(normalized);
        }
        else
        {
            _windowOpacity = normalized;
        }

        return true;
    }

    public void SetCursor(CursorKind cursor)
    {
        if (_cursor == cursor) return;
        _cursor = cursor;
        if (_disposed || _display == 0 || _window == 0 || !OperatingSystem.IsLinux()) return;

        var shape = LinuxKeyMap.GetX11FontCursorShape(cursor);
        var nextCursor = XCreateFontCursor(_display, shape);
        if (nextCursor != 0)
        {
            _ = XDefineCursor(_display, _window, nextCursor);
            if (_activeFontCursor != 0)
            {
                _ = XFreeCursor(_display, _activeFontCursor);
            }
            _activeFontCursor = nextCursor;
            _ = XFlush(_display);
        }
    }

    public void CapturePointer()
    {
        if (_disposed || _display == 0 || _window == 0 || !OperatingSystem.IsLinux()) return;
        _pointerCaptured = true;
        _ = XGrabPointer(_display, _window, 1, (uint)(ButtonPressMask | ButtonReleaseMask | PointerMotionMask), 1, 1, 0, 0, 0);
    }

    public void ReleasePointer()
    {
        if (!_pointerCaptured) return;
        _pointerCaptured = false;
        if (!_disposed && _display != 0 && OperatingSystem.IsLinux())
        {
            _ = XUngrabPointer(_display, 0);
        }
        PointerCaptureLost?.Invoke();
    }

    public bool UpdateImeWindowPosition(LayoutRect logicalCaretRect)
    {
        if (_disposed || _window == 0) return false;
        _ = logicalCaretRect;
        return true;
    }

    public bool CancelImeComposition()
    {
        if (_disposed || _window == 0) return false;
        ImeCompositionCanceled?.Invoke();
        ImeCompositionEnded?.Invoke();
        return true;
    }

    internal void ForwardImeStarted() => ImeCompositionStarted?.Invoke();
    internal void ForwardImeUpdated(ImeCompositionUpdate update) => ImeCompositionUpdated?.Invoke(update);
    internal void ForwardImeCommitted(string text) => ImeCompositionCommitted?.Invoke(text);
    internal void ForwardImeEnded() => ImeCompositionEnded?.Invoke();
    internal void NotifyDpiChanged(float scaleFactor)
    {
        var clamped = Math.Clamp(scaleFactor, 0.5f, 4f);
        if (MathF.Abs(clamped - ScaleFactor) > 0.001f)
        {
            ScaleFactor = clamped;
            DpiChanged?.Invoke(clamped);
            Resized?.Invoke(PhysicalWidth, PhysicalHeight, clamped);
        }
    }

    public bool PollEvents()
    {
        if (_disposed || _display == 0 || !OperatingSystem.IsLinux()) return false;

        DrainWakePipe();

        XEvent ev = default;
        while (!IsClosing && XPending(_display) > 0)
        {
            _ = XNextEvent(_display, &ev);
            HandleXEvent(in ev);
        }

        return !IsClosing;
    }

    public bool WaitForEvents(int timeoutMs = Timeout.Infinite)
    {
        if (_disposed || IsClosing || _display == 0 || !OperatingSystem.IsLinux()) return false;
        if (XPending(_display) > 0) return true;

        var xFd = XConnectionNumber(_display);
        var fds = stackalloc LinuxPollFd[2];
        fds[0] = new LinuxPollFd { Fd = xFd, Events = PollIn };
        var count = 1u;
        if (_wakeReadFd >= 0)
        {
            fds[1] = new LinuxPollFd { Fd = _wakeReadFd, Events = PollIn };
            count = 2u;
        }

        var ready = poll(fds, count, timeoutMs < 0 ? -1 : timeoutMs);
        if (ready > 0 && count == 2 && (fds[1].Revents & PollIn) != 0)
        {
            DrainWakePipe();
        }
        return ready > 0;
    }

    public void PostWakeUp()
    {
        if (_disposed || _wakeWriteFd < 0 || !OperatingSystem.IsLinux()) return;
        byte b = 1;
        _ = write(_wakeWriteFd, &b, 1);
    }

    public void RequestClose() => _ = TryRequestClose(WindowCloseReason.Programmatic);

    public bool TryRequestClose(WindowCloseReason reason = WindowCloseReason.Programmatic)
    {
        if (IsClosing) return true;
        var args = new WindowClosingEventArgs(reason);
        Closing?.Invoke(args);
        if (args.Cancel)
        {
            return false;
        }

        IsClosing = true;
        PostWakeUp();
        return true;
    }

    public bool SetClientSize(int logicalWidth, int logicalHeight)
    {
        if (_disposed || IsClosing || _display == 0 || _window == 0 || logicalWidth <= 0 || logicalHeight <= 0 || !OperatingSystem.IsLinux())
        {
            return false;
        }

        var physW = Math.Max(1, (int)MathF.Round(logicalWidth * ScaleFactor));
        var physH = Math.Max(1, (int)MathF.Round(logicalHeight * ScaleFactor));
        _ = XResizeWindow(_display, _window, (uint)physW, (uint)physH);
        _ = XFlush(_display);
        return true;
    }

    public void Minimize()
    {
        if (_disposed || IsClosing || _display == 0 || _window == 0 || !OperatingSystem.IsLinux()) return;
        _ = XIconifyWindow(_display, _window, _screen);
        _ = XFlush(_display);
        UpdateWindowState(WindowVisualState.Minimized);
    }

    public void Maximize()
    {
        if (_disposed || IsClosing || _display == 0 || _window == 0 || !OperatingSystem.IsLinux()) return;
        SendNetWmStateMaximized(add: true);
        UpdateWindowState(WindowVisualState.Maximized);
    }

    public void Restore()
    {
        if (_disposed || IsClosing || _display == 0 || _window == 0 || !OperatingSystem.IsLinux()) return;
        if (_windowState == WindowVisualState.Maximized)
        {
            SendNetWmStateMaximized(add: false);
        }
        _ = XMapWindow(_display, _window);
        _ = XFlush(_display);
        UpdateWindowState(WindowVisualState.Normal);
    }

    public void ToggleMaximize()
    {
        if (IsMaximized) Restore();
        else Maximize();
    }

    public void BeginMoveDrag()
    {
        SendNetWmMoveResize(direction: 8 /* _NET_WM_MOVERESIZE_MOVE */);
    }

    public void BeginResizeDrag(WindowResizeEdge edge)
    {
        var dir = MapX11MoveResizeDirection(edge);
        if (dir >= 0)
        {
            SendNetWmMoveResize(dir);
        }
    }

    /// <summary>Maps a <see cref="WindowResizeEdge"/> to its EWMH <c>_NET_WM_MOVERESIZE</c> direction constant.</summary>
    public static int MapX11MoveResizeDirection(WindowResizeEdge edge) => edge switch
    {
        WindowResizeEdge.TopLeft => 0,
        WindowResizeEdge.Top => 1,
        WindowResizeEdge.TopRight => 2,
        WindowResizeEdge.Right => 3,
        WindowResizeEdge.BottomRight => 4,
        WindowResizeEdge.Bottom => 5,
        WindowResizeEdge.BottomLeft => 6,
        WindowResizeEdge.Left => 7,
        _ => -1
    };

    private void ApplyMotifBorderlessHints()
    {
        var motifAtom = InternAtom("_MOTIF_WM_HINTS");
        if (motifAtom == 0) return;
        var hints = new MotifWmHints { Flags = 2 /* MWM_HINTS_DECORATIONS */, Decorations = 0 };
        _ = XChangeProperty(_display, _window, motifAtom, motifAtom, 32, 0 /* PropModeReplace */, (byte*)&hints, 5);
    }

    private void SendNetWmStateMaximized(bool add)
    {
        if (_netWmStateAtom == 0 || _netWmStateMaxHAtom == 0 || _netWmStateMaxVAtom == 0) return;
        var root = XRootWindow(_display, _screen);
        var ev = new XEvent
        {
            ClientMessage = new XClientMessageEvent
            {
                Type = ClientMessageEventType,
                Window = _window,
                MessageType = _netWmStateAtom,
                Format = 32,
                Data0 = add ? 1 : 0, // _NET_WM_STATE_ADD = 1, _NET_WM_STATE_REMOVE = 0
                Data1 = unchecked((nint)_netWmStateMaxHAtom),
                Data2 = unchecked((nint)_netWmStateMaxVAtom),
                Data3 = 1 // normal application source indication
            }
        };
        _ = XSendEvent(_display, root, 0, (1 << 19) | (1 << 20), &ev);
        _ = XFlush(_display);
    }

    private void SendNetWmMoveResize(int direction)
    {
        if (_disposed || IsClosing || _display == 0 || _window == 0 || _netWmMoveResizeAtom == 0 || !OperatingSystem.IsLinux()) return;
        _ = XUngrabPointer(_display, 0);
        var root = XRootWindow(_display, _screen);
        var ev = new XEvent
        {
            ClientMessage = new XClientMessageEvent
            {
                Type = ClientMessageEventType,
                Window = _window,
                MessageType = _netWmMoveResizeAtom,
                Format = 32,
                Data0 = _lastRootPointerX,
                Data1 = _lastRootPointerY,
                Data2 = direction,
                Data3 = 1, // Left mouse button
                Data4 = 1  // Normal application source
            }
        };
        _ = XSendEvent(_display, root, 0, (1 << 19) | (1 << 20), &ev);
        _ = XFlush(_display);
    }

    private void SendXdndStatus(nuint sourceWindow, DragDropEffect effect)
    {
        if (sourceWindow == 0 || _xdndStatusAtom == 0) return;
        var accepted = effect != DragDropEffect.None;
        var actionAtom = (effect & DragDropEffect.Move) != 0 ? _xdndActionMoveAtom
            : (effect & DragDropEffect.Link) != 0 ? _xdndActionLinkAtom
            : accepted ? _xdndActionCopyAtom : 0;
        var reply = new XEvent
        {
            ClientMessage = new XClientMessageEvent
            {
                Type = ClientMessageEventType,
                Window = sourceWindow,
                MessageType = _xdndStatusAtom,
                Format = 32,
                Data0 = unchecked((nint)_window),
                Data1 = accepted ? 1 : 0,
                Data2 = 0,
                Data3 = 0,
                Data4 = unchecked((nint)actionAtom)
            }
        };
        _ = XSendEvent(_display, sourceWindow, 0, 0, &reply);
        _ = XFlush(_display);
    }

    private void SendXdndFinished(nuint sourceWindow, DragDropEffect effect)
    {
        if (sourceWindow == 0 || _xdndFinishedAtom == 0) return;
        var accepted = effect != DragDropEffect.None;
        var actionAtom = (effect & DragDropEffect.Move) != 0 ? _xdndActionMoveAtom
            : (effect & DragDropEffect.Link) != 0 ? _xdndActionLinkAtom
            : accepted ? _xdndActionCopyAtom : 0;
        var reply = new XEvent
        {
            ClientMessage = new XClientMessageEvent
            {
                Type = ClientMessageEventType,
                Window = sourceWindow,
                MessageType = _xdndFinishedAtom,
                Format = 32,
                Data0 = unchecked((nint)_window),
                Data1 = accepted ? 1 : 0,
                Data2 = unchecked((nint)actionAtom)
            }
        };
        _ = XSendEvent(_display, sourceWindow, 0, 0, &reply);
        _ = XFlush(_display);
    }

    private void UpdateWindowState(WindowVisualState next)
    {
        if (_windowState == next) return;
        _windowState = next;
        _ = MaximizeButtonNcHoverChanged;
        WindowStateChanged?.Invoke(next);
    }

    private void HandleXEvent(in XEvent ev)
    {
        switch (ev.Type)
        {
            case ClientMessageEventType:
            {
                var msgType = ev.ClientMessage.MessageType;
                if (msgType == _wmProtocolsAtom
                    && unchecked((nuint)ev.ClientMessage.Data0) == _wmDeleteWindowAtom)
                {
                    _ = TryRequestClose(WindowCloseReason.User);
                }
                else if (msgType == _xdndEnterAtom)
                {
                    _xdndSourceWindow = unchecked((nuint)ev.ClientMessage.Data0);
                    var args = new ExternalDragEventArgs(ExternalDragPhase.Enter, _xdndLogicalX, _xdndLogicalY, DragDataTransfer.CreateExternalFiles([new DroppedFile(string.Empty, string.Empty)], DragDropEffect.Copy));
                    ExternalDragDrop?.Invoke(args);
                }
                else if (msgType == _xdndPositionAtom)
                {
                    _xdndSourceWindow = unchecked((nuint)ev.ClientMessage.Data0);
                    var (rx, ry) = LinuxDragDropProtocol.UnpackXdndPosition(ev.ClientMessage.Data2);
                    var invScale = 1f / MathF.Max(0.5f, ScaleFactor);
                    _xdndLogicalX = rx * invScale;
                    _xdndLogicalY = ry * invScale;
                    var args = new ExternalDragEventArgs(ExternalDragPhase.Over, _xdndLogicalX, _xdndLogicalY, DragDataTransfer.CreateExternalFiles([new DroppedFile(string.Empty, string.Empty)], DragDropEffect.Copy));
                    ExternalDragDrop?.Invoke(args);
                    SendXdndStatus(_xdndSourceWindow, args.ResultEffect);
                }
                else if (msgType == _xdndLeaveAtom)
                {
                    _xdndSourceWindow = 0;
                    ExternalDragDrop?.Invoke(new ExternalDragEventArgs(ExternalDragPhase.Leave, 0f, 0f, new DragDataTransfer(DragDropOrigin.ExternalOs)));
                }
                else if (msgType == _xdndDropAtom)
                {
                    var src = unchecked((nuint)ev.ClientMessage.Data0);
                    _xdndSourceWindow = 0;
                    var args = new ExternalDragEventArgs(ExternalDragPhase.Drop, _xdndLogicalX, _xdndLogicalY, new DragDataTransfer(DragDropOrigin.ExternalOs, NodeId.None, DragDropEffect.Copy));
                    ExternalDragDrop?.Invoke(args);
                    SendXdndFinished(src, args.ResultEffect);
                }
                break;
            }
            case ConfigureNotifyEventType:
            {
                var nextW = Math.Max(1, ev.Configure.Width);
                var nextH = Math.Max(1, ev.Configure.Height);
                if (nextW != PhysicalWidth || nextH != PhysicalHeight)
                {
                    PhysicalWidth = nextW;
                    PhysicalHeight = nextH;
                    Resized?.Invoke(nextW, nextH, ScaleFactor);
                    PaintRequested?.Invoke();
                }
                break;
            }
            case FocusInEventType:
            {
                SetActiveState(true);
                break;
            }
            case FocusOutEventType:
            {
                SetActiveState(false);
                break;
            }
            case UnmapNotifyEventType:
            {
                _isMapped = false;
                SetActiveState(false);
                if (!IsMinimized)
                {
                    IsMinimized = true;
                    MinimizedStateChanged?.Invoke(true);
                    Resized?.Invoke(0, 0, ScaleFactor);
                }
                break;
            }
            case MapNotifyEventType:
            {
                _isMapped = true;
                if (IsMinimized)
                {
                    IsMinimized = false;
                    MinimizedStateChanged?.Invoke(false);
                    Resized?.Invoke(PhysicalWidth, PhysicalHeight, ScaleFactor);
                    PaintRequested?.Invoke();
                }
                break;
            }
            case ExposeEventType:
            {
                PaintRequested?.Invoke();
                break;
            }
            case MotionNotifyEventType:
            {
                _lastRootPointerX = ev.Motion.XRoot;
                _lastRootPointerY = ev.Motion.YRoot;
                var invScale = 1f / MathF.Max(0.5f, ScaleFactor);
                var lx = ev.Motion.X * invScale;
                var ly = ev.Motion.Y * invScale;
                if (CursorResolver is { } resolver)
                {
                    SetCursor(resolver());
                }
                PointerMoved?.Invoke(lx, ly);
                break;
            }
            case ButtonPressEventType:
            {
                _lastRootPointerX = ev.Button.XRoot;
                _lastRootPointerY = ev.Button.YRoot;
                var invScale = 1f / MathF.Max(0.5f, ScaleFactor);
                var lx = ev.Button.X * invScale;
                var ly = ev.Button.Y * invScale;
                if (LinuxKeyMap.TryDecodeX11ScrollButton(ev.Button.Button, lx, ly, out var wheel))
                {
                    MouseWheel?.Invoke(wheel);
                }
                else if (ev.Button.Button == 1u)
                {
                    var dt = unchecked(ev.Button.Time - _lastClickTimeMs);
                    var isDouble = _lastClickTimeMs != 0
                        && dt <= DoubleClickThresholdMs
                        && MathF.Abs(lx - _lastClickX) <= 4f
                        && MathF.Abs(ly - _lastClickY) <= 4f;
                    _lastClickTimeMs = ev.Button.Time;
                    _lastClickX = lx;
                    _lastClickY = ly;

                    if (isDouble)
                    {
                        PointerDoubleClick?.Invoke(lx, ly);
                    }
                    else
                    {
                        PointerDown?.Invoke(lx, ly);
                    }
                }
                break;
            }
            case ButtonReleaseEventType:
            {
                if (ev.Button.Button == 1u)
                {
                    var invScale = 1f / MathF.Max(0.5f, ScaleFactor);
                    PointerUp?.Invoke(ev.Button.X * invScale, ev.Button.Y * invScale);
                }
                break;
            }
            case KeyPressEventType:
            {
                var keyEv = ev.Key;
                var keySym = (uint)XLookupKeysym(&keyEv, 0);
                var vk = LinuxKeyMap.MapX11KeySym(keySym);
                var mods = LinuxKeyMap.MapX11Modifiers(keyEv.State);
                if (vk != VirtualKey.None)
                {
                    VirtualKeyDown?.Invoke(vk, mods);
                    var legacy = DesktopKeyMapper.ToDesktopKey(vk);
                    if (legacy != DesktopKey.Unknown)
                    {
                        KeyDown?.Invoke(legacy);
                    }
                }

                if ((mods & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) == 0)
                {
                    var textBuf = stackalloc byte[32];
                    nuint ignoredSym = 0;
                    var len = XLookupString(&keyEv, textBuf, 32, &ignoredSym, 0);
                    if (len > 0)
                    {
                        var text = Encoding.UTF8.GetString(textBuf, len);
                        if (text.Length > 0 && !char.IsControl(text[0]))
                        {
                            TextInput?.Invoke(text);
                        }
                    }
                }
                break;
            }
        }
    }

    private nuint InternAtom(string atomName)
    {
        var maxBytes = Encoding.ASCII.GetByteCount(atomName) + 1;
        Span<byte> buf = stackalloc byte[maxBytes];
        var written = Encoding.ASCII.GetBytes(atomName.AsSpan(), buf);
        buf[written] = 0;
        fixed (byte* p = buf)
        {
            return XInternAtom(_display, p, 0);
        }
    }

    private void DrainWakePipe()
    {
        if (_wakeReadFd < 0) return;
        var pfd = new LinuxPollFd { Fd = _wakeReadFd, Events = PollIn };
        var buf = stackalloc byte[32];
        while (poll(&pfd, 1, 0) > 0 && (pfd.Revents & PollIn) != 0)
        {
            if (read(_wakeReadFd, buf, 32) <= 0) break;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        IsClosing = true;
        _isMapped = false;

        if (Interlocked.Exchange(ref _destroyingNotified, 1) == 0)
        {
            Destroying?.Invoke();
        }

        if (_window != 0)
        {
            lock (s_liveWindowsLock)
            {
                s_liveWindows.Remove(_window);
            }
        }
        SetActiveState(false);

        if (OperatingSystem.IsLinux())
        {
            if (_activeFontCursor != 0 && _display != 0)
            {
                _ = XFreeCursor(_display, _activeFontCursor);
                _activeFontCursor = 0;
            }
            if (_window != 0 && _display != 0)
            {
                _ = XDestroyWindow(_display, _window);
                _window = 0;
            }
            if (_display != 0)
            {
                _ = XCloseDisplay(_display);
                _display = 0;
            }
            if (_wakeReadFd >= 0) _ = close(_wakeReadFd);
            if (_wakeWriteFd >= 0) _ = close(_wakeWriteFd);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XKeyEvent
    {
        public int Type;
        public nuint Serial;
        public int SendEvent;
        public nint Display;
        public nuint Window;
        public nuint Root;
        public nuint Subwindow;
        public nuint Time;
        public int X;
        public int Y;
        public int XRoot;
        public int YRoot;
        public uint State;
        public uint KeyCode;
        public int SameScreen;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XButtonEvent
    {
        public int Type;
        public nuint Serial;
        public int SendEvent;
        public nint Display;
        public nuint Window;
        public nuint Root;
        public nuint Subwindow;
        public nuint Time;
        public int X;
        public int Y;
        public int XRoot;
        public int YRoot;
        public uint State;
        public uint Button;
        public int SameScreen;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XMotionEvent
    {
        public int Type;
        public nuint Serial;
        public int SendEvent;
        public nint Display;
        public nuint Window;
        public nuint Root;
        public nuint Subwindow;
        public nuint Time;
        public int X;
        public int Y;
        public int XRoot;
        public int YRoot;
        public uint State;
        public byte IsHint;
        public int SameScreen;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XConfigureEvent
    {
        public int Type;
        public nuint Serial;
        public int SendEvent;
        public nint Display;
        public nuint Event;
        public nuint Window;
        public int X;
        public int Y;
        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XClientMessageEvent
    {
        public int Type;
        public nuint Serial;
        public int SendEvent;
        public nint Display;
        public nuint Window;
        public nuint MessageType;
        public int Format;
        public nint Data0;
        public nint Data1;
        public nint Data2;
        public nint Data3;
        public nint Data4;
    }

    [StructLayout(LayoutKind.Explicit, Size = 192)]
    private struct XEvent
    {
        [FieldOffset(0)] public int Type;
        [FieldOffset(0)] public XKeyEvent Key;
        [FieldOffset(0)] public XButtonEvent Button;
        [FieldOffset(0)] public XMotionEvent Motion;
        [FieldOffset(0)] public XConfigureEvent Configure;
        [FieldOffset(0)] public XClientMessageEvent ClientMessage;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MotifWmHints
    {
        public nuint Flags;
        public nuint Functions;
        public nuint Decorations;
        public nint InputMode;
        public nuint Status;
    }

    [LibraryImport(LibX11)]
    private static partial int XInitThreads();

    [LibraryImport(LibX11)]
    private static partial nint XOpenDisplay(byte* displayName);

    [LibraryImport(LibX11)]
    private static partial int XCloseDisplay(nint display);

    [LibraryImport(LibX11)]
    private static partial int XDefaultScreen(nint display);

    [LibraryImport(LibX11)]
    private static partial nuint XRootWindow(nint display, int screenNumber);

    [LibraryImport(LibX11)]
    private static partial nuint XCreateSimpleWindow(
        nint display,
        nuint parent,
        int x,
        int y,
        uint width,
        uint height,
        uint borderWidth,
        nuint border,
        nuint background);

    [LibraryImport(LibX11)]
    private static partial int XDestroyWindow(nint display, nuint window);

    [LibraryImport(LibX11)]
    private static partial int XMapWindow(nint display, nuint window);

    [LibraryImport(LibX11)]
    private static partial int XRaiseWindow(nint display, nuint window);

    [LibraryImport(LibX11)]
    private static partial int XGetInputFocus(nint display, nuint* focusReturn, int* revertToReturn);

    [LibraryImport(LibX11)]
    private static partial int XStoreName(nint display, nuint window, byte* windowName);

    [LibraryImport(LibX11)]
    private static partial int XSelectInput(nint display, nuint window, nint eventMask);

    [LibraryImport(LibX11)]
    private static partial nuint XInternAtom(nint display, byte* atomName, int onlyIfExists);

    [LibraryImport(LibX11)]
    private static partial int XSetWMProtocols(nint display, nuint window, nuint* protocols, int count);

    [LibraryImport(LibX11)]
    private static partial int XPending(nint display);

    [LibraryImport(LibX11)]
    private static partial int XNextEvent(nint display, XEvent* eventReturn);

    [LibraryImport(LibX11)]
    private static partial int XConnectionNumber(nint display);

    [LibraryImport(LibX11)]
    private static partial int XFlush(nint display);

    [LibraryImport(LibX11)]
    private static partial int XResizeWindow(nint display, nuint window, uint width, uint height);

    [LibraryImport(LibX11)]
    private static partial int XIconifyWindow(nint display, nuint window, int screenNumber);

    [LibraryImport(LibX11)]
    private static partial nuint XLookupKeysym(XKeyEvent* keyEvent, int index);

    [LibraryImport(LibX11)]
    private static partial int XLookupString(XKeyEvent* keyEvent, byte* bufferReturn, int bytesBuffer, nuint* keysymReturn, nint statusInOut);

    [LibraryImport(LibX11)]
    private static partial nint XResourceManagerString(nint display);

    [LibraryImport(LibX11)]
    private static partial nuint XCreateFontCursor(nint display, uint shape);

    [LibraryImport(LibX11)]
    private static partial int XDefineCursor(nint display, nuint window, nuint cursor);

    [LibraryImport(LibX11)]
    private static partial int XFreeCursor(nint display, nuint cursor);

    [LibraryImport(LibX11)]
    private static partial int XGrabPointer(
        nint display,
        nuint grabWindow,
        int ownerEvents,
        uint eventMask,
        int pointerMode,
        int keyboardMode,
        nuint confineTo,
        nuint cursor,
        nuint time);

    [LibraryImport(LibX11)]
    private static partial int XUngrabPointer(nint display, nuint time);

    [LibraryImport(LibX11)]
    private static partial int XChangeProperty(nint display, nuint window, nuint property, nuint type, int format, int mode, byte* data, int nelements);

    [LibraryImport(LibX11)]
    private static partial int XDeleteProperty(nint display, nuint window, nuint property);

    [LibraryImport(LibX11)]
    private static partial nuint XGetSelectionOwner(nint display, nuint selection);

    [LibraryImport(LibX11)]
    private static partial int XSendEvent(nint display, nuint window, int propagate, nint eventMask, XEvent* eventSend);

    [LibraryImport(LibC)]
    private static partial int poll(LinuxPollFd* fds, uint nfds, int timeout);

    [LibraryImport(LibC)]
    private static partial int pipe(int* fds);

    [LibraryImport(LibC)]
    private static partial nint read(int fd, byte* buf, nuint count);

    [LibraryImport(LibC)]
    private static partial nint write(int fd, byte* buf, nuint count);

    [LibraryImport(LibC)]
    private static partial int close(int fd);
}

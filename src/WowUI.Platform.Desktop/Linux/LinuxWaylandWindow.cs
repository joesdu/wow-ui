using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.Linux;

/// <summary>Blittable Wayland <c>union wl_argument</c> (8 bytes) used by non-variadic <c>wl_proxy_marshal_array_flags</c>.</summary>
[StructLayout(LayoutKind.Explicit, Size = 8)]
public struct WlArgument
{
    [FieldOffset(0)] public int IntValue;
    [FieldOffset(0)] public uint UIntValue;
    [FieldOffset(0)] public int FixedValue;
    [FieldOffset(0)] public nint Handle;
    [FieldOffset(0)] public uint NewId;
    [FieldOffset(0)] public int Fd;
}

/// <summary>Blittable <c>struct pollfd</c> matching Linux <c>&lt;poll.h&gt;</c> (8 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct LinuxPollFd
{
    public int Fd;
    public short Events;
    public short Revents;
}

/// <summary>
/// Pure native, zero-external-dependency Linux Wayland window host (<c>libwayland-client.so.0</c> +
/// <c>xdg_wm_base</c>/<c>xdg_surface</c>/<c>xdg_toplevel</c>) using <see cref="LibraryImportAttribute"/>
/// and <see cref="UnmanagedCallersOnlyAttribute"/> (Native AOT safe).
/// </summary>
public sealed unsafe partial class LinuxWaylandWindow : INativeDesktopWindow
{
    private const string LibWaylandClient = "libwayland-client.so.0";
    private const string LibC = "libc";
    private const short PollIn = 0x0001;
    private const uint WlMarshalFlagDestroy = 1u;

    // Wayland opcodes
    private const uint WlDisplayGetRegistryOpcode = 1u;
    private const uint WlRegistryBindOpcode = 0u;
    private const uint WlCompositorCreateSurfaceOpcode = 0u;
    private const uint WlSurfaceDestroyOpcode = 0u;
    private const uint WlSurfaceCommitOpcode = 6u;
    private const uint WlSeatGetPointerOpcode = 0u;
    private const uint WlSeatGetKeyboardOpcode = 1u;
    private const uint WlPointerReleaseOpcode = 1u;
    private const uint WlKeyboardReleaseOpcode = 0u;
    private const uint XdgWmBaseDestroyOpcode = 0u;
    private const uint XdgWmBaseGetXdgSurfaceOpcode = 2u;
    private const uint XdgWmBasePongOpcode = 3u;
    private const uint XdgSurfaceDestroyOpcode = 0u;
    private const uint XdgSurfaceGetToplevelOpcode = 1u;
    private const uint XdgSurfaceAckConfigureOpcode = 4u;
    private const uint XdgToplevelDestroyOpcode = 0u;
    private const uint XdgToplevelSetTitleOpcode = 2u;
    private const uint XdgToplevelMoveOpcode = 5u;
    private const uint XdgToplevelResizeOpcode = 6u;
    private const uint XdgToplevelSetMinSizeOpcode = 8u;
    private const uint XdgToplevelSetMaximizedOpcode = 9u;
    private const uint XdgToplevelUnsetMaximizedOpcode = 10u;
    private const uint XdgToplevelSetMinimizedOpcode = 13u;

    // Wayland staging alpha-modifier-v1 protocol (supported by KWin 6.1+, Mutter 47+, wlroots 0.18+/Sway, Hyprland)
    public const string WpAlphaModifierInterfaceName = "wp_alpha_modifier_v1";
    public const string WpAlphaModifierSurfaceInterfaceName = "wp_alpha_modifier_surface_v1";
    public const uint WpAlphaModifierDestroyOpcode = 0u;
    public const uint WpAlphaModifierGetSurfaceOpcode = 1u;
    public const uint WpAlphaModifierSurfaceDestroyOpcode = 0u;
    public const uint WpAlphaModifierSurfaceSetMultiplierOpcode = 1u;

    // wl_seat capability bitmasks (wayland-client-protocol.h)
    public const uint WlSeatCapabilityPointer = 1u;
    public const uint WlSeatCapabilityKeyboard = 2u;

    // Protocol binding version ceilings and exact required listener vtable slot counts.
    public const uint MaxSupportedWlSeatVersion = 5u;
    public const int WlSeatListenerSlotCount = 2;      // capabilities, name (v1..v5)
    public const int WlPointerListenerSlotCount = 9;   // enter, leave, motion, button, axis, frame, axis_source, axis_stop, axis_discrete (v1..v5)
    public const int WlKeyboardListenerSlotCount = 6;  // keymap, enter, leave, key, modifiers, repeat_info (v1..v5)
    public const int WlOutputListenerSlotCount = 4;    // geometry, mode, done, scale (v1..v2)
    private const int MaxInitialConfigureDispatches = 128;

    // wl_pointer button codes (<linux/input-event-codes.h>)
    private const uint BtnLeft = 0x110u;
    private const uint WlPointerButtonReleased = 0u;
    private const uint WlPointerButtonPressed = 1u;
    private const uint WlKeyboardKeyPressed = 1u;
    private const uint DoubleClickThresholdMs = 450u;

    private static readonly NativeWindowRegistry<LinuxWaylandWindow> s_windows = new();
    private static readonly Lock s_xdgInterfaceLock = new();
    private static nint s_xdgWmBaseInterface;
    private static nint s_xdgSurfaceInterface;
    private static nint s_xdgToplevelInterface;
    private static nint s_wpAlphaModifierInterface;
    private static nint s_wpAlphaModifierSurfaceInterface;
    private static long s_nextToken;

    private readonly nint _waylandLib;
    private readonly nint _windowToken;
    private readonly int _wakeReadFd = -1;
    private readonly int _wakeWriteFd = -1;

    private nint _wlDisplay;
    private nint _wlRegistry;
    private nint _wlCompositor;
    private nint _xdgWmBase;
    private nint _wlSeat;
    private nint _wlPointer;
    private nint _wlKeyboard;
    private nint _wlOutput;
    private nint _wlDataDeviceManager;
    private uint _wlDataDeviceManagerVersion = 1u;
    private nint _wlDataDevice;
    private nint _wlSurface;
    private nint _xdgSurface;
    private nint _xdgToplevel;
    private nint _wpAlphaModifier;
    private nint _wpAlphaModifierSurface;

    private nint _registryListener;
    private nint _seatListener;
    private nint _xdgWmBaseListener;
    private nint _xdgSurfaceListener;
    private nint _xdgToplevelListener;
    private nint _pointerListener;
    private nint _keyboardListener;
    private nint _outputListener;
    private nint _dataDeviceListener;
    private nint _dataOfferListener;
    private readonly Dictionary<nint, WaylandDataOfferState> _pendingOffers = new();
    private nint _activeDragOffer;
    private uint _activeDragSerial;
    private float _dragLogicalX;
    private float _dragLogicalY;
    private uint _wlSeatVersion = 1u;
    private bool _isActive;
    private int _initialConfigureAcked;

    private readonly WindowChromeMode _chromeMode;
    private WindowVisualState _windowState = WindowVisualState.Normal;
    private float _windowOpacity = 1f;
    private uint _lastPointerSerial;
    private int _logicalWidth;
    private int _logicalHeight;
    private float _pointerLogicalX;
    private float _pointerLogicalY;
    private uint _lastClickTimeMs;
    private float _lastClickX;
    private float _lastClickY;
    private KeyModifiers _activeModifiers;
    private CursorKind _cursor = CursorKind.Default;
    private bool _pointerCaptured;
    private int _destroyingNotified;
    private bool _disposed;

    public TargetPlatformKind Platform => TargetPlatformKind.Linux;
    public WindowChromeMode ChromeMode => _chromeMode;
    public WindowVisualState WindowState => _windowState;
    public bool IsMaximized => _windowState == WindowVisualState.Maximized;
    public bool SupportsWindowOpacity => OperatingSystem.IsLinux() && !_disposed && _wpAlphaModifierSurface != 0;
    public float WindowOpacity => _windowOpacity;
    public bool UsesNativeTrafficLights => false;
    public float NativeTitleBarHeight => 0f;
    public nint NativeWindowHandle => _wlSurface;
    public nint WlDisplay => _wlDisplay;
    public nint WlSurface => _wlSurface;
    public bool HasInitialConfigureAcked => Volatile.Read(ref _initialConfigureAcked) != 0;
    public int UiThreadId { get; }
    public int PhysicalWidth { get; private set; }
    public int PhysicalHeight { get; private set; }
    public float ScaleFactor { get; private set; } = 1f;
    public float LogicalWidth => PhysicalWidth / MathF.Max(0.5f, ScaleFactor);
    public float LogicalHeight => PhysicalHeight / MathF.Max(0.5f, ScaleFactor);
    public bool IsMinimized { get; private set; }
    public bool IsClosing { get; private set; }
    public bool IsActive => _isActive;
    public bool IsVisible => OperatingSystem.IsLinux() && !_disposed && !IsClosing && _wlSurface != 0 && Volatile.Read(ref _initialConfigureAcked) != 0 && !IsMinimized;
    public bool SupportsActivation => false;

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

    public LinuxWaylandWindow(string title, int logicalWidth = 960, int logicalHeight = 640, WindowCreateOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("LinuxWaylandWindow is only supported on Linux.");
        }

        UiThreadId = Environment.CurrentManagedThreadId;
        _chromeMode = options?.ChromeMode ?? WindowChromeMode.System;
        _logicalWidth = Math.Max(1, logicalWidth);
        _logicalHeight = Math.Max(1, logicalHeight);
        PhysicalWidth = _logicalWidth;
        PhysicalHeight = _logicalHeight;

        if (!NativeLibrary.TryLoad(LibWaylandClient, out _waylandLib))
        {
            throw new DllNotFoundException($"Unable to load {LibWaylandClient}.");
        }

        _windowToken = unchecked((nint)Interlocked.Increment(ref s_nextToken));
        s_windows.RegisterOrReplace(_windowToken, this);

        try
        {
            EnsureXdgInterfacesInitialized();

            var pipeFds = stackalloc int[2];
            if (pipe(pipeFds) == 0)
            {
                _wakeReadFd = pipeFds[0];
                _wakeWriteFd = pipeFds[1];
            }

            _wlDisplay = wl_display_connect(null);
            if (_wlDisplay == 0)
            {
                throw new InvalidOperationException("wl_display_connect(NULL) returned null. Verify WAYLAND_DISPLAY is active.");
            }

            var registryInterface = GetRequiredWaylandInterface("wl_registry_interface");
            var getRegArgs = stackalloc WlArgument[1];
            getRegArgs[0] = default;
            _wlRegistry = wl_proxy_marshal_array_flags(_wlDisplay, WlDisplayGetRegistryOpcode, registryInterface, 1, 0, getRegArgs);
            if (_wlRegistry == 0)
            {
                throw new InvalidOperationException("Failed to acquire wl_registry proxy.");
            }

            _registryListener = AllocateListenerTable(
                (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, byte*, uint, void>)&OnRegistryGlobal,
                (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, void>)&OnRegistryGlobalRemove);
            _ = wl_proxy_add_listener(_wlRegistry, _registryListener, _windowToken);

            // First roundtrip binds wl_compositor, xdg_wm_base, wl_seat, and wl_output globals.
            _ = wl_display_roundtrip(_wlDisplay);

            if (_wlCompositor == 0 || _xdgWmBase == 0)
            {
                throw new InvalidOperationException("Wayland compositor did not advertise required wl_compositor and xdg_wm_base globals.");
            }

            var surfaceInterface = GetRequiredWaylandInterface("wl_surface_interface");
            var createSurfArgs = stackalloc WlArgument[1];
            createSurfArgs[0] = default;
            _wlSurface = wl_proxy_marshal_array_flags(_wlCompositor, WlCompositorCreateSurfaceOpcode, surfaceInterface, 1, 0, createSurfArgs);
            if (_wlSurface == 0)
            {
                throw new InvalidOperationException("Failed to create wl_surface.");
            }

            if (_wpAlphaModifier != 0)
            {
                var alphaArgs = stackalloc WlArgument[2];
                alphaArgs[0] = default;
                alphaArgs[1] = new WlArgument { Handle = _wlSurface };
                _wpAlphaModifierSurface = wl_proxy_marshal_array_flags(
                    _wpAlphaModifier,
                    WpAlphaModifierGetSurfaceOpcode,
                    s_wpAlphaModifierSurfaceInterface,
                    1u,
                    0,
                    alphaArgs);
            }

            var xdgSurfArgs = stackalloc WlArgument[2];
            xdgSurfArgs[0] = default;
            xdgSurfArgs[1] = new WlArgument { Handle = _wlSurface };
            _xdgSurface = wl_proxy_marshal_array_flags(_xdgWmBase, XdgWmBaseGetXdgSurfaceOpcode, s_xdgSurfaceInterface, 1, 0, xdgSurfArgs);
            if (_xdgSurface == 0)
            {
                throw new InvalidOperationException("Failed to create xdg_surface.");
            }

            _xdgSurfaceListener = AllocateListenerTable(
                (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, void>)&OnXdgSurfaceConfigure);
            _ = wl_proxy_add_listener(_xdgSurface, _xdgSurfaceListener, _windowToken);

            var toplevelArgs = stackalloc WlArgument[1];
            toplevelArgs[0] = default;
            _xdgToplevel = wl_proxy_marshal_array_flags(_xdgSurface, XdgSurfaceGetToplevelOpcode, s_xdgToplevelInterface, 1, 0, toplevelArgs);
            if (_xdgToplevel == 0)
            {
                throw new InvalidOperationException("Failed to create xdg_toplevel.");
            }

            _xdgToplevelListener = AllocateListenerTable(
                (nint)(delegate* unmanaged[Cdecl]<nint, nint, int, int, nint, void>)&OnXdgToplevelConfigure,
                (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&OnXdgToplevelClose);
            _ = wl_proxy_add_listener(_xdgToplevel, _xdgToplevelListener, _windowToken);

            SetTitle(title);
            if ((options?.MinLogicalWidth ?? 0f) > 0f || (options?.MinLogicalHeight ?? 0f) > 0f)
            {
                var minArgs = stackalloc WlArgument[2];
                minArgs[0] = new WlArgument { IntValue = Math.Max(0, (int)MathF.Round(options?.MinLogicalWidth ?? 0f)) };
                minArgs[1] = new WlArgument { IntValue = Math.Max(0, (int)MathF.Round(options?.MinLogicalHeight ?? 0f)) };
                _ = wl_proxy_marshal_array_flags(_xdgToplevel, XdgToplevelSetMinSizeOpcode, 0, 1, 0, minArgs);
            }
            if (options is not null
                && WindowOpacityMath.TryNormalize(options.Opacity, out var initialOpacity)
                && initialOpacity < 1f)
            {
                _ = TrySetWindowOpacity(initialOpacity);
            }
            CommitSurface();
            _ = wl_display_flush(_wlDisplay);

            // Per xdg-shell protocol, the client must wait for and acknowledge the initial xdg_surface.configure
            // before attaching/presenting a buffer (otherwise the compositor disconnects with unconfigured_buffer).
            if (!WaitForInitialConfigureLoop(
                    () => Volatile.Read(ref _initialConfigureAcked) != 0,
                    () => IsClosing,
                    () => wl_display_dispatch(_wlDisplay),
                    MaxInitialConfigureDispatches))
            {
                throw new InvalidOperationException(
                    "Wayland compositor closed or failed before delivering the initial xdg_surface.configure event.");
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>
    /// Computes which Wayland seat child devices must be created or released in response to a
    /// <c>wl_seat.capabilities</c> bitmask (pure C# helper verified by cross-platform unit tests).
    /// </summary>
    public static (bool CreatePointer, bool DestroyPointer, bool CreateKeyboard, bool DestroyKeyboard)
        EvaluateSeatCapabilities(uint capabilities, bool hasPointer, bool hasKeyboard)
    {
        var wantsPointer = (capabilities & WlSeatCapabilityPointer) != 0;
        var wantsKeyboard = (capabilities & WlSeatCapabilityKeyboard) != 0;
        return (
            CreatePointer: wantsPointer && !hasPointer,
            DestroyPointer: !wantsPointer && hasPointer,
            CreateKeyboard: wantsKeyboard && !hasKeyboard,
            DestroyKeyboard: !wantsKeyboard && hasKeyboard);
    }

    /// <summary>
    /// Pumps Wayland event dispatch until the initial <c>xdg_surface.configure</c> is acknowledged,
    /// returning <see langword="false"/> if the display closes, errors, or exceeds <paramref name="maxIterations"/>.
    /// </summary>
    public static bool WaitForInitialConfigureLoop(
        Func<bool> isInitialConfigureAcked,
        Func<bool> isClosing,
        Func<int> dispatchNextEvents,
        int maxIterations = MaxInitialConfigureDispatches)
    {
        ArgumentNullException.ThrowIfNull(isInitialConfigureAcked);
        ArgumentNullException.ThrowIfNull(isClosing);
        ArgumentNullException.ThrowIfNull(dispatchNextEvents);

        var limit = Math.Max(1, maxIterations);
        for (var i = 0; i < limit && !isInitialConfigureAcked() && !isClosing(); i++)
        {
            if (dispatchNextEvents() < 0)
            {
                return false;
            }
        }

        return isInitialConfigureAcked() && !isClosing();
    }

    /// <summary>Creates a <see cref="LinuxVulkanSurfaceProvider"/> targeting this Wayland display and surface.</summary>
    public LinuxVulkanSurfaceProvider CreateVulkanSurfaceProvider()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return LinuxVulkanSurfaceProvider.CreateForWayland(_wlDisplay, _wlSurface);
    }

    public void SetTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (_disposed || _xdgToplevel == 0 || !OperatingSystem.IsLinux()) return;

        var maxBytes = Encoding.UTF8.GetByteCount(title) + 1;
        Span<byte> buf = maxBytes <= 256 ? stackalloc byte[maxBytes] : new byte[maxBytes];
        var written = Encoding.UTF8.GetBytes(title.AsSpan(), buf);
        buf[written] = 0;

        fixed (byte* pTitle = buf)
        {
            var args = stackalloc WlArgument[1];
            args[0] = new WlArgument { Handle = (nint)pTitle };
            _ = wl_proxy_marshal_array_flags(_xdgToplevel, XdgToplevelSetTitleOpcode, 0, 1, 0, args);
        }
        _ = wl_display_flush(_wlDisplay);
    }

    public bool TrySetWindowOpacity(float opacity)
    {
        if (IsClosing || !SupportsWindowOpacity || !WindowOpacityMath.TryNormalize(opacity, out var normalized))
        {
            return false;
        }

        var args = stackalloc WlArgument[1];
        args[0] = new WlArgument { UIntValue = WindowOpacityMath.ToWaylandAlphaMultiplier(normalized) };
        _ = wl_proxy_marshal_array_flags(_wpAlphaModifierSurface, WpAlphaModifierSurfaceSetMultiplierOpcode, 0, 1u, 0, args);
        CommitSurface();
        _ = wl_display_flush(_wlDisplay);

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
        _cursor = cursor;
    }

    public void CapturePointer()
    {
        _pointerCaptured = true;
    }

    public void ReleasePointer()
    {
        if (_pointerCaptured)
        {
            _pointerCaptured = false;
            PointerCaptureLost?.Invoke();
        }
    }

    public bool UpdateImeWindowPosition(LayoutRect logicalCaretRect)
    {
        if (_disposed || _wlSurface == 0) return false;
        _ = logicalCaretRect;
        return true;
    }

    public bool CancelImeComposition()
    {
        if (_disposed || _wlSurface == 0) return false;
        ImeCompositionCanceled?.Invoke();
        ImeCompositionEnded?.Invoke();
        return true;
    }

    internal void ForwardImeStarted() => ImeCompositionStarted?.Invoke();
    internal void ForwardImeUpdated(ImeCompositionUpdate update) => ImeCompositionUpdated?.Invoke(update);
    internal void ForwardImeCommitted(string text) => ImeCompositionCommitted?.Invoke(text);
    internal void ForwardImeEnded() => ImeCompositionEnded?.Invoke();
    internal void ForwardTextInput(string text) => TextInput?.Invoke(text);

    public bool PollEvents()
    {
        if (_disposed || _wlDisplay == 0 || !OperatingSystem.IsLinux()) return false;

        DrainWakePipe();
        _ = wl_display_flush(_wlDisplay);

        if (wl_display_prepare_read(_wlDisplay) == 0)
        {
            var fd = wl_display_get_fd(_wlDisplay);
            var pfd = new LinuxPollFd { Fd = fd, Events = PollIn };
            if (poll(&pfd, 1, 0) > 0 && (pfd.Revents & PollIn) != 0)
            {
                _ = wl_display_read_events(_wlDisplay);
            }
            else
            {
                wl_display_cancel_read(_wlDisplay);
            }
        }

        if (wl_display_dispatch_pending(_wlDisplay) < 0)
        {
            IsClosing = true;
            return false;
        }

        return !IsClosing;
    }

    public bool WaitForEvents(int timeoutMs = Timeout.Infinite)
    {
        if (_disposed || IsClosing || _wlDisplay == 0 || !OperatingSystem.IsLinux()) return false;

        // Follow the thread-safe libwayland-client read protocol so DualThreadPipelined Vulkan WSI
        // sharing the same wl_display* can never deadlock WaitForEvents(Timeout.Infinite).
        while (wl_display_prepare_read(_wlDisplay) != 0)
        {
            if (wl_display_dispatch_pending(_wlDisplay) < 0)
            {
                IsClosing = true;
                return false;
            }
            return true;
        }

        var readPrepared = true;
        try
        {
            if (wl_display_flush(_wlDisplay) < 0)
            {
                wl_display_cancel_read(_wlDisplay);
                readPrepared = false;
                return false;
            }

            var wlFd = wl_display_get_fd(_wlDisplay);
            var fds = stackalloc LinuxPollFd[2];
            fds[0] = new LinuxPollFd { Fd = wlFd, Events = PollIn };
            var count = 1u;
            if (_wakeReadFd >= 0)
            {
                fds[1] = new LinuxPollFd { Fd = _wakeReadFd, Events = PollIn };
                count = 2u;
            }

            var ready = poll(fds, count, timeoutMs < 0 ? -1 : timeoutMs);
            if (ready > 0 && (fds[0].Revents & PollIn) != 0)
            {
                readPrepared = false;
                if (wl_display_read_events(_wlDisplay) == 0)
                {
                    _ = wl_display_dispatch_pending(_wlDisplay);
                }
            }
            else
            {
                wl_display_cancel_read(_wlDisplay);
                readPrepared = false;
            }

            if (ready > 0 && count == 2 && (fds[1].Revents & PollIn) != 0)
            {
                DrainWakePipe();
            }
            return ready > 0;
        }
        finally
        {
            if (readPrepared)
            {
                wl_display_cancel_read(_wlDisplay);
            }
        }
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
        if (_disposed || IsClosing || logicalWidth <= 0 || logicalHeight <= 0) return false;
        ApplyConfigureSize(logicalWidth, logicalHeight);
        return true;
    }

    public void Minimize()
    {
        if (_disposed || IsClosing || _xdgToplevel == 0 || !OperatingSystem.IsLinux()) return;
        _ = wl_proxy_marshal_array_flags(_xdgToplevel, XdgToplevelSetMinimizedOpcode, 0, 1, 0, null);
        _ = wl_display_flush(_wlDisplay);
        if (!IsMinimized)
        {
            IsMinimized = true;
            UpdateWindowState(WindowVisualState.Minimized);
            MinimizedStateChanged?.Invoke(true);
        }
    }

    public void Maximize()
    {
        if (_disposed || IsClosing || _xdgToplevel == 0 || !OperatingSystem.IsLinux()) return;
        _ = wl_proxy_marshal_array_flags(_xdgToplevel, XdgToplevelSetMaximizedOpcode, 0, 1, 0, null);
        _ = wl_display_flush(_wlDisplay);
        UpdateWindowState(WindowVisualState.Maximized);
    }

    public void Restore()
    {
        if (_disposed || IsClosing) return;
        if (_windowState == WindowVisualState.Maximized && _xdgToplevel != 0 && OperatingSystem.IsLinux())
        {
            _ = wl_proxy_marshal_array_flags(_xdgToplevel, XdgToplevelUnsetMaximizedOpcode, 0, 1, 0, null);
            _ = wl_display_flush(_wlDisplay);
        }
        if (IsMinimized)
        {
            IsMinimized = false;
            MinimizedStateChanged?.Invoke(false);
            PaintRequested?.Invoke();
        }
        UpdateWindowState(WindowVisualState.Normal);
    }

    public void ToggleMaximize()
    {
        if (IsMaximized) Restore();
        else Maximize();
    }

    public void BeginMoveDrag()
    {
        if (_disposed || IsClosing || _xdgToplevel == 0 || _wlSeat == 0 || _lastPointerSerial == 0u || !OperatingSystem.IsLinux()) return;
        var args = stackalloc WlArgument[2];
        args[0] = new WlArgument { Handle = _wlSeat };
        args[1] = new WlArgument { UIntValue = _lastPointerSerial };
        _ = wl_proxy_marshal_array_flags(_xdgToplevel, XdgToplevelMoveOpcode, 0, 1, 0, args);
        _ = wl_display_flush(_wlDisplay);
    }

    public void BeginResizeDrag(WindowResizeEdge edge)
    {
        if (_disposed || IsClosing || _xdgToplevel == 0 || _wlSeat == 0 || _lastPointerSerial == 0u || edge == WindowResizeEdge.None || !OperatingSystem.IsLinux()) return;
        var wlEdge = MapWaylandResizeEdge(edge);
        if (wlEdge == 0u) return;
        var args = stackalloc WlArgument[3];
        args[0] = new WlArgument { Handle = _wlSeat };
        args[1] = new WlArgument { UIntValue = _lastPointerSerial };
        args[2] = new WlArgument { UIntValue = wlEdge };
        _ = wl_proxy_marshal_array_flags(_xdgToplevel, XdgToplevelResizeOpcode, 0, 1, 0, args);
        _ = wl_display_flush(_wlDisplay);
    }

    /// <summary>Maps a <see cref="WindowResizeEdge"/> bitmask to the <c>xdg_toplevel_resize_edge</c> protocol value.</summary>
    public static uint MapWaylandResizeEdge(WindowResizeEdge edge)
    {
        uint res = 0u;
        if ((edge & WindowResizeEdge.Top) != 0) res |= 1u;
        if ((edge & WindowResizeEdge.Bottom) != 0) res |= 2u;
        if ((edge & WindowResizeEdge.Left) != 0) res |= 4u;
        if ((edge & WindowResizeEdge.Right) != 0) res |= 8u;
        return res;
    }

    private void UpdateWindowState(WindowVisualState next)
    {
        if (_windowState == next) return;
        _windowState = next;
        _ = MaximizeButtonNcHoverChanged;
        WindowStateChanged?.Invoke(next);
    }

    private void CommitSurface()
    {
        if (_wlSurface != 0)
        {
            _ = wl_proxy_marshal_array_flags(_wlSurface, WlSurfaceCommitOpcode, 0, 1, 0, null);
        }
    }

    private void ApplyConfigureSize(int logicalWidth, int logicalHeight)
    {
        if (logicalWidth > 0) _logicalWidth = logicalWidth;
        if (logicalHeight > 0) _logicalHeight = logicalHeight;

        var physW = Math.Max(1, (int)MathF.Round(_logicalWidth * ScaleFactor));
        var physH = Math.Max(1, (int)MathF.Round(_logicalHeight * ScaleFactor));
        if (physW != PhysicalWidth || physH != PhysicalHeight)
        {
            PhysicalWidth = physW;
            PhysicalHeight = physH;
            Resized?.Invoke(physW, physH, ScaleFactor);
            PaintRequested?.Invoke();
        }
    }

    private void HandleRegistryGlobal(uint name, string iface, uint version)
    {
        if (iface == "wl_compositor" && _wlCompositor == 0)
        {
            var wlCompIface = GetRequiredWaylandInterface("wl_compositor_interface");
            _wlCompositor = BindRegistryGlobal(name, "wl_compositor", Math.Min(version, 4u), wlCompIface);
        }
        else if (iface == "xdg_wm_base" && _xdgWmBase == 0)
        {
            _xdgWmBase = BindRegistryGlobal(name, "xdg_wm_base", Math.Min(version, 2u), s_xdgWmBaseInterface);
            if (_xdgWmBase != 0)
            {
                _xdgWmBaseListener = AllocateListenerTable(
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, void>)&OnXdgWmBasePing);
                _ = wl_proxy_add_listener(_xdgWmBase, _xdgWmBaseListener, _windowToken);
            }
        }
        else if (iface == "wl_seat" && _wlSeat == 0)
        {
            var seatIface = GetRequiredWaylandInterface("wl_seat_interface");
            _wlSeatVersion = Math.Min(version, MaxSupportedWlSeatVersion);
            _wlSeat = BindRegistryGlobal(name, "wl_seat", _wlSeatVersion, seatIface);
            if (_wlSeat != 0)
            {
                // Subscribe to wl_seat.capabilities before requesting wl_pointer/wl_keyboard so we never
                // trigger a missing_capability protocol error on seats without a pointer or keyboard.
                _seatListener = AllocateListenerTable(
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, void>)&OnSeatCapabilities,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte*, void>)&OnSeatName);
                _ = wl_proxy_add_listener(_wlSeat, _seatListener, _windowToken);
                TryBindDataDevice();
            }
        }
        else if (iface == "wl_data_device_manager" && _wlDataDeviceManager == 0)
        {
            if (NativeLibrary.TryGetExport(_waylandLib, "wl_data_device_manager_interface", out var mgrIface) && mgrIface != 0)
            {
                _wlDataDeviceManagerVersion = Math.Min(version, LinuxDragDropProtocol.MaxSupportedWlDataDeviceManagerVersion);
                _wlDataDeviceManager = BindRegistryGlobal(name, "wl_data_device_manager", _wlDataDeviceManagerVersion, mgrIface);
                TryBindDataDevice();
            }
        }
        else if (iface == WpAlphaModifierInterfaceName && _wpAlphaModifier == 0)
        {
            _wpAlphaModifier = BindRegistryGlobal(name, WpAlphaModifierInterfaceName, 1u, s_wpAlphaModifierInterface);
        }
        else if (iface == "wl_output" && _wlOutput == 0)
        {
            var outputIface = GetRequiredWaylandInterface("wl_output_interface");
            _wlOutput = BindRegistryGlobal(name, "wl_output", Math.Min(version, 2u), outputIface);
            if (_wlOutput != 0)
            {
                _outputListener = AllocateListenerTable(
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, int, int, int, int, int, byte*, byte*, int, void>)&OnOutputGeometry,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, int, int, int, void>)&OnOutputMode,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&OnOutputDone,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, int, void>)&OnOutputScale);
                _ = wl_proxy_add_listener(_wlOutput, _outputListener, _windowToken);
            }
        }
    }

    private nint BindRegistryGlobal(uint name, string ifaceName, uint version, nint wlInterfacePtr)
    {
        var maxBytes = Encoding.UTF8.GetByteCount(ifaceName) + 1;
        Span<byte> buf = stackalloc byte[maxBytes];
        var written = Encoding.UTF8.GetBytes(ifaceName.AsSpan(), buf);
        buf[written] = 0;

        fixed (byte* pName = buf)
        {
            var args = stackalloc WlArgument[4];
            args[0] = new WlArgument { UIntValue = name };
            args[1] = new WlArgument { Handle = (nint)pName };
            args[2] = new WlArgument { UIntValue = version };
            args[3] = default;
            return wl_proxy_marshal_array_flags(_wlRegistry, WlRegistryBindOpcode, wlInterfacePtr, version, 0, args);
        }
    }

    private nint GetRequiredWaylandInterface(string symbolName)
    {
        if (!NativeLibrary.TryGetExport(_waylandLib, symbolName, out var ptr) || ptr == 0)
        {
            throw new EntryPointNotFoundException($"Missing Wayland symbol '{symbolName}' in {LibWaylandClient}.");
        }
        return ptr;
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

    private static nint AllocateListenerTable(params ReadOnlySpan<nint> callbacks)
    {
        var table = (nint*)NativeMemory.Alloc((nuint)callbacks.Length, (nuint)sizeof(nint));
        for (var i = 0; i < callbacks.Length; i++)
        {
            table[i] = callbacks[i];
        }
        return (nint)table;
    }

    private static void FreeListenerTable(ref nint table)
    {
        if (table != 0)
        {
            NativeMemory.Free((void*)table);
            table = 0;
        }
    }

    private static void EnsureXdgInterfacesInitialized()
    {
        lock (s_xdgInterfaceLock)
        {
            if (s_xdgWmBaseInterface != 0) return;

            // Minimal unmanaged wl_interface descriptors for xdg-shell protocol (xdg_wm_base, xdg_surface, xdg_toplevel).
            // Layout matches struct wl_interface { const char* name; int version; int method_count; const wl_message* methods; int event_count; const wl_message* events; }.
            s_xdgWmBaseInterface = (nint)NativeMemory.AllocZeroed(1, (nuint)sizeof(WlInterface));
            s_xdgSurfaceInterface = (nint)NativeMemory.AllocZeroed(1, (nuint)sizeof(WlInterface));
            s_xdgToplevelInterface = (nint)NativeMemory.AllocZeroed(1, (nuint)sizeof(WlInterface));

            var nullTypes1 = AllocInterfaceArray(0);
            var nullTypes2 = AllocInterfaceArray(0, 0);
            var nullTypes3 = AllocInterfaceArray(0, 0, 0);
            var nullTypes4 = AllocInterfaceArray(0, 0, 0, 0);

            var wmMethods = (WlMessage*)NativeMemory.AllocZeroed(4, (nuint)sizeof(WlMessage));
            wmMethods[0] = MakeMessage("destroy", "", nullTypes1);
            wmMethods[1] = MakeMessage("create_positioner", "n", nullTypes1);
            wmMethods[2] = MakeMessage("get_xdg_surface", "no", AllocInterfaceArray(s_xdgSurfaceInterface, 0));
            wmMethods[3] = MakeMessage("pong", "u", nullTypes1);
            var wmEvents = (WlMessage*)NativeMemory.AllocZeroed(1, (nuint)sizeof(WlMessage));
            wmEvents[0] = MakeMessage("ping", "u", nullTypes1);

            *(WlInterface*)s_xdgWmBaseInterface = new WlInterface
            {
                Name = AllocUtf8("xdg_wm_base"),
                Version = 2,
                MethodCount = 4,
                Methods = wmMethods,
                EventCount = 1,
                Events = wmEvents
            };

            var surfMethods = (WlMessage*)NativeMemory.AllocZeroed(5, (nuint)sizeof(WlMessage));
            surfMethods[0] = MakeMessage("destroy", "", nullTypes1);
            surfMethods[1] = MakeMessage("get_toplevel", "n", AllocInterfaceArray(s_xdgToplevelInterface));
            surfMethods[2] = MakeMessage("get_popup", "n?oo", nullTypes3);
            surfMethods[3] = MakeMessage("set_window_geometry", "iiii", nullTypes4);
            surfMethods[4] = MakeMessage("ack_configure", "u", nullTypes1);
            var surfEvents = (WlMessage*)NativeMemory.AllocZeroed(1, (nuint)sizeof(WlMessage));
            surfEvents[0] = MakeMessage("configure", "u", nullTypes1);

            *(WlInterface*)s_xdgSurfaceInterface = new WlInterface
            {
                Name = AllocUtf8("xdg_surface"),
                Version = 2,
                MethodCount = 5,
                Methods = surfMethods,
                EventCount = 1,
                Events = surfEvents
            };

            var topMethods = (WlMessage*)NativeMemory.AllocZeroed(14, (nuint)sizeof(WlMessage));
            topMethods[0] = MakeMessage("destroy", "", nullTypes1);
            topMethods[1] = MakeMessage("set_parent", "?o", AllocInterfaceArray(s_xdgToplevelInterface));
            topMethods[2] = MakeMessage("set_title", "s", nullTypes1);
            topMethods[3] = MakeMessage("set_app_id", "s", nullTypes1);
            topMethods[4] = MakeMessage("show_window_menu", "ouii", nullTypes4);
            topMethods[5] = MakeMessage("move", "ou", nullTypes2);
            topMethods[6] = MakeMessage("resize", "ouu", nullTypes3);
            topMethods[7] = MakeMessage("set_max_size", "ii", nullTypes2);
            topMethods[8] = MakeMessage("set_min_size", "ii", nullTypes2);
            topMethods[9] = MakeMessage("set_maximized", "", nullTypes1);
            topMethods[10] = MakeMessage("unset_maximized", "", nullTypes1);
            topMethods[11] = MakeMessage("set_fullscreen", "?o", nullTypes1);
            topMethods[12] = MakeMessage("unset_fullscreen", "", nullTypes1);
            topMethods[13] = MakeMessage("set_minimized", "", nullTypes1);
            var topEvents = (WlMessage*)NativeMemory.AllocZeroed(2, (nuint)sizeof(WlMessage));
            topEvents[0] = MakeMessage("configure", "iia", nullTypes3);
            topEvents[1] = MakeMessage("close", "", nullTypes1);

            *(WlInterface*)s_xdgToplevelInterface = new WlInterface
            {
                Name = AllocUtf8("xdg_toplevel"),
                Version = 2,
                MethodCount = 14,
                Methods = topMethods,
                EventCount = 2,
                Events = topEvents
            };

            // Minimal unmanaged wl_interface descriptors for Wayland staging alpha-modifier-v1 protocol.
            s_wpAlphaModifierInterface = (nint)NativeMemory.AllocZeroed(1, (nuint)sizeof(WlInterface));
            s_wpAlphaModifierSurfaceInterface = (nint)NativeMemory.AllocZeroed(1, (nuint)sizeof(WlInterface));

            var alphaSurfaceMethods = (WlMessage*)NativeMemory.AllocZeroed(2, (nuint)sizeof(WlMessage));
            alphaSurfaceMethods[0] = MakeMessage("destroy", "", nullTypes1);
            alphaSurfaceMethods[1] = MakeMessage("set_multiplier", "u", nullTypes1);
            *(WlInterface*)s_wpAlphaModifierSurfaceInterface = new WlInterface
            {
                Name = AllocUtf8(WpAlphaModifierSurfaceInterfaceName),
                Version = 1,
                MethodCount = 2,
                Methods = alphaSurfaceMethods,
                EventCount = 0,
                Events = null
            };

            var alphaManagerMethods = (WlMessage*)NativeMemory.AllocZeroed(2, (nuint)sizeof(WlMessage));
            alphaManagerMethods[0] = MakeMessage("destroy", "", nullTypes1);
            alphaManagerMethods[1] = MakeMessage("get_surface", "no", AllocInterfaceArray(s_wpAlphaModifierSurfaceInterface, 0));
            *(WlInterface*)s_wpAlphaModifierInterface = new WlInterface
            {
                Name = AllocUtf8(WpAlphaModifierInterfaceName),
                Version = 1,
                MethodCount = 2,
                Methods = alphaManagerMethods,
                EventCount = 0,
                Events = null
            };
        }
    }

    internal static (string ManagerName, int ManagerMethods, int ManagerEvents, string GetSurfaceSig, string SurfaceName, int SurfaceMethods, int SurfaceEvents, string SetMultiplierSig)
        InspectAlphaModifierDescriptorsForTest()
    {
        EnsureXdgInterfacesInitialized();
        var mgr = *(WlInterface*)s_wpAlphaModifierInterface;
        var surf = *(WlInterface*)s_wpAlphaModifierSurfaceInterface;
        return (
            Marshal.PtrToStringUTF8((nint)mgr.Name) ?? string.Empty,
            mgr.MethodCount,
            mgr.EventCount,
            Marshal.PtrToStringUTF8((nint)mgr.Methods[WpAlphaModifierGetSurfaceOpcode].Signature) ?? string.Empty,
            Marshal.PtrToStringUTF8((nint)surf.Name) ?? string.Empty,
            surf.MethodCount,
            surf.EventCount,
            Marshal.PtrToStringUTF8((nint)surf.Methods[WpAlphaModifierSurfaceSetMultiplierOpcode].Signature) ?? string.Empty);
    }

    private static WlMessage MakeMessage(string name, string signature, nint* types) => new()
    {
        Name = AllocUtf8(name),
        Signature = AllocUtf8(signature),
        Types = types
    };

    private static byte* AllocUtf8(string text)
    {
        var byteCount = Encoding.UTF8.GetByteCount(text);
        var ptr = (byte*)NativeMemory.Alloc((nuint)(byteCount + 1));
        _ = Encoding.UTF8.GetBytes(text.AsSpan(), new Span<byte>(ptr, byteCount));
        ptr[byteCount] = 0;
        return ptr;
    }

    private static nint* AllocInterfaceArray(params ReadOnlySpan<nint> interfaces)
    {
        var ptr = (nint*)NativeMemory.Alloc((nuint)interfaces.Length, (nuint)sizeof(nint));
        for (var i = 0; i < interfaces.Length; i++)
        {
            ptr[i] = interfaces[i];
        }
        return ptr;
    }

    private void ApplySeatCapabilities(uint capabilities)
    {
        if (_wlSeat == 0) return;

        var (createPointer, destroyPointer, createKeyboard, destroyKeyboard) =
            EvaluateSeatCapabilities(capabilities, _wlPointer != 0, _wlKeyboard != 0);

        if (createPointer)
        {
            var ptrIface = GetRequiredWaylandInterface("wl_pointer_interface");
            var ptrArgs = stackalloc WlArgument[1];
            ptrArgs[0] = default;
            _wlPointer = wl_proxy_marshal_array_flags(_wlSeat, WlSeatGetPointerOpcode, ptrIface, _wlSeatVersion, 0, ptrArgs);
            if (_wlPointer != 0)
            {
                // Complete wl_pointer v5 listener table (all 9 slots: enter..axis_discrete) to prevent OOB vtable calls.
                _pointerListener = AllocateListenerTable(
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, nint, int, int, void>)&OnPointerEnter,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, nint, void>)&OnPointerLeave,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, int, int, void>)&OnPointerMotion,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, uint, uint, uint, void>)&OnPointerButton,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, uint, int, void>)&OnPointerAxis,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&OnPointerFrame,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, void>)&OnPointerAxisSource,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, uint, void>)&OnPointerAxisStop,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, int, void>)&OnPointerAxisDiscrete);
                _ = wl_proxy_add_listener(_wlPointer, _pointerListener, _windowToken);
            }
        }
        else if (destroyPointer)
        {
            ReleasePointerProxy();
        }

        if (createKeyboard)
        {
            var kbIface = GetRequiredWaylandInterface("wl_keyboard_interface");
            var kbArgs = stackalloc WlArgument[1];
            kbArgs[0] = default;
            _wlKeyboard = wl_proxy_marshal_array_flags(_wlSeat, WlSeatGetKeyboardOpcode, kbIface, _wlSeatVersion, 0, kbArgs);
            if (_wlKeyboard != 0)
            {
                // Complete wl_keyboard v5 listener table (all 6 slots: keymap..repeat_info) to prevent OOB vtable calls.
                _keyboardListener = AllocateListenerTable(
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, int, uint, void>)&OnKeyboardKeymap,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, nint, nint, void>)&OnKeyboardEnter,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, nint, void>)&OnKeyboardLeave,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, uint, uint, uint, void>)&OnKeyboardKey,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, uint, uint, uint, uint, void>)&OnKeyboardModifiers,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, int, int, void>)&OnKeyboardRepeatInfo);
                _ = wl_proxy_add_listener(_wlKeyboard, _keyboardListener, _windowToken);
            }
        }
        else if (destroyKeyboard)
        {
            ReleaseKeyboardProxy();
        }
    }

    private void ReleasePointerProxy()
    {
        if (_wlPointer != 0)
        {
            if (_wlSeatVersion >= 3u)
            {
                _ = wl_proxy_marshal_array_flags(_wlPointer, WlPointerReleaseOpcode, 0, _wlSeatVersion, WlMarshalFlagDestroy, null);
            }
            else
            {
                wl_proxy_destroy(_wlPointer);
            }
            _wlPointer = 0;
        }
        FreeListenerTable(ref _pointerListener);
    }

    private void ReleaseKeyboardProxy()
    {
        if (_wlKeyboard != 0)
        {
            if (_wlSeatVersion >= 3u)
            {
                _ = wl_proxy_marshal_array_flags(_wlKeyboard, WlKeyboardReleaseOpcode, 0, _wlSeatVersion, WlMarshalFlagDestroy, null);
            }
            else
            {
                wl_proxy_destroy(_wlKeyboard);
            }
            _wlKeyboard = 0;
        }
        FreeListenerTable(ref _keyboardListener);
    }

    private const uint WlSurfaceSetBufferScaleOpcode = 8;
    private const uint XdgToplevelStateMaximized = 1;
    private const uint XdgToplevelStateFullscreen = 2;
    private const uint XdgToplevelStateActivated = 4;

    /// <summary>
    /// Wayland compositors disallow unauthenticated client-initiated window activation without a compositor-issued
    /// <c>xdg_activation_v1</c> serial token; reports <see langword="false"/> honestly.
    /// </summary>
    public bool TryActivate() => false;

    private void SetActiveState(bool active)
    {
        if (_isActive == active) return;
        _isActive = active;
        ActivatedChanged?.Invoke(active);
    }

    internal static (WindowVisualState State, bool IsActivated) DecodeXdgToplevelStates(ReadOnlySpan<uint> states)
    {
        var isMax = false;
        var isFull = false;
        var isActivated = false;
        for (var i = 0; i < states.Length; i++)
        {
            var s = states[i];
            if (s == XdgToplevelStateFullscreen) isFull = true;
            else if (s == XdgToplevelStateMaximized) isMax = true;
            else if (s == XdgToplevelStateActivated) isActivated = true;
        }
        var visual = isFull ? WindowVisualState.FullScreen : (isMax ? WindowVisualState.Maximized : WindowVisualState.Normal);
        return (visual, isActivated);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlArray
    {
        public nuint Size;
        public nuint Alloc;
        public uint* Data;
    }

    private void ApplySurfaceBufferScale(int integerScale)
    {
        if (_wlSurface == 0 || integerScale <= 0) return;
        var args = stackalloc WlArgument[1];
        args[0] = new WlArgument { IntValue = integerScale };
        _ = wl_proxy_marshal_array_flags(_wlSurface, WlSurfaceSetBufferScaleOpcode, 0, 3, 0, args);
        CommitSurface();
    }

    private void ApplyToplevelStates(nint statesPtr)
    {
        if (statesPtr == 0) return;
        var arr = (WlArray*)statesPtr;
        if (arr->Data == null || arr->Size < sizeof(uint))
        {
            UpdateWindowState(WindowVisualState.Normal);
            SetActiveState(false);
            return;
        }

        var count = (int)(arr->Size / (nuint)sizeof(uint));
        var (visual, isActivated) = DecodeXdgToplevelStates(new ReadOnlySpan<uint>(arr->Data, count));
        UpdateWindowState(visual);
        SetActiveState(isActivated);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnRegistryGlobal(nint data, nint registry, uint name, byte* ifacePtr, uint version)
    {
        try
        {
            if (!s_windows.TryGet(data, out var win) || win is null || ifacePtr == null) return;
            var iface = Marshal.PtrToStringUTF8((nint)ifacePtr);
            if (!string.IsNullOrEmpty(iface))
            {
                win.HandleRegistryGlobal(name, iface, version);
            }
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnRegistryGlobalRemove(nint data, nint registry, uint name) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnSeatCapabilities(nint data, nint seat, uint capabilities)
    {
        try
        {
            if (s_windows.TryGet(data, out var win) && win is not null)
            {
                win.ApplySeatCapabilities(capabilities);
            }
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnSeatName(nint data, nint seat, byte* name) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnXdgWmBasePing(nint data, nint wmBase, uint serial)
    {
        try
        {
            var args = stackalloc WlArgument[1];
            args[0] = new WlArgument { UIntValue = serial };
            _ = wl_proxy_marshal_array_flags(wmBase, XdgWmBasePongOpcode, 0, 1, 0, args);
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnXdgSurfaceConfigure(nint data, nint xdgSurface, uint serial)
    {
        try
        {
            var args = stackalloc WlArgument[1];
            args[0] = new WlArgument { UIntValue = serial };
            _ = wl_proxy_marshal_array_flags(xdgSurface, XdgSurfaceAckConfigureOpcode, 0, 1, 0, args);
            if (s_windows.TryGet(data, out var win) && win is not null)
            {
                win.CommitSurface();
                Volatile.Write(ref win._initialConfigureAcked, 1);
                win.PaintRequested?.Invoke();
            }
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnXdgToplevelConfigure(nint data, nint toplevel, int width, int height, nint states)
    {
        try
        {
            if (!s_windows.TryGet(data, out var win) || win is null) return;
            win.ApplyToplevelStates(states);
            if (width > 0 && height > 0)
            {
                win.ApplyConfigureSize(width, height);
            }
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnXdgToplevelClose(nint data, nint toplevel)
    {
        try
        {
            if (s_windows.TryGet(data, out var win) && win is not null)
            {
                _ = win.TryRequestClose(WindowCloseReason.User);
            }
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPointerEnter(nint data, nint pointer, uint serial, nint surface, int sx, int sy)
    {
        try
        {
            if (s_windows.TryGet(data, out var win) && win is not null)
            {
                win._pointerLogicalX = sx / 256f;
                win._pointerLogicalY = sy / 256f;
            }
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPointerLeave(nint data, nint pointer, uint serial, nint surface) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPointerMotion(nint data, nint pointer, uint time, int sx, int sy)
    {
        try
        {
            if (!s_windows.TryGet(data, out var win) || win is null) return;
            win._pointerLogicalX = sx / 256f;
            win._pointerLogicalY = sy / 256f;
            if (win.CursorResolver is { } resolver)
            {
                win.SetCursor(resolver());
            }
            win.PointerMoved?.Invoke(win._pointerLogicalX, win._pointerLogicalY);
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPointerButton(nint data, nint pointer, uint serial, uint time, uint button, uint state)
    {
        try
        {
            if (!s_windows.TryGet(data, out var win) || win is null || button != BtnLeft) return;
            win._lastPointerSerial = serial;

            if (state == WlPointerButtonPressed)
            {
                var dt = unchecked(time - win._lastClickTimeMs);
                var isDouble = win._lastClickTimeMs != 0
                    && dt <= DoubleClickThresholdMs
                    && MathF.Abs(win._pointerLogicalX - win._lastClickX) <= 4f
                    && MathF.Abs(win._pointerLogicalY - win._lastClickY) <= 4f;
                win._lastClickTimeMs = time;
                win._lastClickX = win._pointerLogicalX;
                win._lastClickY = win._pointerLogicalY;

                if (isDouble)
                {
                    win.PointerDoubleClick?.Invoke(win._pointerLogicalX, win._pointerLogicalY);
                }
                else
                {
                    win.PointerDown?.Invoke(win._pointerLogicalX, win._pointerLogicalY);
                }
            }
            else if (state == WlPointerButtonReleased)
            {
                win.PointerUp?.Invoke(win._pointerLogicalX, win._pointerLogicalY);
            }
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPointerAxis(nint data, nint pointer, uint time, uint axis, int valueFixed)
    {
        try
        {
            if (!s_windows.TryGet(data, out var win) || win is null) return;
            var wheel = LinuxKeyMap.DecodeWaylandAxisScroll(axis, valueFixed / 256.0, win._pointerLogicalX, win._pointerLogicalY);
            win.MouseWheel?.Invoke(wheel);
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPointerFrame(nint data, nint pointer) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPointerAxisSource(nint data, nint pointer, uint axisSource) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPointerAxisStop(nint data, nint pointer, uint time, uint axis) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPointerAxisDiscrete(nint data, nint pointer, uint axis, int discrete) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnKeyboardKeymap(nint data, nint keyboard, uint format, int fd, uint size)
    {
        try
        {
            if (fd >= 0) _ = close(fd);
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnKeyboardEnter(nint data, nint keyboard, uint serial, nint surface, nint keys) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnKeyboardLeave(nint data, nint keyboard, uint serial, nint surface) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnKeyboardKey(nint data, nint keyboard, uint serial, uint time, uint key, uint state)
    {
        try
        {
            if (!s_windows.TryGet(data, out var win) || win is null || state != WlKeyboardKeyPressed) return;
            var vk = LinuxKeyMap.MapEvdevKeyCode(key);
            if (vk != VirtualKey.None)
            {
                win.VirtualKeyDown?.Invoke(vk, win._activeModifiers);
                var legacy = DesktopKeyMapper.ToDesktopKey(vk);
                if (legacy != DesktopKey.Unknown)
                {
                    win.KeyDown?.Invoke(legacy);
                }
            }
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnKeyboardModifiers(nint data, nint keyboard, uint serial, uint modsDepressed, uint modsLatched, uint modsLocked, uint group)
    {
        try
        {
            if (s_windows.TryGet(data, out var win) && win is not null)
            {
                win._activeModifiers = LinuxKeyMap.MapXkbModifiers(modsDepressed);
            }
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnKeyboardRepeatInfo(nint data, nint keyboard, int rate, int delay) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnOutputGeometry(nint data, nint output, int x, int y, int physW, int physH, int subpixel, byte* make, byte* model, int transform) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnOutputMode(nint data, nint output, uint flags, int width, int height, int refresh) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnOutputDone(nint data, nint output) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnOutputScale(nint data, nint output, int factor)
    {
        try
        {
            if (!s_windows.TryGet(data, out var win) || win is null || factor <= 0) return;
            var nextScale = LinuxKeyMap.ComputeWaylandScaleFactor(factor);
            if (MathF.Abs(nextScale - win.ScaleFactor) > 0.001f)
            {
                win.ScaleFactor = nextScale;
                win.ApplySurfaceBufferScale(factor);
                win.DpiChanged?.Invoke(nextScale);
                win.ApplyConfigureSize(win._logicalWidth, win._logicalHeight);
            }
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    private sealed class WaylandDataOfferState
    {
        public List<string> MimeTypes { get; } = new(4);
        public uint SourceActions { get; set; } = LinuxDragDropProtocol.WlDndActionCopy;
        public uint CurrentAction { get; set; } = LinuxDragDropProtocol.WlDndActionCopy;
    }

    private void TryBindDataDevice()
    {
        if (_wlDataDevice != 0 || _wlDataDeviceManager == 0 || _wlSeat == 0 || !OperatingSystem.IsLinux()) return;
        if (!NativeLibrary.TryGetExport(_waylandLib, "wl_data_device_interface", out var devIface) || devIface == 0) return;

        var args = stackalloc WlArgument[2];
        args[0] = default;
        args[1] = new WlArgument { Handle = _wlSeat };
        _wlDataDevice = wl_proxy_marshal_array_flags(
            _wlDataDeviceManager,
            LinuxDragDropProtocol.WlDataDeviceManagerGetDataDeviceOpcode,
            devIface,
            _wlDataDeviceManagerVersion,
            0,
            args);
        if (_wlDataDevice == 0) return;

        _dataOfferListener = AllocateListenerTable(
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte*, void>)&OnDataOfferMime,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, void>)&OnDataOfferSourceActions,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, void>)&OnDataOfferAction);

        _dataDeviceListener = AllocateListenerTable(
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&OnDataDeviceOffer,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, nint, int, int, nint, void>)&OnDataDeviceEnter,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&OnDataDeviceLeave,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, int, int, void>)&OnDataDeviceMotion,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&OnDataDeviceDrop,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&OnDataDeviceSelection);

        _ = wl_proxy_add_listener(_wlDataDevice, _dataDeviceListener, _windowToken);
    }

    private void SendOfferAccept(nint offer, uint serial, string? mimeType)
    {
        if (offer == 0 || !OperatingSystem.IsLinux()) return;
        if (mimeType is null)
        {
            var args = stackalloc WlArgument[2];
            args[0] = new WlArgument { UIntValue = serial };
            args[1] = new WlArgument { Handle = 0 };
            _ = wl_proxy_marshal_array_flags(offer, LinuxDragDropProtocol.WlDataOfferAcceptOpcode, 0, _wlDataDeviceManagerVersion, 0, args);
            return;
        }

        var maxBytes = Encoding.UTF8.GetByteCount(mimeType) + 1;
        Span<byte> buf = maxBytes <= 128 ? stackalloc byte[maxBytes] : new byte[maxBytes];
        var written = Encoding.UTF8.GetBytes(mimeType.AsSpan(), buf);
        buf[written] = 0;
        fixed (byte* pMime = buf)
        {
            var args = stackalloc WlArgument[2];
            args[0] = new WlArgument { UIntValue = serial };
            args[1] = new WlArgument { Handle = (nint)pMime };
            _ = wl_proxy_marshal_array_flags(offer, LinuxDragDropProtocol.WlDataOfferAcceptOpcode, 0, _wlDataDeviceManagerVersion, 0, args);
        }
    }

    private void SendOfferActions(nint offer, uint dndActions, uint preferredAction)
    {
        if (offer == 0 || _wlDataDeviceManagerVersion < 3u || !OperatingSystem.IsLinux()) return;
        var args = stackalloc WlArgument[2];
        args[0] = new WlArgument { UIntValue = dndActions };
        args[1] = new WlArgument { UIntValue = preferredAction };
        _ = wl_proxy_marshal_array_flags(offer, LinuxDragDropProtocol.WlDataOfferSetActionsOpcode, 0, _wlDataDeviceManagerVersion, 0, args);
    }

    private byte[] ReadOfferPayload(nint offer, string mimeType)
    {
        if (offer == 0 || !OperatingSystem.IsLinux()) return Array.Empty<byte>();
        var pipeFds = stackalloc int[2];
        if (pipe(pipeFds) != 0) return Array.Empty<byte>();

        var readFd = pipeFds[0];
        var writeFd = pipeFds[1];
        try
        {
            var maxBytes = Encoding.UTF8.GetByteCount(mimeType) + 1;
            Span<byte> mimeBuf = maxBytes <= 128 ? stackalloc byte[maxBytes] : new byte[maxBytes];
            var written = Encoding.UTF8.GetBytes(mimeType.AsSpan(), mimeBuf);
            mimeBuf[written] = 0;
            fixed (byte* pMime = mimeBuf)
            {
                var args = stackalloc WlArgument[2];
                args[0] = new WlArgument { Handle = (nint)pMime };
                args[1] = new WlArgument { Fd = writeFd };
                _ = wl_proxy_marshal_array_flags(offer, LinuxDragDropProtocol.WlDataOfferReceiveOpcode, 0, _wlDataDeviceManagerVersion, 0, args);
            }
            _ = wl_display_flush(_wlDisplay);
            _ = close(writeFd);
            writeFd = -1;

            using var ms = new MemoryStream(512);
            var chunk = stackalloc byte[4096];
            var pfd = new LinuxPollFd { Fd = readFd, Events = PollIn };
            while (ms.Length < 1024 * 1024)
            {
                var ready = poll(&pfd, 1, 250);
                if (ready <= 0) break;
                var n = read(readFd, chunk, 4096);
                if (n <= 0) break;
                ms.Write(new ReadOnlySpan<byte>(chunk, (int)n));
            }
            return ms.ToArray();
        }
        finally
        {
            if (writeFd >= 0) _ = close(writeFd);
            if (readFd >= 0) _ = close(readFd);
        }
    }

    private void DestroyOfferProxy(nint offer)
    {
        if (offer == 0) return;
        _ = _pendingOffers.Remove(offer);
        if (OperatingSystem.IsLinux())
        {
            _ = wl_proxy_marshal_array_flags(offer, LinuxDragDropProtocol.WlDataOfferDestroyOpcode, 0, _wlDataDeviceManagerVersion, WlMarshalFlagDestroy, null);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDataOfferMime(nint data, nint offer, byte* mimeType)
    {
        try
        {
            if (!s_windows.TryGet(data, out var win) || win is null || offer == 0 || mimeType == null) return;
            var mime = Marshal.PtrToStringUTF8((nint)mimeType);
            if (!string.IsNullOrEmpty(mime) && win._pendingOffers.TryGetValue(offer, out var state))
            {
                state.MimeTypes.Add(mime);
            }
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDataOfferSourceActions(nint data, nint offer, uint sourceActions)
    {
        try
        {
            if (s_windows.TryGet(data, out var win) && win is not null && win._pendingOffers.TryGetValue(offer, out var state))
            {
                state.SourceActions = sourceActions;
            }
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDataOfferAction(nint data, nint offer, uint dndAction)
    {
        try
        {
            if (s_windows.TryGet(data, out var win) && win is not null && win._pendingOffers.TryGetValue(offer, out var state))
            {
                state.CurrentAction = dndAction;
            }
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDataDeviceOffer(nint data, nint device, nint offer)
    {
        try
        {
            if (!s_windows.TryGet(data, out var win) || win is null || offer == 0) return;
            win._pendingOffers[offer] = new WaylandDataOfferState();
            if (win._dataOfferListener != 0)
            {
                _ = wl_proxy_add_listener(offer, win._dataOfferListener, win._windowToken);
            }
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDataDeviceEnter(nint data, nint device, uint serial, nint surface, int xFixed, int yFixed, nint offer)
    {
        try
        {
            if (!s_windows.TryGet(data, out var win) || win is null || offer == 0) return;
            if (win._activeDragOffer != 0 && win._activeDragOffer != offer)
            {
                win.DestroyOfferProxy(win._activeDragOffer);
            }
            win._activeDragOffer = offer;
            win._activeDragSerial = serial;
            win._dragLogicalX = xFixed / 256f;
            win._dragLogicalY = yFixed / 256f;

            _ = win._pendingOffers.TryGetValue(offer, out var state);
            var preferredMime = LinuxDragDropProtocol.SelectPreferredMimeType(state?.MimeTypes);
            var allowed = LinuxDragDropProtocol.FromWaylandDndActions(state?.SourceActions ?? LinuxDragDropProtocol.WlDndActionCopy);
            if (allowed == DragDropEffect.None) allowed = DragDropEffect.Copy;

            var transfer = string.Equals(preferredMime, LinuxDragDropProtocol.MimeUriList, StringComparison.OrdinalIgnoreCase)
                ? DragDataTransfer.CreateExternalFiles([new DroppedFile(string.Empty, string.Empty)], allowed)
                : new DragDataTransfer(DragDropOrigin.ExternalOs, NodeId.None, allowed);
            var args = new ExternalDragEventArgs(ExternalDragPhase.Enter, win._dragLogicalX, win._dragLogicalY, transfer, win._activeModifiers);
            win.ExternalDragDrop?.Invoke(args);

            var wlAction = LinuxDragDropProtocol.ToWaylandDndAction(args.ResultEffect);
            win.SendOfferAccept(offer, serial, args.ResultEffect != DragDropEffect.None ? preferredMime : null);
            win.SendOfferActions(offer, wlAction, wlAction);
            _ = wl_display_flush(win._wlDisplay);
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDataDeviceLeave(nint data, nint device)
    {
        try
        {
            if (!s_windows.TryGet(data, out var win) || win is null) return;
            var offer = win._activeDragOffer;
            win._activeDragOffer = 0;
            if (offer != 0)
            {
                win.ExternalDragDrop?.Invoke(new ExternalDragEventArgs(ExternalDragPhase.Leave, 0f, 0f, new DragDataTransfer(DragDropOrigin.ExternalOs)));
                win.DestroyOfferProxy(offer);
            }
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDataDeviceMotion(nint data, nint device, uint time, int xFixed, int yFixed)
    {
        try
        {
            if (!s_windows.TryGet(data, out var win) || win is null || win._activeDragOffer == 0) return;
            win._dragLogicalX = xFixed / 256f;
            win._dragLogicalY = yFixed / 256f;

            _ = win._pendingOffers.TryGetValue(win._activeDragOffer, out var state);
            var preferredMime = LinuxDragDropProtocol.SelectPreferredMimeType(state?.MimeTypes);
            var allowed = LinuxDragDropProtocol.FromWaylandDndActions(state?.SourceActions ?? LinuxDragDropProtocol.WlDndActionCopy);
            if (allowed == DragDropEffect.None) allowed = DragDropEffect.Copy;

            var transfer = string.Equals(preferredMime, LinuxDragDropProtocol.MimeUriList, StringComparison.OrdinalIgnoreCase)
                ? DragDataTransfer.CreateExternalFiles([new DroppedFile(string.Empty, string.Empty)], allowed)
                : new DragDataTransfer(DragDropOrigin.ExternalOs, NodeId.None, allowed);
            var args = new ExternalDragEventArgs(ExternalDragPhase.Over, win._dragLogicalX, win._dragLogicalY, transfer, win._activeModifiers);
            win.ExternalDragDrop?.Invoke(args);

            var wlAction = LinuxDragDropProtocol.ToWaylandDndAction(args.ResultEffect);
            win.SendOfferAccept(win._activeDragOffer, win._activeDragSerial, args.ResultEffect != DragDropEffect.None ? preferredMime : null);
            win.SendOfferActions(win._activeDragOffer, wlAction, wlAction);
            _ = wl_display_flush(win._wlDisplay);
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDataDeviceDrop(nint data, nint device)
    {
        try
        {
            if (!s_windows.TryGet(data, out var win) || win is null || win._activeDragOffer == 0) return;
            var offer = win._activeDragOffer;
            win._activeDragOffer = 0;

            _ = win._pendingOffers.TryGetValue(offer, out var state);
            var preferredMime = LinuxDragDropProtocol.SelectPreferredMimeType(state?.MimeTypes);
            var allowed = LinuxDragDropProtocol.FromWaylandDndActions(state?.SourceActions ?? LinuxDragDropProtocol.WlDndActionCopy);
            if (allowed == DragDropEffect.None) allowed = DragDropEffect.Copy;

            if (preferredMime is not null)
            {
                var rawBytes = win.ReadOfferPayload(offer, preferredMime);
                var transfer = LinuxDragDropProtocol.DecodePayload(preferredMime, rawBytes, allowed);
                var args = new ExternalDragEventArgs(ExternalDragPhase.Drop, win._dragLogicalX, win._dragLogicalY, transfer, win._activeModifiers);
                win.ExternalDragDrop?.Invoke(args);
                if (args.ResultEffect != DragDropEffect.None && win._wlDataDeviceManagerVersion >= 3u)
                {
                    _ = wl_proxy_marshal_array_flags(offer, LinuxDragDropProtocol.WlDataOfferFinishOpcode, 0, win._wlDataDeviceManagerVersion, 0, null);
                }
            }

            win.DestroyOfferProxy(offer);
            _ = wl_display_flush(win._wlDisplay);
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDataDeviceSelection(nint data, nint device, nint offer)
    {
        try
        {
            if (!s_windows.TryGet(data, out var win) || win is null) return;
            // Selection offers are handled by LinuxClipboard; release any unused offer proxy to avoid leaks.
            if (offer != 0 && offer != win._activeDragOffer)
            {
                win.DestroyOfferProxy(offer);
            }
        }
        catch { /* Never propagate managed exceptions across Wayland C ABI boundaries. */ }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        IsClosing = true;

        if (Interlocked.Exchange(ref _destroyingNotified, 1) == 0)
        {
            Destroying?.Invoke();
        }
        SetActiveState(false);

        _ = s_windows.TryUnregister(_windowToken);

        if (OperatingSystem.IsLinux())
        {
            if (_xdgToplevel != 0)
            {
                _ = wl_proxy_marshal_array_flags(_xdgToplevel, XdgToplevelDestroyOpcode, 0, 1, WlMarshalFlagDestroy, null);
                _xdgToplevel = 0;
            }
            if (_xdgSurface != 0)
            {
                _ = wl_proxy_marshal_array_flags(_xdgSurface, XdgSurfaceDestroyOpcode, 0, 1, WlMarshalFlagDestroy, null);
                _xdgSurface = 0;
            }
            if (_wpAlphaModifierSurface != 0)
            {
                _ = wl_proxy_marshal_array_flags(_wpAlphaModifierSurface, WpAlphaModifierSurfaceDestroyOpcode, 0, 1, WlMarshalFlagDestroy, null);
                _wpAlphaModifierSurface = 0;
            }
            if (_wlSurface != 0)
            {
                _ = wl_proxy_marshal_array_flags(_wlSurface, WlSurfaceDestroyOpcode, 0, 1, WlMarshalFlagDestroy, null);
                _wlSurface = 0;
            }
            ReleasePointerProxy();
            ReleaseKeyboardProxy();
            if (_pendingOffers.Count > 0)
            {
                foreach (var offerPtr in _pendingOffers.Keys.ToArray())
                {
                    DestroyOfferProxy(offerPtr);
                }
                _pendingOffers.Clear();
            }
            _activeDragOffer = 0;
            if (_wlDataDevice != 0)
            {
                if (_wlDataDeviceManagerVersion >= 2u)
                {
                    _ = wl_proxy_marshal_array_flags(_wlDataDevice, LinuxDragDropProtocol.WlDataDeviceReleaseOpcode, 0, _wlDataDeviceManagerVersion, WlMarshalFlagDestroy, null);
                }
                else
                {
                    wl_proxy_destroy(_wlDataDevice);
                }
                _wlDataDevice = 0;
            }
            if (_wlDataDeviceManager != 0) { wl_proxy_destroy(_wlDataDeviceManager); _wlDataDeviceManager = 0; }
            if (_wlSeat != 0) { wl_proxy_destroy(_wlSeat); _wlSeat = 0; }
            if (_wlOutput != 0) { wl_proxy_destroy(_wlOutput); _wlOutput = 0; }
            if (_xdgWmBase != 0)
            {
                _ = wl_proxy_marshal_array_flags(_xdgWmBase, XdgWmBaseDestroyOpcode, 0, 1, WlMarshalFlagDestroy, null);
                _xdgWmBase = 0;
            }
            if (_wpAlphaModifier != 0)
            {
                _ = wl_proxy_marshal_array_flags(_wpAlphaModifier, WpAlphaModifierDestroyOpcode, 0, 1, WlMarshalFlagDestroy, null);
                _wpAlphaModifier = 0;
            }
            if (_wlCompositor != 0) { wl_proxy_destroy(_wlCompositor); _wlCompositor = 0; }
            if (_wlRegistry != 0) { wl_proxy_destroy(_wlRegistry); _wlRegistry = 0; }
            if (_wlDisplay != 0) { wl_display_disconnect(_wlDisplay); _wlDisplay = 0; }
            if (_wakeReadFd >= 0) _ = close(_wakeReadFd);
            if (_wakeWriteFd >= 0) _ = close(_wakeWriteFd);
        }

        FreeListenerTable(ref _registryListener);
        FreeListenerTable(ref _seatListener);
        FreeListenerTable(ref _xdgWmBaseListener);
        FreeListenerTable(ref _xdgSurfaceListener);
        FreeListenerTable(ref _xdgToplevelListener);
        FreeListenerTable(ref _pointerListener);
        FreeListenerTable(ref _keyboardListener);
        FreeListenerTable(ref _outputListener);
        FreeListenerTable(ref _dataDeviceListener);
        FreeListenerTable(ref _dataOfferListener);

        if (_waylandLib != 0)
        {
            NativeLibrary.Free(_waylandLib);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlMessage
    {
        public byte* Name;
        public byte* Signature;
        public nint* Types;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlInterface
    {
        public byte* Name;
        public int Version;
        public int MethodCount;
        public WlMessage* Methods;
        public int EventCount;
        public WlMessage* Events;
    }

    [LibraryImport(LibWaylandClient)]
    private static partial nint wl_display_connect(byte* name);

    [LibraryImport(LibWaylandClient)]
    private static partial void wl_display_disconnect(nint display);

    [LibraryImport(LibWaylandClient)]
    private static partial int wl_display_dispatch(nint display);

    [LibraryImport(LibWaylandClient)]
    private static partial int wl_display_dispatch_pending(nint display);

    [LibraryImport(LibWaylandClient)]
    private static partial int wl_display_prepare_read(nint display);

    [LibraryImport(LibWaylandClient)]
    private static partial int wl_display_read_events(nint display);

    [LibraryImport(LibWaylandClient)]
    private static partial void wl_display_cancel_read(nint display);

    [LibraryImport(LibWaylandClient)]
    private static partial int wl_display_flush(nint display);

    [LibraryImport(LibWaylandClient)]
    private static partial int wl_display_roundtrip(nint display);

    [LibraryImport(LibWaylandClient)]
    private static partial int wl_display_get_fd(nint display);

    [LibraryImport(LibWaylandClient)]
    private static partial nint wl_proxy_marshal_array_flags(
        nint proxy,
        uint opcode,
        nint wlInterface,
        uint version,
        uint flags,
        WlArgument* args);

    [LibraryImport(LibWaylandClient)]
    private static partial int wl_proxy_add_listener(nint proxy, nint implementation, nint data);

    [LibraryImport(LibWaylandClient)]
    private static partial void wl_proxy_destroy(nint proxy);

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

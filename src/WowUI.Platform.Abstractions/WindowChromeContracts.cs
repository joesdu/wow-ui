using WowUI.Core;

namespace WowUI.Platform.Abstractions;

/// <summary>Native OS window decoration / chrome presentation mode.</summary>
public enum WindowChromeMode : byte
{
    /// <summary>Standard OS-managed title bar and window borders (default).</summary>
    System = 0,

    /// <summary>
    /// Frameless / extended client-area chrome (Avalonia / VelaShell style):
    /// removes the OS title bar so application UI draws a custom title bar while preserving native
    /// DWM rounded corners &amp; Snap on Windows, native traffic lights / shadow on macOS,
    /// and native compositor move/resize on Linux Wayland &amp; X11.
    /// </summary>
    Borderless = 1
}

/// <summary>Current visual presentation state of a desktop window.</summary>
public enum WindowVisualState : byte
{
    Normal = 0,
    Minimized = 1,
    Maximized = 2,
    FullScreen = 3
}

/// <summary>Resize edge / corner bitmask passed to <see cref="IWindowChromeController.BeginResizeDrag"/>.</summary>
[Flags]
public enum WindowResizeEdge : byte
{
    None = 0,
    Top = 1 << 0,
    Bottom = 1 << 1,
    Left = 1 << 2,
    Right = 1 << 3,
    TopLeft = Top | Left,
    TopRight = Top | Right,
    BottomLeft = Bottom | Left,
    BottomRight = Bottom | Right
}

/// <summary>
/// Platform visual style applied to custom window caption controls (Minimize / Maximize / Close)
/// and title bar button ordering.
/// </summary>
public enum WindowChromeStyle : byte
{
    /// <summary>Automatically adapts to the active OS (<see cref="TargetPlatformKind"/>).</summary>
    Auto = 0,

    /// <summary>Windows Fluent style: right-aligned square caption controls with crimson close hover.</summary>
    Windows = 1,

    /// <summary>macOS style: left-aligned red/yellow/green traffic lights (or native AppKit traffic-light spacer).</summary>
    MacOS = 2,

    /// <summary>Linux GNOME / Adwaita CSD style: right-aligned circular caption buttons.</summary>
    Linux = 3
}

/// <summary>Origin of a desktop window close request passed to <see cref="WindowClosingEventArgs"/>.</summary>
public enum WindowCloseReason : byte
{
    /// <summary>User clicked the OS close button or pressed Alt+F4 / Cmd+W.</summary>
    User = 0,

    /// <summary>Application code invoked <see cref="IWindowChromeController.RequestClose"/>.</summary>
    Programmatic = 1,

    /// <summary>The window's parent owner window is closing.</summary>
    OwnerClosing = 2,

    /// <summary>Host application shutdown requested closing all windows.</summary>
    ApplicationShutdown = 3
}

/// <summary>Cancelable event payload raised right before a window closes so callers can prompt or veto closing.</summary>
public sealed class WindowClosingEventArgs(WindowCloseReason reason = WindowCloseReason.User) : EventArgs
{
    /// <summary>Reason why this window is closing.</summary>
    public WindowCloseReason Reason { get; } = reason;

    /// <summary>Set to <see langword="true"/> to prevent the window from closing.</summary>
    public bool Cancel { get; set; }
}

/// <summary>
/// Optional creation configuration for desktop windows supporting borderless chrome,
/// minimum dimensions, screen centering, parent-child ownership/modality, and platform-specific title bar behavior.
/// </summary>
public sealed class WindowCreateOptions
{
    /// <summary>Window decoration mode (<see cref="WindowChromeMode.System"/> or <see cref="WindowChromeMode.Borderless"/>).</summary>
    public WindowChromeMode ChromeMode { get; init; } = WindowChromeMode.System;

    /// <summary>Minimum logical window width enforced during interactive resize (<c>0</c> = platform default).</summary>
    public float MinLogicalWidth { get; init; }

    /// <summary>Minimum logical window height enforced during interactive resize (<c>0</c> = platform default).</summary>
    public float MinLogicalHeight { get; init; }

    /// <summary>Centers the window on the primary work area when created.</summary>
    public bool CenterOnScreen { get; init; }

    /// <summary>Optional native parent/owner window handle (<c>HWND</c> on Windows, <c>NSWindow*</c> on macOS).</summary>
    public nint OwnerWindowHandle { get; init; }

    /// <summary>When <see langword="true"/> with a valid <see cref="OwnerWindowHandle"/>, disables input to the owner until this window closes.</summary>
    public bool IsModal { get; init; }

    /// <summary>
    /// On macOS <see cref="WindowChromeMode.Borderless"/> windows, preserves native AppKit traffic lights
    /// (<c>FullSizeContentView</c> + transparent titlebar) so macOS draws native shadow, rounded corners,
    /// and system red/yellow/green controls. When <see langword="false"/>, uses self-drawn macOS traffic lights.
    /// </summary>
    public bool UseNativeMacOsTrafficLights { get; init; } = true;

    /// <summary>Logical pixel width of borderless interactive resize edges (default <c>5</c> px).</summary>
    public float ResizeBorderThickness { get; init; } = 5f;

    /// <summary>Logical pixel extent of borderless interactive resize corners (default <c>10</c> px).</summary>
    public float ResizeCornerThickness { get; init; } = 10f;

    /// <summary>
    /// When <see langword="true"/>, creates the native window hidden so the host can render and present the
    /// initial GPU frame before calling <c>Show()</c>, eliminating blank/white startup flashes.
    /// </summary>
    public bool DeferShow { get; init; }

    /// <summary>
    /// Initial native window opacity in <c>[0.0, 1.0]</c> (default <c>1.0</c>, fully opaque).
    /// Non-finite values default to <c>1.0</c>; ignored on backends that do not support window-level opacity.
    /// </summary>
    public float Opacity { get; init; } = 1f;

    /// <summary>
    /// When <see langword="true"/> (default), showing the newly created window activates and focuses it
    /// (subject to OS foreground/focus-stealing rules). Set to <see langword="false"/> for non-activating utility windows.
    /// </summary>
    public bool ActivateOnShow { get; init; } = true;
}

/// <summary>Shared normalization and quantization helpers for native desktop window opacity.</summary>
public static class WindowOpacityMath
{
    /// <summary>
    /// Validates and clamps a requested opacity into <c>[0.0, 1.0]</c>.
    /// Returns <see langword="false"/> for <see cref="float.NaN"/> or infinity.
    /// </summary>
    public static bool TryNormalize(float opacity, out float normalized)
    {
        if (!float.IsFinite(opacity))
        {
            normalized = 1f;
            return false;
        }

        normalized = Math.Clamp(opacity, 0f, 1f);
        return true;
    }

    /// <summary>Converts a normalized <c>[0.0, 1.0]</c> opacity to an 8-bit alpha byte (<c>0..255</c>).</summary>
    public static byte ToAlphaByte(float opacity)
    {
        var clamped = float.IsFinite(opacity) ? Math.Clamp(opacity, 0f, 1f) : 1f;
        return (byte)Math.Clamp((int)MathF.Round(clamped * 255f), 0, 255);
    }

    /// <summary>Converts a normalized <c>[0.0, 1.0]</c> opacity to a 32-bit EWMH <c>_NET_WM_WINDOW_OPACITY</c> cardinal.</summary>
    public static uint ToX11Cardinal(float opacity)
    {
        var clamped = float.IsFinite(opacity) ? Math.Clamp((double)opacity, 0.0, 1.0) : 1.0;
        return (uint)Math.Clamp(Math.Round(clamped * uint.MaxValue), 0.0, uint.MaxValue);
    }

    /// <summary>Converts a normalized <c>[0.0, 1.0]</c> opacity to a 32-bit Wayland <c>wp_alpha_modifier_surface_v1.set_multiplier</c> factor.</summary>
    public static uint ToWaylandAlphaMultiplier(float opacity) => ToX11Cardinal(opacity);
}

/// <summary>
/// Platform-neutral controller interface bridging UI title bar components (e.g. <c>AntWindowTitleBar</c>)
/// to native desktop window actions (minimize, maximize/restore, close, move drag, edge resize, and
/// Windows 11 Snap Layout <c>HTMAXBUTTON</c> integration) without introducing a dependency on platform hosts.
/// </summary>
public interface IWindowChromeController
{
    /// <summary>Operating system platform hosting this window.</summary>
    TargetPlatformKind Platform { get; }

    /// <summary>Configured window decoration mode.</summary>
    WindowChromeMode ChromeMode { get; }

    /// <summary>Current visual window state (<c>Normal</c>, <c>Minimized</c>, <c>Maximized</c>, <c>FullScreen</c>).</summary>
    WindowVisualState WindowState { get; }

    /// <summary>True when the window is currently maximized.</summary>
    bool IsMaximized => WindowState == WindowVisualState.Maximized;

    /// <summary>True when the active desktop window backend supports adjusting native window-level opacity at runtime.</summary>
    bool SupportsWindowOpacity => false;

    /// <summary>Current native window opacity in <c>[0.0, 1.0]</c> (<c>1.0</c> = fully opaque).</summary>
    float WindowOpacity => 1f;

    /// <summary>Raised whenever <see cref="WindowOpacity"/> changes.</summary>
    event Action<float>? WindowOpacityChanged
    {
        add { }
        remove { }
    }

    /// <summary>
    /// Attempts to update the native OS window-level opacity (clamped to <c>[0.0, 1.0]</c>).
    /// Returns <see langword="false"/> when the backend does not support window opacity, the window is closed,
    /// or <paramref name="opacity"/> is non-finite.
    /// </summary>
    bool TrySetWindowOpacity(float opacity) => false;

    /// <summary>True when the host OS renders native macOS traffic lights in the top-left extended title bar area.</summary>
    bool UsesNativeTrafficLights { get; }

    /// <summary>Height in logical pixels of the native macOS system titlebar when <see cref="UsesNativeTrafficLights"/> is true (otherwise <c>0</c>).</summary>
    float NativeTitleBarHeight { get; }

    /// <summary>Raised whenever <see cref="WindowState"/> transitions.</summary>
    event Action<WindowVisualState>? WindowStateChanged;

    /// <summary>
    /// Raised before the window closes. Handlers may set <see cref="WindowClosingEventArgs.Cancel"/> to
    /// <see langword="true"/> to keep the window open (for example to prompt about unsaved changes).
    /// </summary>
    event Action<WindowClosingEventArgs>? Closing
    {
        add { }
        remove { }
    }

    /// <summary>
    /// Optional provider returning the logical viewport rect of the custom Maximize button so Windows 11
    /// <c>WM_NCHITTEST</c> can return <c>HTMAXBUTTON</c> and display the native Snap Layouts flyout.
    /// </summary>
    Func<LayoutRect?>? MaximizeButtonRectProvider { get; set; }

    /// <summary>
    /// Raised on Windows when non-client <c>HTMAXBUTTON</c> hover enters (<see langword="true"/>) or leaves (<see langword="false"/>)
    /// the custom Maximize button so UI styles can display hover feedback while Win11 handles the Snap flyout.
    /// </summary>
    event Action<bool>? MaximizeButtonNcHoverChanged;

    /// <summary>Updates the OS window title (shown in taskbar / Dock / alt-tab switcher).</summary>
    void SetTitle(string title);

    /// <summary>Minimizes (iconifies) the window.</summary>
    void Minimize();

    /// <summary>Maximizes / zooms the window.</summary>
    void Maximize();

    /// <summary>Restores the window from minimized or maximized state to normal bounds.</summary>
    void Restore();

    /// <summary>Toggles between <see cref="WindowVisualState.Maximized"/> and <see cref="WindowVisualState.Normal"/>.</summary>
    void ToggleMaximize()
    {
        if (WindowState == WindowVisualState.Maximized) Restore();
        else Maximize();
    }

    /// <summary>Requests closing the window cleanly.</summary>
    void RequestClose();

    /// <summary>Initiates a native OS window move drag loop (preserving Win11 Aero Snap / Wayland / X11 / macOS semantics).</summary>
    void BeginMoveDrag();

    /// <summary>Initiates a native OS window edge/corner resize drag loop.</summary>
    void BeginResizeDrag(WindowResizeEdge edge);
}

/// <summary>
/// Deterministic in-memory <see cref="IWindowChromeController"/> for headless unit tests and cross-platform UI previews.
/// </summary>
public sealed class InMemoryWindowChromeController : IWindowChromeController
{
    private WindowVisualState _state = WindowVisualState.Normal;
    private float _windowOpacity = 1f;

    public InMemoryWindowChromeController(
        TargetPlatformKind platform = TargetPlatformKind.Windows,
        WindowChromeMode chromeMode = WindowChromeMode.Borderless,
        bool usesNativeTrafficLights = false,
        float nativeTitleBarHeight = 0f,
        bool supportsWindowOpacity = true)
    {
        Platform = platform;
        ChromeMode = chromeMode;
        UsesNativeTrafficLights = usesNativeTrafficLights;
        NativeTitleBarHeight = nativeTitleBarHeight;
        SupportsWindowOpacity = supportsWindowOpacity;
    }

    public TargetPlatformKind Platform { get; set; }
    public WindowChromeMode ChromeMode { get; set; }
    public WindowVisualState WindowState => _state;
    public bool SupportsWindowOpacity { get; set; }
    public float WindowOpacity => _windowOpacity;
    public bool UsesNativeTrafficLights { get; set; }
    public float NativeTitleBarHeight { get; set; }
    public string Title { get; private set; } = string.Empty;
    public bool CloseRequested { get; private set; }
    public int MoveDragCount { get; private set; }
    public WindowResizeEdge LastResizeEdge { get; private set; }

    public event Action<WindowVisualState>? WindowStateChanged;
    public event Action<float>? WindowOpacityChanged;
    public event Action<WindowClosingEventArgs>? Closing;
    public Func<LayoutRect?>? MaximizeButtonRectProvider { get; set; }
    public event Action<bool>? MaximizeButtonNcHoverChanged;

    public bool TrySetWindowOpacity(float opacity)
    {
        if (!SupportsWindowOpacity || !WindowOpacityMath.TryNormalize(opacity, out var normalized))
        {
            return false;
        }

        if (MathF.Abs(_windowOpacity - normalized) > 1e-6f)
        {
            _windowOpacity = normalized;
            WindowOpacityChanged?.Invoke(normalized);
        }

        return true;
    }

    public void SetTitle(string title) => Title = title ?? string.Empty;

    public void Minimize() => SetState(WindowVisualState.Minimized);
    public void Maximize() => SetState(WindowVisualState.Maximized);
    public void Restore() => SetState(WindowVisualState.Normal);

    public void ToggleMaximize()
    {
        if (_state == WindowVisualState.Maximized) Restore();
        else Maximize();
    }

    public void RequestClose()
    {
        var args = new WindowClosingEventArgs(WindowCloseReason.Programmatic);
        Closing?.Invoke(args);
        if (!args.Cancel)
        {
            CloseRequested = true;
        }
    }
    public void BeginMoveDrag() => MoveDragCount++;
    public void BeginResizeDrag(WindowResizeEdge edge) => LastResizeEdge = edge;

    public void SimulateMaximizeNcHover(bool hovered) => MaximizeButtonNcHoverChanged?.Invoke(hovered);

    private void SetState(WindowVisualState next)
    {
        if (_state == next) return;
        _state = next;
        WindowStateChanged?.Invoke(next);
    }
}

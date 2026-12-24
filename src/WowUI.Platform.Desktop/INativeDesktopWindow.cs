using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop;

/// <summary>
/// Unified cross-platform native desktop window contract implemented by Windows (<see cref="Win32NativeWindow"/>),
/// macOS (<see cref="MacOs.MacOsNativeWindow"/>), and Linux (<see cref="Linux.LinuxWaylandWindow"/> and <see cref="Linux.LinuxX11Window"/>).
/// </summary>
public interface INativeDesktopWindow : IWindowChromeController, IDisposable
{
    /// <summary>Primary native window handle (<c>HWND</c> on Windows, <c>NSWindow*</c> on macOS, <c>wl_surface*</c> or X11 <c>Window</c> on Linux).</summary>
    nint NativeWindowHandle { get; }

    /// <summary>Managed thread ID that created and owns this window's native event loop.</summary>
    int UiThreadId { get; }

    /// <summary>Current client-area width in physical framebuffer pixels.</summary>
    int PhysicalWidth { get; }

    /// <summary>Current client-area height in physical framebuffer pixels.</summary>
    int PhysicalHeight { get; }

    /// <summary>Current display DPI / backing scale factor (e.g. <c>1.0f</c>, <c>1.5f</c>, <c>2.0f</c> Retina).</summary>
    float ScaleFactor { get; }

    /// <summary>Current client-area width in logical device-independent pixels.</summary>
    float LogicalWidth { get; }

    /// <summary>Current client-area height in logical device-independent pixels.</summary>
    float LogicalHeight { get; }

    /// <summary>True while the window is minimized / iconified.</summary>
    bool IsMinimized { get; }

    /// <summary>True once a close request has been received or initiated.</summary>
    bool IsClosing { get; }

    /// <summary>True when this window is currently the active / focused top-level window.</summary>
    bool IsActive => false;

    /// <summary>True when this window is currently visible (shown, not hidden/withdrawn, and not closed).</summary>
    bool IsVisible => !IsClosing;

    /// <summary>True when this platform window supports programmatic in-process activation via <see cref="TryActivate"/>.</summary>
    bool SupportsActivation => false;

    /// <summary>Current client-area pointer cursor shape.</summary>
    CursorKind Cursor { get; set; }

    /// <summary>Optional dynamic cursor resolver invoked during pointer motion/hit-testing.</summary>
    Func<CursorKind>? CursorResolver { get; set; }

    event Action? Destroying;
    event Action<bool>? ActivatedChanged { add { } remove { } }
    event Action<int, int, float>? Resized;
    event Action<bool>? MinimizedStateChanged;
    event Action<float>? DpiChanged;
    event Action<float, float>? PointerMoved;
    event Action? PointerExited { add { } remove { } }
    event Action<float, float>? PointerDown;
    event Action<float, float>? PointerUp;
    event Action<float, float>? PointerDoubleClick;
    event Action<DesktopPointerEvent>? PointerButtonDown { add { } remove { } }
    event Action<DesktopPointerEvent>? PointerButtonUp { add { } remove { } }
    event Action<DesktopPointerEvent>? PointerButtonDoubleClick { add { } remove { } }
    event Action? PointerCaptureLost;
    event Action<MouseWheelEvent>? MouseWheel;
    event Action<DesktopKey>? KeyDown;
    event Action<VirtualKey, KeyModifiers>? VirtualKeyDown;
    event Action<VirtualKey, KeyModifiers>? VirtualKeyUp { add { } remove { } }
    event Action<string>? TextInput;
    event Action? ImeCompositionStarted;
    event Action<ImeCompositionUpdate>? ImeCompositionUpdated;
    event Action<string>? ImeCompositionCommitted;
    event Action? ImeCompositionCanceled;
    event Action? ImeCompositionEnded;
    event Action<ExternalDragEventArgs>? ExternalDragDrop;
    event Action? PaintRequested;

    /// <summary>Returns the currently held keyboard modifier keys (Control/Shift/Alt/Meta) for pointer interactions.</summary>
    KeyModifiers CurrentModifiers => KeyModifiers.None;

    void SetCursor(CursorKind cursor);
    void CapturePointer();
    void ReleasePointer();
    bool UpdateImeWindowPosition(LayoutRect logicalCaretRect);
    bool CancelImeComposition();
    bool PollEvents();
    bool WaitForEvents(int timeoutMs = Timeout.Infinite);
    void PostWakeUp();
    bool SetClientSize(int logicalWidth, int logicalHeight);

    /// <summary>Reveals a window created with <see cref="WindowCreateOptions.DeferShow"/> after its initial frame is presented.</summary>
    void Show() { }

    /// <summary>
    /// Attempts to activate and focus this window subject to OS foreground and focus-stealing restrictions.
    /// Never steals foreground focus from another application when the host process is not currently active.
    /// </summary>
    bool TryActivate() => false;

    /// <summary>
    /// Requests closing the window with the given <paramref name="reason"/>, raising
    /// <see cref="IWindowChromeController.Closing"/> first so listeners may cancel the close.
    /// Returns <see langword="true"/> when closing proceeds, or <see langword="false"/> if canceled.
    /// </summary>
    bool TryRequestClose(WindowCloseReason reason = WindowCloseReason.Programmatic)
    {
        RequestClose();
        return IsClosing;
    }
}

/// <summary>Bidirectional conversion helpers between <see cref="VirtualKey"/> and legacy <see cref="DesktopKey"/> shortcuts.</summary>
public static class DesktopKeyMapper
{
    /// <summary>Maps a full <see cref="VirtualKey"/> to its corresponding <see cref="DesktopKey"/> shortcut code when applicable.</summary>
    public static DesktopKey ToDesktopKey(VirtualKey key) => key switch
    {
        VirtualKey.Escape => DesktopKey.Escape,
        VirtualKey.Space => DesktopKey.Space,
        VirtualKey.Enter => DesktopKey.Enter,
        VirtualKey.L => DesktopKey.KeyL,
        VirtualKey.T => DesktopKey.KeyT,
        VirtualKey.F12 => DesktopKey.F12,
        _ => DesktopKey.Unknown
    };

    /// <summary>Maps a legacy <see cref="DesktopKey"/> shortcut code to its corresponding <see cref="VirtualKey"/>.</summary>
    public static VirtualKey ToVirtualKey(DesktopKey key) => key switch
    {
        DesktopKey.Escape => VirtualKey.Escape,
        DesktopKey.Space => VirtualKey.Space,
        DesktopKey.Enter => VirtualKey.Enter,
        DesktopKey.KeyL => VirtualKey.L,
        DesktopKey.KeyT => VirtualKey.T,
        DesktopKey.F12 => VirtualKey.F12,
        _ => VirtualKey.None
    };
}

public sealed unsafe partial class Win32NativeWindow : INativeDesktopWindow
{
    /// <inheritdoc />
    public TargetPlatformKind Platform => TargetPlatformKind.Windows;

    /// <inheritdoc />
    public nint NativeWindowHandle => Hwnd;
}

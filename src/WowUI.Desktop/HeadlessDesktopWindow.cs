using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Rendering.Abstractions;

namespace WowUI.Desktop;

/// <summary>
/// Window-less <see cref="INativeDesktopWindow"/> used by <see cref="WowUIDesktopOptions.Headless"/> runs and unit tests.
/// <c>Simulate*</c> methods raise the same input events a native window would.
/// </summary>
public sealed class HeadlessDesktopWindow : INativeDesktopWindow
{
    private readonly bool _activateOnShow;
    private float _windowOpacity = 1f;
    private bool _isActive;
    private bool _isVisible;

    public HeadlessDesktopWindow(int logicalWidth = 1280, int logicalHeight = 800, float scaleFactor = 1f, WindowCreateOptions? options = null)
    {
        ScaleFactor = scaleFactor;
        PhysicalWidth = (int)MathF.Round(logicalWidth * scaleFactor);
        PhysicalHeight = (int)MathF.Round(logicalHeight * scaleFactor);
        UiThreadId = Environment.CurrentManagedThreadId;
        OwnerWindowHandle = options?.OwnerWindowHandle ?? 0;
        IsModal = options?.IsModal == true;
        ChromeMode = options?.ChromeMode ?? WindowChromeMode.System;
        _activateOnShow = options?.ActivateOnShow ?? true;
        _isVisible = options?.DeferShow != true;
    }

    /// <summary>Native handle of the owning parent window when opened as a child/modal window.</summary>
    public nint OwnerWindowHandle { get; }

    /// <summary>True when opened as a modal child window blocking input to its owner.</summary>
    public bool IsModal { get; }

    public TargetPlatformKind Platform => OperatingSystem.IsMacOS() ? TargetPlatformKind.MacOS
        : OperatingSystem.IsLinux() ? TargetPlatformKind.Linux
        : TargetPlatformKind.Windows;
    public WindowChromeMode ChromeMode { get; }
    public WindowVisualState WindowState { get; private set; } = WindowVisualState.Normal;
    public bool IsActive => _isActive;
    public bool IsVisible => !IsDisposed && !IsClosing && _isVisible;
    public bool SupportsActivation { get; set; } = true;
    /// <summary>
    /// Simulates whether the host process owns OS foreground focus (default <see langword="true"/>).
    /// Set to <see langword="false"/> in tests to verify that <see cref="TryActivate"/> respects user switching to external apps.
    /// </summary>
    public bool IsHostProcessInForeground { get; set; } = true;
    public bool SupportsWindowOpacity { get; set; }
    public float WindowOpacity => _windowOpacity;
    public bool UsesNativeTrafficLights => false;
    public float NativeTitleBarHeight => 0f;
    public Func<LayoutRect?>? MaximizeButtonRectProvider { get; set; }
    public nint NativeWindowHandle => 0;
    public int UiThreadId { get; }
    public int PhysicalWidth { get; private set; }
    public int PhysicalHeight { get; private set; }
    public float ScaleFactor { get; private set; }
    public float LogicalWidth => PhysicalWidth / ScaleFactor;
    public float LogicalHeight => PhysicalHeight / ScaleFactor;
    public bool IsMinimized => WindowState == WindowVisualState.Minimized;
    public bool IsClosing { get; private set; }
    public CursorKind Cursor { get; set; }
    public Func<CursorKind>? CursorResolver { get; set; }
    public string Title { get; private set; } = string.Empty;
    public bool IsPointerCaptured { get; private set; }
    public bool IsDisposed { get; private set; }

    public event Action<WindowClosingEventArgs>? Closing;
    public event Action? Destroying;
    public event Action<int, int, float>? Resized;
    public event Action<WindowVisualState>? WindowStateChanged;
    public event Action<bool>? ActivatedChanged;
    public event Action<float>? WindowOpacityChanged;
    public event Action<float, float>? PointerMoved;
    public event Action? PointerExited;
    public event Action<float, float>? PointerDown;
    public event Action<float, float>? PointerUp;
    public event Action<float, float>? PointerDoubleClick;
    public event Action<DesktopPointerEvent>? PointerButtonDown;
    public event Action<DesktopPointerEvent>? PointerButtonUp;
    public event Action<DesktopPointerEvent>? PointerButtonDoubleClick;
    public event Action? PointerCaptureLost;
    public event Action<MouseWheelEvent>? MouseWheel;
    public event Action<VirtualKey, KeyModifiers>? VirtualKeyDown;
    public event Action<VirtualKey, KeyModifiers>? VirtualKeyUp;
    public event Action<string>? TextInput;
    public event Action<ExternalDragEventArgs>? ExternalDragDrop;

    /// <inheritdoc />
    public KeyModifiers CurrentModifiers { get; set; }

    // Not produced by a headless window.
    public event Action<bool>? MaximizeButtonNcHoverChanged { add { } remove { } }
    public event Action<bool>? MinimizedStateChanged { add { } remove { } }
    public event Action<float>? DpiChanged { add { } remove { } }
    public event Action<DesktopKey>? KeyDown { add { } remove { } }
    public event Action? ImeCompositionStarted { add { } remove { } }
    public event Action<ImeCompositionUpdate>? ImeCompositionUpdated { add { } remove { } }
    public event Action<string>? ImeCompositionCommitted { add { } remove { } }
    public event Action? ImeCompositionCanceled { add { } remove { } }
    public event Action? ImeCompositionEnded { add { } remove { } }
    public event Action? PaintRequested { add { } remove { } }

    public void SimulatePointerMove(float x, float y) => PointerMoved?.Invoke(x, y);
    public void SimulatePointerExit() => PointerExited?.Invoke();
    public void SimulatePointerDown(float x, float y) => PointerDown?.Invoke(x, y);
    public void SimulatePointerUp(float x, float y) => PointerUp?.Invoke(x, y);

    /// <summary>Simulates a full click (move, press, release) at logical <paramref name="x"/>, <paramref name="y"/>.</summary>
    public void SimulateClick(float x, float y)
    {
        SimulatePointerMove(x, y);
        SimulatePointerDown(x, y);
        SimulatePointerUp(x, y);
    }

    public void SimulateDoubleClick(float x, float y)
    {
        SimulatePointerMove(x, y);
        SimulatePointerDown(x, y);
        PointerDoubleClick?.Invoke(x, y);
        SimulatePointerUp(x, y);
    }

    public void SimulateRightClick(float x, float y, KeyModifiers modifiers = KeyModifiers.None)
    {
        SimulatePointerMove(x, y);
        PointerButtonDown?.Invoke(new DesktopPointerEvent(x, y, Button: 2, Modifiers: modifiers, ClickCount: 1));
        PointerButtonUp?.Invoke(new DesktopPointerEvent(x, y, Button: 2, Modifiers: modifiers, ClickCount: 1));
    }

    public void SimulateMiddleClick(float x, float y, KeyModifiers modifiers = KeyModifiers.None)
    {
        SimulatePointerMove(x, y);
        PointerButtonDown?.Invoke(new DesktopPointerEvent(x, y, Button: 1, Modifiers: modifiers, ClickCount: 1));
        PointerButtonUp?.Invoke(new DesktopPointerEvent(x, y, Button: 1, Modifiers: modifiers, ClickCount: 1));
    }

    public void SimulatePointerButtonDoubleClick(float x, float y, int button = 0, KeyModifiers modifiers = KeyModifiers.None)
    {
        SimulatePointerMove(x, y);
        PointerButtonDoubleClick?.Invoke(new DesktopPointerEvent(x, y, Button: button, Modifiers: modifiers, ClickCount: 2));
    }

    public void SimulateWheel(MouseWheelEvent wheel) => MouseWheel?.Invoke(wheel);
    public void SimulateKeyDown(VirtualKey key, KeyModifiers modifiers = KeyModifiers.None) => VirtualKeyDown?.Invoke(key, modifiers);
    public void SimulateKeyUp(VirtualKey key, KeyModifiers modifiers = KeyModifiers.None) => VirtualKeyUp?.Invoke(key, modifiers);
    public void SimulateTextInput(string text) => TextInput?.Invoke(text);

    /// <summary>Simulates an external OS drag entering the window at logical (<paramref name="x"/>, <paramref name="y"/>) and returns the negotiated effect.</summary>
    public DragDropEffect SimulateExternalDragEnter(float x, float y, DragDataTransfer data, KeyModifiers modifiers = KeyModifiers.None)
    {
        var args = new ExternalDragEventArgs(ExternalDragPhase.Enter, x, y, data, modifiers);
        ExternalDragDrop?.Invoke(args);
        return args.ResultEffect;
    }

    /// <summary>Simulates an external OS drag moving over the window at logical (<paramref name="x"/>, <paramref name="y"/>) and returns the negotiated effect.</summary>
    public DragDropEffect SimulateExternalDragOver(float x, float y, DragDataTransfer data, KeyModifiers modifiers = KeyModifiers.None)
    {
        var args = new ExternalDragEventArgs(ExternalDragPhase.Over, x, y, data, modifiers);
        ExternalDragDrop?.Invoke(args);
        return args.ResultEffect;
    }

    /// <summary>Simulates an external OS drag leaving the window.</summary>
    public void SimulateExternalDragLeave()
        => ExternalDragDrop?.Invoke(new ExternalDragEventArgs(ExternalDragPhase.Leave, 0f, 0f, new DragDataTransfer(DragDropOrigin.ExternalOs)));

    /// <summary>Simulates an external OS drop at logical (<paramref name="x"/>, <paramref name="y"/>) and returns the negotiated effect.</summary>
    public DragDropEffect SimulateExternalDrop(float x, float y, DragDataTransfer data, KeyModifiers modifiers = KeyModifiers.None)
    {
        var args = new ExternalDragEventArgs(ExternalDragPhase.Drop, x, y, data, modifiers);
        ExternalDragDrop?.Invoke(args);
        return args.ResultEffect;
    }

    /// <summary>Simulates a client-area resize to the given logical size.</summary>
    public void SimulateResize(int logicalWidth, int logicalHeight, float? scaleFactor = null)
    {
        ScaleFactor = scaleFactor ?? ScaleFactor;
        PhysicalWidth = (int)MathF.Round(logicalWidth * ScaleFactor);
        PhysicalHeight = (int)MathF.Round(logicalHeight * ScaleFactor);
        Resized?.Invoke(PhysicalWidth, PhysicalHeight, ScaleFactor);
    }

    public void SetTitle(string title) => Title = title ?? string.Empty;
    public void SetCursor(CursorKind cursor) => Cursor = cursor;
    public void CapturePointer() => IsPointerCaptured = true;

    public void ReleasePointer()
    {
        if (!IsPointerCaptured) return;
        IsPointerCaptured = false;
        PointerCaptureLost?.Invoke();
    }

    public bool UpdateImeWindowPosition(LayoutRect logicalCaretRect) => false;
    public bool CancelImeComposition() => false;
    public bool PollEvents() => !IsClosing;
    public bool WaitForEvents(int timeoutMs = Timeout.Infinite) => !IsClosing;
    public void PostWakeUp() { }
    public bool SetClientSize(int logicalWidth, int logicalHeight)
    {
        SimulateResize(logicalWidth, logicalHeight);
        return true;
    }

    public void Show()
    {
        if (IsDisposed || IsClosing) return;
        _isVisible = true;
        if (_activateOnShow)
        {
            _ = TryActivate();
        }
    }

    /// <summary>Hides this headless window without closing it (for visibility eligibility testing).</summary>
    public void Hide()
    {
        if (!_isVisible) return;
        _isVisible = false;
        SimulateActivated(false);
    }

    /// <summary>Simulates OS window activation (<see langword="true"/>) or deactivation (<see langword="false"/>).</summary>
    public void SimulateActivated(bool active)
    {
        if (active && (IsDisposed || IsClosing || !_isVisible || IsMinimized))
        {
            return;
        }
        if (_isActive == active) return;
        _isActive = active;
        ActivatedChanged?.Invoke(active);
    }

    /// <inheritdoc />
    public bool TryActivate()
    {
        if (!SupportsActivation || !IsHostProcessInForeground || IsDisposed || IsClosing || !_isVisible || IsMinimized)
        {
            return false;
        }
        SimulateActivated(true);
        return true;
    }

    public void Minimize()
    {
        SetState(WindowVisualState.Minimized);
        SimulateActivated(false);
    }
    public void Maximize() => SetState(WindowVisualState.Maximized);
    public void Restore() => SetState(WindowVisualState.Normal);
    /// <summary>Simulates the user clicking the window close button (raises <see cref="Closing"/> with <see cref="WindowCloseReason.User"/>).</summary>
    public bool SimulateUserClose() => TryRequestClose(WindowCloseReason.User);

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
        return true;
    }
    public void BeginMoveDrag() { }
    public void BeginResizeDrag(WindowResizeEdge edge) { }

    public bool TrySetWindowOpacity(float opacity)
    {
        if (!SupportsWindowOpacity || IsClosing || IsDisposed || !WindowOpacityMath.TryNormalize(opacity, out var normalized))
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

    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        IsClosing = true;
        Destroying?.Invoke();
        if (_isActive)
        {
            _isActive = false;
            ActivatedChanged?.Invoke(false);
        }
    }

    private void SetState(WindowVisualState state)
    {
        WindowState = state;
        WindowStateChanged?.Invoke(state);
    }
}

/// <summary>Render backend that records frame submissions without a GPU.</summary>
public sealed class HeadlessRenderBackend : IRenderBackend
{
    /// <summary>Number of frames submitted by the pipeline.</summary>
    public int SubmittedFrames { get; private set; }

    /// <summary>Command count of the most recently submitted display list.</summary>
    public int LastCommandCount { get; private set; }

    public string BackendName => "Headless";
    public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;

    public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
    {
        SubmittedFrames++;
        LastCommandCount = displayList.CommandCount;
    }

    public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
    public void Dispose() { }
}

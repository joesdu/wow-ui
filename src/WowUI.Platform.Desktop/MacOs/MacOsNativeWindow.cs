using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.MacOs;

/// <summary>
/// Pure native, zero-external-dependency macOS Cocoa window host (<c>NSApplication</c> / <c>NSWindow</c> /
/// <c>NSView</c> / <c>CAMetalLayer</c>) using <see cref="ObjCRuntime"/> <c>[LibraryImport]</c> (Native AOT safe).
/// </summary>
public sealed class MacOsNativeWindow : INativeDesktopWindow
{
    // NSWindowStyleMask
    private const nuint StyleTitled = 1u << 0;
    private const nuint StyleClosable = 1u << 1;
    private const nuint StyleMiniaturizable = 1u << 2;
    private const nuint StyleResizable = 1u << 3;
    private const nuint StyleFullSizeContentView = 1u << 15;
    private const nuint DefaultStyleMask = StyleTitled | StyleClosable | StyleMiniaturizable | StyleResizable;
    private const nint WindowTitleHidden = 1;

    // NSBackingStoreType
    private const nuint BackingStoreBuffered = 2u;

    // MTLPixelFormatBGRA8Unorm
    private const nuint MtlPixelFormatBgra8Unorm = 80u;

    // NSEventType constants from AppKit/NSEvent.h
    private const nuint EventLeftMouseDown = 1u;
    private const nuint EventLeftMouseUp = 2u;
    private const nuint EventMouseMoved = 5u;
    private const nuint EventLeftMouseDragged = 6u;
    private const nuint EventKeyDown = 10u;
    private const nuint EventApplicationDefined = 15u;
    private const nuint EventScrollWheel = 22u;
    private static readonly nuint EventMaskAny = nuint.MaxValue;
    private static readonly MacOsEventRouter EventRouter = new();

    private readonly nint _nsApp;
    private readonly nint _defaultRunLoopMode;
    private MacOsMetalDrawableSource? _attachedDrawableSource;
    private bool _framebufferReadbackEnabled;
    private MacOsDragDropBridge? _dragDropBridge;
    private static int s_initialAppActivated;
    private readonly bool _activateOnShow;
    private readonly nint _ownerWindowHandle;
    private nint _lastMouseDownEvent;
    private CursorKind _cursor = CursorKind.Default;
    private bool _pointerCaptured;
    private bool _shown;
    private bool _isVisible;
    private bool _hasBeenVisible;
    private int _destroyingNotified;
    private bool _disposed;

    public TargetPlatformKind Platform => TargetPlatformKind.MacOS;
    public WindowChromeMode ChromeMode { get; }
    public WindowVisualState WindowState { get; private set; } = WindowVisualState.Normal;
    public bool IsMaximized => WindowState == WindowVisualState.Maximized;
    public bool IsActive { get; private set; }
    public bool IsVisible => OperatingSystem.IsMacOS() && !_disposed && !IsClosing && NativeWindowHandle != 0 && _isVisible;
    public bool SupportsActivation => OperatingSystem.IsMacOS() && !_disposed && !IsClosing && NativeWindowHandle != 0;
    public bool SupportsWindowOpacity => OperatingSystem.IsMacOS() && NativeWindowHandle != 0 && !_disposed;
    public float WindowOpacity { get; private set; } = 1f;
    public bool UsesNativeTrafficLights { get; }
    public float NativeTitleBarHeight { get; }
    public nint NativeWindowHandle { get; private set; }
    public nint ContentViewHandle { get; private set; }
    internal MacOsImeBridge ImeBridge { get; }
    private readonly MacOsTextInputClient _textInput;
    public nint MetalLayerHandle { get; private set; }
    public nint MetalDeviceHandle { get; private set; }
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

    public MacOsNativeWindow(string title, int logicalWidth = 960, int logicalHeight = 640, WindowCreateOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("MacOsNativeWindow is only supported on macOS.");
        }

        UiThreadId = Environment.CurrentManagedThreadId;
        ChromeMode = options?.ChromeMode ?? WindowChromeMode.System;
        UsesNativeTrafficLights = ChromeMode == WindowChromeMode.Borderless && (options?.UseNativeMacOsTrafficLights ?? true);
        var clampedLogicalW = Math.Max(1, logicalWidth);
        var clampedLogicalH = Math.Max(1, logicalHeight);

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            ObjCRuntime.EnsureFrameworksLoaded();

            var nsAppClass = ObjCRuntime.GetClass("NSApplication");
            _nsApp = ObjCRuntime.SendIntPtr(nsAppClass, ObjCRuntime.Sel("sharedApplication"));
            // NSApplicationActivationPolicyRegular = 0
            _ = ObjCRuntime.SendBool(_nsApp, ObjCRuntime.Sel("setActivationPolicy:"), 0);
            ObjCRuntime.SendVoid(_nsApp, ObjCRuntime.Sel("finishLaunching"));

            _defaultRunLoopMode = ObjCRuntime.Retain(ObjCRuntime.CreateNSString("kCFRunLoopDefaultMode"));

            var nsWindowClass = ObjCRuntime.GetClass("NSWindow");
            var allocated = ObjCRuntime.SendIntPtr(nsWindowClass, ObjCRuntime.Sel("alloc"));
            var initialRect = new CGRect(120.0, 120.0, clampedLogicalW, clampedLogicalH);
            var styleMask = ChromeMode == WindowChromeMode.Borderless
                ? DefaultStyleMask | StyleFullSizeContentView
                : DefaultStyleMask;
            NativeWindowHandle = ObjCRuntime.SendIntPtr(
                allocated,
                ObjCRuntime.Sel("initWithContentRect:styleMask:backing:defer:"),
                initialRect,
                styleMask,
                BackingStoreBuffered,
                0);

            if (NativeWindowHandle == 0)
            {
                throw new InvalidOperationException("NSWindow initWithContentRect:styleMask:backing:defer: returned nil.");
            }

            ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("setReleasedWhenClosed:"), (byte)0);
            ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("setAcceptsMouseMovedEvents:"), (byte)1);
            ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("setTitle:"), ObjCRuntime.CreateNSString(title));

            if (ChromeMode == WindowChromeMode.Borderless)
            {
                // Transparent full-size content view preserves native macOS shadow, rounded corners, and edge resizing.
                ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("setTitlebarAppearsTransparent:"), (byte)1);
                ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("setTitleVisibility:"), WindowTitleHidden);
                ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("setMovableByWindowBackground:"), (byte)0);

                if (UsesNativeTrafficLights)
                {
                    var frameRect = ObjCRuntime.SendCGRect(NativeWindowHandle, ObjCRuntime.Sel("frame"));
                    var layoutRect = ObjCRuntime.SendCGRect(NativeWindowHandle, ObjCRuntime.Sel("contentLayoutRect"));
                    var measuredBar = (float)(frameRect.Height - layoutRect.Height);
                    NativeTitleBarHeight = measuredBar is >= 20f and <= 64f ? measuredBar : 28f;
                }
                else
                {
                    // Hide system traffic lights when caller opts into custom-drawn controls while keeping native shadow & resize.
                    for (var btnType = 0; btnType <= 2; btnType++)
                    {
                        var stdBtn = ObjCRuntime.SendIntPtr(NativeWindowHandle, ObjCRuntime.Sel("standardWindowButton:"), (nint)btnType);
                        if (stdBtn != 0)
                        {
                            ObjCRuntime.SendVoid(stdBtn, ObjCRuntime.Sel("setHidden:"), (byte)1);
                        }
                    }
                }
            }

            if ((options?.MinLogicalWidth ?? 0f) > 0f || (options?.MinLogicalHeight ?? 0f) > 0f)
            {
                var minW = Math.Max(1.0, options?.MinLogicalWidth ?? 1f);
                var minH = Math.Max(1.0, options?.MinLogicalHeight ?? 1f);
                ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("setContentMinSize:"), new CGSize(minW, minH));
            }

            ImeBridge = new MacOsImeBridge(this);
            _textInput = new MacOsTextInputClient(this, clampedLogicalW, clampedLogicalH);
            ContentViewHandle = _textInput.View;

            var backingScale = ObjCRuntime.SendDouble(NativeWindowHandle, ObjCRuntime.Sel("backingScaleFactor"));
            ScaleFactor = backingScale > 0.0 ? MathF.Max(0.5f, (float)backingScale) : 1f;
            PhysicalWidth = Math.Max(1, (int)MathF.Round(clampedLogicalW * ScaleFactor));
            PhysicalHeight = Math.Max(1, (int)MathF.Round(clampedLogicalH * ScaleFactor));

            var metalLayerClass = ObjCRuntime.GetClass("CAMetalLayer");
            MetalLayerHandle = ObjCRuntime.Retain(ObjCRuntime.SendIntPtr(metalLayerClass, ObjCRuntime.Sel("layer")));
            if (MetalLayerHandle == 0)
            {
                throw new InvalidOperationException("CAMetalLayer.layer returned nil.");
            }

            MetalDeviceHandle = ObjCRuntime.CreateSystemDefaultMetalDevice();
            if (MetalDeviceHandle != 0)
            {
                ObjCRuntime.SendVoid(MetalLayerHandle, ObjCRuntime.Sel("setDevice:"), MetalDeviceHandle);
            }

            ObjCRuntime.SendVoid(MetalLayerHandle, ObjCRuntime.Sel("setPixelFormat:"), MtlPixelFormatBgra8Unorm);
            ObjCRuntime.SendVoid(MetalLayerHandle, ObjCRuntime.Sel("setFramebufferOnly:"), (byte)1);
            ObjCRuntime.SendVoid(MetalLayerHandle, ObjCRuntime.Sel("setContentsScale:"), ScaleFactor);
            ObjCRuntime.SendVoid(MetalLayerHandle, ObjCRuntime.Sel("setDrawableSize:"), new CGSize(PhysicalWidth, PhysicalHeight));

            // AppKit layer-hosting contract: assign custom CAMetalLayer BEFORE setWantsLayer:YES so AppKit
            // hosts our Metal layer instead of creating and substituting an internal backing layer.
            ObjCRuntime.SendVoid(ContentViewHandle, ObjCRuntime.Sel("setLayer:"), MetalLayerHandle);
            ObjCRuntime.SendVoid(ContentViewHandle, ObjCRuntime.Sel("setWantsLayer:"), (byte)1);

            _activateOnShow = options?.ActivateOnShow ?? true;
            _ownerWindowHandle = options?.OwnerWindowHandle ?? 0;
            ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("center"));
            if (options is not null
                && WindowOpacityMath.TryNormalize(options.Opacity, out var initialOpacity)
                && initialOpacity < 1f)
            {
                ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("setAlphaValue:"), (double)initialOpacity);
                WindowOpacity = initialOpacity;
            }
            _dragDropBridge = MacOsDragDropBridge.TryAttach(this);
            if (options?.DeferShow != true)
            {
                Show();
            }
            EventRouter.Register(NativeWindowHandle, DispatchNativeEvent);
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    /// <inheritdoc />
    public void Show()
    {
        if (_disposed || IsClosing || NativeWindowHandle == 0 || _shown || !OperatingSystem.IsMacOS())
        {
            return;
        }
        _shown = true;

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            if (_activateOnShow)
            {
                var isFirstLaunchWindow = _ownerWindowHandle == 0 && Interlocked.Exchange(ref s_initialAppActivated, 1) == 0;
                var isAppActive = _nsApp != 0 && ObjCRuntime.SendBool(_nsApp, ObjCRuntime.Sel("isActive")) != 0;
                if (isFirstLaunchWindow || isAppActive)
                {
                    ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("makeKeyAndOrderFront:"), 0);
                    if (isFirstLaunchWindow && _nsApp != 0)
                    {
                        ObjCRuntime.SendVoid(_nsApp, ObjCRuntime.Sel("activateIgnoringOtherApps:"), (byte)1);
                    }
                }
                else
                {
                    ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("orderFront:"), 0);
                }
            }
            else
            {
                ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("orderFront:"), 0);
            }

            _isVisible = ObjCRuntime.SendBool(NativeWindowHandle, ObjCRuntime.Sel("isVisible")) != 0;
            if (_isVisible)
            {
                _hasBeenVisible = true;
            }
            SetActiveState(ObjCRuntime.SendBool(NativeWindowHandle, ObjCRuntime.Sel("isKeyWindow")) != 0);
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    /// <inheritdoc />
    public bool TryActivate()
    {
        if (_disposed || IsClosing || NativeWindowHandle == 0 || !OperatingSystem.IsMacOS())
        {
            return false;
        }

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var isMini = ObjCRuntime.SendBool(NativeWindowHandle, ObjCRuntime.Sel("isMiniaturized")) != 0;
            var isVisible = ObjCRuntime.SendBool(NativeWindowHandle, ObjCRuntime.Sel("isVisible")) != 0;
            var isAppHidden = _nsApp != 0 && ObjCRuntime.SendBool(_nsApp, ObjCRuntime.Sel("isHidden")) != 0;
            var isAppActive = _nsApp != 0 && ObjCRuntime.SendBool(_nsApp, ObjCRuntime.Sel("isActive")) != 0;
            if (!isVisible || isMini || isAppHidden || !isAppActive)
            {
                return false;
            }

            ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("makeKeyAndOrderFront:"), 0);
            var activeNow = ObjCRuntime.SendBool(NativeWindowHandle, ObjCRuntime.Sel("isKeyWindow")) != 0;
            SetActiveState(activeNow);
            return activeNow;
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    private void SetActiveState(bool active)
    {
        if (IsActive == active) return;
        IsActive = active;
        ActivatedChanged?.Invoke(active);
    }

    /// <summary>Creates a <see cref="MacOsMetalDrawableSource"/> bound to this window's <c>CAMetalLayer</c>.</summary>
    public MacOsMetalDrawableSource CreateMetalDrawableSource()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var source = new MacOsMetalDrawableSource(MetalLayerHandle, PhysicalWidth, PhysicalHeight, ScaleFactor, retainLayer: true);
        if (_framebufferReadbackEnabled)
        {
            source.SetFramebufferReadbackPinned(true);
        }
        _attachedDrawableSource = source;
        return source;
    }

    /// <summary>
    /// Configures <c>CAMetalLayer.framebufferOnly</c> (<c>NO</c> when <paramref name="enabled"/> is true) so
    /// GPU-rendered Metal drawables can be read back continuously without per-frame toggling.
    /// Single-frame captures via <see cref="MacOsMetalDrawableSource.RequestNextFrameCapture"/> also toggle this automatically.
    /// </summary>
    public void SetFramebufferReadbackEnabled(bool enabled)
    {
        _framebufferReadbackEnabled = enabled;
        if (_attachedDrawableSource is { IsDisposed: false } attached)
        {
            attached.SetFramebufferReadbackPinned(enabled);
            return;
        }

        if (_disposed || MetalLayerHandle == 0 || !OperatingSystem.IsMacOS()) return;

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            ObjCRuntime.SendVoid(MetalLayerHandle, ObjCRuntime.Sel("setFramebufferOnly:"), enabled ? (byte)0 : (byte)1);
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public void SetTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (_disposed || NativeWindowHandle == 0 || !OperatingSystem.IsMacOS()) return;

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("setTitle:"), ObjCRuntime.CreateNSString(title));
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public bool TrySetWindowOpacity(float opacity)
    {
        if (_disposed || IsClosing || NativeWindowHandle == 0 || !OperatingSystem.IsMacOS())
        {
            return false;
        }

        if (!WindowOpacityMath.TryNormalize(opacity, out var normalized))
        {
            return false;
        }

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("setAlphaValue:"), (double)normalized);
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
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

    public void SetCursor(CursorKind cursor)
    {
        if (_cursor == cursor) return;
        _cursor = cursor;
        if (_disposed || NativeWindowHandle == 0 || !OperatingSystem.IsMacOS()) return;

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var nsCursorClass = ObjCRuntime.GetClass("NSCursor");
            var selectorName = MacOsKeyMap.GetCursorSelectorName(cursor);
            var cursorObj = ObjCRuntime.SendIntPtr(nsCursorClass, ObjCRuntime.Sel(selectorName));
            if (cursorObj != 0)
            {
                ObjCRuntime.SendVoid(cursorObj, ObjCRuntime.Sel("set"));
            }
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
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
        if (_disposed || NativeWindowHandle == 0) return false;
        _textInput.UpdateCaret(logicalCaretRect);
        return true;
    }

    public bool CancelImeComposition()
    {
        if (_disposed || NativeWindowHandle == 0) return false;
        _textInput.DiscardMarkedText();
        ImeCompositionCanceled?.Invoke();
        return true;
    }

    internal void ForwardImeStarted() => ImeCompositionStarted?.Invoke();
    internal void DiscardMarkedText() => _textInput.DiscardMarkedText();
    internal void ForwardImeUpdated(ImeCompositionUpdate update) => ImeCompositionUpdated?.Invoke(update);
    internal void ForwardImeCommitted(string text) => ImeCompositionCommitted?.Invoke(text);
    internal void ForwardImeEnded() => ImeCompositionEnded?.Invoke();

    public bool PollEvents()
    {
        if (_disposed || NativeWindowHandle == 0 || !OperatingSystem.IsMacOS()) return false;

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var selNextEvent = ObjCRuntime.Sel("nextEventMatchingMask:untilDate:inMode:dequeue:");
            var selSendEvent = ObjCRuntime.Sel("sendEvent:");

            while (!IsClosing)
            {
                var ev = ObjCRuntime.SendIntPtr(_nsApp, selNextEvent, EventMaskAny, 0, _defaultRunLoopMode, 1);
                if (ev == 0) break;

                // All NSWindows share this queue. The polling window need not own the event.
                var target = ObjCRuntime.SendIntPtr(ev, ObjCRuntime.Sel("window"));
                EventRouter.Dispatch(target, NativeWindowHandle, ev);
                ObjCRuntime.SendVoid(_nsApp, selSendEvent, ev);
            }

            SyncWindowGeometryAndState();
            return !IsClosing;
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public bool WaitForEvents(int timeoutMs = Timeout.Infinite)
    {
        if (_disposed || IsClosing || !OperatingSystem.IsMacOS()) return false;

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var nsDateClass = ObjCRuntime.GetClass("NSDate");
            var untilDate = timeoutMs < 0
                ? ObjCRuntime.SendIntPtr(nsDateClass, ObjCRuntime.Sel("distantFuture"))
                : ObjCRuntime.SendIntPtr(nsDateClass, ObjCRuntime.Sel("dateWithTimeIntervalSinceNow:"), timeoutMs / 1000.0);

            var ev = ObjCRuntime.SendIntPtr(
                _nsApp,
                ObjCRuntime.Sel("nextEventMatchingMask:untilDate:inMode:dequeue:"),
                EventMaskAny,
                untilDate,
                _defaultRunLoopMode,
                0);
            return ev != 0;
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public void PostWakeUp()
    {
        if (_disposed || IsClosing || _nsApp == 0 || !OperatingSystem.IsMacOS()) return;

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var nsEventClass = ObjCRuntime.GetClass("NSEvent");
            var wakeEvent = ObjCRuntime.SendIntPtr(
                nsEventClass,
                ObjCRuntime.Sel("otherEventWithType:location:modifierFlags:timestamp:windowNumber:context:subtype:data1:data2:"),
                EventApplicationDefined,
                default(CGPoint),
                0,
                0.0,
                0,
                0,
                0,
                0,
                0);
            if (wakeEvent != 0)
            {
                ObjCRuntime.SendVoid(_nsApp, ObjCRuntime.Sel("postEvent:atStart:"), wakeEvent, (byte)0);
            }
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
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
        if (NativeWindowHandle != 0 && OperatingSystem.IsMacOS())
        {
            var pool = ObjCRuntime.PushAutoreleasePool();
            try
            {
                ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("close"));
            }
            finally
            {
                ObjCRuntime.PopAutoreleasePool(pool);
            }
        }
        return true;
    }

    public bool SetClientSize(int logicalWidth, int logicalHeight)
    {
        if (_disposed || IsClosing || NativeWindowHandle == 0 || logicalWidth <= 0 || logicalHeight <= 0 || !OperatingSystem.IsMacOS())
        {
            return false;
        }

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("setContentSize:"), new CGSize(logicalWidth, logicalHeight));
            SyncWindowGeometryAndState();
            return true;
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public void Minimize()
    {
        if (_disposed || IsClosing || NativeWindowHandle == 0 || !OperatingSystem.IsMacOS()) return;
        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("miniaturize:"), 0);
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public void Maximize()
    {
        if (_disposed || IsClosing || NativeWindowHandle == 0 || !OperatingSystem.IsMacOS()) return;
        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            if (ObjCRuntime.SendBool(NativeWindowHandle, ObjCRuntime.Sel("isZoomed")) == 0)
            {
                ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("zoom:"), 0);
            }
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public void Restore()
    {
        if (_disposed || IsClosing || NativeWindowHandle == 0 || !OperatingSystem.IsMacOS()) return;
        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            if (ObjCRuntime.SendBool(NativeWindowHandle, ObjCRuntime.Sel("isMiniaturized")) != 0)
            {
                ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("deminiaturize:"), 0);
            }
            else if (ObjCRuntime.SendBool(NativeWindowHandle, ObjCRuntime.Sel("isZoomed")) != 0)
            {
                ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("zoom:"), 0);
            }
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public void ToggleMaximize()
    {
        if (_disposed || IsClosing || NativeWindowHandle == 0 || !OperatingSystem.IsMacOS()) return;
        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("zoom:"), 0);
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public void BeginMoveDrag()
    {
        if (_disposed || IsClosing || NativeWindowHandle == 0 || _lastMouseDownEvent == 0 || !OperatingSystem.IsMacOS()) return;
        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("performWindowDragWithEvent:"), _lastMouseDownEvent);
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public void BeginResizeDrag(WindowResizeEdge edge)
    {
        // On macOS, FullSizeContentView + StyleResizable provides native OS edge/corner resizing directly.
        _ = edge;
        _ = MaximizeButtonNcHoverChanged;
    }

    private void DispatchNativeEvent(nint ev)
    {
        if (IsClosing || _disposed)
        {
            return;
        }

        var evType = ObjCRuntime.SendNUInt(ev, ObjCRuntime.Sel("type"));
        switch (evType)
        {
            case EventMouseMoved:
            case EventLeftMouseDragged:
            {
                var (lx, ly) = ReadLogicalPointer(ev);
                if (CursorResolver is { } resolver)
                {
                    SetCursor(resolver());
                }
                PointerMoved?.Invoke(lx, ly);
                break;
            }
            case EventLeftMouseDown:
            {
                if (_lastMouseDownEvent != 0)
                {
                    ObjCRuntime.Release(_lastMouseDownEvent);
                }
                // Retain the autoreleased NSEvent across PollEvents() autorelease pool boundaries so BeginMoveDrag never UAFs.
                _lastMouseDownEvent = ObjCRuntime.Retain(ev);
                var (lx, ly) = ReadLogicalPointer(ev);
                var clickCount = ObjCRuntime.SendNInt(ev, ObjCRuntime.Sel("clickCount"));
                if (clickCount >= 2)
                {
                    PointerDoubleClick?.Invoke(lx, ly);
                }
                else
                {
                    PointerDown?.Invoke(lx, ly);
                }
                break;
            }
            case EventLeftMouseUp:
            {
                if (_lastMouseDownEvent != 0)
                {
                    ObjCRuntime.Release(_lastMouseDownEvent);
                    _lastMouseDownEvent = 0;
                }
                var (lx, ly) = ReadLogicalPointer(ev);
                PointerUp?.Invoke(lx, ly);
                break;
            }
            case EventScrollWheel:
            {
                var (lx, ly) = ReadLogicalPointer(ev);
                var dx = ObjCRuntime.SendDouble(ev, ObjCRuntime.Sel("scrollingDeltaX"));
                var dy = ObjCRuntime.SendDouble(ev, ObjCRuntime.Sel("scrollingDeltaY"));
                var precise = ObjCRuntime.SendBool(ev, ObjCRuntime.Sel("hasPreciseScrollingDeltas")) != 0;
                MouseWheel?.Invoke(MacOsKeyMap.DecodeScrollWheel(lx, ly, dx, dy, precise));
                break;
            }
            case EventKeyDown:
            {
                var keyCode = ObjCRuntime.SendUShort(ev, ObjCRuntime.Sel("keyCode"));
                var modFlags = ObjCRuntime.SendNUInt(ev, ObjCRuntime.Sel("modifierFlags"));
                var vk = MacOsKeyMap.MapKeyCode(keyCode);
                var mods = MacOsKeyMap.MapModifiers(modFlags);
                if (ImeBridge.IsTextInputActive && (mods & (KeyModifiers.Control | KeyModifiers.Meta)) == 0
                    && _textInput.HandleKey(ev))
                {
                    // AppKit has already delivered marked or committed text.
                    break;
                }
                if (vk != VirtualKey.None)
                {
                    VirtualKeyDown?.Invoke(vk, mods);
                    var legacyKey = DesktopKeyMapper.ToDesktopKey(vk);
                    if (legacyKey != DesktopKey.Unknown)
                    {
                        KeyDown?.Invoke(legacyKey);
                    }
                }

                if ((mods & (KeyModifiers.Control | KeyModifiers.Meta)) == 0)
                {
                    var charsObj = ObjCRuntime.SendIntPtr(ev, ObjCRuntime.Sel("characters"));
                    var text = ObjCRuntime.ReadNSString(charsObj);
                    if (!string.IsNullOrEmpty(text) && !char.IsControl(text[0]))
                    {
                        TextInput?.Invoke(text);
                    }
                }
                break;
            }
        }
    }

    private (float LogicalX, float LogicalY) ReadLogicalPointer(nint ev)
    {
        var location = ObjCRuntime.SendCGPoint(ev, ObjCRuntime.Sel("locationInWindow"));
        var contentHeight = Math.Max(1.0, (double)LogicalHeight);
        return MacOsKeyMap.CocoaPointToLogical(location, contentHeight);
    }

    private void SyncWindowGeometryAndState()
    {
        if (NativeWindowHandle == 0 || ContentViewHandle == 0) return;

        var isMini = ObjCRuntime.SendBool(NativeWindowHandle, ObjCRuntime.Sel("isMiniaturized")) != 0;
        var isVisible = ObjCRuntime.SendBool(NativeWindowHandle, ObjCRuntime.Sel("isVisible")) != 0;
        var isAppHidden = _nsApp != 0 && ObjCRuntime.SendBool(_nsApp, ObjCRuntime.Sel("isHidden")) != 0;
        var isKey = ObjCRuntime.SendBool(NativeWindowHandle, ObjCRuntime.Sel("isKeyWindow")) != 0;
        _isVisible = isVisible && !isMini && !isAppHidden;
        SetActiveState(isKey && _isVisible);
        if (isVisible)
        {
            _hasBeenVisible = true;
        }
        else if (_hasBeenVisible && !isMini && !isAppHidden)
        {
            var closeArgs = new WindowClosingEventArgs(WindowCloseReason.User);
            Closing?.Invoke(closeArgs);
            if (closeArgs.Cancel)
            {
                ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("makeKeyAndOrderFront:"), 0);
                return;
            }
            IsClosing = true;
            return;
        }

        if (isMini != IsMinimized)
        {
            IsMinimized = isMini;
            if (isMini)
            {
                UpdateWindowState(WindowVisualState.Minimized);
            }
            MinimizedStateChanged?.Invoke(isMini);
            if (isMini)
            {
                PhysicalWidth = 0;
                PhysicalHeight = 0;
                Resized?.Invoke(0, 0, ScaleFactor);
                return;
            }
        }

        if (isMini) return;

        var isZoomed = ObjCRuntime.SendBool(NativeWindowHandle, ObjCRuntime.Sel("isZoomed")) != 0;
        UpdateWindowState(isZoomed ? WindowVisualState.Maximized : WindowVisualState.Normal);

        var rawScale = ObjCRuntime.SendDouble(NativeWindowHandle, ObjCRuntime.Sel("backingScaleFactor"));
        var nextScale = rawScale > 0.0 ? MathF.Max(0.5f, (float)rawScale) : ScaleFactor;
        var scaleChanged = MathF.Abs(nextScale - ScaleFactor) > 0.001f;

        var bounds = ObjCRuntime.SendCGRect(ContentViewHandle, ObjCRuntime.Sel("bounds"));
        var nextPhysW = Math.Max(1, (int)Math.Round(bounds.Width * nextScale));
        var nextPhysH = Math.Max(1, (int)Math.Round(bounds.Height * nextScale));

        if (scaleChanged)
        {
            ScaleFactor = nextScale;
            ObjCRuntime.SendVoid(MetalLayerHandle, ObjCRuntime.Sel("setContentsScale:"), nextScale);
            DpiChanged?.Invoke(nextScale);
        }

        if (nextPhysW != PhysicalWidth || nextPhysH != PhysicalHeight || scaleChanged)
        {
            PhysicalWidth = nextPhysW;
            PhysicalHeight = nextPhysH;
            ObjCRuntime.SendVoid(MetalLayerHandle, ObjCRuntime.Sel("setDrawableSize:"), new CGSize(nextPhysW, nextPhysH));
            Resized?.Invoke(nextPhysW, nextPhysH, ScaleFactor);
            PaintRequested?.Invoke();
        }
    }

    private void UpdateWindowState(WindowVisualState next)
    {
        if (WindowState == next) return;
        WindowState = next;
        WindowStateChanged?.Invoke(next);
    }

    internal void RaiseExternalDragDrop(ExternalDragEventArgs args)
        => ExternalDragDrop?.Invoke(args);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        EventRouter.Unregister(NativeWindowHandle);
        IsClosing = true;
        _isVisible = false;
        SetActiveState(false);

        if (Interlocked.Exchange(ref _destroyingNotified, 1) == 0)
        {
            Destroying?.Invoke();
        }

        _dragDropBridge?.Dispose();
        _dragDropBridge = null;
        _textInput.Dispose();
        ImeBridge.Dispose();

        if (OperatingSystem.IsMacOS())
        {
            var pool = ObjCRuntime.PushAutoreleasePool();
            try
            {
                if (_lastMouseDownEvent != 0)
                {
                    ObjCRuntime.Release(_lastMouseDownEvent);
                    _lastMouseDownEvent = 0;
                }
                if (NativeWindowHandle != 0)
                {
                    ObjCRuntime.SendVoid(NativeWindowHandle, ObjCRuntime.Sel("close"));
                    ObjCRuntime.Release(NativeWindowHandle);
                    NativeWindowHandle = 0;
                }
                if (MetalLayerHandle != 0)
                {
                    ObjCRuntime.Release(MetalLayerHandle);
                    MetalLayerHandle = 0;
                }
                if (MetalDeviceHandle != 0)
                {
                    ObjCRuntime.Release(MetalDeviceHandle);
                    MetalDeviceHandle = 0;
                }
                if (_defaultRunLoopMode != 0)
                {
                    ObjCRuntime.Release(_defaultRunLoopMode);
                }
            }
            finally
            {
                ObjCRuntime.PopAutoreleasePool(pool);
            }
        }

        ContentViewHandle = 0;
    }
}

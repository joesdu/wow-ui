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

    private readonly nint _nsApp;
    private readonly nint _defaultRunLoopMode;
    private nint _nsWindow;
    private nint _contentView;
    private nint _metalLayer;
    private nint _metalDevice;
    private MacOsMetalDrawableSource? _attachedDrawableSource;
    private bool _framebufferReadbackEnabled;
    private MacOsDragDropBridge? _dragDropBridge;
    private static int s_initialAppActivated;
    private readonly WindowChromeMode _chromeMode;
    private readonly bool _usesNativeTrafficLights;
    private readonly bool _activateOnShow;
    private readonly nint _ownerWindowHandle;
    private float _nativeTitleBarHeight;
    private WindowVisualState _windowState = WindowVisualState.Normal;
    private float _windowOpacity = 1f;
    private nint _lastMouseDownEvent;
    private CursorKind _cursor = CursorKind.Default;
    private bool _pointerCaptured;
    private bool _shown;
    private bool _isActive;
    private bool _isVisible;
    private bool _hasBeenVisible;
    private int _destroyingNotified;
    private bool _disposed;

    public TargetPlatformKind Platform => TargetPlatformKind.MacOS;
    public WindowChromeMode ChromeMode => _chromeMode;
    public WindowVisualState WindowState => _windowState;
    public bool IsMaximized => _windowState == WindowVisualState.Maximized;
    public bool IsActive => _isActive;
    public bool IsVisible => OperatingSystem.IsMacOS() && !_disposed && !IsClosing && _nsWindow != 0 && _isVisible;
    public bool SupportsActivation => OperatingSystem.IsMacOS() && !_disposed && !IsClosing && _nsWindow != 0;
    public bool SupportsWindowOpacity => OperatingSystem.IsMacOS() && _nsWindow != 0 && !_disposed;
    public float WindowOpacity => _windowOpacity;
    public bool UsesNativeTrafficLights => _usesNativeTrafficLights;
    public float NativeTitleBarHeight => _nativeTitleBarHeight;
    public nint NativeWindowHandle => _nsWindow;
    public nint ContentViewHandle => _contentView;
    public nint MetalLayerHandle => _metalLayer;
    public nint MetalDeviceHandle => _metalDevice;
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
        _chromeMode = options?.ChromeMode ?? WindowChromeMode.System;
        _usesNativeTrafficLights = _chromeMode == WindowChromeMode.Borderless && (options?.UseNativeMacOsTrafficLights ?? true);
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
            var styleMask = _chromeMode == WindowChromeMode.Borderless
                ? DefaultStyleMask | StyleFullSizeContentView
                : DefaultStyleMask;
            _nsWindow = ObjCRuntime.SendIntPtr(
                allocated,
                ObjCRuntime.Sel("initWithContentRect:styleMask:backing:defer:"),
                initialRect,
                styleMask,
                BackingStoreBuffered,
                0);

            if (_nsWindow == 0)
            {
                throw new InvalidOperationException("NSWindow initWithContentRect:styleMask:backing:defer: returned nil.");
            }

            ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("setReleasedWhenClosed:"), (byte)0);
            ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("setAcceptsMouseMovedEvents:"), (byte)1);
            ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("setTitle:"), ObjCRuntime.CreateNSString(title));

            if (_chromeMode == WindowChromeMode.Borderless)
            {
                // Transparent full-size content view preserves native macOS shadow, rounded corners, and edge resizing.
                ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("setTitlebarAppearsTransparent:"), (byte)1);
                ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("setTitleVisibility:"), WindowTitleHidden);
                ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("setMovableByWindowBackground:"), (byte)0);

                if (_usesNativeTrafficLights)
                {
                    var frameRect = ObjCRuntime.SendCGRect(_nsWindow, ObjCRuntime.Sel("frame"));
                    var layoutRect = ObjCRuntime.SendCGRect(_nsWindow, ObjCRuntime.Sel("contentLayoutRect"));
                    var measuredBar = (float)(frameRect.Height - layoutRect.Height);
                    _nativeTitleBarHeight = measuredBar is >= 20f and <= 64f ? measuredBar : 28f;
                }
                else
                {
                    // Hide system traffic lights when caller opts into custom-drawn controls while keeping native shadow & resize.
                    for (var btnType = 0; btnType <= 2; btnType++)
                    {
                        var stdBtn = ObjCRuntime.SendIntPtr(_nsWindow, ObjCRuntime.Sel("standardWindowButton:"), (nint)btnType);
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
                ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("setContentMinSize:"), new CGSize(minW, minH));
            }

            _contentView = ObjCRuntime.SendIntPtr(_nsWindow, ObjCRuntime.Sel("contentView"));
            if (_contentView == 0)
            {
                throw new InvalidOperationException("NSWindow.contentView returned nil.");
            }

            var backingScale = ObjCRuntime.SendDouble(_nsWindow, ObjCRuntime.Sel("backingScaleFactor"));
            ScaleFactor = backingScale > 0.0 ? MathF.Max(0.5f, (float)backingScale) : 1f;
            PhysicalWidth = Math.Max(1, (int)MathF.Round(clampedLogicalW * ScaleFactor));
            PhysicalHeight = Math.Max(1, (int)MathF.Round(clampedLogicalH * ScaleFactor));

            var metalLayerClass = ObjCRuntime.GetClass("CAMetalLayer");
            _metalLayer = ObjCRuntime.Retain(ObjCRuntime.SendIntPtr(metalLayerClass, ObjCRuntime.Sel("layer")));
            if (_metalLayer == 0)
            {
                throw new InvalidOperationException("CAMetalLayer.layer returned nil.");
            }

            _metalDevice = ObjCRuntime.CreateSystemDefaultMetalDevice();
            if (_metalDevice != 0)
            {
                ObjCRuntime.SendVoid(_metalLayer, ObjCRuntime.Sel("setDevice:"), _metalDevice);
            }

            ObjCRuntime.SendVoid(_metalLayer, ObjCRuntime.Sel("setPixelFormat:"), MtlPixelFormatBgra8Unorm);
            ObjCRuntime.SendVoid(_metalLayer, ObjCRuntime.Sel("setFramebufferOnly:"), (byte)1);
            ObjCRuntime.SendVoid(_metalLayer, ObjCRuntime.Sel("setContentsScale:"), ScaleFactor);
            ObjCRuntime.SendVoid(_metalLayer, ObjCRuntime.Sel("setDrawableSize:"), new CGSize(PhysicalWidth, PhysicalHeight));

            // AppKit layer-hosting contract: assign custom CAMetalLayer BEFORE setWantsLayer:YES so AppKit
            // hosts our Metal layer instead of creating and substituting an internal backing layer.
            ObjCRuntime.SendVoid(_contentView, ObjCRuntime.Sel("setLayer:"), _metalLayer);
            ObjCRuntime.SendVoid(_contentView, ObjCRuntime.Sel("setWantsLayer:"), (byte)1);

            _activateOnShow = options?.ActivateOnShow ?? true;
            _ownerWindowHandle = options?.OwnerWindowHandle ?? 0;
            ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("center"));
            if (options is not null
                && WindowOpacityMath.TryNormalize(options.Opacity, out var initialOpacity)
                && initialOpacity < 1f)
            {
                ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("setAlphaValue:"), (double)initialOpacity);
                _windowOpacity = initialOpacity;
            }
            _dragDropBridge = MacOsDragDropBridge.TryAttach(this);
            if (options?.DeferShow != true)
            {
                Show();
            }
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    /// <inheritdoc />
    public void Show()
    {
        if (_disposed || IsClosing || _nsWindow == 0 || _shown || !OperatingSystem.IsMacOS())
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
                    ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("makeKeyAndOrderFront:"), 0);
                    if (isFirstLaunchWindow && _nsApp != 0)
                    {
                        ObjCRuntime.SendVoid(_nsApp, ObjCRuntime.Sel("activateIgnoringOtherApps:"), (byte)1);
                    }
                }
                else
                {
                    ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("orderFront:"), 0);
                }
            }
            else
            {
                ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("orderFront:"), 0);
            }

            _isVisible = ObjCRuntime.SendBool(_nsWindow, ObjCRuntime.Sel("isVisible")) != 0;
            if (_isVisible)
            {
                _hasBeenVisible = true;
            }
            SetActiveState(ObjCRuntime.SendBool(_nsWindow, ObjCRuntime.Sel("isKeyWindow")) != 0);
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    /// <inheritdoc />
    public bool TryActivate()
    {
        if (_disposed || IsClosing || _nsWindow == 0 || !OperatingSystem.IsMacOS())
        {
            return false;
        }

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var isMini = ObjCRuntime.SendBool(_nsWindow, ObjCRuntime.Sel("isMiniaturized")) != 0;
            var isVisible = ObjCRuntime.SendBool(_nsWindow, ObjCRuntime.Sel("isVisible")) != 0;
            var isAppHidden = _nsApp != 0 && ObjCRuntime.SendBool(_nsApp, ObjCRuntime.Sel("isHidden")) != 0;
            var isAppActive = _nsApp != 0 && ObjCRuntime.SendBool(_nsApp, ObjCRuntime.Sel("isActive")) != 0;
            if (!isVisible || isMini || isAppHidden || !isAppActive)
            {
                return false;
            }

            ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("makeKeyAndOrderFront:"), 0);
            var activeNow = ObjCRuntime.SendBool(_nsWindow, ObjCRuntime.Sel("isKeyWindow")) != 0;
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
        if (_isActive == active) return;
        _isActive = active;
        ActivatedChanged?.Invoke(active);
    }

    /// <summary>Creates a <see cref="MacOsMetalDrawableSource"/> bound to this window's <c>CAMetalLayer</c>.</summary>
    public MacOsMetalDrawableSource CreateMetalDrawableSource()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var source = new MacOsMetalDrawableSource(_metalLayer, PhysicalWidth, PhysicalHeight, ScaleFactor, retainLayer: true);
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

        if (_disposed || _metalLayer == 0 || !OperatingSystem.IsMacOS()) return;

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            ObjCRuntime.SendVoid(_metalLayer, ObjCRuntime.Sel("setFramebufferOnly:"), enabled ? (byte)0 : (byte)1);
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public void SetTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (_disposed || _nsWindow == 0 || !OperatingSystem.IsMacOS()) return;

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("setTitle:"), ObjCRuntime.CreateNSString(title));
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public bool TrySetWindowOpacity(float opacity)
    {
        if (_disposed || IsClosing || _nsWindow == 0 || !OperatingSystem.IsMacOS())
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
            ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("setAlphaValue:"), (double)normalized);
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }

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
        if (_disposed || _nsWindow == 0 || !OperatingSystem.IsMacOS()) return;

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
        if (_disposed || _nsWindow == 0) return false;
        // NSTextInputClient queries firstRectForCharacterRange:actualRange: via MacOsImeBridge.
        _ = logicalCaretRect;
        return true;
    }

    public bool CancelImeComposition()
    {
        if (_disposed || _nsWindow == 0) return false;
        ImeCompositionCanceled?.Invoke();
        ImeCompositionEnded?.Invoke();
        return true;
    }

    internal void ForwardImeStarted() => ImeCompositionStarted?.Invoke();
    internal void ForwardImeUpdated(ImeCompositionUpdate update) => ImeCompositionUpdated?.Invoke(update);
    internal void ForwardImeCommitted(string text) => ImeCompositionCommitted?.Invoke(text);
    internal void ForwardImeEnded() => ImeCompositionEnded?.Invoke();

    public bool PollEvents()
    {
        if (_disposed || _nsWindow == 0 || !OperatingSystem.IsMacOS()) return false;

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var selNextEvent = ObjCRuntime.Sel("nextEventMatchingMask:untilDate:inMode:dequeue:");
            var selSendEvent = ObjCRuntime.Sel("sendEvent:");

            while (!IsClosing)
            {
                var ev = ObjCRuntime.SendIntPtr(_nsApp, selNextEvent, EventMaskAny, 0, _defaultRunLoopMode, 1);
                if (ev == 0) break;

                DispatchNativeEvent(ev);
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
        if (_nsWindow != 0 && OperatingSystem.IsMacOS())
        {
            var pool = ObjCRuntime.PushAutoreleasePool();
            try
            {
                ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("close"));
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
        if (_disposed || IsClosing || _nsWindow == 0 || logicalWidth <= 0 || logicalHeight <= 0 || !OperatingSystem.IsMacOS())
        {
            return false;
        }

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("setContentSize:"), new CGSize(logicalWidth, logicalHeight));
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
        if (_disposed || IsClosing || _nsWindow == 0 || !OperatingSystem.IsMacOS()) return;
        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("miniaturize:"), 0);
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public void Maximize()
    {
        if (_disposed || IsClosing || _nsWindow == 0 || !OperatingSystem.IsMacOS()) return;
        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            if (ObjCRuntime.SendBool(_nsWindow, ObjCRuntime.Sel("isZoomed")) == 0)
            {
                ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("zoom:"), 0);
            }
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public void Restore()
    {
        if (_disposed || IsClosing || _nsWindow == 0 || !OperatingSystem.IsMacOS()) return;
        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            if (ObjCRuntime.SendBool(_nsWindow, ObjCRuntime.Sel("isMiniaturized")) != 0)
            {
                ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("deminiaturize:"), 0);
            }
            else if (ObjCRuntime.SendBool(_nsWindow, ObjCRuntime.Sel("isZoomed")) != 0)
            {
                ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("zoom:"), 0);
            }
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public void ToggleMaximize()
    {
        if (_disposed || IsClosing || _nsWindow == 0 || !OperatingSystem.IsMacOS()) return;
        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("zoom:"), 0);
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public void BeginMoveDrag()
    {
        if (_disposed || IsClosing || _nsWindow == 0 || _lastMouseDownEvent == 0 || !OperatingSystem.IsMacOS()) return;
        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("performWindowDragWithEvent:"), _lastMouseDownEvent);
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
        var evWindow = ObjCRuntime.SendIntPtr(ev, ObjCRuntime.Sel("window"));
        if (evWindow != 0 && evWindow != _nsWindow)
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
        if (_nsWindow == 0 || _contentView == 0) return;

        var isMini = ObjCRuntime.SendBool(_nsWindow, ObjCRuntime.Sel("isMiniaturized")) != 0;
        var isVisible = ObjCRuntime.SendBool(_nsWindow, ObjCRuntime.Sel("isVisible")) != 0;
        var isAppHidden = _nsApp != 0 && ObjCRuntime.SendBool(_nsApp, ObjCRuntime.Sel("isHidden")) != 0;
        var isKey = ObjCRuntime.SendBool(_nsWindow, ObjCRuntime.Sel("isKeyWindow")) != 0;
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
                ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("makeKeyAndOrderFront:"), 0);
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

        var isZoomed = ObjCRuntime.SendBool(_nsWindow, ObjCRuntime.Sel("isZoomed")) != 0;
        UpdateWindowState(isZoomed ? WindowVisualState.Maximized : WindowVisualState.Normal);

        var rawScale = ObjCRuntime.SendDouble(_nsWindow, ObjCRuntime.Sel("backingScaleFactor"));
        var nextScale = rawScale > 0.0 ? MathF.Max(0.5f, (float)rawScale) : ScaleFactor;
        var scaleChanged = MathF.Abs(nextScale - ScaleFactor) > 0.001f;

        var bounds = ObjCRuntime.SendCGRect(_contentView, ObjCRuntime.Sel("bounds"));
        var nextPhysW = Math.Max(1, (int)Math.Round(bounds.Width * nextScale));
        var nextPhysH = Math.Max(1, (int)Math.Round(bounds.Height * nextScale));

        if (scaleChanged)
        {
            ScaleFactor = nextScale;
            ObjCRuntime.SendVoid(_metalLayer, ObjCRuntime.Sel("setContentsScale:"), nextScale);
            DpiChanged?.Invoke(nextScale);
        }

        if (nextPhysW != PhysicalWidth || nextPhysH != PhysicalHeight || scaleChanged)
        {
            PhysicalWidth = nextPhysW;
            PhysicalHeight = nextPhysH;
            ObjCRuntime.SendVoid(_metalLayer, ObjCRuntime.Sel("setDrawableSize:"), new CGSize(nextPhysW, nextPhysH));
            Resized?.Invoke(nextPhysW, nextPhysH, ScaleFactor);
            PaintRequested?.Invoke();
        }
    }

    private void UpdateWindowState(WindowVisualState next)
    {
        if (_windowState == next) return;
        _windowState = next;
        WindowStateChanged?.Invoke(next);
    }

    internal void RaiseExternalDragDrop(ExternalDragEventArgs args)
        => ExternalDragDrop?.Invoke(args);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        IsClosing = true;
        _isVisible = false;
        SetActiveState(false);

        if (Interlocked.Exchange(ref _destroyingNotified, 1) == 0)
        {
            Destroying?.Invoke();
        }

        _dragDropBridge?.Dispose();
        _dragDropBridge = null;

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
                if (_nsWindow != 0)
                {
                    ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("close"));
                    ObjCRuntime.Release(_nsWindow);
                    _nsWindow = 0;
                }
                if (_metalLayer != 0)
                {
                    ObjCRuntime.Release(_metalLayer);
                    _metalLayer = 0;
                }
                if (_metalDevice != 0)
                {
                    ObjCRuntime.Release(_metalDevice);
                    _metalDevice = 0;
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

        _contentView = 0;
    }
}

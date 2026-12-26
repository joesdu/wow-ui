using Microsoft.Extensions.DependencyInjection;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Android;
using WowUI.Platform.Mobile.Ios;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Mobile;

/// <summary>
/// One running WowUI mobile UI session (Android or iOS): node arena, reactive scheduler, pluggable GPU render backend,
/// Flexbox layout engine, on-demand frame pipeline, multi-touch gesture router, safe-area/keyboard padding,
/// registered design systems, and mounted root component.
/// </summary>
public sealed class WowUIMobileSession : IDisposable
{
    private const float MaxInitialFlingSpeedPxPerSec = 4500f;
    private const float MinStartFlingSpeedPxPerSec = 60f;
    private const float MinContinueFlingSpeedPxPerSec = 18f;
    private const float FlingDecayRatePerSec = 3.2f;
    private const float MaxOverscrollPx = 72f;
    private const float OverscrollSpringDecayPerSec = 14.0f;

    private readonly WowUIMobileOptions _options;
    private readonly IWowUIDesignSystem[] _designSystems;
    private readonly List<IDisposable> _designSystemHandles = [];
    private readonly IDisposable _fileDialogAmbientHandle;
    private readonly IDisposable _inputServicesAmbientHandle;
    private readonly IDisposable _hapticsAmbientHandle;
    private readonly StyleSheetCache _defaultStyleCache = new();
    private readonly ResolvedTheme _defaultTheme = ThemeEngine.Resolve();
    private readonly bool _ownsPlatformHost;
    private readonly AndroidImeBridge? _androidIme;
    private readonly IosImeBridge? _iosIme;
    private NodeId _lastScrolledNode = NodeId.None;
    private NodeId _flingNode = NodeId.None;
    private float _flingVelocityX;
    private float _flingVelocityY;
    private bool _isFlingActive;
    private NodeId _overscrollNode = NodeId.None;
    private float _overscrollOffsetY;
    private bool _isOverscrollRebounding;
    private float _lastContentWidth;
    private float _lastContentHeight;
    private bool _lastIsDarkTheme;
    private bool _lastCanHandleBack;
    private bool _ownsRootComponent;
    private bool _disposed;

    internal WowUIMobileSession(
        MobilePlatformHost platform,
        bool ownsPlatformHost,
        IServiceProvider services,
        WowUIMobileOptions options,
        IEnumerable<IWowUIDesignSystem> designSystems)
    {
        Platform = platform;
        _ownsPlatformHost = ownsPlatformHost;
        _options = options;
        _designSystems = designSystems.ToArray();

        var backendFactory = services.GetService<IWowUIRenderBackendFactory>();
        Backend = platform.CreateRenderBackend(backendFactory);
        Arena = new NodeArena();
        var fileDialogs = ((IPlatformHost)platform).FileDialogs;
        _fileDialogAmbientHandle = FileDialogAmbient.Register(Arena, fileDialogs);
        Scheduler = ReactiveScheduler.Current;
        Scheduler.FrameWorkEnqueued += RequestRender;
        Dispatcher = platform.Dispatcher;

        Layout = new FlexLayoutEngine(Backend.TextMeasurer);
        Pipeline = new RenderFramePipeline(Arena, Scheduler, Layout, Backend)
        {
            EnableAutoFadingScrollbars = options.EnableAutoFadingScrollbars
        };
        NodeImageBinding.AttachPipeline(Arena, Pipeline);
        _inputServicesAmbientHandle = InputServicesAmbient.Register(
            Arena,
            clipboard: platform.Clipboard,
            imeBridge: platform.ImeBridge,
            textMeasurer: Layout.TextMeasurer);
        _hapticsAmbientHandle = MobileHapticsAmbient.Register(Arena, platform.Haptics);
        var animations = new AnimationController();
        animations.AttachToArena(Arena);
        Pipeline.Animations = animations;

        var root = Arena.CreateNode(ElementTag.Root, "WowUIMobileRoot");
        Pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(Arena, root);
        var focus = new FocusManager(Arena);
        var overlays = PortalOverlayManager.Create(Arena, root, focus);

        Context = new WowUIContext(Arena, root, Scheduler, Layout, focus, overlays, animations, services, RequestRender)
        {
            FileDialogs = fileDialogs
        };
        Pipeline.AfterReactiveFlushHook = () =>
        {
            if (Context.IsThemeInvalidated)
            {
                ApplyTheme();
            }
        };
        Context.BackNavigationStateChanged += NotifyBackStateChanged;
        Pipeline.AnimationActivePredicate = () => _isFlingActive || _isOverscrollRebounding;
        Pipeline.FrameActivePredicate = () => Context.HasActiveFrameDrivers;

        var metrics = platform.CurrentMetrics;
        SafeAreaSignal = new Signal<SafeAreaInsets>(metrics.SafeArea);
        IsKeyboardVisibleSignal = new Signal<bool>(metrics.SafeArea.KeyboardHeight > 0.5f);
        var initialW = metrics.LogicalWidth > 0f ? metrics.LogicalWidth : 393f;
        var initialH = metrics.LogicalHeight > 0f ? metrics.LogicalHeight : 852f;
        Context.SetViewport(initialW, initialH, metrics.ScaleFactor);
        Context.SetSafeArea(metrics.SafeArea);
        SyncSafeAreaViewport(metrics, resolveSubtree: false);

        foreach (var designSystem in _designSystems)
        {
            if (designSystem.Attach(Context) is { } handle)
            {
                _designSystemHandles.Add(handle);
            }
        }

        TouchRouter = new TouchInputRouter(
            Arena,
            root,
            options.TimeProvider,
            hitTester: (x, y) => Layout.HitTest(Arena, root, x, y));
        TouchRouter.ScrollImpulseGenerated += OnTouchScrollImpulse;
        Arena.AddEventListener(root, EventKind.PointerDown, OnRootPointerDown, useCapture: true);
        Arena.AddEventListener(root, EventKind.Scroll, OnRootTouchScroll);
        platform.AttachTouchRouter(TouchRouter);

        platform.ImeBridge.CompositionUpdated += OnImeCompositionUpdated;
        platform.ImeBridge.CompositionCommitted += OnImeCompositionCommitted;
        platform.ImeBridge.CompositionEnded += OnImeCompositionEnded;
        if (platform.ImeBridge is AndroidImeBridge androidIme)
        {
            _androidIme = androidIme;
            androidIme.SurroundingTextDeleteRequested += OnAndroidSurroundingTextDelete;
            androidIme.SpecialKeyPressed += OnPlatformSpecialKeyPressed;
        }
        else if (platform.ImeBridge is IosImeBridge iosIme)
        {
            _iosIme = iosIme;
            iosIme.BackwardDeleteRequested += OnIosBackwardDelete;
            iosIme.SpecialKeyPressed += OnPlatformSpecialKeyPressed;
        }
        if (options.AttachAccessibility)
        {
            platform.AccessibilityBridge.Attach(Arena, root);
        }

        platform.SafeAreaChanged += OnSafeAreaChanged;
        platform.SurfaceStateChanged += OnSurfaceStateChanged;

        DeveloperTools = services.GetService(typeof(IWowUIMobileDeveloperToolsRuntime)) is IWowUIMobileDeveloperToolsRuntime devToolsRuntime
            ? devToolsRuntime.Attach(this)
            : NullMobileDeveloperTools.Instance;

        ApplySafeAreaPadding(metrics.SafeArea);
        if (_designSystems.Length > 0)
        {
            ApplyTheme();
        }
        else
        {
            Context.ActiveTheme = _defaultTheme;
            Context.ActiveStyleCache = _defaultStyleCache;
            _lastIsDarkTheme = IsDarkTheme;
            ThemeAmbient.Publish(Arena, in _defaultTheme, _defaultStyleCache);
        }
    }

    /// <summary>Raised right before <see cref="RenderFrame"/> ticks the pipeline.</summary>
    public event Action<double>? FrameStarting;

    /// <summary>Raised after every non-skipped frame.</summary>
    public event Action<FrameMetrics>? FrameRendered;

    /// <summary>Raised whenever hardware safe-area or virtual-keyboard insets change.</summary>
    public event Action<SafeAreaInsets>? SafeAreaUpdated;

    /// <summary>Raised whenever the active IME composing (preedit) string changes (empty when composition ends).</summary>
    public event Action<string>? ImeCompositionChanged;

    /// <summary>Raised whenever <see cref="IsDarkTheme"/> flips between light and dark palettes during <see cref="ApplyTheme"/>.</summary>
    public event Action<bool>? DarkThemeChanged;

    /// <summary>Raised whenever <see cref="CanHandleBack"/> changes (used by Android predictive back and iOS swipe-back hosts).</summary>
    public event Action<bool>? BackStateChanged;

    /// <summary>Raised whenever <see cref="RequestRender"/> marks the pipeline dirty so native hosts can schedule a frame.</summary>
    public event Action? RenderRequested;

    /// <summary>Raised whenever an incoming Deep Link, App Link, or Universal Link URI is handled.</summary>
    public event Action<string>? DeepLinkHandled;

    /// <summary>Optional application-level deep-link handler invoked before decoupled context handlers (such as <c>WowUI.Router</c>).</summary>
    public Func<string, bool>? OnDeepLinkRequested { get; set; }

    /// <summary>Optional application-level back navigation handler invoked when no overlay consumes system back.</summary>
    public Func<bool>? OnBackRequested { get; set; }

    /// <summary>Optional predicate reporting whether <see cref="OnBackRequested"/> currently has state to pop (used for Android 14+ predictive back).</summary>
    public Func<bool>? CanHandleAppBack { get; set; }

    /// <summary>True when an overlay, a registered context back handler (e.g. <c>WowUI.Router</c>), or the application can consume a system back gesture instead of exiting.</summary>
    public bool CanHandleBack => !_disposed
        && (Context.Overlays.HasOpenOverlays
            || Context.CanHandleContextBack
            || (CanHandleAppBack?.Invoke() ?? false));

    /// <summary>True while touch fling momentum scrolling is actively decaying across frames.</summary>
    public bool IsFlingActive => _isFlingActive;

    /// <summary>Active visual rubber-band overscroll offset in logical pixels (positive = pulled past top, negative = pulled past bottom).</summary>
    public float ActiveOverscrollOffsetY => _overscrollOffsetY;

    /// <summary>True while an edge overscroll rubber-band offset is springing back toward zero.</summary>
    public bool IsOverscrollRebounding => _isOverscrollRebounding;

    /// <summary>True while fling momentum, overscroll spring-back, animations/transitions, auto-fading scrollbars, or frame drivers require continuous VSync frames.</summary>
    public bool NeedsContinuousFrames => !_disposed
        && (_isFlingActive
            || _isOverscrollRebounding
            || Pipeline.HasActiveAnimations
            || Pipeline.HasActiveScrollIndicator
            || Context.HasActiveFrameDrivers);

    /// <summary>
    /// Remaining delay in milliseconds until the active text insertion caret should toggle its blink phase,
    /// or <see langword="null"/> when no blinking caret is active.
    /// </summary>
    public double? NextCaretBlinkDelayMs => _disposed ? null : Pipeline.GetNextCaretBlinkDelayMs();

    /// <summary>Reactive signal carrying the latest hardware safe-area and virtual-keyboard insets.</summary>
    public Signal<SafeAreaInsets> SafeAreaSignal { get; }

    /// <summary>Latest hardware safe-area and virtual-keyboard insets.</summary>
    public SafeAreaInsets SafeArea => ReadSignalSafe(SafeAreaSignal);

    /// <summary>Reactive signal reporting whether the virtual soft keyboard is currently visible.</summary>
    public Signal<bool> IsKeyboardVisibleSignal { get; }

    /// <summary>True while the virtual soft keyboard is visible.</summary>
    public bool IsKeyboardVisible => ReadSignalSafe(IsKeyboardVisibleSignal);

    /// <summary>True when the active design-system theme uses a dark palette.</summary>
    public bool IsDarkTheme => Context.ActiveTheme?.Alias.Map.IsDark ?? false;

    /// <summary>Current active IME preedit (composing) text, or empty string when idle.</summary>
    public string ActiveCompositionText { get; private set; } = string.Empty;

    /// <summary>Underlying mobile platform host (Android or iOS).</summary>
    public MobilePlatformHost Platform { get; }

    /// <summary>Active GPU/headless render backend preserved across surface destroy/recreate cycles.</summary>
    public IRenderBackend Backend { get; }

    public WowUIContext Context { get; }
    public NodeArena Arena { get; }
    public ReactiveScheduler Scheduler { get; }
    public FlexLayoutEngine Layout { get; }
    public RenderFramePipeline Pipeline { get; }
    public TouchInputRouter TouchRouter { get; }
    public IUiDispatcher Dispatcher { get; }

    /// <summary>Debug remote F12 DevTools controller (no-op singleton in Release builds).</summary>
    public IWowUIMobileDeveloperTools DeveloperTools { get; }

    /// <summary>Mounted root component, if any.</summary>
    public WowComponent? RootComponent { get; private set; }

    /// <summary>Number of non-skipped frames rendered by this session.</summary>
    public int RenderedFrames { get; private set; }

    /// <summary>Effective safe-area + keyboard padding currently applied to <see cref="WowUIContext.Root"/>.</summary>
    public EdgeInsets RootPadding => Arena.GetLayoutSpec(Context.Root).Padding;

    /// <summary>Mounts <paramref name="component"/> under <see cref="WowUIContext.Root"/> and applies all registered design systems.</summary>
    public void Mount(WowComponent component, bool ownsComponent = true)
    {
        ArgumentNullException.ThrowIfNull(component);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (RootComponent is not null)
        {
            throw new InvalidOperationException("A root component is already mounted.");
        }

        RootComponent = component;
        _ownsRootComponent = ownsComponent;
        component.Mount(Arena, Context.Root);
        ApplyTheme();
        NotifyBackStateChanged();
    }

    /// <summary>Stops any active touch fling momentum scrolling immediately.</summary>
    public void CancelFlingMomentum()
    {
        _isFlingActive = false;
        _flingNode = NodeId.None;
        _flingVelocityX = 0f;
        _flingVelocityY = 0f;
    }

    /// <summary>Evaluates <see cref="CanHandleBack"/> and raises <see cref="BackStateChanged"/> when its value changes.</summary>
    public void NotifyBackStateChanged()
    {
        var canHandle = CanHandleBack;
        if (canHandle != _lastCanHandleBack)
        {
            _lastCanHandleBack = canHandle;
            BackStateChanged?.Invoke(canHandle);
        }
    }

    /// <summary>Marks the render pipeline dirty and notifies the host platform via <see cref="RenderRequested"/>.</summary>
    public void RequestRender()
    {
        if (_disposed)
        {
            return;
        }

        Pipeline.RequestFrame();
        RenderRequested?.Invoke();
    }

    /// <summary>Re-applies all registered design systems (or the default theme) while preserving safe-area root padding.</summary>
    public void ApplyTheme()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _ = Context.ConsumeThemeInvalidation();
        if (_designSystems.Length == 0)
        {
            Context.ActiveTheme = _defaultTheme;
            Context.ActiveStyleCache = _defaultStyleCache;
            Context.ClearColorRgba = _defaultTheme.Alias.ColorBgContainer.Packed;
            Context.Foreground = _defaultTheme.Alias.ColorText;
            ThemeAmbient.Publish(Arena, in _defaultTheme, _defaultStyleCache);
        }
        else
        {
            foreach (var designSystem in _designSystems)
            {
                designSystem.ApplyTheme(Context, RootComponent);
            }

            if (Context.ActiveTheme is { } activeTheme && Context.ActiveStyleCache is { } activeCache)
            {
                ThemeAmbient.Publish(Arena, in activeTheme, activeCache);
            }
            else
            {
                Context.ActiveTheme = _defaultTheme;
                Context.ActiveStyleCache = _defaultStyleCache;
                Context.ClearColorRgba = _defaultTheme.Alias.ColorBgContainer.Packed;
                Context.Foreground = _defaultTheme.Alias.ColorText;
                ThemeAmbient.Publish(Arena, in _defaultTheme, _defaultStyleCache);
            }
        }

        Pipeline.ClearColorRgba = Context.ClearColorRgba;
        if (Context.Direction is { } dir)
        {
            var rootStyle = StyleResolver.GetInlineStyle(Arena, Context.Root) ?? new StyleDeclaration();
            rootStyle.Direction = dir;
            StyleResolver.SetInlineStyle(Arena, Context.Root, rootStyle);
        }
        ApplySafeAreaPadding(Platform.CurrentMetrics.SafeArea);
        StyleResolver.ResolveTree(Arena, Context.Root);
        if (Arena.IsAlive(Context.Overlays.OverlayLayerRoot))
        {
            StyleResolver.ResolveTree(Arena, Context.Overlays.OverlayLayerRoot);
        }
        Arena.MarkDirty(Context.Root, DirtyFlags.Style | DirtyFlags.Layout | DirtyFlags.Paint);
        Pipeline.RequestFrame();

        var isDark = IsDarkTheme;
        if (isDark != _lastIsDarkTheme)
        {
            _lastIsDarkTheme = isDark;
            DarkThemeChanged?.Invoke(isDark);
        }
    }

    /// <summary>Forwards a single touch sample to <see cref="TouchRouter"/>.</summary>
    public void DispatchTouch(in TouchPoint touch, double? timestampMs = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        TouchRouter.ProcessTouch(in touch, timestampMs);
        StartOverscrollReboundIfReleased();
        NotifyBackStateChanged();
        RequestRender();
    }

    /// <summary>Forwards a multi-touch batch to <see cref="TouchRouter"/>.</summary>
    public void DispatchTouches(ReadOnlySpan<TouchPoint> touches, double? timestampMs = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        TouchRouter.ProcessTouches(touches, timestampMs);
        StartOverscrollReboundIfReleased();
        NotifyBackStateChanged();
        RequestRender();
    }

    /// <summary>Dispatches committed text input to the currently focused node (typically an <c>&lt;input&gt;</c>).</summary>
    public void DispatchTextInput(string text)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        using var scope = Scheduler.EnterScope();
        var focused = Context.Focus.FocusedNode;
        if (focused.IsNone || !Arena.IsAlive(focused))
        {
            return;
        }

        Arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, focused)
        {
            Text = text,
            IsIncrementalTextInput = true
        });
        Platform.ImeBridge.UpdateCaretRect(Arena.GetBoxModel(focused).BorderBox);
        StyleResolver.ResolveDirtyTree(Arena, Context.Root);
        RequestRender();
    }

    /// <summary>Dispatches a virtual key press (such as Backspace or Enter from IME/hardware keyboard) to the currently focused node.</summary>
    public void DispatchKeyDown(VirtualKey key, KeyModifiers modifiers = KeyModifiers.None)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var scope = Scheduler.EnterScope();
        var focused = Context.Focus.FocusedNode;
        if (focused.IsNone || !Arena.IsAlive(focused))
        {
            return;
        }

        Arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, focused)
        {
            KeyCode = (ushort)key,
            Modifiers = modifiers
        });
        StyleResolver.ResolveDirtyTree(Arena, Context.Root);
        RequestRender();
    }

    /// <summary>
    /// Handles a mobile system back gesture/button press: dismisses the topmost open overlay first,
    /// then delegates to <see cref="OnBackRequested"/>, then to decoupled context back handlers (such as <c>WowUI.Router</c>).
    /// Returns <see langword="false"/> when the OS should exit/minimize.
    /// </summary>
    public bool HandleBackNavigation()
    {
        if (_disposed)
        {
            return false;
        }

        var handled = false;
        using (Scheduler.EnterScope())
        {
            if (Context.Overlays.HandleKeyDown(VirtualKey.Escape, KeyModifiers.None))
            {
                StyleResolver.ResolveDirtyTree(Arena, Context.Root);
                handled = true;
            }
            else if (OnBackRequested?.Invoke() == true)
            {
                StyleResolver.ResolveDirtyTree(Arena, Context.Root);
                handled = true;
            }
            else if (Context.TryHandleContextBack())
            {
                StyleResolver.ResolveDirtyTree(Arena, Context.Root);
                handled = true;
            }
        }

        NotifyBackStateChanged();
        if (handled)
        {
            RequestRender();
        }
        return handled;
    }

    /// <summary>
    /// Routes an incoming Deep Link, App Link, Universal Link, or restored route path into <see cref="OnDeepLinkRequested"/>
    /// or decoupled <see cref="WowUIContext"/> deep-link handlers (such as <c>WowUI.Router</c>).
    /// </summary>
    public bool HandleDeepLink(string? rawUri)
    {
        if (_disposed || string.IsNullOrWhiteSpace(rawUri))
        {
            return false;
        }

        var handled = false;
        using (Scheduler.EnterScope())
        {
            if (OnDeepLinkRequested?.Invoke(rawUri) == true)
            {
                StyleResolver.ResolveDirtyTree(Arena, Context.Root);
                handled = true;
            }
            else if (Context.TryHandleDeepLink(rawUri))
            {
                StyleResolver.ResolveDirtyTree(Arena, Context.Root);
                handled = true;
            }
        }

        NotifyBackStateChanged();
        if (handled)
        {
            DeepLinkHandled?.Invoke(rawUri);
            RequestRender();
        }

        return handled;
    }

    /// <summary>Captures the active route path (when a router is attached) for OS process-death state restoration.</summary>
    public string? CaptureRestorationRoutePath()
        => _disposed ? null : Context.GetCurrentRoutePath();

    /// <summary>
    /// Executes one frame of the WowUI pipeline using <see cref="MobilePlatformHost.CurrentMetrics"/>.
    /// Skips cleanly while <see cref="SurfaceState.Lost"/> is active, while the app is backgrounded
    /// (<see cref="MobileAppLifecycleState.Paused"/>, <see cref="MobileAppLifecycleState.Stopped"/>,
    /// or <see cref="MobileAppLifecycleState.Destroyed"/>), or when viewport dimensions are zero.
    /// </summary>
    public FrameMetrics RenderFrame(bool forceRender = false, double deltaMs = 16.0)
        => RenderFrameCore(forceRender, explicitDeltaMs: deltaMs);

    /// <summary>
    /// Executes one on-demand caret-blink frame using the pipeline's live clock (or controllable
    /// <see cref="RenderFramePipeline.AnimationClock"/>) so scheduled mobile caret-blink wakeups toggle
    /// caret visibility accurately without running continuous VSync frames.
    /// </summary>
    public FrameMetrics RenderCaretBlinkFrame()
        => RenderFrameCore(forceRender: false, explicitDeltaMs: -1.0);

    private FrameMetrics RenderFrameCore(bool forceRender, double explicitDeltaMs)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Platform.SurfaceState == SurfaceState.Lost
            || Platform.AppLifecycleState is MobileAppLifecycleState.Paused
                or MobileAppLifecycleState.Stopped
                or MobileAppLifecycleState.Destroyed)
        {
            return default;
        }

        var metrics = Platform.CurrentMetrics;
        if (metrics.LogicalWidth <= 0f || metrics.LogicalHeight <= 0f)
        {
            return default;
        }

        var driverDeltaMs = explicitDeltaMs >= 0.0 ? explicitDeltaMs : 0.0;
        using var frameScope = Scheduler.EnterScope();
        FrameStarting?.Invoke(driverDeltaMs);
        Context.AdvanceFrameDrivers(driverDeltaMs);

        Context.SetViewport(metrics.LogicalWidth, metrics.LogicalHeight, metrics.ScaleFactor);
        SyncSafeAreaViewport(metrics, resolveSubtree: true);
        if (driverDeltaMs > 0.0)
        {
            AdvanceFlingMomentum(driverDeltaMs);
            AdvanceOverscrollRebound(driverDeltaMs);
        }

        if (forceRender)
        {
            Pipeline.RequestFrame();
        }

        var frame = explicitDeltaMs >= 0.0
            ? Pipeline.TickFrame(Context.Root, metrics.LogicalWidth, metrics.LogicalHeight, metrics.ScaleFactor, explicitDeltaMs)
            : Pipeline.TickFrame(Context.Root, metrics.LogicalWidth, metrics.LogicalHeight, metrics.ScaleFactor);
        if (Context.IsThemeInvalidated)
        {
            ApplyTheme();
            Pipeline.RequestFrame();
        }
        if (!frame.Skipped)
        {
            RenderedFrames++;
            FrameRendered?.Invoke(frame);
        }
        NotifyBackStateChanged();
        return frame;
    }

    internal Action? Disposed { get; set; }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelFlingMomentum();
        ClearOverscrollImmediate();
        _lastScrolledNode = NodeId.None;

        DeveloperTools.Dispose();
        Scheduler.FrameWorkEnqueued -= RequestRender;
        Context.BackNavigationStateChanged -= NotifyBackStateChanged;
        TouchRouter.ScrollImpulseGenerated -= OnTouchScrollImpulse;
        Platform.SafeAreaChanged -= OnSafeAreaChanged;
        Platform.SurfaceStateChanged -= OnSurfaceStateChanged;
        Platform.ImeBridge.CompositionUpdated -= OnImeCompositionUpdated;
        Platform.ImeBridge.CompositionCommitted -= OnImeCompositionCommitted;
        Platform.ImeBridge.CompositionEnded -= OnImeCompositionEnded;
        if (_androidIme is not null)
        {
            _androidIme.SurroundingTextDeleteRequested -= OnAndroidSurroundingTextDelete;
            _androidIme.SpecialKeyPressed -= OnPlatformSpecialKeyPressed;
        }
        if (_iosIme is not null)
        {
            _iosIme.BackwardDeleteRequested -= OnIosBackwardDelete;
            _iosIme.SpecialKeyPressed -= OnPlatformSpecialKeyPressed;
        }
        if (Arena.IsAlive(Context.Root))
        {
            Arena.RemoveEventListener(Context.Root, EventKind.PointerDown, OnRootPointerDown, useCapture: true);
            Arena.RemoveEventListener(Context.Root, EventKind.Scroll, OnRootTouchScroll);
        }
        Platform.AttachTouchRouter(null);
        if (_options.AttachAccessibility)
        {
            Platform.AccessibilityBridge.Detach();
        }

        if (RootComponent is { } component)
        {
            component.Unmount(Arena);
            if (_ownsRootComponent) component.Dispose();
        }

        foreach (var handle in _designSystemHandles)
        {
            handle.Dispose();
        }
        _designSystemHandles.Clear();
        Context.Overlays.Dispose();
        _hapticsAmbientHandle.Dispose();
        _inputServicesAmbientHandle.Dispose();
        _fileDialogAmbientHandle.Dispose();
        Backend.Dispose();
        if (_ownsPlatformHost)
        {
            Platform.Dispose();
        }
        Disposed?.Invoke();
        Disposed = null;
    }

    private void OnRootPointerDown(RoutedEvent evt)
    {
        if (_disposed)
        {
            return;
        }

        CancelFlingMomentum();
        _isOverscrollRebounding = false;
        _lastScrolledNode = NodeId.None;

        var hit = evt.Target;
        if (hit.IsNone || !Arena.IsAlive(hit))
        {
            return;
        }

        var focusTarget = FindNearestFocusable(hit);
        if (focusTarget.IsNone)
        {
            focusTarget = FindContainedFocusableInput(hit);
        }

        if (!focusTarget.IsNone && Arena.GetTag(focusTarget) == ElementTag.Input)
        {
            _ = Context.Focus.Focus(focusTarget, FocusOrigin.PointerInput);
            Platform.ImeBridge.BeginTextInput(Arena.GetBoxModel(focusTarget).BorderBox);
            Pipeline.RequestFrame();
            return;
        }

        // Preserve active text input focus when tapping an auxiliary button inside the same input wrapper (e.g. AdmInput clear button).
        var currentFocused = Context.Focus.FocusedNode;
        if (!currentFocused.IsNone
            && Arena.IsAlive(currentFocused)
            && Arena.GetTag(currentFocused) == ElementTag.Input
            && IsSiblingWithinSameInputWrapper(currentFocused, hit))
        {
            return;
        }

        if (!focusTarget.IsNone)
        {
            _ = Context.Focus.Focus(focusTarget, FocusOrigin.PointerInput);
        }
        else
        {
            Context.Focus.ClearFocus();
        }

        if (Platform.ImeBridge.IsTextInputActive)
        {
            Platform.ImeBridge.EndTextInput();
            Pipeline.RequestFrame();
        }
    }

    private void OnImeCompositionUpdated(ImeCompositionUpdate update)
    {
        if (_disposed)
        {
            return;
        }

        ActiveCompositionText = update.Text ?? string.Empty;
        ImeCompositionChanged?.Invoke(ActiveCompositionText);
        RequestRender();
    }

    private void OnImeCompositionCommitted(string text)
    {
        if (_disposed)
        {
            return;
        }

        if (ActiveCompositionText.Length > 0)
        {
            ActiveCompositionText = string.Empty;
            ImeCompositionChanged?.Invoke(string.Empty);
        }

        DispatchTextInput(text);
    }

    private void OnImeCompositionEnded()
    {
        if (_disposed || ActiveCompositionText.Length == 0)
        {
            return;
        }

        ActiveCompositionText = string.Empty;
        ImeCompositionChanged?.Invoke(string.Empty);
        RequestRender();
    }

    private void OnAndroidSurroundingTextDelete(int beforeLength, int afterLength)
    {
        if (_disposed || beforeLength <= 0)
        {
            return;
        }

        var count = Math.Min(beforeLength, 64);
        for (var i = 0; i < count; i++)
        {
            DispatchKeyDown(VirtualKey.Backspace);
        }
    }

    private void OnIosBackwardDelete()
    {
        if (_disposed)
        {
            return;
        }

        DispatchKeyDown(VirtualKey.Backspace);
    }

    private void OnPlatformSpecialKeyPressed(VirtualKey key, KeyModifiers modifiers)
    {
        if (_disposed)
        {
            return;
        }

        DispatchKeyDown(key, modifiers);
    }

    private static T ReadSignalSafe<T>(Signal<T> signal)
        => ReferenceEquals(signal.Scheduler, ReactiveScheduler.Current) ? signal.Value : signal.Peek();

    private NodeId FindNearestFocusable(NodeId node)
    {
        var cur = node;
        while (!cur.IsNone && Arena.IsAlive(cur))
        {
            if (Arena.IsFocusable(cur))
            {
                return cur;
            }
            cur = Arena.GetTopology(cur).Parent;
        }
        return NodeId.None;
    }

    private NodeId FindContainedFocusableInput(NodeId node)
    {
        var cur = node;
        for (var depth = 0; depth < 3 && !cur.IsNone && Arena.IsAlive(cur); depth++)
        {
            var child = Arena.GetTopology(cur).FirstChild;
            while (!child.IsNone)
            {
                if (Arena.IsAlive(child) && Arena.GetTag(child) == ElementTag.Input && Arena.IsFocusable(child))
                {
                    return child;
                }
                child = Arena.GetTopology(child).NextSibling;
            }
            cur = Arena.GetTopology(cur).Parent;
        }
        return NodeId.None;
    }

    private bool IsSiblingWithinSameInputWrapper(NodeId focusedInput, NodeId hit)
    {
        var inputParent = Arena.GetTopology(focusedInput).Parent;
        if (inputParent.IsNone || !Arena.IsAlive(inputParent))
        {
            return false;
        }

        var cur = hit;
        for (var depth = 0; depth < 4 && !cur.IsNone && Arena.IsAlive(cur); depth++)
        {
            if (cur == inputParent)
            {
                return true;
            }
            cur = Arena.GetTopology(cur).Parent;
        }
        return false;
    }

    private void OnRootTouchScroll(RoutedEvent evt)
    {
        if (_disposed || evt.IsDefaultPrevented)
        {
            return;
        }

        // Touch pan deltas use screen-space pointer movement (dragging finger upward yields DeltaY < 0,
        // which should advance scrollOffset downward by -DeltaY).
        var scrollDeltaX = -evt.DeltaX;
        var scrollDeltaY = -evt.DeltaY;
        if (MathF.Abs(scrollDeltaX) <= 0.0001f && MathF.Abs(scrollDeltaY) <= 0.0001f)
        {
            return;
        }

        var cur = evt.Target;
        while (!cur.IsNone && Arena.IsAlive(cur))
        {
            var ext = LayoutStyleTable.GetStyle(Arena, cur);
            if (ext.IsScrollContainer)
            {
                var applyDx = ext.IsScrollableX ? scrollDeltaX : 0f;
                var applyDy = ext.IsScrollableY ? scrollDeltaY : 0f;

                // Unwind active rubber-band stretch back toward zero before scrolling content.
                if (_options.EnableOverscrollBounce
                    && _overscrollNode == cur
                    && MathF.Abs(_overscrollOffsetY) > 0.01f
                    && MathF.Abs(applyDy) > 0.0001f)
                {
                    var pullsBackTowardZero = (_overscrollOffsetY > 0f && applyDy > 0f)
                        || (_overscrollOffsetY < 0f && applyDy < 0f);
                    if (pullsBackTowardZero)
                    {
                        var remaining = _overscrollOffsetY - applyDy;
                        var crossedZero = (_overscrollOffsetY > 0f && remaining <= 0f)
                            || (_overscrollOffsetY < 0f && remaining >= 0f);
                        if (!crossedZero)
                        {
                            _overscrollOffsetY = remaining;
                            _isOverscrollRebounding = false;
                            Pipeline.SetScrollOverscrollOffset(cur, 0f, _overscrollOffsetY);
                            evt.PreventDefault();
                            return;
                        }

                        applyDy = -remaining;
                        ClearOverscrollImmediate();
                    }
                }

                if ((applyDx != 0f || applyDy != 0f)
                    && LayoutStyleTable.ScrollBy(Arena, cur, applyDx, applyDy))
                {
                    _lastScrolledNode = cur;
                    if (Pipeline.EnableAutoFadingScrollbars)
                    {
                        Pipeline.NotifyScrollActivity(cur);
                    }
                    evt.PreventDefault();
                    Pipeline.RequestFrame();
                    return;
                }

                // Rubber-band edge overscroll when clamped at top or bottom of a scrollable container.
                if (_options.EnableOverscrollBounce && ext.IsScrollableY && MathF.Abs(applyDy) > 0.0001f)
                {
                    var state = LayoutStyleTable.GetScrollState(Arena, cur);
                    if (state.MaxScrollY > 1f)
                    {
                        var atTopPullDown = state.ScrollOffsetY <= 0.5f && applyDy < 0f;
                        var atBottomPullUp = state.ScrollOffsetY >= state.MaxScrollY - 0.5f && applyDy > 0f;
                        if (atTopPullDown || atBottomPullUp)
                        {
                            var normalized = MathF.Min(1f, MathF.Abs(_overscrollOffsetY) / MaxOverscrollPx);
                            var resistance = 0.38f * (1f - normalized * 0.72f);
                            _overscrollNode = cur;
                            _overscrollOffsetY = Math.Clamp(_overscrollOffsetY - (applyDy * resistance), -MaxOverscrollPx, MaxOverscrollPx);
                            _isOverscrollRebounding = false;
                            Pipeline.SetScrollOverscrollOffset(cur, 0f, _overscrollOffsetY);
                            if (Pipeline.EnableAutoFadingScrollbars)
                            {
                                Pipeline.NotifyScrollActivity(cur);
                            }
                            evt.PreventDefault();
                            return;
                        }
                    }
                }
            }

            cur = Arena.GetTopology(cur).Parent;
        }
    }

    private void OnTouchScrollImpulse(TouchScrollImpulse impulse)
    {
        if (_disposed || !_options.EnableFlingMomentum || !impulse.IsFling)
        {
            return;
        }

        var rawVelX = float.IsFinite(impulse.VelocityX) ? impulse.VelocityX : 0f;
        var rawVelY = float.IsFinite(impulse.VelocityY) ? impulse.VelocityY : 0f;
        var target = ResolveFlingScrollContainer(impulse.LogicalX, impulse.LogicalY, rawVelX, rawVelY);
        if (target.IsNone)
        {
            return;
        }

        // Match OnRootTouchScroll sign convention: finger swiping upward yields VelocityY < 0,
        // which advances ScrollOffsetY downward (positive).
        var ext = LayoutStyleTable.GetStyle(Arena, target);
        var vx = ext.IsScrollableX ? -rawVelX : 0f;
        var vy = ext.IsScrollableY ? -rawVelY : 0f;
        var speed = float.Hypot(vx, vy);
        if (speed < MinStartFlingSpeedPxPerSec)
        {
            return;
        }

        if (speed > MaxInitialFlingSpeedPxPerSec)
        {
            var scale = MaxInitialFlingSpeedPxPerSec / speed;
            vx *= scale;
            vy *= scale;
        }

        _flingNode = target;
        _flingVelocityX = vx;
        _flingVelocityY = vy;
        _isFlingActive = true;
        if (Pipeline.EnableAutoFadingScrollbars)
        {
            Pipeline.NotifyScrollActivity(target);
        }
        RequestRender();
    }

    private NodeId ResolveFlingScrollContainer(float logicalX, float logicalY, float rawVelX, float rawVelY)
    {
        if (!_lastScrolledNode.IsNone && Arena.IsAlive(_lastScrolledNode))
        {
            var lastExt = LayoutStyleTable.GetStyle(Arena, _lastScrolledNode);
            if (lastExt.IsScrollContainer && CanScrollAlong(in lastExt, rawVelX, rawVelY))
            {
                return _lastScrolledNode;
            }
        }

        var cur = Layout.HitTest(Arena, Context.Root, logicalX, logicalY);
        while (!cur.IsNone && Arena.IsAlive(cur))
        {
            var ext = LayoutStyleTable.GetStyle(Arena, cur);
            if (ext.IsScrollContainer && CanScrollAlong(in ext, rawVelX, rawVelY))
            {
                return cur;
            }

            cur = Arena.GetTopology(cur).Parent;
        }

        return NodeId.None;
    }

    private static bool CanScrollAlong(in ExtendedLayoutStyle ext, float rawVelX, float rawVelY)
        => (ext.IsScrollableX && MathF.Abs(rawVelX) > 0.0001f)
            || (ext.IsScrollableY && MathF.Abs(rawVelY) > 0.0001f);

    private void AdvanceFlingMomentum(double deltaMs)
    {
        if (!_isFlingActive)
        {
            return;
        }

        if (_flingNode.IsNone || !Arena.IsAlive(_flingNode))
        {
            CancelFlingMomentum();
            return;
        }

        var dt = double.IsFinite(deltaMs)
            ? Math.Clamp((float)(deltaMs / 1000.0), 0.001f, 0.05f)
            : 0.016f;
        var decay = MathF.Exp(-FlingDecayRatePerSec * dt);
        var dx = _flingVelocityX * dt;
        var dy = _flingVelocityY * dt;
        _flingVelocityX *= decay;
        _flingVelocityY *= decay;

        var moved = LayoutStyleTable.ScrollBy(Arena, _flingNode, dx, dy);
        if (moved)
        {
            if (Pipeline.EnableAutoFadingScrollbars)
            {
                Pipeline.NotifyScrollActivity(_flingNode);
            }
            Pipeline.RequestFrame();
        }

        if (!moved || float.Hypot(_flingVelocityX, _flingVelocityY) < MinContinueFlingSpeedPxPerSec)
        {
            CancelFlingMomentum();
        }
    }

    private void StartOverscrollReboundIfReleased()
    {
        if (TouchRouter.ActiveTouchCount == 0
            && !_overscrollNode.IsNone
            && MathF.Abs(_overscrollOffsetY) > 0.1f)
        {
            CancelFlingMomentum();
            _isOverscrollRebounding = true;
            Pipeline.RequestFrame();
        }
    }

    private void ClearOverscrollImmediate()
    {
        _overscrollNode = NodeId.None;
        _overscrollOffsetY = 0f;
        _isOverscrollRebounding = false;
        Pipeline.ClearScrollOverscrollOffset();
    }

    private void AdvanceOverscrollRebound(double deltaMs)
    {
        if (!_isOverscrollRebounding)
        {
            return;
        }

        if (_overscrollNode.IsNone || !Arena.IsAlive(_overscrollNode))
        {
            ClearOverscrollImmediate();
            return;
        }

        var dt = double.IsFinite(deltaMs)
            ? Math.Clamp((float)(deltaMs / 1000.0), 0.001f, 0.05f)
            : 0.016f;
        _overscrollOffsetY *= MathF.Exp(-OverscrollSpringDecayPerSec * dt);
        if (MathF.Abs(_overscrollOffsetY) < 0.25f)
        {
            ClearOverscrollImmediate();
            return;
        }

        Pipeline.SetScrollOverscrollOffset(_overscrollNode, 0f, _overscrollOffsetY);
    }

    private void OnSafeAreaChanged(SafeAreaInsets safeArea)
    {
        if (_disposed) return;
        using (Scheduler.EnterScope())
        {
            SafeAreaSignal.Value = safeArea;
            IsKeyboardVisibleSignal.Value = safeArea.KeyboardHeight > 0.5f;
            Context.SetSafeArea(safeArea);
        }
        ApplySafeAreaPadding(safeArea);
        SyncSafeAreaViewport(Platform.CurrentMetrics, resolveSubtree: true);
        SafeAreaUpdated?.Invoke(safeArea);
        RequestRender();
    }

    private void OnSurfaceStateChanged(SurfaceState state)
    {
        if (_disposed)
        {
            return;
        }

        if (state == SurfaceState.Lost)
        {
            CancelFlingMomentum();
            ClearOverscrollImmediate();
        }
        else if (state == SurfaceState.Active)
        {
            Arena.MarkDirty(Context.Root, DirtyFlags.Layout | DirtyFlags.Paint);
            RequestRender();
        }
    }

    private void SyncSafeAreaViewport(WindowMetrics metrics, bool resolveSubtree)
    {
        var sa = metrics.SafeArea;
        var logicalW = metrics.LogicalWidth > 0f ? metrics.LogicalWidth : 393f;
        var logicalH = metrics.LogicalHeight > 0f ? metrics.LogicalHeight : 852f;
        var contentW = MathF.Max(1f, logicalW - MathF.Max(0f, sa.Left) - MathF.Max(0f, sa.Right));
        var contentH = MathF.Max(1f, logicalH - MathF.Max(0f, sa.Top) - MathF.Max(0f, sa.Bottom + sa.KeyboardHeight));

        if (MathF.Abs(contentW - _lastContentWidth) > 0.5f || MathF.Abs(contentH - _lastContentHeight) > 0.5f)
        {
            _lastContentWidth = contentW;
            _lastContentHeight = contentH;
            StyleResolver.SetViewportSize(Arena, contentW, contentH);
            if (resolveSubtree && RootComponent is { RootNode: var rootNode } && !rootNode.IsNone && Arena.IsAlive(rootNode))
            {
                StyleResolver.ResolveTree(Arena, rootNode);
            }
            Arena.MarkDirty(Context.Root, DirtyFlags.Style | DirtyFlags.Layout | DirtyFlags.Paint);
            Pipeline.RequestFrame();
        }
    }

    private void ApplySafeAreaPadding(SafeAreaInsets safeArea)
    {
        if (!_options.ApplySafeAreaPaddingToRoot) return;

        var top = MathF.Max(0f, safeArea.Top);
        var right = MathF.Max(0f, safeArea.Right);
        var bottom = MathF.Max(0f, safeArea.Bottom + safeArea.KeyboardHeight);
        var left = MathF.Max(0f, safeArea.Left);

        var padding = new EdgeInsets(Top: top, Right: right, Bottom: bottom, Left: left);
        if (StyleResolver.GetInlineStyle(Arena, Context.Root) is { } rootStyle)
        {
            rootStyle.Padding = padding;
            StyleResolver.SetInlineStyle(Arena, Context.Root, rootStyle);
        }
        else
        {
            ref var spec = ref Arena.GetLayoutSpec(Context.Root);
            spec.Padding = padding;
        }
        Arena.MarkDirty(Context.Root, DirtyFlags.Layout | DirtyFlags.Paint);
    }
}

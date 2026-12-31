using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Desktop;

/// <summary>
/// One running WowUI window: node tree, reactive scheduler, layout, render pipeline, overlays, focus, input routing,
/// design systems and the mounted root component. Created by <see cref="WowUIDesktopApplication"/>; use it directly
/// only for custom render loops and tests.
/// </summary>
public sealed partial class WowUIDesktopSession : IDisposable
{
    private readonly WowUIDesktopOptions _options;
    private readonly IWowUIDesignSystem[] _designSystems;
    private readonly List<IDisposable> _designSystemHandles = [];
    private readonly ILogger _logger;
    private readonly UiSynchronizationContextScope? _syncContextScope;
    private readonly IDisposable _fileDialogAmbientHandle;
    private readonly IDisposable _webViewAmbientHandle;
    private readonly IDisposable _printAmbientHandle;
    private readonly IDisposable _secureStorageAmbientHandle;
    private readonly IDisposable _inputServicesAmbientHandle;
    private readonly WowUIDesktopWindowManager? _windowManager;
    private readonly bool _ownsDedicatedScheduler;
    private readonly ResolvedTheme _defaultTheme = ThemeEngine.Resolve();
    private readonly IWowUIDeveloperToolsAttachment? _devToolsAttachment;
    private DesktopFramePacer _pacer;
    private DesktopFramePacer _vsyncPacer;
    private bool _ownsRootComponent;
    private bool _firstFrameStarted;
    private bool _closePreApproved;
    private bool _deferredRevealPending;
    private bool _activationHandoffCompleted;
    private bool _suppressCloseActivationHandoff;
    private bool _subtreeWasActiveBeforeCascade;

    internal WowUIDesktopSession(
        INativeDesktopWindow window,
        IRenderBackend backend,
        DesktopPlatformHost platform,
        IServiceProvider services,
        WowUIDesktopOptions options,
        IEnumerable<IWowUIDesignSystem> designSystems,
        ILogger? logger,
        ReactiveScheduler? dedicatedScheduler = null,
        bool installSyncContext = true,
        WowUIDesktopSession? owner = null,
        bool isModal = false,
        WowUIDesktopWindowManager? windowManager = null)
    {
        Window = window;
        Backend = backend;
        Platform = platform;
        FileDialogs = options.FileDialogs ?? platform.FileDialogs;
        WebViews = options.WebViews ?? platform.WebViews;
        Prints = options.Prints ?? platform.Prints;
        SecureStorage = options.SecureStorage ?? platform.SecureStorage;
        Owner = owner;
        IsModal = isModal && owner is not null;
        _options = options;
        _pacer = new DesktopFramePacer(options.TargetFps);
        _designSystems = designSystems.ToArray();
        _logger = logger ?? NullLogger.Instance;
        _windowManager = windowManager;
        _ownsDedicatedScheduler = dedicatedScheduler is not null;

        Arena = new NodeArena();
        _fileDialogAmbientHandle = FileDialogAmbient.Register(Arena, FileDialogs);
        _webViewAmbientHandle = WebViewAmbient.Register(Arena, WebViews);
        _printAmbientHandle = PrintAmbient.Register(Arena, Prints);
        _secureStorageAmbientHandle = SecureStorageAmbient.Register(Arena, SecureStorage);
        Scheduler = dedicatedScheduler ?? ReactiveScheduler.Current;
        Scheduler.FrameWorkEnqueued += window.PostWakeUp;
        Dispatcher = Scheduler.CreateDispatcher(window.PostWakeUp);
        if (installSyncContext)
        {
            _syncContextScope = UiAsyncRuntime.InstallSynchronizationContext(Dispatcher);
        }

        using var scope = EnterSchedulerScope();

        var layout = new FlexLayoutEngine();
        backend.TrimCachesOnMinimize = options.TrimMemoryOnMinimize;
        if (options.MaxTextureCacheBytes >= 0L
            && options.MaxTextureCacheBytes != backend.MaxTextureCacheBytes)
        {
            backend.SetMaxTextureCacheBytes(options.MaxTextureCacheBytes);
        }
        Pipeline = new RenderFramePipeline(
            Arena,
            Scheduler,
            layout,
            backend,
            imageRegistry: new ImageSourceRegistry(options.MaxImageCacheBytes));
        _inputServicesAmbientHandle = InputServicesAmbient.Register(
            Arena,
            clipboard: platform.Clipboard,
            imeBridge: platform.ImeBridge,
            textMeasurer: layout.TextMeasurer);
        var animations = new AnimationController();
        animations.AttachToArena(Arena);
        Pipeline.Animations = animations;

        var root = Arena.CreateNode(ElementTag.Root, "WowUIDesktopRoot");
        Pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(Arena, root);
        var focus = new FocusManager(Arena);
        var overlays = PortalOverlayManager.Create(Arena, root, focus);

        Context = new WowUIContext(Arena, root, Scheduler, layout, focus, overlays, animations, services, () =>
        {
            Pipeline.RequestFrame();
            window.PostWakeUp();
        })
        {
            FileDialogs = FileDialogs
        };
        Pipeline.AfterReactiveFlushHook = () =>
        {
            if (Context.IsThemeInvalidated)
            {
                ApplyTheme();
            }
        };
        Pipeline.FrameActivePredicate = () => Context.HasActiveFrameDrivers;
        Context.SetViewport(window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);

        foreach (var designSystem in _designSystems)
        {
            if (designSystem.Attach(Context) is { } handle)
            {
                _designSystemHandles.Add(handle);
            }
        }

        Input = new WowUIDesktopInputRouter(Context, Pipeline, window, _designSystems, dedicatedScheduler)
        {
            IsInputBlocked = () => HasActiveModalChild
        };
        if (options.EnableInputRouting)
        {
            Input.Attach();
        }
        window.Resized += OnResized;
        window.PaintRequested += Pipeline.RequestFrame;
        window.Closing += OnWindowClosing;
        window.ActivatedChanged += OnWindowActivatedChanged;
        window.Destroying += TriggerCloseActivationHandoff;
        if (windowManager is not null && OperatingSystem.IsWindows() && window is Win32NativeWindow win32Window)
        {
            win32Window.SuppressDefaultModalOwnerActivation = true;
        }

        // Rootless sessions (the application mounts its own tree under Context.Root) still get design-system theming.
        if (_designSystems.Length > 0)
        {
            ApplyTheme();
        }
        else
        {
            Context.ActiveTheme = _defaultTheme;
            Context.ActiveStyleCache = DefaultStyleCache;
            ThemeAmbient.Publish(Arena, in _defaultTheme, DefaultStyleCache);
            SyncViewport(resolveTree: false);
        }

        if (WowUIDesktopFeatureSwitches.IsDevToolsSupported || WowUIDesktopFeatureSwitches.IsHotReloadSupported)
        {
            _devToolsAttachment = services.GetService(typeof(IWowUIDeveloperToolsRuntime)) is IWowUIDeveloperToolsRuntime runtime
                ? runtime.Attach(this, isPrimaryWindow: !_ownsDedicatedScheduler)
                : null;
            if (WowUIDesktopFeatureSwitches.IsDevToolsSupported && _devToolsAttachment is not null)
            {
                Input.DeveloperToolsHook = _devToolsAttachment;
            }
        }

        if (_pacer.TargetFps != WowUIDesktopOptions.VSyncFps)
        {
            ApplyTargetFpsToHost(_pacer.TargetFps);
        }
        else if (OperatingSystem.IsWindows() && window is Win32NativeWindow initialWin32)
        {
            var hz = initialWin32.GetDisplayRefreshRateHz();
            _vsyncPacer = new DesktopFramePacer(hz);
            initialWin32.ModalTickIntervalMs = Math.Clamp((int)Math.Round(1000.0 / hz), 4, 16);
        }
    }

    /// <summary>Stopwatch timestamps of window and render backend creation, for startup diagnostics.</summary>
    public WowUIDesktopStartupTimestamps StartupTimestamps { get; internal set; }

    /// <summary>Raised at the start of every <see cref="RenderFrame"/> with the frame delta in milliseconds (call <see cref="RenderFramePipeline.RequestFrame"/> to keep animating).</summary>
    public event Action<double>? FrameStarting;

    /// <summary>Raised after every non-skipped frame.</summary>
    public event Action<FrameMetrics>? FrameRendered;

    /// <summary>Raised whenever <see cref="TargetFps"/> changes at runtime.</summary>
    public event Action<int>? TargetFpsChanged;

    /// <summary>
    /// Raised before this window closes. Set <see cref="WindowClosingEventArgs.Cancel"/> to <see langword="true"/>
    /// to prevent the window (and any cascading owner close) from closing.
    /// </summary>
    public event Action<WindowClosingEventArgs>? Closing;

    /// <summary>Raised whenever <see cref="IsActive"/> transitions between active (<see langword="true"/>) and inactive (<see langword="false"/>).</summary>
    public event Action<bool>? ActivatedChanged;

    public INativeDesktopWindow Window { get; }
    public IRenderBackend Backend { get; }

    /// <summary>Platform services (clipboard, IME, accessibility, tray, notifications, file dialogs) for <see cref="Window"/>.</summary>
    public DesktopPlatformHost Platform { get; }

    /// <summary>Effective file/folder dialog service for this window.</summary>
    public IFileDialogService FileDialogs { get; }

    /// <summary>Effective embedded WebView host service for this window.</summary>
    public IWebViewService WebViews { get; }

    /// <summary>Effective print discovery and submission service for this window.</summary>
    public IPrintService Prints { get; }

    /// <summary>Effective OS-backed encrypted credential storage service for this window.</summary>
    public ISecureStorage SecureStorage { get; }

    /// <summary>Owning parent window session when opened as a child or modal window; <see langword="null"/> for independent top-level windows.</summary>
    public WowUIDesktopSession? Owner { get; }

    /// <summary>True when this window was opened modally over <see cref="Owner"/>.</summary>
    public bool IsModal { get; }

    /// <summary>True when this window is currently the active (focused) desktop window.</summary>
    public bool IsActive => !IsDisposed && !IsTearingDown && !Window.IsClosing && Window.IsActive;

    /// <summary>True when this window is currently visible (shown, non-minimized check is separate via <see cref="INativeDesktopWindow.IsMinimized"/>).</summary>
    public bool IsVisible => !IsDisposed && !IsTearingDown && !Window.IsClosing && Window.IsVisible;

    /// <summary>True when the underlying platform window supports programmatic activation via <see cref="TryActivate"/>.</summary>
    public bool SupportsActivation => !IsDisposed && !IsTearingDown && !Window.IsClosing && Window.SupportsActivation;

    /// <summary>True when at least one non-closing modal child window is currently owned by this window.</summary>
    public bool HasActiveModalChild => _windowManager?.HasActiveModalChild(this) == true;

    /// <summary>True once this session has been disposed or its underlying window is closing.</summary>
    public bool IsClosed => IsDisposed || Window.IsClosing;

    internal bool IsDisposed { get; private set; }
    internal bool IsTearingDown { get; private set; }

    /// <summary>
    /// Attempts to activate and focus this window subject to eligibility (open, visible, non-minimized, not modal-blocked)
    /// and OS foreground/focus-stealing rules. Never steals foreground focus from another application.
    /// </summary>
    public bool TryActivate()
        => !IsDisposed && !IsTearingDown && !Window.IsClosing
            && (_windowManager is not null ? _windowManager.TryActivate(this) : Window.IsVisible && !Window.IsMinimized && Window.TryActivate());

    public WowUIContext Context { get; }
    public NodeArena Arena { get; }
    public ReactiveScheduler Scheduler { get; }
    public RenderFramePipeline Pipeline { get; }
    public WowUIDesktopInputRouter Input { get; }

    /// <summary>UI-thread dispatcher; also installed as the <see cref="SynchronizationContext"/> so <c>await</c> resumes on the UI thread.</summary>
    public IUiDispatcher Dispatcher { get; }

    /// <summary>Mounted application root component.</summary>
    public WowComponent? RootComponent { get; private set; }

    /// <summary>Number of non-skipped frames rendered so far.</summary>
    public int RenderedFrames { get; private set; }

    /// <summary>
    /// Active target frame rate cap (<c>0</c> = VSync, <c>&gt; 0</c> = manual FPS lock, <c>-1</c> = uncapped).
    /// Setting this property updates the render loop, Vulkan swapchain present preference, and modal resize cadence immediately.
    /// </summary>
    public int TargetFps
    {
        get => _pacer.TargetFps;
        set => SetTargetFps(value);
    }

    /// <summary>Target interval between consecutive frames in milliseconds when a positive manual FPS cap is active; otherwise <c>0</c>.</summary>
    public double TargetFrameIntervalMs => _pacer.TargetFrameIntervalMs;

    /// <summary>
    /// Updates the runtime target frame rate cap (<c>0</c> = VSync, <c>&gt; 0</c> = manual FPS lock clamped to
    /// [<see cref="WowUIDesktopOptions.MinManualFps"/>, <see cref="WowUIDesktopOptions.MaxManualFps"/>], <c>&lt; 0</c> = uncapped).
    /// </summary>
    public void SetTargetFps(int targetFps)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        var normalized = WowUIDesktopOptions.NormalizeTargetFps(targetFps);
        if (_pacer.TargetFps == normalized) return;

        _options.TargetFps = normalized;
        _pacer.SetTargetFps(normalized);
        ApplyTargetFpsToHost(normalized);
        TargetFpsChanged?.Invoke(normalized);
        Pipeline.RequestFrame();
        Window.PostWakeUp();
    }

    /// <summary>
    /// Out-of-the-box Debug developer tools controller (in-app F12 DevTools &amp; dual-path Hot Reload) when
    /// <see cref="WowUIDesktopDeveloperToolsDefaults.UseDeveloperTools"/> is registered and active; <see langword="null"/>
    /// otherwise or in Release / Native AOT builds where developer tools are trimmed away.
    /// </summary>
    public IWowUIDeveloperTools? DeveloperTools => (WowUIDesktopFeatureSwitches.IsDevToolsSupported || WowUIDesktopFeatureSwitches.IsHotReloadSupported) ? _devToolsAttachment : null;

    internal IWowUIDeveloperToolsAttachment? DeveloperToolsAttachment => (WowUIDesktopFeatureSwitches.IsDevToolsSupported || WowUIDesktopFeatureSwitches.IsHotReloadSupported) ? _devToolsAttachment : null;

    internal StyleSheetCache DefaultStyleCache { get; } = new();

    internal ResolvedTheme ResolveEffectiveTheme() => Context.ActiveTheme ?? _defaultTheme;

    internal bool TryMountHotReloadRoot<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicConstructors)] TRoot>(
        IServiceProvider services,
        bool isSingletonService)
        where TRoot : WowComponent
    {
        if (!WowUIDesktopFeatureSwitches.IsHotReloadSupported || _devToolsAttachment is null)
        {
            return false;
        }
        if (RootComponent is not null)
        {
            throw new InvalidOperationException("A root component is already mounted.");
        }

        using var scope = EnterSchedulerScope();
        return _devToolsAttachment.TryMountHotReloadRoot<TRoot>(services, isSingletonService);
    }

    internal void AttachHotReloadedRoot(WowComponent component)
    {
        RootComponent = component;
        _ownsRootComponent = false;
        Input.FallbackKeyTargetNode = component.RootNode;
    }

    /// <summary>
    /// Attempts to close this window with the specified <paramref name="reason"/>, raising <see cref="Closing"/>
    /// and cascading <see cref="WindowCloseReason.OwnerClosing"/> to owned child windows.
    /// Returns <see langword="true"/> if closing proceeded, or <see langword="false"/> if canceled.
    /// </summary>
    public bool TryClose(WindowCloseReason reason = WindowCloseReason.Programmatic)
    {
        if (IsDisposed) return true;
        if (reason == WindowCloseReason.ApplicationShutdown)
        {
            _suppressCloseActivationHandoff = true;
        }
        var allowed = Window.TryRequestClose(reason);
        if (allowed && _ownsDedicatedScheduler && Window is HeadlessDesktopWindow)
        {
            Dispose();
        }
        return allowed;
    }

    /// <summary>Mounts <paramref name="component"/> as the application root and applies the theme.</summary>
    /// <param name="ownsComponent">When true the session disposes the component on close.</param>
    public void Mount(WowComponent component, bool ownsComponent = true)
    {
        ArgumentNullException.ThrowIfNull(component);
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (RootComponent is not null)
        {
            throw new InvalidOperationException("A root component is already mounted.");
        }

        using var scope = EnterSchedulerScope();
        RootComponent = component;
        _ownsRootComponent = ownsComponent;
        component.Mount(Arena, Context.Root);
        Input.FallbackKeyTargetNode = component.RootNode;
        ApplyTheme();
        if (WowUIDesktopFeatureSwitches.IsDevToolsSupported || WowUIDesktopFeatureSwitches.IsHotReloadSupported)
        {
            _devToolsAttachment?.OnRootMounted();
        }
    }

    /// <summary>Re-applies all design systems (or the default theme) and re-syncs the viewport.</summary>
    public void ApplyTheme()
    {
        using var scope = EnterSchedulerScope();
        _ = Context.ConsumeThemeInvalidation();
        if (_designSystems.Length == 0)
        {
            Context.ActiveTheme = _defaultTheme;
            Context.ActiveStyleCache = DefaultStyleCache;
            Context.ClearColorRgba = _defaultTheme.Alias.ColorBgContainer.Packed;
            Context.Foreground = _defaultTheme.Alias.ColorText;
            ThemeAmbient.Publish(Arena, in _defaultTheme, DefaultStyleCache);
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
                Context.ActiveStyleCache = DefaultStyleCache;
                Context.ClearColorRgba = _defaultTheme.Alias.ColorBgContainer.Packed;
                Context.Foreground = _defaultTheme.Alias.ColorText;
                ThemeAmbient.Publish(Arena, in _defaultTheme, DefaultStyleCache);
            }
        }

        Pipeline.ClearColorRgba = Context.ClearColorRgba;
        SyncViewport(resolveTree: true);
        if (WowUIDesktopFeatureSwitches.IsDevToolsSupported || WowUIDesktopFeatureSwitches.IsHotReloadSupported)
        {
            var effectiveTheme = ResolveEffectiveTheme();
            _devToolsAttachment?.OnThemeApplied(in effectiveTheme);
        }
    }

    /// <summary>Renders one frame if anything changed (or a frame was requested).</summary>
    public FrameMetrics RenderFrame(double deltaMs)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        using var scope = EnterSchedulerScope();
        if ((WowUIDesktopFeatureSwitches.IsDevToolsSupported || WowUIDesktopFeatureSwitches.IsHotReloadSupported) && !_firstFrameStarted)
        {
            _firstFrameStarted = true;
            _devToolsAttachment?.OnFirstFrameStarting();
        }
        FrameStarting?.Invoke(deltaMs);
        Context.AdvanceFrameDrivers(deltaMs);

        var width = Window.LogicalWidth;
        var height = Window.LogicalHeight;
        var metrics = Pipeline.TickFrame(Context.Root, width, height, Window.ScaleFactor, deltaMs);
        if (Context.IsThemeInvalidated)
        {
            ApplyTheme();
            Pipeline.RequestFrame();
        }
        if (Context.Overlays.HasOpenOverlays
            && Context.Overlays.SyncActiveAnchors(new LayoutRect(0f, 0f, width, height)) > 0)
        {
            Pipeline.RequestFrame();
        }
        WebViewAmbient.NotifyFrameLayout(Arena, Window.ScaleFactor, Context.Overlays.HasOpenOverlays);
        if (!metrics.Skipped)
        {
            RenderedFrames++;
            FrameRendered?.Invoke(metrics);
        }
        return metrics;
    }

    internal void MarkDeferredRevealPending() => _deferredRevealPending = true;

    /// <summary>Runs the event / render loop until the window closes. Returns the process exit code.</summary>
    public int Run()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        var autoExit = _options.AutoExitAfterFrames;
        var start = Stopwatch.GetTimestamp();
        var lastTick = start;
        // Win32 live resize runs a modal loop; keep rendering from it only while this loop owns the window.
        var win32 = OperatingSystem.IsWindows() ? Window as Win32NativeWindow : null;
        if (OperatingSystem.IsWindows() && win32 is not null) win32.ModalTickRequested += OnModalTick;
        try
        {
            return RunLoop(autoExit, start, lastTick);
        }
        finally
        {
            if (OperatingSystem.IsWindows() && win32 is not null) win32.ModalTickRequested -= OnModalTick;
        }
    }

    private int RunLoop(int autoExit, long start, long lastTick)
    {
        var isHeadless = Window is HeadlessDesktopWindow;
        _pacer.Reset();
        _vsyncPacer.Reset();

        while (Window.PollEvents())
        {
            var now = Stopwatch.GetTimestamp();
            var primaryVisible = !Window.IsMinimized && Window.LogicalWidth > 0f && Window.LogicalHeight > 0f;
            var hasSecondary = _windowManager is { HasSecondaryWindows: true };
            var win32VsyncActive = !isHeadless
                && autoExit <= 0
                && _pacer.IsVSync
                && _options.PaceToVSync
                && OperatingSystem.IsWindows()
                && Window is Win32NativeWindow;
            if (win32VsyncActive)
            {
                var hz = ((Win32NativeWindow)Window).GetDisplayRefreshRateHz();
                if (_vsyncPacer.TargetFps != hz)
                {
                    _vsyncPacer.SetTargetFps(hz);
                    ((Win32NativeWindow)Window).ModalTickIntervalMs = Math.Clamp((int)Math.Round(1000.0 / hz), 4, 16);
                }
            }

            // Under a positive manual FPS cap or input-responsive Win32 display-refresh pacing, defer rendering until
            // the next frame deadline while still pumping and coalescing OS input messages immediately (<0.15ms wakeup).
            if (!isHeadless && ((_pacer.HasManualLimit && !_pacer.IsFrameDue(now)) || (win32VsyncActive && !_vsyncPacer.IsFrameDue(now))))
            {
                var pendingWork = (primaryVisible
                        && (autoExit > 0 || Pipeline.NeedsFrame(Context.Root, Window.LogicalWidth, Window.LogicalHeight, Window.ScaleFactor)))
                    || (hasSecondary && _windowManager!.AnySecondaryNeedsFrame());
                if (pendingWork)
                {
                    WaitForFrameSlot(win32VsyncActive ? _vsyncPacer.NextFrameDueTimestamp : _pacer.NextFrameDueTimestamp);
                }
                else
                {
                    Window.WaitForEvents(_options.IdleWaitMs);
                }
                continue;
            }

            var maxDeltaMs = _pacer.HasManualLimit
                ? Math.Clamp(_pacer.TargetFrameIntervalMs * 1.5, 50.0, 250.0)
                : 50.0;
            var deltaMs = Math.Clamp(Stopwatch.GetElapsedTime(lastTick, now).TotalMilliseconds, 0.0, maxDeltaMs);
            lastTick = now;

            var renderedAny = false;
            if (primaryVisible)
            {
                if (autoExit > 0)
                {
                    Pipeline.RequestFrame();
                }

                var metrics = RenderFrame(deltaMs);
                if (!metrics.Skipped)
                {
                    renderedAny = true;
                    if (_deferredRevealPending)
                    {
                        _deferredRevealPending = false;
                        if (!Window.IsVisible)
                        {
                            Backend.Flush();
                            Window.Show();
                            Pipeline.RequestFrame();
                        }
                        _windowManager?.ActivateNewlyOpenedWindow(this, activateOnShow: true);
                    }
                    if (RenderedFrames == 1)
                    {
                        Log.FirstFrame(_logger, Stopwatch.GetElapsedTime(start).TotalMilliseconds, Backend.BackendName, Arena.ActiveCount, metrics.DrawCommands);
                    }
                }

                if (autoExit > 0 && RenderedFrames >= autoExit)
                {
                    Backend.Flush();
                    CaptureScreenshot();
                    Window.RequestClose();
                    break;
                }
            }

            hasSecondary = _windowManager is { HasSecondaryWindows: true };
            var secondaryBusy = hasSecondary && _windowManager!.TickSecondaryWindows(deltaMs) > 0;
            if (renderedAny || secondaryBusy || Context.HasActiveFrameDrivers)
            {
                _pacer.RecordFrameRendered(now);
                if (win32VsyncActive)
                {
                    _vsyncPacer.RecordFrameRendered(now);
                }
            }

            var primaryNeedsFrame = primaryVisible
                && (autoExit > 0 || Pipeline.NeedsFrame(Context.Root, Window.LogicalWidth, Window.LogicalHeight, Window.ScaleFactor));
            var secondaryNeedsFrame = hasSecondary
                && (_windowManager!.AnySecondaryNeedsFrame() || (!primaryVisible && Scheduler.HasPendingWork));

            if (!primaryNeedsFrame && !secondaryNeedsFrame && !secondaryBusy)
            {
                Window.WaitForEvents(_options.IdleWaitMs);
            }
            else if (!isHeadless)
            {
                if (_pacer.HasManualLimit)
                {
                    WaitForFrameSlot(_pacer.NextFrameDueTimestamp);
                }
                else if (win32VsyncActive)
                {
                    WaitForFrameSlot(_vsyncPacer.NextFrameDueTimestamp);
                }
                else if (_pacer.IsVSync && _options.PaceToVSync && OperatingSystem.IsWindows() && Window is Win32NativeWindow)
                {
                    Win32NativeWindow.WaitForVsync();
                }
            }
        }

        Backend.Flush();
        if (autoExit <= 0)
        {
            return 0;
        }

        var presented = Backend.IsNativeGpuActive ? Backend.GpuPresentedFrames : RenderedFrames;
        var ok = RenderedFrames >= autoExit && presented >= RenderedFrames;
        Log.AutoExit(_logger, ok ? "PASS" : "FAIL", RenderedFrames, presented, Backend.BackendName);
        return ok ? 0 : 1;
    }

    private void ApplyTargetFpsToHost(int normalizedFps)
    {
        // Manual FPS lock (> 0) or uncapped (< 0) uses IMMEDIATE/MAILBOX/tearing so hardware VSync neither
        // caps above-refresh locks (e.g. 120/144/240 FPS on a 60 Hz panel) nor adds double-buffering stalls.
        Backend.SetPreferUncappedPresentMode(normalizedFps != WowUIDesktopOptions.VSyncFps);

        if (OperatingSystem.IsWindows() && Window is Win32NativeWindow win32)
        {
            win32.ModalTickIntervalMs = normalizedFps switch
            {
                > 0 => Math.Clamp((int)Math.Round(1000.0 / normalizedFps), 4, 33),
                < 0 => 4,
                _ => Math.Clamp((int)Math.Round(1000.0 / win32.GetDisplayRefreshRateHz()), 4, 16)
            };
            if (normalizedFps == WowUIDesktopOptions.VSyncFps)
            {
                _vsyncPacer.SetTargetFps(win32.GetDisplayRefreshRateHz());
            }
        }
    }

    private void WaitForFrameSlot(long due)
    {
        if (due <= 0) return;

        if (OperatingSystem.IsWindows() && Window is Win32NativeWindow win32)
        {
            _ = win32.WaitUntilTimestampOrInput(due);
            return;
        }

        var now = Stopwatch.GetTimestamp();
        var remainingMs = due > now ? (due - now) * 1000.0 / Stopwatch.Frequency : 0.0;
        if (remainingMs > 2.5)
        {
            var waitMs = Math.Clamp((int)(remainingMs - 1.5), 1, 10_000);
            if (Window.WaitForEvents(waitMs))
            {
                return;
            }
        }

        while (Stopwatch.GetTimestamp() < due)
        {
            Thread.SpinWait(16);
        }
    }

    public void Dispose()
    {
        if (IsDisposed) return;
        IsTearingDown = true;

        // Re-enable modal owner HWND and hand off activation BEFORE destroying this window's native HWND
        // so Win32 DestroyWindow never drops thread-local GetActiveWindow() / GetFocus() to NULL.
        if (OperatingSystem.IsWindows() && Window is Win32NativeWindow win32Window)
        {
            win32Window.EnableModalOwnerOnce();
        }
        TriggerCloseActivationHandoff();

        IsDisposed = true;

        // Tear down owned child windows before destroying this window's render backend and native handle.
        _windowManager?.DisposeOwnedChildren(this);

        using var scope = EnterSchedulerScope();
        Input.Detach();
        Window.Resized -= OnResized;
        Window.PaintRequested -= Pipeline.RequestFrame;
        Window.Closing -= OnWindowClosing;
        Window.ActivatedChanged -= OnWindowActivatedChanged;
        Window.Destroying -= TriggerCloseActivationHandoff;

        var rootOwnedByHotReload = false;
        if ((WowUIDesktopFeatureSwitches.IsDevToolsSupported || WowUIDesktopFeatureSwitches.IsHotReloadSupported) && _devToolsAttachment is not null)
        {
            rootOwnedByHotReload = _devToolsAttachment.OwnsRootComponent;
            _devToolsAttachment.Dispose();
        }

        if (!rootOwnedByHotReload && RootComponent is { } component)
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
        _inputServicesAmbientHandle.Dispose();
        _secureStorageAmbientHandle.Dispose();
        _printAmbientHandle.Dispose();
        _webViewAmbientHandle.Dispose();
        _fileDialogAmbientHandle.Dispose();
        Scheduler.FrameWorkEnqueued -= Window.PostWakeUp;
        _syncContextScope?.Dispose();
        Disposed?.Invoke();
        Disposed = null;
    }

    /// <summary>Teardown of resources owned by the creator (backend, platform window); runs last in <see cref="Dispose"/>.</summary>
    internal Action? Disposed { get; set; }

    internal ReactiveSchedulerScope EnterSchedulerScope()
        => _ownsDedicatedScheduler ? Scheduler.EnterScope() : default;

    internal bool TryPrepareCloseForCascade(WindowCloseReason reason, ref DesktopSessionList approved)
    {
        var args = new WindowClosingEventArgs(reason);
        Closing?.Invoke(args);
        if (args.Cancel)
        {
            return false;
        }

        if (_windowManager is not null && !_windowManager.TryPrepareCloseOwnedChildren(this, ref approved))
        {
            return false;
        }

        approved.Add(this);
        return true;
    }

    private void OnWindowActivatedChanged(bool isActive)
    {
        if (IsDisposed) return;
        _windowManager?.OnSessionActivatedChanged(this, isActive);
        ActivatedChanged?.Invoke(isActive);
    }

    private void TriggerCloseActivationHandoff()
    {
        if (IsDisposed || _activationHandoffCompleted) return;
        IsTearingDown = true;
        _activationHandoffCompleted = true;
        if (!_suppressCloseActivationHandoff)
        {
            _windowManager?.HandleWindowClosingHandoff(this, _subtreeWasActiveBeforeCascade);
        }
    }

    private void OnWindowClosing(WindowClosingEventArgs args)
    {
        if (_closePreApproved) return;

        using var scope = EnterSchedulerScope();
        Closing?.Invoke(args);
        if (args.Cancel) return;

        if (args.Reason == WindowCloseReason.ApplicationShutdown
            || (_windowManager is not null && ReferenceEquals(_windowManager.MainWindow, this)))
        {
            _suppressCloseActivationHandoff = true;
        }

        if (_windowManager is null) return;

        var approvedChildren = default(DesktopSessionList);
        if (!_windowManager.TryPrepareCloseOwnedChildren(this, ref approvedChildren))
        {
            args.Cancel = true;
            _suppressCloseActivationHandoff = false;
            return;
        }

        if (approvedChildren.Count > 0)
        {
            var subtreeWasActive = Window.IsActive || ReferenceEquals(_windowManager.ActiveWindow, this);
            for (var i = 0; i < approvedChildren.Count && !subtreeWasActive; i++)
            {
                var child = approvedChildren[i];
                if (child.Window.IsActive || ReferenceEquals(_windowManager.ActiveWindow, child))
                {
                    subtreeWasActive = true;
                }
            }
            if (subtreeWasActive && !_suppressCloseActivationHandoff)
            {
                _subtreeWasActiveBeforeCascade = true;
            }

            _windowManager.CascadeCloseDepth++;
            try
            {
                for (var i = 0; i < approvedChildren.Count; i++)
                {
                    var child = approvedChildren[i];
                    child._closePreApproved = true;
                    child._suppressCloseActivationHandoff = true;
                    child.Dispose();
                }
            }
            finally
            {
                _windowManager.CascadeCloseDepth--;
            }
        }
    }

    /// <summary>
    /// Reclaims idle/background memory across the render pipeline and Impeller backend (useful when hiding a window
    /// to the system tray or switching away from heavy views).
    /// </summary>
    public void TrimMemory(bool clearGpuTextures = false, bool trimOsWorkingSet = false)
    {
        if (IsDisposed) return;
        Pipeline.TrimMemory();
        Backend.TrimMemory(clearDisplayListCaches: true, clearTextures: clearGpuTextures);
        if (trimOsWorkingSet && OperatingSystem.IsWindows())
        {
            Win32NativeWindow.TrimProcessWorkingSet();
        }
    }

    private void OnResized(int physicalWidth, int physicalHeight, float scaleFactor)
    {
        if ((physicalWidth <= 0 || physicalHeight <= 0) && _options.TrimMemoryOnMinimize)
        {
            Pipeline.TrimMemory();
            return;
        }
        using var scope = EnterSchedulerScope();
        SyncViewport(resolveTree: false);
        Context.Overlays.RepositionAll(new LayoutRect(0f, 0f, Window.LogicalWidth, Window.LogicalHeight));
    }

    private void OnModalTick()
    {
        if (Window.IsMinimized || Window.LogicalWidth <= 0f || Window.LogicalHeight <= 0f) return;
        var dt = OperatingSystem.IsWindows() && Window is Win32NativeWindow win32
            ? Math.Clamp(win32.ModalTickIntervalMs, 4, 33)
            : 8.0;
        _ = RenderFrame(dt);
    }

    // Inline styles commit immediately, so a resize only re-sizes the root; full resolution follows theme changes.
    private void SyncViewport(bool resolveTree)
    {
        var width = Window.LogicalWidth;
        var height = Window.LogicalHeight;
        Context.SetViewport(width, height, Window.ScaleFactor);

        var rootStyle = new StyleDeclaration { Width = width, Height = height };
        if (Context.Background is { } background) rootStyle.Background = background;
        if (Context.Foreground is { } foreground) rootStyle.Color = foreground;
        if (Context.Direction is { } dir) rootStyle.Direction = dir;
        StyleResolver.SetInlineStyle(Arena, Context.Root, rootStyle);

        if (_options.StretchRootToWindow && RootComponent is { RootNode: var node } && !node.IsNone && Arena.IsAlive(node))
        {
            StyleResolver.SetInlineStyle(Arena, node, new StyleDeclaration { Width = width, Height = height });
        }

        if (resolveTree)
        {
            StyleResolver.ResolveTree(Arena, Context.Root);
            if (Arena.IsAlive(Context.Overlays.OverlayLayerRoot))
            {
                StyleResolver.ResolveTree(Arena, Context.Overlays.OverlayLayerRoot);
            }
        }
        Arena.MarkDirty(Context.Root, DirtyFlags.Layout | DirtyFlags.Paint);
        Pipeline.RequestFrame();
    }

    /// <summary>
    /// Captures this window's own rendered pixels directly from its GPU render surface (independent of overlapping
    /// windows, off-screen clipping, or window opacity). On Windows without GPU readback, falls back to strict
    /// occlusion-verified client-area capture and returns failure if reliable capture is impossible.
    /// </summary>
    public bool TryCaptureRenderedFrame(out FrameCaptureResult result)
    {
        if (IsDisposed || Window.IsClosing || Window.IsMinimized || Window.LogicalWidth <= 0f || Window.LogicalHeight <= 0f)
        {
            result = FrameCaptureResult.Failure("Window session is disposed, closing, or minimized.");
            return false;
        }

        if (Backend.SupportsSurfaceCapture)
        {
            Backend.RequestNextFrameCapture();
            Pipeline.RequestFrame();
            _ = RenderFrame(0.0);
            Backend.Flush();
            if (Backend.TryConsumeCapturedFrame(out result))
            {
                return true;
            }
        }

        if (OperatingSystem.IsWindows() && Window is Win32NativeWindow win32)
        {
            return win32.TryCaptureClientArea(out result);
        }

        result = FrameCaptureResult.Failure($"Direct render-surface capture is not supported by {Backend.BackendName} on this host.");
        return false;
    }

    /// <summary>
    /// Captures this window's own rendered pixels and saves them as a 24-bit BMP file, returning a diagnostic
    /// <paramref name="failureReason"/> if capture cannot be performed reliably.
    /// </summary>
    public bool TryCaptureRenderedFrameBmp(string filePath, out string? failureReason)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            failureReason = "Output BMP file path is null or empty.";
            return false;
        }

        if (!TryCaptureRenderedFrame(out var capture))
        {
            failureReason = capture.FailureReason ?? "Rendered frame capture failed.";
            return false;
        }

        return capture.Frame.TrySaveBmp24(filePath, out failureReason);
    }

    private void CaptureScreenshot()
    {
        var path = _options.ScreenshotPath;
        if (string.IsNullOrWhiteSpace(path)) return;

        if (!Backend.SupportsSurfaceCapture && (!OperatingSystem.IsWindows() || Window is not Win32NativeWindow))
        {
            Log.ScreenshotUnsupported(_logger, path);
            return;
        }

        if (TryCaptureRenderedFrameBmp(path, out var failureReason))
        {
            Log.ScreenshotSaved(_logger, path);
        }
        else
        {
            Log.ScreenshotFailed(_logger, path, failureReason ?? "Unknown capture failure.");
        }
    }

    private static partial class Log
    {
        [LoggerMessage(1, LogLevel.Information, "First frame in {ElapsedMs:F0} ms | Backend={Backend} | Nodes={Nodes} | DrawCommands={Commands}")]
        public static partial void FirstFrame(ILogger logger, double elapsedMs, string backend, int nodes, int commands);

        [LoggerMessage(2, LogLevel.Information, "Auto-exit {Result} | Rendered={Rendered} | Presented={Presented} | Backend={Backend}")]
        public static partial void AutoExit(ILogger logger, string result, int rendered, int presented, string backend);

        [LoggerMessage(3, LogLevel.Warning, "Screenshot capture is not supported on this backend/platform; skipped {Path}.")]
        public static partial void ScreenshotUnsupported(ILogger logger, string path);

        [LoggerMessage(4, LogLevel.Information, "Screenshot saved to {Path}")]
        public static partial void ScreenshotSaved(ILogger logger, string path);

        [LoggerMessage(5, LogLevel.Warning, "Screenshot capture failed for {Path}: {Reason}")]
        public static partial void ScreenshotFailed(ILogger logger, string path, string reason);
    }
}

/// <summary>Stopwatch timestamps (<see cref="Stopwatch.GetTimestamp"/>) recorded while a session is created.</summary>
public readonly record struct WowUIDesktopStartupTimestamps(long WindowCreateStart, long WindowCreated, long BackendCreated);

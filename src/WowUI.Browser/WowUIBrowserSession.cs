using Microsoft.Extensions.DependencyInjection;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Browser;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Browser;

/// <summary>
/// One running WowUI WebAssembly browser UI session: isolated reactive scheduler, node arena,
/// pluggable <see cref="IRenderBackend"/> (WebGL 2.0 analytical SDF GPU by default, or SkiaWasm via <c>UseSkiaWasm()</c>),
/// Flexbox layout engine, on-demand frame pipeline, DOM pointer/wheel/key routing, ARIA accessibility mirror sync,
/// web font loader, file dialogs, and registered design systems.
/// </summary>
public sealed class WowUIBrowserSession : IBrowserRenderSession, IDisposable
{
    private readonly WowUIBrowserOptions _options;
    private readonly IWowUIDesignSystem[] _designSystems;
    private readonly List<IDisposable> _designSystemHandles = [];
    private readonly IDisposable _fileDialogAmbientHandle;
    private readonly IDisposable _inputServicesAmbientHandle;
    private readonly StyleSheetCache _defaultStyleCache = new();
    private readonly ResolvedTheme _defaultTheme = ThemeEngine.Resolve();
    private bool _ownsRootComponent;
    private bool _rafLoopActive;
    private bool _rafScheduled;
    private int _pendingRafId;
    private double _lastRafTimestampMs;
    private bool _disposed;

    internal WowUIBrowserSession(
        BrowserPlatformHost platform,
        ReactiveScheduler scheduler,
        IServiceProvider services,
        WowUIBrowserOptions options,
        IEnumerable<IWowUIDesignSystem> designSystems)
    {
        Platform = platform;
        _options = options;
        _designSystems = designSystems.ToArray();

        var backendFactory = services.GetService<IWowUIRenderBackendFactory>();
        Backend = platform.CreateRenderBackend(backendFactory);
        Scheduler = scheduler;
        using var scope = Scheduler.EnterScope();

        Arena = new NodeArena();
        _fileDialogAmbientHandle = FileDialogAmbient.Register(Arena, platform.FileDialogs);
        Dispatcher = platform.Dispatcher;

        Layout = new FlexLayoutEngine(Backend.TextMeasurer);
        Pipeline = new RenderFramePipeline(Arena, Scheduler, Layout, Backend);
        _inputServicesAmbientHandle = InputServicesAmbient.Register(
            Arena,
            clipboard: platform.Clipboard,
            imeBridge: platform.ImeBridge,
            textMeasurer: Layout.TextMeasurer);
        var animations = new AnimationController();
        animations.AttachToArena(Arena);
        Pipeline.Animations = animations;

        var root = Arena.CreateNode(ElementTag.Root, "WowUIBrowserRoot");
        Pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(Arena, root);
        var focus = new FocusManager(Arena);
        var overlays = PortalOverlayManager.Create(Arena, root, focus);

        Context = new WowUIContext(Arena, root, Scheduler, Layout, focus, overlays, animations, services, RequestBrowserRender)
        {
            FileDialogs = platform.FileDialogs
        };
        Pipeline.AfterReactiveFlushHook = () =>
        {
            if (Context.IsThemeInvalidated)
            {
                ApplyTheme();
            }
        };
        Pipeline.FrameActivePredicate = () => Context.HasActiveFrameDrivers;
        var metrics = platform.CurrentMetrics;
        Context.SetViewport(metrics.LogicalWidth, metrics.LogicalHeight, metrics.ScaleFactor);

        foreach (var designSystem in _designSystems)
        {
            if (designSystem.Attach(Context) is { } handle)
            {
                _designSystemHandles.Add(handle);
            }
        }

        if (options.EnableEventRouting)
        {
            platform.Events.AttachScene(Arena, Layout, root);
            platform.Events.PointerEventReceived += OnBrowserPointerEvent;
            platform.Events.WheelEventReceived += OnBrowserWheelEvent;
            platform.Events.KeyEventReceived += OnBrowserKeyEvent;
            platform.Events.ExternalDragDropReceived += OnBrowserExternalDragDrop;
        }
        platform.ViewportResized += OnBrowserViewportResized;
        platform.FontLoader.FontLoaded += OnFontLoaded;
        if (options.EnableAriaSync)
        {
            platform.AriaBridge.Attach(Arena, root);
        }

        if (_designSystems.Length > 0)
        {
            ApplyTheme();
        }
        else
        {
            Context.ActiveTheme = _defaultTheme;
            Context.ActiveStyleCache = _defaultStyleCache;
            ThemeAmbient.Publish(Arena, in _defaultTheme, _defaultStyleCache);
            SyncViewport(resolveTree: false);
        }
    }

    /// <summary>Raised whenever user input, theme switch, font load, resize, or reactive state requests a browser frame.</summary>
    public event Action? RenderRequested;

    /// <summary>Raised right before <see cref="RenderFrame"/> ticks the pipeline.</summary>
    public event Action<double>? FrameStarting;

    /// <summary>Raised after every non-skipped rendered frame.</summary>
    public event Action<FrameMetrics>? FrameRendered;

    public BrowserPlatformHost Platform { get; }
    public IRenderBackend Backend { get; }
    public WowUIContext Context { get; }
    public NodeArena Arena { get; }
    public ReactiveScheduler Scheduler { get; }
    public FlexLayoutEngine Layout { get; }
    public RenderFramePipeline Pipeline { get; }
    public IUiDispatcher Dispatcher { get; }

    /// <summary>Mounted root component, if any.</summary>
    public WowComponent? RootComponent { get; private set; }

    /// <summary>Number of non-skipped frames rendered so far.</summary>
    public int RenderedFrames { get; private set; }

    /// <summary>Enters this session's isolated <see cref="ReactiveScheduler"/> scope on the current thread.</summary>
    public ReactiveSchedulerScope EnterSchedulerScope() => Scheduler.EnterScope();

    /// <summary>Mounts <paramref name="component"/> under <see cref="WowUIContext.Root"/> and applies all registered design systems.</summary>
    public void Mount(WowComponent component, bool ownsComponent = true)
    {
        ArgumentNullException.ThrowIfNull(component);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (RootComponent is not null)
        {
            throw new InvalidOperationException("A root component is already mounted.");
        }

        using var scope = Scheduler.EnterScope();
        RootComponent = component;
        _ownsRootComponent = ownsComponent;
        component.Mount(Arena, Context.Root);
        ApplyTheme();
    }

    /// <summary>Re-applies all registered design systems (or the default theme) and syncs the canvas viewport.</summary>
    public void ApplyTheme()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var scope = Scheduler.EnterScope();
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
        SyncViewport(resolveTree: true);
    }

    /// <summary>Resizes the logical browser viewport and <c>devicePixelRatio</c> and marks the scene dirty.</summary>
    public void Resize(float logicalWidth, float logicalHeight, float devicePixelRatio)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Platform.OnViewportResized(logicalWidth, logicalHeight, devicePixelRatio);
    }

    /// <summary>Loads a web font URL asynchronously into the active <see cref="Backend"/> and triggers a fresh layout/paint pass.</summary>
    public Task<bool> LoadFontAsync(string fontFamily, string url, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Platform.FontLoader.LoadFontFromUrlAsync(fontFamily, url, cancellationToken: cancellationToken);
    }

    /// <summary>Renders one frame if dirty or forced, syncing ARIA patches on non-skipped frames.</summary>
    public FrameMetrics RenderFrame(double deltaMs = 16.0, bool forceRender = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var scope = Scheduler.EnterScope();
        FrameStarting?.Invoke(deltaMs);
        Context.AdvanceFrameDrivers(deltaMs);

        if (forceRender)
        {
            Pipeline.RequestFrame();
        }

        var metrics = Platform.CurrentMetrics;
        var frame = Pipeline.TickFrame(Context.Root, metrics.LogicalWidth, metrics.LogicalHeight, metrics.ScaleFactor, deltaMs);
        if (Context.IsThemeInvalidated)
        {
            ApplyTheme();
            Pipeline.RequestFrame();
        }
        if (Context.Overlays.HasOpenOverlays
            && Context.Overlays.SyncActiveAnchors(new LayoutRect(0f, 0f, metrics.LogicalWidth, metrics.LogicalHeight)) > 0)
        {
            Pipeline.RequestFrame();
        }
        if (!frame.Skipped)
        {
            RenderedFrames++;
            if (_options.EnableAriaSync)
            {
                _ = Platform.AriaBridge.SyncSemantics(_options.AccessibilityTitle);
            }
            FrameRendered?.Invoke(frame);
        }
        return frame;
    }

    /// <summary>
    /// Captures the most recently rendered frame directly from <see cref="Backend"/> (or renders one forced frame with
    /// readback armed when no presented frame is currently cached).
    /// </summary>
    public FrameCaptureResult CaptureRenderedFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Backend.TryCapturePresentedFrame(out var presented) && presented.Succeeded)
        {
            return presented;
        }

        Backend.RequestNextFrameCapture();
        _ = RenderFrame(forceRender: true);
        Backend.Flush();
        if (Backend.TryConsumeCapturedFrame(out var consumed))
        {
            return consumed;
        }

        return Backend.TryCapturePresentedFrame(out var fallback)
            ? fallback
            : FrameCaptureResult.Failure(consumed.FailureReason ?? "Active browser render backend does not support frame capture.");
    }

    /// <summary>
    /// Enables coalesced single-threaded <c>window.requestAnimationFrame</c> scheduling so every
    /// <see cref="RequestBrowserRender"/> triggers a live browser frame automatically.
    /// </summary>
    public void StartAnimationLoop()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _rafLoopActive = true;
        ScheduleNextAnimationFrame();
    }

    /// <summary>Stops automatic <c>requestAnimationFrame</c> scheduling and cancels any pending callback.</summary>
    public void StopAnimationLoop()
    {
        _rafLoopActive = false;
        if (_rafScheduled && _pendingRafId > 0)
        {
            var id = _pendingRafId;
            _pendingRafId = 0;
            _rafScheduled = false;
            Platform.CancelAnimationFrame(id);
        }
    }

    /// <summary>Requests an on-demand browser render frame.</summary>
    public void RequestBrowserRender()
    {
        if (_disposed) return;
        Pipeline.RequestFrame();
        RenderRequested?.Invoke();
        if (_rafLoopActive)
        {
            ScheduleNextAnimationFrame();
        }
    }

    internal Action? Disposed { get; set; }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopAnimationLoop();

        if (_options.EnableEventRouting)
        {
            Platform.Events.PointerEventReceived -= OnBrowserPointerEvent;
            Platform.Events.WheelEventReceived -= OnBrowserWheelEvent;
            Platform.Events.KeyEventReceived -= OnBrowserKeyEvent;
            Platform.Events.ExternalDragDropReceived -= OnBrowserExternalDragDrop;
        }
        Platform.ViewportResized -= OnBrowserViewportResized;
        Platform.FontLoader.FontLoaded -= OnFontLoaded;

        using var scope = Scheduler.EnterScope();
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
        _inputServicesAmbientHandle.Dispose();
        _fileDialogAmbientHandle.Dispose();
        Platform.Dispose();
        Backend.Dispose();
        Disposed?.Invoke();
        Disposed = null;
    }

    private void ScheduleNextAnimationFrame()
    {
        if (_disposed || _rafScheduled) return;
        _rafScheduled = true;
        _pendingRafId = Platform.RequestAnimationFrame(OnAnimationFrame);
    }

    private void OnAnimationFrame(double timestampMs)
    {
        _rafScheduled = false;
        _pendingRafId = 0;
        if (_disposed) return;

        var deltaMs = _lastRafTimestampMs > 0.0
            ? Math.Clamp(timestampMs - _lastRafTimestampMs, 0.0, 50.0)
            : 16.0;
        _lastRafTimestampMs = timestampMs;

        _ = RenderFrame(deltaMs);
        var metrics = Platform.CurrentMetrics;
        if (_rafLoopActive && Pipeline.NeedsFrame(Context.Root, metrics.LogicalWidth, metrics.LogicalHeight, metrics.ScaleFactor))
        {
            ScheduleNextAnimationFrame();
        }
    }

    private void OnBrowserPointerEvent(BrowserPointerEventKind kind, int pointerId, float logicalX, float logicalY, int clickCount, KeyModifiers modifiers)
    {
        if (!_disposed) RequestBrowserRender();
    }

    private void OnBrowserWheelEvent(MouseWheelEvent wheel)
    {
        if (!_disposed) RequestBrowserRender();
    }

    private void OnBrowserKeyEvent(BrowserKeyEvent keyEvent)
    {
        if (!_disposed) RequestBrowserRender();
    }

    private void OnBrowserExternalDragDrop(ExternalDragEventArgs dragEvent)
    {
        if (!_disposed) RequestBrowserRender();
    }

    private void OnBrowserViewportResized(WindowMetrics metrics)
    {
        if (_disposed) return;
        using var scope = Scheduler.EnterScope();
        SyncViewport(resolveTree: false);
        Context.Overlays.RepositionAll(new LayoutRect(0f, 0f, metrics.LogicalWidth, metrics.LogicalHeight));
    }

    private void OnFontLoaded(string family)
    {
        if (_disposed) return;
        Arena.MarkDirty(Context.Root, DirtyFlags.Layout | DirtyFlags.Paint);
        RequestBrowserRender();
    }

    private void SyncViewport(bool resolveTree)
    {
        var metrics = Platform.CurrentMetrics;
        var width = metrics.LogicalWidth;
        var height = metrics.LogicalHeight;
        Context.SetViewport(width, height, metrics.ScaleFactor);

        var rootStyle = new StyleDeclaration { Width = width, Height = height };
        if (Context.Background is { } bg) rootStyle.Background = bg;
        if (Context.Foreground is { } fg) rootStyle.Color = fg;
        if (Context.Direction is { } dir) rootStyle.Direction = dir;
        StyleResolver.SetInlineStyle(Arena, Context.Root, rootStyle);

        if (_options.StretchRootToViewport && RootComponent is { RootNode: var node } && !node.IsNone && Arena.IsAlive(node))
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
        RequestBrowserRender();
    }
}

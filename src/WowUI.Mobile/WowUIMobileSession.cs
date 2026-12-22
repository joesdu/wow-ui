using WowUI.Controls;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;

namespace WowUI.Mobile;

/// <summary>
/// One running WowUI mobile UI session (Android or iOS): node arena, reactive scheduler, Impeller backend,
/// Flexbox layout engine, on-demand frame pipeline, multi-touch gesture router, safe-area/keyboard padding,
/// registered design systems, and mounted root component.
/// </summary>
public sealed class WowUIMobileSession : IDisposable
{
    private readonly WowUIMobileOptions _options;
    private readonly IWowUIDesignSystem[] _designSystems;
    private readonly List<IDisposable> _designSystemHandles = [];
    private readonly IDisposable _fileDialogAmbientHandle;
    private readonly IDisposable _inputServicesAmbientHandle;
    private readonly StyleSheetCache _defaultStyleCache = new();
    private readonly ResolvedTheme _defaultTheme = ThemeEngine.Resolve();
    private readonly bool _ownsPlatformHost;
    private float _lastContentWidth;
    private float _lastContentHeight;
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

        Backend = (ImpellerRenderBackend)platform.CreateRenderBackend();
        Arena = new NodeArena();
        var fileDialogs = ((IPlatformHost)platform).FileDialogs;
        _fileDialogAmbientHandle = FileDialogAmbient.Register(Arena, fileDialogs);
        Scheduler = ReactiveScheduler.Current;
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

        var root = Arena.CreateNode(ElementTag.Root, "WowUIMobileRoot");
        Pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(Arena, root);
        var focus = new FocusManager(Arena);
        var overlays = PortalOverlayManager.Create(Arena, root, focus);

        Context = new WowUIContext(Arena, root, Scheduler, Layout, focus, overlays, animations, services, Pipeline.RequestFrame)
        {
            FileDialogs = fileDialogs
        };

        var metrics = platform.CurrentMetrics;
        var initialW = metrics.LogicalWidth > 0f ? metrics.LogicalWidth : 393f;
        var initialH = metrics.LogicalHeight > 0f ? metrics.LogicalHeight : 852f;
        Context.SetViewport(initialW, initialH, metrics.ScaleFactor);
        SyncSafeAreaViewport(metrics, resolveSubtree: false);

        foreach (var designSystem in _designSystems)
        {
            if (designSystem.Attach(Context) is { } handle)
            {
                _designSystemHandles.Add(handle);
            }
        }

        TouchRouter = new TouchInputRouter(Arena, root, options.TimeProvider);
        Arena.AddEventListener(root, EventKind.Scroll, OnRootTouchScroll);
        platform.AttachTouchRouter(TouchRouter);
        if (options.AttachAccessibility)
        {
            platform.AccessibilityBridge.Attach(Arena, root);
        }

        platform.SafeAreaChanged += OnSafeAreaChanged;
        platform.SurfaceStateChanged += OnSurfaceStateChanged;

        ApplySafeAreaPadding(metrics.SafeArea);
        if (_designSystems.Length > 0)
        {
            ApplyTheme();
        }
        else
        {
            Context.ActiveTheme = _defaultTheme;
            Context.ActiveStyleCache = _defaultStyleCache;
            ThemeAmbient.Publish(Arena, in _defaultTheme, _defaultStyleCache);
        }
    }

    /// <summary>Raised right before <see cref="RenderFrame"/> ticks the pipeline.</summary>
    public event Action<double>? FrameStarting;

    /// <summary>Raised after every non-skipped frame.</summary>
    public event Action<FrameMetrics>? FrameRendered;

    /// <summary>Raised whenever hardware safe-area or virtual-keyboard insets change.</summary>
    public event Action<SafeAreaInsets>? SafeAreaUpdated;

    /// <summary>Underlying mobile platform host (Android or iOS).</summary>
    public MobilePlatformHost Platform { get; }

    /// <summary>Impeller GPU/headless render backend preserved across surface destroy/recreate cycles.</summary>
    public ImpellerRenderBackend Backend { get; }

    public WowUIContext Context { get; }
    public NodeArena Arena { get; }
    public ReactiveScheduler Scheduler { get; }
    public FlexLayoutEngine Layout { get; }
    public RenderFramePipeline Pipeline { get; }
    public TouchInputRouter TouchRouter { get; }
    public IUiDispatcher Dispatcher { get; }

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
    }

    /// <summary>Forwards a single touch sample to <see cref="TouchRouter"/>.</summary>
    public void DispatchTouch(in TouchPoint touch, double? timestampMs = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        TouchRouter.ProcessTouch(in touch, timestampMs);
        Pipeline.RequestFrame();
    }

    /// <summary>Forwards a multi-touch batch to <see cref="TouchRouter"/>.</summary>
    public void DispatchTouches(ReadOnlySpan<TouchPoint> touches, double? timestampMs = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        TouchRouter.ProcessTouches(touches, timestampMs);
        Pipeline.RequestFrame();
    }

    /// <summary>
    /// Executes one frame of the WowUI pipeline using <see cref="MobilePlatformHost.CurrentMetrics"/>.
    /// Skips cleanly while <see cref="SurfaceState.Lost"/> is active or viewport dimensions are zero.
    /// </summary>
    public FrameMetrics RenderFrame(bool forceRender = false, double deltaMs = 16.0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Platform.SurfaceState == SurfaceState.Lost)
        {
            return default;
        }

        var metrics = Platform.CurrentMetrics;
        if (metrics.LogicalWidth <= 0f || metrics.LogicalHeight <= 0f)
        {
            return default;
        }

        FrameStarting?.Invoke(deltaMs);
        if (Context.IsThemeInvalidated)
        {
            ApplyTheme();
        }

        Context.SetViewport(metrics.LogicalWidth, metrics.LogicalHeight, metrics.ScaleFactor);
        SyncSafeAreaViewport(metrics, resolveSubtree: true);

        if (forceRender)
        {
            Pipeline.RequestFrame();
        }

        StyleResolver.ResolveDirtyTree(Arena, Context.Root);
        var frame = Pipeline.TickFrame(Context.Root, metrics.LogicalWidth, metrics.LogicalHeight, metrics.ScaleFactor, deltaMs);
        if (!frame.Skipped)
        {
            RenderedFrames++;
            FrameRendered?.Invoke(frame);
        }
        return frame;
    }

    internal Action? Disposed { get; set; }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        Platform.SafeAreaChanged -= OnSafeAreaChanged;
        Platform.SurfaceStateChanged -= OnSurfaceStateChanged;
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
                if ((applyDx != 0f || applyDy != 0f)
                    && LayoutStyleTable.ScrollBy(Arena, cur, applyDx, applyDy))
                {
                    evt.PreventDefault();
                    Pipeline.RequestFrame();
                    return;
                }
            }

            cur = Arena.GetTopology(cur).Parent;
        }
    }

    private void OnSafeAreaChanged(SafeAreaInsets safeArea)
    {
        if (_disposed) return;
        ApplySafeAreaPadding(safeArea);
        SyncSafeAreaViewport(Platform.CurrentMetrics, resolveSubtree: true);
        SafeAreaUpdated?.Invoke(safeArea);
        Pipeline.RequestFrame();
    }

    private void OnSurfaceStateChanged(SurfaceState state)
    {
        if (!_disposed && state == SurfaceState.Active)
        {
            Arena.MarkDirty(Context.Root, DirtyFlags.Layout | DirtyFlags.Paint);
            Pipeline.RequestFrame();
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

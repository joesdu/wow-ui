using WowUI.AntDesign.Mobile;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;

namespace WowUI.Demo.Mobile;

/// <summary>Snapshot of the mobile showcase host state for diagnostics and deterministic verification.</summary>
public readonly record struct MobileShowcaseSummary(
    TargetPlatformKind Platform,
    string BackendName,
    long RenderedFrames,
    int LastDrawCommands,
    int ClickCount,
    bool IsDarkTheme,
    SafeAreaInsets ActiveSafeArea,
    SurfaceState SurfaceState,
    int ActiveNodeCount);

/// <summary>
/// Cross-platform mobile host mounting native <see cref="MobileShowcaseApp"/> built purely on
/// <c>WowUI.AntDesign.Mobile</c> across both Android (<c>SurfaceView</c>/<c>ANativeWindow</c>)
/// and iOS (<c>UIView</c>/<c>CAMetalLayer</c>) with safe-area padding, virtual keyboard avoidance,
/// touch routing, and lifecycle preservation.
/// </summary>
public sealed class MobileShowcaseHost : IDisposable
{
    private readonly bool _ownsPlatformHost;
    private readonly AdmConfigContext _configContext;
    private bool _isDarkTheme;
    private int _lastDrawCommands;
    private float _lastContentWidth;
    private float _lastContentHeight;
    private bool _disposed;

    public MobileShowcaseHost(
        TargetPlatformKind platform = TargetPlatformKind.Android,
        SafeAreaInsets? safeArea = null,
        TimeProvider? timeProvider = null)
        : this(new MobilePlatformHost(platform, safeArea), ownsPlatformHost: true, timeProvider)
    {
    }

    public MobileShowcaseHost(
        MobilePlatformHost platformHost,
        bool ownsPlatformHost = false,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(platformHost);
        PlatformHost = platformHost;
        _ownsPlatformHost = ownsPlatformHost;

        Backend = (ImpellerRenderBackend)platformHost.CreateRenderBackend();
        Arena = new NodeArena();
        Layout = new FlexLayoutEngine(Backend.TextMeasurer);
        Pipeline = new RenderFramePipeline(Arena, ReactiveScheduler.Current, Layout, Backend);

        var initialMetrics = PlatformHost.CurrentMetrics;
        var initialSafeArea = initialMetrics.SafeArea;
        _configContext = new AdmConfigContext(
            theme: AdmThemeRegistry.ResolveLightTheme(),
            locale: AdmLocale.EnUS,
            safeAreaTop: initialSafeArea.Top,
            safeAreaBottom: initialSafeArea.Bottom + initialSafeArea.KeyboardHeight,
            safeAreaLeft: initialSafeArea.Left,
            safeAreaRight: initialSafeArea.Right);
        AdmConfigContext.SetForArena(Arena, _configContext);

        // Seed StyleResolver's containing-block viewport so percentage widths inside mobile components
        // (e.g. AdmNavBar, AdmCard, AdmButton Block=true, AdmTabBar) never collapse to 0px before first surface attach.
        var initialContentW = MathF.Max(1f, (initialMetrics.LogicalWidth > 0f ? initialMetrics.LogicalWidth : 393f) - initialSafeArea.Left - initialSafeArea.Right);
        var initialContentH = MathF.Max(1f, (initialMetrics.LogicalHeight > 0f ? initialMetrics.LogicalHeight : 852f) - initialSafeArea.Top - initialSafeArea.Bottom - initialSafeArea.KeyboardHeight);
        StyleResolver.SetViewportSize(Arena, initialContentW, initialContentH);
        _lastContentWidth = initialContentW;
        _lastContentHeight = initialContentH;

        RootNode = Arena.CreateNode(ElementTag.Root, "MobileShowcaseRoot");
        App = new MobileShowcaseApp();
        using (_configContext.EnterScope())
        {
            App.Mount(Arena, RootNode);
        }

        App.OnToggleTheme = ToggleTheme;

        TouchRouter = new TouchInputRouter(Arena, RootNode, timeProvider);
        PlatformHost.AttachTouchRouter(TouchRouter);
        PlatformHost.AccessibilityBridge.Attach(Arena, RootNode);

        PlatformHost.SafeAreaChanged += OnSafeAreaChanged;
        PlatformHost.SurfaceStateChanged += OnSurfaceStateChanged;

        ApplySafeAreaPadding(initialSafeArea);
        ApplyActiveTheme();
    }

    /// <summary>Underlying mobile platform host (Android or iOS).</summary>
    public MobilePlatformHost PlatformHost { get; }

    /// <summary>Impeller GPU/headless render backend preserved across surface destroy/recreate cycles.</summary>
    public ImpellerRenderBackend Backend { get; }

    /// <summary>Retained SoA UI node arena preserved across surface loss and recreation.</summary>
    public NodeArena Arena { get; }

    /// <summary>Flexbox layout engine bound to Impeller text metrics.</summary>
    public FlexLayoutEngine Layout { get; }

    /// <summary>On-demand 6-stage render pipeline.</summary>
    public RenderFramePipeline Pipeline { get; }

    /// <summary>Root container node receiving safe-area and virtual-keyboard padding.</summary>
    public NodeId RootNode { get; }

    /// <summary>Native Ant Design Mobile showcase application component.</summary>
    public MobileShowcaseApp App { get; }

    /// <summary>Multi-touch gesture router wired to <see cref="Arena"/> and <see cref="RootNode"/>.</summary>
    public TouchInputRouter TouchRouter { get; }

    /// <summary>True when Ant Design Mobile Dark theme is currently active.</summary>
    public bool IsDarkTheme => _isDarkTheme;

    /// <summary>Effective safe-area padding currently applied to <see cref="RootNode"/>.</summary>
    public EdgeInsets RootPadding => Arena.GetLayoutSpec(RootNode).Padding;

    /// <summary>Toggles between Ant Design Mobile Light and Dark theme presets.</summary>
    public void ToggleTheme()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _isDarkTheme = !_isDarkTheme;
        var config = _isDarkTheme
            ? AdmThemeRegistry.CreateDarkConfig()
            : AdmThemeRegistry.CreateLightConfig();
        _configContext.UpdateTheme(config);
        ApplyActiveTheme();
    }

    /// <summary>Forwards a single touch point to <see cref="TouchRouter"/>.</summary>
    public void DispatchTouch(in TouchPoint touch, double? timestampMs = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        TouchRouter.ProcessTouch(in touch, timestampMs);
    }

    /// <summary>Forwards a multi-touch batch to <see cref="TouchRouter"/>.</summary>
    public void DispatchTouches(ReadOnlySpan<TouchPoint> touches, double? timestampMs = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        TouchRouter.ProcessTouches(touches, timestampMs);
    }

    /// <summary>
    /// Executes one frame of the WowUI pipeline using <see cref="MobilePlatformHost.CurrentMetrics"/>.
    /// Skips rendering cleanly while <see cref="SurfaceState.Lost"/> is active.
    /// </summary>
    public FrameMetrics RenderFrame(bool forceRender = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (PlatformHost.SurfaceState == SurfaceState.Lost)
        {
            return default;
        }

        var metrics = PlatformHost.CurrentMetrics;
        if (metrics.LogicalWidth <= 0f || metrics.LogicalHeight <= 0f)
        {
            return default;
        }

        if (forceRender)
        {
            Pipeline.RequestFrame();
        }

        var sa = metrics.SafeArea;
        var contentW = MathF.Max(1f, metrics.LogicalWidth - MathF.Max(0f, sa.Left) - MathF.Max(0f, sa.Right));
        var contentH = MathF.Max(1f, metrics.LogicalHeight - MathF.Max(0f, sa.Top) - MathF.Max(0f, sa.Bottom + sa.KeyboardHeight));
        if (MathF.Abs(contentW - _lastContentWidth) > 0.5f || MathF.Abs(contentH - _lastContentHeight) > 0.5f)
        {
            _lastContentWidth = contentW;
            _lastContentHeight = contentH;
            StyleResolver.SetViewportSize(Arena, contentW, contentH);
            if (!App.RootNode.IsNone && Arena.IsAlive(App.RootNode))
            {
                StyleResolver.ResolveTree(Arena, App.RootNode);
            }
            Arena.MarkDirty(RootNode, DirtyFlags.Style | DirtyFlags.Layout | DirtyFlags.Paint);
            Pipeline.RequestFrame();
        }

        App.TelemetryLine.Value =
            $"Mobile ({PlatformHost.Platform}) | {Backend.BackendName} | SafeArea=({sa.Top:F0},{sa.Bottom:F0},KB={sa.KeyboardHeight:F0})";

        var frame = Pipeline.TickFrame(RootNode, metrics.LogicalWidth, metrics.LogicalHeight, metrics.ScaleFactor);
        if (frame.DrawCommands > 0)
        {
            _lastDrawCommands = frame.DrawCommands;
        }

        return frame;
    }

    /// <summary>Returns a compact diagnostic snapshot of the current showcase session.</summary>
    public MobileShowcaseSummary GetSummary() => new(
        Platform: PlatformHost.Platform,
        BackendName: Backend.BackendName,
        RenderedFrames: Pipeline.RenderedFrames,
        LastDrawCommands: _lastDrawCommands,
        ClickCount: App.ClickCount.Value,
        IsDarkTheme: _isDarkTheme,
        ActiveSafeArea: PlatformHost.CurrentMetrics.SafeArea,
        SurfaceState: PlatformHost.SurfaceState,
        ActiveNodeCount: Arena.ActiveCount);

    private void OnSafeAreaChanged(SafeAreaInsets safeArea)
    {
        if (!_disposed)
        {
            ApplySafeAreaPadding(safeArea);
            Pipeline.RequestFrame();
        }
    }

    private void OnSurfaceStateChanged(SurfaceState state)
    {
        if (!_disposed && state == SurfaceState.Active)
        {
            Arena.MarkDirty(RootNode, DirtyFlags.Layout | DirtyFlags.Paint);
            Pipeline.RequestFrame();
        }
    }

    private void ApplySafeAreaPadding(SafeAreaInsets safeArea)
    {
        var top = MathF.Max(0f, safeArea.Top);
        var right = MathF.Max(0f, safeArea.Right);
        var bottom = MathF.Max(0f, safeArea.Bottom + safeArea.KeyboardHeight);
        var left = MathF.Max(0f, safeArea.Left);

        ref var spec = ref Arena.GetLayoutSpec(RootNode);
        spec.Padding = new EdgeInsets(Top: top, Right: right, Bottom: bottom, Left: left);

        _configContext.SafeAreaTop = top;
        _configContext.SafeAreaRight = right;
        _configContext.SafeAreaBottom = bottom;
        _configContext.SafeAreaLeft = left;

        Arena.MarkDirty(RootNode, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    private void ApplyActiveTheme()
    {
        var theme = _configContext.Theme;
        var mobileToken = _configContext.ResolvedToken;
        Pipeline.ClearColorRgba = mobileToken.ColorBox.Packed;
        App.IsDarkTheme.Value = _isDarkTheme;
        App.LiveThemeText.Value = _isDarkTheme
            ? $"Theme: AntD Mobile Dark ({PlatformHost.Platform})"
            : $"Theme: AntD Mobile Light ({PlatformHost.Platform})";
        App.ApplyTheme(Arena, theme, _configContext.StyleCache);
        Arena.MarkDirty(RootNode, DirtyFlags.Style | DirtyFlags.Layout | DirtyFlags.Paint);
        Pipeline.RequestFrame();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        PlatformHost.SafeAreaChanged -= OnSafeAreaChanged;
        PlatformHost.SurfaceStateChanged -= OnSurfaceStateChanged;
        PlatformHost.AttachTouchRouter(null);
        PlatformHost.AccessibilityBridge.Detach();

        App.Dispose();
        Backend.Dispose();
        if (_ownsPlatformHost)
        {
            PlatformHost.Dispose();
        }
    }
}

using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Demo.Shared;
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
/// Cross-platform mobile host mounting <see cref="ShowcaseApp"/> from <c>WowUI.Demo.Shared</c>
/// across both Android (<c>SurfaceView</c>/<c>ANativeWindow</c>) and iOS (<c>UIView</c>/<c>CAMetalLayer</c>)
/// with safe-area padding, virtual keyboard avoidance, touch routing, and lifecycle preservation.
/// </summary>
public sealed class MobileShowcaseHost : IDisposable
{
    private readonly bool _ownsPlatformHost;
    private readonly ConfigProvider _configProvider;
    private bool _isDarkTheme;
    private int _lastDrawCommands;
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

        _configProvider = new ConfigProvider(new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Default],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
        });

        RootNode = Arena.CreateNode(ElementTag.Root, "MobileShowcaseRoot");
        App = new ShowcaseApp();
        App.Mount(Arena, RootNode);
        App.OnToggleTheme = ToggleTheme;

        TouchRouter = new TouchInputRouter(Arena, RootNode, timeProvider);
        PlatformHost.AttachTouchRouter(TouchRouter);
        PlatformHost.AccessibilityBridge.Attach(Arena, RootNode);

        PlatformHost.SafeAreaChanged += OnSafeAreaChanged;
        PlatformHost.SurfaceStateChanged += OnSurfaceStateChanged;

        ApplySafeAreaPadding(PlatformHost.CurrentMetrics.SafeArea);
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

    /// <summary>Shared WowUI Showcase application component.</summary>
    public ShowcaseApp App { get; }

    /// <summary>Multi-touch gesture router wired to <see cref="Arena"/> and <see cref="RootNode"/>.</summary>
    public TouchInputRouter TouchRouter { get; }

    /// <summary>True when Ant Design Dark theme is currently active.</summary>
    public bool IsDarkTheme => _isDarkTheme;

    /// <summary>Effective safe-area padding currently applied to <see cref="RootNode"/>.</summary>
    public EdgeInsets RootPadding => Arena.GetLayoutSpec(RootNode).Padding;

    /// <summary>Toggles between Ant Design Light and Dark theme presets.</summary>
    public void ToggleTheme()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _isDarkTheme = !_isDarkTheme;
        _configProvider.UpdateTheme(new ThemeConfig
        {
            Algorithms = _isDarkTheme ? [ThemeAlgorithm.Dark] : [ThemeAlgorithm.Default],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
        });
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
        ref var spec = ref Arena.GetLayoutSpec(RootNode);
        spec.Padding = new EdgeInsets(
            Top: MathF.Max(0f, safeArea.Top),
            Right: MathF.Max(0f, safeArea.Right),
            Bottom: MathF.Max(0f, safeArea.Bottom + safeArea.KeyboardHeight),
            Left: MathF.Max(0f, safeArea.Left));
        Arena.MarkDirty(RootNode, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    private void ApplyActiveTheme()
    {
        var theme = _configProvider.Theme.Value;
        Pipeline.ClearColorRgba = theme.Alias.ColorBgLayout.Packed;
        App.LiveThemeText.Value = _isDarkTheme
            ? $"Theme: AntD Dark ({PlatformHost.Platform})"
            : $"Theme: AntD Light ({PlatformHost.Platform})";
        App.ApplyTheme(Arena, theme, _configProvider.StyleCache);
        ApplyMobileResponsiveLayout(App.RootNode);
        Arena.MarkDirty(RootNode, DirtyFlags.Style | DirtyFlags.Layout | DirtyFlags.Paint);
        Pipeline.RequestFrame();
    }

    private void ApplyMobileResponsiveLayout(NodeId root)
    {
        if (root.IsNone || !Arena.IsAlive(root))
        {
            return;
        }

        // Adapt desktop-authored ShowcaseApp toolbar/card heights cleanly for narrow portrait phones
        // without modifying shared desktop ShowcaseApp.wowui.
        var child = Arena.GetTopology(root).FirstChild;
        while (!child.IsNone)
        {
            var tag = Arena.GetTag(child);
            if (tag == ElementTag.Button)
            {
                StyleResolver.SetInlineStyle(Arena, child, new StyleDeclaration
                {
                    Height = 52f,
                    Padding = EdgeInsets.Symmetric(6f, 8f)
                });
            }
            else if (tag == ElementTag.Div)
            {
                // Detect toolbar row (holds Button children) and give it breathing room for 52dp touch targets.
                var grand = Arena.GetTopology(child).FirstChild;
                if (!grand.IsNone && Arena.GetTag(grand) == ElementTag.Button)
                {
                    StyleResolver.SetInlineStyle(Arena, child, new StyleDeclaration
                    {
                        Height = 58f
                    });
                }
            }

            ApplyMobileResponsiveLayout(child);
            child = Arena.GetTopology(child).NextSibling;
        }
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

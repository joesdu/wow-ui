using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using WowUI.AntDesign.Charts;
using WowUI.AntDesign.Mobile;
using WowUI.Core;
using WowUI.Demo.Mobile.Pages;
using WowUI.Layout;
using WowUI.Mobile;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Gpu;
#if !WOWUI_DEMO_MOBILE_GPU_ONLY
using WowUI.Rendering.Impeller;
#endif
using WowUI.Router;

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
/// Cross-platform mobile host mounting native <see cref="MobileShowcaseApp"/> through the unified
/// <see cref="WowUIMobileApplication"/> (<c>IWowUIBuilder</c> + <c>.UseAntDesignMobile()</c> +
/// <c>.UseAntDesignCharts()</c> + <c>.UseRouter()</c>) host model across both Android
/// (<c>SurfaceView</c>/<c>ANativeWindow</c>) and iOS (<c>UIView</c>/<c>CAMetalLayer</c>).
/// </summary>
public sealed class MobileShowcaseHost : IDisposable
{
    private readonly WowUIMobileApplication _app;
    private readonly AdmConfigContext _configContext;
    private int _lastDrawCommands;
    private bool _disposed;

    public MobileShowcaseHost(
        TargetPlatformKind platform = TargetPlatformKind.Android,
        SafeAreaInsets? safeArea = null,
        TimeProvider? timeProvider = null,
        IMobilePermissionService? permissionService = null,
        IMobileDeviceFeatureService? deviceService = null,
        bool useGpuRenderer = false)
        : this(new MobilePlatformHost(platform, safeArea), ownsPlatformHost: true, timeProvider, permissionService, deviceService, useGpuRenderer)
    {
    }

    public MobileShowcaseHost(
        MobilePlatformHost platformHost,
        bool ownsPlatformHost = false,
        TimeProvider? timeProvider = null,
        IMobilePermissionService? permissionService = null,
        IMobileDeviceFeatureService? deviceService = null,
        bool useGpuRenderer = false)
    {
        ArgumentNullException.ThrowIfNull(platformHost);

        var initialSafeArea = platformHost.CurrentMetrics.SafeArea;
        var activePermissions = permissionService ?? platformHost.Permissions;
        var activeDeviceService = deviceService ?? platformHost.DeviceFeatures;

        var builder = WowUIMobileApplication.CreateBuilder();
#if WOWUI_DEMO_MOBILE_GPU_ONLY
        _ = useGpuRenderer;
        builder.UseGpuRenderer();
#else
        if (useGpuRenderer)
        {
            builder.UseGpuRenderer();
        }
        else
        {
            builder.UseImpeller();
        }
#endif
        builder.ConfigureMobile(m =>
        {
            m.ExistingPlatformHost = platformHost;
            m.OwnsPlatformHost = ownsPlatformHost;
            m.TimeProvider = timeProvider;
            m.PermissionService = activePermissions;
            m.DeviceService = activeDeviceService;
        });
        builder.Services.AddSingleton<MobileShowcaseApp>();
        builder.UseAntDesignMobile(opts => opts.Locale = AdmLocale.EnUS);
        builder.UseAntDesignCharts();
        builder.UseDeveloperTools(opts => opts.RemoteServerPort = (OperatingSystem.IsAndroid() || OperatingSystem.IsIOS()) ? 9229 : -1);
        builder.UseRouter(
            routes =>
            {
                routes.MapRedirect("/", "/home");
                routes.Map("/home", static ctx => new MobileHomePage
                {
                    App = ctx.Services!.GetRequiredService<MobileShowcaseApp>()
                }, static r => r.Name("home"));
                routes.Map("/charts", static ctx => new MobileChartsPage
                {
                    App = ctx.Services!.GetRequiredService<MobileShowcaseApp>()
                }, static r => r.Name("charts"));
                routes.Map("/components", static ctx => new MobileControlsPage
                {
                    App = ctx.Services!.GetRequiredService<MobileShowcaseApp>()
                }, static r => r.Name("components"));
                routes.Map("/device", static ctx => new MobileDevicePage
                {
                    App = ctx.Services!.GetRequiredService<MobileShowcaseApp>()
                }, static r => r.Name("device"));
                routes.Map("/permissions", static ctx => new MobilePermissionsPage
                {
                    App = ctx.Services!.GetRequiredService<MobileShowcaseApp>()
                }, static r => r.Name("permissions"));
                routes.Map("/detail/:topic", static ctx => new MobileDetailPage
                {
                    App = ctx.Services!.GetRequiredService<MobileShowcaseApp>(),
                    Topic = ctx.Params.GetString("topic", "impeller")
                }, static r => r.Name("detail"));
                routes.Map("/immersive", static ctx => new MobileImmersivePage
                {
                    App = ctx.Services!.GetRequiredService<MobileShowcaseApp>()
                }, static r => r.Name("immersive"));
                routes.Map("/immersive/:preset", static ctx => MobileImmersivePage.CreateForRoutePreset(
                    ctx.Services!.GetRequiredService<MobileShowcaseApp>(),
                    ctx.Params.GetString("preset", "auto")), static r => r.Name("immersive-preset"));
                routes.Map("/lab", static ctx => new MobileHardwareLabPage
                {
                    App = ctx.Services!.GetRequiredService<MobileShowcaseApp>()
                }, static r => r.Name("lab"));
                routes.MapFallback(static ctx => new MobileHomePage
                {
                    App = ctx.Services!.GetRequiredService<MobileShowcaseApp>()
                });
            },
            opts => opts.InitialPath = "/home");

        _app = builder.Build();
        Session = _app.CreateSession<MobileShowcaseApp>();
        _configContext = _app.Services.GetRequiredService<AdmConfigContext>();
        Router = _app.Services.GetRequiredService<WowRouter>();
        DeviceService = activeDeviceService;

        App = (MobileShowcaseApp)Session.RootComponent!;
        App.OnToggleTheme = ToggleTheme;
        App.OnRequestRender = () =>
        {
            Session.RequestRender();
            OnRenderRequested?.Invoke();
        };
        App.OnBackStateChanged = _ => Session.NotifyBackStateChanged();
        App.Clipboard = platformHost.Clipboard;
        App.Haptics = platformHost.Haptics;
        App.FileDialogs = platformHost.FileDialogs;
        App.ShareService = platformHost.Share;
        App.BiometricService = platformHost.Biometrics;
        App.CameraPreviewService = platformHost.CameraPreview;
        App.LiveActivityService = platformHost.LiveActivities;
        App.UiDispatcher = Session.Dispatcher;
        App.PermissionService = activePermissions;
        App.AttachDeviceService(DeviceService);
        App.AttachSensorAndLocationServices(platformHost.Sensors, platformHost.Location);
        App.AttachRouter(Router);
        App.RefreshPermissions();
        App.RefreshDeviceState();

        Session.OnBackRequested = App.HandleBackNavigation;
        Session.CanHandleAppBack = () => App.CanHandleBack;
        Session.BackStateChanged += OnSessionBackStateChanged;
        Session.SafeAreaUpdated += OnSafeAreaUpdated;
        Session.FrameStarting += OnSessionFrameStarting;
        Session.FrameRendered += OnSessionFrameRendered;
        SyncSafeAreaReadout(initialSafeArea);
        SyncChartCanvasWidth(platformHost.CurrentMetrics);
        SyncShowcaseThemePresentation();
    }

    /// <summary>Optional platform hook invoked whenever Light/Dark theme changes (e.g. to sync OS status bar icon contrast).</summary>
    public Action<bool>? OnThemeChanged { get; set; }

    /// <summary>Optional platform hook invoked when asynchronous device events (background ticks, camera capture, audio) request a frame.</summary>
    public Action? OnRenderRequested { get; set; }

    /// <summary>Optional platform hook invoked whenever system back handling availability changes (drives Android Predictive Back).</summary>
    public Action<bool>? OnBackStateChanged { get; set; }

    /// <summary>True when an overlay, toast, or router history stack can consume a system back gesture instead of exiting.</summary>
    public bool CanHandleBack => Session.CanHandleBack;

    /// <summary>Routes an OS back button / swipe-back gesture into the mobile session, showcase app, and <see cref="Router"/>.</summary>
    public bool HandleBackNavigation()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var handled = Session.HandleBackNavigation();
        OnBackStateChanged?.Invoke(CanHandleBack);
        return handled;
    }

    /// <summary>Underlying unified <see cref="WowUIMobileSession"/> powering this showcase.</summary>
    public WowUIMobileSession Session { get; }

    /// <summary>Declarative <see cref="WowRouter"/> driving tab routes and pushable <c>/detail/:topic</c> pages.</summary>
    public WowRouter Router { get; }

    /// <summary>Underlying mobile platform host (Android or iOS).</summary>
    public MobilePlatformHost PlatformHost => Session.Platform;

    /// <summary>Active GPU/headless render backend preserved across surface destroy/recreate cycles.</summary>
    public IRenderBackend Backend => Session.Backend;

    /// <summary>Number of font faces currently registered in the active render backend.</summary>
    public int RegisteredFontCount => Session.Backend switch
    {
        GpuRenderBackend gpu => gpu.RegisteredFontCount,
#if !WOWUI_DEMO_MOBILE_GPU_ONLY
        ImpellerRenderBackend impeller => impeller.RegisteredFontCount,
#endif
        _ => 0
    };

    /// <summary>Retained SoA UI node arena preserved across surface loss and recreation.</summary>
    public NodeArena Arena => Session.Arena;

    /// <summary>Flexbox layout engine bound to Impeller text metrics.</summary>
    public FlexLayoutEngine Layout => Session.Layout;

    /// <summary>On-demand 6-stage render pipeline.</summary>
    public RenderFramePipeline Pipeline => Session.Pipeline;

    /// <summary>Root container node receiving safe-area and virtual-keyboard padding.</summary>
    public NodeId RootNode => Session.Context.Root;

    /// <summary>Native Ant Design Mobile showcase application component.</summary>
    public MobileShowcaseApp App { get; }

    /// <summary>Active device feature service (live Android/iOS APIs on device, deterministic simulation headless).</summary>
    public IMobileDeviceFeatureService DeviceService { get; }

    /// <summary>Multi-touch gesture router wired to <see cref="Arena"/> and <see cref="RootNode"/>.</summary>
    public TouchInputRouter TouchRouter => Session.TouchRouter;

    /// <summary>True when Ant Design Mobile Dark theme is currently active.</summary>
    public bool IsDarkTheme { get; private set; }

    /// <summary>Effective safe-area padding currently applied to <see cref="RootNode"/>.</summary>
    public EdgeInsets RootPadding => Session.RootPadding;

    /// <summary>Toggles between Ant Design Mobile Light and Dark theme presets.</summary>
    public void ToggleTheme()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        IsDarkTheme = !IsDarkTheme;
        var config = IsDarkTheme
            ? AdmThemeRegistry.CreateDarkConfig()
            : AdmThemeRegistry.CreateLightConfig();
        _configContext.UpdateTheme(config);
        Session.ApplyTheme();
        SyncShowcaseThemePresentation();
        OnThemeChanged?.Invoke(IsDarkTheme);
    }

    /// <summary>Forwards a single touch point to <see cref="TouchRouter"/>.</summary>
    public void DispatchTouch(in TouchPoint touch, double? timestampMs = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Session.DispatchTouch(in touch, timestampMs);
    }

    /// <summary>Forwards a multi-touch batch to <see cref="TouchRouter"/>.</summary>
    public void DispatchTouches(ReadOnlySpan<TouchPoint> touches, double? timestampMs = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Session.DispatchTouches(touches, timestampMs);
    }

    /// <summary>
    /// Executes one frame of the WowUI pipeline using <see cref="MobilePlatformHost.CurrentMetrics"/>.
    /// Skips cleanly while <see cref="SurfaceState.Lost"/> is active.
    /// </summary>
    public FrameMetrics RenderFrame(bool forceRender = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Session.RenderFrame(forceRender);
    }

    /// <summary>Returns a compact diagnostic snapshot of the current showcase session.</summary>
    public MobileShowcaseSummary GetSummary() => new(
        Platform: PlatformHost.Platform,
        BackendName: Backend.BackendName,
        RenderedFrames: Pipeline.RenderedFrames,
        LastDrawCommands: _lastDrawCommands,
        ClickCount: App.ClickCount.Value,
        IsDarkTheme: IsDarkTheme,
        ActiveSafeArea: PlatformHost.CurrentMetrics.SafeArea,
        SurfaceState: PlatformHost.SurfaceState,
        ActiveNodeCount: Arena.ActiveCount);

    private void OnSessionBackStateChanged(bool canHandleBack)
        => OnBackStateChanged?.Invoke(canHandleBack);

    private void OnSafeAreaUpdated(SafeAreaInsets safeArea)
    {
        SyncSafeAreaReadout(safeArea);
        SyncChartCanvasWidth(PlatformHost.CurrentMetrics);
    }

    private void OnSessionFrameStarting(double _)
    {
        var m = PlatformHost.CurrentMetrics;
        var runtimeMode = RuntimeFeature.IsDynamicCodeSupported ? "JIT" : "NativeAOT";
        SyncSafeAreaReadout(m.SafeArea);
        SyncChartCanvasWidth(m);
        App.TelemetryLine.Value =
            $"Mobile ({PlatformHost.Platform}, {runtimeMode}) | {Backend.BackendName} | {m.LogicalWidth:F0}x{m.LogicalHeight:F0} @{m.ScaleFactor:F1}x";
    }

    private void OnSessionFrameRendered(FrameMetrics frame)
    {
        if (frame.DrawCommands > 0)
        {
            _lastDrawCommands = frame.DrawCommands;
        }
    }

    private void SyncChartCanvasWidth(WindowMetrics metrics)
    {
        var logicalW = metrics.LogicalWidth > 0f ? metrics.LogicalWidth : 412f;
        var sa = metrics.SafeArea;
        var usable = logicalW - MathF.Max(0f, sa.Left) - MathF.Max(0f, sa.Right) - 52f;
        var clamped = MathF.Round(Math.Clamp(usable, 240f, 680f));
        if (MathF.Abs(App.ChartCanvasWidth.Peek() - clamped) > 1f)
        {
            App.ChartCanvasWidth.Value = clamped;
        }
    }

    private void SyncSafeAreaReadout(SafeAreaInsets sa)
    {
        var bottomVisible = sa.Bottom > 0.5f;
        App.IsNavBarVisible.Value = bottomVisible;
        App.IsKeyboardVisible.Value = sa.KeyboardHeight > 0.5f;
        App.NavBarStatusText.Value = bottomVisible
            ? $"Visible ({sa.Bottom:F0}dp)"
            : "Hidden (0dp)";
        App.SafeAreaDetailLine.Value =
            $"SafeArea: Top {sa.Top:F0}dp • Bottom {sa.Bottom:F0}dp • L/R {sa.Left:F0}/{sa.Right:F0}dp • IME {sa.KeyboardHeight:F0}dp";
    }

    private void SyncShowcaseThemePresentation()
    {
        App.IsDarkTheme.Value = IsDarkTheme;
        App.LiveThemeText.Value = IsDarkTheme
            ? $"Theme: AntD Mobile Dark ({PlatformHost.Platform})"
            : $"Theme: AntD Mobile Light ({PlatformHost.Platform})";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Session.BackStateChanged -= OnSessionBackStateChanged;
        Session.SafeAreaUpdated -= OnSafeAreaUpdated;
        Session.FrameStarting -= OnSessionFrameStarting;
        Session.FrameRendered -= OnSessionFrameRendered;
        App.DetachRouter();
        App.DetachDeviceService();
        Session.Dispose();
        _app.Dispose();
    }
}
